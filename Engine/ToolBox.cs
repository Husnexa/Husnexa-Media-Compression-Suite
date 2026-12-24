using System.Diagnostics;
using System.IO;
using System.Reflection;

namespace Husnexa.Engine;

/// <summary>
/// Where the bundled command-line tools live. The installer puts FFmpeg, FFprobe and MediaInfo in
/// a "tools" folder next to the exe and they are used right there. The single-file build carries them
/// inside the exe instead and unpacks them to its own %LOCALAPPDATA% folder on first start.
/// </summary>
public static class ToolBox
{
    private static readonly string Installed = Path.Combine(AppContext.BaseDirectory, "tools");

    // Not plain "Husnexa": other Husnexa apps keep their own files, FFmpeg included, in that folder.
    private static readonly string Unpacked =
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                     "Husnexa - Media Compression Suite", "tools");

    public static string Folder { get; } =
        File.Exists(Path.Combine(Installed, "ffmpeg.exe")) ? Installed : Unpacked;

    /// <summary>True when the installer placed the tools beside the exe, so nothing needs unpacking.</summary>
    public static bool IsInstalled { get; } = Folder == Installed;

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
        var stamp     = Stamp();

        if (IsCurrent(ResFfmpeg, Ffmpeg) && IsCurrent(ResFfprobe, Ffprobe) && ReadStamp(stampFile) == stamp)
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
        var stamp     = Stamp();

        if (IsCurrent(ResMediaInfo, MediaInfo) && ReadStamp(stampFile) == stamp) return;

        await CopyOutAsync(ResMediaInfo, MediaInfo, ct);
        await File.WriteAllTextAsync(stampFile, stamp, ct);
    }

    private static async Task CopyOutAsync(string resource, string target, CancellationToken ct)
    {
        await using var from = Self.GetManifestResourceStream(resource)
            ?? throw new InvalidOperationException($"'{resource}' is not inside this build — run scripts\\get-tools.ps1 and rebuild.");
        // Written beside the target first: an interrupted start never leaves half an exe behind
        var fresh = target + ".new";
        await using (var to = new FileStream(fresh, FileMode.Create, FileAccess.Write, FileShare.None, 1 << 16, useAsync: true))
            await from.CopyToAsync(to, ct);
        File.Move(fresh, target, overwrite: true);
    }

    /// <summary>Identifies this build of Husnexa; every build has its own id, so an update unpacks again.</summary>
    private static string Stamp() => Self.ManifestModule.ModuleVersionId.ToString("N");

    private static string ReadStamp(string file)
    {
        try { return File.Exists(file) ? File.ReadAllText(file).Trim() : ""; } catch { return ""; }
    }

    private static bool IsCurrent(string resource, string file)
    {
        using var s = Self.GetManifestResourceStream(resource);
        return s is not null && File.Exists(file) && new FileInfo(file).Length == s.Length;
    }

    /// <summary>
    /// Runs a tool to completion and returns what it printed (stdout, stderr). A tool that hangs (a stuck
    /// graphics driver, a dead network drive) is ended after <paramref name="limitSeconds"/>: TimeoutException.
    /// </summary>
    public static async Task<(int exit, string stdout, string stderr)> CaptureAsync(
        string exe, IEnumerable<string> args, CancellationToken ct = default, int limitSeconds = 60)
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
        ChildProcesses.Adopt(proc);
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(ct);
        limit.CancelAfter(TimeSpan.FromSeconds(limitSeconds));
        try
        {
            var err  = proc.StandardError.ReadToEndAsync(limit.Token);
            var out_ = await proc.StandardOutput.ReadToEndAsync(limit.Token);
            await proc.WaitForExitAsync(limit.Token);
            return (proc.ExitCode, out_, await err);
        }
        catch (OperationCanceledException)
        {
            await ChildProcesses.EndAsync(proc);
            ct.ThrowIfCancellationRequested();
            throw new TimeoutException($"{Path.GetFileName(exe)} did not answer within {limitSeconds} seconds.");
        }
    }
}
