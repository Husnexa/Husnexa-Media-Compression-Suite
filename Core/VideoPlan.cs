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
            if (gpu is not null && gpu.Maker != Core.GpuMaker.Nvidia && codec == VideoCodec.H265)
            {
                gpu = null;
                notes.Add($"{label} source: encoding on the CPU for full 10-bit quality.");
            }
        }

        // "Lossless" is only real on NVIDIA and on the CPU encoders; AMD and Intel stop just short of it.
        if (p.Rate == RateMode.Crf && p.Crf <= 0 && gpu is not null && gpu.Maker != Core.GpuMaker.Nvidia &&
            codec is VideoCodec.H264 or VideoCodec.H265)
        {
            gpu = null;
            notes.Add("Lossless quality: encoding on the CPU, because this graphics card cannot do it.");
        }

        var hwEncoder = gpu?.EncoderFor(codec);
        if (gpu is not null && hwEncoder is null && codec == VideoCodec.H265)
            notes.Add($"{gpu.Label} cannot encode H.265: encoding on the CPU.");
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

    /// <summary>What the user should know about the audio and the size target, for a file of this length.</summary>
    public IEnumerable<string> LengthNotes(double seconds)
    {
        if (_p.Audio == AudioChoice.Keep && _src.AudioCodecs.Count > 0)
        {
            var tracks = AudioTracks(seconds);
            for (var i = 0; i < tracks.Count; i++)
                if (!tracks[i].IsCopy)
                    yield return $"audio track {i + 1} ({_src.AudioCodecs[i].ToUpperInvariant()}) cannot be kept as it is " +
                                 (CanHold(_src.AudioCodecs[i]) ? "within this file size" : $"in a {Container} file") +
                                 $": converting it to {(tracks[i].Codec == "libopus" ? "Opus" : "AAC")} {tracks[i].Kbps} kbps.";
        }
        if (_p.Rate == RateMode.TargetSize && seconds > 0 && RoomForVideo(seconds) < MinVideoKbps)
            yield return $"{_p.TargetMb} MB is too little for this length: the result will be bigger.";
    }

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
             // Not "qsv": that leaves the frames on the card, where the scale filter cannot read them
             .AddIf(Encoder.Contains("qsv") || Encoder.Contains("amf"), "-hwaccel", "d3d11va");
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
        else AddAudio(a, seconds);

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
                AddTuning(a);
                break;

            case RateMode.TargetSize:
                var kbps = TargetKbps(seconds);
                // Intel's single pass runs up to 6% over what it is asked for
                if (Encoder.Contains("qsv")) kbps = Math.Max(MinVideoKbps, (int)(kbps * 0.92));
                a.Add("-b:v", $"{kbps}k");
                if (TwoPass)
                {
                    // ":v" matters: without it the audio encoder looks for a log of its own and gives up
                    a.Add("-pass:v", first ? 1 : 2);
                    a.AddIf(!string.IsNullOrEmpty(passLog), "-passlogfile:v", passLog ?? "");
                }
                else
                {
                    // Hardware encoders ignore -pass, so cap the single pass instead.
                    a.Add("-maxrate", $"{kbps}k").Add("-bufsize", $"{kbps * 2}k");
                }
                AddTuning(a);
                break;
        }
    }

    /// <summary>Speed / quality switches an encoder needs in every rate mode.</summary>
    private void AddTuning(ArgList a)
    {
        if (Encoder.Contains("nvenc"))
            a.Add("-preset", "p7").Add("-tune", "hq").Add("-rc-lookahead", 32).Add("-spatial-aq", 1);
        else if (Encoder == "libvpx-vp9")
            a.Add("-row-mt", 1).Add("-deadline", "good").Add("-cpu-used", 1);
        else if (Encoder == "libaom-av1")
            a.Add("-row-mt", 1).Add("-cpu-used", 4);
    }

    /// <summary>The slider uses x264's 0–51 scale; VP9 and AV1 count 0–63 for the same range.</summary>
    private static int To63(int crf) => (int)Math.Round(crf * 63 / 51.0);

    private void AddConstantQuality(ArgList a)
    {
        var q = _p.Crf;
        if (q <= 0) { AddLossless(a); return; }

        if (Encoder.Contains("nvenc"))
        {
            a.Add("-rc", "vbr").Add("-cq", q).Add("-b:v", "0").Add("-preset", "p7").Add("-tune", "hq")
             .Add("-rc-lookahead", 32).Add("-spatial-aq", 1).Add("-temporal-aq", 1);
        }
        else if (Encoder.Contains("amf"))
        {
            a.Add("-quality", "quality").Add("-rc", "cqp").Add("-qp_i", q).Add("-qp_p", q);
            a.AddIf(Encoder == "h264_amf", "-qp_b", q.ToString());   // the H.265 encoder has no B-frame setting
        }
        else if (Encoder.Contains("qsv"))
        {
            a.Add("-preset", "veryslow").Add("-global_quality", q);
            a.AddIf(Encoder == "h264_qsv", "-look_ahead", "1");      // H.264 only
        }
        else if (Encoder == "libvpx-vp9")
        {
            // -b:v 0 turns -crf into true constant quality (otherwise a low default cap applies)
            a.Add("-crf", To63(q)).Add("-b:v", "0");
            AddTuning(a);
        }
        else if (Encoder == "libaom-av1")
        {
            a.Add("-crf", To63(q)).Add("-b:v", "0");
            AddTuning(a);
        }
        else a.Add("-crf", q);
    }

    /// <summary>Slider at 0. Each encoder has its own switch for "every pixel identical".</summary>
    private void AddLossless(ArgList a)
    {
        if (Encoder.Contains("nvenc")) { a.Add("-preset", "p7").Add("-tune", "lossless"); return; }
        switch (Encoder)
        {
            case "libx265":    a.Add("-x265-params", "lossless=1"); break;
            case "libvpx-vp9": a.Add("-lossless", 1); AddTuning(a); break;
            case "libaom-av1": a.Add("-crf", 0).Add("-b:v", "0"); AddTuning(a); break;
            default:           a.Add("-crf", 0); break;
        }
    }

    private void AddSpeedPreset(ArgList a)
    {
        if (OnGpu) return;
        // "slow" is x264's quality sweet spot; x265 "slow" costs far more time than it gives.
        if (Codec == VideoCodec.H264) a.Add("-preset", "slow");
        else if (Codec == VideoCodec.H265) a.Add("-preset", "medium");
    }

    /// <summary>Video bit rate that makes the whole file land near the chosen size.</summary>
    public int TargetKbps(double seconds) => Math.Max(MinVideoKbps, RoomForVideo(seconds));

    private const int MinVideoKbps = 100;

    /// <summary>Everything the size target allows per second, less ~1.5% for the container itself.</summary>
    private double TotalKbps(double seconds) => _p.TargetMb * 8192.0 * 0.985 / (seconds > 0 ? seconds : 60.0);

    private int RoomForVideo(double seconds) =>
        (int)(TotalKbps(seconds) - AudioTracks(seconds).Sum(t => t.Kbps));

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

    /// <summary>libopus refuses some surround layouts, such as the "5.1(side)" of AC-3 and DTS; this renames them.</summary>
    public const string OpusLayouts = "aformat=channel_layouts=7.1|5.1|quad|stereo|mono";

    /// <summary>What happens to one audio track. Kbps is what it will take up, so a size target can leave room.</summary>
    private readonly record struct AudioTrackPlan(string Codec, int Kbps)
    {
        public bool IsCopy => Codec == "copy";
    }

    private bool CanHold(string codec) =>
        Container == ".mkv" || (IsWebm ? WebmFriendly : Mp4Friendly).Contains(codec);

    private IReadOnlyList<AudioTrackPlan> AudioTracks(double seconds)
    {
        if (_p.Audio == AudioChoice.Strip) return [];

        // Nothing is known about the file yet (command preview): assume one ordinary track
        var probed = _src.Seconds > 0 || _src.AudioCodecs.Count > 0;
        if (probed && _src.AudioCodecs.Count == 0) return [];
        var count = Math.Max(1, _src.AudioCodecs.Count);

        if (_p.Audio != AudioChoice.Keep)
        {
            var lib = IsWebm ? "libopus" : _p.Audio switch
            {
                AudioChoice.Mp3  => "libmp3lame",
                AudioChoice.Opus => "libopus",
                _                => "aac",
            };
            return Enumerable.Repeat(new AudioTrackPlan(lib, _p.AudioKbps), count).ToList();
        }

        if (!probed) return [new("copy", 256)];

        var better = IsWebm ? new AudioTrackPlan("libopus", 256) : new AudioTrackPlan("aac", 320);
        var tracks = _src.AudioCodecs
            .Select((c, i) => CanHold(c) ? new AudioTrackPlan("copy", _src.AudioKbps.ElementAtOrDefault(i)) : better)
            .ToList();

        // A fixed file size: the original audio stays only when its size is known and leaves room for the picture
        if (_p.Rate == RateMode.TargetSize)
        {
            var total = TotalKbps(seconds);
            if (tracks.Any(t => t.Kbps <= 0) || tracks.Sum(t => t.Kbps) > total * 0.4)
            {
                var each = (int)Math.Clamp(total * 0.25 / count, 48, 192);
                return tracks.Select(t => t.IsCopy && t.Kbps > 0 && t.Kbps <= each ? t : better with { Kbps = each }).ToList();
            }
        }
        return tracks;
    }

    private void AddAudio(ArgList a, double seconds)
    {
        var tracks = AudioTracks(seconds);
        var same   = tracks.Distinct().Count() <= 1 || tracks.All(t => t.IsCopy);

        for (var i = 0; i < (same ? Math.Min(1, tracks.Count) : tracks.Count); i++)
        {
            var at = same ? "" : $":{i}";
            a.Add("-c:a" + at, tracks[i].Codec);
            if (tracks[i].IsCopy) continue;
            a.Add("-b:a" + at, $"{tracks[i].Kbps}k");
            a.AddIf(tracks[i].Codec == "libopus", "-filter:a" + at, OpusLayouts);
        }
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
