using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using ConvertStudio.Core.Conversion;
using ConvertStudio.Core.Engine;
using ConvertStudio.Core.Files;
using ConvertStudio.Core.History;
using ConvertStudio.Core.Licensing;
using ConvertStudio.Core.Logging;
using ConvertStudio.Core.Media;
using ConvertStudio.Core.Presets;
using ConvertStudio.Core.Queue;
using ConvertStudio.Core.Settings;
using ConvertStudio.Services;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media.Imaging;

namespace ConvertStudio.ViewModels;

public sealed partial class StagedFileViewModel(MediaInfo media, ConvertViewModel owner) : ObservableObject
{
    public MediaInfo Media { get; } = media;
    public string Name => Media.FileName;
    public string Details => Format.Describe(Media);
    public string KindGlyph => Format.KindGlyph(Media.Kind);
    public string Path => Media.FilePath;

    [ObservableProperty] public partial BitmapImage? Thumbnail { get; set; }
    [ObservableProperty] public partial string TargetText { get; set; } = "";
    [ObservableProperty] public partial string? EstimateText { get; set; }
    [ObservableProperty] public partial string? ProblemText { get; set; }
    [ObservableProperty] public partial string? WarningText { get; set; }

    public bool HasThumbnail => Thumbnail is not null;
    public bool HasWarning => WarningText is not null;

    partial void OnThumbnailChanged(BitmapImage? value) => OnPropertyChanged(nameof(HasThumbnail));
    partial void OnWarningTextChanged(string? value) => OnPropertyChanged(nameof(HasWarning));

    [RelayCommand]
    private void Remove() => owner.RemoveFile(this);

    public override string ToString() => $"{Name}, {Details}" + (string.IsNullOrEmpty(TargetText) ? "" : $", converting {TargetText.TrimStart('→', ' ')}");
}

/// <summary>Quick filters above the format pickers.</summary>
public enum FormatFilter { All, Phones, Web, Smallest }

public sealed partial class FormatChip(OutputFormat format, bool isLocked) : ObservableObject
{
    private static readonly Dictionary<string, string> Short = new()
    {
        ["mp4"] = "Plays almost everywhere", ["mkv"] = "Keeps every track", ["mov"] = "For Apple editing apps",
        ["webm"] = "Small, made for the web", ["avi"] = "For older players", ["wmv"] = "For older Windows apps",
        ["mpeg"] = "For DVD-era players",
        ["mp3"] = "Plays on anything", ["m4a"] = "For Apple and modern players", ["aac"] = "Raw AAC stream",
        ["flac"] = "Lossless, for archiving", ["wav"] = "Uncompressed, large", ["ogg"] = "Open Vorbis audio",
        ["opus"] = "Tiny files, great sound", ["wma"] = "For legacy devices",
        ["png"] = "Lossless, keeps transparency", ["jpeg"] = "Small photos, no transparency",
        ["webp"] = "Smaller, keeps transparency", ["avif"] = "Smallest, slower to make", ["gif"] = "Simple animations",
        ["bmp"] = "Uncompressed bitmap", ["tiff"] = "For print and archiving",
    };

    private static readonly HashSet<string> ForPhones = ["mp4", "mov", "mp3", "m4a", "aac", "jpeg", "png", "webp"];
    private static readonly HashSet<string> ForWeb = ["mp4", "webm", "mp3", "m4a", "opus", "ogg", "webp", "avif", "jpeg", "png", "gif"];
    private static readonly HashSet<string> Smallest = ["webm", "mp4", "opus", "m4a", "avif", "webp"];

    public OutputFormat Format { get; } = format;
    public string Label => Format.DisplayName;
    public string Description => Format.Description + (IsLocked ? " (Premium)" : "");
    public string ShortDescription => Short.GetValueOrDefault(Format.Id, Format.Description);

    public bool Matches(FormatFilter filter) => filter switch
    {
        FormatFilter.Phones => ForPhones.Contains(Format.Id),
        FormatFilter.Web => ForWeb.Contains(Format.Id),
        FormatFilter.Smallest => Smallest.Contains(Format.Id),
        _ => true,
    };

    [ObservableProperty] public partial bool IsLocked { get; set; } = isLocked;

    public override string ToString() => IsLocked ? $"{Label}, Premium" : Label;
}

public sealed partial class FormatGroup : ObservableObject
{
    private readonly ConvertViewModel _owner;
    private bool _reverting;

    public FormatGroup(ConvertViewModel owner, MediaKind kind, string title, IEnumerable<FormatChip> chips, string selectedId)
    {
        _owner = owner;
        Kind = kind;
        Title = title;
        Chips = new ObservableCollection<FormatChip>(chips);
        SelectedChip = Chips.FirstOrDefault(c => c.Format.Id == selectedId && !c.IsLocked) ?? Chips.First(c => !c.IsLocked);
        Refresh();
    }

    /// <summary>How many formats show before "+N more" (when no filter is active).</summary>
    private const int CollapsedCount = 4;

    public MediaKind Kind { get; }
    public string Title { get; }
    public string ShortTitle => Kind switch { MediaKind.Video => "Video", MediaKind.Audio => "Audio", _ => "Image" };
    public ObservableCollection<FormatChip> Chips { get; }

    /// <summary>The formats shown right now: filtered, collapsed to the most useful few, and always including the selection.</summary>
    public ObservableCollection<FormatChip> VisibleChips { get; } = [];

    [ObservableProperty] public partial FormatChip? SelectedChip { get; set; }
    [ObservableProperty] public partial string Header { get; set; } = "";
    [ObservableProperty] public partial bool IsExpanded { get; set; }
    [ObservableProperty] public partial string? MoreText { get; set; }
    [ObservableProperty] public partial string? MoreHint { get; set; }

    /// <summary>True when this is the only group: formats show as cards with a short description.</summary>
    [ObservableProperty] public partial bool UseCards { get; set; }
    public bool UseChips => !UseCards;
    partial void OnUseCardsChanged(bool value) => OnPropertyChanged(nameof(UseChips));

    public bool HasMore => MoreText is not null;
    public OutputFormat? Selected => SelectedChip?.Format;
    public string? SelectedDescription => SelectedChip?.Format.Description;

    partial void OnMoreTextChanged(string? value) => OnPropertyChanged(nameof(HasMore));

    [RelayCommand]
    private void ToggleMore()
    {
        IsExpanded = !IsExpanded;
        Refresh();
    }

    /// <summary>Re-applies the owner's filter and the collapsed limit. The selected format is never removed.</summary>
    public void Refresh()
    {
        var filter = _owner.FormatFilter;
        var candidates = Chips.Where(c => c.Matches(filter)).ToList();
        var limited = filter == FormatFilter.All && !IsExpanded;
        var shown = (limited ? candidates.Take(CollapsedCount) : candidates).ToHashSet();
        if (SelectedChip is { } selected) shown.Add(selected);
        var ordered = Chips.Where(shown.Contains).ToList();

        foreach (var c in VisibleChips.Where(c => !shown.Contains(c)).ToList()) VisibleChips.Remove(c);
        for (var i = 0; i < ordered.Count; i++)
        {
            var at = VisibleChips.IndexOf(ordered[i]);
            if (at < 0) VisibleChips.Insert(i, ordered[i]);
            else if (at != i) VisibleChips.Move(at, i);
        }

        var hidden = candidates.Where(c => !shown.Contains(c)).ToList();
        MoreText = IsExpanded ? "Show fewer" : hidden.Count > 0 ? $"+{hidden.Count} more" : null;
        MoreHint = hidden.Count > 0 ? string.Join(", ", hidden.Select(c => c.Label)) : null;
    }

