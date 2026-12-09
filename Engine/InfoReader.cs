using System.Globalization;
using System.IO;
using System.Text.Json;

namespace Husnexa.Engine;

public sealed record AudioTrack(int Number, string Codec, string Channels, string SampleRate, long Kbps,
                                string Language, string Title, bool IsDefault)
{
    public string ChannelText => Channels switch
    {
        "1" => "Mono", "2" => "Stereo", "6" => "5.1", "8" => "7.1",
        ""  => "", _ => Channels + "ch",
    };

    public string SampleText => long.TryParse(SampleRate, out var hz) ? $"{hz / 1000.0:0.#} kHz" : SampleRate;

    public string Summary => string.Join(" · ",
        new[] { Codec, ChannelText, SampleText, Kbps > 0 ? $"{Kbps} kbps" : "", Language }
            .Where(s => s.Length > 0));
}

public sealed record SubtitleTrack(int Number, string Format, string Language, string Title, bool IsDefault, bool IsForced)
{
    public string Summary => string.Join(" · ",
        new[] { Format, Language, IsForced ? "forced" : "", IsDefault ? "default" : "" }.Where(s => s.Length > 0));
}

/// <summary>Detailed technical description of a file, as printed by MediaInfo.</summary>
public sealed class RichInfo
{
    public string Container = "", WritingApp = "";
    public double Seconds;
    public long   OverallKbps;

    public string VideoFormat = "", Profile = "", FrameRate = "", FrameRateMode = "", BitDepth = "", Chroma = "";
    public string Range = "", Primaries = "", Transfer = "", Scan = "", Aspect = "", HdrFormat = "";
    public int    Width, Height;
    public long   VideoKbps;

    public List<AudioTrack>    Audio     { get; } = new();
    public List<SubtitleTrack> Subtitles { get; } = new();

    public bool   IsHdr => HdrFormat.Length > 0;
    public string Size  => Width > 0 && Height > 0 ? $"{Width}×{Height}" : "";
    public string VideoRate   => Pretty(VideoKbps);
    public string OverallRate => Pretty(OverallKbps);
    public string ProfileText => Profile.Length > 0 ? Profile : VideoFormat;
    public string DepthText   => BitDepth.Length > 0 && BitDepth != "0" ? BitDepth + "-bit" : "";

    public string FpsText =>
        double.TryParse(FrameRate, NumberStyles.Float, CultureInfo.InvariantCulture, out var f)
            ? $"{f:0.###} fps" : FrameRate;

    private static string Pretty(long kbps) =>
        kbps <= 0 ? "" : kbps >= 1000 ? $"{kbps / 1000.0:0.00} Mbps" : $"{kbps} kbps";
}

/// <summary>Asks the bundled MediaInfo for a file's details (JSON output).</summary>
public static class InfoReader
{
    public static async Task<RichInfo> ReadAsync(string path, CancellationToken ct = default)
    {
        var info = new RichInfo();
        if (!ToolBox.MediaInfoPresent || !File.Exists(path)) return info;

        try
        {
            var (_, json, _) = await ToolBox.CaptureAsync(ToolBox.MediaInfo, ["--Output=JSON", path], ct);
            using var doc = JsonDocument.Parse(json);
            if (!doc.RootElement.TryGetProperty("media", out var media) ||
                !media.TryGetProperty("track", out var tracks)) return info;

            foreach (var t in tracks.EnumerateArray())
            {
                switch (Field(t, "@type"))
                {
                    case "General":
                        info.Container   = Field(t, "Format");
                        info.Seconds     = Number(t, "Duration");
                        info.OverallKbps = (long)(Number(t, "OverallBitRate") / 1000);
                        info.WritingApp  = Field(t, "Encoded_Application");
                        break;

                    case "Video" when info.VideoFormat.Length == 0:
                        info.VideoFormat   = Field(t, "Format");
                        info.Profile       = Field(t, "Format_Profile");
                        info.Width         = (int)Number(t, "Width");
                        info.Height        = (int)Number(t, "Height");
                        info.FrameRate     = Field(t, "FrameRate");
                        info.FrameRateMode = Field(t, "FrameRate_Mode");
                        info.VideoKbps     = (long)(Number(t, "BitRate") / 1000);
                        info.BitDepth      = Field(t, "BitDepth");
                        info.Chroma        = Field(t, "ChromaSubsampling");
                        info.Range         = Field(t, "colour_range");
                        info.Primaries     = Field(t, "colour_primaries");
                        info.Transfer      = Field(t, "transfer_characteristics");
                        info.Scan          = Field(t, "ScanType");
                        info.Aspect        = Field(t, "DisplayAspectRatio_String");
                        info.HdrFormat     = Field(t, "HDR_Format");
                        if (info.HdrFormat.Length == 0)
                        {
                            var tr = info.Transfer.ToLowerInvariant();
                            if (tr.Contains("pq")) info.HdrFormat = "HDR10";
                            else if (tr.Contains("hlg")) info.HdrFormat = "HLG";
                        }
                        break;

                    case "Audio":
                        info.Audio.Add(new AudioTrack(info.Audio.Count + 1, Field(t, "Format"),
                            Field(t, "Channels"), Field(t, "SamplingRate"), (long)(Number(t, "BitRate") / 1000),
                            Or(Field(t, "Language"), "und"), Field(t, "Title"), Field(t, "Default") == "Yes"));
                        break;

                    case "Text":
                        info.Subtitles.Add(new SubtitleTrack(info.Subtitles.Count + 1, Field(t, "Format"),
                            Or(Field(t, "Language"), "und"), Field(t, "Title"),
                            Field(t, "Default") == "Yes", Field(t, "Forced") == "Yes"));
                        break;
                }
            }
        }
        catch (OperationCanceledException) { throw; }
        catch { /* unreadable file: return what we have */ }
        return info;
    }

    private static string Field(JsonElement el, string name) =>
        el.TryGetProperty(name, out var p) ? (p.GetString() ?? "").Trim() : "";

    private static double Number(JsonElement el, string name) =>
        double.TryParse(Field(el, name), NumberStyles.Float, CultureInfo.InvariantCulture, out var v) ? v : 0;

    private static string Or(string v, string fallback) => v.Length > 0 ? v : fallback;
}
