using System.Net.NetworkInformation;
using System.Text.RegularExpressions;
using Extractor.Host;
using Extractor.Tools;

namespace Extractor.Android;

/// <summary>
/// The emulator the stock app runs in. It is known by its name, never by its port: another emulator
/// that happens to run is left alone.
/// </summary>
public sealed partial class Emulator(ExtractorOptions options, IProcessRunner runner, Adb adb, Toolchain tools, ExtractorLog log)
{
    private static readonly TimeSpan BootTime = TimeSpan.FromMinutes(8);
    private readonly Queue<string> _lastLines = new();
    private IRunningProcess? _process;
    private AdbTarget? _started;

    public bool Exists => File.Exists(Path.Combine(options.AvdHome, options.AvdName + ".ini"));

    /// <summary>Whether this app started the one that runs, and so has to stop it.</summary>
    public bool StartedHere => _process is { Exited.IsCompleted: false };

    /// <summary>The screen of the one this app started. One that ran before has a window of its own.</summary>
    public EmulatorScreen? Screen { get; private set; }

    /// <summary>Raised when <see cref="Screen"/> comes or goes, on any thread.</summary>
    public event Action? ScreenChanged;

    /// <summary>The emulator when it is up, or null.</summary>
    public async Task<AdbTarget?> FindAsync(CancellationToken ct)
    {
        foreach (var device in await adb.DevicesAsync(ct))
        {
            if (!device.IsEmulator || device.State != PhoneState.Ready) continue;
            var target = adb.On(device.Serial);
            var name = (await target.RunAsync(["emu", "avd", "name"], ct)).Text.Split('\n')[0].Trim();
            if (name == options.AvdName) return target;
        }
        return null;
    }

    public async Task CreateAsync(CancellationToken ct)
    {
        if (!Exists)
        {
            log.Write($"Creating the emulator “{options.AvdName}”");
            Directory.CreateDirectory(options.AvdHome);
            var command = await tools.AvdManagerAsync(["create", "avd", "-n", options.AvdName, "-k", options.SystemImage, "-d", "pixel_6"], ct);
            // It asks whether to make a hardware profile by hand.
            var result = await runner.RunAsync(command with { Input = "no\n"u8.ToArray() }, ct);
            if (!result.Ok || !Exists) throw new ExtractorException($"The emulator could not be created.\n{result.Said}");
        }
        var config = Path.Combine(options.AvdHome, options.AvdName + ".avd", "config.ini");
        // So a password can be typed on the computer's own keyboard.
        if (File.Exists(config)) await File.WriteAllLinesAsync(config, WithKeyboard(await File.ReadAllLinesAsync(config, ct)), ct);
    }

    /// <summary>The emulator, started when it is not up yet, with root and at the app's density.</summary>
    public async Task<AdbTarget> StartAsync(Action<string> progress, CancellationToken ct)
    {
        var target = await FindAsync(ct);
        if (target is null)
        {
            if (!StartedHere)
            {
                await CreateAsync(ct);
                progress("Starting the emulator");
                target = await LaunchAsync(ct);
            }
            else
            {
                target = _started!;
            }
            progress("Waiting for Android to start. The first time takes a few minutes");
        }
        await WaitForBootAsync(target, ct);

        progress("Getting it ready");
        // At the density of the app's own pictures, never asleep, and with taps taken for a finger's: Android
        // takes them for a pen's, and offers to teach handwriting over the sign-in.
        await target.ShellAsync($"wm density {options.Density}; svc power stayon true; settings put secure stylus_handwriting_enabled 0", ct);
        await RootAsync(target, ct);
        if (Screen is { } screen && SizeOf((await target.ShellAsync("wm size", ct)).Text) is { } size) screen.Size = size;
        log.Write($"The emulator is ready ({target.Serial})");
        return target;
    }

    /// <summary>Turns off the one this app started, the way a phone turns off, so nothing in it is lost.</summary>
    public async Task StopAsync()
    {
        if (_process is not { Exited.IsCompleted: false } process || _started is null) return;
        log.Write("Stopping the emulator");
        try
        {
            using var limit = new CancellationTokenSource(TimeSpan.FromSeconds(10));
            await _started.ShellAsync("reboot -p", limit.Token);
            await process.Exited.WaitAsync(TimeSpan.FromSeconds(20));
        }
        catch (Exception e) when (e is OperationCanceledException or TimeoutException or ExtractorException)
        {
            process.Kill();
        }
        Forget();
    }

