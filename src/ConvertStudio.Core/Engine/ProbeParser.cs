using System.Globalization;
using System.Text.Json;
using ConvertStudio.Core.Media;

namespace ConvertStudio.Core.Engine;

/// <summary>Parses <c>ffprobe -print_format json -show_format -show_streams</c> output into <see cref="MediaInfo"/>.</summary>
public static class ProbeParser
{
    private static readonly HashSet<string> ImageContainers = new(StringComparer.Ordinal)
    {
        "image2", "png_pipe", "jpeg_pipe", "webp_pipe", "bmp_pipe", "tiff_pipe", "gif", "gif_pipe", "apng",
        "jpegxl_pipe", "jpegxl_anim", "qoi_pipe", "ico", "j2k_pipe", "jpeg2000", "pam_pipe", "pcx_pipe", "tga", "dds_pipe",
        "webp", "avif", "heif",
    };

    private static readonly HashSet<string> ImageCodecs = new(StringComparer.Ordinal)
    {
        "png", "apng", "mjpeg", "jpegls", "webp", "bmp", "tiff", "gif", "jpegxl", "jpegxl_anim", "qoi", "targa", "jpeg2000", "ico",
    };

    public static MediaInfo Parse(string json, string filePath, long fileSize, int? countedFrames = null)
    {
        using var doc = JsonDocument.Parse(json, new JsonDocumentOptions { MaxDepth = 32 });
        var root = doc.RootElement;

        var video = new List<VideoStreamInfo>();
        var audio = new List<AudioStreamInfo>();
        var subs = new List<SubtitleStreamInfo>();

        if (root.TryGetProperty("streams", out var streams) && streams.ValueKind == JsonValueKind.Array)
        {
            foreach (var s in streams.EnumerateArray())
            {
                var type = Str(s, "codec_type");
                var index = Int(s, "index") ?? 0;
                var codec = Str(s, "codec_name");
                var tags = s.TryGetProperty("tags", out var t) ? t : default;
                switch (type)
                {
                    case "video":
                        var attached = s.TryGetProperty("disposition", out var disp) && (Int(disp, "attached_pic") ?? 0) == 1;
                        video.Add(new VideoStreamInfo
                        {
                            Index = index,
                            Codec = codec,
                            CodecLongName = Str(s, "codec_long_name"),
                            Width = Int(s, "width") ?? 0,
                            Height = Int(s, "height") ?? 0,
                            FrameRate = Rate(Str(s, "avg_frame_rate")) ?? Rate(Str(s, "r_frame_rate")),
                            PixelFormat = Str(s, "pix_fmt"),
                            Rotation = Rotation(s),
                            BitRate = Long(s, "bit_rate"),
                            IsAttachedPicture = attached,
                            ColorTransfer = Str(s, "color_transfer"),
                            ColorPrimaries = Str(s, "color_primaries"),
                            BitsPerRawSample = Int(s, "bits_per_raw_sample"),
                        });
                        break;
                    case "audio":
                        audio.Add(new AudioStreamInfo
                        {
                            Index = index,
                            Codec = codec,
                            CodecLongName = Str(s, "codec_long_name"),
                            SampleRate = Int(s, "sample_rate") ?? 0,
                            Channels = Int(s, "channels") ?? 0,
                            ChannelLayout = Str(s, "channel_layout"),
                            BitRate = Long(s, "bit_rate"),
                            SampleFormat = Str(s, "sample_fmt"),
                            BitsPerRawSample = Int(s, "bits_per_raw_sample") is > 0 and var b ? b : null,
                            Language = tags.ValueKind == JsonValueKind.Object ? NullIfEmpty(Str(tags, "language")) : null,
                            Title = tags.ValueKind == JsonValueKind.Object ? NullIfEmpty(Str(tags, "title")) : null,
                        });
                        break;
                    case "subtitle":
                        subs.Add(new SubtitleStreamInfo
                        {
                            Index = index,
                            Codec = codec,
                            Language = tags.ValueKind == JsonValueKind.Object ? NullIfEmpty(Str(tags, "language")) : null,
                            Title = tags.ValueKind == JsonValueKind.Object ? NullIfEmpty(Str(tags, "title")) : null,
                        });
                        break;
                }
            }
        }

        var format = root.TryGetProperty("format", out var f) ? f : default;
        var container = format.ValueKind == JsonValueKind.Object ? Str(format, "format_name") : "";
        var containerLong = format.ValueKind == JsonValueKind.Object ? Str(format, "format_long_name") : "";
        var durationSec = format.ValueKind == JsonValueKind.Object ? Dbl(format, "duration") : null;
        var bitrate = format.ValueKind == JsonValueKind.Object ? Long(format, "bit_rate") : null;
        var hasTags = format.ValueKind == JsonValueKind.Object && format.TryGetProperty("tags", out var ft)
                      && ft.ValueKind == JsonValueKind.Object && ft.EnumerateObject().Any();
        var hasChapters = root.TryGetProperty("chapters", out var ch) && ch.ValueKind == JsonValueKind.Array && ch.GetArrayLength() > 0;
        var majorBrand = format.ValueKind == JsonValueKind.Object && format.TryGetProperty("tags", out var ft2) && ft2.ValueKind == JsonValueKind.Object
            ? Str(ft2, "major_brand") : "";

        var primary = video.FirstOrDefault(v => !v.IsAttachedPicture);
        var containerParts = container.Split(',');
        var isImageContainer = containerParts.Any(ImageContainers.Contains) || majorBrand is "avif" or "avis" or "heic" or "heix" or "mif1";
        var isImage = primary is not null && (isImageContainer || ImageCodecs.Contains(primary.Codec) && audio.Count == 0 && (durationSec ?? 0) < 0.05);

        MediaKind kind;
        if (isImage) kind = MediaKind.Image;
        else if (primary is not null && (durationSec is null or > 0 || audio.Count > 0)) kind = MediaKind.Video;
        else if (audio.Count > 0) kind = MediaKind.Audio;
        else kind = MediaKind.Unknown;

        int? frames = null;
        if (kind == MediaKind.Image)
        {
            frames = countedFrames ?? 1;
        }

        return new MediaInfo
        {
            FilePath = filePath,
            FileSize = fileSize,
            Kind = kind,
            ContainerName = container,
            ContainerLongName = containerLong,
            Duration = durationSec is > 0 and < 10_000_000 ? TimeSpan.FromSeconds(durationSec.Value) : null,
            BitRate = bitrate,
            VideoStreams = video,
            AudioStreams = audio,
            SubtitleStreams = subs,
            HasChapters = hasChapters,
            HasGlobalTags = hasTags,
            ImageFrameCount = frames,
        };
    }

