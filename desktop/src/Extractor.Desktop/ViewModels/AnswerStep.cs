using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Extractor.Android;

namespace Extractor.Desktop.ViewModels;

/// <summary>Ends the setup of a tracker that was reset, with two files or with the phone on its cable.</summary>
public sealed partial class AnswerStep : Step
{
    private const long LargestRequest = 16 * 1024 * 1024;
    private byte[]? _answer;

    public AnswerStep(StepContext context) : base("Finish the setup", context)
    {
        Phone = new PhonePicker(context.Engine);
        Phone.PropertyChanged += (_, _) => SetUpWithPhoneCommand.NotifyCanExecuteChanged();
    }

    public override string ContinueText => "Done";

    public PhonePicker Phone { get; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasSeveral))]
    private IReadOnlyList<Tracker> _trackers = [];

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(AnswerFileCommand), nameof(SetUpWithPhoneCommand))]
    private Tracker? _tracker;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(AnswerFileCommand), nameof(SetUpWithPhoneCommand))]
    private bool _isReady;

    /// <summary>For a tracker that is set up already.</summary>
    [ObservableProperty]
    private bool _isOnlyClock;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasAnswer))]
    private string? _answered;

    [ObservableProperty]
    private bool _isTrackerSetUp;

    public bool HasSeveral => Trackers.Count > 1;

    public bool HasAnswer => Answered is not null;

    protected override async Task<bool> OnEnterAsync(CancellationToken ct)
    {
        (IsReady, IsTrackerSetUp, Answered, _answer) = (false, false, null, null);
        Trackers = Context.Trackers;
        // With more than one, the person says which: a request sent under another's name is not known to work.
        Tracker = Trackers.Count == 1 ? Trackers[0] : null;
        if (Trackers.Count == 0) throw new ExtractorException("There is no tracker on the account.", "Go back to the Sign in step.");
        _ = WatchAsync(Context.Pause, Phone.LookAsync);
        await CheckAsync(ct);
        return false;
    }

    [RelayCommand]
    private Task TryAgainAsync() => WorkAsync(CheckAsync);

    private bool CanAnswer => IsReady && Tracker is not null;

    private bool CanSetUp => CanAnswer && Phone.IsReady;

    [RelayCommand(CanExecute = nameof(CanAnswer))]
    private async Task AnswerFileAsync()
    {
        var files = await Context.Shell.PickFilesAsync("The tracker's request", "Setup request", "*.bin", several: false);
        if (files.Count == 0) return;
        (Answered, _answer) = (null, null);
        var done = await WorkAsync(async ct =>
        {
            if (new FileInfo(files[0]).Length > LargestRequest) throw new ExtractorException("This file is too large to be a tracker's request.");
            Status = "Google's servers answer the request";
            _answer = await Engine.Answerer.AnswerAsync(await Context.EmulatorAsync(ct), Tracker!, await File.ReadAllBytesAsync(files[0], ct), ct);
            Answered = $"Answered at {DateTime.Now:HH:mm}. Load it soon: the tracker's clock is set to this time.";
            CanContinue = true;
        });
        if (done) await SaveAnswerAsync();
    }

    [RelayCommand]
    private Task SaveAnswerAsync() => WorkAsync(async _ =>
    {
        if (_answer is not null) await Context.Shell.SaveAsync("Save the answer", "fitbit-setup-answer.bin", _answer);
    });

    [RelayCommand(CanExecute = nameof(CanSetUp))]
    private async Task SetUpWithPhoneAsync()
    {
        IsTrackerSetUp = false;
        IsTrackerSetUp = CanContinue = await WorkAsync(async ct =>
            await Engine.Phone.RunAsync(Engine.Adb.On(Phone.Selected!.Serial), await Context.EmulatorAsync(ct), Tracker!, IsOnlyClock, Report, ct));
    }

    /// <summary>Has the emulator ready before the request is taken, so its answer does not have to wait.</summary>
    private async Task CheckAsync(CancellationToken ct)
    {
        Status = "Checking the Fitbit app. Nothing is sent yet";
        await Engine.Answerer.CheckAsync(await Context.EmulatorAsync(ct), Trackers[0], ct);
        IsReady = true;
    }
}
