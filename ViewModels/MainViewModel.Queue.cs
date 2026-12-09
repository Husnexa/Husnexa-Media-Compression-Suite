using System.Collections.ObjectModel;
using System.Diagnostics;
using System.IO;
using System.Windows.Media.Imaging;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Husnexa.Core;
using Husnexa.Engine;
using Husnexa.Models;

namespace Husnexa.ViewModels;

public sealed partial class MainViewModel
{
    private CancellationTokenSource? _stop;

    public ObservableCollection<MediaItem> Files { get; } = new();

    [ObservableProperty] private bool   _hasFiles;
    [ObservableProperty] private bool   _isRunning;
    [ObservableProperty] private string _overallStatus = "Ready — add files to begin.";
    [ObservableProperty] private double _overallProgress;

    private bool CanCompress => EngineReady && !IsRunning && Files.Any(f => f.State == ItemState.Waiting);

    partial void OnIsRunningChanged(bool value) => CompressAllCommand.NotifyCanExecuteChanged();

    // ── Adding and managing files ────────────────────────────────────────────
    [RelayCommand]
    private void AddFiles(IEnumerable<string> paths)
    {
        MediaKind? firstKind = null;

        foreach (var raw in paths)
        {
            // A dropped folder brings every supported file inside it.
            var candidates = Directory.Exists(raw)
                ? Directory.EnumerateFiles(raw, "*", SearchOption.AllDirectories)
                : [raw];

            foreach (var path in candidates)
            {
                if (!File.Exists(path) || MediaCatalog.Classify(path) is not { } kind) continue;
                if (Files.Any(f => string.Equals(f.Path, path, StringComparison.OrdinalIgnoreCase))) continue;

                var item = new MediaItem(path, kind);
                Files.Add(item);
                firstKind ??= kind;
                _ = InspectAsync(item);
            }
        }

        if (firstKind is { } k) Settings.Tab = k;
        CompressAllCommand.NotifyCanExecuteChanged();
    }

    [RelayCommand]
    private void RemoveFile(MediaItem item)
    {
        if (item.State == ItemState.Running) return;
        Files.Remove(item);
    }

    [RelayCommand]
    private void RetryFile(MediaItem item)
    {
        if (item.State is not (ItemState.Failed or ItemState.Cancelled)) return;
        item.ResetForRetry();
        RefreshEstimates();
        ShowIdleStatus();
        CompressAllCommand.NotifyCanExecuteChanged();
    }

    [RelayCommand]
    private void MoveFile(int[] fromTo)
    {
        var (from, to) = (fromTo[0], fromTo[1]);
        if (from == to || from < 0 || to < 0 || from >= Files.Count || to >= Files.Count) return;
        Files.Move(from, to);
    }

    [RelayCommand]
    private void ClearFinished()
    {
        foreach (var f in Files.Where(f => f.State is ItemState.Done or ItemState.Failed or ItemState.Cancelled).ToList())
            Files.Remove(f);
        CompressAllCommand.NotifyCanExecuteChanged();
    }

    [RelayCommand]
    private void OpenOutput(MediaItem item)
    {
        if (File.Exists(item.OutputPath)) Process.Start("explorer.exe", $"/select,\"{item.OutputPath}\"");
    }

    [RelayCommand]
    private void Cancel()
    {
        _stop?.Cancel();
        OverallStatus = "Cancelling…";
    }

    /// <summary>The line under the queue while nothing runs.</summary>
    private void ShowIdleStatus()
    {
        if (IsRunning) return;
        var waiting = Files.Count(f => f.State == ItemState.Waiting);
        if (waiting > 0) OverallStatus = $"{waiting} file{(waiting == 1 ? "" : "s")} ready — press Compress all.";
        else if (Files.Count == 0) OverallStatus = "Ready — add files to begin.";
    }

