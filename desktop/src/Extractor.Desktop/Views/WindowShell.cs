using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Avalonia.Controls;
using Avalonia.Input.Platform;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using Extractor.Desktop.ViewModels;

namespace Extractor.Desktop.Views;

public sealed class WindowShell(Window window) : IShell
{
    public async Task<IReadOnlyList<string>> PickFilesAsync(string title, string kind, string pattern, bool several)
    {
        var files = await window.StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = title,
            AllowMultiple = several,
            FileTypeFilter = [new FilePickerFileType(kind) { Patterns = [pattern] }, FilePickerFileTypes.All],
        });
        return [.. files.Select(file => file.TryGetLocalPath()).OfType<string>()];
    }

    public async Task<string?> PickFolderAsync(string title, string start)
    {
        var folders = await window.StorageProvider.OpenFolderPickerAsync(new FolderPickerOpenOptions
        {
            Title = title,
            SuggestedStartLocation = await window.StorageProvider.TryGetFolderFromPathAsync(start),
        });
        return folders.Count > 0 ? folders[0].TryGetLocalPath() : null;
    }

    public async Task<bool> SaveAsync(string title, string name, byte[] content)
    {
        var file = await window.StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions { Title = title, SuggestedFileName = name });
        if (file is null) return false;
        await using var to = await file.OpenWriteAsync();
        await to.WriteAsync(content);
        return true;
    }

    public Task CopyAsync(string text) => window.Clipboard?.SetTextAsync(text) ?? Task.CompletedTask;

    public Task OpenLinkAsync(string url) => window.Launcher.LaunchUriAsync(new Uri(url));

    public void Post(Action action) => Dispatcher.UIThread.Post(action);
}
