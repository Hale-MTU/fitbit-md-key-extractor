using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Extractor.Host;
using Extractor.Tools;
using Extractor.TrackerSetup;

namespace Extractor.Tests;

/// <summary>
/// A computer with the tools installed, an emulator and phones, which answers as adb and the others
/// would. Its folder is real, and goes away with it.
/// </summary>
internal sealed class FakeComputer : IProcessRunner, IDisposable
{
    public const string Mobile = "0123456789ABCDEF0123456789ABCDEF";

    private readonly DirectoryInfo _folder = Directory.CreateTempSubdirectory("extractor-tests-");
    private readonly TaskCompletionSource<int> _emulatorExit = new();

    public FakeComputer()
    {
        // A Mac asks the emulator whether it runs at full speed; Linux would look at this very computer.
        Host = new HostPlatform(HostOs.MacOs, Architecture.X64);
        Options = new ExtractorOptions
        {
            SdkRoot = Path.Combine(_folder.FullName, "sdk"),
            DataDir = Path.Combine(_folder.FullName, "data"),
            AvdHome = Path.Combine(_folder.FullName, "avd"),
            SystemImage = "system-images;android-35;google_apis;x86_64",
        };
        Engine = new Engine(Options, Host, this, new HttpClient(new FakeInternet(Internet)),
            new PhoneSetup.Times(TimeSpan.Zero, TimeSpan.FromSeconds(0.3), TimeSpan.FromSeconds(0.3)));
        Engine.Log.Written += line => { lock (Log) Log.Add(line); };
    }

    public HostPlatform Host { get; }
    public ExtractorOptions Options { get; }
    public Engine Engine { get; }
    public string Folder => _folder.FullName;
    public Dictionary<string, byte[]> Internet { get; } = [];

    /// <summary>Every command, as one line.</summary>
    public List<string> Calls { get; } = [];
    public List<string> Log { get; } = [];

    /// <summary>The names of the emulators that run, by port.</summary>
    public Dictionary<int, string> Emulators { get; } = [];
    public bool IsAppOnEmulator { get; set; } = true;
    public bool IsSignedIn { get; set; } = true;
    public string TrackerRows { get; set; } = "PHONE|MobileTrack\nTRACKER1|Charge 6";
    public bool HasRoot { get; set; } = true;
    public string? EmulatorDiesSaying { get; set; }

    /// <summary>Lines of <c>adb devices -l</c>.</summary>
    public List<string> Phones { get; } = [];
    public bool IsAppOnPhone { get; set; } = true;

    /// <summary>The hooks that were run, and what each says: messages, or null for one that stays silent.</summary>
    public List<string> Hooks { get; } = [];
    public Func<string, IReadOnlyList<string>?> Hook { get; set; } = StockAppAnswers;
    public Dictionary<string, byte[]> EmulatorFiles { get; } = [];

    /// <summary>What the app on the phone says to each step, by its package; the last one stays.</summary>
    public Dictionary<string, Queue<string>> PhoneSteps { get; } = [];
    public string PhoneStart { get; set; } = "STARTED";
    public byte[] PhoneRequest { get; set; } = [0, 255, 10, 13, 7];
    public byte[]? PhoneAnswer { get; private set; }

    public static byte[] Answer { get; } = [.. Enumerable.Range(0, 1000).Select(i => (byte)i)];

    public const string AnswerFile = "/data/user/0/com.fitbit.FitbitMobile/cache/sync-1.bin";

    /// <summary>What the stock app says when all is well.</summary>
    public static IReadOnlyList<string> StockAppAnswers(string hook)
    {
        if (Regex.Match(hook, @"var IDS = (\[.*\]);") is { Success: true } ids)
        {
            var secret = Convert.ToBase64String(Convert.FromHexString(Mobile));
            return
            [
                .. JsonSerializer.Deserialize<string[][]>(ids.Groups[1].Value)!.SelectMany(id => new[]
                {
                    $"DEV|{id[0]}|{id[1]}", $"KEY|MOBILE_DATA|305441741|{secret}", $"ENDDEV|{id[0]}",
                }),
                "ALLDONE",
            ];
        }
        return hook.Contains("var DRY_RUN = true;") ? ["READY|5", "ALLDONE"] : ["READY|5", $"ANSWER|{AnswerFile}|{Answer.Length}", "ALLDONE"];
    }

