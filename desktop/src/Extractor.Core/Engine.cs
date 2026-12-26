using Extractor.Android;
using Extractor.Hooks;
using Extractor.Host;
using Extractor.Keys;
using Extractor.Tools;
using Extractor.TrackerSetup;

namespace Extractor;

/// <summary>All the parts, put together.</summary>
public sealed class Engine
{
    public Engine(ExtractorOptions options, HostPlatform host, IProcessRunner runner, HttpClient http, PhoneSetup.Times? waits = null)
    {
        Options = options;
        Log = new ExtractorLog();
        Tools = new Toolchain(options, host, runner, new Downloader(http), Log);
        Adb = new Adb(runner, () => Tools.AdbPath);
        Emulator = new Emulator(options, runner, Adb, Tools, Log);
        App = new StockApp(options, Log);
        var hooks = new HookRunner(Tools, App, Log);
        Keys = new KeyExtractor(hooks, Log);
        Answerer = new SetupAnswerer(options, hooks, Log);
        Phone = new PhoneSetup(options, Answerer, Log, waits);
    }

    public ExtractorOptions Options { get; }
    public ExtractorLog Log { get; }
    public Toolchain Tools { get; }
    public Adb Adb { get; }
    public Emulator Emulator { get; }
    public StockApp App { get; }
    public KeyExtractor Keys { get; }
    public SetupAnswerer Answerer { get; }
    public PhoneSetup Phone { get; }

    /// <summary>The phones connected to this computer, whatever their state.</summary>
    public async Task<IReadOnlyList<AdbDevice>> PhonesAsync(CancellationToken ct) =>
        [.. (await Adb.DevicesAsync(ct)).Where(device => !device.IsEmulator)];
}
