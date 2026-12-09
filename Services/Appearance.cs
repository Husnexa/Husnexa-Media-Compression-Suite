using System.IO;
using System.Text.Json;
using System.Windows;
using Microsoft.Win32;

namespace Husnexa.Services;

public enum AppTheme { Dark, Light }

/// <summary>Light/dark theme: follows Windows by default, or the user's saved choice.</summary>
public sealed class Appearance
{
    private static readonly string File_ =
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Husnexa", "settings.json");

    private sealed record Saved(string Theme = "Auto");

    /// <summary>"Auto", "Dark" or "Light".</summary>
    public string Choice { get; private set; } = "Auto";

    public Appearance() => Choice = LoadChoice();

    public AppTheme Resolve(string choice) => choice switch
    {
        "Light" => AppTheme.Light,
        "Dark"  => AppTheme.Dark,
        _       => SystemPrefersLight() ? AppTheme.Light : AppTheme.Dark,
    };

    public void Use(string choice, bool remember)
    {
        Choice = choice;
        Swap(Resolve(choice));
        if (remember) Persist(choice);
    }

    // The palette dictionary is always merged first; swap it for the other one. The new one is
    // inserted before the old one is removed, so no lookup ever finds an empty theme.
    private static void Swap(AppTheme theme)
    {
        var merged = Application.Current.Resources.MergedDictionaries;
        var fresh = new ResourceDictionary
        {
            Source = new Uri("/Husnexa;component/Themes/" + (theme == AppTheme.Light ? "Palette.Light.xaml" : "Palette.Dark.xaml"), UriKind.Relative),
        };
        merged.Insert(0, fresh);
        foreach (var old in merged.Where(d => !ReferenceEquals(d, fresh) &&
                     d.Source?.OriginalString.Contains("Palette.", StringComparison.Ordinal) == true).ToList())
            merged.Remove(old);
    }

    private static bool SystemPrefersLight()
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize");
            return key?.GetValue("AppsUseLightTheme") is int v && v == 1;
        }
        catch { return false; }
    }

    private static string LoadChoice()
    {
        try
        {
            return File.Exists(File_)
                ? JsonSerializer.Deserialize<Saved>(File.ReadAllText(File_))?.Theme ?? "Auto"
                : "Auto";
        }
        catch { return "Auto"; }
    }

    private static void Persist(string choice)
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(File_)!);
            File.WriteAllText(File_, JsonSerializer.Serialize(new Saved(choice)));
        }
        catch { /* a theme choice is not worth an error */ }
    }
}
