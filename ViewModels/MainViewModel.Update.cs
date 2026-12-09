using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Husnexa.Services;

namespace Husnexa.ViewModels;

/// <summary>Finding and installing a newer release.</summary>
public sealed partial class MainViewModel
{
    private UpdateInfo? _update;

    [ObservableProperty] private bool   _updateAvailable;
    [ObservableProperty] private bool   _updateBusy;
    [ObservableProperty] private string _updateText = "";
    [ObservableProperty] private bool   _checkUpdatesAtStart = UpdateService.LoadCheckAtStart();

    partial void OnCheckUpdatesAtStartChanged(bool value) => UpdateService.SaveCheckAtStart(value);

    private static Version CurrentVersion => typeof(MainViewModel).Assembly.GetName().Version ?? new Version(1, 0, 0);

    /// <summary>Called once at start-up, quietly, only when the user has not switched it off.</summary>
    private async Task CheckUpdatesQuietlyAsync()
    {
        if (!CheckUpdatesAtStart) return;
        await RunCheckAsync(showResult: false);
    }

    [RelayCommand]
    private Task CheckForUpdates() => RunCheckAsync(showResult: true);

    private async Task RunCheckAsync(bool showResult)
    {
        if (UpdateBusy) return;
        UpdateBusy = true;
        if (showResult) UpdateText = "Checking…";
        try
        {
            var (update, error) = await UpdateService.CheckAsync(CurrentVersion);
            _update = update;
            UpdateAvailable = update is not null;
            if (update is not null)
            {
                UpdateText = $"{update.Tag} is available";
                Log($"[update] {update.Tag} is available.");
            }
            else UpdateText = !showResult ? "" : error ?? "You have the latest version";
        }
        finally { UpdateBusy = false; }
    }

    [RelayCommand]
    private async Task InstallUpdate()
    {
        if (_update is null || UpdateBusy) return;
        UpdateBusy = true;
        try
        {
            if (_update.InstallerUrl is null) { UpdateService.OpenPage(_update); return; }

            UpdateText = "Downloading…";
            var progress = new Progress<double>(p => UpdateText = $"Downloading… {p:0}%");
            if (await UpdateService.InstallAsync(_update, progress))
            {
                UpdateText = "Starting the installer…";
                System.Windows.Application.Current?.Shutdown();   // the installer replaces the running files
            }
        }
        catch (Exception ex)
        {
            UpdateText = "Download failed — opening the release page";
            Log("[update] " + ex.Message);
            if (_update is not null) UpdateService.OpenPage(_update);
        }
        finally { UpdateBusy = false; }
    }

    [RelayCommand]
    private void DismissUpdate() => UpdateAvailable = false;
}
