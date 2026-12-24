using System.Collections.ObjectModel;
using System.ComponentModel;
using System.IO;
using System.Text.Json;
using System.Windows.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Husnexa.Core;
using Husnexa.Models;
using Husnexa.Services;

namespace Husnexa.ViewModels;

/// <summary>
/// Every option on the right-hand panel, the presets, and the one-click targets.
/// Turns them into an <see cref="EncodeProfile"/> for the engine.
/// </summary>
public sealed partial class SettingsViewModel : ObservableObject
{
    private readonly PresetStore _store = new();
    private bool _applying;

    /// <summary>Raised whenever a setting that affects output changes (size estimates refresh).</summary>
    public event Action? Changed;

    // ── Which tab of the panel is showing ────────────────────────────────────
    [ObservableProperty] private MediaKind _tab = MediaKind.Video;

    // ── Video ────────────────────────────────────────────────────────────────
    [ObservableProperty] private VideoCodec _codec = VideoCodec.H264;
    [ObservableProperty] private RateMode   _rate  = RateMode.Crf;
    [ObservableProperty] private int _crf       = 18;     // about "no visible difference"
    [ObservableProperty] private int _videoKbps = 2000;
    [ObservableProperty] private int _targetMb  = 50;

    [ObservableProperty] private FrameSize _frame = FrameSize.Original;
    [ObservableProperty] private int  _sizeIndex    = 1;   // 1080p
    [ObservableProperty] private int  _customWidth  = 1920;
    [ObservableProperty] private int  _customHeight = 1080;
    [ObservableProperty] private bool _keepAspect   = true;

    [ObservableProperty] private int _audioIndex = 0;      // keep original
    [ObservableProperty] private int _audioKbps  = 128;
    [ObservableProperty] private string _extraFlags = "";

    // ── Trim ─────────────────────────────────────────────────────────────────
    [ObservableProperty] private string _trimFromText = "";
    [ObservableProperty] private string _trimToText   = "";
    [ObservableProperty] private string _trimError    = "";

    // ── Images ───────────────────────────────────────────────────────────────
    [ObservableProperty] private int _imageFormatIndex;     // WebP · WebP lossless · JPEG · PNG · same
    [ObservableProperty] private int _imageQuality = 85;
    [ObservableProperty] private int _imageSizeIndex;

    // ── Audio files ──────────────────────────────────────────────────────────
    [ObservableProperty] private int  _soundFormatIndex;    // lossless · MP3 · AAC · Opus
    [ObservableProperty] private int  _soundKbps = 192;
    [ObservableProperty] private bool _soundMono;

    // ── Output ───────────────────────────────────────────────────────────────
    [ObservableProperty] private bool   _addSuffix = true;
    [ObservableProperty] private bool   _openWhenDone = true;
    [ObservableProperty] private string _outputFolder = "";

    // ── Environment ──────────────────────────────────────────────────────────
    [ObservableProperty] private HardwareProfile? _hardware;

    // ── Presets ──────────────────────────────────────────────────────────────
    public ObservableCollection<Preset> MyPresets { get; } = new();
    public IReadOnlyList<Preset> BuiltInPresets => PresetStore.BuiltIn;

    [ObservableProperty] private string _activePreset = "";
    [ObservableProperty] private bool   _presetEdited;
    [ObservableProperty] private string _newPresetName = "";

    private static readonly int[] ImageLongSides = [0, 3840, 2560, 1920, 1280, 1080];

    // Properties that change the produced file (they refresh previews and estimates)…
    private static readonly HashSet<string> OutputAffecting = new()
    {
        nameof(Codec), nameof(Rate), nameof(Crf), nameof(VideoKbps), nameof(TargetMb), nameof(Frame),
        nameof(SizeIndex), nameof(CustomWidth), nameof(CustomHeight), nameof(KeepAspect), nameof(AudioIndex),
        nameof(AudioKbps), nameof(ExtraFlags), nameof(TrimFromText), nameof(TrimToText), nameof(ImageFormatIndex),
        nameof(ImageQuality), nameof(ImageSizeIndex), nameof(SoundFormatIndex), nameof(SoundKbps), nameof(SoundMono),
        nameof(Hardware), nameof(Tab),
    };

