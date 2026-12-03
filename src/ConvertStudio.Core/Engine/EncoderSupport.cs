namespace ConvertStudio.Core.Engine;

/// <summary>
/// Snapshot of which encoders the bundled FFmpeg build has and which hardware encoders were verified to
/// work on this machine. Hardware encoders are only used after a successful test encode.
/// </summary>
public sealed class EncoderSupport
{
    private readonly HashSet<string> _available;
    private readonly HashSet<string> _verified;

    public EncoderSupport(IEnumerable<string> availableEncoders, IEnumerable<string> verifiedFunctionalEncoders)
    {
        _available = new HashSet<string>(availableEncoders, StringComparer.Ordinal);
        _verified = new HashSet<string>(verifiedFunctionalEncoders, StringComparer.Ordinal);
    }

    /// <summary>Encoders that require a functional test before use (hardware and OS-provided encoders).</summary>
    public static readonly IReadOnlyList<string> NeedsFunctionalTest =
    [
        "h264_amf", "hevc_amf", "av1_amf",
        "h264_nvenc", "hevc_nvenc", "av1_nvenc",
        "h264_qsv", "hevc_qsv", "av1_qsv",
        "h264_mf", "hevc_mf",
    ];

    public static readonly IReadOnlySet<string> HardwareEncoders = new HashSet<string>(StringComparer.Ordinal)
    {
        "h264_amf", "hevc_amf", "av1_amf", "h264_nvenc", "hevc_nvenc", "av1_nvenc", "h264_qsv", "hevc_qsv", "av1_qsv",
    };

    public bool Has(string encoder) => _available.Contains(encoder);

    /// <summary>True when the encoder is in the build and, if it needs one, passed its functional test.</summary>
    public bool IsUsable(string encoder) =>
        _available.Contains(encoder) && (!NeedsFunctionalTest.Contains(encoder) || _verified.Contains(encoder));

    public IEnumerable<string> VerifiedHardware => _verified.Where(HardwareEncoders.Contains);

    public string? FirstUsable(params string[] candidates) => candidates.FirstOrDefault(IsUsable);

    /// <summary>Used in unit tests: every encoder present and functional.</summary>
    public static EncoderSupport Everything(bool includeHardware) => new(
        AllKnown,
        includeHardware ? NeedsFunctionalTest : NeedsFunctionalTest.Where(e => !HardwareEncoders.Contains(e)));

    internal static readonly string[] AllKnown =
    [
        "h264_amf", "hevc_amf", "av1_amf", "h264_nvenc", "hevc_nvenc", "av1_nvenc", "h264_qsv", "hevc_qsv", "av1_qsv",
        "h264_mf", "hevc_mf", "libopenh264", "libkvazaar", "libsvtav1", "libaom-av1", "libvpx", "libvpx-vp9",
        "mpeg4", "wmv2", "mpeg2video", "aac", "libmp3lame", "libopus", "libvorbis", "flac", "wmav2", "mp2",
        "pcm_s16le", "pcm_s24le", "png", "apng", "mjpeg", "libwebp", "libwebp_anim", "gif", "bmp", "tiff",
    ];
}
