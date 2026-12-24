using System.IO;
using System.Windows.Media.Imaging;
using CommunityToolkit.Mvvm.ComponentModel;
using Husnexa.Core;
using Husnexa.Engine;

namespace Husnexa.Models;

public enum ItemState { Waiting, Running, Done, Failed, Cancelled }

/// <summary>One file in the queue, with everything the card shows about it.</summary>
public sealed partial class MediaItem : ObservableObject
{
    public MediaItem(string path, MediaKind kind)
    {
        Path  = path;
        Name  = System.IO.Path.GetFileName(path);
        Kind  = kind;
        Bytes = new FileInfo(path).Length;
    }

    /// <summary>
    /// FFmpeg's progress and MediaInfo's result arrive on worker threads. WPF can leave a card showing
    /// stale text when it is told about changes from another thread, so every notification is
    /// forwarded to the UI thread, in order.
    /// </summary>
    protected override void OnPropertyChanged(System.ComponentModel.PropertyChangedEventArgs e)
    {
        var ui = System.Windows.Application.Current?.Dispatcher;
        if (ui is null || ui.CheckAccess()) base.OnPropertyChanged(e);
        else ui.BeginInvoke(() => base.OnPropertyChanged(e));
    }

    public Guid      Id    { get; } = Guid.NewGuid();
    public string    Path  { get; }
    public string    Name  { get; }
    public MediaKind Kind  { get; }
    public long      Bytes { get; }

    public string BytesText  => ByteText.Format(Bytes);
    public string Extension  => System.IO.Path.GetExtension(Name).TrimStart('.').ToUpperInvariant();
    public string KindLabel  => Kind switch { MediaKind.Image => "IMAGE", MediaKind.Audio => "AUDIO", _ => "VIDEO" };

    /// <summary>The name for a screen reader: WPF swallows a single "_" as an access-key mark.</summary>
    public string SpokenName => Name.Replace("_", "__");

    // ── What ffprobe found ───────────────────────────────────────────────────
    public SourceFacts Facts { get; private set; } = SourceFacts.Unknown;

    [ObservableProperty][NotifyPropertyChangedFor(nameof(MetaLine), nameof(DetailRows))] private string _duration   = "";
    [ObservableProperty][NotifyPropertyChangedFor(nameof(MetaLine), nameof(DetailRows))] private string _resolution = "";
    [ObservableProperty][NotifyPropertyChangedFor(nameof(MetaLine), nameof(DetailRows))] private string _codec      = "";
    [ObservableProperty][NotifyPropertyChangedFor(nameof(MetaLine), nameof(DetailRows))] private string _fps        = "";
    [ObservableProperty][NotifyPropertyChangedFor(nameof(MetaLine), nameof(DetailRows))] private string _bitrate    = "";

    /// <summary>"2:34 · 1920×1080 · H264 · 30 fps · 4.2 Mbps" — whatever is known so far.</summary>
    public string MetaLine => string.Join("  ·  ",
        new[] { Duration, Resolution, Codec, Fps, Bitrate }.Where(s => s.Length > 0));

    public IReadOnlyList<DetailRow> DetailRows => DetailRow.ForItem(this);
    public IEnumerable<string> AudioLines    => Info?.Audio.Select(a => a.Summary) ?? [];
    public IEnumerable<string> SubtitleLines => Info?.Subtitles.Select(s => s.Summary) ?? [];

    public void Apply(ProbeReport r)
    {
        Facts      = r.Facts;
        Duration   = r.Duration;
        Resolution = r.Resolution;
        Codec      = r.Codec;
        Fps        = Kind == MediaKind.Video ? r.Fps : "";
        Bitrate    = r.Bitrate;
        if (Kind == MediaKind.Image) Duration = Bitrate = "";   // a still picture has neither
    }

    public ForecastInput ForecastInput =>
        new(Kind, Name, Bytes, Facts.Seconds, Facts.Width, Facts.Height, Facts.Fps, Facts);

    // ── Rich details from MediaInfo (before and after) ───────────────────────
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(DetailRows), nameof(AudioLines), nameof(SubtitleLines), nameof(HasHdr), nameof(SourceRows))]
    private RichInfo? _info;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ResultRows), nameof(ResultAudioLines))]
    private RichInfo? _resultInfo;

    public bool HasHdr => Info?.IsHdr == true;
    public IReadOnlyList<DetailRow> SourceRows => DetailRow.Technical(Info);
    public IReadOnlyList<DetailRow> ResultRows => DetailRow.Technical(ResultInfo);
    public IEnumerable<string> ResultAudioLines => ResultInfo?.Audio.Select(a => a.Summary) ?? [];
    [ObservableProperty] private BitmapSource? _thumbnail;
    [ObservableProperty] private bool _isExpanded;

    // ── State of the job ─────────────────────────────────────────────────────
    [ObservableProperty] private ItemState _state = ItemState.Waiting;
    [ObservableProperty] private string    _stateText = "Waiting";
    [ObservableProperty] private double    _progress;
    [ObservableProperty] private string    _error = "";
    [ObservableProperty] private string    _outputPath = "";
    [ObservableProperty] private string    _estimate = "";
    [ObservableProperty] private string    _savingText = "";
    [ObservableProperty] private TimeSpan  _elapsed;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(OutputText), nameof(SavedPercent), nameof(IsShrunk))]
    private long _outputBytes;

    // live numbers while encoding
    [ObservableProperty] private bool   _isLive;
    [ObservableProperty] private string _liveSpeed = "";
    [ObservableProperty] private string _liveRate  = "";
    [ObservableProperty] private string _liveEta   = "";

    public string OutputText  => ByteText.Format(OutputBytes);
    public bool   IsShrunk    => SavedPercent > 0;
    public int    SavedPercent => Bytes > 0 && OutputBytes > 0 ? (int)((1.0 - (double)OutputBytes / Bytes) * 100) : 0;

    public void ResetForRetry()
    {
        State = ItemState.Waiting;
        StateText = "Waiting";
        Error = "";
        Progress = 0;
        SavingText = "";
    }

    public void ClearLive()
    {
        IsLive = false;
        LiveSpeed = LiveRate = LiveEta = "";
    }
}