    // …and the subset a saved preset remembers.
    private static readonly HashSet<string> PresetContent = new()
    {
        nameof(Codec), nameof(Rate), nameof(Crf), nameof(VideoKbps), nameof(TargetMb), nameof(Frame),
        nameof(SizeIndex), nameof(CustomWidth), nameof(CustomHeight), nameof(KeepAspect), nameof(AudioIndex),
        nameof(AudioKbps), nameof(ExtraFlags),
    };

    protected override void OnPropertyChanged(PropertyChangedEventArgs e)
    {
        base.OnPropertyChanged(e);
        var name = e.PropertyName ?? "";

        if (_loaded && name is not (nameof(TrimFromText) or nameof(TrimToText) or nameof(TrimError) or nameof(Tab) or nameof(Hardware)))
        {
            _saveSoon.Stop();
            _saveSoon.Start();
        }

        if (OutputAffecting.Contains(name))
        {
            OnPropertyChanged(nameof(CommandPreview));
            OnPropertyChanged(nameof(TargetSizeHint));
            OnPropertyChanged(nameof(IsWebmCodec));
            OnPropertyChanged(nameof(CodecLabel));
            Changed?.Invoke();
        }
        if (!_applying && PresetContent.Contains(name) && ActivePreset.Length > 0)
            PresetEdited = true;

        // Tell the user about a bad trim time while they type, not only when they press Compress
        if (name is nameof(TrimFromText) or nameof(TrimToText))
        {
            if (TrimFromText.Length == 0 && TrimToText.Length == 0) TrimError = "";
            else ValidateTrim();
        }
    }

    // ── Remembering the panel between starts ─────────────────────────────────
    private static readonly string OptionsFile = JsonFile.PathOf("options.json");
    private readonly DispatcherTimer _saveSoon = new() { Interval = TimeSpan.FromSeconds(1) };
    private bool _loaded;

    public SettingsViewModel() => _saveSoon.Tick += (_, _) => SaveOptions();

    public void LoadOptions()
    {
        if (JsonFile.Load(OptionsFile, text => JsonSerializer.Deserialize<SavedOptions>(text), null) is { } o)
        {
            Apply(o.Video);
            PresetEdited     = o.PresetEdited && ActivePreset.Length > 0;
            ImageFormatIndex = Math.Clamp(o.ImageFormat, 0, 4);
            ImageQuality     = Math.Clamp(o.ImageQuality, 1, 100);
            ImageSizeIndex   = Math.Clamp(o.ImageSize, 0, ImageLongSides.Length - 1);
            SoundFormatIndex = Math.Clamp(o.SoundFormat, 0, 3);
            SoundKbps        = Math.Clamp(o.SoundKbps, 32, 320);
            SoundMono        = o.SoundMono;
            AddSuffix        = o.AddSuffix;
            OpenWhenDone     = o.OpenWhenDone;
            // A folder on a drive that is gone would make every file fail
            OutputFolder     = Directory.Exists(o.OutputFolder) ? o.OutputFolder : "";
        }
        _loaded = true;
    }

    public void SaveOptions()
    {
        _saveSoon.Stop();
        if (!_loaded) return;
        try
        {
            JsonFile.Save(OptionsFile, new SavedOptions
            {
                Video = Snapshot(ActivePreset), PresetEdited = PresetEdited,
                ImageFormat = ImageFormatIndex, ImageQuality = ImageQuality, ImageSize = ImageSizeIndex,
                SoundFormat = SoundFormatIndex, SoundKbps = SoundKbps, SoundMono = SoundMono,
                AddSuffix = AddSuffix, OpenWhenDone = OpenWhenDone, OutputFolder = OutputFolder,
            });
        }
        catch { /* remembering the panel is a convenience */ }
    }

    // ── Derived text ─────────────────────────────────────────────────────────
    /// <summary>Only VP9 writes a .webm file, which restricts the audio to Opus.</summary>
    public bool IsWebmCodec => Codec == VideoCodec.VP9;

    public string CodecLabel => Codec switch
    {
        VideoCodec.H265 => "H.265", VideoCodec.VP9 => "VP9", VideoCodec.AV1 => "AV1", _ => "H.264",
    };

