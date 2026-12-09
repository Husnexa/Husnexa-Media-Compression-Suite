namespace Husnexa.Core;

public enum VideoPass { Single, First, Second }

/// <summary>
/// The final decisions for encoding ONE video: which codec and encoder really run,
/// whether the GPU is used, the container, and why anything was changed.
/// Built once per file from the user's profile and what the file turned out to be.
/// </summary>
public sealed class VideoPlan
{
    public VideoCodec Codec    { get; private init; }
    public string     Encoder  { get; private init; } = "libx264";
    public GpuMaker?  GpuMaker { get; private init; }
    public bool       OnGpu    => GpuMaker is not null;
    public string     Container { get; private init; } = ".mp4";
    public bool       TwoPass  { get; private init; }
    public IReadOnlyList<string> Notes { get; private init; } = [];

    private readonly EncodeProfile _p;
    private readonly SourceFacts   _src;

    private VideoPlan(EncodeProfile p, SourceFacts src) { _p = p; _src = src; }

    // ── Decide ───────────────────────────────────────────────────────────────
    public static VideoPlan Decide(EncodeProfile p, SourceFacts src)
    {
        var notes = new List<string>();
        var codec = p.Codec;
        var gpu   = p.Hardware;

        if (src.IsHdr || src.IsDeep)
        {
            var label = src.IsHdr ? "HDR" : "10-bit";
            if (codec == VideoCodec.H264)
            {
                codec = VideoCodec.H265;
                notes.Add($"{label} source: using H.265 10-bit so the colours survive.");
            }
            // Only NVIDIA's HEVC encoder is trusted with 10-bit here; others use the CPU.
            if (gpu is not null && gpu.Maker != Core.GpuMaker.Nvidia && codec is VideoCodec.H264 or VideoCodec.H265)
            {
                gpu = null;
                notes.Add($"{label} source: encoding on the CPU for full 10-bit quality.");
            }
        }

        var hwEncoder = gpu?.EncoderFor(codec);
        var encoder = hwEncoder ?? codec switch
        {
            VideoCodec.H265 => "libx265",
            VideoCodec.VP9  => "libvpx-vp9",
            VideoCodec.AV1  => "libaom-av1",
            _               => "libx264",
        };

        return new VideoPlan(p, src)
        {
            Codec     = codec,
            Encoder   = encoder,
            GpuMaker  = hwEncoder is null ? null : gpu!.Maker,
            Container = codec switch { VideoCodec.VP9 => ".webm", VideoCodec.AV1 => ".mkv", _ => ".mp4" },
            TwoPass   = p.Rate == RateMode.TargetSize && hwEncoder is null,
            Notes     = notes,
        };
    }

    public bool IsWebm => Container == ".webm";

    public string AudioDescription => _p.Audio switch
    {
        AudioChoice.Keep  => "original (untouched)",
        AudioChoice.Strip => "none",
        _ when IsWebm     => "Opus (WebM needs Opus)",
        AudioChoice.Aac   => "AAC",
        AudioChoice.Mp3   => "MP3",
        _                 => "Opus",
    };

    // ── Build the command ────────────────────────────────────────────────────
    public ArgList Command(string input, string output, VideoPass pass = VideoPass.Single,
                           double seconds = 0, string? passLog = null)
    {
        var a = new ArgList();
        var first = pass == VideoPass.First;

        // Decode on the same GPU that encodes, or the CPU can't feed a fast encoder.
        // Frames are returned to system memory so CPU filters (scale) keep working.
        if (OnGpu)
        {
            a.AddIf(Encoder.Contains("nvenc"), "-hwaccel", "cuda")
             .AddIf(Encoder.Contains("qsv"),   "-hwaccel", "qsv")
             .AddIf(Encoder.Contains("amf"),   "-hwaccel", "d3d11va");
        }

        a.AddIf(_src.EditListProblem is not null, "-ignore_editlist", "1");
        a.AddIf(_p.TrimFrom is > 0, "-ss", ArgList.Seconds(_p.TrimFrom ?? 0));
        a.Add("-i", input);
        if (_p.TrimTo is > 0)
        {
            var len = _p.TrimTo.Value - Math.Max(0, _p.TrimFrom ?? 0);
            a.AddIf(len > 0, "-t", ArgList.Seconds(len));
        }

        // Main picture, every audio track, and the subtitles this container can carry.
        a.Add("-map", "0:V:0?");
        if (!first && _p.Audio != AudioChoice.Strip) a.Add("-map", "0:a?");
        if (!first) AddSubtitles(a);

        a.Add("-c:v", Encoder);
        AddRate(a, first, seconds, passLog);
        AddSpeedPreset(a);
        AddColour(a);

        var filter = ScaleFilter();
        a.AddIf(filter.Length > 0, "-vf", filter);

        if (first)
        {
            a.Add("-an").Add("-sn").Add("-f", "null").Add("NUL");
            return a;
        }

        if (_p.Audio == AudioChoice.Strip) a.Add("-an");
        else AddAudio(a);

        a.AddRaw(_p.ExtraFlags);
        a.Add("-y").Add(output);
        return a;
    }