    private async Task<AdbTarget> LaunchAsync(CancellationToken ct)
    {
        var taken = IPGlobalProperties.GetIPGlobalProperties().GetActiveTcpListeners().Select(end => end.Port).ToHashSet();
        foreach (var device in await adb.DevicesAsync(ct))
        {
            if (device.IsEmulator && int.TryParse(device.Serial["emulator-".Length..], out var used)) taken.Add(used);
        }
        var port = FreePort(taken);
        log.Write($"Starting the emulator on port {port}");
        lock (_lastLines) _lastLines.Clear();
        var screenPort = EmulatorScreen.FreePort();
        _process = runner.Start(new Command(tools.EmulatorPath,
        [
            "-avd", options.AvdName, "-port", port.ToString(), "-no-snapshot", "-gpu", options.EmulatorGpu, "-no-boot-anim",
            // Its screen is shown in this app, and nobody else on this computer gets at it.
            "-no-window", "-grpc", screenPort.ToString(), "-grpc-use-token",
        ])
        {
            Environment = tools.SdkEnvironment,
            OnLine = line =>
            {
                lock (_lastLines)
                {
                    _lastLines.Enqueue(line);
                    if (_lastLines.Count > 5) _lastLines.Dequeue();
                }
            },
        });
        Screen = new EmulatorScreen(screenPort, () => TokenOf(screenPort));
        ScreenChanged?.Invoke();
        return _started = adb.On($"emulator-{port}");
    }

    private void Forget()
    {
        _process = null;
        _started = null;
        Screen?.Dispose();
        Screen = null;
        ScreenChanged?.Invoke();
    }

    /// <summary>
    /// What the emulator asks of whoever wants to control it. It makes a new one at every start, and
    /// puts it with its port in a file that only this user can read.
    /// </summary>
    private static string? TokenOf(int screenPort)
    {
        var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        string?[] places =
        [
            Environment.GetEnvironmentVariable("XDG_RUNTIME_DIR"),
            Path.Combine(home, "Library", "Caches", "TemporaryItems"),
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Temp"),
            Environment.GetEnvironmentVariable("ANDROID_USER_HOME"),
            Path.Combine(home, ".android"),
        ];
        foreach (var place in places)
        {
            var dir = Path.Combine(place ?? "", "avd", "running");
            if (string.IsNullOrEmpty(place) || !Directory.Exists(dir)) continue;
            foreach (var file in Directory.GetFiles(dir, "*.ini"))
            {
                try
                {
                    if (TokenIn(File.ReadAllLines(file), screenPort) is { } token) return token;
                }
                catch (IOException)
                {
                    // An emulator that just left.
                }
            }
        }
        return null;
    }

    internal static string? TokenIn(IReadOnlyCollection<string> lines, int screenPort) =>
        lines.Contains($"grpc.port={screenPort}")
            ? lines.FirstOrDefault(line => line.StartsWith("grpc.token=", StringComparison.Ordinal))?["grpc.token=".Length..]
            : null;

    /// <summary>The size in “Physical size: 1080x2400”.</summary>
    internal static (int, int)? SizeOf(string said) =>
        SizePattern().Match(said) is { Success: true } match ? (int.Parse(match.Groups[1].Value), int.Parse(match.Groups[2].Value)) : null;

    [GeneratedRegex(@"Physical size: (\d+)x(\d+)")]
    private static partial Regex SizePattern();

    private async Task WaitForBootAsync(AdbTarget target, CancellationToken ct)
    {
        var until = DateTime.UtcNow + BootTime;
        while ((await target.ShellAsync("getprop sys.boot_completed", ct)).Text != "1")
        {
            if (_process is { Exited.IsCompleted: true })
            {
                string said;
                lock (_lastLines) said = string.Join("\n", _lastLines);
                Forget();
                throw new ExtractorException($"The emulator stopped while it was starting.\n{said}", "If it says something about KVM, a hypervisor or acceleration, look at the first line of the tools.");
            }
            if (DateTime.UtcNow > until)
                throw new ExtractorException("The emulator did not finish starting.", "Close its window and try again. Without hardware acceleration it can be too slow to work.");
            await Task.Delay(TimeSpan.FromSeconds(1), ct);
        }
    }

    private static async Task RootAsync(AdbTarget target, CancellationToken ct)
    {
        for (var attempt = 0; attempt < 15; attempt++)
        {
            if ((await target.ShellAsync("id -u", ct)).Text == "0") return;
            // adb restarts inside the emulator, and is away for a moment.
            if (attempt == 0) await target.RunAsync(["root"], ct);
            await Task.Delay(TimeSpan.FromSeconds(1), ct);
        }
        throw new ExtractorException("The emulator does not give root access.", "Its system image has to be a “Google APIs” one, not “Google Play”. Delete this emulator, and the app makes a right one.");
    }

    /// <summary>The emulator takes an even port and the odd one after it.</summary>
    internal static int FreePort(IReadOnlySet<int> taken)
    {
        for (var port = 5554; port <= 5584; port += 2)
        {
            if (!taken.Contains(port) && !taken.Contains(port + 1)) return port;
        }
        throw new ExtractorException("Too many emulators are running.", "Close some of them.");
    }

    internal static IEnumerable<string> WithKeyboard(IEnumerable<string> config) =>
        [.. config.Where(line => !line.StartsWith("hw.keyboard=", StringComparison.Ordinal) && !line.StartsWith("hw.keyboard =", StringComparison.Ordinal)), "hw.keyboard = yes"];
}
