using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Extractor.Android;

namespace Extractor.Desktop.ViewModels;

/// <summary>What the pages of a path have in common.</summary>
public sealed class StepContext(Engine engine, IShell shell)
{
    public Engine Engine => engine;

    public IShell Shell => shell;

    /// <summary>The trackers on the account, once it is signed in.</summary>
    public IReadOnlyList<Tracker> Trackers { get; set; } = [];

    /// <summary>Between two looks at a phone or at the emulator.</summary>
    public TimeSpan Pause { get; init; } = TimeSpan.FromSeconds(2);

    public async Task<AdbTarget> EmulatorAsync(CancellationToken ct) =>
        await engine.Emulator.FindAsync(ct) ?? throw new ExtractorException("The emulator is not running any more.", "Go back to the Emulator step to start it again.");
}
