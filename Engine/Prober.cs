using System.Globalization;
using System.IO;
using System.Text.Json;
using Husnexa.Core;

namespace Husnexa.Engine;

/// <summary>What the file list shows for a source: filled in from one ffprobe call.</summary>
public sealed record ProbeReport(
    SourceFacts Facts,
    string Duration, string Resolution, string Codec, string Fps, string Bitrate);

/// <summary>Reads a media file with ffprobe — one call gives everything Husnexa needs.</summary>
public static class Prober
{
    private static readonly string[] Args =
        ["-v", "quiet", "-print_format", "json", "-show_streams", "-show_format"];

    public static async Task<ProbeReport?> ReadAsync(string path, CancellationToken ct = default)
    {
        if (!File.Exists(ToolBox.Ffprobe)) return null;

        try
        {
            var (_, json, _) = await ToolBox.CaptureAsync(ToolBox.Ffprobe, [.. Args, path], ct);
            using var doc = JsonDocument.Parse(json);
            return Interpret(doc.RootElement, path);
        }
        catch (OperationCanceledException) { throw; }
        catch { return null; }
    }

    private static ProbeReport Interpret(JsonElement root, string path)
    {
        double seconds = 0, fps = 0, videoSeconds = 0, frames = 0, audioSeconds = 0;
        int w = 0, h = 0;
        string codec = "", pix = "", trc = "", prim = "", space = "", bitrate = "";
        var audio = new List<string>();
        var audioKbps = new List<int>();
        var subs  = new List<string>();
        var haveVideo = false;

        if (root.TryGetProperty("format", out var fmt))
        {
            seconds = Num(fmt, "duration");
            var bps = Num(fmt, "bit_rate");
            bitrate = ByteText.Rate(bps);
        }

        if (root.TryGetProperty("streams", out var streams))
        {
            foreach (var s in streams.EnumerateArray())
            {
                var type = Text(s, "codec_type");
                var name = Text(s, "codec_name");

                switch (type)
                {
                    case "video" when !haveVideo && !IsCoverArt(s):
                        haveVideo = true;
                        codec = name.ToUpperInvariant();
                        w = (int)Num(s, "width");
                        h = (int)Num(s, "height");
                        fps = Rate(Text(s, "avg_frame_rate"));
                        if (fps <= 0) fps = Rate(Text(s, "r_frame_rate"));
                        videoSeconds = Num(s, "duration");
                        frames = Num(s, "nb_frames");
                        pix  = Clean(Text(s, "pix_fmt"));
                        trc  = Clean(Text(s, "color_transfer"));
                        prim = Clean(Text(s, "color_primaries"));
                        space = Clean(Text(s, "color_space"));
                        break;
                    case "audio":
                        audio.Add(name);
                        audioKbps.Add((int)Math.Ceiling(TrackBits(s) / 1000));
                        if (audioSeconds <= 0) audioSeconds = Num(s, "duration");
                        break;
                    case "subtitle":
                        subs.Add(name);
                        break;
                }
            }
        }

        var facts = new SourceFacts
        {
            Seconds = seconds, Width = w, Height = h, Fps = fps,
            PixFmt = pix, Transfer = trc, Primaries = prim, Space = space,
            AudioCodecs = audio, AudioKbps = audioKbps, SubtitleCodecs = subs,
            EditListProblem = HiddenFootage(path, videoSeconds, frames, fps, audioSeconds > 0 ? audioSeconds : seconds),
        };

        return new ProbeReport(
            facts,
            ByteText.Clock(seconds),
            w > 0 && h > 0 ? $"{w}×{h}" : "",
            codec,
            fps > 0 ? $"{fps:0.##} fps" : "",
            bitrate);
    }

    /// <summary>
    /// Some MP4 writers overflow a 32-bit field in the edit list on very long recordings, so
    /// FFmpeg would read only the first minutes of video and then encode audio alone.
    /// Signature: the track holds far more frames than its edited duration (&gt; 2×) AND the
    /// whole-file/audio length matches those frames (within 2%). A real trim cuts audio too,
    /// so it does not match. Returns a reason, or null when the file looks normal.
    /// </summary>
    private static string? HiddenFootage(string path, double videoSeconds, double frames, double fps, double fullSeconds)
    {
        var ext = Path.GetExtension(path).ToLowerInvariant();
        if (ext is not (".mp4" or ".m4v" or ".mov")) return null;
        if (videoSeconds <= 0 || frames <= 0 || fps <= 0 || fullSeconds <= 0) return null;

        var span = frames / fps;
        if (span <= videoSeconds * 2) return null;
        if (Math.Abs(fullSeconds - span) / span > 0.02) return null;

        return string.Create(CultureInfo.InvariantCulture,
            $"the edit list says {videoSeconds:0}s but the track holds {frames:0} frames ({span:0}s at {fps:0.##} fps)");
    }

    /// <summary>Bits per second of one track. Matroska keeps it in a "BPS" tag instead of the usual field.</summary>
    private static double TrackBits(JsonElement s)
    {
        var bits = Num(s, "bit_rate");
        if (bits > 0 || !s.TryGetProperty("tags", out var tags) || tags.ValueKind != JsonValueKind.Object) return bits;
        foreach (var t in tags.EnumerateObject())
            if (t.Name.Equals("BPS", StringComparison.OrdinalIgnoreCase) || t.Name.StartsWith("BPS-", StringComparison.OrdinalIgnoreCase))
                return Num(tags, t.Name);
        return 0;
    }

    private static bool IsCoverArt(JsonElement s) =>
        s.TryGetProperty("disposition", out var d) && d.TryGetProperty("attached_pic", out var ap) && ap.ValueKind == JsonValueKind.Number && ap.GetInt32() == 1;

    private static string Clean(string v) => v == "unknown" ? "" : v;

    private static string Text(JsonElement el, string name) =>
        el.TryGetProperty(name, out var p)
            ? (p.ValueKind == JsonValueKind.String ? p.GetString() ?? "" : p.ToString())
            : "";

    private static double Num(JsonElement el, string name) =>
        double.TryParse(Text(el, name), NumberStyles.Float, CultureInfo.InvariantCulture, out var v) ? v : 0;

    private static double Rate(string fraction)
    {
        var parts = fraction.Split('/');
        return parts.Length == 2 &&
               double.TryParse(parts[0], NumberStyles.Float, CultureInfo.InvariantCulture, out var n) &&
               double.TryParse(parts[1], NumberStyles.Float, CultureInfo.InvariantCulture, out var d) && d > 0
            ? n / d : 0;
    }
}
