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

    private bool CanCompress => EngineReady && !IsRunning && !_installing && Files.Any(f => f.State == ItemState.Waiting);

    partial void OnIsRunningChanged(bool value) => CompressAllCommand.NotifyCanExecuteChanged();

    // ── Adding and managing files ────────────────────────────────────────────
    [RelayCommand(AllowConcurrentExecutions = true)]
    private async Task AddFiles(IEnumerable<string> paths)
    {
        var asked = paths.ToArray();
        if (!IsRunning && asked.Any(Directory.Exists)) OverallStatus = "Looking through the folder…";
        var found = await Task.Run(() => FindMedia(asked));   // a big folder must not freeze the window

        var known = new HashSet<string>(Files.Select(f => f.Path), StringComparer.OrdinalIgnoreCase);
        MediaKind? firstKind = null;
        foreach (var item in found)
        {
            if (!known.Add(item.Path)) continue;
            Files.Add(item);
            firstKind ??= item.Kind;
            _ = InspectAsync(item);
        }

        if (firstKind is { } k) Settings.Tab = k;
        else ShowIdleStatus();
        CompressAllCommand.NotifyCanExecuteChanged();
    }

    // Folders Windows will not let us read are skipped; everything else inside is still found.
    private static readonly EnumerationOptions WholeTree = new()
    {
        RecurseSubdirectories = true, IgnoreInaccessible = true, AttributesToSkip = 0, MaxRecursionDepth = 40,
    };

    /// <summary>The supported files among <paramref name="paths"/>; a folder brings every one inside it.</summary>
    private List<MediaItem> FindMedia(IEnumerable<string> paths)
    {
        var items = new List<MediaItem>();
        foreach (var raw in paths)
        {
            try
            {
                foreach (var path in Directory.Exists(raw) ? Directory.EnumerateFiles(raw, "*", WholeTree) : [raw])
                {
                    if (MediaCatalog.Classify(path) is not { } kind || !File.Exists(path)) continue;
                    try { items.Add(new MediaItem(path, kind)); }
                    catch (IOException) { /* it disappeared while we were looking */ }
                }
            }
            catch (Exception ex) { Log($"[warn] {raw}: {ex.Message}"); }   // e.g. a drive that was unplugged
        }
        return items;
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
        foreach (var f in Files) f.Estimate = EstimateFor(f, profile);
    }

    private static string EstimateFor(MediaItem f, EncodeProfile profile)
    {
        if (f.State != ItemState.Waiting) return "";

        var (low, high) = SizeForecast.Range(profile, f.ForecastInput);
        if (high <= 0) return "";

        if (!profile.Trims(f.Kind) && f.Bytes > 0)
        {
            // Output that would not be smaller is thrown away after encoding
            if (low >= f.Bytes) return "already small — the original will be kept";
            high = Math.Min(high, f.Bytes);
        }

        return high <= low * 1.15
            ? "≈ " + ByteText.Format((low + high) / 2)
            : ByteText.Format(low) + " – " + ByteText.Format(high);
    }

    // ── Reading a newly added file ───────────────────────────────────────────
    // Three at a time: a folder of 500 clips must not start 500 tools at once
    private readonly SemaphoreSlim _inspectors = new(3);

    private async Task InspectAsync(MediaItem item)
    {
        await _inspectors.WaitAsync();
        try
        {
            if (!Files.Contains(item)) return;   // removed while it waited its turn

            var probe = await Prober.ReadAsync(item.Path);
            if (probe is not null)
            {
                item.Apply(probe);
                item.Estimate = EstimateFor(item, Settings.Profile);
            }

            if (item.Kind == MediaKind.Image)
            {
                item.Thumbnail = await Task.Run(() => LoadBitmap(item.Path));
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
        finally { _inspectors.Release(); }
    }

    private static BitmapSource? LoadBitmap(string path)
    {
        try
        {
            var bmp = new BitmapImage();
            bmp.BeginInit();
            bmp.UriSource        = new Uri(path);
            bmp.CacheOption      = BitmapCacheOption.OnLoad;
            bmp.DecodePixelWidth = 248;
            bmp.EndInit();
            bmp.Freeze();
            return bmp;
        }
        catch { return null; }
    }

    // ── Compress everything that is waiting ──────────────────────────────────
    /// <summary>The batch that is running now (a finished task when none is).</summary>
    private Task _batch = Task.CompletedTask;

    /// <summary>The file FFmpeg is writing right now.</summary>
    private string? _unfinished;

    [RelayCommand(CanExecute = nameof(CanCompress))]
    private Task CompressAll() => _batch = RunBatchAsync();

    private async Task RunBatchAsync()
    {
        if (!Settings.ValidateTrim())
        {
            Settings.Tab  = MediaKind.Video;
            OverallStatus = "Fix the trim times first — " + Settings.TrimError;
            return;
        }

        var profile = Settings.Profile;   // one snapshot for the whole batch
        var stop    = _stop = new CancellationTokenSource();
        var folder  = Settings.OutputFolder;
        var suffix  = Settings.AddSuffix;

        IsRunning = true;
        OverallProgress = 0;

        var batch = Files.Where(f => f.State == ItemState.Waiting).ToList();

        // Pressed right after start-up: wait for the graphics-card test instead of falling back to the CPU
        if (!_hardwareScan.IsCompleted)
        {
            OverallStatus = "Checking the graphics card…";
            try { await _hardwareScan.WaitAsync(stop.Token); } catch (OperationCanceledException) { }
        }
        profile = profile with { Hardware = Settings.Hardware };

        int done = 0, shrunk = 0, kept = 0, failed = 0;
        long savedBytes = 0;
        var cancelled = false;
        MediaItem? firstResult = null;

        foreach (var item in batch)
        {
            if (stop.IsCancellationRequested) { cancelled = true; break; }

            done++;
            if (!Files.Contains(item))   // the user removed it while it was waiting
            {
                OverallProgress = (double)done / batch.Count * 100.0;
                continue;
            }

            await EncodeAsync(item, profile, folder, suffix, stop.Token);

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
        if (failed > 0) parts.Insert(0, $"{failed} failed");   // first, so a narrow window never cuts it off
        var summary = parts.Count > 0 ? string.Join(", ", parts) : "nothing compressed";

        OverallStatus = cancelled ? $"Cancelled — {summary}."
                      : failed > 0 ? $"Finished with errors — {summary}. The reason is on each file."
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

            if (plan is not null)
            {
                // (A file without even a picture size is damaged; FFmpeg explains that better below.)
                if (profile.Rate == RateMode.TargetSize && kept <= 0 && facts.Width > 0)
                {
                    Finish(item, ItemState.Failed, "Error",
                           "This file does not say how long it is, so a fixed file size cannot be worked out. Use CRF or Bitrate for it.");
                    return;
                }
                foreach (var note in plan.LengthNotes(kept)) Log($"[info] {item.Name}: {note}");
            }

            var ext = OutputNaming.Extension(profile, item.Kind, Path.GetExtension(item.Name), plan);
            var dir = string.IsNullOrWhiteSpace(folder) ? Path.GetDirectoryName(item.Path)! : folder;
            Directory.CreateDirectory(dir);

            var stem = Path.GetFileNameWithoutExtension(item.Name) + (suffix ? "_compressed" : "");
            outPath = Path.Combine(dir, stem + ext);
            for (var n = 1; File.Exists(outPath); n++) outPath = Path.Combine(dir, $"{stem}_{n}{ext}");
            item.OutputPath = _unfinished = outPath;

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

            string? failure;   // null = it worked
            try
            {
                switch (item.Kind)
                {
                    case MediaKind.Image:
                        item.StateText = "Compressing…";
                        failure = await Runner.RunAsync(ImageCommand.Build(profile, item.Path, outPath).Items, 0, progress, Log, ct);
                        break;

                    case MediaKind.Audio:
                        failure = await Runner.RunAsync(SoundCommand.Build(profile, item.Path, outPath).Items, kept, progress, Log, ct);
                        break;

                    default:
                        if (plan!.TwoPass)
                        {
                            passLog = Path.Combine(Path.GetTempPath(), $"hx_pass_{Guid.NewGuid():N}");
                            passes = 2; label = "Pass 1/2"; pass = 0;
                            var first = plan.Command(item.Path, outPath, VideoPass.First, kept, passLog);
                            failure = await Runner.RunAsync(first.Items, kept, progress, Log, ct);
                            if (failure is not null) break;

                            label = "Pass 2/2"; pass = 1;
                            var second = plan.Command(item.Path, outPath, VideoPass.Second, kept, passLog);
                            failure = await Runner.RunAsync(second.Items, kept, progress, Log, ct);
                        }
                        else
                        {
                            var one = plan.Command(item.Path, outPath, VideoPass.Single, kept);
                            failure = await Runner.RunAsync(one.Items, kept, progress, Log, ct);
                        }
                        break;
                }
            }
            finally
            {
                reporting = false;
                DeletePassFiles(passLog);
            }

            if (failure is not null)
            {
                await DeleteAsync(outPath);
                Finish(item, ItemState.Failed, "Error", failure.Length > 0 ? failure + " The FFmpeg log has the details." : CouldNotCompress);
                return;
            }

            var produced = new FileInfo(outPath).Length;

            // A result that is not smaller is useless — keep the original (a trim is a different file, so exempt)
            if (!profile.Trims(item.Kind) && produced >= item.Bytes)
            {
                await DeleteAsync(outPath);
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
            if (plan is not null && profile.Rate == RateMode.TargetSize && produced > profile.TargetMb * 1_048_576L)
                item.Error = $"Bigger than the {profile.TargetMb} MB you asked for: too little for this length. Try a smaller resolution or trim it.";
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
            await DeleteAsync(outPath);
            Finish(item, ItemState.Cancelled, "Cancelled", "");
        }
        catch (Exception ex)
        {
            reporting = false;
            await DeleteAsync(outPath);
            Finish(item, ItemState.Failed, "Error", ex.Message);
            Log("[error] " + ex.Message);
        }
        finally { _unfinished = null; }
    }

    private static void Finish(MediaItem item, ItemState state, string text, string error)
    {
        item.State     = state;
        item.StateText = text;
        item.Error     = error;
        item.ClearLive();
    }

    /// <summary>Deletes a file that is not wanted. A virus scanner may hold a new file for a moment, so it tries again.</summary>
    private static async Task DeleteAsync(string? path)
    {
        for (var i = 0; i < 10 && !DeleteQuietly(path); i++) await Task.Delay(200);
    }

    private static bool DeleteQuietly(string? path, int tries = 1)
    {
        for (var i = 0; i < tries; i++)
        {
            if (i > 0) Thread.Sleep(100);
            try
            {
                if (path is not null && File.Exists(path)) File.Delete(path);
                return true;
            }
            catch { /* still in use */ }
        }
        return false;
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
