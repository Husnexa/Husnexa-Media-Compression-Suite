using System.Diagnostics;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text.Json;

namespace Husnexa.Services;

/// <summary>A newer release found on GitHub.</summary>
/// <param name="InstallerSha256">Checksum GitHub publishes for the installer (lower-case hex).</param>
public sealed record UpdateInfo(Version Version, string Tag, string PageUrl, string? InstallerUrl, string? InstallerSha256, string Notes);

/// <summary>
/// Looks for a newer release on GitHub and, when asked, downloads and starts its installer.
/// Only the public release list is read: nothing about the user or the PC is sent.
/// </summary>
public static class UpdateService
{
    private const string Latest = "https://api.github.com/repos/Husnexa/Husnexa-Media-Compression-Suite/releases/latest";
    private const string Downloads = "/Husnexa/Husnexa-Media-Compression-Suite/releases/download/";

    private static readonly string DownloadRoot = Path.Combine(Path.GetTempPath(), "Husnexa - Media Compression Suite Update");

    /// <summary>Used up to 1.0.1. Husnexa Media Downloader keeps its own updates there, so it is never removed as a whole.</summary>
    private static readonly string OldDownloadRoot = Path.Combine(Path.GetTempPath(), "HusnexaUpdate");

    private static readonly string PrefFile = JsonFile.PathOf("updates.json");

    private sealed record Pref(bool CheckAtStart = true);

    private static readonly HttpClient Http = Create();

    private static HttpClient Create()
    {
        var c = new HttpClient { Timeout = TimeSpan.FromSeconds(12) };
        c.DefaultRequestHeaders.UserAgent.ParseAdd("Husnexa-update-check");
        c.DefaultRequestHeaders.Accept.ParseAdd("application/vnd.github+json");
        return c;
    }

    // ── The "check at start" choice ──────────────────────────────────────────
    public static bool LoadCheckAtStart() =>
        JsonFile.Load(PrefFile, text => JsonSerializer.Deserialize<Pref>(text), new Pref()).CheckAtStart;

    public static void SaveCheckAtStart(bool on)
    {
        try { JsonFile.Save(PrefFile, new Pref(on)); }
        catch { /* not worth an error */ }
    }

    // ── Comparing versions ───────────────────────────────────────────────────
    /// <summary>"v1.2.3", "1.2", "v2" and "V1.2.3-beta" all become a Version; anything else is null.</summary>
    public static Version? ParseTag(string? tag)
    {
        if (string.IsNullOrWhiteSpace(tag)) return null;
        var t = tag.Trim().TrimStart('v', 'V');
        var dash = t.IndexOfAny(['-', '+']);
        if (dash >= 0) t = t[..dash];
        if (!t.Contains('.')) t += ".0";
        return Version.TryParse(t, out var v) ? v : null;
    }

    public static bool IsNewer(string? tag, Version current) =>
        ParseTag(tag) is { } v && Normalise(v) > Normalise(current);

    private static Version Normalise(Version v) => new(Math.Max(v.Major, 0), Math.Max(v.Minor, 0), Math.Max(v.Build, 0));

    // ── Asking GitHub ────────────────────────────────────────────────────────
    /// <summary>Reads the release JSON GitHub returns. Public so a test can feed it a sample.</summary>
    public static UpdateInfo? Read(string json, Version current)
    {
        using var doc = JsonDocument.Parse(json);
        var root = doc.RootElement;
        if (root.TryGetProperty("draft", out var d) && d.GetBoolean()) return null;
        if (root.TryGetProperty("prerelease", out var p) && p.GetBoolean()) return null;

        var tag = root.TryGetProperty("tag_name", out var t) ? t.GetString() : null;
        if (!IsNewer(tag, current)) return null;

        string? installer = null, sha = null;
        if (root.TryGetProperty("assets", out var assets) && assets.ValueKind == JsonValueKind.Array)
            foreach (var a in assets.EnumerateArray())
            {
                var name = a.TryGetProperty("name", out var n) ? n.GetString() ?? "" : "";
                if (name.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) &&
                    name.Contains("Setup", StringComparison.OrdinalIgnoreCase))
                {
                    installer = a.TryGetProperty("browser_download_url", out var u) ? u.GetString() : null;
                    sha = a.TryGetProperty("digest", out var g) && g.ValueKind == JsonValueKind.String &&
                          g.GetString() is { } hash && hash.StartsWith("sha256:", StringComparison.OrdinalIgnoreCase)
                        ? hash[7..].ToLowerInvariant() : null;
                    break;
                }
            }

