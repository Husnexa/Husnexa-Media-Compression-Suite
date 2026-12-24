using System.IO;

namespace Husnexa.Core;

/// <summary>Which file extension each kind of output gets.</summary>
public static class OutputNaming
{
    public static string Extension(EncodeProfile p, MediaKind kind, string inputExt, VideoPlan? plan = null)
    {
        inputExt = inputExt.ToLowerInvariant();
        switch (kind)
        {
            case MediaKind.Image:
                return p.ImageFormat switch
                {
                    ImageTarget.WebP or ImageTarget.WebPLossless => ".webp",
                    ImageTarget.Jpeg => ".jpg",
                    ImageTarget.Png  => ".png",
                    // BMP and TIFF are uncompressed originals: PNG keeps every pixel (and transparency)
                    _ => inputExt is ".jpg" or ".jpeg" or ".png" or ".webp" ? inputExt : ".png",
                };

            case MediaKind.Audio:
                return p.SoundFormat switch
                {
                    AudioTarget.Aac  => ".m4a",
                    AudioTarget.Opus => ".opus",
                    AudioTarget.Mp3  => ".mp3",
                    // Lossless: WAV/FLAC/AIFF become FLAC, already-lossy files keep their format
                    _ => MediaCatalog.IsUncompressedAudio(inputExt) ? ".flac" : inputExt,
                };

            default:
                return (plan ?? VideoPlan.Decide(p, SourceFacts.Unknown)).Container;
        }
    }
}

/// <summary>FFmpeg commands for still images.</summary>
public static class ImageCommand
{
    public static ArgList Build(EncodeProfile p, string input, string output)
    {
        var a = new ArgList();
        // FFmpeg reads "%d" in a picture's name as "a numbered series"; this makes it an ordinary name
        if (input.Contains('%')) a.Add("-f", "image2").Add("-pattern_type", "none");
        a.Add("-i", input);
        var ext = Path.GetExtension(output).ToLowerInvariant();
        var q   = Math.Clamp(p.ImageQuality, 1, 100);

        if (p.ImageLongSide > 0)
        {
            // Shrink the long side to the limit; never enlarge.
            var m = p.ImageLongSide;
            a.Add("-vf", $"scale='if(gte(iw,ih),min({m},iw),-1)':'if(gte(iw,ih),-1,min({m},ih))'");
        }

        if (ext == ".webp")
        {
            if (p.ImageFormat == ImageTarget.WebPLossless)
                a.Add("-c:v", "libwebp").Add("-lossless", 1).Add("-quality", 100).Add("-compression_level", 6);
            else
                a.Add("-c:v", "libwebp").Add("-quality", q).Add("-compression_level", 6);
        }
        else if (ext == ".png")
        {
            a.Add("-c:v", "png").Add("-compression_level", 9).Add("-pred", "mixed");
        }
        else
        {
            // quality 100 → -q:v 2 (best) … quality 1 → -q:v 31 (smallest)
            var qv = (int)Math.Round(2 + (100 - q) * 29.0 / 99.0);
            a.Add("-c:v", "mjpeg").Add("-q:v", qv).Add("-pix_fmt", "yuvj420p");
        }

        // Drop camera / GPS metadata, write exactly one frame
        a.Add("-map_metadata", "-1").Add("-frames:v", 1).Add("-update", 1).Add("-y").Add(output);
        return a;
    }
}

/// <summary>FFmpeg commands for audio files.</summary>
public static class SoundCommand
{
    public static ArgList Build(EncodeProfile p, string input, string output)
    {
        var a = new ArgList();
        a.AddIf(p.TrimFrom is > 0, "-ss", ArgList.Seconds(p.TrimFrom ?? 0));
        a.Add("-i", input);
        if (p.TrimTo is > 0)
        {
            var len = p.TrimTo.Value - Math.Max(0, p.TrimFrom ?? 0);
            a.AddIf(len > 0, "-t", ArgList.Seconds(len));
        }
        a.Add("-map", "0:a:0").Add("-vn");

        if (p.SoundFormat == AudioTarget.Lossless)
        {
            // FLAC is lossless; any other source is copied as it is (cover art is dropped).
            if (Path.GetExtension(output).Equals(".flac", StringComparison.OrdinalIgnoreCase))
                a.Add("-c:a", "flac").Add("-compression_level", 12);
            else
                a.Add("-c:a", "copy");
            return a.Add("-y").Add(output);
        }

        var lib = p.SoundFormat switch
        {
            AudioTarget.Aac  => "aac",
            AudioTarget.Opus => "libopus",
            _                => "libmp3lame",
        };
        a.Add("-c:a", lib).Add("-b:a", $"{Math.Clamp(p.SoundKbps, 32, 320)}k");
        a.AddIf(p.SoundFormat == AudioTarget.Mp3, "-compression_level", "0");
        a.AddIf(p.SoundMono, "-ac", "1");
        a.AddIf(p.SoundFormat == AudioTarget.Opus && !p.SoundMono, "-af", VideoPlan.OpusLayouts);
        return a.Add("-y").Add(output);
    }
}
