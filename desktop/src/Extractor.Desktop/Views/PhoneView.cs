using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Input.Platform;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Extractor.Android;

namespace Extractor.Desktop.Views;

/// <summary>The emulator's screen: shows it, and passes on the pointer and the keyboard.</summary>
public sealed class PhoneView : Control
{
    private const int PictureHeight = 1200;
    private const double Corner = 18;

    public static readonly StyledProperty<EmulatorScreen?> ScreenProperty = AvaloniaProperty.Register<PhoneView, EmulatorScreen?>(nameof(Screen));

    /// <summary>Names of the web, which the emulator goes by.</summary>
    private static readonly Dictionary<Key, string> Keys = new()
    {
        [Key.Enter] = "Enter", [Key.Back] = "Backspace", [Key.Delete] = "Delete", [Key.Tab] = "Tab", [Key.Escape] = "GoBack",
        [Key.Left] = "ArrowLeft", [Key.Right] = "ArrowRight", [Key.Up] = "ArrowUp", [Key.Down] = "ArrowDown", [Key.Home] = "Home", [Key.End] = "End",
    };

    private WriteableBitmap? _picture;
    private CancellationTokenSource? _watching;
    private bool _isTouching;

    static PhoneView()
    {
        FocusableProperty.OverrideDefaultValue<PhoneView>(true);
        AffectsRender<PhoneView>(IsFocusedProperty);
    }

    public EmulatorScreen? Screen
    {
        get => GetValue(ScreenProperty);
        set => SetValue(ScreenProperty, value);
    }

    /// <summary>Pastes the computer's clipboard on the phone, where its cursor is.</summary>
    public async Task PasteAsync()
    {
        if (TopLevel.GetTopLevel(this)?.Clipboard is { } clipboard && await clipboard.TryGetTextAsync() is { Length: > 0 } text) Screen?.Type(text);
        Focus();
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == ScreenProperty) Watch();
    }

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        Watch();
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnDetachedFromVisualTree(e);
        _watching?.Cancel();
    }

    /// <summary>As large as fits in the phone's own shape.</summary>
    protected override Size MeasureOverride(Size available)
    {
        var size = Screen?.Size ?? (1080, 2400);
        var shape = (double)size.Width / size.Height;
        var height = Math.Min(available.Height, available.Width / shape);
        if (double.IsInfinity(height)) height = 700;
        return new Size(height * shape, height);
    }

    public override void Render(DrawingContext context)
    {
        var area = new Rect(Bounds.Size);
        using (context.PushClip(new RoundedRect(area, Corner)))
        {
            context.FillRectangle(Brushes.Black, area);
            if (_picture is not null) context.DrawImage(_picture, area);
        }
        if (IsFocused) context.DrawRectangle(null, new Pen(this.FindResource(ActualThemeVariant, "AccentBrush") as IBrush, 2), new RoundedRect(area.Deflate(1), Corner));
    }

    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        base.OnPointerPressed(e);
        Focus();
        if (!e.GetCurrentPoint(this).Properties.IsLeftButtonPressed) return;
        e.Pointer.Capture(this);
        _isTouching = true;
        Touch(e, down: true);
        e.Handled = true;
    }

    protected override void OnPointerMoved(PointerEventArgs e)
    {
        base.OnPointerMoved(e);
        if (_isTouching) Touch(e, down: true);
    }

    protected override void OnPointerReleased(PointerReleasedEventArgs e)
    {
        base.OnPointerReleased(e);
        if (!_isTouching) return;
        _isTouching = false;
        Touch(e, down: false);
        e.Pointer.Capture(null);
    }

    protected override void OnPointerCaptureLost(PointerCaptureLostEventArgs e)
    {
        base.OnPointerCaptureLost(e);
        if (!_isTouching) return;
        // Never leaves a finger on the phone.
        _isTouching = false;
        Screen?.Touch(0.5, 0.5, down: false);
    }

    protected override void OnPointerWheelChanged(PointerWheelEventArgs e)
    {
        base.OnPointerWheelChanged(e);
        var at = e.GetPosition(this);
        Screen?.Scroll(at.X / Bounds.Width, at.Y / Bounds.Height, e.Delta.Y);
        e.Handled = true;
    }

    protected override void OnTextInput(TextInputEventArgs e)
    {
        base.OnTextInput(e);
        if (e.Text is not { Length: > 0 } text || char.IsControl(text[0])) return;
        Screen?.Type(text);
        e.Handled = true;
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        var command = e.KeyModifiers.HasFlag(KeyModifiers.Control) || e.KeyModifiers.HasFlag(KeyModifiers.Meta);
        if ((command && e.Key == Key.V) || (e.KeyModifiers == KeyModifiers.Shift && e.Key == Key.Insert))
        {
            _ = PasteAsync();
            e.Handled = true;
        }
        // Shift and Tab still lead out of the phone, for whoever has no mouse.
        else if (e.KeyModifiers == KeyModifiers.None && Keys.TryGetValue(e.Key, out var name))
        {
            Screen?.Press(name);
            e.Handled = true;
        }
    }

    private void Touch(PointerEventArgs e, bool down)
    {
        var at = e.GetPosition(this);
        Screen?.Touch(at.X / Bounds.Width, at.Y / Bounds.Height, down);
    }

    private void Watch()
    {
        _watching?.Cancel();
        _watching = null;
        _picture = null;
        InvalidateMeasure();
        InvalidateVisual();
        if (Screen is not { } screen || !this.IsAttachedToVisualTree()) return;
        _watching = new CancellationTokenSource();
        _ = Task.Run(() => WatchAsync(screen, _watching.Token));
    }

    private async Task WatchAsync(EmulatorScreen screen, CancellationToken ct)
    {
        try
        {
            while (!ct.IsCancellationRequested)
            {
                await foreach (var frame in screen.FramesAsync(PictureHeight, ct))
                {
                    // Waits until it is drawn: a slow window gets fewer pictures, not older ones.
                    await Dispatcher.UIThread.InvokeAsync(() => Draw(frame, ct), DispatcherPriority.Render);
                }
                // The emulator is not up yet.
                await Task.Delay(TimeSpan.FromSeconds(0.5), ct);
            }
        }
        catch (Exception e) when (e is OperationCanceledException or ObjectDisposedException)
        {
            // Another screen, or none.
        }
    }

    internal void Draw(Frame frame, CancellationToken ct)
    {
        if (ct.IsCancellationRequested) return;
        var size = new PixelSize(frame.Width, frame.Height);
        if (_picture?.PixelSize != size)
        {
            _picture = new WriteableBitmap(size, new Vector(96, 96), PixelFormat.Rgba8888, AlphaFormat.Opaque);
        }
        using (var target = _picture.Lock())
        {
            var pixels = MemoryMarshal.TryGetArray(frame.Pixels, out var there) ? there : new ArraySegment<byte>(frame.Pixels.ToArray());
            var row = frame.Width * 4;
            for (var y = 0; y < frame.Height; y++) Marshal.Copy(pixels.Array!, pixels.Offset + y * row, target.Address + y * target.RowBytes, row);
        }
        InvalidateVisual();
    }
}