    // ── Size estimates on waiting files ──────────────────────────────────────
    private void RefreshEstimates()
    {
        var profile = Settings.Profile;
        foreach (var f in Files)
        {
            if (f.State != ItemState.Waiting) { f.Estimate = ""; continue; }

            var (low, high) = SizeForecast.Range(profile, f.ForecastInput);
            if (high <= 0) { f.Estimate = ""; continue; }

            if (!profile.IsTrimmed && f.Bytes > 0)
            {
                // Output that would not be smaller is thrown away after encoding
                if (low >= f.Bytes) { f.Estimate = "already small — the original will be kept"; continue; }
                high = Math.Min(high, f.Bytes);
            }

            f.Estimate = high <= low * 1.15
                ? "≈ " + ByteText.Format((low + high) / 2)
                : ByteText.Format(low) + " – " + ByteText.Format(high);
        }
    }

    // ── Reading a newly added file ───────────────────────────────────────────
    private async Task InspectAsync(MediaItem item)
    {
        try
        {
            var probe = await Prober.ReadAsync(item.Path);
            if (probe is not null)
            {
                item.Apply(probe);
                RefreshEstimates();
            }

            if (item.Kind == MediaKind.Image)
            {
                item.Thumbnail = LoadBitmap(item.Path);
            }
            else if (item.Kind == MediaKind.Video)
            {
                var still = await Runner.SnapshotAsync(item.Path, item.Facts.Seconds);
                if (still is not null)
                {
                    item.Thumbnail = LoadBitmap(still);
                    try { File.Delete(still); } catch { }
                }
            }

            if (ToolBox.MediaInfoPresent)
                item.Info = await InfoReader.ReadAsync(item.Path);
        }
        catch { /* a file that cannot be read still works; it just shows fewer details */ }
    }

    private static BitmapSource? LoadBitmap(string path)
    {
        try
        {
            var bmp = new BitmapImage();
            bmp.BeginInit();
            bmp.UriSource        = new Uri(path);
            bmp.CacheOption      = BitmapCacheOption.OnLoad;
            bmp.DecodePixelWidth = 360;
            bmp.EndInit();
            bmp.Freeze();
            return bmp;
        }
        catch { return null; }
    }

    // ── Compress everything that is waiting ──────────────────────────────────
    [RelayCommand(CanExecute = nameof(CanCompress))]
    private async Task CompressAll()
    {
        if (!Settings.ValidateTrim())
        {
            Settings.Tab  = MediaKind.Video;
            OverallStatus = "Fix the trim times first — " + Settings.TrimError;
            return;
        }

        var profile = Settings.Profile;   // one snapshot for the whole batch
        var folder  = Settings.OutputFolder;
        var suffix  = Settings.AddSuffix;

        _stop = new CancellationTokenSource();
        IsRunning = true;
        OverallProgress = 0;

        var batch = Files.Where(f => f.State == ItemState.Waiting).ToList();
        int done = 0, shrunk = 0, kept = 0, failed = 0;
        long savedBytes = 0;
        var cancelled = false;
        MediaItem? firstResult = null;

        foreach (var item in batch)
        {
            if (_stop.IsCancellationRequested) { cancelled = true; break; }

            await EncodeAsync(item, profile, folder, suffix, _stop.Token);
            done++;

            switch (item.State)
            {
                case ItemState.Done when item.OutputBytes == 0: kept++; break;
                case ItemState.Done:
                    shrunk++;
                    savedBytes += Math.Max(0, item.Bytes - item.OutputBytes);
                    firstResult ??= item;
                    break;
                case ItemState.Failed: failed++; break;
                case ItemState.Cancelled: cancelled = true; break;
            }

            OverallProgress = (double)done / batch.Count * 100.0;
            if (cancelled) break;
        }

        IsRunning = false;
        _stop = null;

        var parts = new List<string>();
        if (shrunk > 0) parts.Add($"{shrunk} file{(shrunk == 1 ? "" : "s")} compressed");
        if (kept   > 0) parts.Add($"{kept} already small (original kept)");
        if (failed > 0) parts.Add($"{failed} failed");
        var summary = parts.Count > 0 ? string.Join(", ", parts) : "nothing compressed";

        OverallStatus = cancelled ? $"Cancelled — {summary}."
                      : failed > 0 ? $"Finished with errors — {summary}. Check the log."
                      : $"Completed — {summary}.";
        if (!cancelled) OverallProgress = 100;
        CompressAllCommand.NotifyCanExecuteChanged();

        if (!cancelled && (shrunk + kept + failed) > 0)
            _notify.Notify(failed > 0 ? "Husnexa — finished with errors" : "Husnexa — done",
                           failed > 0 ? OverallStatus : $"{summary}. Saved {ByteText.Format(savedBytes)}.",
                           isError: failed > 0);

        if (Settings.OpenWhenDone && firstResult is not null && File.Exists(firstResult.OutputPath))
            Process.Start("explorer.exe", $"/select,\"{firstResult.OutputPath}\"");
    }

