using System.Text.Json;
using Extractor.Android;
using Extractor.Hooks;

namespace Extractor.Keys;

/// <summary>Has the stock app fetch its account's keys, and reads them as it does.</summary>
public sealed class KeyExtractor(HookRunner hooks, ExtractorLog log)
{
    private const string MobileData = "MOBILE_DATA";

    public async Task<IReadOnlyList<TrackerKeys>> ExtractAsync(AdbTarget emulator, IReadOnlyList<Tracker> trackers, CancellationToken ct)
    {
        log.Write($"Asking the Fitbit app for the keys of {trackers.Count} tracker(s)");
        var ids = JsonSerializer.Serialize(trackers.Select(tracker => new[] { tracker.Id, tracker.Name }));
        var said = await hooks.RunAsync(emulator, HookRunner.Template("extract.template.js").Replace("= __IDS_JSON__;", $"= {ids};"), TimeSpan.FromSeconds(60), ct);
        var found = Read(said, trackers);
        log.Write($"Keys found: {found.Sum(one => one.Keys.Count)}");
        return found;
    }

    internal static IReadOnlyList<TrackerKeys> Read(IReadOnlyList<string[]> messages, IReadOnlyList<Tracker> trackers)
    {
        var keys = trackers.ToDictionary(tracker => tracker.Id, _ => new List<MdKey>());
        List<MdKey>? current = null;
        string? failure = null;
        foreach (var message in messages)
        {
            switch (message)
            {
                case ["DEV", var id, ..]:
                    current = keys.GetValueOrDefault(id);
                    break;
                // The app parses a key more than once.
                case ["KEY", MobileData, var id, var secret] when MdKey.From(id, secret) is { } key && current?.Contains(key) == false:
                    current.Add(key);
                    break;
                case ["FAIL", _, .. var why]:
                    failure = string.Join('|', why);
                    break;
                case ["ERR", .. var why]:
                    throw new ExtractorException($"The Fitbit app is not built the way this app knows it: {string.Join('|', why)}",
                        "It may be a newer version than this app was made for. Look for an update of this app.");
            }
        }
        if (keys.Values.All(list => list.Count == 0))
            throw new ExtractorException(failure is null ? "The account has no key for this tracker." : $"The Fitbit app could not get the key: {failure}",
                failure is null
                    ? "Open the Fitbit app on your phone, let it sync with the tracker, and try again."
                    : "In the emulator, check that the app is signed in and online. Then try again.");
        return [.. trackers.Select(tracker => new TrackerKeys(tracker, keys[tracker.Id]))];
    }
}