    /// <summary>Makes a format visible before it becomes the selection, so the picker can show it as selected.</summary>
    partial void OnSelectedChipChanging(FormatChip? value)
    {
        if (value is null || VisibleChips.Contains(value)) return;
        var index = VisibleChips.Count(c => Chips.IndexOf(c) < Chips.IndexOf(value));
        VisibleChips.Insert(index, value);
    }

    partial void OnSelectedChipChanged(FormatChip? oldValue, FormatChip? newValue)
    {
        OnPropertyChanged(nameof(SelectedDescription));
        if (_reverting) return;
        if (newValue is null && oldValue is not null)
        {
            // Chips act like radio buttons: never leave a group without a selection.
            RevertTo(oldValue);
            return;
        }
        if (newValue is { IsLocked: true })
        {
            RevertTo(oldValue);
            _owner.PromptPremium($"{newValue.Format.DisplayName} output is part of Premium.");
            return;
        }
        _owner.OnOptionsChanged();
    }

    /// <summary>
    /// Restores the previous selection. Deferred to the next dispatcher turn: a value changed while the grid is
    /// still pushing its own selection is ignored by the binding, which would leave the locked chip looking
    /// selected while a different format is actually used.
    /// </summary>
    private void RevertTo(FormatChip? previous)
    {
        _reverting = true;
        SelectedChip = previous;
        _reverting = false;
        var ui = Microsoft.UI.Dispatching.DispatcherQueue.GetForCurrentThread();
        ui?.TryEnqueue(() =>
        {
            _reverting = true;
            OnPropertyChanged(nameof(SelectedChip));
            _reverting = false;
        });
    }
}

public sealed record PresetChip(QualityPreset Preset, string Label, string Hint)
{
    public override string ToString() => Label;
}

/// <summary>
/// State behind each converter page (Convert, Video, Audio, Image, Compress). One instance per mode lives for the
/// whole session, so files you add stay put when you switch pages.
/// </summary>
public sealed partial class ConvertViewModel : ObservableObject
{
    private readonly IMediaEngine _engine;
    private readonly ConversionQueue _queue;
    private readonly EntitlementService _entitlements;
    private readonly SettingsStore _settings;
    private readonly PickerService _pickers;
    private readonly DialogService _dialogs;
    private readonly NavigationService _navigation;
    private readonly ThumbnailService _thumbnails;
    private readonly HistoryStore _history;
    private readonly ShellService _shell;
    private readonly PresetStore _presetStore;
    private readonly DispatcherQueue _ui;
    private EncoderSupport? _encoders;
    private bool _suspendRecompute;

    public ConvertViewModel(WorkspaceMode mode, IServiceProvider services, DispatcherQueue ui)
    {
        Mode = mode;
        _ui = ui;
        _engine = Get<IMediaEngine>(services);
        _queue = Get<ConversionQueue>(services);
        _entitlements = Get<EntitlementService>(services);
        _settings = Get<SettingsStore>(services);
        _pickers = Get<PickerService>(services);
        _dialogs = Get<DialogService>(services);
        _navigation = Get<NavigationService>(services);
        _thumbnails = Get<ThumbnailService>(services);
        _history = Get<HistoryStore>(services);
        _shell = Get<ShellService>(services);
        _presetStore = Get<PresetStore>(services);

        Presets = mode == WorkspaceMode.Compress
            ?
            [
                new(QualityPreset.High, "Light", "Gentle compression. Visually almost identical to the original."),
                new(QualityPreset.Balanced, "Balanced", "A good reduction with quality most people won't notice."),
                new(QualityPreset.Small, "Strong", "Smallest files. Some quality loss may be visible."),
            ]
            :
            [
                new(QualityPreset.Original, "Original", "Keeps the original quality. Copies streams unchanged when the format allows."),
                new(QualityPreset.High, "Best", "High quality. Larger files."),
                new(QualityPreset.Balanced, "Balanced", "Great quality at a sensible size."),
                new(QualityPreset.Small, "Smaller", "Smaller files with some quality loss."),
            ];
        var defaultPreset = mode switch
        {
            WorkspaceMode.Audio => _settings.Current.DefaultAudioPreset,
            WorkspaceMode.Image => _settings.Current.DefaultImagePreset,
            WorkspaceMode.Compress => QualityPreset.Balanced,
            _ => _settings.Current.DefaultVideoPreset,
        };
        SelectedPreset = Presets.FirstOrDefault(p => p.Preset == defaultPreset) ?? Presets.First(p => p.Preset == QualityPreset.Balanced);

        AudioTrackOptions = [new("First track only", AudioTrackMode.First), new("All tracks", AudioTrackMode.All), new("No audio", AudioTrackMode.None)];
        SelectedAudioTracks = AudioTrackOptions[0];
        ResolutionOptions = [new("Original", null), new("4K (2160p)", 2160), new("1440p", 1440), new("1080p", 1080), new("720p", 720), new("480p", 480), new("360p", 360)];
        SelectedResolution = ResolutionOptions[0];
        FrameRateOptions = [new("Original", null), new("60 fps", 60), new("30 fps", 30), new("25 fps", 25), new("24 fps", 24)];
        SelectedFrameRate = FrameRateOptions[0];
        AudioBitrateOptions = [new("Automatic", null), new("320 kbps", 320), new("256 kbps", 256), new("192 kbps", 192), new("160 kbps", 160), new("128 kbps", 128), new("96 kbps", 96), new("64 kbps", 64)];
        SelectedAudioBitrate = AudioBitrateOptions[0];
        ChannelOptions = [new("Original", null), new("Stereo", 2), new("Mono", 1)];
        SelectedChannels = ChannelOptions[0];
        BitDepthOptions = [new("Automatic", null), new("16-bit", 16), new("24-bit", 24)];
        SelectedBitDepth = BitDepthOptions[0];
        BackgroundOptions = [new("White", "#FFFFFF"), new("Black", "#000000"), new("Light grey", "#F2F2F2")];
        SelectedBackground = BackgroundOptions[0];

        Files.CollectionChanged += (_, _) =>
        {
            OnPropertyChanged(nameof(HasFiles));
            OnPropertyChanged(nameof(IsEmpty));
            OnPropertyChanged(nameof(FileCountText));
            RefreshGroups();
            UpdateGroupHeaders();
            OnOptionsChanged();
        };
        _entitlements.Changed += () => _ui.TryEnqueue(() =>
        {
            OnPropertyChanged(nameof(IsPremium));
            OnPropertyChanged(nameof(IsAdvancedLocked));
            OnPropertyChanged(nameof(AdvancedOpacity));
            OnPropertyChanged(nameof(PresetsAllowed));
            OnPropertyChanged(nameof(PresetsLocked));
            RebuildGroups();
            OnOptionsChanged();
        });
        _history.Changed += () => _ui.TryEnqueue(LoadRecent);
        _presetStore.Changed += () => _ui.TryEnqueue(LoadSavedPresets);
        LoadSavedPresets();

        RefreshGroups();
        LoadRecent();
        _ = LoadEncodersAsync();
    }

    private static T Get<T>(IServiceProvider s) where T : notnull => (T)s.GetService(typeof(T))!;

    public WorkspaceMode Mode { get; }

    public string Title => Mode switch
    {
        WorkspaceMode.Video => "Video Converter",
        WorkspaceMode.Audio => "Audio Converter",
        WorkspaceMode.Image => "Image Converter",
        WorkspaceMode.Compress => "Compression Studio",
        _ => "Convert",
    };

    public string Subtitle => Mode switch
    {
        WorkspaceMode.Video => "Change format, resolution and quality. Your files never leave this PC.",
        WorkspaceMode.Audio => "Convert music and recordings, or extract the soundtrack from a video.",
        WorkspaceMode.Image => "Convert, resize and compress images, with transparency handled carefully.",
        WorkspaceMode.Compress => "Make videos, music and images smaller while keeping them looking and sounding good.",
        _ => "Add videos, music or images, choose a format, and convert.",
    };