        var page  = root.TryGetProperty("html_url", out var h) ? h.GetString() ?? "" : "";
        var notes = root.TryGetProperty("body", out var b) ? b.GetString() ?? "" : "";
        return new UpdateInfo(ParseTag(tag)!, tag!, page, installer, sha, notes);
    }

    /// <summary>The newest release if it is newer than <paramref name="current"/>, otherwise null. Never throws.</summary>
    public static async Task<(UpdateInfo? update, string? error)> CheckAsync(Version current, CancellationToken ct = default)
    {
        try
        {
            var json = await Http.GetStringAsync(Latest, ct).ConfigureAwait(false);
            return (Read(json, current), null);
        }
        catch (HttpRequestException ex) when (ex.StatusCode == HttpStatusCode.NotFound)
        {
            return (null, null);   // no release published yet
        }
        catch (HttpRequestException ex) when (ex.StatusCode is HttpStatusCode.Forbidden or HttpStatusCode.TooManyRequests)
        {
            return (null, "GitHub is limiting requests from this network — try again in an hour");
        }
        catch (Exception ex)
        {
            return (null, ex is TaskCanceledException ? "No answer from GitHub" : "Could not reach GitHub");
        }
    }

    // ── Installing ───────────────────────────────────────────────────────────
    /// <summary>True when the app may download and start this installer itself: our own release page, with a checksum to test it by.</summary>
    public static bool CanInstall(UpdateInfo update) =>
        update.InstallerSha256 is { Length: 64 } &&
        Uri.TryCreate(update.InstallerUrl, UriKind.Absolute, out var u) &&
        u.Scheme == Uri.UriSchemeHttps && u.Host == "github.com" &&
        u.AbsolutePath.StartsWith(Downloads, StringComparison.Ordinal);

    /// <summary>
    /// Downloads the installer into a fresh temp folder and returns its path. Throws if the file is not,
    /// byte for byte, the one GitHub has on the release.
    /// </summary>
    public static async Task<string> DownloadAsync(UpdateInfo update, IProgress<double>? progress = null, CancellationToken ct = default)
    {
        if (!CanInstall(update)) throw new InvalidOperationException("This release has no installer that can be checked.");

        var dir = Path.Combine(DownloadRoot, Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        var file = Path.Combine(dir, Path.GetFileName(new Uri(update.InstallerUrl!).LocalPath));

        using var client = new HttpClient { Timeout = TimeSpan.FromMinutes(10) };
        client.DefaultRequestHeaders.UserAgent.ParseAdd("Husnexa-update-check");
        using var resp = await client.GetAsync(update.InstallerUrl, HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false);
        resp.EnsureSuccessStatusCode();

        var total = resp.Content.Headers.ContentLength ?? 0;
        await using var body = await resp.Content.ReadAsStreamAsync(ct).ConfigureAwait(false);
        await SaveCheckedAsync(body, total, file, update.InstallerSha256!, progress, ct).ConfigureAwait(false);
        return file;
    }

    /// <summary>Writes the stream to a file while hashing it; a wrong checksum deletes the file and throws.</summary>
    private static async Task SaveCheckedAsync(Stream src, long total, string file, string expectedSha,
                                               IProgress<double>? progress, CancellationToken ct)
    {
        await using (var dst = File.Create(file))
        using (var sha = IncrementalHash.CreateHash(HashAlgorithmName.SHA256))
        {
            var buf = new byte[81920];
            long done = 0;
            int n;
            while ((n = await src.ReadAsync(buf, ct).ConfigureAwait(false)) > 0)
            {
                await dst.WriteAsync(buf.AsMemory(0, n), ct).ConfigureAwait(false);
                sha.AppendData(buf, 0, n);
                done += n;
                if (total > 0) progress?.Report(done * 100.0 / total);
            }
            if (Convert.ToHexString(sha.GetHashAndReset()).ToLowerInvariant() != expectedSha)
            {
                dst.Close();
                File.Delete(file);
                throw new InvalidDataException("The downloaded installer does not match the one on GitHub, so it was deleted.");
            }
        }
    }

    public static void Start(string installer) => Process.Start(new ProcessStartInfo(installer) { UseShellExecute = true });

    /// <summary>Removes installers left by earlier updates (an installer cannot delete itself).</summary>
    public static void CleanUp()
    {
        try { if (Directory.Exists(DownloadRoot)) Directory.Delete(DownloadRoot, recursive: true); }
        catch { /* the installer may still be closing; the next start removes it */ }

        try
        {
            if (!Directory.Exists(OldDownloadRoot)) return;
            foreach (var dir in Directory.GetDirectories(OldDownloadRoot))   // ours are the GUID-named ones
                if (Guid.TryParseExact(Path.GetFileName(dir), "N", out _)) Directory.Delete(dir, recursive: true);
        }
        catch { /* same as above */ }
    }

    public static void OpenPage(UpdateInfo update)
    {
        if (update.PageUrl.StartsWith("https://github.com/", StringComparison.Ordinal))
            Process.Start(new ProcessStartInfo(update.PageUrl) { UseShellExecute = true });
    }
}
