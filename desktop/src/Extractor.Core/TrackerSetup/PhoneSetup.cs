using System.Security.Cryptography;
using System.Text.RegularExpressions;
using Extractor.Android;

namespace Extractor.TrackerSetup;

/// <summary>
/// Ends a tracker's setup with an app on the phone that takes part, with no file to carry. The app
/// does so through a content provider, <c>&lt;package&gt;.fitbit.setup</c>, that only adb can reach:
/// call <c>start [again]</c>, <c>status</c>, <c>answered &lt;sha256&gt;</c>; read <c>/request</c>; write <c>/answer</c>.
/// </summary>
public sealed partial class PhoneSetup(ExtractorOptions options, SetupAnswerer answerer, ExtractorLog log, PhoneSetup.Times? waits = null)
{
    /// <param name="Pause">Between two looks at how far the phone is.</param>
    public sealed record Times(TimeSpan Pause, TimeSpan ForRequest, TimeSpan ForTracker);

    private readonly Times _waits = waits ?? new Times(TimeSpan.FromSeconds(0.5), TimeSpan.FromSeconds(120), TimeSpan.FromSeconds(240));

    /// <param name="again">For a tracker that is set up already: only sets its clock.</param>
    public async Task RunAsync(AdbTarget phone, AdbTarget emulator, Tracker tracker, bool again, Action<string> progress, CancellationToken ct)
    {
        // Before the tracker is asked: its clock is set to when the answer was made.
        progress("Checking the Fitbit app on the emulator");
        await answerer.CheckAsync(emulator, tracker, ct);

        var authority = await BeginAsync(phone, again, ct);
        progress("The phone reads the tracker's request. Keep the tracker close");
        await UntilAsync(phone, authority, _waits.ForRequest, ct, "WAITING");
        var request = await phone.ReadAsync($"content read --uri content://{authority}/request", ct);

        progress("Google's servers answer the request");
        var answer = await answerer.AnswerAsync(emulator, tracker, request, ct);

        progress("The phone writes the answer to the tracker. Keep it close");
        await phone.WriteAsync($"content write --uri content://{authority}/answer", answer, ct);
        if (await CallAsync(phone, authority, $"answered --arg {Convert.ToHexStringLower(SHA256.HashData(answer))}", ct) != "TAKEN")
            throw new ExtractorException("The answer did not reach the phone whole.", "Try again.");
        if (await UntilAsync(phone, authority, _waits.ForTracker, ct, "DONE", "STILL_WAITING") != "DONE")
            throw new ExtractorException("The tracker took the answer, but shares no measurements yet.", "Look at its screen, and open it in the app on your phone.");
        log.Write("The tracker is set up");
    }

    private async Task<string> BeginAsync(AdbTarget phone, bool again, CancellationToken ct)
    {
        string? said = null;
        foreach (var app in options.SetupApps)
        {
            var authority = $"{app}.fitbit.setup";
            if (await CallAsync(phone, authority, "status", ct) is null) continue;
            said = await CallAsync(phone, authority, again ? "start --arg again" : "start", ct);
            if (said is "STARTED" or "BUSY")
            {
                log.Write($"{app} takes part ({said})");
                return authority;
            }
        }
        throw said switch
        {
            "NO_TRACKER" => new ExtractorException("No tracker in the app on your phone waits for its setup.", "Pair the tracker there with its key, and open its screen once. For a tracker that is set up already, choose to set only its clock."),
            "SEVERAL" => new ExtractorException("It could be more than one of the trackers in the app on your phone.", "Switch the others off there, and try again."),
            _ => new ExtractorException("No app on the phone takes part in this.", "It needs OpenWatch, in a version that supports Fitbit trackers. With another app, use the files instead."),
        };
    }

    private async Task<string> UntilAsync(AdbTarget phone, string authority, TimeSpan limit, CancellationToken ct, params string[] steps)
    {
        var until = DateTime.UtcNow + limit;
        while (true)
        {
            var step = await CallAsync(phone, authority, "status", ct);
            if (step is not null && steps.Contains(step)) return step;
            if (step == "FAILED")
                throw new ExtractorException("The app on the phone could not go on with the tracker.", "Keep the tracker close to the phone, and try again.");
            if (DateTime.UtcNow > until)
                throw new ExtractorException($"The app on the phone is still at “{step ?? "no answer"}” after {limit.TotalSeconds:0} seconds.", "Keep the phone unlocked and the tracker close, and try again.");
            await Task.Delay(_waits.Pause, ct);
        }
    }

    /// <summary>What the app says, or null when it has no such provider.</summary>
    private static async Task<string?> CallAsync(AdbTarget phone, string authority, string method, CancellationToken ct) =>
        ResultPattern().Match((await phone.ShellAsync($"content call --uri content://{authority} --method {method}", ct)).Text) is { Success: true } match
            ? match.Groups[1].Value
            : null;

    [GeneratedRegex(@"^Result: Bundle\[\{result=([A-Z_]+)\}\]", RegexOptions.Multiline)]
    private static partial Regex ResultPattern();
}
