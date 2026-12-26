using System.Security.Cryptography;
using Extractor.Host;

namespace Extractor.Tools;

/// <summary>A file on the internet and what it has to be, byte for byte.</summary>
/// <param name="Hash">Its SHA-256, or its SHA-1 where the publisher gives no other.</param>
public sealed record Download(string Url, string Hash);

/// <summary>What the app downloads at a fixed version. Java and the SDK's packages come through their own indexes.</summary>
public static class Downloads
{
    public const string FridaVersion = "17.32.3";
    public const string FridaToolsVersion = "14.13.2";
    public const string CommandLineToolsVersion = "19.0";

    /// <summary>
    /// The last ones before sdkmanager became a wrapper around another program: these are plain Java,
    /// started in the same way everywhere.
    /// </summary>
    public static Download CommandLineTools(HostPlatform host)
    {
        // From dl.google.com/android/repository/repository2-3.xml, which gives SHA-1 only.
        var (name, sha1) = host.Os switch
        {
            HostOs.Windows => ("win", "54a582f3bf73e04253602f2d1c80bd5868aac115"),
            HostOs.MacOs => ("mac", "c3e06a1959762e89167d1cbaa988605f6f7c1d24"),
            _ => ("linux", "5fdcc763663eefb86a5b8879697aa6088b041e70"),
        };
        return new Download($"https://dl.google.com/android/repository/commandlinetools-{name}-13114758_latest.zip", sha1);
    }

    /// <summary>Runs inside the emulator, so the computer needs neither Python nor Frida.</summary>
    public static Download FridaInject(HostPlatform host)
    {
        var (name, sha256) = host.EmulatorAbi == "arm64-v8a"
            ? ("arm64", "58c79f124ecaec9e1b2993ceb7d8b37aeb7138cf30fd9362316b136bf90865c2")
            : ("x86_64", "afd96e4173156566322efaffe43a83a1fa9954235391d1829a604cb008ff8ddc");
        return new Download($"https://github.com/frida/frida/releases/download/{FridaVersion}/frida-inject-{FridaVersion}-android-{name}.xz", sha256);
    }

    /// <summary>Holds the bridge to Java, which Frida itself no longer carries since version 17. Nothing in it is run on the computer.</summary>
    public static Download FridaTools { get; } = new(
        $"https://files.pythonhosted.org/packages/8d/06/bec2d4c51fbe3c2770f2fb68411368815fa0e8bb30173759d189bb6a0c36/frida_tools-{FridaToolsVersion}-py3-none-any.whl",
        "98c43665a08702c2d100bd942ab0356602481f99767fe9fa398aa423f5814db6");
}

public sealed class Downloader(HttpClient http)
{
    public Task<string> TextAsync(string url, CancellationToken ct) => GuardAsync(url, () => http.GetStringAsync(url, ct), ct);

    /// <summary>Puts the file at <paramref name="target"/>, or nothing at all when it is not what it should be.</summary>
    public async Task FetchAsync(Download what, string target, Action<double>? progress, CancellationToken ct)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(target)!);
        var part = target + ".part";
        try
        {
            var hash = await GuardAsync(what.Url, () => CopyAsync(what, part, progress, ct), ct);
            if (!hash.Equals(what.Hash, StringComparison.OrdinalIgnoreCase))
                throw new ExtractorException(
                    $"{Path.GetFileName(target)} is not the file it should be, so it was not used.",
                    "Try again. If it stays like this, something between this computer and the internet changes downloads, or this app needs an update.");
            File.Move(part, target, overwrite: true);
        }
        finally
        {
            File.Delete(part);
        }
    }

    private async Task<string> CopyAsync(Download what, string part, Action<double>? progress, CancellationToken ct)
    {
        using var response = await http.GetAsync(what.Url, HttpCompletionOption.ResponseHeadersRead, ct);
        response.EnsureSuccessStatusCode();
        var total = response.Content.Headers.ContentLength;
        using var hash = IncrementalHash.CreateHash(what.Hash.Length == 40 ? HashAlgorithmName.SHA1 : HashAlgorithmName.SHA256);
        await using var from = await response.Content.ReadAsStreamAsync(ct);
        await using var to = File.Create(part);
        var buffer = new byte[128 * 1024];
        long done = 0;
        int read;
        while ((read = await from.ReadAsync(buffer, ct)) > 0)
        {
            hash.AppendData(buffer, 0, read);
            await to.WriteAsync(buffer.AsMemory(0, read), ct);
            done += read;
            if (total is > 0) progress?.Invoke((double)done / total.Value);
        }
        return Convert.ToHexString(hash.GetHashAndReset());
    }

    private static async Task<T> GuardAsync<T>(string url, Func<Task<T>> get, CancellationToken ct)
    {
        try
        {
            return await get();
        }
        catch (Exception e) when (e is HttpRequestException or HttpIOException || (e is TaskCanceledException && !ct.IsCancellationRequested))
        {
            throw new ExtractorException($"Could not download from {new Uri(url).Host}: {e.Message}", "Check the internet connection and try again.", e);
        }
    }
}
