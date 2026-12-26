using System.Runtime.InteropServices;

namespace Extractor.Host;

public enum HostOs { Linux, Windows, MacOs }

/// <summary>The computer the app runs on, and what differs between them.</summary>
public sealed record HostPlatform(HostOs Os, Architecture Arch)
{
    public static HostPlatform Current { get; } = new(
        OperatingSystem.IsWindows() ? HostOs.Windows : OperatingSystem.IsMacOS() ? HostOs.MacOs : HostOs.Linux,
        RuntimeInformation.OSArchitecture);

    /// <summary>Google publishes the emulator for these only.</summary>
    public bool IsSupported => Arch == Architecture.X64 || this is { Os: HostOs.MacOs, Arch: Architecture.Arm64 };

    /// <summary>The emulator is only fast with a system image of the computer's own kind.</summary>
    public string EmulatorAbi => Arch == Architecture.Arm64 ? "arm64-v8a" : "x86_64";

    public string Exe(string name) => Os == HostOs.Windows ? name + ".exe" : name;

    public string DefaultSdkRoot(string home, string localAppData) => Os switch
    {
        HostOs.Windows => Path.Combine(localAppData, "Android", "Sdk"),
        HostOs.MacOs => Path.Combine(home, "Library", "Android", "sdk"),
        _ => Path.Combine(home, "Android", "Sdk"),
    };
}
