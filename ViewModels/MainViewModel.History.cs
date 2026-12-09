using System.Collections.ObjectModel;
using System.Diagnostics;
using System.IO;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Husnexa.Core;
using Husnexa.Models;
using Husnexa.Services;

namespace Husnexa.ViewModels;

public sealed partial class MainViewModel
{
    private readonly HistoryService _history = new();

    public ObservableCollection<HistoryEntry> History { get; } = new();

    [ObservableProperty] private string _totalSavedText = "0 B";
    [ObservableProperty] private bool   _hasHistory;

    private void RefreshHistoryTotals()
    {
        TotalSavedText = ByteText.Format(History.Sum(h => h.Saved));
        HasHistory     = History.Count > 0;
    }

    private void RecordHistory(MediaItem item)
    {
        History.Insert(0, new HistoryEntry
        {
            Name         = Path.GetFileName(item.OutputPath),
            Kind         = item.KindLabel,
            SourcePath   = item.Path,
            OutputPath   = item.OutputPath,
            OriginalSize = item.Bytes,
            OutputSize   = item.OutputBytes,
            FinishedAt   = DateTime.Now,
        });
        _history.Save(History);
        RefreshHistoryTotals();
    }

    [RelayCommand]
    private void OpenHistoryItem(HistoryEntry entry)
    {
        if (File.Exists(entry.OutputPath))
            Process.Start("explorer.exe", $"/select,\"{entry.OutputPath}\"");
        else
            MessageBox.Show("This file has been moved or deleted.", "Husnexa", MessageBoxButton.OK, MessageBoxImage.Information);
    }

    [RelayCommand]
    private void ClearHistory()
    {
        if (History.Count == 0) return;
        var answer = MessageBox.Show("Clear the whole history list?\n(Your compressed files are not deleted.)",
                                     "Husnexa", MessageBoxButton.YesNo, MessageBoxImage.Question);
        if (answer != MessageBoxResult.Yes) return;
        History.Clear();
        _history.Save(History);
        RefreshHistoryTotals();
    }
}