    /// <summary>The command as shown in the "FFmpeg command" preview (placeholder paths).</summary>
    public string PreviewText() =>
        Command("input.mp4", "output" + Container, TwoPass ? VideoPass.Second : VideoPass.Single).Preview();

    // ── Rate control ─────────────────────────────────────────────────────────
    private void AddRate(ArgList a, bool first, double seconds, string? passLog)
    {
        switch (_p.Rate)
        {
            case RateMode.Crf:
                AddConstantQuality(a);
                break;

            case RateMode.Bitrate:
                a.Add("-b:v", $"{_p.VideoKbps}k");
                AddNvencQuality(a);
                break;

            case RateMode.TargetSize:
                var kbps = TargetKbps(seconds);
                a.Add("-b:v", $"{kbps}k");
                if (TwoPass)
                {
                    a.Add("-pass", first ? 1 : 2);
                    a.AddIf(!string.IsNullOrEmpty(passLog), "-passlogfile", passLog ?? "");
                }
                else
                {
                    // Hardware encoders ignore -pass, so cap the single pass instead.
                    a.Add("-maxrate", $"{kbps}k").Add("-bufsize", $"{kbps * 2}k");
                }
                AddNvencQuality(a);
                break;
        }
    }

    private void AddNvencQuality(ArgList a)
    {
        if (!Encoder.Contains("nvenc")) return;
        a.Add("-preset", "p7").Add("-tune", "hq").Add("-rc-lookahead", 32).Add("-spatial-aq", 1);
    }

    private void AddConstantQuality(ArgList a)
    {
        var q = _p.Crf;
        if (Encoder.Contains("nvenc"))
        {
            a.Add("-rc", "vbr").Add("-cq", q).Add("-b:v", "0").Add("-preset", "p7").Add("-tune", "hq")
             .Add("-rc-lookahead", 32).Add("-spatial-aq", 1).Add("-temporal-aq", 1);
        }
        else if (Encoder.Contains("amf"))
        {
            a.Add("-quality", "quality").Add("-rc", "cqp").Add("-qp_i", q).Add("-qp_p", q).Add("-qp_b", q);
        }
        else if (Encoder.Contains("qsv"))
        {
            a.Add("-preset", "veryslow").Add("-global_quality", q).Add("-look_ahead", 1);
        }
        else if (Encoder == "libvpx-vp9")
        {
            // -b:v 0 turns -crf into true constant quality (otherwise a low default cap applies)
            a.Add("-crf", q).Add("-b:v", "0").Add("-row-mt", 1).Add("-deadline", "good").Add("-cpu-used", 1);
        }
        else if (Encoder == "libaom-av1")
        {
            a.Add("-crf", q).Add("-b:v", "0").Add("-row-mt", 1).Add("-cpu-used", 4);
        }
        else a.Add("-crf", q);
    }

    private void AddSpeedPreset(ArgList a)
    {
        if (OnGpu) return;
        // "slow" is x264's quality sweet spot; x265 "slow" costs far more time than it gives.
        if (Codec == VideoCodec.H264) a.Add("-preset", "slow");
        else if (Codec == VideoCodec.H265) a.Add("-preset", "medium");
    }

    /// <summary>Video bit rate that makes the whole file land near the chosen size.</summary>
    public int TargetKbps(double seconds)
    {
        var secs     = seconds > 0 ? seconds : 60.0;
        var totalKb  = _p.TargetMb * 8192.0;
        var audioKbps = _p.Audio switch
        {
            AudioChoice.Strip => 0,
            AudioChoice.Keep  => 256,   // leave room for a typical original track
            _                 => _p.AudioKbps,
        };
        return Math.Max(100, (int)(totalKb / secs - audioKbps));
    }