    public string DropTitle => Mode switch
    {
        WorkspaceMode.Video => "Drop videos here",
        WorkspaceMode.Audio => "Drop audio or video files here",
        WorkspaceMode.Image => "Drop images here",
        WorkspaceMode.Compress => "Drop files to compress",
        _ => "Drop files here to convert",
    };

    public string DropHint => Mode switch
    {
        WorkspaceMode.Video => "MP4, MKV, MOV, AVI, WebM, WMV, MPEG and more",
        WorkspaceMode.Audio => "MP3, WAV, FLAC, AAC, M4A, OGG, Opus, WMA, or any video",
        WorkspaceMode.Image => "PNG, JPEG, WebP, BMP, TIFF, GIF, AVIF, HEIC",
        _ => "MP4, MOV, MKV, MP3, FLAC, WAV, PNG, JPEG, WebP and more",
    };

    private MediaKind? FixedKind => Mode switch
    {
        WorkspaceMode.Video => MediaKind.Video,
        WorkspaceMode.Audio => MediaKind.Audio,
        WorkspaceMode.Image => MediaKind.Image,
        _ => null,
    };

    public ObservableCollection<StagedFileViewModel> Files { get; } = [];
    public ObservableCollection<FormatGroup> FormatGroups { get; } = [];
    public ObservableCollection<NoticeViewModel> Notices { get; } = [];

    /// <summary>Decisions the user must make before converting. Shown next to the Convert button.</summary>
    public ObservableCollection<NoticeViewModel> BlockingNotices { get; } = [];

    public bool HasBlockingNotices => BlockingNotices.Count > 0;
    public ObservableCollection<HistoryEntry> Recent { get; } = [];
    public IReadOnlyList<PresetChip> Presets { get; }

    public bool HasFiles => Files.Count > 0;
    public bool IsEmpty => Files.Count == 0;

    // ---- Format filters ("All / For phones / For the web / Smallest")
    public IReadOnlyList<string> FormatFilterOptions { get; } = ["All", "For phones", "For the web", "Smallest"];
    [ObservableProperty] public partial int FormatFilterIndex { get; set; }
    public FormatFilter FormatFilter => (FormatFilter)Math.Clamp(FormatFilterIndex, 0, 3);
    public bool ShowFormatFilters => !IsCompress && HasGroups;

    /// <summary>One group: show big format cards with descriptions. Several: compact chips.</summary>
    public bool UseFormatCards => FormatGroups.Count == 1;
    public bool UseFormatChips => FormatGroups.Count > 1;

    partial void OnFormatFilterIndexChanged(int value)
    {
        foreach (var g in FormatGroups) g.Refresh();
    }

    // ---- Before / after total
    public string TotalTitle => IsCompress ? "Before and after" : "Total, estimated";
    public string BeforeLabel => IsCompress ? "Now" : "Before";
    [ObservableProperty] public partial Microsoft.UI.Xaml.GridLength BarSolid { get; set; } = new(0, Microsoft.UI.Xaml.GridUnitType.Star);
    [ObservableProperty] public partial Microsoft.UI.Xaml.GridLength BarRange { get; set; } = new(0, Microsoft.UI.Xaml.GridUnitType.Star);
    [ObservableProperty] public partial Microsoft.UI.Xaml.GridLength BarRest { get; set; } = new(1, Microsoft.UI.Xaml.GridUnitType.Star);
    [ObservableProperty] public partial bool HasEstimate { get; set; }
    public bool HasNoEstimate => !HasEstimate;
    partial void OnHasEstimateChanged(bool value) => OnPropertyChanged(nameof(HasNoEstimate));

    // ---- Decisions and the Convert caption
    [ObservableProperty] public partial string DecisionHeader { get; set; } = "";
    [ObservableProperty] public partial string ConvertCaption { get; set; } = "";
    public bool IsCompress => Mode == WorkspaceMode.Compress;
    public bool IsHome => Mode == WorkspaceMode.Home;
    public bool ShowRecent => IsHome && Recent.Count > 0;
    public bool IsPremium => _entitlements.IsPremium;
    public bool IsAdvancedLocked => !_entitlements.IsPremium;
    public string FileCountText => Files.Count == 1 ? "1 file" : $"{Files.Count} files";

    [ObservableProperty] public partial PresetChip? SelectedPreset { get; set; }
    [ObservableProperty] public partial bool IsImporting { get; set; }
    [ObservableProperty] public partial string? ImportMessage { get; set; }
    [ObservableProperty] public partial bool ImportMessageOffersPremium { get; set; }
    [ObservableProperty] public partial string? EstimateText { get; set; }
    [ObservableProperty] public partial string? EstimateBasis { get; set; }
    [ObservableProperty] public partial string OriginalSizeText { get; set; } = "";
    [ObservableProperty] public partial string? SavingText { get; set; }
    [ObservableProperty] public partial double SavingFraction { get; set; }
    [ObservableProperty] public partial string? SummaryText { get; set; }
    [ObservableProperty] public partial bool CanConvert { get; set; }
    [ObservableProperty] public partial string ConvertButtonText { get; set; } = "Convert";
    [ObservableProperty] public partial string? CustomOutputFolder { get; set; }

    // ---- Advanced: video
    public IReadOnlyList<Option<int?>> ResolutionOptions { get; }
    public IReadOnlyList<Option<double?>> FrameRateOptions { get; }
    public IReadOnlyList<Option<AudioTrackMode>> AudioTrackOptions { get; }
    [ObservableProperty] public partial IReadOnlyList<Option<VideoCodecChoice>> VideoCodecOptions { get; set; } = [];
    [ObservableProperty] public partial IReadOnlyList<Option<AudioCodecChoice>> AudioCodecOptions { get; set; } = [];
    [ObservableProperty] public partial Option<int?>? SelectedResolution { get; set; }
    [ObservableProperty] public partial Option<double?>? SelectedFrameRate { get; set; }
    [ObservableProperty] public partial Option<VideoCodecChoice>? SelectedVideoCodec { get; set; }
    [ObservableProperty] public partial Option<AudioCodecChoice>? SelectedAudioCodec { get; set; }
    [ObservableProperty] public partial Option<AudioTrackMode>? SelectedAudioTracks { get; set; }
    [ObservableProperty] public partial double VideoBitrateKbps { get; set; } = double.NaN;
    [ObservableProperty] public partial double TargetSizeMb { get; set; } = double.NaN;
    [ObservableProperty] public partial bool KeepSubtitles { get; set; } = true;
    [ObservableProperty] public partial bool PreserveMetadata { get; set; } = true;

    // ---- Advanced: audio
    public IReadOnlyList<Option<int?>> AudioBitrateOptions { get; }
    public IReadOnlyList<Option<int?>> ChannelOptions { get; }
    public IReadOnlyList<Option<int?>> BitDepthOptions { get; }
    [ObservableProperty] public partial IReadOnlyList<Option<int?>> SampleRateOptions { get; set; } = [];
    [ObservableProperty] public partial Option<int?>? SelectedAudioBitrate { get; set; }
    [ObservableProperty] public partial Option<int?>? SelectedSampleRate { get; set; }
    [ObservableProperty] public partial Option<int?>? SelectedChannels { get; set; }
    [ObservableProperty] public partial Option<int?>? SelectedBitDepth { get; set; }

    // ---- Advanced: image
    public IReadOnlyList<Option<string>> BackgroundOptions { get; }
    [ObservableProperty] public partial double MaxWidth { get; set; } = double.NaN;
    [ObservableProperty] public partial double MaxHeight { get; set; } = double.NaN;
    [ObservableProperty] public partial bool UseCustomImageQuality { get; set; }
    [ObservableProperty] public partial double ImageQuality { get; set; } = 85;
    [ObservableProperty] public partial bool WebpLossless { get; set; }
    [ObservableProperty] public partial Option<string>? SelectedBackground { get; set; }

