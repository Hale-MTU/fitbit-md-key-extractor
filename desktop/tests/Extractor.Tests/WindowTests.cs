using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Extractor.Desktop;
using Extractor.Desktop.ViewModels;
using Extractor.Desktop.Views;
using Extractor.Tests;

[assembly: AvaloniaTestApplication(typeof(TestApp))]

namespace Extractor.Tests;

public static class TestApp
{
    public static AppBuilder BuildAvaloniaApp() =>
        AppBuilder.Configure<App>().UseSkia().WithInterFont().UseHeadless(new AvaloniaHeadlessPlatformOptions { UseHeadlessDrawing = false });
}

internal sealed class FakeShell : IShell
{
    public List<string> Files { get; } = [];
    public Dictionary<string, byte[]> Saved { get; } = [];
    public string? Clipboard { get; private set; }

    public Task<IReadOnlyList<string>> PickFilesAsync(string title, string kind, string pattern, bool several) => Task.FromResult<IReadOnlyList<string>>(Files);

    public Task<string?> PickFolderAsync(string title, string start) => Task.FromResult<string?>(null);

    public Task<bool> SaveAsync(string title, string name, byte[] content)
    {
        Saved[name] = content;
        return Task.FromResult(true);
    }

    public Task CopyAsync(string text)
    {
        Clipboard = text;
        return Task.CompletedTask;
    }

    public Task OpenLinkAsync(string url) => Task.CompletedTask;

    public void Post(Action action) => Dispatcher.UIThread.Post(action);
}

/// <summary>Both paths, through the real window.</summary>
public sealed class WindowTests : IDisposable
{
    private readonly FakeComputer _computer = new();
    private readonly FakeShell _shell = new();
    private readonly MainViewModel _main;
    private readonly MainWindow _window;

    public WindowTests()
    {
        _main = new MainViewModel(new StepContext(_computer.Engine, _shell) { Pause = TimeSpan.FromMilliseconds(20) });
        _window = new MainWindow { DataContext = _main };
        _window.Show();
    }

    public void Dispose()
    {
        _main.GoHomeCommand.Execute(null);
        _computer.Dispose();
    }

    [AvaloniaFact]
    public async Task GetsTheKeyAndStopsOnlyWhereThePersonIsNeeded()
    {
        _computer.InstallTools();

        await _main.GetKeyCommand.ExecuteAsync(null);
        Assert.IsType<TrackerStep>(_main.Current);
        await _main.ContinueCommand.ExecuteAsync(null);

        var step = Assert.IsType<KeyStep>(_main.Current);
        Assert.Contains($"MD-1234ABCD-00000000:{FakeComputer.Mobile}", TextOnScreen());
        await step.CopyCommand.ExecuteAsync(null);
        await step.SaveCommand.ExecuteAsync(null);
        Assert.Equal($"MD-1234ABCD-00000000:{FakeComputer.Mobile}", _shell.Clipboard);
        Assert.StartsWith("# device Charge 6", System.Text.Encoding.UTF8.GetString(_shell.Saved["md_keys.txt"]));

        await _main.ContinueCommand.ExecuteAsync(null);
        Assert.True(_main.IsHome);
    }

    [AvaloniaFact]
    public async Task InstallsNothingBeforeTheLicenceIsAccepted()
    {
        await _main.FinishSetupCommand.ExecuteAsync(null);

        var step = Assert.IsType<ToolsStep>(_main.Current);
        Assert.True(step.IsMissing);
        Assert.False(step.CanContinue);
        Assert.False(step.InstallCommand.CanExecute(null));
        step.IsLicenceAccepted = true;
        Assert.True(step.InstallCommand.CanExecute(null));

        // There is no internet here.
        await step.InstallCommand.ExecuteAsync(null);
        Assert.Contains("Could not download", TextOnScreen());
        Assert.Same(step, _main.Current);
    }

    [AvaloniaFact]
    public async Task CopiesTheAppFromAPhoneOnceItIsAllowed()
    {
        _computer.InstallTools().IsAppOnEmulator = false;
        _computer.ConnectPhone("unauthorized");
        await _main.FinishSetupCommand.ExecuteAsync(null);
        var step = Assert.IsType<AppStep>(_main.Current);
        await UntilAsync(() => step.Phone.Selected is not null);
        Assert.Contains("allow USB debugging", TextOnScreen());
        Assert.False(step.CopyFromPhoneCommand.CanExecute(null));

        _computer.Phones.Clear();
        _computer.ConnectPhone();
        await UntilAsync(() => step.CopyFromPhoneCommand.CanExecute(null));
        await step.CopyFromPhoneCommand.ExecuteAsync(null);
        await UntilAsync(() => _main.Current is AnswerStep { IsReady: true });

        var install = Assert.Single(_computer.Calls, call => call.Contains("install-multiple"));
        var apk = install.Split(' ').First(word => word.EndsWith("base.apk"));
        Assert.Contains("split_config.xxxhdpi.apk", install);
        Assert.False(Directory.Exists(Path.GetDirectoryName(apk)));
    }

