namespace ConvertStudio.Core.Media;

/// <summary>An output format the application can produce.</summary>
public sealed record OutputFormat(
    string Id,
    string DisplayName,
    MediaKind Kind,
    string Extension,
    string Muxer,
    string Description,
    bool IsLossless = false,
    bool SupportsAlpha = false,
    bool SupportsAnimation = false,
    bool SupportsSubtitles = false,
    bool SupportsCoverArt = false)
{
    public override string ToString() => DisplayName;
}

public static class FormatCatalog
{
    public static readonly IReadOnlyList<OutputFormat> Video =
    [
        new("mp4", "MP4", MediaKind.Video, ".mp4", "mp4", "Plays almost everywhere. The best default.", SupportsSubtitles: true),
        new("mkv", "MKV", MediaKind.Video, ".mkv", "matroska", "Flexible container. Keeps every track and subtitle.", SupportsSubtitles: true),
        new("mov", "MOV", MediaKind.Video, ".mov", "mov", "QuickTime format for Apple devices and editors.", SupportsSubtitles: true),
        new("webm", "WebM", MediaKind.Video, ".webm", "webm", "Open format for the web.", SupportsSubtitles: true),
        new("avi", "AVI", MediaKind.Video, ".avi", "avi", "Legacy format for older players."),
        new("wmv", "WMV", MediaKind.Video, ".wmv", "asf", "Windows Media for older Windows software."),
        new("mpeg", "MPEG", MediaKind.Video, ".mpg", "mpeg", "MPEG-2 for DVD-era players and devices."),
    ];

    public static readonly IReadOnlyList<OutputFormat> Audio =
    [
        new("mp3", "MP3", MediaKind.Audio, ".mp3", "mp3", "Universally compatible.", SupportsCoverArt: true),
        new("m4a", "M4A", MediaKind.Audio, ".m4a", "ipod", "AAC audio for Apple devices and modern players.", SupportsCoverArt: true),
        new("aac", "AAC", MediaKind.Audio, ".aac", "adts", "Raw AAC stream."),
        new("flac", "FLAC", MediaKind.Audio, ".flac", "flac", "Lossless and compressed. Ideal for archiving.", IsLossless: true, SupportsCoverArt: true),
        new("wav", "WAV", MediaKind.Audio, ".wav", "wav", "Uncompressed. Large files, maximum compatibility.", IsLossless: true),
        new("ogg", "OGG", MediaKind.Audio, ".ogg", "ogg", "Ogg Vorbis, an open format."),
        new("opus", "Opus", MediaKind.Audio, ".opus", "opus", "Excellent quality at small sizes."),
        new("wma", "WMA", MediaKind.Audio, ".wma", "asf", "Windows Media Audio for legacy devices."),
    ];

    public static readonly IReadOnlyList<OutputFormat> Image =
    [
        new("png", "PNG", MediaKind.Image, ".png", "image2", "Lossless with transparency.", IsLossless: true, SupportsAlpha: true, SupportsAnimation: true),
        new("jpeg", "JPEG", MediaKind.Image, ".jpg", "image2", "Small photos, universal support. No transparency."),
        new("webp", "WebP", MediaKind.Image, ".webp", "webp", "Smaller than JPEG and PNG, with transparency and animation.", SupportsAlpha: true, SupportsAnimation: true),
        new("avif", "AVIF", MediaKind.Image, ".avif", "avif", "Very efficient modern format. Slower to encode."),
        new("gif", "GIF", MediaKind.Image, ".gif", "gif", "Animation support with a 256-colour palette.", SupportsAlpha: true, SupportsAnimation: true),
        new("bmp", "BMP", MediaKind.Image, ".bmp", "image2", "Uncompressed Windows bitmap.", IsLossless: true, SupportsAlpha: true),
        new("tiff", "TIFF", MediaKind.Image, ".tiff", "image2", "Lossless, for print and archiving.", IsLossless: true, SupportsAlpha: true),
    ];

    public static IReadOnlyList<OutputFormat> All { get; } = [.. Video, .. Audio, .. Image];

    public static OutputFormat Get(string id) =>
        All.FirstOrDefault(f => f.Id == id) ?? throw new ArgumentException($"Unknown output format '{id}'.", nameof(id));

    public static OutputFormat? Find(string? id) => id is null ? null : All.FirstOrDefault(f => f.Id == id);

    public static IReadOnlyList<OutputFormat> ForKind(MediaKind kind) => kind switch
    {
        MediaKind.Video => Video,
        MediaKind.Audio => Audio,
        MediaKind.Image => Image,
        _ => [],
    };

    /// <summary>Output formats that make sense for a given source. Video sources can also be converted to audio (extract the sound).</summary>
    public static IReadOnlyList<OutputFormat> TargetsFor(MediaInfo source) => source.Kind switch
    {
        MediaKind.Video when source.AudioStreams.Count > 0 => [.. Video, .. Audio],
        MediaKind.Video => Video,
        MediaKind.Audio => Audio,
        MediaKind.Image => Image,
        _ => [],
    };
}

/// <summary>File extensions accepted for import. The real media type is decided by ffprobe, not by extension.</summary>
public static class SupportedInputs
{
    public static readonly IReadOnlySet<string> VideoExtensions = Set(
        ".mp4", ".m4v", ".mkv", ".mov", ".avi", ".webm", ".wmv", ".asf", ".mpg", ".mpeg", ".m2v", ".vob",
        ".ts", ".mts", ".m2ts", ".3gp", ".3g2", ".flv", ".ogv", ".mxf", ".divx", ".f4v");

    public static readonly IReadOnlySet<string> AudioExtensions = Set(
        ".mp3", ".wav", ".flac", ".aac", ".m4a", ".m4b", ".ogg", ".oga", ".opus", ".wma", ".aif", ".aiff",
        ".aifc", ".alac", ".ac3", ".eac3", ".dts", ".amr", ".mka", ".wv", ".caf", ".mp2", ".au");

    public static readonly IReadOnlySet<string> ImageExtensions = Set(
        ".png", ".jpg", ".jpeg", ".jpe", ".jfif", ".webp", ".bmp", ".dib", ".tif", ".tiff", ".gif", ".avif",
        ".heic", ".heif", ".jxl", ".tga", ".apng", ".ico", ".jp2", ".qoi");

    public static IEnumerable<string> All => VideoExtensions.Concat(AudioExtensions).Concat(ImageExtensions);

    public static bool IsSupportedExtension(string path)
    {
        var ext = Path.GetExtension(path);
        return !string.IsNullOrEmpty(ext)
            && (VideoExtensions.Contains(ext) || AudioExtensions.Contains(ext) || ImageExtensions.Contains(ext));
    }

    public static MediaKind GuessKind(string path)
    {
        var ext = Path.GetExtension(path);
        if (VideoExtensions.Contains(ext)) return MediaKind.Video;
        if (AudioExtensions.Contains(ext)) return MediaKind.Audio;
        if (ImageExtensions.Contains(ext)) return MediaKind.Image;
        return MediaKind.Unknown;
    }

    private static HashSet<string> Set(params string[] items) => new(items, StringComparer.OrdinalIgnoreCase);
}