    // ---- Approvals for lossy changes the user must agree to
    [ObservableProperty] public partial bool AllowFlattenTransparency { get; set; }
    [ObservableProperty] public partial bool AllowFirstFrameOnly { get; set; }

    [ObservableProperty] public partial bool ShowVideoOptions { get; set; }
    [ObservableProperty] public partial bool ShowAudioOptions { get; set; }
    [ObservableProperty] public partial bool ShowImageOptions { get; set; }
    [ObservableProperty] public partial bool ShowBitDepth { get; set; }
    [ObservableProperty] public partial bool ShowWebpLossless { get; set; }

    public bool HasCustomSettings => IsPremium && (!double.IsNaN(VideoBitrateKbps) || UseCustomImageQuality || SelectedAudioBitrate?.Value is not null);
    public bool HasGroups => FormatGroups.Count > 0;
    public bool HasNoGroups => FormatGroups.Count == 0;
    public bool HasNotices => Notices.Count > 0 || ShowBackground;
    public bool ShowBackground => AllowFlattenTransparency || Notices.Any(n => n.Notice.Code == NoticeCode.TransparencyRemoved);
    public bool ShowTargetSize => IsCompress && ShowVideoOptions;
    public double AdvancedOpacity => IsPremium ? 1.0 : 0.45;
    public string QualityTitle => IsCompress ? "Compression" : "Quality";

    public string DestinationText => CustomOutputFolder ?? _settings.Current.DefaultOutputDirectory ?? "Same folder as each original";

    partial void OnSelectedPresetChanged(PresetChip? value) => OnOptionsChanged();
    partial void OnSelectedResolutionChanged(Option<int?>? value) => OnOptionsChanged();
    partial void OnSelectedFrameRateChanged(Option<double?>? value) => OnOptionsChanged();
    partial void OnSelectedVideoCodecChanged(Option<VideoCodecChoice>? value) => OnOptionsChanged();
    partial void OnSelectedAudioCodecChanged(Option<AudioCodecChoice>? value) => OnOptionsChanged();
    partial void OnSelectedAudioTracksChanged(Option<AudioTrackMode>? value) => OnOptionsChanged();
    partial void OnVideoBitrateKbpsChanged(double value) => OnOptionsChanged();
    partial void OnTargetSizeMbChanged(double value) => OnOptionsChanged();
    partial void OnKeepSubtitlesChanged(bool value) => OnOptionsChanged();
    partial void OnPreserveMetadataChanged(bool value) => OnOptionsChanged();
    partial void OnSelectedAudioBitrateChanged(Option<int?>? value) => OnOptionsChanged();
    partial void OnSelectedSampleRateChanged(Option<int?>? value) => OnOptionsChanged();
    partial void OnSelectedChannelsChanged(Option<int?>? value) => OnOptionsChanged();
    partial void OnSelectedBitDepthChanged(Option<int?>? value) => OnOptionsChanged();
    partial void OnMaxWidthChanged(double value) => OnOptionsChanged();
    partial void OnMaxHeightChanged(double value) => OnOptionsChanged();
    partial void OnUseCustomImageQualityChanged(bool value) => OnOptionsChanged();
    partial void OnImageQualityChanged(double value) => OnOptionsChanged();
    partial void OnWebpLosslessChanged(bool value) => OnOptionsChanged();
    partial void OnSelectedBackgroundChanged(Option<string>? value) => OnOptionsChanged();
    partial void OnAllowFlattenTransparencyChanged(bool value) => OnOptionsChanged();
    partial void OnAllowFirstFrameOnlyChanged(bool value) => OnOptionsChanged();
    partial void OnCustomOutputFolderChanged(string? value) => OnPropertyChanged(nameof(DestinationText));

    private async Task LoadEncodersAsync()
    {
        try
        {
            var support = await _engine.GetEncoderSupportAsync();
            _ui.TryEnqueue(() => { _encoders = support; OnOptionsChanged(); });
        }
        catch (EngineUnavailableException) { }
    }

    private void LoadRecent()
    {
        if (!IsHome) return;
        Recent.Clear();
        try
        {
            foreach (var e in _history.GetRecent(6).Where(e => e.Status == HistoryStatus.Completed).Take(4)) Recent.Add(e);
        }
        catch (Microsoft.Data.Sqlite.SqliteException e) { AppLog.Error("Couldn't load recent conversions", e); }
        OnPropertyChanged(nameof(ShowRecent));
    }

    // ------------------------------------------------------------------ Format groups

    private IReadOnlyList<OutputFormat> TargetFormatsFor(MediaKind kind) => (Mode, kind) switch
    {
        (WorkspaceMode.Compress, MediaKind.Video) => [FormatCatalog.Get("mp4"), FormatCatalog.Get("webm"), FormatCatalog.Get("mkv")],
        (WorkspaceMode.Compress, MediaKind.Audio) => [FormatCatalog.Get("mp3"), FormatCatalog.Get("m4a"), FormatCatalog.Get("opus"), FormatCatalog.Get("ogg")],
        (WorkspaceMode.Compress, MediaKind.Image) => [FormatCatalog.Get("webp"), FormatCatalog.Get("jpeg"), FormatCatalog.Get("avif"), FormatCatalog.Get("png")],
        _ => FormatCatalog.ForKind(kind),
    };

    /// <summary>Format chosen per media type (from the user's picks or an applied preset), reused when a group reappears.</summary>
    private readonly Dictionary<MediaKind, string> _preferredFormats = [];

    private string DefaultFormatFor(MediaKind kind) =>
        _preferredFormats.TryGetValue(kind, out var preferred) && TargetFormatsFor(kind).Any(f => f.Id == preferred)
            ? preferred
            : BuiltInDefaultFormat(kind);

    private string BuiltInDefaultFormat(MediaKind kind) => (Mode, kind) switch
    {
        (WorkspaceMode.Compress, MediaKind.Video) => "mp4",
        (WorkspaceMode.Compress, MediaKind.Audio) => "mp3",
        (WorkspaceMode.Compress, MediaKind.Image) => "webp",
        (_, MediaKind.Video) => _settings.Current.DefaultVideoFormat,
        (_, MediaKind.Audio) => _settings.Current.DefaultAudioFormat,
        _ => _settings.Current.DefaultImageFormat,
    };

    /// <summary>Which output group a source file belongs to on this page.</summary>
    private MediaKind TargetKindFor(MediaInfo m) => FixedKind ?? m.Kind;

    private void RefreshGroups()
    {
        var kinds = FixedKind is MediaKind k
            ? new List<MediaKind> { k }
            : Files.Select(f => f.Media.Kind).Distinct().OrderBy(x => x).ToList();
        foreach (var g in FormatGroups.Where(g => !kinds.Contains(g.Kind)).ToList()) FormatGroups.Remove(g);
        foreach (var kind in kinds.Where(k => FormatGroups.All(g => g.Kind != k)))
        {
            var group = CreateGroup(kind);
            var index = FormatGroups.TakeWhile(g => g.Kind < kind).Count();
            FormatGroups.Insert(index, group);
        }
        UpdateGroupHeaders();
        OnPropertyChanged(nameof(UseFormatCards));
        OnPropertyChanged(nameof(UseFormatChips));
        OnPropertyChanged(nameof(ShowFormatFilters));
        ShowVideoOptions = FormatGroups.Any(g => g.Kind == MediaKind.Video);
        ShowAudioOptions = FormatGroups.Any(g => g.Kind == MediaKind.Audio);
        ShowImageOptions = FormatGroups.Any(g => g.Kind == MediaKind.Image);
        OnPropertyChanged(nameof(HasGroups));
        OnPropertyChanged(nameof(HasNoGroups));
        OnPropertyChanged(nameof(ShowTargetSize));
        UpdateFormatDependentOptions();
    }

