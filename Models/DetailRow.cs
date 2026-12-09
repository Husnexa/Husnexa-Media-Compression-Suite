using Husnexa.Engine;

namespace Husnexa.Models;

/// <summary>One "label: value" line in a file's details or in the before/after comparison.</summary>
public sealed record DetailRow(string Label, string Value)
{
    private static void Put(List<DetailRow> rows, string label, string? value)
    {
        if (!string.IsNullOrWhiteSpace(value)) rows.Add(new DetailRow(label, value));
    }

    /// <summary>Everything worth showing on a queued file's expanded card.</summary>
    public static List<DetailRow> ForItem(MediaItem m)
    {
        var rows = new List<DetailRow>();
        Put(rows, "Duration", m.Duration);
        Put(rows, "Resolution", m.Resolution);
        Put(rows, "Codec", m.Codec);
        Put(rows, "FPS", m.Fps);
        Put(rows, "Bitrate", m.Bitrate);
        if (m.Info is { } i)
        {
            Put(rows, "Overall", i.OverallRate);
            Put(rows, "Depth", i.DepthText);
            Put(rows, "Chroma", i.Chroma);
            Put(rows, "Range", i.Range);
            Put(rows, "Primaries", i.Primaries);
            Put(rows, "Transfer", i.Transfer);
            Put(rows, "Scan", i.Scan);
            Put(rows, "Aspect", i.Aspect);
            Put(rows, "Container", i.Container);
        }
        return rows;
    }

    /// <summary>The technical lines compared side by side in Before / After.</summary>
    public static List<DetailRow> Technical(RichInfo? i)
    {
        var rows = new List<DetailRow>();
        if (i is null) return rows;
        Put(rows, "Codec", i.ProfileText);
        Put(rows, "Bit depth", i.DepthText);
        Put(rows, "Chroma", i.Chroma);
        Put(rows, "Colour range", i.Range);
        Put(rows, "Primaries", i.Primaries);
        Put(rows, "Transfer", i.Transfer);
        Put(rows, "Video bitrate", i.VideoRate);
        Put(rows, "Encoder", i.WritingApp);
        return rows;
    }
}
