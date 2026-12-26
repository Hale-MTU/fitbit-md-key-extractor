
namespace Extractor.Android;

/// <param name="Id">What the vendor's servers call it.</param>
public sealed record Tracker(string Id, string Name);

/// <summary>The vendor's own app, on the emulator.</summary>
public sealed class StockApp(ExtractorOptions options, ExtractorLog log)
{
    /// <summary>The app counts the phone's own steps as a device of this name.</summary>
    public const string PhoneItself = "MobileTrack";

    private string Data => $"/data/data/{options.Package}";

    public async Task<bool> IsInstalledAsync(AdbTarget device, CancellationToken ct) => (await PathsAsync(device, ct)).Count > 0;

    /// <summary>Copies the app from a phone that has it. The phone is only read.</summary>
    public async Task<IReadOnlyList<string>> PullAsync(AdbTarget phone, string into, Action<string> progress, CancellationToken ct)
    {
        var paths = await PathsAsync(phone, ct);
        if (paths.Count == 0)
            throw new ExtractorException("The Fitbit app is not on this phone.", "Install it from Google Play on the phone (it is called Google Health now), or pick another phone.");
        log.Write($"Copying the Fitbit app from the phone: {paths.Count} files");
        var files = new List<string>();
        foreach (var path in paths)
        {
            progress($"Copying the app from the phone, {files.Count + 1} of {paths.Count}");
            var file = Path.Combine(into, path[(path.LastIndexOf('/') + 1)..]);
            var result = await phone.RunAsync(["pull", path, file], ct);
            if (!result.Ok) throw new ExtractorException($"The app could not be copied from the phone.\n{result.Said}", "Keep the phone connected and unlocked, and try again.");
            files.Add(file);
        }
        return files;
    }

    public async Task InstallAsync(AdbTarget emulator, IReadOnlyList<string> apks, CancellationToken ct)
    {
        log.Write($"Installing the Fitbit app on the emulator: {apks.Count} files");
        var result = await emulator.RunAsync(["install-multiple", "-r", .. apks], ct);
        if (result.Ok) return;
        throw new ExtractorException($"The Fitbit app could not be installed on the emulator.\n{result.Said}",
            result.Said.Contains("MISSING_SPLIT", StringComparison.Ordinal) || result.Said.Contains("INVALID_APK", StringComparison.Ordinal)
                ? "Pick all of the app's .apk files together: base.apk and every split_config file."
                : null);
    }

    public Task OpenAsync(AdbTarget emulator, CancellationToken ct) =>
        emulator.ShellAsync($"monkey -p {options.Package} -c android.intent.category.LAUNCHER 1", ct);

    /// <summary>The running app's process, started when it is not running.</summary>
    public async Task<int> ProcessAsync(AdbTarget emulator, CancellationToken ct)
    {
        if (await PidAsync() is { } running) return running;
        log.Write("Starting the Fitbit app on the emulator");
        await OpenAsync(emulator, ct);
        // Its own start has to be over before it is asked for anything.
        await Task.Delay(TimeSpan.FromSeconds(10), ct);
        return await PidAsync() ?? throw new ExtractorException("The Fitbit app does not stay open on the emulator.", "Open it there yourself and see what it says.");

        async Task<int?> PidAsync() =>
            int.TryParse((await emulator.ShellAsync($"pidof {options.Package}", ct)).Text.Split(' ')[0], out var pid) ? pid : null;
    }

    public async Task<bool> IsSignedInAsync(AdbTarget emulator, CancellationToken ct) =>
        (await emulator.ShellAsync($"ls {Data}/files/accounts/ 2>/dev/null", ct)).Text.Length > 0;

    /// <summary>The trackers on the account, less the phone itself.</summary>
    public async Task<IReadOnlyList<Tracker>> TrackersAsync(AdbTarget emulator, CancellationToken ct)
    {
        var database = $"{Data}/databases/device_database";
        // Only read, and only when it is there: sqlite3 would make an empty one, and the app would trip over it.
        var result = await emulator.ShellAsync(
            $"[ -f {database} ] && sqlite3 -readonly {database} 'select encodedId||char(124)||deviceName from core_device'", ct);
        return result.Ok ? Parse(result.Text) : [];
    }

    internal static IReadOnlyList<Tracker> Parse(string rows) =>
    [
        .. from row in rows.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
           let cells = row.Split('|', 2)
           where cells.Length == 2 && cells[0].Length > 0 && cells[1] != PhoneItself
           select new Tracker(cells[0], cells[1]),
    ];

    private async Task<IReadOnlyList<string>> PathsAsync(AdbTarget device, CancellationToken ct) =>
    [
        .. (await device.ShellAsync($"pm path {options.Package}", ct)).Text.Split('\n')
            .Where(line => line.StartsWith("package:", StringComparison.Ordinal))
            .Select(line => line["package:".Length..].Trim()),
    ];
}
