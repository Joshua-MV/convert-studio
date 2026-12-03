namespace ConvertStudio.Core.Media;

public enum MediaKind
{
    Unknown,
    Video,
    Audio,
    Image,
}

/// <summary>Metadata about a source file, produced by ffprobe. Never contains file contents.</summary>
public sealed record MediaInfo
{
    public required string FilePath { get; init; }
    public required long FileSize { get; init; }
    public required MediaKind Kind { get; init; }
    public string ContainerName { get; init; } = "";
    public string ContainerLongName { get; init; } = "";
    public TimeSpan? Duration { get; init; }
    public long? BitRate { get; init; }
    public IReadOnlyList<VideoStreamInfo> VideoStreams { get; init; } = [];
    public IReadOnlyList<AudioStreamInfo> AudioStreams { get; init; } = [];
    public IReadOnlyList<SubtitleStreamInfo> SubtitleStreams { get; init; } = [];
    public bool HasChapters { get; init; }
    public bool HasGlobalTags { get; init; }

    /// <summary>Number of frames for image sources (1 for still images). Null if unknown.</summary>
    public int? ImageFrameCount { get; init; }

    public string FileName => Path.GetFileName(FilePath);

    /// <summary>The main picture stream (excludes embedded cover art).</summary>
    public VideoStreamInfo? PrimaryVideo => VideoStreams.FirstOrDefault(v => !v.IsAttachedPicture);

    public VideoStreamInfo? CoverArt => VideoStreams.FirstOrDefault(v => v.IsAttachedPicture);

    public AudioStreamInfo? PrimaryAudio => AudioStreams.FirstOrDefault();

    public bool IsAnimated => Kind == MediaKind.Image && ImageFrameCount is > 1;

    public bool HasAlpha => PrimaryVideo?.HasAlpha == true;
}

public sealed record VideoStreamInfo
{
    public int Index { get; init; }
    public string Codec { get; init; } = "";
    public string CodecLongName { get; init; } = "";
    public int Width { get; init; }
    public int Height { get; init; }
    public double? FrameRate { get; init; }
    public string PixelFormat { get; init; } = "";
    public int Rotation { get; init; }
    public long? BitRate { get; init; }
    public bool IsAttachedPicture { get; init; }
    public string ColorTransfer { get; init; } = "";
    public string ColorPrimaries { get; init; } = "";
    public int? BitsPerRawSample { get; init; }

    /// <summary>Set when transparency was determined directly from the file (e.g. GIF flags), overriding the pixel format.</summary>
    public bool? KnownTransparency { get; init; }

    public bool HasAlpha => KnownTransparency ?? PixelFormats.HasAlpha(PixelFormat);

    public bool IsHdr => ColorTransfer is "smpte2084" or "arib-std-b67";

    /// <summary>Width as displayed, after applying rotation metadata.</summary>
    public int DisplayWidth => Math.Abs(Rotation) % 180 == 90 ? Height : Width;

    public int DisplayHeight => Math.Abs(Rotation) % 180 == 90 ? Width : Height;
}

public sealed record AudioStreamInfo
{
    public int Index { get; init; }
    public string Codec { get; init; } = "";
    public string CodecLongName { get; init; } = "";
    public int SampleRate { get; init; }
    public int Channels { get; init; }
    public string ChannelLayout { get; init; } = "";
    public long? BitRate { get; init; }
    public string SampleFormat { get; init; } = "";
    public int? BitsPerRawSample { get; init; }
    public string? Language { get; init; }
    public string? Title { get; init; }

    public bool IsLossless => Codecs.LosslessAudio.Contains(Codec);

    public string DisplayName
    {
        get
        {
            var parts = new List<string>();
            if (!string.IsNullOrWhiteSpace(Title)) parts.Add(Title!);
            if (!string.IsNullOrWhiteSpace(Language) && Language != "und") parts.Add(Language!.ToUpperInvariant());
            parts.Add(Codecs.FriendlyAudioName(Codec));
            parts.Add(Channels switch { 1 => "Mono", 2 => "Stereo", 6 => "5.1", 8 => "7.1", _ => $"{Channels} ch" });
            return string.Join(" · ", parts);
        }
    }
}

public sealed record SubtitleStreamInfo
{
    public int Index { get; init; }
    public string Codec { get; init; } = "";
    public string? Language { get; init; }
    public string? Title { get; init; }

    /// <summary>Text-based subtitles can be converted between container formats; bitmap ones cannot.</summary>
    public bool IsTextBased => Codecs.TextSubtitles.Contains(Codec);
}

public static class PixelFormats
{
    public static bool HasAlpha(string pixelFormat)
    {
        if (string.IsNullOrEmpty(pixelFormat)) return false;
        // ffmpeg names alpha formats with an 'a' component: rgba, bgra, argb, abgr, ya8, ya16, yuva420p, gbrap, rgba64...
        return pixelFormat.StartsWith("yuva", StringComparison.Ordinal)
            || pixelFormat.StartsWith("gbrap", StringComparison.Ordinal)
            || pixelFormat.StartsWith("ya", StringComparison.Ordinal)
            || pixelFormat.Contains("rgba", StringComparison.Ordinal)
            || pixelFormat.Contains("bgra", StringComparison.Ordinal)
            || pixelFormat.Contains("argb", StringComparison.Ordinal)
            || pixelFormat.Contains("abgr", StringComparison.Ordinal);
    }
}

public static class Codecs
{
    public static readonly IReadOnlySet<string> LosslessAudio = new HashSet<string>(StringComparer.Ordinal)
    {
        "flac", "alac", "wavpack", "tta", "ape", "mlp", "truehd",
        "pcm_s16le", "pcm_s16be", "pcm_s24le", "pcm_s24be", "pcm_s32le", "pcm_s32be",
        "pcm_f32le", "pcm_f32be", "pcm_f64le", "pcm_u8", "pcm_s8",
    };

    public static readonly IReadOnlySet<string> TextSubtitles = new HashSet<string>(StringComparer.Ordinal)
    {
        "subrip", "srt", "ass", "ssa", "mov_text", "webvtt", "text",
    };

    public static string FriendlyAudioName(string codec) => codec switch
    {
        "aac" => "AAC",
        "mp3" => "MP3",
        "opus" => "Opus",
        "vorbis" => "Vorbis",
        "flac" => "FLAC",
        "alac" => "ALAC",
        "ac3" => "Dolby Digital",
        "eac3" => "Dolby Digital Plus",
        "dts" => "DTS",
        "truehd" => "Dolby TrueHD",
        "wmav1" or "wmav2" => "WMA",
        "wmapro" => "WMA Pro",
        "mp2" => "MP2",
        _ when codec.StartsWith("pcm_", StringComparison.Ordinal) => "PCM",
        _ => codec.ToUpperInvariant(),
    };

    public static string FriendlyVideoName(string codec) => codec switch
    {
        "h264" => "H.264",
        "hevc" => "HEVC (H.265)",
        "av1" => "AV1",
        "vp9" => "VP9",
        "vp8" => "VP8",
        "mpeg4" => "MPEG-4",
        "mpeg2video" => "MPEG-2",
        "mpeg1video" => "MPEG-1",
        "wmv1" or "wmv2" or "wmv3" => "Windows Media Video",
        "vc1" => "VC-1",
        "prores" => "ProRes",
        "mjpeg" => "JPEG",
        "png" => "PNG",
        "webp" => "WebP",
        "gif" => "GIF",
        "bmp" => "BMP",
        "tiff" => "TIFF",
        _ => codec.ToUpperInvariant(),
    };
}
