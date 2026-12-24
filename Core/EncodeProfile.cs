namespace Husnexa.Core;

public enum GpuMaker { Unknown, Nvidia, Amd, Intel }

/// <summary>A graphics card that passed a real test-encode, and the encoders it offers.</summary>
public sealed record HardwareProfile(GpuMaker Maker, string Label, string BadgeHex, string? H264, string? H265)
{
    public string? EncoderFor(VideoCodec codec) => codec switch
    {
        VideoCodec.H264 => H264,
        VideoCodec.H265 => H265,
        _               => null,
    };
}

/// <summary>Everything the user can choose, for every kind of file. Plain data, no UI.</summary>
public sealed record EncodeProfile
{
    // ── Video ────────────────────────────────────────────────────────────────
    public VideoCodec Codec     { get; init; } = VideoCodec.H264;
    public RateMode   Rate      { get; init; } = RateMode.Crf;
    public int        Crf       { get; init; } = 18;
    public int        VideoKbps { get; init; } = 2000;
    public int        TargetMb  { get; init; } = 50;

    public FrameSize  Frame        { get; init; } = FrameSize.Original;
    /// <summary>Shorter side in pixels for <see cref="FrameSize.Preset"/> (1080 = "1080p").</summary>
    public int        ShortSide    { get; init; } = 1080;
    public int        CustomWidth  { get; init; } = 1920;
    public int        CustomHeight { get; init; } = 1080;
    public bool       KeepAspect   { get; init; } = true;

    public AudioChoice Audio     { get; init; } = AudioChoice.Keep;
    public int         AudioKbps { get; init; } = 128;

    /// <summary>Free-form extra FFmpeg options typed by the user.</summary>
    public string ExtraFlags { get; init; } = "";

    // ── Trim (video and audio) ───────────────────────────────────────────────
    public double? TrimFrom { get; init; }
    public double? TrimTo   { get; init; }

    public bool IsTrimmed => TrimFrom is > 0 || TrimTo is > 0;

    /// <summary>A still picture has no length, so the trim boxes never apply to it.</summary>
    public bool Trims(MediaKind kind) => kind != MediaKind.Image && IsTrimmed;

    // ── Images ───────────────────────────────────────────────────────────────
    public ImageTarget ImageFormat   { get; init; } = ImageTarget.WebP;
    public int         ImageQuality  { get; init; } = 85;
    /// <summary>Longest side in pixels; 0 keeps the original size.</summary>
    public int         ImageLongSide { get; init; }

    // ── Audio files ──────────────────────────────────────────────────────────
    public AudioTarget SoundFormat { get; init; } = AudioTarget.Lossless;
    public int         SoundKbps   { get; init; } = 192;
    public bool        SoundMono   { get; init; }

    // ── Environment ──────────────────────────────────────────────────────────
    public HardwareProfile? Hardware { get; init; }

    /// <summary>Length of the part that will be kept, given the file's full length.</summary>
    public double KeptSeconds(double fullSeconds)
    {
        var from = Math.Max(0, TrimFrom ?? 0);
        var to   = TrimTo is > 0
            ? (fullSeconds > 0 ? Math.Min(TrimTo.Value, fullSeconds) : TrimTo.Value)
            : fullSeconds;
        return Math.Max(0, to - from);
    }
}

/// <summary>What ffprobe found out about one input file.</summary>
public sealed record SourceFacts
{
    public double Seconds { get; init; }
    public int    Width   { get; init; }
    public int    Height  { get; init; }
    public double Fps     { get; init; }

    public string PixFmt    { get; init; } = "";
    public string Transfer  { get; init; } = "";
    public string Primaries { get; init; } = "";
    public string Space     { get; init; } = "";

    public IReadOnlyList<string> AudioCodecs    { get; init; } = [];
    /// <summary>Bit rate of each audio track, in the same order; 0 when the file does not say.</summary>
    public IReadOnlyList<int>    AudioKbps      { get; init; } = [];
    public IReadOnlyList<string> SubtitleCodecs { get; init; } = [];

    /// <summary>Set when an MP4 edit list hides most of the footage (see Prober).</summary>
    public string? EditListProblem { get; init; }

    public bool IsHdr  => Transfer is "smpte2084" or "arib-std-b67";
    public bool IsDeep => System.Text.RegularExpressions.Regex.IsMatch(PixFmt, "(10|12|16)(le|be)");

    public static SourceFacts Unknown { get; } = new();
}
