using System.IO.Compression;
using System.Text.RegularExpressions;
using Extractor.Host;
using SharpCompress.Compressors.Xz;

namespace Extractor.Tools;

public enum Tool { Acceleration, Java, AndroidTools, Emulator, SystemImage, Frida }

public enum ToolState
{
    Ready,

    /// <summary>The app can install it.</summary>
    Missing,

    /// <summary>Only the person can do something about it.</summary>
    NeedsYou,

    /// <summary>Known once the rest is installed.</summary>
    Later,
}

public sealed record ToolStatus(Tool Tool, ToolState State, string Detail);

/// <param name="Fraction">How far this one tool is, up to 1.</param>
public sealed record ToolProgress(Tool Tool, double Fraction, string Detail);

/// <summary>
/// Everything the emulator and the hooks need, checked and installed without administrator rights:
/// what 00_setup.sh does, less Python, which the app has no use for.
/// </summary>
public sealed partial class Toolchain(
    ExtractorOptions options, HostPlatform host, IProcessRunner runner, Downloader downloader, ExtractorLog log)
{
    private const string SdkManagerJar = "sdkmanager-classpath.jar";
    private const double CommandLineToolsShare = 0.8;
    private readonly Java _java = new(options, host, runner, downloader);

    public string AdbPath => Path.Combine(options.SdkRoot, "platform-tools", host.Exe("adb"));

    public string EmulatorPath => Path.Combine(options.SdkRoot, "emulator", host.Exe("emulator"));

    /// <summary>Goes onto the emulator, not on this computer.</summary>
    public string FridaInjectPath => Path.Combine(options.DataDir, "frida", $"frida-inject-{Downloads.FridaVersion}-{host.EmulatorAbi}");

    public string JavaBridgePath => Path.Combine(options.DataDir, "frida", $"java-bridge-{Downloads.FridaToolsVersion}.js");

    /// <summary>What Google's tools go by to find the SDK and the emulators.</summary>
    public IReadOnlyDictionary<string, string> SdkEnvironment => new Dictionary<string, string>
    {
        ["ANDROID_HOME"] = options.SdkRoot,
        ["ANDROID_SDK_ROOT"] = options.SdkRoot,
        ["ANDROID_AVD_HOME"] = options.AvdHome,
    };

    public async Task<IReadOnlyList<ToolStatus>> CheckAsync(CancellationToken ct)
    {
        if (!host.IsSupported)
            throw new ExtractorException("Google has no Android emulator for this kind of computer.", "Use a computer with an Intel or AMD processor, or a Mac.");
        var java = await _java.FindAsync(ct);
        return
        [
            await AccelerationAsync(ct),
            java is null
                ? new ToolStatus(Tool.Java, ToolState.Missing, "About 50 MB, for this app only")
                : new ToolStatus(Tool.Java, ToolState.Ready, java.StartsWith(options.DataDir, StringComparison.Ordinal) ? "This app's own" : "Already on this computer"),
            Installed(Tool.AndroidTools, FindCommandLineTools() is not null && File.Exists(AdbPath), "About 180 MB"),
            Installed(Tool.Emulator, File.Exists(EmulatorPath), "About 300 MB"),
            Installed(Tool.SystemImage, Directory.Exists(options.SystemImageDir), "About 1.5 GB, 4 GB once unpacked"),
            Installed(Tool.Frida, File.Exists(FridaInjectPath) && File.Exists(JavaBridgePath), "About 50 MB"),
        ];

        static ToolStatus Installed(Tool tool, bool there, string size) =>
            there ? new ToolStatus(tool, ToolState.Ready, "Installed") : new ToolStatus(tool, ToolState.Missing, size);
    }

    /// <summary>
    /// Installs what is missing. The caller has shown the Android SDK licence and had it accepted:
    /// this says yes to it.
    /// </summary>
    public async Task InstallAsync(Action<ToolProgress> progress, CancellationToken ct)
    {
        var java = await _java.FindAsync(ct);
        if (java is null)
        {
            log.Write("Downloading Java");
            java = await _java.InstallAsync(done => progress(new ToolProgress(Tool.Java, done, "Downloading")), ct);
        }
        progress(new ToolProgress(Tool.Java, 1, "Installed"));

        if (FindCommandLineTools() is null) await InstallCommandLineToolsAsync(progress, ct);
        await InstallPackagesAsync(java, progress, ct);

        if (!File.Exists(FridaInjectPath) || !File.Exists(JavaBridgePath)) await InstallFridaAsync(progress, ct);
        progress(new ToolProgress(Tool.Frida, 1, "Installed"));
        log.Write("All tools are installed");
    }

    /// <summary>A command for one of the SDK's Java programs, started without its shell script.</summary>
    public async Task<Command> AvdManagerAsync(IReadOnlyList<string> args, CancellationToken ct) =>
        SdkCommand(await _java.FindAsync(ct) ?? throw new ExtractorException("Java is missing.", "Go back to the tools and install them."),
            "avdmanager-classpath.jar", "com.android.sdklib.tool.AvdManagerCli", args);

    private Command SdkCommand(string java, string jar, string main, IReadOnlyList<string> args)
    {
        var home = FindCommandLineTools() ?? throw new ExtractorException("The Android tools are missing.", "Go back to the tools and install them.");
        return new Command(java,
        [
            $"-Dcom.android.sdklib.toolsdir={home}",
            $"-Dcom.android.sdkmanager.toolsdir={home}",
            "-classpath", Path.Combine(home, "lib", jar),
            main, .. args,
        ]) { Environment = SdkEnvironment };
    }

    private string? FindCommandLineTools()
    {
        var parent = Path.Combine(options.SdkRoot, "cmdline-tools");
        return !Directory.Exists(parent)
            ? null
            : Directory.GetDirectories(parent)
                .Where(dir => File.Exists(Path.Combine(dir, "lib", SdkManagerJar)))
                .OrderByDescending(dir => Path.GetFileName(dir) == "latest")
                .FirstOrDefault();
    }

    private async Task InstallCommandLineToolsAsync(Action<ToolProgress> progress, CancellationToken ct)
    {
        log.Write("Downloading the Android command-line tools");
        var parent = Path.Combine(options.SdkRoot, "cmdline-tools");
        var archive = Path.Combine(parent, "download.zip");
        var fresh = Path.Combine(parent, "download");
        // One that is there but cannot be used, being too new or too old, stays as it is.
        var target = Path.Combine(parent, Directory.Exists(Path.Combine(parent, "latest")) ? Downloads.CommandLineToolsVersion : "latest");
        try
        {
            await downloader.FetchAsync(Downloads.CommandLineTools(host), archive,
                done => progress(new ToolProgress(Tool.AndroidTools, done * CommandLineToolsShare, "Downloading")), ct);
            await Task.Run(() => ZipFile.ExtractToDirectory(archive, fresh, overwriteFiles: true), ct);
            Directory.Move(Path.Combine(fresh, "cmdline-tools"), target);
        }
        finally
        {
            File.Delete(archive);
            if (Directory.Exists(fresh)) Directory.Delete(fresh, recursive: true);
        }
    }

    private async Task InstallPackagesAsync(string java, Action<ToolProgress> progress, CancellationToken ct)
    {
        (Tool Tool, string Package, Func<bool> There)[] packages =
        [
            (Tool.AndroidTools, "platform-tools", () => File.Exists(AdbPath)),
            (Tool.Emulator, "emulator", () => File.Exists(EmulatorPath)),
            (Tool.SystemImage, options.SystemImage, () => Directory.Exists(options.SystemImageDir)),
        ];
        if (packages.Any(package => !package.There()))
        {
            log.Write("Accepting the Android SDK licences");
            var licences = await runner.RunAsync(SdkManager("--licenses"), ct);
            if (!licences.Ok) throw new ExtractorException($"The Android SDK licences could not be accepted.\n{licences.Said}");
        }
        foreach (var (tool, package, there) in packages)
        {
            if (!there())
            {
                log.Write($"Installing {package}");
                Report(0, "Starting");
                var result = await runner.RunAsync(SdkManager(package) with
                {
                    OnLine = line =>
                    {
                        if (ProgressPattern().Match(line) is { Success: true } match)
                            Report(int.Parse(match.Groups[1].Value) / 100.0, StepOf(match.Groups[2].Value));
                    },
                }, ct);
                if (!result.Ok || !there())
                    throw new ExtractorException($"Google's SDK manager could not install {package}.\n{result.Said}", "Check the internet connection and the free space, then try again.");
            }
            progress(new ToolProgress(tool, 1, "Installed"));

            // The command-line tools came first, and are most of what this line of the list stands for.
            void Report(double done, string step) =>
                progress(new ToolProgress(tool, tool == Tool.AndroidTools ? CommandLineToolsShare + done * (1 - CommandLineToolsShare) : done, step));
        }

        Command SdkManager(string what) => SdkCommand(java, SdkManagerJar, "com.android.sdklib.tool.sdkmanager.SdkManagerCli",
            [$"--sdk_root={options.SdkRoot}", what]) with { Input = Yes };
    }

    private static byte[] Yes { get; } = System.Text.Encoding.ASCII.GetBytes(string.Concat(Enumerable.Repeat("y\n", 100)));

    private async Task InstallFridaAsync(Action<ToolProgress> progress, CancellationToken ct)
    {
        log.Write($"Downloading Frida {Downloads.FridaVersion}");
        var packed = FridaInjectPath + ".xz";
        var wheel = JavaBridgePath + ".zip";
        try
        {
            await downloader.FetchAsync(Downloads.FridaInject(host), packed,
                done => progress(new ToolProgress(Tool.Frida, done * 0.8, "Downloading")), ct);
            progress(new ToolProgress(Tool.Frida, 0.8, "Unpacking"));
            await Task.Run(() => Whole(FridaInjectPath, to =>
            {
                using var from = new XZStream(File.OpenRead(packed));
                from.CopyTo(to);
            }), ct);

            await downloader.FetchAsync(Downloads.FridaTools, wheel,
                done => progress(new ToolProgress(Tool.Frida, 0.9 + done * 0.1, "Downloading")), ct);
            Whole(JavaBridgePath, to =>
            {
                using var zip = ZipFile.OpenRead(wheel);
                using var from = (zip.GetEntry("frida_tools/bridges/java.js")
                    ?? throw new ExtractorException("Frida's bridge to Java is not where it was.")).Open();
                from.CopyTo(to);
            });
        }
        finally
        {
            File.Delete(packed);
            File.Delete(wheel);
        }

        // Being there means being complete: an app closed halfway starts this file over.
        static void Whole(string path, Action<Stream> write)
        {
            using (var to = File.Create(path + ".part")) write(to);
            File.Move(path + ".part", path, overwrite: true);
        }
    }

    private async Task<ToolStatus> AccelerationAsync(CancellationToken ct)
    {
        const Tool Me = Tool.Acceleration;
        if (host.Os == HostOs.Linux)
        {
            if (!File.Exists("/dev/kvm"))
                return new ToolStatus(Me, ToolState.NeedsYou, "Turn on virtualization (Intel VT-x or AMD SVM) in the computer's BIOS or UEFI settings.");
            try
            {
                using var kvm = File.Open("/dev/kvm", FileMode.Open, FileAccess.ReadWrite, FileShare.ReadWrite);
                return new ToolStatus(Me, ToolState.Ready, "On");
            }
            catch (Exception e) when (e is UnauthorizedAccessException or IOException)
            {
                return new ToolStatus(Me, ToolState.NeedsYou, "Your user may not use it yet. In a terminal, run: sudo usermod -aG kvm $USER\nThen log out and in again.");
            }
        }
        if (!File.Exists(EmulatorPath)) return new ToolStatus(Me, ToolState.Later, "Checked once the emulator is installed");
        var check = await runner.RunAsync(new Command(EmulatorPath, "-accel-check") { Environment = SdkEnvironment }, ct);
        return check.Ok
            ? new ToolStatus(Me, ToolState.Ready, "On")
            : new ToolStatus(Me, ToolState.NeedsYou, host.Os == HostOs.Windows
                ? "Turn on virtualization in the computer's BIOS or UEFI settings, and Windows Hypervisor Platform in “Turn Windows features on or off”. Then restart."
                : "This Mac cannot run the emulator at full speed.");
    }

    private static string StepOf(string said) => said switch
    {
        _ when said.StartsWith("Download", StringComparison.OrdinalIgnoreCase) => "Downloading",
        _ when said.StartsWith("Unzip", StringComparison.OrdinalIgnoreCase) => "Unpacking",
        _ => "Working",
    };

    [GeneratedRegex(@"^\[[=\s]*\]\s*(\d{1,3})%\s*(.*)$")]
    private static partial Regex ProgressPattern();
}
