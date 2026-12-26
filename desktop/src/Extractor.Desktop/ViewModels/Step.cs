using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;

namespace Extractor.Desktop.ViewModels;

/// <summary>One page of a path.</summary>
public abstract partial class Step(string name, StepContext context) : ObservableObject
{
    private CancellationTokenSource _stay = new();

    /// <summary>In the list at the side.</summary>
    public string Name => name;

    public int Number { get; set; }

    protected StepContext Context => context;

    protected Engine Engine => context.Engine;

    [ObservableProperty]
    private bool _isCurrent;

    [ObservableProperty]
    private bool _isDone;

    /// <summary>What is going on, while it is.</summary>
    [ObservableProperty]
    private string? _status;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasError))]
    private string? _error;

    [ObservableProperty]
    private string? _hint;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsIdle))]
    private bool _isBusy;

    /// <summary>Whether the person can go to the next page.</summary>
    [ObservableProperty]
    private bool _canContinue;

    public bool HasError => Error is not null;

    public bool IsIdle => !IsBusy;

    public virtual string ContinueText => "Continue";

    /// <summary>Raised when the page has nothing left to ask, so the next one can come by itself.</summary>
    public event Action? Finished;

    /// <summary>Opens the page. True when there was nothing to do on it, and it can be passed over.</summary>
    public async Task<bool> EnterAsync()
    {
        _stay = new CancellationTokenSource();
        var ready = false;
        await WorkAsync(async ct => ready = await OnEnterAsync(ct));
        return ready;
    }

    /// <summary>Closes the page, and ends whatever it was doing.</summary>
    public void Leave() => _stay.Cancel();

    protected virtual Task<bool> OnEnterAsync(CancellationToken ct) => Task.FromResult(false);

    protected void Finish() => Finished?.Invoke();

    protected void Report(string status) => context.Shell.Post(() => Status = status);

    /// <summary>Does something that takes time and can fail, and shows both.</summary>
    protected async Task<bool> WorkAsync(Func<CancellationToken, Task> work)
    {
        var ct = _stay.Token;
        (Error, Hint, IsBusy) = (null, null, true);
        try
        {
            await work(ct);
            return true;
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            return false;
        }
        catch (Exception e) when (e is ExtractorException or IOException or UnauthorizedAccessException)
        {
            (Error, Hint) = (e.Message, (e as ExtractorException)?.Hint);
            Engine.Log.Write($"Failed: {e.Message}");
            return false;
        }
        finally
        {
            IsBusy = false;
            Status = null;
        }
    }

    /// <summary>Looks at something again and again while the page is open. A look that fails is only a look.</summary>
    protected async Task WatchAsync(TimeSpan pause, Func<CancellationToken, Task> look)
    {
        var ct = _stay.Token;
        try
        {
            while (true)
            {
                try
                {
                    await look(ct);
                }
                catch (ExtractorException)
                {
                    // Such as adb being away for a moment.
                }
                await Task.Delay(pause, ct);
            }
        }
        catch (OperationCanceledException)
        {
            // The page was closed.
        }
    }
}
