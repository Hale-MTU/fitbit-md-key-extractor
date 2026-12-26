using System.Net;
using System.Net.Sockets;
using System.Runtime.CompilerServices;
using System.Threading.Channels;
using Extractor.Android.Control;
using Grpc.Core;
using Grpc.Net.Client;

namespace Extractor.Android;

/// <summary>One picture of the screen, from its top left, four bytes a pixel: red, green, blue, alpha.</summary>
public sealed record Frame(int Width, int Height, ReadOnlyMemory<byte> Pixels);

/// <summary>
/// The screen of an emulator that has no window of its own, through the interface Android Studio uses
/// for the same. A password is typed through here: nothing that passes is logged or kept.
/// </summary>
public sealed class EmulatorScreen : IDisposable
{
    private const int Pressed = 1024;

    /// <summary>Linux's number for the Paste key.</summary>
    private const int PasteKey = 135;

    private static readonly TimeSpan KeyPause = TimeSpan.FromMilliseconds(25);
    private static readonly TimeSpan ClipboardPause = TimeSpan.FromMilliseconds(400);

    private readonly GrpcChannel _channel;
    private readonly EmulatorController.EmulatorControllerClient _client;
    private readonly Func<string?> _token;
    private string? _known;
    private readonly Channel<Func<Metadata, Task>> _input = Channel.CreateUnbounded<Func<Metadata, Task>>(new() { SingleReader = true });

    /// <param name="token">Asked until it is known: the emulator writes it down a moment after its start.</param>
    public EmulatorScreen(int port, Func<string?> token)
    {
        _token = token;
        _channel = GrpcChannel.ForAddress($"http://localhost:{port}", new GrpcChannelOptions { MaxReceiveMessageSize = 64 * 1024 * 1024 });
        _client = new EmulatorController.EmulatorControllerClient(_channel);
        _ = PumpInputAsync();
    }

    /// <summary>The device's own size, which touches are given in.</summary>
    public (int Width, int Height) Size { get; set; } = (1080, 2400);

    /// <summary>The screen each time it changes, at most this high, until it is cancelled or the emulator goes.</summary>
    public async IAsyncEnumerable<Frame> FramesAsync(int height, [EnumeratorCancellation] CancellationToken ct)
    {
        // It makes the picture smaller only when it is given both sides.
        var format = new ImageFormat
        {
            Format = ImageFormat.Types.ImgFormat.Rgba8888, Height = (uint)height, Width = (uint)Math.Ceiling((double)height * Size.Width / Size.Height),
        };
        using var call = _client.streamScreenshot(format, Headers(), cancellationToken: ct);
        while (true)
        {
            try
            {
                if (!await call.ResponseStream.MoveNext(ct)) yield break;
            }
            catch (RpcException)
            {
                // Not up yet, or gone. The caller knows which, and asks again.
                yield break;
            }
            var image = call.ResponseStream.Current;
            var (wide, high) = ((int)image.Format.Width, (int)image.Format.Height);
            if (wide > 0 && high > 0 && image.Image_.Length >= wide * high * 4) yield return new Frame(wide, high, image.Image_.Memory);
        }
    }

    /// <param name="x">0 at the left edge, 1 at the right.</param>
    /// <param name="y">0 at the top edge, 1 at the bottom.</param>
    public void Touch(double x, double y, bool down)
    {
        var touch = new Touch
        {
            X = (int)(Math.Clamp(x, 0, 1) * (Size.Width - 1)),
            Y = (int)(Math.Clamp(y, 0, 1) * (Size.Height - 1)),
            Pressure = down ? Pressed : 0,
        };
        Send(headers => _client.sendTouchAsync(new TouchEvent { Touches = { touch } }, headers).ResponseAsync);
    }

    /// <summary>A key by its name on the web, such as Enter, Backspace, GoBack or GoHome.</summary>
    public void Press(string key) =>
        Send(headers => _client.sendKeyAsync(new KeyboardEvent { Key = key, EventType = KeyboardEvent.Types.KeyEventType.Keypress }, headers).ResponseAsync);

    /// <summary>Scrolls with a finger's short way over the screen: the emulator has no wheel for a phone.</summary>
    /// <param name="notches">Of a mouse's wheel. Up is above zero.</param>
    public void Scroll(double x, double y, double notches)
    {
        const int Steps = 6;
        var way = Math.Clamp(notches * 0.08, -0.4, 0.4);
        // Room to move, wherever the pointer is.
        var from = Math.Clamp(y, 0.1 + Math.Max(0, -way), 0.9 - Math.Max(0, way));
        for (var step = 0; step <= Steps; step++)
        {
            Touch(x, from + way * step / Steps, down: true);
            Send(_ => Task.Delay(12));
        }
        Touch(x, from + way, down: false);
    }

    /// <summary>
    /// Writes a text where the cursor is. A single letter is pressed as a key. Anything longer is pasted,
    /// since the emulator loses keys, and with them Shift, when they come fast; and so is a letter that
    /// its American keyboard does not have, such as ñ.
    /// </summary>
    public void Type(string text)
    {
        if (text.Length == 0) return;
        if (IsKey(text))
        {
            Press(text);
            Send(_ => Task.Delay(KeyPause));
            return;
        }
        Send(async headers =>
        {
            await _client.setClipboardAsync(new ClipData { Text = text }, headers);
            await Task.Delay(ClipboardPause);
            await _client.sendKeyAsync(new KeyboardEvent
            {
                CodeType = KeyboardEvent.Types.KeyCodeType.Evdev, KeyCode = PasteKey, EventType = KeyboardEvent.Types.KeyEventType.Keypress,
            }, headers);
            await Task.Delay(ClipboardPause);
            // It may be a password.
            await _client.setClipboardAsync(new ClipData { Text = "" }, headers);
        });
    }

    public void Dispose()
    {
        _input.Writer.TryComplete();
        _channel.Dispose();
    }

    internal static bool IsKey(string text) => text is [>= ' ' and < (char)0x7f];

    internal static int FreePort()
    {
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        return ((IPEndPoint)listener.LocalEndpoint).Port;
    }

    private void Send(Func<Metadata, Task> call) => _input.Writer.TryWrite(call);

    /// <summary>One at a time, so letters and a finger's way over the screen arrive in their order.</summary>
    private async Task PumpInputAsync()
    {
        await foreach (var call in _input.Reader.ReadAllAsync())
        {
            try
            {
                await call(Headers()).WaitAsync(TimeSpan.FromSeconds(5));
            }
            catch (Exception e) when (e is RpcException or TimeoutException or ObjectDisposedException or InvalidOperationException)
            {
                // The emulator is starting or gone, and shows as much.
            }
        }
    }

    private Metadata Headers() => (_known ??= _token()) is { Length: > 0 } token ? new Metadata { { "authorization", $"Bearer {token}" } } : [];
}
