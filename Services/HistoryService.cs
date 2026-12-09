using System.IO;
using System.Text.Json;

namespace Husnexa.Services;

/// <summary>One finished compression, kept in %APPDATA%\Husnexa\history.json.</summary>
public class HistoryEntry
{
    public string   Name         { get; set; } = "";
    public string   Kind         { get; set; } = "VIDEO";
    public string   SourcePath   { get; set; } = "";
    public string   OutputPath   { get; set; } = "";
    public long     OriginalSize { get; set; }
    public long     OutputSize   { get; set; }
    public DateTime FinishedAt   { get; set; }

    // Display-only values — computed, so not written to history.json
    [System.Text.Json.Serialization.JsonIgnore]
    public long   Saved        => Math.Max(0, OriginalSize - OutputSize);
    [System.Text.Json.Serialization.JsonIgnore]
    public string SizesText    => $"{Core.ByteText.Format(OriginalSize)} → {Core.ByteText.Format(OutputSize)}";
    [System.Text.Json.Serialization.JsonIgnore]
    public string SavedText    => OriginalSize > 0 && OutputSize < OriginalSize
                                      ? $"−{(int)((1.0 - (double)OutputSize / OriginalSize) * 100)}%"
                                      : "no saving";
    [System.Text.Json.Serialization.JsonIgnore]
    public string WhenText     => FinishedAt.ToString("dd MMM yyyy, h:mm tt");

    /// <summary>Icon for the file type (Segoe Fluent Icons): video, photo or music.</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public string KindGlyph    => Kind switch { "IMAGE" => "", "AUDIO" => "", _ => "" };

    [System.Text.Json.Serialization.JsonIgnore]
    public string KindText     => Kind switch { "IMAGE" => "Image", "AUDIO" => "Audio", _ => "Video" };
}

public class HistoryService
{
    private const int MaxEntries = 500;

    private static readonly string FilePath =
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
                     "Husnexa", "history.json");

    private static readonly JsonSerializerOptions Json = new() { WriteIndented = true };

    public List<HistoryEntry> Load()
    {
        try
        {
            if (!File.Exists(FilePath)) return new();
            return JsonSerializer.Deserialize<List<HistoryEntry>>(File.ReadAllText(FilePath)) ?? new();
        }
        catch { return new(); }   // a damaged file just starts a fresh history
    }

    public void Save(IEnumerable<HistoryEntry> entries)
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(FilePath)!);
            File.WriteAllText(FilePath, JsonSerializer.Serialize(entries.Take(MaxEntries).ToList(), Json));
        }
        catch { /* history is a convenience — never block compression on it */ }
    }
}
