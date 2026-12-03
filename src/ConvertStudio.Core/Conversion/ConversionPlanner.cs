using System.Globalization;
using ConvertStudio.Core.Engine;
using ConvertStudio.Core.Media;

namespace ConvertStudio.Core.Conversion;

/// <summary>
/// Turns a <see cref="ConversionRequest"/> into a concrete FFmpeg argument list.
///
/// Security: the result is an argument <i>list</i> that is passed to <c>ProcessStartInfo.ArgumentList</c>.
/// Nothing is ever concatenated into a shell command. Input and output paths are prefixed with the
/// <c>file:</c> protocol so names beginning with '-' or containing protocol-like prefixes ("concat:", "http:")
/// cannot be interpreted as options or alternative protocols.
/// </summary>
public sealed partial class ConversionPlanner(EncoderSupport encoders)
{
    /// <summary>Largest image we will decode (pixels). Protects against decompression bombs.</summary>
    public const long MaxImagePixels = 268_435_456; // 16384 × 16384

    private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

    public EncoderSupport Encoders => encoders;

    /// <param name="request">What to convert.</param>
    /// <param name="outputPath">Where FFmpeg writes (normally a temporary file that is renamed on success).</param>
    /// <param name="threads">Encoder thread limit; 0 lets FFmpeg decide.</param>
    public ConversionPlan Plan(ConversionRequest request, string outputPath = "output", int threads = 0)
    {
        ArgumentNullException.ThrowIfNull(request);
        var source = request.Source;
        var format = request.Format;

        if (source.Kind == MediaKind.Unknown)
            throw new PlanException("This file isn't a recognised video, audio or image file.");

        var builder = new ArgsBuilder();
        builder.Add("-hide_banner", "-nostdin", "-loglevel", "error", "-nostats", "-progress", "pipe:1");

        var plan = (source.Kind, format.Kind) switch
        {
            (MediaKind.Video, MediaKind.Video) => PlanVideo(request, builder, threads),
            (MediaKind.Video, MediaKind.Audio) or (MediaKind.Audio, MediaKind.Audio) => PlanAudio(request, builder, threads),
            (MediaKind.Image, MediaKind.Image) => PlanImage(request, builder, threads),
            (MediaKind.Audio, MediaKind.Video) => throw new PlanException("Audio files can't be converted to a video format. Choose an audio format instead."),
            (MediaKind.Image, _) => throw new PlanException("Images can only be converted to other image formats."),
            (_, MediaKind.Image) => throw new PlanException("Video and audio files can't be converted to an image format."),
            _ => throw new PlanException("This conversion isn't supported."),
        };

        // Never overwrite: the output is always a fresh, uniquely named temporary file.
        builder.Add("-n", "file:" + outputPath);

        return plan with { Arguments = builder.ToList(), OutputPath = outputPath };
    }

    /// <summary>Plans without paths, for showing notices and estimates in the UI before converting.</summary>
    public ConversionPlan Preview(ConversionRequest request) => Plan(request);

    private static string InputArg(MediaInfo source) => "file:" + source.FilePath;

    internal static string Kbps(long bps) => (bps / 1000).ToString(Inv) + "k";

    internal static string Num(double value) => value.ToString("0.###", Inv);

    internal static string FormatBitrate(long bps) => bps >= 1_000_000
        ? (bps / 1_000_000d).ToString("0.0", Inv) + " Mbps"
        : (bps / 1000).ToString(Inv) + " kbps";

    internal sealed class ArgsBuilder
    {
        private readonly List<string> _args = [];

        public ArgsBuilder Add(params string[] args)
        {
            foreach (var a in args)
            {
                // Defence in depth: arguments are passed via ArgumentList, but a NUL can never be valid.
                if (a.Contains('\0')) throw new PlanException("A file name contains invalid characters.");
                _args.Add(a);
            }
            return this;
        }

        public IReadOnlyList<string> ToList() => _args.ToArray();
    }
}
