using Extractor.Host;

namespace Extractor;

/// <summary>
/// Where things are and what they are called. The defaults and the variables' names are those of the
/// scripts' config.sh, so the app and the scripts share one SDK and one emulator.
/// </summary>
public sealed record ExtractorOptions
{
    /// <summary>The Android SDK. The person can choose another folder for it, for its size.</summary>
    public required string SdkRoot { get; set; }

    /// <summary>What the app downloads for itself: Java, Frida.</summary>
    public required string DataDir { get; init; }

    public required string AvdHome { get; init; }

    public required string SystemImage { get; init; }

    public string AvdName { get; init; } = "fitbit";

    public string EmulatorGpu { get; init; } = "swangle_indirect";

    /// <summary>Matches the xxxhdpi split of the app.</summary>
    public int Density { get; init; } = 560;

    public string Package { get; init; } = "com.fitbit.FitbitMobile";

    /// <summary>The apps on a phone that can take part in a tracker's setup over adb.</summary>
    public IReadOnlyList<string> SetupApps { get; init; } =
        ["tech.mmarca.openwatch", "tech.mmarca.openwatch.nightly", "tech.mmarca.openwatch.ci"];

    public string SystemImageDir => Path.Combine([SdkRoot, .. SystemImage.Split(';')]);

    public static ExtractorOptions FromEnvironment(HostPlatform host, Func<string, string?> variable)
    {
        string? Set(string name) => variable(name) is { Length: > 0 } value ? value : null;

        var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        var local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData, Environment.SpecialFolderOption.DoNotVerify);
        var data = Set("EXTRACTOR_DATA") ?? Path.Combine(local, "fitbit-md-extractor");
        var options = new ExtractorOptions
        {
            SdkRoot = Set("SDK_ROOT") ?? ChosenSdkRoot(data) ?? Set("ANDROID_HOME") ?? Set("ANDROID_SDK_ROOT") ?? host.DefaultSdkRoot(home, local),
            DataDir = data,
            AvdHome = Set("ANDROID_AVD_HOME")
                ?? (Set("ANDROID_USER_HOME") is { } user ? Path.Combine(user, "avd") : Path.Combine(home, ".android", "avd")),
            SystemImage = Set("SYS_IMAGE") ?? $"system-images;android-35;google_apis;{host.EmulatorAbi}",
        };
        return options with
        {
            AvdName = Set("AVD_NAME") ?? options.AvdName,
            EmulatorGpu = Set("EMU_GPU") ?? options.EmulatorGpu,
            Density = int.TryParse(Set("EMU_DENSITY"), out var density) ? density : options.Density,
            Package = Set("PKG") ?? options.Package,
            SetupApps = Set("SETUP_APPS")?.Split(' ', StringSplitOptions.RemoveEmptyEntries) ?? options.SetupApps,
        };
    }

    /// <summary>Uses another folder for the SDK, now and the next time.</summary>
    public void ChooseSdkRoot(string folder)
    {
        Directory.CreateDirectory(DataDir);
        File.WriteAllText(ChoiceFile(DataDir), folder);
        SdkRoot = folder;
    }

    private static string? ChosenSdkRoot(string data) =>
        File.Exists(ChoiceFile(data)) && File.ReadAllText(ChoiceFile(data)).Trim() is { Length: > 0 } folder ? folder : null;

    private static string ChoiceFile(string data) => Path.Combine(data, "sdk-folder");
}
