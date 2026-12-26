using System.Runtime.InteropServices;
using System.Security.Cryptography;
using Extractor.Host;
using Extractor.Tools;

namespace Extractor.Tests;

public sealed class ToolsTests : IDisposable
{
    private static readonly CancellationToken Ct = TestContext.Current.CancellationToken;
    private readonly FakeComputer _computer = new();

    public void Dispose() => _computer.Dispose();

    [Theory]
    [InlineData("openjdk version \"21.0.9\" 2026-10-20 LTS", 21)]
    [InlineData("java version \"1.8.0_402\"", 1)]
    [InlineData("The operation couldn’t be completed. Unable to locate a Java Runtime.", 0)]
    public void ReadsTheVersionOfJava(string said, int major) => Assert.Equal(major, Java.MajorOf(said));

    [Fact]
    public void TakesJavaWithTheChecksumItsPublisherGives()
    {
        var (what, file) = Java.PackageOf("""[{"binary":{"package":{"link":"https://x/y/jre.tar.gz","checksum":"ab12","name":"../jre.tar.gz"}}}]""");

        Assert.Equal(new Download("https://x/y/jre.tar.gz", "ab12"), what);
        Assert.Equal("jre.tar.gz", file);
    }

    [Theory]
    [InlineData(40)]
    [InlineData(64)]
    public async Task KeepsADownloadOnlyWhenItIsWhatItShouldBe(int hashLength)
    {
        byte[] content = [1, 2, 3];
        _computer.Internet["https://x/file"] = content;
        var downloader = new Downloader(new HttpClient(new Internet(content)));
        var target = Path.Combine(_computer.Folder, "file");
        var hash = Convert.ToHexString(hashLength == 40 ? SHA1.HashData(content) : SHA256.HashData(content));
        double done = 0;

        await Assert.ThrowsAsync<ExtractorException>(() => downloader.FetchAsync(new Download("https://x/file", new string('0', hashLength)), target, null, Ct));
        Assert.Empty(Directory.GetFiles(_computer.Folder));

        await downloader.FetchAsync(new Download("https://x/file", hash), target, fraction => done = fraction, Ct);
        Assert.Equal(content, await File.ReadAllBytesAsync(target, Ct));
        Assert.Equal(1, done);
    }

    [Fact]
    public async Task SaysWhatIsMissingAndWhatIsThere()
    {
        Assert.Equal(
            [ToolState.Later, ToolState.Ready, ToolState.Missing, ToolState.Missing, ToolState.Missing, ToolState.Missing],
            (await _computer.Engine.Tools.CheckAsync(Ct)).Select(tool => tool.State));

        _computer.InstallTools();
        Assert.All(await _computer.Engine.Tools.CheckAsync(Ct), tool => Assert.Equal(ToolState.Ready, tool.State));
    }

    [Theory]
    [InlineData(HostOs.Linux, Architecture.X64, true, "x86_64")]
    [InlineData(HostOs.Windows, Architecture.X64, true, "x86_64")]
    [InlineData(HostOs.MacOs, Architecture.Arm64, true, "arm64-v8a")]
    [InlineData(HostOs.Linux, Architecture.Arm64, false, "arm64-v8a")]
    [InlineData(HostOs.Windows, Architecture.Arm64, false, "arm64-v8a")]
    public void KnowsWhichComputersCanRunTheEmulator(HostOs os, Architecture arch, bool supported, string abi)
    {
        var host = new HostPlatform(os, arch);

        Assert.Equal(supported, host.IsSupported);
        Assert.Equal(abi, host.EmulatorAbi);
    }

    [Fact]
    public void GoesByTheVariablesOfTheScripts()
    {
        var set = new Dictionary<string, string> { ["SDK_ROOT"] = "/sdk", ["ANDROID_HOME"] = "/other", ["AVD_NAME"] = "mine", ["SETUP_APPS"] = "a.b c.d", ["EXTRACTOR_DATA"] = _computer.Folder };
        var options = ExtractorOptions.FromEnvironment(_computer.Host, set.GetValueOrDefault);

        Assert.Equal(("/sdk", "mine"), (options.SdkRoot, options.AvdName));
        Assert.Equal(["a.b", "c.d"], options.SetupApps);
        Assert.Equal("system-images;android-35;google_apis;x86_64", options.SystemImage);
    }

    [Fact]
    public void RemembersTheFolderThatWasChosen()
    {
        var set = new Dictionary<string, string> { ["EXTRACTOR_DATA"] = _computer.Folder, ["ANDROID_HOME"] = "/other" };

        ExtractorOptions.FromEnvironment(_computer.Host, set.GetValueOrDefault).ChooseSdkRoot("/big disk/sdk");

        Assert.Equal("/big disk/sdk", ExtractorOptions.FromEnvironment(_computer.Host, set.GetValueOrDefault).SdkRoot);
    }

    private sealed class Internet(byte[] content) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct) =>
            Task.FromResult(new HttpResponseMessage { Content = new ByteArrayContent(content) });
    }
}
