namespace Husnexa.Models;

/// <summary>
/// The settings panel as the user left it, kept in %APPDATA%\Husnexa\options.json. The trim times are
/// left out on purpose: they belong to one file and would quietly cut the next one.
/// </summary>
public sealed record SavedOptions
{
    /// <summary>The video settings; its name is the active preset ("" for none).</summary>
    public Preset Video { get; init; } = new();
    public bool   PresetEdited { get; init; }

    public int  ImageFormat  { get; init; }
    public int  ImageQuality { get; init; } = 85;
    public int  ImageSize    { get; init; }
    public int  SoundFormat  { get; init; }
    public int  SoundKbps    { get; init; } = 192;
    public bool SoundMono    { get; init; }

    public bool   AddSuffix    { get; init; } = true;
    public bool   OpenWhenDone { get; init; } = true;
    public string OutputFolder { get; init; } = "";
}
