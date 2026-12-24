using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Husnexa.Core;
using Husnexa.Engine;
using Husnexa.Models;
using Husnexa.Services;

namespace Husnexa.ViewModels;

/// <summary>The window's state: pages, engine start-up, theme and overlays. Queue and history live in the other parts.</summary>
public sealed partial class MainViewModel : ObservableObject
{
    private readonly Appearance          _appearance = new();
    private readonly NotificationService _notify     = new();
    private readonly List<string>        _arrivedEarly = new();
    private bool _booting;

    public SettingsViewModel Settings { get; } = new();

    // ── Pages and overlays ───────────────────────────────────────────────────
    /// <summary>"Compress" or "History".</summary>
    [ObservableProperty] private string _currentPage = "Compress";
    [ObservableProperty] private bool   _showPresets;
    [ObservableProperty] private bool   _showLog;
    [ObservableProperty] private MediaItem? _compareItem;
    [ObservableProperty] private string _themeChoice = "Auto";
    [ObservableProperty] private bool   _explorerMenuOn;
    [ObservableProperty] private string _logText = "";
    /// <summary>True while files are being dragged over the window (the drop zone lights up).</summary>
    [ObservableProperty] private bool   _isDragging;

    // ── Engine / start-up ────────────────────────────────────────────────────
    /// <summary>"Starting", "Ready" or "Failed" — drives the status dot.</summary>
    [ObservableProperty] private string _engineState = "Starting";
    [ObservableProperty] private string _engineText  = "Starting…";
    [ObservableProperty] private bool   _isUnpacking;
    [ObservableProperty] private double _unpackProgress;
    [ObservableProperty] private string _unpackMessage = "";

    [ObservableProperty] private bool   _scanningHardware = true;
    [ObservableProperty] private HardwareProfile? _hardware;

    public string HardwareLabel => ScanningHardware ? "Detecting…" : Hardware?.Label ?? "CPU";
    public string HardwareHex   => ScanningHardware ? "#F5A524" : Hardware?.BadgeHex ?? "#6B7280";
    public bool   EngineReady   => EngineState == "Ready";

    public string AppVersion => "v" + (typeof(MainViewModel).Assembly.GetName().Version?.ToString(3) ?? "1.0.0");

    partial void OnHardwareChanged(HardwareProfile? value)
    {
        Settings.Hardware = value;
        OnPropertyChanged(nameof(HardwareLabel));
        OnPropertyChanged(nameof(HardwareHex));
    }

    partial void OnScanningHardwareChanged(bool value)
    {
        OnPropertyChanged(nameof(HardwareLabel));
        OnPropertyChanged(nameof(HardwareHex));
    }

    partial void OnEngineStateChanged(string value)
    {
        OnPropertyChanged(nameof(EngineReady));
        CompressAllCommand.NotifyCanExecuteChanged();
    }

    public MainViewModel()
    {
        Settings.Changed += RefreshEstimates;
        Settings.LoadOptions();
        _logTimer.Tick += (_, _) => FlushLog();

        Files.CollectionChanged += (_, _) =>
        {
            HasFiles = Files.Count > 0;
            CompressAllCommand.NotifyCanExecuteChanged();
            ShowIdleStatus();
        };

        foreach (var h in _history.Load()) History.Add(h);
        RefreshHistoryTotals();

        try { ExplorerMenuOn = ShellIntegrationService.IsRegistered(); ShellIntegrationService.Refresh(); } catch { }

        // Files sent from Explorer's right-click menu while the window is already open
        App.FilesReceived += paths =>
        {
            if (EngineReady) _ = AddFiles(paths); else _arrivedEarly.AddRange(paths);
        };
        _arrivedEarly.AddRange(App.StartupFiles);

        Application.Current?.Dispatcher.InvokeAsync(StartAsync);
    }