    private const string CouldNotCompress =
        "Couldn't compress this file — it may be damaged, or in a format FFmpeg can't read. The FFmpeg log has the details.";

    private async Task EncodeAsync(MediaItem item, EncodeProfile profile, string folder, bool suffix, CancellationToken ct)
    {
        item.State     = ItemState.Running;
        item.StateText = "Analysing…";
        item.Progress  = 0;
        OverallStatus  = $"Compressing: {item.Name}";

        var started = DateTime.Now;
        string? outPath = null;
        string? passLog = null;
        var reporting = true;   // false once this file is finished, so a late update cannot overwrite its result

        try
        {
            // Look at the file again right now: duration, colour, audio and subtitle streams
            var facts = item.Facts;
            if (item.Kind != MediaKind.Image)
                facts = (await Prober.ReadAsync(item.Path, ct))?.Facts ?? facts;

            var plan = item.Kind == MediaKind.Video ? VideoPlan.Decide(profile, facts) : null;
            if (plan is not null)
                foreach (var note in plan.Notes) Log($"[info] {item.Name}: {note}");
            if (facts.EditListProblem is { } problem)
                Log($"[warn] {item.Name}: broken edit list ({problem}). Ignoring it so the whole video is encoded.");

            var kept = profile.KeptSeconds(facts.Seconds);
            if (item.Kind != MediaKind.Image && profile.TrimFrom is > 0 && facts.Seconds > 0 && profile.TrimFrom >= facts.Seconds)
            {
                Finish(item, ItemState.Failed, "Trim too long", "Trim start is after the end of this file.");
                return;
            }

            var ext = OutputNaming.Extension(profile, item.Kind, Path.GetExtension(item.Name), plan);
            var dir = string.IsNullOrWhiteSpace(folder) ? Path.GetDirectoryName(item.Path)! : folder;
            Directory.CreateDirectory(dir);

            var stem = Path.GetFileNameWithoutExtension(item.Name) + (suffix ? "_compressed" : "");
            outPath = Path.Combine(dir, stem + ext);
            for (var n = 1; File.Exists(outPath); n++) outPath = Path.Combine(dir, $"{stem}_{n}{ext}");
            item.OutputPath = outPath;

            // Live numbers from FFmpeg
            double pass = 0, passes = 1;
            string label = "";
            var progress = new InlineProgress<RunProgress>(p =>
            {
                if (!reporting) return;
                var overall = (pass * 100 + p.Percent) / passes;
                item.Progress  = overall;
                item.StateText = label.Length > 0 ? $"{label} · {overall:0}%" : $"{overall:0}%";
                item.Elapsed   = DateTime.Now - started;
                item.LiveSpeed = p.Speed;
                item.LiveRate  = p.Bitrate;
                item.LiveEta   = p.Eta;
                item.IsLive    = true;
            });

            bool ok;
            try
            {
                switch (item.Kind)
                {
                    case MediaKind.Image:
                        item.StateText = "Compressing…";
                        ok = await Runner.RunAsync(ImageCommand.Build(profile, item.Path, outPath).Items, 0, progress, Log, ct);
                        break;

                    case MediaKind.Audio:
                        ok = await Runner.RunAsync(SoundCommand.Build(profile, item.Path, outPath).Items, kept, progress, Log, ct);
                        break;

                    default:
                        if (plan!.TwoPass)
                        {
                            passLog = Path.Combine(Path.GetTempPath(), $"hx_pass_{Guid.NewGuid():N}");
                            passes = 2; label = "Pass 1/2"; pass = 0;
                            var first = plan.Command(item.Path, outPath, VideoPass.First, kept, passLog);
                            ok = await Runner.RunAsync(first.Items, kept, progress, Log, ct);
                            if (!ok || ct.IsCancellationRequested) break;

                            label = "Pass 2/2"; pass = 1;
                            var second = plan.Command(item.Path, outPath, VideoPass.Second, kept, passLog);
                            ok = await Runner.RunAsync(second.Items, kept, progress, Log, ct);
                        }
                        else
                        {
                            var one = plan.Command(item.Path, outPath, VideoPass.Single, kept);
                            ok = await Runner.RunAsync(one.Items, kept, progress, Log, ct);
                        }
                        break;
                }
            }
            finally
            {
                reporting = false;
                DeletePassFiles(passLog);
            }

            if (ct.IsCancellationRequested)
            {
                DeleteQuietly(outPath);
                Finish(item, ItemState.Cancelled, "Cancelled", "");
                return;
            }
            if (!ok)
            {
                DeleteQuietly(outPath);
                Finish(item, ItemState.Failed, "Error", CouldNotCompress);
                return;
            }

            var produced = new FileInfo(outPath).Length;

            // A result that is not smaller is useless — keep the original (a trim is a different file, so exempt)
            if (!profile.IsTrimmed && produced >= item.Bytes)
            {
                DeleteQuietly(outPath);
                item.OutputPath = "";
                item.Progress   = 100;
                item.State      = ItemState.Done;
                item.StateText  = "Already small";
                item.Estimate   = "";
                item.Error      = "A new copy would be bigger — the original was kept.";
                item.ClearLive();
                Log($"[info] {item.Name}: result ({ByteText.Format(produced)}) is not smaller than the original — kept the original.");
                return;
            }

            item.OutputBytes = produced;
            item.SavingText  = item.SavedPercent > 0 ? $"−{item.SavedPercent}%"
                             : item.SavedPercent < -2 ? $"+{Math.Abs(item.SavedPercent)}% (already compressed)"
                             : "≈same";
            item.Progress  = 100;
            item.State     = ItemState.Done;
            item.StateText = "Done";
            item.Elapsed   = DateTime.Now - started;
            item.Estimate  = "";
            item.ClearLive();
            RecordHistory(item);

            if (ToolBox.MediaInfoPresent)
            {
                var written = outPath;
                _ = Task.Run(async () => item.ResultInfo = await InfoReader.ReadAsync(written));
            }
        }
        catch (OperationCanceledException)
        {
            reporting = false;
            DeleteQuietly(outPath);
            Finish(item, ItemState.Cancelled, "Cancelled", "");
        }
        catch (Exception ex)
        {
            reporting = false;
            DeleteQuietly(outPath);
            Finish(item, ItemState.Failed, "Error", ex.Message);
            Log("[error] " + ex.Message);
        }
    }

    private static void Finish(MediaItem item, ItemState state, string text, string error)
    {
        item.State     = state;
        item.StateText = text;
        item.Error     = error;
        item.ClearLive();
    }

    private static void DeleteQuietly(string? path)
    {
        try { if (path is not null && File.Exists(path)) File.Delete(path); } catch { }
    }

    private static void DeletePassFiles(string? prefix)
    {
        if (string.IsNullOrEmpty(prefix)) return;
        try
        {
            foreach (var f in Directory.GetFiles(Path.GetDirectoryName(prefix)!, Path.GetFileName(prefix) + "*"))
                DeleteQuietly(f);
        }
        catch { }
    }

    /// <summary>Reports straight on the calling thread (unlike Progress&lt;T&gt;, which posts and can arrive late).</summary>
    private sealed class InlineProgress<T>(Action<T> handler) : IProgress<T>
    {
        public void Report(T value) => handler(value);
    }
}
