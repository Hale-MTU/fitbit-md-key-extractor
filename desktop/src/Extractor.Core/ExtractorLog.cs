namespace Extractor;

/// <summary>
/// What the app did, for its Details pane. No key, request or answer is ever written here, so its
/// text can be pasted into an issue.
/// </summary>
public sealed class ExtractorLog
{
    public event Action<string>? Written;

    public void Write(string line) => Written?.Invoke(line);
}
