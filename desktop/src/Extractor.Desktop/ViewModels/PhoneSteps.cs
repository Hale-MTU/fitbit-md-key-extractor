using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace Extractor.Desktop.ViewModels;

/// <summary>Has the person set the tracker up on their phone, which is where its key comes from.</summary>
public sealed class TrackerStep : Step
{
    public TrackerStep(StepContext context) : base("Your tracker", context) => CanContinue = true;

    public override string ContinueText => "It is set up";
}

/// <summary>Starts the emulator, and makes it first when there is none.</summary>
public sealed partial class EmulatorStep(StepContext context) : Step("Emulator", context)
{
    protected override async Task<bool> OnEnterAsync(CancellationToken ct)
    {
        CanContinue = false;
        await Engine.Emulator.StartAsync(Report, ct);
        return CanContinue = true;
    }

    [RelayCommand]
    private async Task TryAgainAsync()
    {
        if (await WorkAsync(OnEnterAsync)) Finish();
    }
}

/// <summary>Puts the vendor's app on the emulator.</summary>
public sealed partial class AppStep : Step
{
    public AppStep(StepContext context) : base("Fitbit app", context)
    {
        Phone = new PhonePicker(context.Engine);
        Phone.PropertyChanged += (_, _) => CopyFromPhoneCommand.NotifyCanExecuteChanged();
    }

    public PhonePicker Phone { get; }

    protected override async Task<bool> OnEnterAsync(CancellationToken ct)
    {
        if (await Engine.App.IsInstalledAsync(await Context.EmulatorAsync(ct), ct)) return CanContinue = true;
        _ = WatchAsync(Context.Pause, Phone.LookAsync);
        return false;
    }

    private bool CanCopy => Phone.IsReady;

    [RelayCommand(CanExecute = nameof(CanCopy))]
    private async Task CopyFromPhoneAsync()
    {
        var folder = Directory.CreateTempSubdirectory("fitbit-md-extractor-");
        try
        {
            await InstallAsync(async ct => await Engine.App.PullAsync(Engine.Adb.On(Phone.Selected!.Serial), folder.FullName, Report, ct));
        }
        finally
        {
            folder.Delete(recursive: true);
        }
    }

    [RelayCommand]
    private async Task PickFilesAsync()
    {
        var files = await Context.Shell.PickFilesAsync("All .apk files of the Fitbit app", "Android app files", "*.apk", several: true);
        if (files.Count > 0) await InstallAsync(_ => Task.FromResult(files));
    }

    private async Task InstallAsync(Func<CancellationToken, Task<IReadOnlyList<string>>> files)
    {
        var done = await WorkAsync(async ct =>
        {
            var apks = await files(ct);
            Report("Installing the app on the emulator");
            await Engine.App.InstallAsync(await Context.EmulatorAsync(ct), apks, ct);
            CanContinue = true;
        });
        if (done) Finish();
    }
}

/// <summary>Has the person sign in, and waits until their tracker is there.</summary>
public sealed partial class SignInStep(StepContext context) : Step("Sign in", context)
{
    [ObservableProperty]
    private bool _isSignedIn;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasTrackers))]
    private string? _found;

    public bool HasTrackers => Found is not null;

    /// <summary>Whether the emulator's screen is in this window, and not in one of its own.</summary>
    [ObservableProperty]
    private bool _isScreenHere = true;

    protected override async Task<bool> OnEnterAsync(CancellationToken ct)
    {
        IsScreenHere = Engine.Emulator.Screen is not null;
        await LookAsync(ct);
        if (HasTrackers) return true;
        await Engine.App.OpenAsync(await Context.EmulatorAsync(ct), ct);
        _ = WatchAsync(Context.Pause, LookAsync);
        return false;
    }

    [RelayCommand]
    private Task OpenAppAsync() => WorkAsync(async ct => await Engine.App.OpenAsync(await Context.EmulatorAsync(ct), ct));

    private async Task LookAsync(CancellationToken ct)
    {
        var emulator = await Context.EmulatorAsync(ct);
        IsSignedIn = await Engine.App.IsSignedInAsync(emulator, ct);
        var trackers = IsSignedIn ? await Engine.App.TrackersAsync(emulator, ct) : [];
        Context.Trackers = trackers;
        Found = trackers.Count > 0 ? string.Join(", ", trackers.Select(tracker => tracker.Name)) : null;
        CanContinue = HasTrackers;
    }
}
