using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Extractor.Tools;

namespace Extractor.Desktop.ViewModels;

public sealed partial class ToolRow(Tool tool, string name, string why) : ObservableObject
{
    public Tool Tool => tool;

    public string Name => name;

    public string Why => why;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsReady), nameof(NeedsYou))]
    private ToolState _state = ToolState.Later;

    [ObservableProperty]
    private string _detail = "";

    [ObservableProperty]
    private bool _isWorking;

    [ObservableProperty]
    private double _progress;

    public bool IsReady => State == ToolState.Ready;

    public bool NeedsYou => State == ToolState.NeedsYou;
}

/// <summary>Installs what the computer lacks.</summary>
public sealed partial class ToolsStep(StepContext context) : Step("Tools", context)
{
    private const string LicenceUrl = "https://developer.android.com/studio/terms";
    private const double NeededGb = 8;

    public IReadOnlyList<ToolRow> Rows { get; } =
    [
        new(Tool.Acceleration, "Virtualization", "Lets the emulator run at full speed"),
        new(Tool.Java, "Java", "Google's installer needs it"),
        new(Tool.AndroidTools, "Android tools", "Talk to the emulator and to a phone"),
        new(Tool.Emulator, "Android emulator", "A phone on this computer"),
        new(Tool.SystemImage, "Android 15", "What runs on that phone"),
        new(Tool.Frida, "Frida", "Asks the Fitbit app for your key"),
    ];

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(InstallCommand))]
    private bool _isLicenceAccepted;

    [ObservableProperty]
    private bool _isMissing;

    [ObservableProperty]
    private string _folder = context.Engine.Options.SdkRoot;

    [ObservableProperty]
    private string _space = "";

    [ObservableProperty]
    private bool _isSpaceShort;

    protected override async Task<bool> OnEnterAsync(CancellationToken ct)
    {
        await CheckAsync(ct);
        return !IsMissing && Rows.All(row => row.IsReady);
    }

    private bool CanInstall => IsLicenceAccepted;

    [RelayCommand(CanExecute = nameof(CanInstall))]
    private async Task InstallAsync()
    {
        var done = await WorkAsync(async ct =>
        {
            Status = "Downloading and installing. This takes a few minutes, depending on your connection.";
            await Engine.Tools.InstallAsync(progress => Context.Shell.Post(() => Show(progress)), ct);
        });
        foreach (var row in Rows) row.IsWorking = false;
        if (done) await WorkAsync(CheckAsync);
        if (done && Rows.All(row => row.IsReady)) Finish();
    }

    [RelayCommand]
    private Task CheckAgainAsync() => WorkAsync(CheckAsync);

    [RelayCommand]
    private Task ReadLicenceAsync() => Context.Shell.OpenLinkAsync(LicenceUrl);

    [RelayCommand]
    private async Task ChangeFolderAsync()
    {
        if (await Context.Shell.PickFolderAsync("Where the Android tools go", Folder) is not { } folder) return;
        await WorkAsync(async ct =>
        {
            Engine.Options.ChooseSdkRoot(folder);
            Folder = folder;
            await CheckAsync(ct);
        });
    }

    private async Task CheckAsync(CancellationToken ct)
    {
        foreach (var status in await Engine.Tools.CheckAsync(ct))
        {
            var row = Rows.First(row => row.Tool == status.Tool);
            (row.State, row.Detail) = (status.State, status.Detail);
        }
        IsMissing = Rows.Any(row => row.State == ToolState.Missing);
        CanContinue = !IsMissing;
        var free = FreeGb(Folder);
        IsSpaceShort = IsMissing && free < NeededGb;
        Space = free is { } gb ? $"{gb:0} GB free there. All of it takes about {NeededGb:0} GB." : $"All of it takes about {NeededGb:0} GB.";
    }

    private void Show(ToolProgress progress)
    {
        var row = Rows.First(row => row.Tool == progress.Tool);
        var whole = progress.Fraction >= 1;
        (row.IsWorking, row.Progress, row.Detail) = (!whole, progress.Fraction, progress.Detail);
        if (whole) row.State = ToolState.Ready;
    }

    private static double? FreeGb(string folder)
    {
        try
        {
            var there = new DirectoryInfo(folder);
            while (there is { Exists: false }) there = there.Parent;
            return there is null ? null : new DriveInfo(there.FullName).AvailableFreeSpace / 1e9;
        }
        catch (Exception e) when (e is IOException or ArgumentException or UnauthorizedAccessException)
        {
            return null;
        }
    }
}
