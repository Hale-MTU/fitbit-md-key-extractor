using System.Text;
using System.Text.Json;
using Extractor.Android;
using Extractor.Tools;

namespace Extractor.Hooks;

/// <summary>
/// Runs one of the hooks of <c>frida/</c> inside the stock app. Frida itself runs on the emulator, so
/// nothing of it is needed on the computer.
/// </summary>
public sealed class HookRunner(Toolchain tools, StockApp app, ExtractorLog log)
{
    private const string Dir = "/data/local/tmp/fitbit-md-extractor";
    private const string LastMessage = "ALLDONE";

    /// <summary>The text of a hook, as it is in the repository.</summary>
    public static string Template(string name)
    {
        using var reader = new StreamReader(typeof(HookRunner).Assembly.GetManifestResourceStream(name)!);
        return reader.ReadToEnd();
    }

    /// <summary>
    /// Runs a hook to its last message, and returns what it said, each message cut at its bars.
    /// What it says can be a key, so none of it is logged.
    /// </summary>
    public async Task<IReadOnlyList<string[]>> RunAsync(AdbTarget emulator, string hook, TimeSpan limit, CancellationToken ct)
    {
        var inject = await PutFridaAsync(emulator, ct);
        var pid = await app.ProcessAsync(emulator, ct);
        var script = $"{Dir}/hook-{Guid.NewGuid():N}.js";
        // Since Frida 17 a script has to bring the bridge to Java itself.
        var source = $"{await File.ReadAllTextAsync(tools.JavaBridgePath, ct)}\nObject.defineProperty(globalThis, 'Java', {{ value: bridge }});\n{hook}";

        var messages = new List<string[]>();
        var other = new List<string>();
        var done = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        int? injectPid = null;
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(ct);
        try
        {
            // The hook can carry a tracker's request: written from memory, and never to this computer's disk.
            var written = await emulator.WriteAsync($"umask 077; cat > {script}", Encoding.UTF8.GetBytes(source), ct);
            if (!written.Ok) throw new ExtractorException($"The emulator did not take the hook.\n{written.Said}");

            // With a terminal (-tt): without one, Frida keeps what the hook says to itself until it ends.
            var running = emulator.RunAsync(["shell", "-tt", $"echo pid $$; exec {inject} -p {pid} -s {script}"], stop.Token, onLine: Take);
            var first = await Task.WhenAny(done.Task, running, Task.Delay(limit, ct));
            ct.ThrowIfCancellationRequested();
            if (first == running) await running;
            lock (messages)
            {
                if (done.Task.IsCompletedSuccessfully) return [.. messages];
                var said = string.Join("\n", other.TakeLast(4));
                throw new ExtractorException(first == running
                    ? $"The hook did not run in the Fitbit app.\n{said}"
                    : $"The Fitbit app did not answer within {limit.TotalSeconds:0} seconds.\n{said}",
                    "In the emulator, check that the app is open, signed in and online. Then try again.");
            }
        }
        finally
        {
            // Asked to end, Frida takes its hook out of the app again.
            var kill = injectPid is { } own ? $"kill {own} 2>/dev/null; " : "";
            using var tidy = new CancellationTokenSource(TimeSpan.FromSeconds(10));
            try
            {
                await emulator.ShellAsync($"{kill}rm -f {script}", tidy.Token);
            }
            catch (OperationCanceledException)
            {
                // The emulator is gone, and the script with it.
            }
            await stop.CancelAsync();
        }

        void Take(string line)
        {
            lock (messages)
            {
                if (line.StartsWith("pid ", StringComparison.Ordinal) && int.TryParse(line.AsSpan(4), out var own))
                {
                    injectPid = own;
                }
                else if (MessageOf(line) is { } message)
                {
                    if (message == LastMessage) done.TrySetResult();
                    else messages.Add(message.Split('|'));
                }
                else
                {
                    other.Add(line);
                }
            }
        }
    }

    /// <summary>What a script sent, or null for anything else Frida writes.</summary>
    internal static string? MessageOf(string line)
    {
        if (!line.StartsWith('{')) return null;
        try
        {
            using var json = JsonDocument.Parse(line);
            return json.RootElement.TryGetProperty("type", out var type) && type.GetString() == "send"
                && json.RootElement.TryGetProperty("payload", out var payload) && payload.ValueKind == JsonValueKind.String
                ? payload.GetString()
                : null;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private async Task<string> PutFridaAsync(AdbTarget emulator, CancellationToken ct)
    {
        var path = $"{Dir}/{Path.GetFileName(tools.FridaInjectPath)}";
        var size = new FileInfo(tools.FridaInjectPath) is { Exists: true } file
            ? file.Length
            : throw new ExtractorException("Frida is missing.", "Go back to the tools and install them.");
        if ((await emulator.ShellAsync($"stat -c %s {path} 2>/dev/null", ct)).Text != size.ToString())
        {
            log.Write("Copying Frida to the emulator");
            await emulator.ShellAsync($"mkdir -p {Dir} && chmod 700 {Dir}", ct);
            var pushed = await emulator.RunAsync(["push", tools.FridaInjectPath, path], ct);
            if (!pushed.Ok) throw new ExtractorException($"Frida could not be copied to the emulator.\n{pushed.Said}");
        }
        await emulator.ShellAsync($"chmod 700 {path}", ct);
        return path;
    }
}