    // ── Colour / bit depth ───────────────────────────────────────────────────
    private void AddColour(ArgList a)
    {
        if (!_src.IsHdr && !_src.IsDeep) return;

        if (Encoder.Contains("nvenc")) a.Add("-pix_fmt", "p010le");
        else if (Encoder == "libvpx-vp9") a.Add("-pix_fmt", "yuv420p10le").Add("-profile:v", 2);
        else if (Encoder is "libx265" or "libaom-av1" or "libx264") a.Add("-pix_fmt", "yuv420p10le");

        a.AddIf(_src.Primaries.Length > 0, "-color_primaries", _src.Primaries)
         .AddIf(_src.Transfer.Length  > 0, "-color_trc",       _src.Transfer)
         .AddIf(_src.Space.Length     > 0, "-colorspace",      _src.Space);
    }

    // ── Frame size ───────────────────────────────────────────────────────────
    private string ScaleFilter()
    {
        switch (_p.Frame)
        {
            case FrameSize.Preset:
                var s = _p.ShortSide;
                // The preset limits the SHORT side (so portrait videos stay portrait), never enlarges,
                // and keeps both sides even as yuv420 requires.
                return $"scale='if(gt(iw,ih),-2,trunc(min({s},iw)/2)*2)':'if(gt(iw,ih),trunc(min({s},ih)/2)*2,-2)'";

            case FrameSize.Custom:
                var w = Math.Max(2, _p.CustomWidth  / 2 * 2);
                var h = Math.Max(2, _p.CustomHeight / 2 * 2);
                return _p.KeepAspect ? $"scale={w}:-2" : $"scale={w}:{h}";

            default:
                return "";
        }
    }

    /// <summary>Output size after scaling, for the size estimate.</summary>
    public (int w, int h) ScaledSize(int w, int h)
    {
        if (w <= 0 || h <= 0) return (w, h);
        switch (_p.Frame)
        {
            case FrameSize.Custom:
                return _p.KeepAspect ? (_p.CustomWidth, (int)(h * (double)_p.CustomWidth / w))
                                     : (_p.CustomWidth, _p.CustomHeight);
            case FrameSize.Preset:
                var shortSide = Math.Min(w, h);
                if (shortSide <= _p.ShortSide) return (w, h);
                var k = (double)_p.ShortSide / shortSide;
                return ((int)(w * k), (int)(h * k));
            default:
                return (w, h);
        }
    }

    // ── Audio ────────────────────────────────────────────────────────────────
    private static readonly HashSet<string> Mp4Friendly  = new(StringComparer.OrdinalIgnoreCase)
        { "aac", "mp3", "ac3", "eac3", "alac" };
    private static readonly HashSet<string> WebmFriendly = new(StringComparer.OrdinalIgnoreCase)
        { "opus", "vorbis" };

    private void AddAudio(ArgList a)
    {
        if (_p.Audio == AudioChoice.Keep)
        {
            var known = _src.AudioCodecs.Count > 0;
            var fits  = !known || Container == ".mkv" ||
                        _src.AudioCodecs.All(c => (IsWebm ? WebmFriendly : Mp4Friendly).Contains(c));
            if (fits) a.Add("-c:a", "copy");
            else if (IsWebm) a.Add("-c:a", "libopus").Add("-b:a", "256k");
            else a.Add("-c:a", "aac").Add("-b:a", "320k");
            return;
        }

        var lib = IsWebm ? "libopus" : _p.Audio switch
        {
            AudioChoice.Mp3  => "libmp3lame",
            AudioChoice.Opus => "libopus",
            _                => "aac",
        };
        a.Add("-c:a", lib).Add("-b:a", $"{_p.AudioKbps}k");
    }

    // ── Subtitles ────────────────────────────────────────────────────────────
    private static readonly HashSet<string> TextSubs = new(StringComparer.OrdinalIgnoreCase)
        { "subrip", "srt", "ass", "ssa", "mov_text", "webvtt", "text" };

    private void AddSubtitles(ArgList a)
    {
        var subs = _src.SubtitleCodecs;
        if (subs.Count == 0) return;

        if (Container == ".mkv")
        {
            // Matroska takes almost everything as it is; MP4's mov_text must become SRT.
            for (var i = 0; i < subs.Count; i++)
            {
                a.Add("-map", $"0:s:{i}");
                a.Add($"-c:s:{i}", subs[i].Equals("mov_text", StringComparison.OrdinalIgnoreCase) ? "srt" : "copy");
            }
            return;
        }

        // MP4 and WebM can only hold text subtitles.
        var kept = 0;
        for (var i = 0; i < subs.Count; i++)
        {
            if (!TextSubs.Contains(subs[i])) continue;
            a.Add("-map", $"0:s:{i}");
            kept++;
        }
        a.AddIf(kept > 0, "-c:s", IsWebm ? "webvtt" : "mov_text");
    }
}
