using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;
using Husnexa.Services;

namespace Husnexa;

public partial class App : Application
{
    /// <summary>Files given on the command line (Explorer's "Compress with Husnexa").</summary>
    public static string[] StartupFiles { get; private set; } = [];

    /// <summary>Raised on the UI thread when a second launch hands its files to this window.</summary>
    public static event Action<string[]>? FilesReceived;

    protected override void OnStartup(StartupEventArgs e)
    {
        // Already running? Pass the files over and quit.
        if (!SingleInstanceService.TryBecomePrimary())
        {
            var args = e.Args.Length > 0 ? e.Args : ["--activate"];
            if (SingleInstanceService.SendToPrimary(args))
            {
                Environment.Exit(0);
                return;
            }
            // The first copy did not answer (still starting?) — carry on as a normal start.
        }

        StartupFiles = e.Args;
        SingleInstanceService.StartListening(paths => Dispatcher.InvokeAsync(() => Receive(paths)));

        // One keyboard-focus look for every control, instead of WPF's faint dotted box
        EventManager.RegisterClassHandler(typeof(Control), UIElement.PreviewGotKeyboardFocusEvent,
            new KeyboardFocusChangedEventHandler(ApplyFocusRing));

        // Registered before the window loads so XAML and start-up errors are caught too
        DispatcherUnhandledException += (_, args) => { Report(args.Exception); args.Handled = true; };
        AppDomain.CurrentDomain.UnhandledException += (_, args) =>
        {
            if (args.ExceptionObject is Exception ex) Report(ex);
        };

        base.OnStartup(e);
    }

    /// <summary>True while Windows is signing out or shutting down: no questions then, just leave cleanly.</summary>
    public static bool WindowsIsClosing { get; private set; }

    protected override void OnSessionEnding(SessionEndingCancelEventArgs e)
    {
        WindowsIsClosing = true;
        base.OnSessionEnding(e);
    }

    protected override void OnExit(ExitEventArgs e)
    {
        _vm?.Leave();
        base.OnExit(e);
    }

    private static ViewModels.MainViewModel? _vm;

    /// <summary>The window hands over its state here, because it is already gone when the app exits.</summary>
    public static void Track(ViewModels.MainViewModel vm) => _vm = vm;

    private void Receive(string[] paths)
    {
        if (MainWindow is { } w)
        {
            if (w.WindowState == WindowState.Minimized) w.WindowState = WindowState.Normal;
            w.Activate();
        }
        var files = paths.Where(p => p != "--activate").ToArray();
        if (files.Length > 0) FilesReceived?.Invoke(files);
    }

    private void ApplyFocusRing(object sender, KeyboardFocusChangedEventArgs e)
    {
        if (sender is Control c && TryFindResource("FocusRing") is Style ring &&
            !ReferenceEquals(c.FocusVisualStyle, ring) &&
            c.ReadLocalValue(FrameworkElement.FocusVisualStyleProperty) == DependencyProperty.UnsetValue)
        {
            c.FocusVisualStyle = ring;
        }
    }

    private static void Report(Exception ex)
    {
        while (ex.InnerException is not null) ex = ex.InnerException;
        var trace = ex.StackTrace ?? "";
        MessageBox.Show($"Something went wrong:\n\n{ex.GetType().Name}: {ex.Message}\n\n{trace[..Math.Min(500, trace.Length)]}",
                        "Husnexa", MessageBoxButton.OK, MessageBoxImage.Error);
    }
}
