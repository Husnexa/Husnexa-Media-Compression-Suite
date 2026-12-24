using System.Windows;
using System.Windows.Automation.Peers;
using System.Windows.Controls;
using System.Windows.Input;
using Husnexa.Core;
using Husnexa.Models;
using Husnexa.ViewModels;

namespace Husnexa.Views;

public partial class CompressView : UserControl
{
    private const string ReorderFormat = "husnexa/queue-item";

    private MainViewModel Vm => (MainViewModel)DataContext;

    private Point _pressedAt;
    private MediaItem? _pressedItem;

    public CompressView()
    {
        InitializeComponent();
        SizeChanged += (_, _) => FitToSize();
        FitToSize();

        // Screen readers only speak a changed line when they are told that it changed
        System.ComponentModel.DependencyPropertyDescriptor
            .FromProperty(TextBlock.TextProperty, typeof(TextBlock))
            .AddValueChanged(StatusLine, (_, _) =>
                UIElementAutomationPeer.CreatePeerForElement(StatusLine)?.RaiseAutomationEvent(AutomationEvents.LiveRegionChanged));
    }

    // ── Small windows ────────────────────────────────────────────────────────
    public static readonly DependencyProperty IsNarrowProperty =
        DependencyProperty.Register(nameof(IsNarrow), typeof(bool), typeof(CompressView));

    /// <summary>True when the queue cards need their compact layout.</summary>
    public bool IsNarrow
    {
        get => (bool)GetValue(IsNarrowProperty);
        set => SetValue(IsNarrowProperty, value);
    }

    private void FitToSize()
    {
        IsNarrow = ActualWidth is > 0 and < 620;
        Page.Tag = IsNarrow ? 130.0 : 320.0;                       // widest "Save to" folder text

        var low = ActualHeight is > 0 and < 700;                   // the whole page must fit, action bar included
        Page.Margin         = low ? new Thickness(24, 16, 22, 14) : new Thickness(30, 26, 26, 22);
        Hero.Height         = low ? 124 : 206;
        HeroIcon.Visibility = low ? Visibility.Collapsed : Visibility.Visible;
        Subtitle.Visibility = low ? Visibility.Collapsed : Visibility.Visible;
        EmptyHint.Margin    = new Thickness(0, 0, 0, low ? 0 : 40);
    }

    // ── Adding files ─────────────────────────────────────────────────────────
    private void DropZone_Click(object sender, MouseButtonEventArgs e) => PickFiles();

    private void AddFiles_Click(object sender, RoutedEventArgs e)
    {
        e.Handled = true;   // the zone behind the button would otherwise open a second dialog
        PickFiles();
    }

    private void PickFiles()
    {
        static string Filter(IEnumerable<string> exts) => string.Join(";", exts.Select(x => "*" + x));

        var dialog = new Microsoft.Win32.OpenFileDialog
        {
            Title = "Choose videos, images or audio to compress",
            Multiselect = true,
            Filter = $"All supported|{Filter(MediaCatalog.Everything)}" +
                     $"|Videos|{Filter(MediaCatalog.VideoExts)}" +
                     $"|Images|{Filter(MediaCatalog.ImageExts)}" +
                     $"|Audio|{Filter(MediaCatalog.AudioExts)}" +
                     "|All files|*.*",
        };
        if (dialog.ShowDialog() == true) Vm.AddFilesCommand.Execute(dialog.FileNames);
    }

    // ── Reordering the queue by dragging a card ──────────────────────────────
    private void FileList_MouseDown(object sender, MouseButtonEventArgs e)
    {
        _pressedAt   = e.GetPosition(this);
        _pressedItem = ItemUnder(e.OriginalSource as DependencyObject);
    }

    private void FileList_MouseMove(object sender, MouseEventArgs e)
    {
        if (_pressedItem is null || e.LeftButton != MouseButtonState.Pressed) return;

        var delta = _pressedAt - e.GetPosition(this);
        if (Math.Abs(delta.X) < SystemParameters.MinimumHorizontalDragDistance &&
            Math.Abs(delta.Y) < SystemParameters.MinimumVerticalDragDistance) return;

        var item = _pressedItem;
        _pressedItem = null;
        DragDrop.DoDragDrop(FileList, new DataObject(ReorderFormat, item), DragDropEffects.Move);
    }

    private void FileList_DragOver(object sender, DragEventArgs e)
    {
        // The list fills the window once files are queued, so it must still take files from Explorer.
        e.Effects = e.Data.GetDataPresent(ReorderFormat) ? DragDropEffects.Move
                  : e.Data.GetDataPresent(DataFormats.FileDrop) ? DragDropEffects.Copy
                  : DragDropEffects.None;
        e.Handled = true;
    }

    private void FileList_Drop(object sender, DragEventArgs e)
    {
        if (e.Data.GetData(DataFormats.FileDrop) is string[] files)
        {
            Vm.IsDragging = false;
            Vm.AddFilesCommand.Execute(files);
            e.Handled = true;   // the window's own drop handler must not add them again
            return;
        }

        if (e.Data.GetData(ReorderFormat) is not MediaItem moved) return;
        e.Handled = true;

        var target = ItemUnder(e.OriginalSource as DependencyObject);
        var from = Vm.Files.IndexOf(moved);
        var to   = target is not null && target != moved ? Vm.Files.IndexOf(target) : Vm.Files.Count - 1;
        Vm.MoveFileCommand.Execute(new[] { from, to });
    }

    // ── Reordering from the keyboard: Ctrl+Up / Ctrl+Down on any button of a card ──
    private void FileList_KeyDown(object sender, KeyEventArgs e)
    {
        if (Keyboard.Modifiers != ModifierKeys.Control || e.Key is not (Key.Up or Key.Down)) return;
        if (e.OriginalSource is not DependencyObject source || ItemUnder(source) is not { } item) return;
        e.Handled = true;

        var from = Vm.Files.IndexOf(item);
        var to   = from + (e.Key == Key.Up ? -1 : 1);
        if (to < 0 || to >= Vm.Files.Count) return;
        Vm.MoveFileCommand.Execute(new[] { from, to });
        Vm.OverallStatus = $"{item.Name} is now number {to + 1} of {Vm.Files.Count}.";

        // The card is rebuilt at its new place; give it the keyboard again
        FileList.ScrollIntoView(item);
        Dispatcher.BeginInvoke(() =>
        {
            if (FileList.ItemContainerGenerator.ContainerFromItem(item) is ListBoxItem card)
                card.MoveFocus(new TraversalRequest(FocusNavigationDirection.First));
        }, System.Windows.Threading.DispatcherPriority.Input);
    }

    private MediaItem? ItemUnder(DependencyObject? source)
    {
        var container = ItemsControl.ContainerFromElement(FileList, source) as ListBoxItem;
        return container?.Content as MediaItem;
    }
}
