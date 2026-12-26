using System;
using System.Collections.Generic;
using System.Threading.Tasks;

namespace Extractor.Desktop.ViewModels;

/// <summary>What the steps ask of the window around them.</summary>
public interface IShell
{
    Task<IReadOnlyList<string>> PickFilesAsync(string title, string kind, string pattern, bool several);

    Task<string?> PickFolderAsync(string title, string start);

    /// <summary>Lets the person choose where a file goes, and writes it there. False when they chose not to.</summary>
    Task<bool> SaveAsync(string title, string name, byte[] content);

    Task CopyAsync(string text);

    Task OpenLinkAsync(string url);

    /// <summary>Runs something on the window's own thread.</summary>
    void Post(Action action);
}