    private static readonly HashSet<string> ReferenceFormats = new(StringComparer.Ordinal)
    {
        "hls", "applehttp", "dash", "concat", "ffmetadata", "tee", "sdp", "rtsp", "rtp", "imf", "webm_dash_manifest",
        "mpegts_url", "data", "subfile", "mcc", "smoothstreaming", "hds", "image2pipe_url", "lavfi", "bluray", "dvd",
    };

    /// <summary>
    /// Demuxers whose input refers to other files or URLs. They are refused because they could make FFmpeg open
    /// arbitrary local files or network addresses named inside an untrusted file.
    /// </summary>
    public static bool IsReferenceFormat(string containerName) =>
        containerName.Split(',').Any(ReferenceFormats.Contains);

    /// <summary>True for image formats that can contain more than one frame and need a frame count.</summary>
    public static bool MayBeAnimated(string containerName, string codec) =>
        codec is "gif" or "apng" or "webp" or "jpegxl_anim" || containerName.Contains("gif", StringComparison.Ordinal)
        || containerName.Contains("apng", StringComparison.Ordinal) || containerName.Contains("webp", StringComparison.Ordinal);

    private static int Rotation(JsonElement s)
    {
        if (s.TryGetProperty("side_data_list", out var sd) && sd.ValueKind == JsonValueKind.Array)
        {
            foreach (var item in sd.EnumerateArray())
            {
                if (Dbl(item, "rotation") is double r) return (int)Math.Round(r);
            }
        }
        if (s.TryGetProperty("tags", out var tags) && tags.ValueKind == JsonValueKind.Object
            && int.TryParse(Str(tags, "rotate"), NumberStyles.Integer, CultureInfo.InvariantCulture, out var rot))
            return rot;
        return 0;
    }

    private static string Str(JsonElement e, string name) =>
        e.ValueKind == JsonValueKind.Object && e.TryGetProperty(name, out var p)
            ? p.ValueKind switch { JsonValueKind.String => p.GetString() ?? "", JsonValueKind.Number => p.GetRawText(), _ => "" }
            : "";

    private static string? NullIfEmpty(string s) => string.IsNullOrWhiteSpace(s) ? null : s;

    private static int? Int(JsonElement e, string name)
    {
        var s = Str(e, name);
        return int.TryParse(s, NumberStyles.Integer, CultureInfo.InvariantCulture, out var v) ? v : null;
    }

    private static long? Long(JsonElement e, string name)
    {
        var s = Str(e, name);
        return long.TryParse(s, NumberStyles.Integer, CultureInfo.InvariantCulture, out var v) ? v : null;
    }

    private static double? Dbl(JsonElement e, string name)
    {
        var s = Str(e, name);
        return double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out var v) && double.IsFinite(v) ? v : null;
    }

    internal static double? Rate(string rational)
    {
        if (string.IsNullOrEmpty(rational)) return null;
        var parts = rational.Split('/');
        if (parts.Length == 2
            && double.TryParse(parts[0], NumberStyles.Float, CultureInfo.InvariantCulture, out var n)
            && double.TryParse(parts[1], NumberStyles.Float, CultureInfo.InvariantCulture, out var d)
            && d > 0 && n > 0)
        {
            var r = n / d;
            return r is > 0 and < 1000 ? r : null;
        }
        return null;
    }
}
