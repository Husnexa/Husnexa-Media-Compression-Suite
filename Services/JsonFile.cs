using System.IO;
using System.Text.Json;

namespace Husnexa.Services;

/// <summary>
/// Small settings files, written so that a crash or power cut can never leave half a file, and
/// read so that a damaged one is set aside as "*.corrupt" instead of being overwritten.
/// </summary>
public static class JsonFile
{
    public static string PathOf(string name) =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Husnexa", name);

    /// <summary>Reads the file with <paramref name="read"/>; <paramref name="fallback"/> when it is missing or damaged.</summary>
    public static T Load<T>(string path, Func<string, T?> read, T fallback)
    {
        string text;
        try
        {
            if (!File.Exists(path)) return fallback;
            text = File.ReadAllText(path);
        }
        catch { return fallback; }   // locked or no access: the file itself is fine, leave it alone

        try { return read(text) ?? fallback; }
        catch
        {
            SetAside(path);
            return fallback;
        }
    }

    /// <summary>Keeps a copy of a damaged file, so nothing the user saved is lost for good.</summary>
    public static void SetAside(string path)
    {
        try { File.Copy(path, path + ".corrupt", overwrite: true); } catch { }
    }

    /// <summary>Writes beside the file first, then swaps it in. Throws when the folder cannot be written.</summary>
    public static void Save<T>(string path, T value, JsonSerializerOptions? options = null)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var fresh = path + ".tmp";
        File.WriteAllText(fresh, JsonSerializer.Serialize(value, options));
        File.Move(fresh, path, overwrite: true);
    }
}