    public FakeComputer InstallTools()
    {
        foreach (var file in new[] { Engine.Tools.AdbPath, Engine.Tools.EmulatorPath, Engine.Tools.FridaInjectPath, Engine.Tools.JavaBridgePath, Path.Combine(Options.SdkRoot, "cmdline-tools", "latest", "lib", "sdkmanager-classpath.jar") })
        {
            Directory.CreateDirectory(Path.GetDirectoryName(file)!);
            File.WriteAllText(file, "x");
        }
        Directory.CreateDirectory(Options.SystemImageDir);
        return this;
    }

    public FakeComputer StartEmulator()
    {
        Emulators[5554] = Options.AvdName;
        EmulatorFiles[AnswerFile] = Answer;
        return this;
    }

    public FakeComputer ConnectPhone(string state = "device")
    {
        Phones.Add($"PHONE1                 {state} usb:1-1 product:raven model:Pixel_6_Pro device:raven transport_id:1");
        return this;
    }

    public async Task<CommandResult> RunAsync(Command command, CancellationToken ct = default)
    {
        lock (Calls) Calls.Add($"{Path.GetFileName(command.File)} {string.Join(' ', command.Args)}");
        await Task.Yield();
        return Path.GetFileName(command.File) switch
        {
            "adb" => await AdbAsync(command, ct),
            "java" => Java(command),
            "emulator" => Said("accel ok"),
            _ => throw new ExtractorException($"no {command.File}"),
        };
    }

    public IRunningProcess Start(Command command)
    {
        lock (Calls) Calls.Add($"{Path.GetFileName(command.File)} {string.Join(' ', command.Args)}");
        if (EmulatorDiesSaying is { } last)
        {
            command.OnLine?.Invoke(last);
            _emulatorExit.TrySetResult(1);
        }
        else
        {
            var args = command.Args.ToList();
            Emulators[int.Parse(args[args.IndexOf("-port") + 1])] = args[args.IndexOf("-avd") + 1];
            EmulatorFiles[AnswerFile] = Answer;
        }
        return new FakeProcess(_emulatorExit);
    }

    public void Dispose() => _folder.Delete(recursive: true);

    private CommandResult Java(Command command)
    {
        if (command.Args[0] == "-version") return new CommandResult(0, [], "openjdk version \"21.0.9\" 2026-10-20");
        if (command.Args.Contains("avd"))
        {
            var folder = Directory.CreateDirectory(Path.Combine(Options.AvdHome, Options.AvdName + ".avd"));
            File.WriteAllText(Path.Combine(Options.AvdHome, Options.AvdName + ".ini"), "");
            File.WriteAllText(Path.Combine(folder.FullName, "config.ini"), "hw.keyboard=no\nhw.ramSize=2048\n");
        }
        return Said("");
    }

    private async Task<CommandResult> AdbAsync(Command command, CancellationToken ct)
    {
        if (command.Args[0] == "devices")
        {
            var emulators = Emulators.Keys.Select(port => $"emulator-{port}          device product:sdk model:sdk_gphone64 transport_id:9");
            return Said("List of devices attached\n" + string.Join('\n', emulators.Concat(Phones)));
        }
        var (serial, args) = (command.Args[1], command.Args.Skip(2).ToList());
        return serial.StartsWith("emulator-", StringComparison.Ordinal)
            ? await EmulatorAsync(int.Parse(serial["emulator-".Length..]), args, command, ct)
            : Phone(args, command);
    }

