using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Extractor.Android;

namespace Extractor.Desktop.ViewModels;

/// <summary>The window: a choice of two paths, or the pages of the one that was chosen.</summary>
public sealed partial class MainViewModel : ObservableObject
{
    private const int LongestLog = 500;
    private readonly StepContext _context;
    private int _index;

    public MainViewModel(StepContext context)
    {
        _context = context;
        context.Engine.Log.Written += line => context.Shell.Post(() =>
        {
            Log.Add($"{DateTime.Now:HH:mm:ss}  {line}");
            if (Log.Count > LongestLog) Log.RemoveAt(0);
        });
        context.Engine.Emulator.ScreenChanged += () => context.Shell.Post(() => Screen = context.Engine.Emulator.Screen);
    }

    public ObservableCollection<string> Log { get; } = [];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsHome))]
    private IReadOnlyList<Step> _steps = [];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsFirst))]
    private Step? _current;

    /// <summary>The emulator's screen, when it is this app that shows it.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasScreen))]
    private EmulatorScreen? _screen;

    [ObservableProperty]
    private bool _isClosing;

    public bool IsHome => Steps.Count == 0;

    public bool IsFirst => _index == 0;

    public bool HasScreen => Screen is not null;

    [RelayCommand]
    private Task GetKeyAsync() =>
        BeginAsync([new TrackerStep(_context), new ToolsStep(_context), new EmulatorStep(_context), new AppStep(_context), new SignInStep(_context), new KeyStep(_context)]);

    [RelayCommand]
    private Task FinishSetupAsync() =>
        BeginAsync([new ToolsStep(_context), new EmulatorStep(_context), new AppStep(_context), new SignInStep(_context), new AnswerStep(_context)]);

    [RelayCommand]
    private void GoHome()
    {
        Current?.Leave();
        Current = null;
        Steps = [];
    }

    [RelayCommand]
    private Task ContinueAsync() => MoveAsync(_index + 1);

    [RelayCommand]
    private Task BackAsync() => MoveAsync(_index - 1);

    [RelayCommand]
    private Task CopyLogAsync() => _context.Shell.CopyAsync(string.Join("\n", Log));

    /// <summary>Leaves nothing running: the emulator this app started has no window to close it by.</summary>
    public async Task CloseAsync()
    {
        IsClosing = true;
        Current?.Leave();
        await _context.Engine.Emulator.StopAsync();
    }

    private async Task BeginAsync(IReadOnlyList<Step> steps)
    {
        foreach (var (step, index) in steps.Select((step, index) => (step, index)))
        {
            step.Number = index + 1;
            step.Finished += () =>
            {
                if (Current == step) _ = MoveAsync(index + 1);
            };
        }
        Steps = steps;
        await MoveAsync(0);
    }

    /// <summary>Goes to a page, and on from it as long as there is nothing to do.</summary>
    private async Task MoveAsync(int index)
    {
        while (true)
        {
            var steps = Steps;
            var forward = Current is null || index > _index;
            if (Current is { } last)
            {
                last.Leave();
                last.IsCurrent = false;
                if (forward) last.IsDone = true;
            }
            if (index >= steps.Count)
            {
                GoHome();
                return;
            }
            _index = Math.Max(index, 0);
            var step = steps[_index];
            step.IsDone = false;
            step.IsCurrent = true;
            Current = step;
            var ready = await step.EnterAsync();
            if (!ready || !forward || Current != step) return;
            index = _index + 1;
        }
    }
}