    public string TargetSizeHint =>
        VideoPlan.Decide(Profile, SourceFacts.Unknown).TwoPass ? " MB  (2-pass)" : " MB  (1 pass, GPU)";

    public string CommandPreview
    {
        get
        {
            var p = Profile;
            return Tab switch
            {
                MediaKind.Image => ImageCommand.Build(p, "input.jpg", "output" + OutputNaming.Extension(p, MediaKind.Image, ".jpg")).Preview(),
                MediaKind.Audio => SoundCommand.Build(p, "input.wav", "output" + OutputNaming.Extension(p, MediaKind.Audio, ".wav")).Preview(),
                _               => VideoPlan.Decide(p, SourceFacts.Unknown).PreviewText(),
            };
        }
    }

    // ── The profile the engine uses ──────────────────────────────────────────
    public EncodeProfile Profile => new()
    {
        Codec        = Codec,
        Rate         = Rate,
        Crf          = Crf,
        VideoKbps    = VideoKbps,
        TargetMb     = TargetMb,
        Frame        = Frame,
        ShortSide    = Sizes.ShortSideAt(SizeIndex),
        CustomWidth  = CustomWidth,
        CustomHeight = CustomHeight,
        KeepAspect   = KeepAspect,
        Audio        = AudioIndex switch { 1 => AudioChoice.Aac, 2 => AudioChoice.Mp3, 3 => AudioChoice.Opus, 4 => AudioChoice.Strip, _ => AudioChoice.Keep },
        AudioKbps    = AudioKbps,
        ExtraFlags   = ExtraFlags,
        TrimFrom     = TimeInput.Parse(TrimFromText, out _),
        TrimTo       = TimeInput.Parse(TrimToText, out _),
        ImageFormat  = ImageFormatIndex switch { 1 => ImageTarget.WebPLossless, 2 => ImageTarget.Jpeg, 3 => ImageTarget.Png, 4 => ImageTarget.KeepFormat, _ => ImageTarget.WebP },
        ImageQuality = ImageQuality,
        ImageLongSide = ImageLongSides[Math.Clamp(ImageSizeIndex, 0, ImageLongSides.Length - 1)],
        SoundFormat  = SoundFormatIndex switch { 1 => AudioTarget.Mp3, 2 => AudioTarget.Aac, 3 => AudioTarget.Opus, _ => AudioTarget.Lossless },
        SoundKbps    = SoundKbps,
        SoundMono    = SoundMono,
        Hardware     = Hardware,
    };

    /// <summary>Checks the trim boxes. Returns false (and sets <see cref="TrimError"/>) if they are wrong.</summary>
    public bool ValidateTrim()
    {
        var from = TimeInput.Parse(TrimFromText, out var okFrom);
        var to   = TimeInput.Parse(TrimToText,   out var okTo);
        TrimError = !okFrom || !okTo ? "Use times like 1:30 or 90."
                  : from is { } a && to is { } b && b <= a ? "End must be after start."
                  : "";
        return TrimError.Length == 0;
    }

    // ── One-click targets ────────────────────────────────────────────────────
    private sealed record Quick(string Name, RateMode Rate, int Mb, int Crf, int SizeIndex, FrameSize Frame, int Audio, int AudioKbps);

    private static readonly Dictionary<string, Quick> QuickTargets = new()
    {
        // WhatsApp's limit is 16 MB, Discord's free limit 10 MB, mail 25 MB — aim a little under for overhead
        ["whatsapp"]  = new("WhatsApp · 16 MB",  RateMode.TargetSize, 15, 18, 2, FrameSize.Preset,   1, 96),
        ["discord"]   = new("Discord · 10 MB",   RateMode.TargetSize, 9,  18, 2, FrameSize.Preset,   1, 96),
        ["email"]     = new("Email · 25 MB",     RateMode.TargetSize, 23, 18, 1, FrameSize.Preset,   1, 128),
        // Instagram re-compresses uploads, so give it a clean 1080p master with the original audio
        ["instagram"] = new("Instagram Reel",    RateMode.Crf,        50, 18, 1, FrameSize.Preset,   0, 128),
        ["youtube"]   = new("YouTube upload",    RateMode.Crf,        50, 17, 1, FrameSize.Original, 0, 128),
    };