    private async Task<CommandResult> EmulatorAsync(int port, List<string> args, Command command, CancellationToken ct)
    {
        if (!Emulators.TryGetValue(port, out var name)) return new CommandResult(1, [], $"device 'emulator-{port}' not found");
        var line = args[^1];
        switch (args[0])
        {
            case "emu": return Said($"{name}\r\nOK");
            case "push": return Said("pushed");
            case "root": return Said("restarting");
            case "install-multiple":
                IsAppOnEmulator = true;
                return Said("Success");
            case "exec-out":
                return new CommandResult(0, EmulatorFiles[line["cat ".Length..].Trim('\'')], "");
        }
        if (line.Contains("frida-inject") && line.Contains("exec ")) return await FridaAsync(line, args, command, ct);
        if (line.StartsWith("umask", StringComparison.Ordinal))
        {
            EmulatorFiles[line.Split("cat > ")[1]] = command.Input!;
            return Said("");
        }
        if (line == "reboot -p")
        {
            Emulators.Remove(port);
            _emulatorExit.TrySetResult(0);
        }
        foreach (Match gone in Regex.Matches(line, @"rm -f '?([^\s']+)")) EmulatorFiles.Remove(gone.Groups[1].Value);
        return line switch
        {
            "getprop sys.boot_completed" => Said("1"),
            "id -u" => Said(HasRoot ? "0" : "2000"),
            "wm size" => Said("Physical size: 1080x2400"),
            _ when line.StartsWith("pm path", StringComparison.Ordinal) => Said(IsAppOnEmulator ? "package:/data/app/x/base.apk" : ""),
            _ when line.StartsWith("pidof", StringComparison.Ordinal) => Said("2066"),
            _ when line.StartsWith("ls /data/data", StringComparison.Ordinal) => Said(IsSignedIn ? "1" : ""),
            _ when line.Contains("sqlite3") => IsSignedIn ? Said(TrackerRows) : new CommandResult(1, [], ""),
            _ => Said(""),
        };
    }

    /// <summary>As the real one: with no terminal it keeps all it has to say, and it never ends by itself.</summary>
    private async Task<CommandResult> FridaAsync(string line, List<string> args, Command command, CancellationToken ct)
    {
        var hook = Encoding.UTF8.GetString(EmulatorFiles[line.Split(" -s ")[1]]);
        Hooks.Add(hook);
        if (args.Contains("-tt") && Hook(hook) is { } messages)
        {
            command.OnLine!("pid 4321");
            foreach (var message in messages) command.OnLine!(message.StartsWith('!') ? message[1..] : JsonSerializer.Serialize(new { type = "send", payload = message }));
            if (messages[^1].StartsWith('!')) return Said("");
        }
        await Task.Delay(Timeout.Infinite, ct);
        throw new InvalidOperationException();
    }

    private CommandResult Phone(List<string> args, Command command)
    {
        var line = args[^1];
        if (args[0] == "pull")
        {
            File.WriteAllText(args[2], "apk");
            return Said("pulled");
        }
        if (line.StartsWith("pm path", StringComparison.Ordinal))
            return Said(IsAppOnPhone ? "package:/data/app/~~a==/b/base.apk\r\npackage:/data/app/~~a==/b/split_config.xxxhdpi.apk" : "");
        if (line.StartsWith("content read", StringComparison.Ordinal)) return new CommandResult(0, PhoneRequest, "");
        if (line.StartsWith("content write", StringComparison.Ordinal))
        {
            PhoneAnswer = command.Input;
            return Said("");
        }
        var call = Regex.Match(line, @"content://(\S+)\.fitbit\.setup --method (\w+)(?: --arg (\S+))?");
        if (!call.Success || !PhoneSteps.TryGetValue(call.Groups[1].Value, out var steps)) return Said("[ERROR] Could not find provider");
        return Said($"Result: Bundle[{{result={call.Groups[2].Value switch
        {
            "start" => PhoneStart,
            "answered" => PhoneAnswer is not null && call.Groups[3].Value == Convert.ToHexStringLower(SHA256.HashData(PhoneAnswer)) ? "TAKEN" : "OTHER",
            _ => steps.Count > 1 ? steps.Dequeue() : steps.Peek(),
        }}}}]");
    }

    private static CommandResult Said(string text) => new(0, Encoding.UTF8.GetBytes(text), "");

    private sealed class FakeProcess(TaskCompletionSource<int> exit) : IRunningProcess
    {
        public Task<int> Exited => exit.Task;

        public void Kill() => exit.TrySetResult(-1);
    }

    private sealed class FakeInternet(Dictionary<string, byte[]> files) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct) => Task.FromResult(
            files.TryGetValue(request.RequestUri!.ToString(), out var file)
                ? new HttpResponseMessage { Content = new ByteArrayContent(file) }
                : new HttpResponseMessage(System.Net.HttpStatusCode.NotFound));
    }
}
