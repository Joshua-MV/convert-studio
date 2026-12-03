using ConvertStudio.Core.Media;

namespace ConvertStudio.Core.Conversion;

public sealed partial class ConversionPlanner
{
    private static readonly Dictionary<string, HashSet<string>> AudioOnlyCopyCompat = new()
    {
        ["mp3"] = ["mp3"],
        ["m4a"] = ["aac", "alac"],
        ["aac"] = ["aac"],
        ["flac"] = ["flac"],
        ["wav"] = ["pcm_s16le", "pcm_s24le", "pcm_s32le", "pcm_f32le", "pcm_u8"],
        ["ogg"] = ["vorbis"],
        ["opus"] = ["opus"],
        ["wma"] = ["wmav1", "wmav2", "wmapro"],
    };

    /// <summary>Sample rates each format accepts. Null means anything reasonable.</summary>
    public static IReadOnlyList<int> SampleRatesFor(string formatId) => formatId switch
    {
        "opus" => [48000, 24000, 16000],
        "mp3" => [48000, 44100, 32000, 24000, 22050],
        "wma" => [48000, 44100, 32000, 22050],
        _ => [192000, 96000, 48000, 44100, 32000, 22050],
    };

    private ConversionPlan PlanAudio(ConversionRequest r, ArgsBuilder args, int threads)
    {
        var src = r.Source;
        var fmt = r.Format;
        var opt = r.Audio;
        var notices = new List<PlanNotice>();

        var stream = (opt.AudioStreamIndex is int idx ? src.AudioStreams.FirstOrDefault(a => a.Index == idx) : null)
                     ?? src.PrimaryAudio
                     ?? throw new PlanException("This file has no audio to convert.");
        var durationSec = src.Duration?.TotalSeconds ?? 0;

        args.Add("-protocol_whitelist", "file", "-i", InputArg(src));
        args.Add("-map", "0:" + stream.Index.ToString(Inv));

        // Embedded cover art travels with the music when the format can store it.
        var cover = src.CoverArt;
        var keepCover = opt.PreserveMetadata && fmt.SupportsCoverArt && cover is not null && src.Kind == MediaKind.Audio;
        if (keepCover)
            args.Add("-map", "0:" + cover!.Index.ToString(Inv), "-c:v", "copy", "-disposition:v:0", "attached_pic");
        else
            args.Add("-vn");
        args.Add("-sn", "-dn");

        if (opt.PreserveMetadata)
        {
            // Ogg/Opus keep tags on the audio stream rather than the container; lift them to file level.
            var isOgg = src.ContainerName.Contains("ogg", StringComparison.Ordinal);
            args.Add("-map_metadata", isOgg ? "0:s:a:0" : "0");
        }
        else
        {
            args.Add("-map_metadata", "-1", "-map_chapters", "-1");
        }

        var canCopy = r.Preset == QualityPreset.Original
                      && opt.SampleRate is null && opt.Channels is null && opt.BitDepth is null
                      && AudioOnlyCopyCompat[fmt.Id].Contains(stream.Codec);

        long bps = 0;
        string encoder;
        var level = r.Preset is QualityPreset.Original or QualityPreset.Custom ? QualityPreset.High : r.Preset;
        var summary = "";

        if (canCopy)
        {
            args.Add("-c:a", "copy");
            encoder = "copy";
            bps = stream.BitRate ?? 0;
            summary = $"{Codecs.FriendlyAudioName(stream.Codec)} (unchanged)";
            notices.Add(new(NoticeCode.StreamCopy, NoticeSeverity.Info, "No quality loss",
                "The audio is copied exactly as it is. This is fast and lossless."));
        }
        else
        {
            var custom = r.Preset == QualityPreset.Custom ? opt.BitrateKbps * 1000L : null;
            var channels = opt.Channels ?? stream.Channels;
            long Scale(long stereoBps) => channels > 2 ? Math.Min(512_000, stereoBps * channels / 2) : channels == 1 ? stereoBps / 2 : stereoBps;

            switch (fmt.Id)
            {
                case "mp3":
                    encoder = "libmp3lame";
                    if (custom is long cb) { args.Add("-c:a", encoder, "-b:a", Kbps(Math.Clamp(cb, 32_000, 320_000))); bps = cb; }
                    else
                    {
                        var (q, est) = level switch { QualityPreset.High => ("0", 245_000L), QualityPreset.Balanced => ("2", 190_000L), _ => ("5", 130_000L) };
                        args.Add("-c:a", encoder, "-q:a", q);
                        bps = est;
                    }
                    args.Add("-id3v2_version", "3");
                    summary = custom is null ? $"MP3 VBR · ~{FormatBitrate(bps)}" : $"MP3 · {FormatBitrate(bps)}";
                    break;

                case "m4a" or "aac":
                    encoder = "aac";
                    bps = custom ?? Scale(level switch { QualityPreset.High => 256_000, QualityPreset.Balanced => 192_000, _ => 128_000 });
                    args.Add("-c:a", encoder, "-b:a", Kbps(bps));
                    summary = $"AAC · {FormatBitrate(bps)}";
                    break;

                case "opus":
                    encoder = "libopus";
                    bps = custom ?? Scale(level switch { QualityPreset.High => 192_000, QualityPreset.Balanced => 128_000, _ => 80_000 });
                    args.Add("-c:a", encoder, "-b:a", Kbps(bps), "-vbr", "on");
                    if (channels > 2) args.Add("-mapping_family", "1", "-af", "aformat=channel_layouts=7.1|5.1|5.0|quad|3.0|stereo|mono");
                    summary = $"Opus · {FormatBitrate(bps)}";
                    break;

                case "ogg":
                    encoder = "libvorbis";
                    if (custom is long vb) { args.Add("-c:a", encoder, "-b:a", Kbps(vb)); bps = vb; }
                    else
                    {
                        var (q, est) = level switch { QualityPreset.High => ("7", 224_000L), QualityPreset.Balanced => ("5", 160_000L), _ => ("3", 112_000L) };
                        args.Add("-c:a", encoder, "-q:a", q);
                        bps = est;
                    }
                    summary = $"Vorbis · ~{FormatBitrate(bps)}";
                    break;

                case "wma":
                    encoder = "wmav2";
                    bps = Math.Min(320_000, custom ?? level switch { QualityPreset.High => 192_000, QualityPreset.Balanced => 160_000, _ => 128_000 });
                    args.Add("-c:a", encoder, "-b:a", Kbps(bps));
                    summary = $"WMA · {FormatBitrate(bps)}";
                    break;

                case "flac":
                    encoder = "flac";
                    args.Add("-c:a", encoder, "-compression_level", level == QualityPreset.Small ? "8" : "5");
                    summary = "FLAC · lossless";
                    break;

                case "wav":
                    var sourceDepth = stream.BitsPerRawSample is > 0 ? stream.BitsPerRawSample.Value
                        : stream.SampleFormat is "s32" or "s32p" or "flt" or "fltp" or "dbl" or "dblp" ? 24 : 16;
                    var depth = opt.BitDepth ?? (sourceDepth > 16 ? 24 : 16);
                    encoder = depth >= 24 ? "pcm_s24le" : "pcm_s16le";
                    args.Add("-c:a", encoder);
                    if (depth < sourceDepth && stream.IsLossless)
                        notices.Add(new(NoticeCode.BitDepthReduced, NoticeSeverity.Warning, "Bit depth reduced",
                            $"The source is {sourceDepth}-bit; it will be saved as {depth}-bit."));
                    summary = $"WAV · {depth}-bit PCM";
                    break;

                default:
                    throw new PlanException("Unsupported audio format.");
            }

            if (opt.SampleRate is int sr)
            {
                if (!SampleRatesFor(fmt.Id).Contains(sr)) throw new PlanException($"{fmt.DisplayName} doesn't support {sr} Hz.");
                args.Add("-ar", sr.ToString(Inv));
            }
            else if (fmt.Id == "mp3" && stream.SampleRate > 48000 || fmt.Id == "wma" && stream.SampleRate > 48000)
            {
                args.Add("-ar", "48000");
            }

            var maxCh = fmt.Id is "wma" or "mp3" ? 2 : 8;
            if (opt.Channels is int ch) args.Add("-ac", Math.Min(ch, maxCh).ToString(Inv));
            else if (stream.Channels > maxCh) args.Add("-ac", maxCh.ToString(Inv));
            if (stream.Channels > Math.Min(opt.Channels ?? maxCh, maxCh))
                notices.Add(new(NoticeCode.AudioDownmixed, NoticeSeverity.Warning, "Channels will be mixed down",
                    $"The {stream.Channels}-channel audio will be mixed down to {(Math.Min(opt.Channels ?? maxCh, maxCh) == 1 ? "mono" : "stereo")}."));

            if (fmt.IsLossless && !stream.IsLossless)
                notices.Add(new(NoticeCode.LosslessFromLossySource, NoticeSeverity.Info, "Lossless format, compressed source",
                    $"{fmt.DisplayName} keeps everything in the source, but it can't restore detail already removed by {Codecs.FriendlyAudioName(stream.Codec)} compression. The file will be larger without sounding better."));
            else if (!fmt.IsLossless)
                notices.Add(new(NoticeCode.QualityLoss, NoticeSeverity.Info, $"{fmt.DisplayName} is a lossy format",
                    stream.IsLossless
                        ? "The audio is compressed to make the file smaller. At the best quality settings the difference is very hard to hear."
                        : "Re-encoding already-compressed audio loses a little more detail each time."));

            if (threads > 0) args.Add("-threads", threads.ToString(Inv));
        }

        if (fmt.Id == "m4a") args.Add("-movflags", "+faststart");
        args.Add("-f", fmt.Muxer);

        SizeEstimate? estimate = null;
        if (durationSec > 0)
        {
            if (encoder.StartsWith("pcm_", StringComparison.Ordinal))
            {
                var sr = opt.SampleRate ?? stream.SampleRate;
                var ch = Math.Min(opt.Channels ?? stream.Channels, 8);
                var bytes = (long)(sr * ch * (encoder == "pcm_s24le" ? 3 : 2) * durationSec) + 44;
                estimate = new SizeEstimate(bytes, bytes, "Uncompressed audio size is exact");
            }
            else if (encoder == "flac")
            {
                var sr = opt.SampleRate ?? stream.SampleRate;
                var ch = Math.Min(opt.Channels ?? stream.Channels, 8);
                var raw = sr * ch * ((stream.BitsPerRawSample ?? 16) > 16 ? 3 : 2) * durationSec;
                estimate = new SizeEstimate((long)(raw * 0.40), (long)(raw * 0.75), "Lossless compression varies with the music");
            }
            else if (bps > 0)
            {
                var bytes = bps * durationSec / 8;
                var variable = fmt.Id is "mp3" or "ogg" && !canCopy && r.Preset != QualityPreset.Custom;
                estimate = new SizeEstimate((long)(bytes * (variable ? 0.75 : 0.97)), (long)(bytes * (variable ? 1.2 : 1.04)),
                    variable ? "Variable bitrate: size depends on the audio" : "Based on the bitrate and length");
            }
        }

        return new ConversionPlan
        {
            Arguments = [],
            OutputPath = "",
            ExpectedDuration = src.Duration,
            Notices = notices,
            IsLossy = !canCopy && !fmt.IsLossless,
            IsStreamCopy = canCopy,
            AudioEncoder = encoder,
            Estimate = estimate,
            SettingsSummary = summary,
        };
    }
}
