using System.Formats.Tar;
using System.IO.Compression;
using System.Text.Json;
using System.Text.RegularExpressions;
using Extractor.Host;

namespace Extractor.Tools;

/// <summary>
/// The Java that Google's SDK tools need. One that is there already is used; otherwise the app gets
/// its own, in its own folder, and the rest of the computer does not notice.
/// </summary>
public sealed partial class Java(ExtractorOptions options, HostPlatform host, IProcessRunner runner, Downloader downloader)
{
    public const int Oldest = 17;

    private string OwnDir => Path.Combine(options.DataDir, "java");

    /// <summary>The path of a Java that works, or null.</summary>
    public async Task<string?> FindAsync(CancellationToken ct)
    {
        var name = host.Exe("java");
        var own = Directory.Exists(OwnDir)
            ? Directory.EnumerateFiles(OwnDir, name, SearchOption.AllDirectories).FirstOrDefault(path => Path.GetFileName(Path.GetDirectoryName(path)) == "bin")
            : null;
        var home = Environment.GetEnvironmentVariable("JAVA_HOME") is { Length: > 0 } set ? Path.Combine(set, "bin", name) : null;
        foreach (var candidate in new[] { own, home, name })
        {
            if (candidate is not null && await VersionAsync(candidate, ct) >= Oldest) return candidate;
        }
        return null;
    }

    public async Task<string> InstallAsync(Action<double>? progress, CancellationToken ct)
    {
        var os = host.Os switch { HostOs.Windows => "windows", HostOs.MacOs => "mac", _ => "linux" };
        var arch = host.EmulatorAbi == "arm64-v8a" ? "aarch64" : "x64";
        var index = await downloader.TextAsync(
            $"https://api.adoptium.net/v3/assets/latest/21/hotspot?os={os}&architecture={arch}&image_type=jre&vendor=eclipse", ct);
        var (what, file) = PackageOf(index);

        var archive = Path.Combine(options.DataDir, file);
        var fresh = OwnDir + ".new";
        try
        {
            await downloader.FetchAsync(what, archive, progress, ct);
            if (Directory.Exists(fresh)) Directory.Delete(fresh, recursive: true);
            Directory.CreateDirectory(fresh);
            if (file.EndsWith(".zip", StringComparison.Ordinal))
            {
                await Task.Run(() => ZipFile.ExtractToDirectory(archive, fresh), ct);
            }
            else
            {
                await using var gzip = new GZipStream(File.OpenRead(archive), CompressionMode.Decompress);
                await TarFile.ExtractToDirectoryAsync(gzip, fresh, overwriteFiles: true, ct);
            }
            if (Directory.Exists(OwnDir)) Directory.Delete(OwnDir, recursive: true);
            Directory.Move(fresh, OwnDir);
        }
        finally
        {
            File.Delete(archive);
        }
        return await FindAsync(ct) ?? throw new ExtractorException("Java was downloaded, but does not start.");
    }

    /// <summary>The download in an answer of Adoptium's index.</summary>
    internal static (Download What, string File) PackageOf(string index)
    {
        using var json = JsonDocument.Parse(index);
        if (json.RootElement.GetArrayLength() == 0) throw new ExtractorException("There is no Java to download for this computer.");
        var package = json.RootElement[0].GetProperty("binary").GetProperty("package");
        return (new Download(package.GetProperty("link").GetString()!, package.GetProperty("checksum").GetString()!),
            Path.GetFileName(package.GetProperty("name").GetString()!));
    }

    private async Task<int> VersionAsync(string java, CancellationToken ct)
    {
        try
        {
            var result = await runner.RunAsync(new Command(java, "-version"), ct);
            return result.Ok ? MajorOf(result.Error + result.Text) : 0;
        }
        catch (ExtractorException)
        {
            return 0;
        }
    }

    internal static int MajorOf(string said) =>
        VersionPattern().Match(said) is { Success: true } match ? int.Parse(match.Groups[1].Value) : 0;

    [GeneratedRegex(@"version ""(\d+)")]
    private static partial Regex VersionPattern();
}
