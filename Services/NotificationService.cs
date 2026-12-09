using System.Runtime.InteropServices;
using System.Windows.Interop;
using WinForms = System.Windows.Forms;

namespace Husnexa.Services;

/// <summary>Windows notification + taskbar flash when a batch finishes.</summary>
public sealed class NotificationService : IDisposable
{
    private WinForms.NotifyIcon? _icon;

    /// <summary>Set HUSNEXA_QUIET=1 (automated tests, scripts) to skip the balloon and taskbar flash.</summary>
    private static bool Quiet => Environment.GetEnvironmentVariable("HUSNEXA_QUIET") == "1";

    public void Notify(string title, string text, bool isError = false)
    {
        if (Quiet) return;
        try
        {
            if (_icon == null)
            {
                _icon = new WinForms.NotifyIcon { Text = "Husnexa" };
                var exe = Environment.ProcessPath;
                _icon.Icon = exe != null
                    ? System.Drawing.Icon.ExtractAssociatedIcon(exe)
                    : System.Drawing.SystemIcons.Application;
                _icon.BalloonTipClicked += (_, _) => BringToFront();
            }
            _icon.Visible = true;
            _icon.ShowBalloonTip(5000, title, text,
                isError ? WinForms.ToolTipIcon.Warning : WinForms.ToolTipIcon.Info);
        }
        catch { /* notifications are optional */ }

        FlashTaskbar();
    }

    private static void BringToFront()
    {
        var w = Application.Current?.MainWindow;
        if (w == null) return;
        if (w.WindowState == System.Windows.WindowState.Minimized)
            w.WindowState = System.Windows.WindowState.Normal;
        w.Activate();
    }

    // ── Flash the taskbar button until the window is focused ─────────────────
    [StructLayout(LayoutKind.Sequential)]
    private struct FLASHWINFO
    {
        public uint cbSize; public IntPtr hwnd; public uint dwFlags; public uint uCount; public uint dwTimeout;
    }
    [DllImport("user32.dll")] private static extern bool FlashWindowEx(ref FLASHWINFO pwfi);

    private static void FlashTaskbar()
    {
        var w = Application.Current?.MainWindow;
        if (w == null || w.IsActive) return;
        var info = new FLASHWINFO
        {
            cbSize  = (uint)Marshal.SizeOf<FLASHWINFO>(),
            hwnd    = new WindowInteropHelper(w).Handle,
            dwFlags = 3 | 12,   // FLASHW_ALL | FLASHW_TIMERNOFG
        };
        FlashWindowEx(ref info);
    }

    public void Dispose()
    {
        if (_icon == null) return;
        _icon.Visible = false;
        _icon.Dispose();
    }
}