    [AvaloniaFact]
    public async Task WaitsUntilTheTrackerIsOnTheAccount()
    {
        _computer.InstallTools().IsSignedIn = false;
        await _main.FinishSetupCommand.ExecuteAsync(null);
        var step = Assert.IsType<SignInStep>(_main.Current);
        Assert.False(step.CanContinue);

        (_computer.IsSignedIn, _computer.TrackerRows) = (true, "PHONE|MobileTrack");
        await UntilAsync(() => step.IsSignedIn);
        Assert.False(step.CanContinue);

        _computer.TrackerRows += "\nTRACKER1|Charge 6";
        await UntilAsync(() => step.CanContinue);
        Assert.Contains("Found on your account: Charge 6", TextOnScreen());
    }

    [AvaloniaFact]
    public async Task AnswersARequestFromAFile()
    {
        _computer.InstallTools();
        await _main.FinishSetupCommand.ExecuteAsync(null);
        var step = Assert.IsType<AnswerStep>(_main.Current);
        var request = Path.Combine(_computer.Folder, "fitbit-setup-request.bin");
        await File.WriteAllBytesAsync(request, [1, 2, 3], TestContext.Current.CancellationToken);
        _shell.Files.Add(request);

        await step.AnswerFileCommand.ExecuteAsync(null);

        Assert.Equal(FakeComputer.Answer, _shell.Saved["fitbit-setup-answer.bin"]);
        Assert.Contains("Load it soon", TextOnScreen());
    }

    [AvaloniaFact]
    public async Task AsksWhichOfSeveralTrackersWasReset()
    {
        _computer.InstallTools().TrackerRows = "A|Charge 6\nB|Versa 4";
        await _main.FinishSetupCommand.ExecuteAsync(null);
        var step = Assert.IsType<AnswerStep>(_main.Current);
        Assert.False(step.AnswerFileCommand.CanExecute(null));

        step.Tracker = step.Trackers[1];

        Assert.True(step.AnswerFileCommand.CanExecute(null));
    }

    [AvaloniaFact]
    public async Task EndsTheSetupWithThePhoneConnected()
    {
        _computer.InstallTools().ConnectPhone().PhoneSteps["tech.mmarca.openwatch"] = new(["IDLE", "WAITING", "DONE"]);
        await _main.FinishSetupCommand.ExecuteAsync(null);
        var step = Assert.IsType<AnswerStep>(_main.Current);
        await UntilAsync(() => step.SetUpWithPhoneCommand.CanExecute(null));

        await step.SetUpWithPhoneCommand.ExecuteAsync(null);

        Assert.Null(step.Error);
        Assert.True(step.IsTrackerSetUp);
        Assert.Equal(FakeComputer.Answer, _computer.PhoneAnswer);
    }

    [AvaloniaFact]
    public async Task TurnsItsEmulatorOffWhenTheWindowCloses()
    {
        _computer.InstallTools();
        await _main.FinishSetupCommand.ExecuteAsync(null);
        Assert.Single(_computer.Emulators);
        var closed = false;
        _window.Closed += (_, _) => closed = true;

        _window.Close();
        await UntilAsync(() => closed);

        Assert.Empty(_computer.Emulators);
    }

    [AvaloniaFact]
    public void DrawsThePhoneInItsColours()
    {
        var view = new PhoneView { Width = 90, Height = 200 };
        var window = new Window { Content = view, Width = 90, Height = 200 };
        window.Show();
        var pixels = new byte[9 * 20 * 4];
        for (var i = 0; i < pixels.Length; i += 4) (pixels[i], pixels[i + 2], pixels[i + 3]) = (200, 50, 255);

        view.Draw(new Android.Frame(9, 20, pixels), CancellationToken.None);

        using var picture = window.CaptureRenderedFrame()!;
        var middle = new byte[4];
        unsafe
        {
            fixed (byte* at = middle) picture.CopyPixels(new PixelRect(45, 100, 1, 1), (nint)at, 4, 4);
        }
        var rgba = picture.Format == Avalonia.Platform.PixelFormat.Rgba8888;
        Assert.Equal((200, 0, 50), (middle[rgba ? 0 : 2], middle[1], middle[rgba ? 2 : 0]));
    }

    private string TextOnScreen()
    {
        Dispatcher.UIThread.RunJobs();
        return string.Join('\n', _window.GetVisualDescendants().OfType<TextBlock>().Where(text => text.IsEffectivelyVisible).Select(text => text.Text));
    }

    private static async Task UntilAsync(Func<bool> there)
    {
        for (var i = 0; i < 250 && !there(); i++) await Task.Delay(20);
        Assert.True(there());
    }
}
