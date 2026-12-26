using System.Text.RegularExpressions;
using Extractor.Android;
using Extractor.Hooks;

namespace Extractor.TrackerSetup;

/// <summary>
/// Has the vendor's servers answer the request of a tracker that was reset, through the stock app:
/// what 60_answer_setup.sh does. The request is what the tracker gives at GET /sync/dump, and the
/// answer what it takes at PUT /sync/response, both byte for byte.
/// </summary>
public sealed partial class SetupAnswerer(ExtractorOptions options, HookRunner hooks, ExtractorLog log)
{
    /// <summary>Checks that the stock app has what this needs. Sends nothing.</summary>
    public async Task CheckAsync(AdbTarget emulator, Tracker tracker, CancellationToken ct)
    {
        await RunAsync(emulator, tracker, "check"u8.ToArray(), dryRun: true, ct);
        log.Write("The Fitbit app can answer a tracker's request. Nothing was sent");
    }

    public async Task<byte[]> AnswerAsync(AdbTarget emulator, Tracker tracker, byte[] request, CancellationToken ct)
    {
        if (request.Length == 0) throw new ExtractorException("The request is empty.", "Save it from the app on your phone again.");
        log.Write($"Sending the tracker's request, {request.Length} bytes, with the Fitbit app");
        var said = await RunAsync(emulator, tracker, request, dryRun: false, ct);
        var (file, length) = AnswerOf(said, options.Package);

        var answer = await emulator.ReadAsync($"cat {AdbTarget.Quote(file)}", ct);
        if (answer.Length != length)
            throw new ExtractorException("The answer was cut short on its way out of the emulator.", "Save a new request on the phone, and try again.");
        await emulator.ShellAsync($"rm -f {AdbTarget.Quote(file)}", ct);
        log.Write($"Answered: {answer.Length} bytes");
        return answer;
    }

    private async Task<IReadOnlyList<string[]>> RunAsync(AdbTarget emulator, Tracker tracker, byte[] request, bool dryRun, CancellationToken ct)
    {
        if (!NamePattern().IsMatch(tracker.Name)) throw new ExtractorException($"“{tracker.Name}” has characters that a tracker's name does not have.");
        var hook = HookRunner.Template("setup.template.js")
            .Replace("'__REQUEST_B64__';", $"'{Convert.ToBase64String(request)}';")
            .Replace("'__NAME__';", $"'{tracker.Name}';")
            .Replace("= __DRY_RUN__;", dryRun ? "= true;" : "= false;");
        var said = await hooks.RunAsync(emulator, hook, TimeSpan.FromSeconds(90), ct);
        var error = said.FirstOrDefault(message => message[0] == "ERR");
        if (error is not null)
            throw new ExtractorException($"The Fitbit app did not get an answer: {string.Join('|', error.Skip(1))}",
                "In the emulator, check that the app is signed in and online. Then try again.");
        if (said.All(message => message[0] != "READY")) throw new ExtractorException("The hook did not run in the Fitbit app.");
        return said;
    }

    /// <summary>Where the app put the answer. Only its own cache is believed: the file is read and deleted as root.</summary>
    internal static (string File, int Length) AnswerOf(IReadOnlyList<string[]> said, string package)
    {
        if (said.FirstOrDefault(message => message[0] == "ANSWER") is not [_, var file, var size] || !int.TryParse(size, out var length))
            throw new ExtractorException("The Fitbit app did not say where the answer is.");
        var name = file[(file.LastIndexOf('/') + 1)..];
        if (name is "" or ".." || (file != $"/data/user/0/{package}/cache/{name}" && file != $"/data/data/{package}/cache/{name}"))
            throw new ExtractorException("The Fitbit app put the answer in an unexpected place.");
        return length > 0 ? (file, length) : throw new ExtractorException("The answer is empty.", "Save a new request on the phone, and try again.");
    }

    [GeneratedRegex(@"^[A-Za-z0-9 ._-]+$")]
    private static partial Regex NamePattern();
}