    private void RebuildGroups()
    {
        var selected = FormatGroups.ToDictionary(g => g.Kind, g => g.Selected?.Id);
        FormatGroups.Clear();
        RefreshGroups();
        foreach (var g in FormatGroups)
            if (selected.TryGetValue(g.Kind, out var id) && g.Chips.FirstOrDefault(c => c.Format.Id == id && !c.IsLocked) is { } chip)
                g.SelectedChip = chip;
    }

    /// <summary>"Video · 2 files": how many of the added files each group applies to.</summary>
    private void UpdateGroupHeaders()
    {
        foreach (var g in FormatGroups)
        {
            var n = FixedKind is not null ? Files.Count : Files.Count(f => f.Media.Kind == g.Kind);
            g.Header = n == 0 ? g.ShortTitle : $"{g.ShortTitle} · {(n == 1 ? "1 file" : $"{n} files")}";
            g.UseCards = FormatGroups.Count == 1;
        }
    }

    /// <summary>Display order for audio: the formats people pick most come first.</summary>
    private static readonly string[] AudioOrder = ["mp3", "m4a", "flac", "opus", "wav", "aac", "ogg", "wma"];

    private FormatGroup CreateGroup(MediaKind kind)
    {
        var formats = TargetFormatsFor(kind);
        if (kind == MediaKind.Audio && Mode != WorkspaceMode.Compress)
            formats = formats.OrderBy(f => Array.IndexOf(AudioOrder, f.Id) is var i && i < 0 ? 99 : i).ToList();
        var chips = formats.Select(f => new FormatChip(f, !_entitlements.IsFormatAllowed(f)));
        var title = kind switch { MediaKind.Video => "Video format", MediaKind.Audio => "Audio format", _ => "Image format" };
        return new FormatGroup(this, kind, title, chips, DefaultFormatFor(kind));
    }

    private OutputFormat? SelectedFormat(MediaKind kind) => FormatGroups.FirstOrDefault(g => g.Kind == kind)?.Selected;

    private void UpdateFormatDependentOptions()
    {
        var wasSuspended = _suspendRecompute;
        _suspendRecompute = true;
        try
        {
            if (SelectedFormat(MediaKind.Video) is { } vf)
            {
                var vcodecs = new List<Option<VideoCodecChoice>> { new("Automatic", VideoCodecChoice.Auto) };
                vcodecs.AddRange(ConversionPlanner.VideoCodecsFor(vf.Id).Select(c => new Option<VideoCodecChoice>(ConversionPlanner.CodecDisplay(c), c)));
                var keepV = SelectedVideoCodec?.Value;
                VideoCodecOptions = vcodecs;
                SelectedVideoCodec = vcodecs.FirstOrDefault(o => o.Value == keepV) ?? vcodecs[0];

                var acodecs = new List<Option<AudioCodecChoice>> { new("Automatic", AudioCodecChoice.Auto), new("Keep original if possible", AudioCodecChoice.Copy) };
                acodecs.AddRange(ConversionPlanner.AudioCodecsForVideo(vf.Id).Select(c => new Option<AudioCodecChoice>(ConversionPlanner.AudioDisplay(c), c)));
                var keepA = SelectedAudioCodec?.Value;
                AudioCodecOptions = acodecs;
                SelectedAudioCodec = acodecs.FirstOrDefault(o => o.Value == keepA) ?? acodecs[0];
            }
            if (SelectedFormat(MediaKind.Audio) is { } af)
            {
                var rates = new List<Option<int?>> { new("Original", null) };
                rates.AddRange(ConversionPlanner.SampleRatesFor(af.Id).Select(r => new Option<int?>($"{r / 1000.0:0.###} kHz", r)));
                var keep = SelectedSampleRate?.Value;
                SampleRateOptions = rates;
                SelectedSampleRate = rates.FirstOrDefault(o => o.Value == keep) ?? rates[0];
                ShowBitDepth = af.Id == "wav";
            }
            ShowWebpLossless = SelectedFormat(MediaKind.Image)?.Id == "webp";
        }
        finally
        {
            _suspendRecompute = wasSuspended;
        }
    }

    // ------------------------------------------------------------------ Import

    [RelayCommand]
    private async Task AddFilesAsync()
    {
        try
        {
            var paths = await _pickers.PickFilesAsync(FixedKind, multiple: _entitlements.IsPremium);
            await AddPathsAsync(paths);
        }
        catch (Exception e) when (e is System.Runtime.InteropServices.COMException or UnauthorizedAccessException)
        {
            AppLog.Error("File picker failed", e);
        }
    }

    public async Task AddPathsAsync(IReadOnlyList<string> paths)
    {
        if (paths.Count == 0) return;
        ImportMessage = null;
        ImportMessageOffersPremium = false;
        var problems = new List<string>();

        var candidates = new List<string>();
        foreach (var p in paths)
        {
            if (Directory.Exists(p))
            {
                try
                {
                    candidates.AddRange(Directory.EnumerateFiles(p, "*", new EnumerationOptions { RecurseSubdirectories = false, AttributesToSkip = FileAttributes.Hidden | FileAttributes.System | FileAttributes.ReparsePoint })
                        .Where(SupportedInputs.IsSupportedExtension).Take(500));
                }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException) { problems.Add($"{System.IO.Path.GetFileName(p)}: folder couldn't be read"); }
            }
            else candidates.Add(p);
        }

        var existing = Files.Select(f => f.Path).ToHashSet(StringComparer.OrdinalIgnoreCase);
        candidates = candidates.Where(c => existing.Add(c)).ToList();

        // Keep imports to a size the list and queue handle comfortably.
        const int maxPerImport = 1000;
        if (candidates.Count > maxPerImport)
        {
            problems.Add($"{candidates.Count - maxPerImport} files weren't added. Add up to {maxPerImport} files at a time.");
            candidates = candidates.Take(maxPerImport).ToList();
        }

        var unsupported = candidates.Where(c => !SupportedInputs.IsSupportedExtension(c)).ToList();
        foreach (var u in unsupported) problems.Add($"{System.IO.Path.GetFileName(u)}: not a supported file type");
        candidates = candidates.Except(unsupported).ToList();

        var room = _entitlements.MaxFilesPerConversion - Files.Count;
        if (candidates.Count > room)
        {
            var skipped = candidates.Count - Math.Max(0, room);
            candidates = candidates.Take(Math.Max(0, room)).ToList();
            ImportMessageOffersPremium = true;
            problems.Insert(0, room <= 0
                ? "The free version converts one file at a time. Remove the current file, or get Premium for batch conversion."
                : $"The free version converts one file at a time, so {(skipped == 1 ? "1 file wasn't" : $"{skipped} files weren't")} added. Premium unlocks batch conversion.");
        }

