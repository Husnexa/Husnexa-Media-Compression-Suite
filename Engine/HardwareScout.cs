using System.IO;
using System.Text;
using Husnexa.Core;

namespace Husnexa.Engine;

/// <summary>
/// Finds a graphics card that can really encode video. A card is only accepted after FFmpeg
/// manages to encode a test frame with its encoder — a listed encoder alone proves nothing.
/// </summary>
public static class HardwareScout
{
    private sealed record Candidate(GpuMaker Maker, string Label, string Hex, string H264, string H265);

    // Order matters: dedicated NVIDIA/AMD first, the CPU's built-in Intel graphics last.
    private static readonly Candidate[] Candidates =
    [
        new(GpuMaker.Nvidia, "NVIDIA GPU", "#76B900", "h264_nvenc", "hevc_nvenc"),
        new(GpuMaker.Amd,    "AMD GPU",    "#ED1C24", "h264_amf",   "hevc_amf"),
        new(GpuMaker.Intel,  "Intel iGPU", "#0071C5", "h264_qsv",   "hevc_qsv"),
    ];

    public static async Task<(HardwareProfile? profile, string report)> ScanAsync(CancellationToken ct = default)
    {
        var log = new StringBuilder();
        if (!File.Exists(ToolBox.Ffmpeg))
            return (null, "FFmpeg is not available.");

        var (_, listing, _) = await ToolBox.CaptureAsync(ToolBox.Ffmpeg, ["-hide_banner", "-encoders"], ct);
        if (string.IsNullOrWhiteSpace(listing))
            return (null, "Could not read FFmpeg's encoder list.");

        foreach (var c in Candidates)
        {
            if (!listing.Contains(c.H264))
            {
                log.AppendLine($"{c.H264}: not in this FFmpeg build");
                continue;
            }

            var (ok, why) = await TryEncodeAsync(c.H264, ct);
            if (ok)
            {
                log.AppendLine($"{c.H264}: works");
                // Older cards list H.265 but cannot do it, so it has to pass the same test
                string? h265 = null;
                if (listing.Contains(c.H265))
                {
                    var (ok265, why265) = await TryEncodeAsync(c.H265, ct);
                    if (ok265) h265 = c.H265;
                    log.AppendLine($"{c.H265}: {(ok265 ? "works" : "failed — " + Explain(c.H265, why265))}");
                }
                return (new HardwareProfile(c.Maker, c.Label, c.Hex, c.H264, h265), log.ToString());
            }
            log.AppendLine($"{c.H264}: failed — {Explain(c.H264, why)}");
        }

        return (null, log.ToString());
    }

    private static async Task<(bool ok, string why)> TryEncodeAsync(string encoder, CancellationToken ct)
    {
        // 320x240 in yuv420p is the smallest input every hardware encoder accepts
        var args = new List<string>
        {
            "-v", "error", "-f", "lavfi", "-i", "color=c=black:s=320x240:r=1",
            "-frames:v", "1", "-vf", "format=yuv420p", "-c:v", encoder,
        };
        if (encoder.EndsWith("_amf")) { args.Add("-usage"); args.Add("transcoding"); }
        args.AddRange(["-f", "null", "NUL"]);

        try
        {
            var (exit, _, err) = await ToolBox.CaptureAsync(ToolBox.Ffmpeg, args, ct, limitSeconds: 20);
            return (exit == 0, err.Trim());
        }
        catch (TimeoutException) { return (false, "the graphics driver did not answer"); }
    }

    private static string Explain(string encoder, string raw)
    {
        var first = raw.Split('\n', StringSplitOptions.RemoveEmptyEntries).FirstOrDefault()?.Trim() ?? "no details";
        if (encoder.Contains("amf") && first.Contains("error 10"))
            return "this AMD card is too old for hardware encoding";
        if (encoder.Contains("nvenc") && first.Contains("nvcuda"))
            return "the NVIDIA driver is incomplete (CUDA runtime missing)";
        return first;
    }
}
