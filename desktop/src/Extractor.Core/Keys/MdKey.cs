using System.Globalization;
using Extractor.Android;

namespace Extractor.Keys;

/// <summary>A tracker's MD key: 16 bytes, and the number the tracker calls it by.</summary>
public sealed record MdKey(uint Id, string Secret)
{
    /// <summary>The form apps take it in.</summary>
    public override string ToString() => $"MD-{Id:X8}-00000000:{Secret}";

    /// <summary>A key as the stock app holds it: a decimal number, and Base64.</summary>
    public static MdKey? From(string id, string base64)
    {
        if (!uint.TryParse(id, NumberStyles.None, CultureInfo.InvariantCulture, out var number)) return null;
        var bytes = new byte[base64.Length];
        return Convert.TryFromBase64String(base64, bytes, out var length) && length == 16
            ? new MdKey(number, Convert.ToHexString(bytes, 0, length))
            : null;
    }
}

public sealed record TrackerKeys(Tracker Tracker, IReadOnlyList<MdKey> Keys)
{
    /// <summary>The text of a key file, as the scripts write it to out/md_keys.txt.</summary>
    public static string FileOf(IEnumerable<TrackerKeys> trackers) => string.Concat(
        from one in trackers
        where one.Keys.Count > 0
        select $"# device {one.Tracker.Name} (encodedId {one.Tracker.Id})\n{string.Concat(one.Keys.Select(key => key + "\n"))}\n");
}
