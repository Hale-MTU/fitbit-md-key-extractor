using System.Diagnostics;
using System.Text;

namespace Extractor.Host;

/// <param name="Input">What the program reads on its input, which is then closed.</param>
public sealed record Command(string File, params IReadOnlyList<string> Args)
{
    public byte[]? Input { get; init; }

    public IReadOnlyDictionary<string, string> Environment { get; init; } = new Dictionary<string, string>();

    /// <summary>Called for each line as it comes, from both outputs. A line redrawn in place counts as one too.</summary>
    public Action<string>? OnLine { get; init; }
}

public sealed record CommandResult(int ExitCode, byte[] Output, string Error)
{
    public bool Ok => ExitCode == 0;

    public string Text => Encoding.UTF8.GetString(Output).Replace("\r", "").Trim();

    /// <summary>The last of what the program said, for a message.</summary>
    public string Said
    {
        get
        {
            var lines = (Text + "\n" + Error.Replace("\r", "\n")).Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
            return string.Join("\n", lines.TakeLast(6));
        }
    }
}

public interface IRunningProcess
{
    Task<int> Exited { get; }

    void Kill();
}

public interface IProcessRunner
{
    /// <summary>Runs a program to its end. Cancelling kills it, with all it started.</summary>
    Task<CommandResult> RunAsync(Command command, CancellationToken ct = default);

    /// <summary>Starts a program that stays, such as the emulator.</summary>
    IRunningProcess Start(Command command);
}

public sealed class ProcessRunner : IProcessRunner
{
    // adb's first call leaves a server behind that can hold on to the caller's pipes, so their end is
    // not waited for much longer than the program itself.
    private static readonly TimeSpan PipeGrace = TimeSpan.FromSeconds(2);

    public async Task<CommandResult> RunAsync(Command command, CancellationToken ct = default)
    {
        using var process = Launch(command);
        var output = new MemoryStream();
        var error = new MemoryStream();
        var pumps = Task.WhenAll(
            PumpAsync(process.StandardOutput.BaseStream, output, command.OnLine),
            PumpAsync(process.StandardError.BaseStream, error, command.OnLine));
        try
        {
            var feeding = FeedAsync(process, command.Input);
            await process.WaitForExitAsync(ct);
            await feeding.WaitAsync(PipeGrace, ct).ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
        }
        catch (OperationCanceledException)
        {
            KillTree(process);
            throw;
        }
        await pumps.WaitAsync(PipeGrace, CancellationToken.None).ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
        lock (output) lock (error)
            return new CommandResult(process.ExitCode, output.ToArray(), Encoding.UTF8.GetString(error.ToArray()));
    }

    public IRunningProcess Start(Command command)
    {
        var process = Launch(command);
        _ = PumpAsync(process.StandardOutput.BaseStream, null, command.OnLine);
        _ = PumpAsync(process.StandardError.BaseStream, null, command.OnLine);
        process.StandardInput.Close();
        return new Running(process);
    }

    private static Process Launch(Command command)
    {
        var info = new ProcessStartInfo(command.File)
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
        };
        foreach (var arg in command.Args) info.ArgumentList.Add(arg);
        foreach (var (name, value) in command.Environment) info.Environment[name] = value;
        try
        {
            return Process.Start(info) ?? throw new InvalidOperationException("no process");
        }
        catch (Exception e) when (e is System.ComponentModel.Win32Exception or InvalidOperationException)
        {
            throw new ExtractorException($"Could not start {Path.GetFileName(command.File)}: {e.Message}", inner: e);
        }
    }

    private static async Task FeedAsync(Process process, byte[]? input)
    {
        try
        {
            if (input is not null) await process.StandardInput.BaseStream.WriteAsync(input);
            process.StandardInput.Close();
        }
        catch (IOException)
        {
            // It had read enough and left.
        }
    }

    private static async Task PumpAsync(Stream from, MemoryStream? to, Action<string>? onLine)
    {
        var buffer = new byte[16 * 1024];
        var line = new MemoryStream();
        try
        {
            int read;
            while ((read = await from.ReadAsync(buffer).ConfigureAwait(false)) > 0)
            {
                if (to is not null) lock (to) to.Write(buffer, 0, read);
                if (onLine is null) continue;
                foreach (var b in buffer.AsSpan(0, read))
                {
                    if (b is (byte)'\n' or (byte)'\r') Flush();
                    else line.WriteByte(b);
                }
            }
            if (onLine is not null) Flush();
        }
        catch (Exception e) when (e is IOException or ObjectDisposedException or OperationCanceledException)
        {
            // The process is gone.
        }

        void Flush()
        {
            if (line.Length == 0) return;
            var text = Encoding.UTF8.GetString(line.GetBuffer(), 0, (int)line.Length).Trim();
            line.SetLength(0);
            if (text.Length > 0) onLine!(text);
        }
    }

    private static void KillTree(Process process)
    {
        try
        {
            process.Kill(entireProcessTree: true);
        }
        catch (Exception e) when (e is InvalidOperationException or System.ComponentModel.Win32Exception or AggregateException)
        {
            // Already gone.
        }
    }

    private sealed class Running(Process process) : IRunningProcess
    {
        public Task<int> Exited { get; } = ExitOf(process);

        public void Kill() => KillTree(process);

        private static async Task<int> ExitOf(Process process)
        {
            await process.WaitForExitAsync();
            return process.ExitCode;
        }
    }
}
