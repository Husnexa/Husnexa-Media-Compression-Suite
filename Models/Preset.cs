using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using Husnexa.Core;
using Husnexa.Services;

namespace Husnexa.Models;

/// <summary>
/// A named set of video settings. The JSON names are the ones already written to users'
/// presets.json, so presets saved by earlier versions keep loading.
/// </summary>
public sealed class Preset
{
    [JsonPropertyName("name")]             public string Name { get; set; } = "";
    [JsonPropertyName("isBuiltIn")]        public bool   BuiltIn { get; set; }

    [JsonPropertyName("codec")]            public VideoCodec Codec { get; set; } = VideoCodec.H264;
    [JsonPropertyName("qualityMode")]      public RateMode   Rate  { get; set; } = RateMode.Crf;
    [JsonPropertyName("crf")]              public int Crf       { get; set; } = 18;
    [JsonPropertyName("bitrateKbps")]      public int VideoKbps { get; set; } = 2000;
    [JsonPropertyName("targetSizeMB")]     public int TargetMb  { get; set; } = 50;

    [JsonPropertyName("resMode")]          public FrameSize Frame { get; set; } = FrameSize.Original;
    /// <summary>0 = 4K, 1 = 1080p, 2 = 720p, 3 = 480p, 4 = 360p.</summary>
    [JsonPropertyName("resPresetIdx")]     public int SizeIndex    { get; set; } = 1;
    [JsonPropertyName("customWidth")]      public int CustomWidth  { get; set; } = 1920;
    [JsonPropertyName("customHeight")]     public int CustomHeight { get; set; } = 1080;
    [JsonPropertyName("maintainAspect")]   public bool KeepAspect  { get; set; } = true;

    /// <summary>0 keep original · 1 AAC · 2 MP3 · 3 Opus · 4 strip.</summary>
    [JsonPropertyName("audioCodecIndex")]  public int AudioIndex { get; set; }
    [JsonPropertyName("audioBitrateKbps")] public int AudioKbps  { get; set; } = 128;
    [JsonPropertyName("customFlags")]      public string ExtraFlags { get; set; } = "";

    [JsonIgnore] public string Badge => BuiltIn ? "built-in" : "custom";

    [JsonIgnore]
    public string Summary
    {
        get
        {
            var codec = Codec switch { VideoCodec.H265 => "H.265", VideoCodec.VP9 => "VP9", VideoCodec.AV1 => "AV1", _ => "H.264" };
            var quality = Rate switch
            {
                RateMode.Crf        => $"CRF {Crf}",
                RateMode.Bitrate    => $"{VideoKbps} kbps",
                _                   => $"{TargetMb} MB",
            };
            var size = Frame switch
            {
                FrameSize.Original => "original size",
                FrameSize.Preset   => Sizes.Label(SizeIndex),
                _                  => $"{CustomWidth}×{CustomHeight}",
            };
            return $"{codec} · {quality} · {size}";
        }
    }
}

/// <summary>The resolution presets offered in the app (index 0…4).</summary>
public static class Sizes
{
    private static readonly int[]    ShortSides = [2160, 1080, 720, 480, 360];
    private static readonly string[] Labels     = ["4K", "1080p", "720p", "480p", "360p"];

    public static int ShortSideAt(int index) => ShortSides[Math.Clamp(index, 0, ShortSides.Length - 1)];
    public static string Label(int index)    => Labels[Math.Clamp(index, 0, Labels.Length - 1)];
}

/// <summary>Built-in presets plus the user's own, kept in %APPDATA%\Husnexa\presets.json.</summary>
public sealed class PresetStore
{
    private static readonly string FilePath = JsonFile.PathOf("presets.json");

    private static readonly JsonSerializerOptions Json = new() { WriteIndented = true, PropertyNameCaseInsensitive = true };

    // Also understands "codec": "H265" in a file edited by hand. Writing keeps the numbers older versions read.
    private static readonly JsonSerializerOptions Lenient =
        new() { PropertyNameCaseInsensitive = true, Converters = { new JsonStringEnumConverter() } };

    public static IReadOnlyList<Preset> BuiltIn { get; } =
    [
        Make("Web 1080p",           VideoCodec.H264, RateMode.Crf, crf: 20, sizeIndex: 1, audio: 0, kbps: 128),
        Make("Web 720p",            VideoCodec.H264, RateMode.Crf, crf: 22, sizeIndex: 2, audio: 0, kbps: 128),
        Make("Archive HQ",          VideoCodec.H265, RateMode.Crf, crf: 18, sizeIndex: -1, audio: 0, kbps: 192),
        // Same target as the Discord quick button: free uploads stop at 10 MB
        Make("Discord (10 MB)",     VideoCodec.H264, RateMode.TargetSize, mb: 9,  sizeIndex: 2, audio: 1, kbps: 96),
        Make("Twitter / X (10 MB)", VideoCodec.H264, RateMode.TargetSize, mb: 10, sizeIndex: 2, audio: 1, kbps: 128),
        Make("Mobile",              VideoCodec.H264, RateMode.Crf, crf: 26, sizeIndex: 3, audio: 1, kbps: 96),
    ];

    private static Preset Make(string name, VideoCodec codec, RateMode rate, int crf = 18, int mb = 50,
                               int sizeIndex = -1, int audio = 0, int kbps = 128) => new()
    {
        Name = name, BuiltIn = true, Codec = codec, Rate = rate, Crf = crf, TargetMb = mb,
        Frame = sizeIndex < 0 ? FrameSize.Original : FrameSize.Preset,
        SizeIndex = Math.Max(sizeIndex, 1), AudioIndex = audio, AudioKbps = kbps,
    };

    public List<Preset> LoadMine() => JsonFile.Load(FilePath, Read, new List<Preset>());

    /// <summary>One unreadable preset is skipped (the file is copied aside first); the others still load.</summary>
    private static List<Preset> Read(string text)
    {
        var mine = new List<Preset>();
        var damaged = false;
        foreach (var node in JsonNode.Parse(text)?.AsArray() ?? [])
        {
            try { if (node.Deserialize<Preset>(Lenient) is { Name.Length: > 0 } p) mine.Add(p); }
            catch (JsonException) { damaged = true; }
        }
        if (damaged) JsonFile.SetAside(FilePath);
        return mine;
    }

    /// <summary>Throws when %APPDATA% cannot be written; the caller tells the user.</summary>
    public void SaveMine(IEnumerable<Preset> presets) => JsonFile.Save(FilePath, presets.ToList(), Json);
}
