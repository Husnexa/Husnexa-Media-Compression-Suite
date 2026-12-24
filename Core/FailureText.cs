namespace Husnexa.Core;

/// <summary>Turns FFmpeg's last lines into one sentence a user can act on.</summary>
public static class FailureText
{
    private static readonly (string sign, string meaning)[] Known =
    [
        ("No space left on device",   "The disk is full. Free some space, or choose another output folder."),
        ("not enough space",          "The disk is full. Free some space, or choose another output folder."),
        ("Permission denied",         "Windows does not allow writing in the output folder. Choose another folder."),
        ("Read-only file system",     "The output folder is read-only. Choose another folder."),
        ("OpenEncodeSessionEx failed", "The graphics card is busy with too many other recordings or encodes. Close them and press Retry."),
        ("No capable devices found",  "The graphics card cannot encode this video (often its size). Try another codec or a smaller resolution."),
        ("Driver does not support",   "The graphics driver is too old for this encoder. Update the driver."),
        ("out of memory",             "There was not enough memory. Close other programs and press Retry."),
        ("Cannot allocate memory",    "There was not enough memory. Close other programs and press Retry."),
        ("Unrecognized option",       "FFmpeg does not know one of the custom flags. Check CUSTOM FFMPEG FLAGS."),
        ("Option not found",          "FFmpeg does not know one of the custom flags. Check CUSTOM FFMPEG FLAGS."),
        ("moov atom not found",       "This file is damaged or incomplete (its index is missing)."),
        ("Invalid data found when processing input", "This file is damaged, or in a format FFmpeg can't read."),
    ];

    /// <summary>The reason, or "" when none of the lines says anything useful.</summary>
    public static string From(IEnumerable<string> lines)
    {
        var all = lines.ToList();
        foreach (var (sign, meaning) in Known)
            if (all.Any(l => l.Contains(sign, StringComparison.OrdinalIgnoreCase))) return meaning;

        var last = all.LastOrDefault(l => l.Contains("error", StringComparison.OrdinalIgnoreCase) ||
                                          l.Contains("failed", StringComparison.OrdinalIgnoreCase));
        return last is null ? "" : "FFmpeg said: " + (last.Length > 200 ? last[..200] + "…" : last);
    }
}