    [RelayCommand]
    private void ApplyQuickTarget(string key)
    {
        if (!QuickTargets.TryGetValue(key, out var q)) return;
        _applying = true;
        try
        {
            Codec = VideoCodec.H264;
            KeepAspect = true;
            ExtraFlags = "";
            Rate = q.Rate;
            if (q.Rate == RateMode.TargetSize) TargetMb = q.Mb; else Crf = q.Crf;
            Frame = q.Frame;
            SizeIndex = q.SizeIndex;
            AudioIndex = q.Audio;
            AudioKbps = q.AudioKbps;
            ActivePreset = q.Name;
            PresetEdited = false;
            Tab = MediaKind.Video;
        }
        finally { _applying = false; }
        Changed?.Invoke();
    }

    // ── Presets ──────────────────────────────────────────────────────────────
    public void LoadMyPresets()
    {
        MyPresets.Clear();
        foreach (var p in _store.LoadMine()) MyPresets.Add(p);
    }

    [RelayCommand]
    private void ResetToDefaults()
    {
        _applying = true;
        try
        {
            Codec = VideoCodec.H264; Rate = RateMode.Crf; Crf = 18; VideoKbps = 2000; TargetMb = 50;
            Frame = FrameSize.Original; SizeIndex = 1; CustomWidth = 1920; CustomHeight = 1080; KeepAspect = true;
            AudioIndex = 0; AudioKbps = 128; ExtraFlags = "";
            ActivePreset = "";
            PresetEdited = false;
        }
        finally { _applying = false; }
        Changed?.Invoke();
    }

    public void Apply(Preset p)
    {
        _applying = true;
        try
        {
            Codec = p.Codec; Rate = p.Rate; Crf = Math.Clamp(p.Crf, 0, 51); VideoKbps = p.VideoKbps; TargetMb = p.TargetMb;
            Frame = p.Frame; SizeIndex = p.SizeIndex; CustomWidth = p.CustomWidth; CustomHeight = p.CustomHeight;
            KeepAspect = p.KeepAspect; AudioIndex = p.AudioIndex; AudioKbps = p.AudioKbps; ExtraFlags = p.ExtraFlags;
            ActivePreset = p.Name;
            PresetEdited = false;
        }
        finally { _applying = false; }
        Changed?.Invoke();
    }

    [RelayCommand]
    private void SavePreset()
    {
        var name = NewPresetName.Trim();
        if (name.Length == 0) return;

        var existing = MyPresets.FirstOrDefault(p => p.Name == name);
        if (existing is not null) MyPresets.Remove(existing);
        MyPresets.Add(Snapshot(name));
        StorePresets();

        ActivePreset = name;
        PresetEdited = false;
        NewPresetName = "";
    }

    private Preset Snapshot(string name) => new()
    {
        Name = name, Codec = Codec, Rate = Rate, Crf = Crf, VideoKbps = VideoKbps, TargetMb = TargetMb,
        Frame = Frame, SizeIndex = SizeIndex, CustomWidth = CustomWidth, CustomHeight = CustomHeight,
        KeepAspect = KeepAspect, AudioIndex = AudioIndex, AudioKbps = AudioKbps, ExtraFlags = ExtraFlags,
    };

    private void StorePresets()
    {
        try { _store.SaveMine(MyPresets); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            MessageBox.Show($"The presets could not be saved, so this change is lost when Husnexa closes:\n\n{ex.Message}",
                            "Husnexa", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    /// <summary>Asks before a saved preset is removed. Replaceable so automated checks need no dialog.</summary>
    public static Func<string, bool> ConfirmDelete { get; set; } = name =>
        MessageBox.Show($"Delete the preset \"{name}\"?", "Husnexa", MessageBoxButton.YesNo, MessageBoxImage.Question)
        == MessageBoxResult.Yes;

    [RelayCommand]
    private void DeletePreset(Preset preset)
    {
        if (!ConfirmDelete(preset.Name)) return;
        MyPresets.Remove(preset);
        StorePresets();
        if (ActivePreset == preset.Name) ActivePreset = "";
    }
}