        if (candidates.Count > 0)
        {
            IsImporting = true;
            try
            {
                var results = new (string path, MediaInfo? info, string? error)[candidates.Count];
                await Parallel.ForEachAsync(Enumerable.Range(0, candidates.Count), new ParallelOptions { MaxDegreeOfParallelism = 4 }, async (i, ct) =>
                {
                    try { results[i] = (candidates[i], await _engine.ProbeAsync(candidates[i], ct), null); }
                    catch (MediaProbeException e) { results[i] = (candidates[i], null, e.Error.Message); }
                    catch (EngineUnavailableException e) { results[i] = (candidates[i], null, e.Error.Message); }
                    catch (Exception e) when (e is IOException or UnauthorizedAccessException) { results[i] = (candidates[i], null, "The file couldn't be read."); }
                });

                foreach (var (path, info, error) in results)
                {
                    var name = System.IO.Path.GetFileName(path);
                    if (info is null) { problems.Add($"{name}: {error}"); continue; }
                    var accepted = Mode switch
                    {
                        WorkspaceMode.Video => info.Kind == MediaKind.Video,
                        WorkspaceMode.Audio => info.Kind == MediaKind.Audio || info.Kind == MediaKind.Video && info.AudioStreams.Count > 0,
                        WorkspaceMode.Image => info.Kind == MediaKind.Image,
                        _ => true,
                    };
                    if (!accepted)
                    {
                        problems.Add($"{name}: {(Mode == WorkspaceMode.Audio ? "has no audio" : $"is {(info.Kind == MediaKind.Image ? "an image" : info.Kind == MediaKind.Audio ? "an audio file" : "a video")}. Use Convert or the {info.Kind} page")}");
                        continue;
                    }
                    var vm = new StagedFileViewModel(info, this);
                    Files.Add(vm);
                    _ = LoadThumbnailAsync(vm);
                }
            }
            finally
            {
                IsImporting = false;
            }
        }

