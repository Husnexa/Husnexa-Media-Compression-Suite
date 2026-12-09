using System.IO;

namespace Husnexa.Core;

public enum MediaKind { Video, Image, Audio }

// The numeric order of the next three enums is stored in users' saved presets.json — do not reorder.
public enum VideoCodec { H264, H265, VP9, AV1 }
public enum RateMode   { Crf, Bitrate, TargetSize }
public enum FrameSize  { Original, Preset, Custom }

/// <summary>What happens to the audio track of a video.</summary>
public enum AudioChoice { Aac, Mp3, Opus, Strip, Keep }

public enum ImageTarget { WebP, WebPLossless, Jpeg, Png, KeepFormat }
public enum AudioTarget { Lossless, Mp3, Aac, Opus }

/// <summary>Which files Husnexa accepts, and what kind each one is.</summary>
public static class MediaCatalog
{
    public static readonly string[] VideoExts =
        [".mp4", ".mov", ".mkv", ".avi", ".webm", ".m4v", ".wmv", ".flv", ".ts", ".3gp"];

    public static readonly string[] ImageExts =
        [".jpg", ".jpeg", ".png", ".bmp", ".webp", ".tif", ".tiff"];

    public static readonly string[] AudioExts =
        [".mp3", ".wav", ".m4a", ".aac", ".flac", ".ogg", ".opus", ".wma"];

    public static IEnumerable<string> Everything => VideoExts.Concat(ImageExts).Concat(AudioExts);

    public static MediaKind? Classify(string path)
    {
        var ext = Path.GetExtension(path).ToLowerInvariant();
        if (Array.IndexOf(VideoExts, ext) >= 0) return MediaKind.Video;
        if (Array.IndexOf(ImageExts, ext) >= 0) return MediaKind.Image;
        if (Array.IndexOf(AudioExts, ext) >= 0) return MediaKind.Audio;
        return null;
    }

    public static bool IsUncompressedAudio(string ext) =>
        ext.ToLowerInvariant() is ".wav" or ".flac" or ".aiff" or ".aif";
}

public static class ByteText
{
    private static readonly string[] Units = ["B", "KB", "MB", "GB", "TB"];

    public static string Format(long bytes)
    {
        if (bytes <= 0) return "0 B";
        double v = bytes;
        int u = 0;
        while (v >= 1024 && u < Units.Length - 1) { v /= 1024; u++; }
        return u switch
        {
            0 => $"{bytes} B",
            1 => $"{v:0.0} KB",
            2 => $"{v:0.0} MB",
            _ => $"{v:0.00} {Units[u]}",
        };
    }

    public static string Clock(double seconds)
    {
        if (seconds <= 0) return "";
        var t = TimeSpan.FromSeconds(seconds);
        return t.TotalHours >= 1
            ? $"{(int)t.TotalHours}:{t.Minutes:00}:{t.Seconds:00}"
            : $"{t.Minutes}:{t.Seconds:00}";
    }

    public static string Rate(double bitsPerSecond)
    {
        if (bitsPerSecond <= 0) return "";
        return bitsPerSecond >= 1_000_000
            ? $"{bitsPerSecond / 1_000_000:0.0} Mbps"
            : $"{bitsPerSecond / 1000:0} kbps";
    }
}
