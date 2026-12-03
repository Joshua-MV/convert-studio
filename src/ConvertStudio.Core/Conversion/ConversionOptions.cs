using ConvertStudio.Core.Media;

namespace ConvertStudio.Core.Conversion;

/// <summary>User-facing quality choices. Technical settings are derived from these.</summary>
public enum QualityPreset
{
    /// <summary>Keep streams untouched when the container allows it; otherwise encode at High quality.</summary>
    Original,
    High,
    Balanced,
    Small,
    Custom,
}

public enum VideoCodecChoice { Auto, H264, Hevc, Av1, Vp9, Vp8, Mpeg4, Wmv, Mpeg2 }

public enum AudioCodecChoice { Auto, Aac, Mp3, Opus, Vorbis, Flac, Wma, Mp2, Copy }

public enum AudioTrackMode { First, All, None, Specific }

public enum SubtitleMode { Keep, Remove }

public enum CollisionPolicy
{
    /// <summary>Add " (1)", " (2)"… to the name. The default; never overwrites.</summary>
    AutoRename,

    /// <summary>Replace an existing file. Only set after the user has explicitly approved overwriting.</summary>
    OverwriteApproved,
}

public sealed record VideoOptions
{
    public VideoCodecChoice Codec { get; init; } = VideoCodecChoice.Auto;

    /// <summary>Maximum output height in pixels (e.g. 1080). Null keeps the original. Never upscales.</summary>
    public int? MaxHeight { get; init; }

    /// <summary>Maximum frame rate. Null keeps the original. Never increases the frame rate.</summary>
    public double? MaxFrameRate { get; init; }

    /// <summary>Custom video bitrate (Custom preset only).</summary>
    public int? VideoBitrateKbps { get; init; }

    public AudioCodecChoice AudioCodec { get; init; } = AudioCodecChoice.Auto;
    public int? AudioBitrateKbps { get; init; }
    public AudioTrackMode AudioTracks { get; init; } = AudioTrackMode.First;
    public int? AudioStreamIndex { get; init; }
    public SubtitleMode Subtitles { get; init; } = SubtitleMode.Keep;
    public bool PreserveMetadata { get; init; } = true;

    /// <summary>Compression Studio: aim for this total output size. Uses bitrate control.</summary>
    public long? TargetSizeBytes { get; init; }

    /// <summary>
    /// Correction applied to the target-size bitrate (0.3–1.0). Set by the queue when a first attempt overshot
    /// the target, so the second attempt lands closer. Not a user setting.
    /// </summary>
    public double TargetBitrateScale { get; init; } = 1.0;
}

public sealed record AudioOptions
{
    public int? BitrateKbps { get; init; }
    public int? SampleRate { get; init; }
    public int? Channels { get; init; }

    /// <summary>WAV bit depth (16 or 24). Null picks a depth that does not lose precision.</summary>
    public int? BitDepth { get; init; }

    public bool PreserveMetadata { get; init; } = true;
    public int? AudioStreamIndex { get; init; }
}

public sealed record ImageOptions
{
    /// <summary>1–100. Used by the Custom preset for lossy formats.</summary>
    public int? Quality { get; init; }

    public int? MaxWidth { get; init; }
    public int? MaxHeight { get; init; }

    /// <summary>WebP lossless mode.</summary>
    public bool Lossless { get; init; }

    /// <summary>The user approved flattening transparency onto <see cref="BackgroundColor"/>.</summary>
    public bool AllowFlattenTransparency { get; init; }

    /// <summary>Background colour used when transparency must be removed, as #RRGGBB.</summary>
    public string BackgroundColor { get; init; } = "#FFFFFF";

    /// <summary>The user approved keeping only the first frame of an animation.</summary>
    public bool AllowFirstFrameOnly { get; init; }
}

public sealed record ConversionRequest
{
    public Guid Id { get; init; } = Guid.NewGuid();
    public required MediaInfo Source { get; init; }
    public required string FormatId { get; init; }
    public QualityPreset Preset { get; init; } = QualityPreset.Balanced;
    public VideoOptions Video { get; init; } = new();
    public AudioOptions Audio { get; init; } = new();
    public ImageOptions Image { get; init; } = new();

    /// <summary>Destination folder. Null writes next to the source file.</summary>
    public string? OutputDirectory { get; init; }

    /// <summary>Optional base name without extension. Defaults to the source name.</summary>
    public string? OutputBaseName { get; init; }

    public CollisionPolicy Collision { get; init; } = CollisionPolicy.AutoRename;
    public bool AllowHardwareAcceleration { get; init; } = true;

    /// <summary>Set when this request comes from Compression Studio, so results show size savings.</summary>
    public bool IsCompression { get; init; }

    public OutputFormat Format => FormatCatalog.Get(FormatId);
}
