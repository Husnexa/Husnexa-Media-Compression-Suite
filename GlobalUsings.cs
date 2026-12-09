// The project uses both WPF and Windows Forms (the tray notification), so a few type names exist in
// both. Pin those names to the WPF versions for every file.
global using Application      = System.Windows.Application;
global using Clipboard        = System.Windows.Clipboard;
global using DataFormats      = System.Windows.DataFormats;
global using DragDropEffects  = System.Windows.DragDropEffects;
global using DragEventArgs    = System.Windows.DragEventArgs;
global using MessageBox       = System.Windows.MessageBox;
global using MessageBoxButton = System.Windows.MessageBoxButton;
global using MessageBoxImage  = System.Windows.MessageBoxImage;
global using MessageBoxResult = System.Windows.MessageBoxResult;
global using Binding          = System.Windows.Data.Binding;
global using Color            = System.Windows.Media.Color;
global using ColorConverter   = System.Windows.Media.ColorConverter;
global using KeyEventArgs     = System.Windows.Input.KeyEventArgs;
global using MouseEventArgs   = System.Windows.Input.MouseEventArgs;
global using UserControl      = System.Windows.Controls.UserControl;
global using Point            = System.Windows.Point;
global using Control          = System.Windows.Controls.Control;
global using Brushes          = System.Windows.Media.Brushes;
global using DataObject       = System.Windows.DataObject;
global using TextBox          = System.Windows.Controls.TextBox;
global using Appearance       = Husnexa.Services.Appearance;
