using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Security.Cryptography;

namespace Husnexa.Engine;

/// <summary>
/// Where the bundled command-line tools live. FFmpeg, FFprobe and MediaInfo are embedded in
/// the exe; on first start (and after an update) they are unpacked to %LOCALAPPDATA%\Husnexa.
/// </summary>
public static class ToolBox
{
    public static string Folder { get; } =
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Husnexa");

    public static string Ffmpeg    => Path.Combine(Folder, "ffmpeg.exe");
    public static string Ffprobe   => Path.Combine(Folder, "ffprobe.exe");
    public static string MediaInfo => Path.Combine(Folder, "MediaInfo.exe");

    // Logical names given to the embedded files in Husnexa.csproj
    private const string ResFfmpeg    = "Husnexa.Assets.ffmpeg.exe";
    private const string ResFfprobe   = "Husnexa.Assets.ffprobe.exe";
    private const string ResMediaInfo = "Husnexa.Assets.MediaInfo.exe";

    private static readonly Assembly Self = typeof(ToolBox).Assembly;

    public static bool FfmpegEmbedded    => Has(ResFfmpeg);
    public static bool MediaInfoEmbedded => Has(ResMediaInfo);
    public static bool FfmpegPresent     => File.Exists(Ffmpeg) && File.Exists(Ffprobe);
    public static bool MediaInfoPresent  => File.Exists(MediaInfo);

    private static bool Has(string name) => Array.IndexOf(Self.GetManifestResourceNames(), name) >= 0;

    /// <summary>Unpacks FFmpeg + FFprobe when they are missing or older than the embedded copy.</summary>
    public static async Task UnpackFfmpegAsync(IProgress<(double percent, string message)>? progress = null,
                                               CancellationToken ct = default)
    {
        Directory.CreateDirectory(Folder);
        var stampFile = Path.Combine(Folder, "ffmpeg.stamp");
        var stamp     = Fingerprint(ResFfmpeg);

        if (FfmpegPresent && File.Exists(stampFile) && File.ReadAllText(stampFile).Trim() == stamp)
        {
            progress?.Report((100, "FFmpeg ready"));
            return;
        }

        progress?.Report((5, "Unpacking FFmpeg…"));
        await CopyOutAsync(ResFfmpeg, Ffmpeg, ct);
        progress?.Report((60, "Unpacking FFprobe…"));
        await CopyOutAsync(ResFfprobe, Ffprobe, ct);
        await File.WriteAllTextAsync(stampFile, stamp, ct);
        progress?.Report((100, "FFmpeg ready"));
    }

    public static async Task UnpackMediaInfoAsync(CancellationToken ct = default)
    {
        if (!MediaInfoEmbedded) return;
        Directory.CreateDirectory(Folder);
        var stampFile = Path.Combine(Folder, "mediainfo.stamp");
        var stamp     = Fingerprint(ResMediaInfo);

        if (MediaInfoPresent && File.Exists(stampFile) && File.ReadAllText(stampFile).Trim() == stamp) return;

        await CopyOutAsync(ResMediaInfo, MediaInfo, ct);
        await File.WriteAllTextAsync(stampFile, stamp, ct);
    }

    private static async Task CopyOutAsync(string resource, string target, CancellationToken ct)
    {
        await using var from = Self.GetManifestResourceStream(resource)
            ?? throw new InvalidOperationException($"'{resource}' is not inside this build — run scripts\\get-tools.ps1 and rebuild.");
        await using var to = new FileStream(target, FileMode.Create, FileAccess.Write, FileShare.None, 1 << 16, useAsync: true);
        await from.CopyToAsync(to, ct);
    }

    private static string Fingerprint(string resource)
    {
        using var s = Self.GetManifestResourceStream(resource);
        if (s is null) return "none";
        return Convert.ToHexString(SHA256.HashData(s))[..20];
    }

    /// <summary>Runs a tool to completion and returns what it printed (stdout, stderr).</summary>
    public static async Task<(int exit, string stdout, string stderr)> CaptureAsync(
        string exe, IEnumerable<string> args, CancellationToken ct = default)
    {
        var psi = new ProcessStartInfo(exe)
        {
            RedirectStandardOutput = true,
            RedirectStandardError  = true,
            UseShellExecute        = false,
            CreateNoWindow         = true,
            StandardOutputEncoding = System.Text.Encoding.UTF8,
        };
        foreach (var a in args) psi.ArgumentList.Add(a);

        using var proc = Process.Start(psi) ?? throw new InvalidOperationException("Could not start " + exe);
        var err = proc.StandardError.ReadToEndAsync(ct);
        var out_ = await proc.StandardOutput.ReadToEndAsync(ct);
        await proc.WaitForExitAsync(ct);
        return (proc.ExitCode, out_, await err);
    }
}
