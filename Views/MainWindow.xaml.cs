using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using Husnexa.Models;
using Husnexa.ViewModels;

namespace Husnexa.Views;

public partial class MainWindow : Window
{
    private MainViewModel Vm => (MainViewModel)DataContext;

    public MainWindow()
    {
        InitializeComponent();
        PreviewKeyDown += OnPreviewKeyDown;
        Vm.PropertyChanged += OnViewModelChanged;
    }

    // ── Dropping files from Explorer anywhere on the window ──────────────────
    protected override void OnDragEnter(DragEventArgs e)
    {
        base.OnDragEnter(e);
        if (e.Data.GetDataPresent(DataFormats.FileDrop)) Vm.IsDragging = true;
    }

    protected override void OnDragOver(DragEventArgs e)
    {
        base.OnDragOver(e);
        if (e.Handled) return;
        e.Effects = e.Data.GetDataPresent(DataFormats.FileDrop) ? DragDropEffects.Copy : DragDropEffects.None;
        e.Handled = true;
    }

    protected override void OnDragLeave(DragEventArgs e)
    {
        base.OnDragLeave(e);
        Vm.IsDragging = false;
    }

    protected override void OnDrop(DragEventArgs e)
    {
        base.OnDrop(e);
        Vm.IsDragging = false;
        if (e.Handled) return;
        if (e.Data.GetData(DataFormats.FileDrop) is string[] files) Vm.AddFilesCommand.Execute(files);
        e.Handled = true;
    }

    // ── Esc closes the topmost overlay ───────────────────────────────────────
    private void OnPreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.Escape) return;

        if (Vm.CompareItem is not null)      Vm.CloseCompareCommand.Execute(null);
        else if (Vm.ShowLog)                 Vm.ToggleLogCommand.Execute(null);
        else if (Vm.ShowPresets)             Vm.TogglePresetsCommand.Execute(null);
        else return;

        e.Handled = true;
    }

    // Move keyboard focus into an overlay when it opens so Tab stays inside it.
    private void OnViewModelChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        switch (e.PropertyName)
        {
            case nameof(MainViewModel.ShowPresets) when Vm.ShowPresets:
                FocusInside(PresetsOverlay);
                break;
            case nameof(MainViewModel.ShowLog) when Vm.ShowLog:
                FocusInside(LogOverlay);
                break;
            case nameof(MainViewModel.CompareItem) when Vm.CompareItem is not null:
                FocusInside(CompareOverlay);
                break;
        }
    }

    private static void FocusInside(UIElement overlay) =>
        overlay.Dispatcher.BeginInvoke(() => overlay.MoveFocus(new TraversalRequest(FocusNavigationDirection.First)),
                                       System.Windows.Threading.DispatcherPriority.Input);

    // ── Overlay clicks ───────────────────────────────────────────────────────
    private void Scrim_Presets(object sender, MouseButtonEventArgs e) => Vm.TogglePresetsCommand.Execute(null);
    private void Scrim_Log(object sender, MouseButtonEventArgs e)     => Vm.ToggleLogCommand.Execute(null);
    private void Scrim_Compare(object sender, MouseButtonEventArgs e) => Vm.CloseCompareCommand.Execute(null);
    private void CompareClose_Click(object sender, RoutedEventArgs e) => Vm.CloseCompareCommand.Execute(null);

    private void PresetRow_Click(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { DataContext: Preset preset })
            Vm.ApplyPresetCommand.Execute(preset);
    }

    // ── Log ──────────────────────────────────────────────────────────────────
    private void ClearLog_Click(object sender, RoutedEventArgs e) => Vm.LogText = "";

    private void CopyLog_Click(object sender, RoutedEventArgs e)
    {
        if (string.IsNullOrEmpty(Vm.LogText)) return;
        try { Clipboard.SetText(Vm.LogText); } catch { /* clipboard is briefly locked by another app */ }
    }

    private void LogBox_TextChanged(object sender, TextChangedEventArgs e)
    {
        if (sender is TextBox box) box.ScrollToEnd();
    }
}
