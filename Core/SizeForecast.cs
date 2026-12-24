using System.IO;

namespace Husnexa.Core;

/// <summary>The few facts about a queued file that a size forecast needs.</summary>
public readonly record struct ForecastInput(
    MediaKind Kind, string FileName, long Bytes, double Seconds, int Width, int Height, double Fps, SourceFacts Facts);

/// <summary>
/// A rough "after compressing" size. Quality-based settings have no exact answer
/// (it depends on the picture), so those return a wide range; fixed targets a narrow one.
/// </summary>
public static class SizeForecast
{
    public static (long low, long high) Range(EncodeProfile p, ForecastInput f)
    {
        var mid = Typical(p, f);
        if (mid <= 0) return (0, 0);

        var ext = Path.GetExtension(f.FileName).ToLowerInvariant();
        var (lo, hi) = f.Kind switch
        {
            MediaKind.Audio when p.SoundFormat == AudioTarget.Lossless =>
                ext is ".wav" or ".aiff" or ".aif" ? (0.55, 1.35) : (0.97, 1.03),
            MediaKind.Audio => (0.95, 1.05),
            MediaKind.Image => p.ImageFormat == ImageTarget.WebPLossless ? (0.6, 1.4) : (0.5, 2.0),
            _ => p.Rate switch
            {
                RateMode.TargetSize => (0.9, 1.0),
                RateMode.Bitrate    => (0.9, 1.1),
                _                   => (0.6, 1.6),
            },
        };
        return ((long)(mid * lo), (long)(mid * hi));
    }

    private static long Typical(EncodeProfile p, ForecastInput f) => f.Kind switch
    {
        MediaKind.Audio => AudioFile(p, f),
        MediaKind.Image => ImageFile(p, f),
        _               => VideoFile(p, f),
    };

    private static long AudioFile(EncodeProfile p, ForecastInput f)
    {
        var kept = p.KeptSeconds(f.Seconds);
        if (kept <= 0) return 0;

        if (p.SoundFormat == AudioTarget.Lossless)
        {
            var ext   = Path.GetExtension(f.FileName).ToLowerInvariant();
            var ratio = ext is ".wav" or ".aiff" or ".aif" ? 0.55 : 0.97;
            var share = f.Seconds > 0 ? kept / f.Seconds : 1;
            return (long)(f.Bytes * ratio * share);
        }
        var kbps = Math.Clamp(p.SoundKbps, 32, 320);
        return (long)(kbps * 125.0 * kept * (p.SoundMono ? 0.85 : 1));
    }

    private static long ImageFile(EncodeProfile p, ForecastInput f)
    {
        if (f.Bytes <= 0) return 0;
        var src  = Path.GetExtension(f.FileName).ToLowerInvariant();
        var out_ = OutputNaming.Extension(p, MediaKind.Image, src);
        var q    = Math.Clamp(p.ImageQuality, 1, 100) / 100.0;
        var flat = src is ".png" or ".bmp" or ".tif" or ".tiff";   // graphics compress far better than photos

        double factor = p.ImageFormat == ImageTarget.WebPLossless
            ? (flat ? 0.7 : 1.6)
            : out_ switch
            {
                ".png"  => src == ".png" ? 0.85 : flat ? 0.6 : 2.0,
                ".webp" => (flat ? 0.12 : 0.45) * (0.4 + q),
                _       => (flat ? 0.18 : 0.6)  * (0.4 + q),
            };

        if (p.ImageLongSide > 0 && f.Width > 0 && f.Height > 0)
        {
            var longSide = Math.Max(f.Width, f.Height);
            if (longSide > p.ImageLongSide)
                factor *= Math.Pow((double)p.ImageLongSide / longSide, 2);
        }
        return (long)(f.Bytes * factor);
    }

    private static long VideoFile(EncodeProfile p, ForecastInput f)
    {
        var kept = p.KeptSeconds(f.Seconds);
        if (kept <= 0) return 0;
        if (p.Rate == RateMode.TargetSize) return (long)p.TargetMb * 1_048_576;

        var plan = VideoPlan.Decide(p, f.Facts);
        var audioKbps = p.Audio switch
        {
            AudioChoice.Strip => 0,
            AudioChoice.Keep  => f.Facts.AudioCodecs.Count == 0 ? 0
                                 : f.Facts.AudioKbps.All(k => k > 0) ? f.Facts.AudioKbps.Sum()
                                 : 192 * f.Facts.AudioCodecs.Count,
            _                 => p.AudioKbps * f.Facts.AudioCodecs.Count,
        };

        double videoKbps;
        if (p.Rate == RateMode.Bitrate) videoKbps = p.VideoKbps;
        else
        {
            if (f.Width <= 0 || f.Height <= 0) return 0;
            var (w, h) = plan.ScaledSize(f.Width, f.Height);
            var fps    = f.Fps > 0 ? f.Fps : 30;
            // x264 at CRF 23 spends about 0.07 bits per pixel; every +6 CRF halves that.
            var bpp   = 0.07 * Math.Pow(2, (23 - p.Crf) / 6.0);
            var codec = plan.Codec switch
            {
                VideoCodec.H265 => 0.6,
                VideoCodec.VP9  => 0.65,
                VideoCodec.AV1  => 0.5,
                _               => 1.0,
            };
            videoKbps = w * h * fps * bpp * codec / 1000.0;
        }
        return (long)((videoKbps + audioKbps) * 125.0 * kept);
    }
}