        if (problems.Count > 0)
            ImportMessage = problems.Count == 1 ? problems[0] : $"{problems.Count} items weren't added:\n• " + string.Join("\n• ", problems.Take(8)) + (problems.Count > 8 ? "\n…" : "");
    }

    private async Task LoadThumbnailAsync(StagedFileViewModel vm)
    {
        var bmp = await _thumbnails.GetAsync(vm.Media);
        if (bmp is not null) vm.Thumbnail = bmp;
    }

    public void RemoveFile(StagedFileViewModel file) => Files.Remove(file);

    [RelayCommand]
    private void ClearFiles()
    {
        Files.Clear();
        ImportMessage = null;
        AllowFlattenTransparency = false;
        AllowFirstFrameOnly = false;
    }

    [RelayCommand]
    private void DismissImportMessage() => ImportMessage = null;

    // ------------------------------------------------------------------ Destination

    [RelayCommand]
    private async Task ChooseFolderAsync()
    {
        var folder = await _pickers.PickFolderAsync();
        if (folder is not null) CustomOutputFolder = folder;
    }

    [RelayCommand]
    private void UseSourceFolder() => CustomOutputFolder = null;

    // ------------------------------------------------------------------ Requests and preview

    private ConversionRequest? BuildRequest(StagedFileViewModel file)
    {
        var format = SelectedFormat(TargetKindFor(file.Media));
        if (format is null) return null;
        var custom = !double.IsNaN(VideoBitrateKbps) && VideoBitrateKbps > 0 || UseCustomImageQuality
                     || SelectedAudioBitrate?.Value is not null;
        var preset = custom && IsPremium ? QualityPreset.Custom : SelectedPreset?.Preset ?? QualityPreset.Balanced;
        var premium = IsPremium;

        return new ConversionRequest
        {
            Source = file.Media,
            FormatId = format.Id,
            Preset = preset,
            OutputDirectory = CustomOutputFolder ?? _settings.Current.DefaultOutputDirectory,
            AllowHardwareAcceleration = _settings.Current.HardwareAcceleration == HardwareAccelerationMode.Auto && _entitlements.IsAllowed(Feature.HardwareAcceleration),
            IsCompression = Mode == WorkspaceMode.Compress,
            Video = !premium ? new VideoOptions() : new VideoOptions
            {
                MaxHeight = SelectedResolution?.Value,
                MaxFrameRate = SelectedFrameRate?.Value,
                Codec = SelectedVideoCodec?.Value ?? VideoCodecChoice.Auto,
                AudioCodec = SelectedAudioCodec?.Value ?? AudioCodecChoice.Auto,
                AudioTracks = SelectedAudioTracks?.Value ?? AudioTrackMode.First,
                AudioBitrateKbps = SelectedAudioBitrate?.Value,
                VideoBitrateKbps = double.IsNaN(VideoBitrateKbps) || VideoBitrateKbps <= 0 ? null : (int)VideoBitrateKbps,
                Subtitles = KeepSubtitles ? SubtitleMode.Keep : SubtitleMode.Remove,
                PreserveMetadata = PreserveMetadata,
                TargetSizeBytes = Mode == WorkspaceMode.Compress && !double.IsNaN(TargetSizeMb) && TargetSizeMb > 0 ? (long)(TargetSizeMb * 1024 * 1024) : null,
            },
            Audio = !premium ? new AudioOptions() : new AudioOptions
            {
                BitrateKbps = SelectedAudioBitrate?.Value,
                SampleRate = SelectedSampleRate?.Value,
                Channels = SelectedChannels?.Value,
                BitDepth = ShowBitDepth ? SelectedBitDepth?.Value : null,
                PreserveMetadata = PreserveMetadata,
            },
            Image = new ImageOptions
            {
                MaxWidth = premium && !double.IsNaN(MaxWidth) && MaxWidth > 0 ? (int)MaxWidth : null,
                MaxHeight = premium && !double.IsNaN(MaxHeight) && MaxHeight > 0 ? (int)MaxHeight : null,
                Quality = premium && UseCustomImageQuality ? (int)ImageQuality : null,
                Lossless = premium && WebpLossless && format.Id == "webp",
                AllowFlattenTransparency = AllowFlattenTransparency,
                BackgroundColor = SelectedBackground?.Value ?? "#FFFFFF",
                AllowFirstFrameOnly = AllowFirstFrameOnly,
            },
        };
    }

    public void OnOptionsChanged()
    {
        if (_suspendRecompute) return;
        foreach (var g in FormatGroups)
            if (g.Selected is { } chosen) _preferredFormats[g.Kind] = chosen.Id;
        UpdateFormatDependentOptions();
        Recompute();
    }

    private void Recompute()
    {
        Notices.Clear();
        BlockingNotices.Clear();
        long originalTotal = 0, low = 0, high = 0;
        var estimatesComplete = Files.Count > 0;
        var blocked = false;
        var problems = 0;
        var blockedFiles = 0;
        // Grouped by type and title: e.g. "Video will be re-encoded" and "MP3 is a lossy format" are counted separately.
        var notices = new Dictionary<(NoticeCode, string), (PlanNotice notice, int count)>();
        var planner = _encoders is null ? null : new ConversionPlanner(_encoders);

        foreach (var file in Files)
        {
            originalTotal += file.Media.FileSize;
            var request = BuildRequest(file);
            file.TargetText = request is null ? "" : "→ " + request.Format.DisplayName;
            if (request is null || planner is null) { estimatesComplete = false; continue; }
            try
            {
                var plan = planner.Preview(request);
                file.ProblemText = null;
                file.WarningText = plan.Notices.FirstOrDefault(n => n.RequiresConfirmation) is { } needs ? "Needs your decision: " + needs.Title : null;
                foreach (var n in plan.Notices)
                    notices[(n.Code, n.Title)] = notices.TryGetValue((n.Code, n.Title), out var existing) ? (existing.notice, existing.count + 1) : (n, 1);
                blocked |= plan.IsBlocked;
                if (plan.IsBlocked) blockedFiles++;
                if (plan.Estimate is { } e)
                {
                    low += e.LowBytes;
                    high += e.HighBytes;
                    file.EstimateText = "≈ " + Format.Estimate(e);
                }
                else
                {
                    estimatesComplete = false;
                    file.EstimateText = null;
                }
            }
            catch (PlanException e)
            {
                file.ProblemText = e.Message;
                file.WarningText = null;
                file.EstimateText = null;
                problems++;
                estimatesComplete = false;
            }
        }

        foreach (var (notice, count) in notices.Values.OrderByDescending(n => n.notice.RequiresConfirmation).ThenByDescending(n => n.notice.Severity))
        {
            if (notice.Code == NoticeCode.QualityLoss && notices.Count > 2) continue; // keep the list focused
            (notice.RequiresConfirmation ? BlockingNotices : Notices).Add(new NoticeViewModel
            {
                Notice = notice,
                FileCount = Files.Count > 1 ? count : 1,
                ActionText = notice.Code switch
                {
                    NoticeCode.TransparencyRemoved when notice.RequiresConfirmation => "Fill with background",
                    NoticeCode.AnimationReduced when notice.RequiresConfirmation => "Keep first frame only",
                    _ => null,
                },
                Action = notice.Code switch
                {
                    NoticeCode.TransparencyRemoved when notice.RequiresConfirmation => () => AllowFlattenTransparency = true,
                    NoticeCode.AnimationReduced when notice.RequiresConfirmation => () => AllowFirstFrameOnly = true,
                    _ => null,
                },
            });
        }

        OriginalSizeText = Format.Size(originalTotal);
        if (Files.Count > 0 && estimatesComplete && high > 0)
        {
            EstimateText = "≈ " + Format.Estimate(new SizeEstimate(low, high, ""));
            EstimateBasis = "Estimated. The final size depends on the content.";
            var mid = (low + high) / 2.0;
            SavingFraction = originalTotal > 0 ? Math.Clamp(mid / originalTotal, 0, 1.5) : 0;
            // Bar scaled to the larger of before and after: solid up to the low estimate, hatched to the high one.
            var scale = (double)Math.Max(originalTotal, high);
            BarSolid = new(low / scale, Microsoft.UI.Xaml.GridUnitType.Star);
            BarRange = new(Math.Max(high - low, 0) / scale, Microsoft.UI.Xaml.GridUnitType.Star);
            BarRest = new(Math.Max(scale - high, 0) / scale, Microsoft.UI.Xaml.GridUnitType.Star);
            HasEstimate = true;
            SavingText = originalTotal > 0
                ? mid < originalTotal ? $"About {(1 - mid / originalTotal) * 100:0}% smaller" : mid > originalTotal * 1.05 ? $"About {(mid / originalTotal - 1) * 100:0}% larger" : "About the same size"
                : null;
        }
        else
        {
            EstimateText = Files.Count > 0 ? "Shown after converting" : null;
            EstimateBasis = Files.Count > 0 ? "This format's size depends on the content, so it can't be predicted reliably." : null;
            SavingText = null;
            SavingFraction = 0;
            BarSolid = new(0, Microsoft.UI.Xaml.GridUnitType.Star);
            BarRange = new(0, Microsoft.UI.Xaml.GridUnitType.Star);
            BarRest = new(1, Microsoft.UI.Xaml.GridUnitType.Star);
            HasEstimate = false;
        }

        var decisions = BlockingNotices.Count;
        DecisionHeader = decisions == 1 ? "1 DECISION BEFORE CONVERTING" : $"{decisions} DECISIONS BEFORE CONVERTING";
        ConvertCaption = decisions > 0
            ? (decisions == 1 ? "Answer the decision above to continue" : "Answer the decisions above to continue") + " · Ctrl+Enter"
            : Files.Count == 0
                ? (_entitlements.MaxFilesPerConversion == 1 ? "Add a file to start · Free converts one file at a time" : "Add files to start")
                : "Ctrl+Enter";

        var settingsSummary = Files.Count == 1 && planner is not null && BuildRequest(Files[0]) is { } r1 ? TrySummary(planner, r1) : null;
        SummaryText = settingsSummary;
        // Wait until the engine's encoders are known, so every warning that needs approval has been shown.
        CanConvert = planner is not null && Files.Count > 0 && !blocked && problems < Files.Count && !IsImporting;
        ConvertButtonText = Files.Count > 0 && planner is null ? "Preparing media engine…" : Files.Count switch
        {
            0 => Mode == WorkspaceMode.Compress ? "Compress" : "Convert",
            1 => Mode == WorkspaceMode.Compress ? "Compress" : "Convert",
            _ => (Mode == WorkspaceMode.Compress ? "Compress " : "Convert ") + $"{Files.Count - problems} files",
        };
        OnPropertyChanged(nameof(HasCustomSettings));
        OnPropertyChanged(nameof(HasNotices));
        OnPropertyChanged(nameof(HasBlockingNotices));
        OnPropertyChanged(nameof(ShowBackground));
    }

    private static string? TrySummary(ConversionPlanner planner, ConversionRequest r)
    {
        try { return planner.Preview(r).SettingsSummary; } catch (PlanException) { return null; }
    }

    partial void OnIsImportingChanged(bool value) => Recompute();

    // ------------------------------------------------------------------ Convert

    [RelayCommand]
    private async Task ConvertAsync()
    {
        if (!CanConvert) return;
        var requests = new List<ConversionRequest>();
        foreach (var f in Files.Where(f => f.ProblemText is null))
            if (BuildRequest(f) is { } r) requests.Add(r);
        if (requests.Count == 0) return;

        if (requests.Count > _entitlements.MaxFilesPerConversion)
        {
            PromptPremium("Converting several files at once is part of Premium.");
            return;
        }
        foreach (var r in requests)
        {
            if (_entitlements.CheckRequest(r) is string reason)
            {
                PromptPremium(reason);
                return;
            }
        }

        // Validate the destination once up front.
        var folder = CustomOutputFolder ?? _settings.Current.DefaultOutputDirectory;
        if (folder is not null)
        {
            try { OutputPathResolver.ValidateDirectory(folder); }
            catch (OutputPathException e)
            {
                await _dialogs.ShowErrorAsync(new ConversionError(ErrorCategory.OutputInvalid, "Destination unavailable", e.Message));
                return;
            }
        }

        // Never overwrite silently: ask if any output name already exists.
        var clashes = requests.Where(r =>
        {
            var dir = r.OutputDirectory ?? System.IO.Path.GetDirectoryName(r.Source.FilePath)!;
            var candidate = System.IO.Path.Combine(dir, FileNames.SanitizeBaseName(System.IO.Path.GetFileNameWithoutExtension(r.Source.FilePath)) + r.Format.Extension);
            return File.Exists(candidate) && !string.Equals(candidate, r.Source.FilePath, StringComparison.OrdinalIgnoreCase);
        }).ToList();

        if (clashes.Count > 0)
        {
            var names = string.Join("\n", clashes.Take(5).Select(r => "• " + System.IO.Path.GetFileNameWithoutExtension(r.Source.FilePath) + r.Format.Extension));
            var choice = await _dialogs.ShowAsync(
                clashes.Count == 1 ? "A file with this name already exists" : $"{clashes.Count} files already exist",
                $"{names}{(clashes.Count > 5 ? "\n…" : "")}\n\nKeep both adds a number to the new file's name. Replace overwrites the existing file once the conversion succeeds.",
                "Keep both", "Replace", "Cancel");
            if (choice == ContentDialogResult.None) return;
            if (choice == ContentDialogResult.Secondary)
                requests = requests.Select(r => clashes.Contains(r) ? r with { Collision = CollisionPolicy.OverwriteApproved } : r).ToList();
        }

        foreach (var r in requests) _queue.Enqueue(r);
        AppLog.Info($"Queued {requests.Count} conversion(s) from {Mode}.");
        ClearFiles();
        _navigation.Navigate("queue");
    }

    // ------------------------------------------------------------------ Premium and recent

    // ------------------------------------------------------------------ Saved presets (Premium)

    public ObservableCollection<SavedPreset> SavedPresets { get; } = [];

    public bool PresetsAllowed => _entitlements.IsAllowed(Feature.SavedPresets);
    public bool PresetsLocked => !PresetsAllowed;

    [ObservableProperty] public partial string? PresetStatus { get; set; }

    private void LoadSavedPresets()
    {
        SavedPresets.Clear();
        foreach (var p in _presetStore.All) SavedPresets.Add(p);
    }

    /// <summary>Records every output setting currently chosen on this page.</summary>
    private SavedPreset CaptureSettings(string name)
    {
        string? FormatOf(MediaKind kind) => SelectedFormat(kind)?.Id ?? (_preferredFormats.TryGetValue(kind, out var id) ? id : null);
        return new SavedPreset
        {
            Name = name,
            VideoFormat = FormatOf(MediaKind.Video),
            AudioFormat = FormatOf(MediaKind.Audio),
            ImageFormat = FormatOf(MediaKind.Image),
            Quality = SelectedPreset?.Preset ?? QualityPreset.Balanced,
            MaxHeight = SelectedResolution?.Value,
            MaxFrameRate = SelectedFrameRate?.Value,
            VideoCodec = SelectedVideoCodec?.Value ?? VideoCodecChoice.Auto,
            VideoAudioCodec = SelectedAudioCodec?.Value ?? AudioCodecChoice.Auto,
            AudioTracks = SelectedAudioTracks?.Value ?? AudioTrackMode.First,
            VideoBitrateKbps = double.IsNaN(VideoBitrateKbps) || VideoBitrateKbps <= 0 ? null : (int)VideoBitrateKbps,
            KeepSubtitles = KeepSubtitles,
            TargetSizeMb = double.IsNaN(TargetSizeMb) || TargetSizeMb <= 0 ? null : TargetSizeMb,
            AudioBitrateKbps = SelectedAudioBitrate?.Value,
            SampleRate = SelectedSampleRate?.Value,
            Channels = SelectedChannels?.Value,
            BitDepth = SelectedBitDepth?.Value,
            ImageMaxWidth = double.IsNaN(MaxWidth) || MaxWidth <= 0 ? null : (int)MaxWidth,
            ImageMaxHeight = double.IsNaN(MaxHeight) || MaxHeight <= 0 ? null : (int)MaxHeight,
            ImageQuality = UseCustomImageQuality ? (int)ImageQuality : null,
            WebpLossless = WebpLossless,
            BackgroundColor = SelectedBackground?.Value ?? "#FFFFFF",
            PreserveMetadata = PreserveMetadata,
            OutputFolder = CustomOutputFolder,
        };
    }

    [RelayCommand]
    private async Task SavePresetAsync()
    {
        if (!PresetsAllowed)
        {
            PromptPremium("Saved presets are part of Premium.");
            return;
        }
        var name = await _dialogs.PromptTextAsync("Save preset",
            "Save the current format, quality and advanced settings so you can use them again with one click.",
            "Preset name", SavedPreset.MaxNameLength, "Save");
        name = SavedPreset.CleanName(name);
        if (name.Length == 0) return;
        if (_presetStore.FindByName(name) is not null
            && !await _dialogs.ConfirmAsync("Replace preset?", $"A preset called “{name}” already exists. Replace it with the current settings?", "Replace"))
            return;
        try
        {
            _presetStore.Save(CaptureSettings(name));
            PresetStatus = $"Saved “{name}”.";
        }
        catch (Exception e) when (e is InvalidOperationException or ArgumentException or IOException or UnauthorizedAccessException)
        {
            await _dialogs.ShowErrorAsync(new ConversionError(ErrorCategory.Unknown, "Couldn't save the preset", e.Message));
        }
    }

    public async Task DeletePresetAsync(SavedPreset preset)
    {
        if (!await _dialogs.ConfirmAsync("Delete preset?", $"Delete “{preset.Name}”? Your files aren't affected.", "Delete", destructive: true)) return;
        _presetStore.Delete(preset.Id);
        PresetStatus = $"Deleted “{preset.Name}”.";
    }

    /// <summary>Applies a saved preset to this page's settings. Formats a page doesn't offer are ignored.</summary>
    public void ApplyPreset(SavedPreset p)
    {
        if (!PresetsAllowed)
        {
            PromptPremium("Saved presets are part of Premium.");
            return;
        }
        static Option<T>? Pick<T>(IReadOnlyList<Option<T>> list, T value) =>
            list.FirstOrDefault(o => EqualityComparer<T>.Default.Equals(o.Value, value)) ?? list.FirstOrDefault();

        string? note = null;
        _suspendRecompute = true;
        try
        {
            foreach (var (kind, id) in new[] { (MediaKind.Video, p.VideoFormat), (MediaKind.Audio, p.AudioFormat), (MediaKind.Image, p.ImageFormat) })
            {
                if (id is null || !TargetFormatsFor(kind).Any(f => f.Id == id)) continue;
                _preferredFormats[kind] = id;
                if (FormatGroups.FirstOrDefault(g => g.Kind == kind) is { } group
                    && group.Chips.FirstOrDefault(c => c.Format.Id == id && !c.IsLocked) is { } chip)
                    group.SelectedChip = chip;
            }
            UpdateFormatDependentOptions();

            SelectedPreset = Presets.FirstOrDefault(x => x.Preset == p.Quality) ?? SelectedPreset;
            SelectedResolution = Pick(ResolutionOptions, p.MaxHeight);
            SelectedFrameRate = Pick(FrameRateOptions, p.MaxFrameRate);
            SelectedVideoCodec = Pick(VideoCodecOptions, p.VideoCodec);
            SelectedAudioCodec = Pick(AudioCodecOptions, p.VideoAudioCodec);
            SelectedAudioTracks = Pick(AudioTrackOptions, p.AudioTracks);
            VideoBitrateKbps = p.VideoBitrateKbps ?? double.NaN;
            KeepSubtitles = p.KeepSubtitles;
            TargetSizeMb = p.TargetSizeMb ?? double.NaN;
            SelectedAudioBitrate = Pick(AudioBitrateOptions, p.AudioBitrateKbps);
            SelectedSampleRate = Pick(SampleRateOptions, p.SampleRate);
            SelectedChannels = Pick(ChannelOptions, p.Channels);
            SelectedBitDepth = Pick(BitDepthOptions, p.BitDepth);
            MaxWidth = p.ImageMaxWidth ?? double.NaN;
            MaxHeight = p.ImageMaxHeight ?? double.NaN;
            UseCustomImageQuality = p.ImageQuality is not null;
            if (p.ImageQuality is int q) ImageQuality = q;
            WebpLossless = p.WebpLossless;
            SelectedBackground = Pick(BackgroundOptions, p.BackgroundColor);
            PreserveMetadata = p.PreserveMetadata;

            if (p.OutputFolder is null) CustomOutputFolder = null;
            else if (Directory.Exists(p.OutputFolder)) CustomOutputFolder = p.OutputFolder;
            else note = " Its save folder no longer exists, so the current destination was kept.";
        }
        finally
        {
            _suspendRecompute = false;
        }
        OnOptionsChanged();
        PresetStatus = $"Applied “{p.Name}”.{note}";
    }

    public void PromptPremium(string reason)
    {
        ImportMessage = reason + " Premium is a one-time purchase.";
        ImportMessageOffersPremium = true;
    }

    [RelayCommand]
    private void ShowPremium() => _navigation.Navigate("premium");

    [RelayCommand]
    private void OpenRecent(HistoryEntry? entry) => _shell.OpenFile(entry?.OutputPath);

    [RelayCommand]
    private void RevealRecent(HistoryEntry? entry) => _shell.RevealInExplorer(entry?.OutputPath);

    [RelayCommand]
    private void ShowHistory() => _navigation.Navigate("history");
}

public sealed class WorkspaceRegistry(IServiceProvider services)
{
    private readonly Dictionary<WorkspaceMode, ConvertViewModel> _map = [];

    public ConvertViewModel Get(WorkspaceMode mode)
    {
        if (!_map.TryGetValue(mode, out var vm))
        {
            vm = new ConvertViewModel(mode, services, DispatcherQueue.GetForCurrentThread());
            _map[mode] = vm;
        }
        return vm;
    }
}
