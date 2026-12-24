using Microsoft.Win32;

namespace Husnexa.Services;

/// <summary>
/// Adds "Compress with Husnexa" to Explorer's right-click menu for supported files.
/// Written under HKCU, so it needs no admin rights and only affects this user.
/// </summary>
public static class ShellIntegrationService
{
    private const string VerbKey = "HusnexaCompress";
    private const string MenuText = "Compress with Husnexa";

    private static IEnumerable<string> Extensions => Core.MediaCatalog.Everything;

    private static string KeyFor(string ext) =>
        $@"Software\Classes\SystemFileAssociations\{ext}\shell\{VerbKey}";

    private static string ExePath => Environment.ProcessPath ?? "";

    public static bool IsRegistered()
    {
        using var key = Registry.CurrentUser.OpenSubKey(KeyFor(".mp4") + @"\command");
        var cmd = key?.GetValue("") as string;
        // Counts as on only if it points at THIS exe (a moved install needs re-adding).
        return cmd != null && cmd.Contains(ExePath, StringComparison.OrdinalIgnoreCase);
    }

    public static void Register()
    {
        var exe = ExePath;
        foreach (var ext in Extensions)
        {
            using var verb = Registry.CurrentUser.CreateSubKey(KeyFor(ext));
            verb.SetValue("", MenuText);
            verb.SetValue("Icon", $"\"{exe}\",0");
            verb.SetValue("MultiSelectModel", "Player");   // without it Explorer hides the entry above 15 files
            using var cmd = verb.CreateSubKey("command");
            cmd.SetValue("", $"\"{exe}\" \"%1\"");
        }
    }

    /// <summary>Entries written by an older version get today's settings.</summary>
    public static void Refresh()
    {
        if (!IsRegistered()) return;
        using var key = Registry.CurrentUser.OpenSubKey(KeyFor(".mp4"));
        if (key?.GetValue("MultiSelectModel") is null) Register();
    }

    public static void Unregister()
    {
        foreach (var ext in Extensions)
        {
            try { Registry.CurrentUser.DeleteSubKeyTree(KeyFor(ext), throwOnMissingSubKey: false); }
            catch { /* already gone */ }
        }
    }
}
