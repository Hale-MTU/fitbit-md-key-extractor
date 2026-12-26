namespace Extractor;

/// <summary>Something went wrong in a way the person at the screen can read about, and often act on.</summary>
public sealed class ExtractorException(string message, string? hint = null, Exception? inner = null)
    : Exception(message, inner)
{
    /// <summary>What to do about it, when there is something to do.</summary>
    public string? Hint { get; } = hint;
}
