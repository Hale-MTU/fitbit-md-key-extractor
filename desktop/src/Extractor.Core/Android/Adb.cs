using System.Text;
using System.Text.RegularExpressions;
using Extractor.Host;

namespace Extractor.Android;

public enum PhoneState
{
    Ready,

    /// <summary>The phone asks whether to trust this computer, and nobody has said yes.</summary>
    Unauthorized,

    /// <summary>Linux does not let this user at the USB device.</summary>
    NoPermission,

    Offline,
}

public sealed record AdbDevice(string Serial, PhoneState State, string Name)
{
    public bool IsEmulator => Serial.StartsWith("emulator-", StringComparison.Ordinal);
}

public sealed partial class Adb(IProcessRunner runner, Func<string> path)
{
    public async Task<IReadOnlyList<AdbDevice>> DevicesAsync(CancellationToken ct)
    {
        var result = await runner.RunAsync(new Command(path(), "devices", "-l"), ct);
        return result.Ok ? Parse(result.Text) : throw new ExtractorException($"adb does not work.\n{result.Said}");
    }

    public AdbTarget On(string serial) => new(this, serial);

    internal Task<CommandResult> RunAsync(string serial, IReadOnlyList<string> args, byte[]? input, Action<string>? onLine, CancellationToken ct) =>
        runner.RunAsync(new Command(path(), ["-s", serial, .. args]) { Input = input, OnLine = onLine }, ct);

    internal static IReadOnlyList<AdbDevice> Parse(string listing) =>
    [
        // A phone on Wi-Fi can have a space in its serial.
        .. from match in listing.Split('\n').Select(line => DevicePattern().Match(line.Trim()))
           where match.Success
           let serial = match.Groups[1].Value
           let model = ModelPattern().Match(match.Groups[3].Value)
           select new AdbDevice(
               serial,
               match.Groups[2].Value switch
               {
                   "device" => PhoneState.Ready,
                   "unauthorized" or "authorizing" => PhoneState.Unauthorized,
                   "no permissions" => PhoneState.NoPermission,
                   _ => PhoneState.Offline,
               },
               model.Success ? model.Groups[1].Value.Replace('_', ' ') : serial),
    ];

    [GeneratedRegex(@"^(\S.*?)\s+(device|unauthorized|authorizing|no permissions|offline|connecting|recovery|sideload|bootloader|host)\b(.*)$")]
    private static partial Regex DevicePattern();

    [GeneratedRegex(@"\bmodel:(\S+)")]
    private static partial Regex ModelPattern();
}

/// <summary>One phone or emulator.</summary>
public sealed class AdbTarget(Adb adb, string serial)
{
    public string Serial => serial;

    public Task<CommandResult> RunAsync(IReadOnlyList<string> args, CancellationToken ct, byte[]? input = null, Action<string>? onLine = null) =>
        adb.RunAsync(serial, args, input, onLine, ct);

    /// <summary>Runs a line in the device's own shell. What goes into the line has to be safe there: see <see cref="Quote"/>.</summary>
    public Task<CommandResult> ShellAsync(string line, CancellationToken ct, Action<string>? onLine = null) =>
        RunAsync(["shell", line], ct, onLine: onLine);

    /// <summary>What a command writes, byte for byte.</summary>
    public async Task<byte[]> ReadAsync(string line, CancellationToken ct) => (await RunAsync(["exec-out", line], ct)).Output;

    /// <summary>Gives a command its input, byte for byte.</summary>
    public Task<CommandResult> WriteAsync(string line, byte[] input, CancellationToken ct) => RunAsync(["shell", "-T", line], ct, input);

    /// <summary>One word for the device's shell, whatever it holds.</summary>
    public static string Quote(string word) => new StringBuilder("'").Append(word.Replace("'", @"'\''")).Append('\'').ToString();
}
