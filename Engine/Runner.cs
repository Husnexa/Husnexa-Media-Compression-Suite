using System.Diagnostics;
using System.Globalization;
using System.IO;
using Husnexa.Core;

namespace Husnexa.Engine;

public readonly record struct RunProgress(double Percent, string Speed, string Bitrate, string Eta);

/// <summary>
/// Runs one FFmpeg command and reports progress. Progress comes from FFmpeg's own
/// machine-readable "-progress" stream (key=value lines), not from scraping the console text.
/// </summary>
public static class Runner
{
    /// <returns>Null when FFmpeg succeeded, otherwise its own words about what went wrong ("" if it gave none).</returns>
    public static async Task<string?> RunAsync(
        IReadOnlyList<string> args,
        double totalSeconds,
        IProgress<RunProgress>? progress,
        Action<string>? log,
        CancellationToken ct)
    {
        if (!File.Exists(ToolBox.Ffmpeg))
            throw new FileNotFoundException("FFmpeg is not unpacked yet.", ToolBox.Ffmpeg);

        var psi = new ProcessStartInfo(ToolBox.Ffmpeg)
        {
            RedirectStandardOutput = true,
            RedirectStandardError  = true,
            UseShellExecute        = false,
            CreateNoWindow         = true,
        };
        foreach (var a in new[] { "-hide_banner", "-nostats", "-progress", "pipe:1" }) psi.ArgumentList.Add(a);
        foreach (var a in args) psi.ArgumentList.Add(a);

        using var proc = new Process { StartInfo = psi };
        var lastLines = new Queue<string>();
        proc.ErrorDataReceived += (_, e) =>
        {
            if (e.Data is not { Length: > 0 } line) return;
            lock (lastLines)
            {
                lastLines.Enqueue(line);
                if (lastLines.Count > 40) lastLines.Dequeue();
            }
            log?.Invoke(line);
        };

        double doneSeconds = 0;
        string speedText = "", bitrateText = "";

        proc.OutputDataReceived += (_, e) =>
        {
            if (e.Data is null) return;
            var eq = e.Data.IndexOf('=');
            if (eq < 0) return;
            var key = e.Data[..eq];
            var val = e.Data[(eq + 1)..].Trim();

            switch (key)
            {
                case "out_time_us":
                case "out_time_ms":   // FFmpeg reports microseconds under both names
                    if (long.TryParse(val, out var us) && us >= 0) doneSeconds = us / 1_000_000.0;
                    break;
                case "bitrate":
                    bitrateText = ParseBitrate(val);
                    break;
                case "speed":
                    speedText = val.EndsWith('x') && double.TryParse(val[..^1], NumberStyles.Float,
                                    CultureInfo.InvariantCulture, out var sp) && sp > 0 ? $"{sp:0.0}×" : "";
                    break;
                case "progress":
                    Publish();
                    break;
            }
        };

        void Publish()
        {
            if (progress is null) return;
            var pct = totalSeconds > 0 ? Math.Min(99.0, doneSeconds / totalSeconds * 100.0) : 0;
            var eta = "";
            if (totalSeconds > 0 && speedText.Length > 0 &&
                double.TryParse(speedText.TrimEnd('×'), NumberStyles.Float, CultureInfo.InvariantCulture, out var s) && s > 0)
                eta = ByteText.Clock((totalSeconds - doneSeconds) / s);
            progress.Report(new RunProgress(pct, speedText, bitrateText, eta));
        }

        proc.Start();
        ChildProcesses.Adopt(proc);
        proc.BeginOutputReadLine();
        proc.BeginErrorReadLine();

        try { await proc.WaitForExitAsync(ct); }
        catch (OperationCanceledException)
        {
            // Only once it has really ended can its half-written file be deleted
            await ChildProcesses.EndAsync(proc);
            throw;
        }
        if (proc.ExitCode == 0) return null;
        lock (lastLines) return FailureText.From(lastLines);
    }

    private static string ParseBitrate(string v)
    {
        // "1234.5kbits/s" or "N/A"
        var i = v.IndexOf("kbits/s", StringComparison.Ordinal);
        return i > 0 && double.TryParse(v[..i], NumberStyles.Float, CultureInfo.InvariantCulture, out var k)
            ? ByteText.Rate(k * 1000) : "";
    }

    /// <summary>One-frame still taken a few seconds in, to show as the file's picture.</summary>
    public static async Task<string?> SnapshotAsync(string path, double seconds, CancellationToken ct = default)
    {
        if (!File.Exists(ToolBox.Ffmpeg)) return null;
        var target = Path.Combine(Path.GetTempPath(), $"hx_{Guid.NewGuid():N}.jpg");

        // 3 s in skips black intros; clips shorter than 6 s use their middle
        var at = seconds is > 0 and < 6 ? seconds / 2 : 3;
        await ToolBox.CaptureAsync(ToolBox.Ffmpeg,
            ["-v", "error", "-ss", ArgList.Seconds(at), "-i", path, "-frames:v", "1",
             "-vf", "scale=248:-2", "-q:v", "4", "-y", target], ct);
        return File.Exists(target) ? target : null;
    }
}
