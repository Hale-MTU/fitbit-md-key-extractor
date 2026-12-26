using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Extractor.Keys;

namespace Extractor.Desktop.ViewModels;

public sealed record KeyCard(string Tracker, string Lines);

/// <summary>Gets the keys and hands them over. They are kept nowhere unless the person saves them.</summary>
public sealed partial class KeyStep(StepContext context) : Step("Your key", context)
{
    private IReadOnlyList<TrackerKeys> _keys = [];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasKeys))]
    private IReadOnlyList<KeyCard> _cards = [];

    [ObservableProperty]
    private string? _note;

    public bool HasKeys => Cards.Count > 0;

    public override string ContinueText => "Done";

    protected override async Task<bool> OnEnterAsync(CancellationToken ct)
    {
        await ExtractAsync(ct);
        return false;
    }

    [RelayCommand]
    private Task TryAgainAsync() => WorkAsync(ExtractAsync);

    [RelayCommand]
    private async Task CopyAsync()
    {
        await Context.Shell.CopyAsync(string.Join("\n", _keys.SelectMany(one => one.Keys)));
        Note = "Copied.";
    }

    [RelayCommand]
    private Task SaveAsync() => WorkAsync(async _ =>
    {
        if (await Context.Shell.SaveAsync("Save the key", "md_keys.txt", Encoding.UTF8.GetBytes(TrackerKeys.FileOf(_keys)))) Note = "Saved.";
    });

    private async Task ExtractAsync(CancellationToken ct)
    {
        (Cards, Note, CanContinue) = ([], null, false);
        Status = "Asking the Fitbit app for the key";
        var emulator = await Context.EmulatorAsync(ct);
        if (Context.Trackers.Count == 0) throw new ExtractorException("There is no tracker on the account.", "Go back to the Sign in step.");
        _keys = await Engine.Keys.ExtractAsync(emulator, Context.Trackers, ct);
        Cards = [.. _keys.Where(one => one.Keys.Count > 0).Select(one => new KeyCard(one.Tracker.Name, string.Join("\n", one.Keys)))];
        CanContinue = true;
    }
}
