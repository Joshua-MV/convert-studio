using System.Text.RegularExpressions;
using ConvertStudio.Core.Media;

namespace ConvertStudio.Core.Conversion;

public sealed partial class ConversionPlanner
{
    [GeneratedRegex("^#?[0-9A-Fa-f]{6}$")]
    private static partial Regex HexColor();

    private static string ColorName(string hex) => hex.TrimStart('#').ToUpperInvariant() switch
    {
        "FFFFFF" => "white",
        "000000" => "black",
        "F2F2F2" => "light grey",
        var other => "#" + other,
    };

    public static (int width, int height) FitWithin(int width, int height, int? maxWidth, int? maxHeight)
    {
        var ratio = 1.0;
        if (maxWidth is int mw && mw > 0) ratio = Math.Min(ratio, (double)mw / width);
        if (maxHeight is int mh && mh > 0) ratio = Math.Min(ratio, (double)mh / height);
        return (Math.Max(1, (int)Math.Round(width * ratio)), Math.Max(1, (int)Math.Round(height * ratio)));
    }

    private ConversionPlan PlanImage(ConversionRequest r, ArgsBuilder args, int threads)
    {
        var src = r.Source;
        var fmt = r.Format;
        var opt = r.Image;
        var v = src.PrimaryVideo ?? throw new PlanException("This image couldn't be read.");
        var notices = new List<PlanNotice>();

        if (v.Width <= 0 || v.Height <= 0)
            throw new PlanException("This image has no readable dimensions. It may be damaged.");
        if ((long)v.Width * v.Height > MaxImagePixels)
            throw new PlanException($"This image is {v.Width:N0} × {v.Height:N0} pixels, which is larger than the supported maximum of 16,384 × 16,384.");

        var animated = src.IsAnimated;
        var keepAnimation = animated && fmt.SupportsAnimation;
        if (animated && !fmt.SupportsAnimation)
        {
            notices.Add(new(NoticeCode.AnimationReduced, NoticeSeverity.Warning, "Only the first frame will be saved",
                $"This is an animated image with {src.ImageFrameCount} frames. {fmt.DisplayName} can't store animation, so only the first frame would be kept. Choose GIF, WebP or PNG to keep the animation.",
                RequiresConfirmation: !opt.AllowFirstFrameOnly));
        }

        var hasAlpha = v.HasAlpha || v.KnownTransparency is null && v.PixelFormat == "pal8" && v.Codec == "png";
        var flatten = hasAlpha && !fmt.SupportsAlpha;
        if (flatten)
        {
            notices.Add(new(NoticeCode.TransparencyRemoved, NoticeSeverity.Warning, $"{fmt.DisplayName} doesn't support transparency",
                $"Transparent areas will be filled with {ColorName(opt.BackgroundColor)}. Choose PNG or WebP to keep transparency.",
                RequiresConfirmation: !opt.AllowFlattenTransparency));
        }
        if (hasAlpha && fmt.Id == "gif")
            notices.Add(new(NoticeCode.GifPaletteLimit, NoticeSeverity.Info, "GIF transparency is all-or-nothing",
                "Soft edges and partial transparency become fully transparent or fully opaque."));
        else if (fmt.Id == "gif" && v.Codec != "gif")
            notices.Add(new(NoticeCode.GifPaletteLimit, NoticeSeverity.Info, "Limited to 256 colours",
                "GIF stores at most 256 colours per frame, so photos may show banding."));

        if (v.Codec is "mjpeg" or "tiff" or "webp" or "png" or "avif" or "hevc" or "av1" or "jpegxl")
            notices.Add(new(NoticeCode.MetadataNotKept, NoticeSeverity.Info, "Photo details are not copied",
                "Embedded metadata such as camera model, date taken and GPS location is not carried over to the new image."));

        var (outW, outH) = FitWithin(v.DisplayWidth, v.DisplayHeight, opt.MaxWidth, opt.MaxHeight);
        var resized = outW != v.DisplayWidth || outH != v.DisplayHeight;

        var level = r.Preset is QualityPreset.Original ? QualityPreset.High : r.Preset;
        var quality = r.Preset == QualityPreset.Custom && opt.Quality is int q ? Math.Clamp(q, 1, 100)
            : level switch { QualityPreset.High => 92, QualityPreset.Balanced => 82, _ => 68 };

        // Build the filter graph: [0:v] → (first frame) → scale → flatten → pixel format/palette → [out]
        var chain = new List<string>();
        if (resized) chain.Add($"scale={outW}:{outH}:flags=lanczos");

        string graph;
        if (flatten)
        {
            var color = HexColor().IsMatch(opt.BackgroundColor) ? opt.BackgroundColor.TrimStart('#') : "FFFFFF";
            chain.Add("format=rgba");
            graph = $"[0:v]{string.Join(",", chain)}[fg];color=c=0x{color}:s={outW}x{outH}[bg];[bg][fg]overlay=shortest=1:format=auto";
            chain.Clear();
        }
        else
        {
            graph = "[0:v]" + (chain.Count > 0 ? string.Join(",", chain) : "null");
            chain.Clear();
        }

        string tail = fmt.Id switch
        {
            "jpeg" => level == QualityPreset.High && quality >= 90 ? ",format=yuvj444p" : ",format=yuvj420p",
            "avif" => quality >= 90 ? ",format=yuv444p" : ",format=yuv420p",
            "gif" => keepAnimation
                ? ",split[a][b];[a]palettegen=stats_mode=diff:reserve_transparent=1[p];[b][p]paletteuse=dither=sierra2_4a:diff_mode=rectangle"
                : ",split[a][b];[a]palettegen=reserve_transparent=1[p];[b][p]paletteuse=dither=sierra2_4a",
            "bmp" => hasAlpha ? ",format=bgra" : ",format=bgr24",
            _ => "",
        };
        graph += tail + "[out]";

        args.Add("-protocol_whitelist", "file", "-i", InputArg(src));
        args.Add("-filter_complex", graph, "-map", "[out]");
        args.Add("-map_metadata", "-1");

        string encoder;
        var summary = $"{fmt.DisplayName} · {outW}×{outH}";
        var lossy = false;
        switch (fmt.Id)
        {
            case "png" when keepAnimation:
                encoder = "apng";
                args.Add("-c:v", encoder, "-plays", "0", "-f", "apng");
                break;
            case "png":
                encoder = "png";
                args.Add("-c:v", encoder, "-pred", "mixed");
                break;
            case "jpeg":
                encoder = "mjpeg";
                var qscale = Math.Clamp((int)Math.Round(2 + (100 - quality) * 0.29), 2, 31);
                args.Add("-c:v", encoder, "-q:v", qscale.ToString(Inv));
                lossy = true;
                summary += $" · quality {quality}";
                break;
            case "webp":
                encoder = keepAnimation ? "libwebp_anim" : "libwebp";
                args.Add("-c:v", encoder);
                if (opt.Lossless) args.Add("-lossless", "1", "-compression_level", "6");
                else { args.Add("-quality", quality.ToString(Inv), "-compression_level", "5"); lossy = true; summary += $" · quality {quality}"; }
                if (keepAnimation) args.Add("-loop", "0");
                if (opt.Lossless) summary += " · lossless";
                break;
            case "avif":
                encoder = "libaom-av1";
                var crf = Math.Clamp((int)Math.Round(63 - quality * 0.55), 0, 63);
                args.Add("-c:v", encoder, "-still-picture", "1", "-crf", crf.ToString(Inv), "-b:v", "0", "-cpu-used", "6", "-row-mt", "1");
                lossy = true;
                summary += $" · quality {quality}";
                break;
            case "gif":
                encoder = "gif";
                args.Add("-c:v", encoder, "-loop", "0");
                lossy = v.Codec != "gif";
                break;
            case "bmp":
                encoder = "bmp";
                args.Add("-c:v", encoder);
                break;
            case "tiff":
                encoder = "tiff";
                args.Add("-c:v", encoder, "-compression_algo", "lzw");
                break;
            default:
                throw new PlanException("Unsupported image format.");
        }

        if (!keepAnimation) args.Add("-frames:v", "1");
        if (fmt.Muxer == "image2" && !keepAnimation) args.Add("-update", "1");
        if (!(fmt.Id == "png" && keepAnimation)) args.Add("-f", fmt.Muxer);
        if (threads > 0) args.Add("-threads", threads.ToString(Inv));

        if (lossy && fmt.Id != "gif")
            notices.Add(new(NoticeCode.QualityLoss, NoticeSeverity.Info, $"{fmt.DisplayName} is a lossy format",
                "The image is compressed to save space. Fine detail is reduced slightly; at the best quality settings this is very hard to see."));
        if (keepAnimation) summary += $" · {src.ImageFrameCount} frames";

        return new ConversionPlan
        {
            Arguments = [],
            OutputPath = "",
            ExpectedDuration = keepAnimation ? src.Duration : null,
            Notices = notices,
            IsLossy = lossy,
            VideoEncoder = encoder,
            SettingsSummary = summary,
        };
    }
}