    // ── Start-up ─────────────────────────────────────────────────────────────
    private async Task StartAsync()
    {
        try
        {
            _booting = true;
            ThemeChoice = _appearance.Choice;
            _booting = false;
            _appearance.Use(ThemeChoice, remember: false);
            Settings.LoadMyPresets();

            _ = Task.Run(UpdateService.CleanUp);

            if (!ToolBox.IsInstalled && ToolBox.FfmpegEmbedded)
            {
                IsUnpacking = true;
                EngineText  = "Preparing…";
                var progress = new Progress<(double percent, string message)>(p =>
                {
                    UnpackProgress = p.percent;
                    UnpackMessage  = p.message;
                    EngineText     = p.message;
                });
                try { await Task.Run(() => ToolBox.UnpackFfmpegAsync(progress)); }
                catch (Exception ex)
                {
                    EngineState = "Failed";
                    EngineText  = "Could not unpack FFmpeg";
                    IsUnpacking = false;
                    MessageBox.Show($"FFmpeg could not be unpacked:\n\n{ex.Message}", "Husnexa",
                                    MessageBoxButton.OK, MessageBoxImage.Error);
                    return;
                }
                IsUnpacking = false;
            }
            else if (!ToolBox.FfmpegPresent)
            {
                EngineState = "Failed";
                EngineText  = "FFmpeg missing — run scripts\\get-tools.ps1";
                return;
            }

            _hardwareScan = FindHardwareAsync();   // started first: a batch pressed right away waits for its answer
            EngineState = "Ready";
            EngineText  = "FFmpeg ready";

            if (_arrivedEarly.Count > 0)
            {
                var early = _arrivedEarly.ToArray();
                _arrivedEarly.Clear();
                await AddFiles(early);
            }

            _ = CheckUpdatesQuietlyAsync();   // runs alongside the hardware scan; never blocks start-up

            await _hardwareScan;

            try
            {
                await Task.Run(() => ToolBox.UnpackMediaInfoAsync());
                // Files added before MediaInfo was ready get their details now
                foreach (var f in Files.Where(f => f.Info is null).ToList())
                    f.Info ??= await InfoReader.ReadAsync(f.Path);
            }
            catch { /* details are optional */ }
        }
        catch (Exception ex)
        {
            var inner = ex;
            while (inner.InnerException is not null) inner = inner.InnerException;
            MessageBox.Show($"Husnexa could not start:\n\n{inner.GetType().Name}: {inner.Message}",
                            "Husnexa", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private Task _hardwareScan = Task.CompletedTask;

    private async Task FindHardwareAsync()
    {
        ScanningHardware = true;
        try
        {
            var (profile, report) = await HardwareScout.ScanAsync();
            Hardware = profile;
            Log("[graphics] " + report.TrimEnd());
            Log(profile is null
                ? "[graphics] no usable hardware encoder — the CPU will be used."
                : $"[graphics] using {profile.Label} (H.264: {profile.H264}, H.265: {profile.H265 ?? "none"})");
        }
        catch (Exception ex)
        {
            Hardware = null;
            Log("[graphics] scan failed: " + ex.Message);
        }
        finally { ScanningHardware = false; }
    }

    // ── Small commands ───────────────────────────────────────────────────────
    [RelayCommand] private void ShowPage(string page) => CurrentPage = page;
    [RelayCommand] private void ShowSettingsTab(string kind) =>
        Settings.Tab = Enum.TryParse<MediaKind>(kind, out var k) ? k : MediaKind.Video;
    [RelayCommand] private void TogglePresets() => ShowPresets = !ShowPresets;
    [RelayCommand] private void ToggleLog()     => ShowLog = !ShowLog;
    [RelayCommand] private void OpenCompare(MediaItem item) => CompareItem = item;
    [RelayCommand] private void CloseCompare()  => CompareItem = null;
    [RelayCommand] private void ToggleDetails(MediaItem item) => item.IsExpanded = !item.IsExpanded;

    // The theme buttons are radio buttons bound to ThemeChoice, so changing it applies and saves the theme.
    partial void OnThemeChoiceChanged(string value)
    {
        if (!_booting) _appearance.Use(value, remember: true);
    }

    [RelayCommand]
    private void ToggleExplorerMenu()
    {
        try
        {
            if (ExplorerMenuOn) ShellIntegrationService.Unregister(); else ShellIntegrationService.Register();
            ExplorerMenuOn = ShellIntegrationService.IsRegistered();
        }
        catch (Exception ex)
        {
            MessageBox.Show($"The Explorer menu could not be changed:\n\n{ex.Message}", "Husnexa",
                            MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    [RelayCommand]
    private void ApplyPreset(Preset preset)
    {
        Settings.Apply(preset);
        ShowPresets = false;
    }

    [RelayCommand]
    private void BrowseOutputFolder()
    {
        var dialog = new Microsoft.Win32.OpenFolderDialog { Title = "Where should compressed files go?" };
        if (Settings.OutputFolder.Length > 0) dialog.InitialDirectory = Settings.OutputFolder;
        if (dialog.ShowDialog() == true) Settings.OutputFolder = dialog.FolderName;
    }

    private void Log(string line)
    {
        _logLines.Enqueue(line);
        var d = Application.Current?.Dispatcher;
        if (d is null) FlushLog(); else if (Interlocked.Exchange(ref _logPending, 1) == 0) d.InvokeAsync(_logTimer.Start);
    }

    // A broken file can make FFmpeg print thousands of warnings a second. They are collected and
    // shown five times a second, so the window stays responsive.
    private const int LogLimit = 60_000;
    private readonly System.Collections.Concurrent.ConcurrentQueue<string> _logLines = new();
    private readonly System.Windows.Threading.DispatcherTimer _logTimer = new() { Interval = TimeSpan.FromMilliseconds(200) };
    private int _logPending;

    private void FlushLog()
    {
        _logTimer.Stop();
        Interlocked.Exchange(ref _logPending, 0);

        var text = new System.Text.StringBuilder(LogText);
        while (_logLines.TryDequeue(out var line)) text.Append(line).Append('\n');
        var all = text.ToString();
        if (all.Length > LogLimit)
        {
            // Drop the oldest third, at a line break
            var cut = all.IndexOf('\n', all.Length - LogLimit * 2 / 3);
            all = all[(cut + 1)..];
        }
        LogText = all;
    }

    // ── Closing ──────────────────────────────────────────────────────────────
    /// <summary>Asks before a running batch is stopped. Replaceable so automated checks need no dialog.</summary>
    public static Func<bool> ConfirmQuit { get; set; } = () =>
        MessageBox.Show("Files are still being compressed.\n\nStop and close Husnexa? The unfinished file is removed; your originals and finished files stay.",
                        "Husnexa", MessageBoxButton.YesNo, MessageBoxImage.Question) == MessageBoxResult.Yes;

    /// <summary>Stops the batch and returns once its unfinished file is gone.</summary>
    public async Task StopAsync()
    {
        Cancel();
        try { await _batch; } catch { /* the reason is already on the file's card */ }
    }

    /// <summary>Last step before the process ends, whatever ended it (Windows shutting down included).</summary>
    public void Leave()
    {
        ChildProcesses.EndAll();
        if (IsRunning) DeleteQuietly(_unfinished, tries: 10);
        Settings.SaveOptions();
        _notify.Dispose();
    }
}
