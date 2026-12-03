using ConvertStudio.Core.Engine;
using ConvertStudio.Core.Media;

namespace ConvertStudio.Core.Conversion;

public sealed partial class ConversionPlanner
{
    // Codecs each container can hold without re-encoding (used by the "Original quality" preset).
    private static readonly Dictionary<string, HashSet<string>> VideoCopyCompat = new()
    {
        ["mp4"] = ["h264", "hevc", "av1", "mpeg4"],
        ["mov"] = ["h264", "hevc", "prores", "mpeg4", "mjpeg"],
        ["mkv"] = ["h264", "hevc", "av1", "vp9", "vp8", "mpeg4", "mpeg2video", "mpeg1video", "vc1", "wmv3", "prores", "mjpeg", "theora", "ffv1"],
        ["webm"] = ["vp8", "vp9", "av1"],
        ["avi"] = ["mpeg4", "h264", "mjpeg", "msmpeg4v3"],
        ["wmv"] = ["wmv1", "wmv2", "wmv3", "vc1"],
        ["mpeg"] = ["mpeg1video", "mpeg2video"],
    };

    private static readonly Dictionary<string, HashSet<string>> AudioCopyCompat = new()
    {
        ["mp4"] = ["aac", "mp3", "ac3", "eac3", "opus", "flac", "alac"],
        ["mov"] = ["aac", "mp3", "alac", "ac3", "pcm_s16le", "pcm_s24le"],
        ["mkv"] = ["aac", "mp3", "ac3", "eac3", "dts", "truehd", "opus", "vorbis", "flac", "alac", "mp2", "pcm_s16le", "pcm_s24le", "wmav2"],
        ["webm"] = ["opus", "vorbis"],
        ["avi"] = ["mp3", "ac3", "pcm_s16le"],
        ["wmv"] = ["wmav1", "wmav2", "wmapro"],
        ["mpeg"] = ["mp2", "ac3"],
    };

    private static readonly Dictionary<string, VideoCodecChoice[]> AllowedVideoCodecs = new()
    {
        ["mp4"] = [VideoCodecChoice.H264, VideoCodecChoice.Hevc, VideoCodecChoice.Av1],
        ["mov"] = [VideoCodecChoice.H264, VideoCodecChoice.Hevc],
        ["mkv"] = [VideoCodecChoice.H264, VideoCodecChoice.Hevc, VideoCodecChoice.Av1, VideoCodecChoice.Vp9],
        ["webm"] = [VideoCodecChoice.Vp9, VideoCodecChoice.Av1, VideoCodecChoice.Vp8],
        ["avi"] = [VideoCodecChoice.Mpeg4],
        ["wmv"] = [VideoCodecChoice.Wmv],
        ["mpeg"] = [VideoCodecChoice.Mpeg2],
    };

    private static readonly Dictionary<string, AudioCodecChoice[]> AllowedAudioInVideo = new()
    {
        ["mp4"] = [AudioCodecChoice.Aac, AudioCodecChoice.Mp3, AudioCodecChoice.Opus, AudioCodecChoice.Flac],
        ["mov"] = [AudioCodecChoice.Aac],
        ["mkv"] = [AudioCodecChoice.Aac, AudioCodecChoice.Opus, AudioCodecChoice.Flac, AudioCodecChoice.Mp3, AudioCodecChoice.Vorbis],
        ["webm"] = [AudioCodecChoice.Opus, AudioCodecChoice.Vorbis],
        ["avi"] = [AudioCodecChoice.Mp3],
        ["wmv"] = [AudioCodecChoice.Wma],
        ["mpeg"] = [AudioCodecChoice.Mp2],
    };

    // Relative bits needed for similar quality (H.264 = 1). Used for bitrate planning.
    private static double CodecEfficiency(string codec) => codec switch
    {
        "h264" => 1.0,
        "hevc" => 0.65,
        "av1" => 0.55,
        "vp9" => 0.65,
        "vp8" => 1.1,
        "mpeg4" or "msmpeg4v3" => 1.5,
        "wmv1" or "wmv2" or "wmv3" or "vc1" => 1.6,
        "mpeg2video" or "mpeg1video" => 1.9,
        "prores" or "mjpeg" or "rawvideo" or "ffv1" => 6.0,
        _ => 1.0,
    };

    private static readonly double[] Mpeg2Rates = [24000d / 1001, 24, 25, 30000d / 1001, 30, 50, 60000d / 1001, 60];

    public static IReadOnlyList<VideoCodecChoice> VideoCodecsFor(string formatId) =>
        AllowedVideoCodecs.TryGetValue(formatId, out var list) ? list : [];

    public static IReadOnlyList<AudioCodecChoice> AudioCodecsForVideo(string formatId) =>
        AllowedAudioInVideo.TryGetValue(formatId, out var list) ? list : [];

    private ConversionPlan PlanVideo(ConversionRequest r, ArgsBuilder args, int threads)
    {
        var src = r.Source;
        var fmt = r.Format;
        var opt = r.Video;
        var v = src.PrimaryVideo ?? throw new PlanException("This file has no video track to convert.");
        var notices = new List<PlanNotice>();
        var summary = new List<string>();

        var codec = opt.Codec == VideoCodecChoice.Auto ? DefaultVideoCodec(fmt.Id) : opt.Codec;
        if (!AllowedVideoCodecs[fmt.Id].Contains(codec))
            throw new PlanException($"{fmt.DisplayName} can't contain {CodecDisplay(codec)} video.");

        var duration = src.Duration;
        var durationSec = duration?.TotalSeconds ?? 0;

        // --- Audio track selection -------------------------------------------------------------
        var audioStreams = opt.AudioTracks switch
        {
            AudioTrackMode.None => [],
            AudioTrackMode.All => src.AudioStreams.ToList(),
            AudioTrackMode.Specific when opt.AudioStreamIndex is int idx => src.AudioStreams.Where(a => a.Index == idx).ToList(),
            _ => src.AudioStreams.Take(1).ToList(),
        };
        if (opt.AudioTracks == AudioTrackMode.First && src.AudioStreams.Count > 1)
            notices.Add(new(NoticeCode.ExtraAudioTracksDropped, NoticeSeverity.Info, "Only the first audio track is kept",
                $"This video has {src.AudioStreams.Count} audio tracks. Open Advanced settings to keep all of them or pick another."));

        // --- Stream copy ("Original quality") --------------------------------------------------
        var wantsChanges = opt.MaxHeight is int mh && v.DisplayHeight > mh
            || opt.MaxFrameRate is double mf && (v.FrameRate ?? 0) > mf + 0.01
            || opt.TargetSizeBytes is not null;
        var canCopyVideo = r.Preset == QualityPreset.Original && !wantsChanges
            && opt.Codec == VideoCodecChoice.Auto
            && VideoCopyCompat[fmt.Id].Contains(v.Codec);
        var audioCopyable = audioStreams.Count > 0 && audioStreams.All(a => AudioCopyCompat[fmt.Id].Contains(a.Codec));
        var canCopyAudio = r.Preset == QualityPreset.Original && opt.AudioCodec is AudioCodecChoice.Auto or AudioCodecChoice.Copy && audioCopyable;

        if (opt.AudioCodec == AudioCodecChoice.Copy && !audioCopyable && audioStreams.Count > 0)
            throw new PlanException($"The original audio ({Codecs.FriendlyAudioName(audioStreams[0].Codec)}) can't be stored in {fmt.DisplayName}. Choose an audio format to convert to.");
        if (opt.AudioCodec == AudioCodecChoice.Copy && audioCopyable) canCopyAudio = true;

        if (r.Preset == QualityPreset.Original && !canCopyVideo)
            notices.Add(new(NoticeCode.OriginalNotPossible, NoticeSeverity.Info, "Converting at high quality",
                $"The original {Codecs.FriendlyVideoName(v.Codec)} video can't be placed into {fmt.DisplayName} unchanged, so it will be re-encoded at high quality."));

        args.Add("-protocol_whitelist", "file", "-i", InputArg(src));
        args.Add("-map", "0:" + v.Index.ToString(Inv));
        foreach (var a in audioStreams) args.Add("-map", "0:" + a.Index.ToString(Inv));

        // --- Subtitles ---------------------------------------------------------------------------
        var subsKept = 0;
        if (opt.Subtitles == SubtitleMode.Keep && src.SubtitleStreams.Count > 0)
        {
            var dropped = 0;
            foreach (var s in src.SubtitleStreams)
            {
                var ok = fmt.Id switch
                {
                    "mkv" => true,
                    "mp4" or "mov" or "webm" => s.IsTextBased,
                    _ => false,
                };
                if (ok) { args.Add("-map", "0:" + s.Index.ToString(Inv)); subsKept++; }
                else dropped++;
            }
            if (subsKept > 0)
                args.Add("-c:s", fmt.Id switch { "mp4" or "mov" => "mov_text", "webm" => "webvtt", _ => "copy" });
            if (dropped > 0)
                notices.Add(new(NoticeCode.SubtitlesDropped, NoticeSeverity.Warning, "Some subtitles can't be kept",
                    fmt.Id is "mp4" or "mov" or "webm"
                        ? $"{dropped} picture-based subtitle track(s) can't be stored in {fmt.DisplayName}. Choose MKV to keep them."
                        : $"{fmt.DisplayName} doesn't support subtitles. Choose MKV or MP4 to keep them."));
        }

        // --- Metadata ----------------------------------------------------------------------------
        if (opt.PreserveMetadata)
            args.Add("-map_metadata", "0", "-map_chapters", "0");
        else
            args.Add("-map_metadata", "-1", "-map_chapters", "-1");

        long videoBps = 0;
        string? videoEncoder = null;
        var hw = false;
        var outWidth = v.DisplayWidth;
        var outHeight = v.DisplayHeight;
        var outFps = v.FrameRate ?? 30;

        if (canCopyVideo)
        {
            args.Add("-c:v", "copy");
            videoEncoder = "copy";
            if (fmt.Id is "mp4" or "mov" && v.Codec == "hevc") args.Add("-tag:v", "hvc1");
            summary.Add($"{Codecs.FriendlyVideoName(v.Codec)} (unchanged)");
        }
        else
        {
            // Filters: HDR tone mapping → scale → pad to even → frame rate → pixel format.
            var filters = new List<string>();
            if (v.IsHdr)
            {
                filters.Add("zscale=t=linear:npl=100,format=gbrpf32le,zscale=p=bt709,tonemap=tonemap=hable:desat=0,zscale=t=bt709:m=bt709:r=tv");
                notices.Add(new(NoticeCode.HdrToneMapped, NoticeSeverity.Warning, "HDR will be converted to standard range",
                    "This is an HDR video. It will be tone-mapped to standard dynamic range so it looks correct on regular screens. HDR brightness information is not kept."));
            }

            // Target size: work out the bitrate budget first, then pick a resolution that budget can carry.
            // Encoders can't go below a sensible bitrate for a given picture size; asking them to just makes
            // them overshoot the size (measured: 12 MB instead of 8 MB at 1080p) and look blocky.
            var effectiveMaxHeight = opt.MaxHeight;
            long targetVideoBps = 0;
            if (opt.TargetSizeBytes is long target)
            {
                if (durationSec <= 0) throw new PlanException("The length of this video is unknown, so a target size can't be calculated.");
                long audioPlanned = audioStreams.Count == 0 ? 0
                    : canCopyAudio ? audioStreams.Sum(a => a.BitRate ?? 128_000)
                    : PlannedAudioBitrateForVideo(r, audioStreams) * audioStreams.Count;
                var totalBps = target * 8 / durationSec * 0.97; // keep ~3 % for container overhead
                targetVideoBps = (long)((totalBps - audioPlanned) * Math.Clamp(opt.TargetBitrateScale, 0.3, 1.0));
                if (targetVideoBps < 100_000)
                    throw new PlanException($"{FormatSize(target)} is too small for a video this long. Choose a larger target size.");

                var fitFps = Math.Clamp(Math.Min(v.FrameRate ?? 30, opt.MaxFrameRate ?? double.MaxValue), 1, 60);
                var efficiency = CodecEfficiency(CodecName(codec));
                double Bpp(int h) => targetVideoBps / (v.DisplayWidth * (double)h / v.DisplayHeight * h * fitFps * efficiency);
                const double minBpp = 0.045;
                var startH = Math.Min(v.DisplayHeight, opt.MaxHeight ?? int.MaxValue);
                if (Bpp(startH) < minBpp)
                {
                    int[] heights = [2160, 1440, 1080, 720, 540, 480, 360, 240];
                    var fitted = heights.Where(h => h < startH).FirstOrDefault(h => Bpp(h) >= minBpp);
                    if (fitted == 0) fitted = Math.Min(240, startH);
                    effectiveMaxHeight = fitted;
                    notices.Add(new(NoticeCode.TargetSizeTooSmall, Bpp(fitted) < minBpp ? NoticeSeverity.Warning : NoticeSeverity.Info,
                        $"Resized to {fitted}p to fit {FormatSize(target)}",
                        Bpp(fitted) < minBpp
                            ? $"Even at {fitted}p this size leaves very little data for the picture, so quality will be low. A larger target gives a cleaner result."
                            : $"At {startH}p, {FormatSize(target)} isn't enough data for a clean picture, so the video will be made smaller to look good at this size."));
                }
            }

            if (effectiveMaxHeight is int maxH && v.DisplayHeight > maxH)
            {
                outHeight = maxH;
                outWidth = (int)Math.Round(v.DisplayWidth * (double)maxH / v.DisplayHeight / 2) * 2;
                filters.Add($"scale=-2:{maxH.ToString(Inv)}:flags=lanczos");
            }
            else if (opt.MaxHeight is int && v.DisplayHeight > 0)
            {
                notices.Add(new(NoticeCode.ResolutionKept, NoticeSeverity.Info, "Resolution kept",
                    $"The video is already {v.DisplayHeight}p or smaller, so it won't be enlarged."));
            }
            else if (v.DisplayWidth % 2 != 0 || v.DisplayHeight % 2 != 0)
            {
                // 4:2:0 video needs even dimensions. Pad by one pixel rather than stretching.
                filters.Add("pad=ceil(iw/2)*2:ceil(ih/2)*2");
                outWidth += outWidth % 2;
                outHeight += outHeight % 2;
            }

            if (opt.MaxFrameRate is double maxFps && v.FrameRate is double srcFps && srcFps > maxFps + 0.01)
            {
                filters.Add("fps=" + Num(maxFps));
                outFps = maxFps;
            }
            if (codec == VideoCodecChoice.Mpeg2 && !Mpeg2Rates.Any(rate => Math.Abs(rate - outFps) < 0.01))
            {
                var nearest = Mpeg2Rates.OrderBy(rate => Math.Abs(rate - outFps)).First();
                filters.Add("fps=" + Num(nearest));
                notices.Add(new(NoticeCode.FrameRateAdjusted, NoticeSeverity.Info, "Frame rate adjusted",
                    $"MPEG-2 only supports standard frame rates, so {Num(outFps)} fps becomes {Num(nearest)} fps."));
                outFps = nearest;
            }
            filters.Add("format=yuv420p");
            args.Add("-vf", string.Join(",", filters));

            var targetCodecName = CodecName(codec);
            var useBitrate = true;
            int? crf = null;

            if (opt.TargetSizeBytes is not null)
            {
                videoBps = targetVideoBps;
            }
            else if (r.Preset == QualityPreset.Custom && opt.VideoBitrateKbps is int customKbps)
            {
                videoBps = customKbps * 1000L;
            }
            else
            {
                var level = r.Preset is QualityPreset.Original ? QualityPreset.High : r.Preset is QualityPreset.Custom ? QualityPreset.Balanced : r.Preset;
                if (targetCodecName is "vp9" or "av1" && !EncoderIsHardwareCandidate(codec, r))
                {
                    useBitrate = false;
                    crf = (targetCodecName, level) switch
                    {
                        ("vp9", QualityPreset.High) => 28,
                        ("vp9", QualityPreset.Balanced) => 33,
                        ("vp9", _) => 40,
                        (_, QualityPreset.High) => 26,
                        (_, QualityPreset.Balanced) => 32,
                        _ => 40,
                    };
                }
                videoBps = PlannedVideoBitrate(v, src, targetCodecName, level, outWidth, outHeight, outFps);
            }

            (videoEncoder, hw) = AddVideoEncoder(args, codec, r, useBitrate ? videoBps : null, crf, outFps, fmt.Id);
            if (!useBitrate) videoBps = 0;
            if (threads > 0 && !hw) args.Add("-threads", threads.ToString(Inv));

            var res = outHeight != v.DisplayHeight ? $"{outHeight}p" : $"{outWidth}×{outHeight}";
            summary.Add($"{CodecDisplay(codec)}{(hw ? " (hardware)" : "")} · {res}" + (videoBps > 0 ? $" · {FormatBitrate(videoBps)}" : crf is int c ? $" · quality {c}" : ""));
            notices.Add(new(NoticeCode.QualityLoss, NoticeSeverity.Info, "Video will be re-encoded",
                "Converting to a new video format compresses the picture again. Some quality loss is unavoidable; at the best quality settings it is very hard to see."));
        }

        // --- Audio encoding ----------------------------------------------------------------------
        long audioBps = 0;
        string? audioEncoder = null;
        if (audioStreams.Count > 0)
        {
            if (canCopyAudio)
            {
                args.Add("-c:a", "copy");
                audioEncoder = "copy";
                audioBps = audioStreams.Sum(a => a.BitRate ?? 128_000);
                summary.Add($"{Codecs.FriendlyAudioName(audioStreams[0].Codec)} audio (unchanged)");
            }
            else
            {
                var ac = opt.AudioCodec is AudioCodecChoice.Auto or AudioCodecChoice.Copy ? DefaultAudioCodecForVideo(fmt.Id) : opt.AudioCodec;
                if (!AllowedAudioInVideo[fmt.Id].Contains(ac))
                    throw new PlanException($"{fmt.DisplayName} can't contain {ac} audio.");
                var perTrack = PlannedAudioBitrateForVideo(r, audioStreams);
                audioEncoder = AddAudioEncoderForVideo(args, ac, perTrack);
                var maxChannels = audioStreams.Max(a => a.Channels);
                if (ac is AudioCodecChoice.Mp3 or AudioCodecChoice.Mp2 or AudioCodecChoice.Wma && maxChannels > 2)
                {
                    args.Add("-ac", "2");
                    notices.Add(new(NoticeCode.AudioDownmixed, NoticeSeverity.Warning, "Surround sound becomes stereo",
                        $"{fmt.DisplayName} audio supports two channels, so the {maxChannels}-channel soundtrack will be mixed down to stereo."));
                }
                else if (ac == AudioCodecChoice.Opus && maxChannels > 2)
                {
                    args.Add("-mapping_family", "1", "-af", "aformat=channel_layouts=7.1|5.1|5.0|quad|3.0|stereo|mono");
                }
                audioBps = ac == AudioCodecChoice.Flac ? 0 : perTrack * audioStreams.Count;
                summary.Add($"{AudioDisplay(ac)}" + (audioBps > 0 ? $" {FormatBitrate(perTrack)}" : ""));
            }
        }
        else
        {
            args.Add("-an");
        }
        if (subsKept == 0) args.Add("-sn");

        if (fmt.Id is "mp4" or "mov") args.Add("-movflags", "+faststart");
        if (fmt.Id == "avi" && videoEncoder == "mpeg4") args.Add("-tag:v", "XVID");
        args.Add("-f", fmt.Muxer);

        if (canCopyVideo && canCopyAudio)
            notices.Insert(0, new(NoticeCode.StreamCopy, NoticeSeverity.Info, "No quality loss",
                "The video and audio are copied as they are into the new container. This is fast and lossless."));

        SizeEstimate? estimate = null;
        if (durationSec > 0)
        {
            if (canCopyVideo)
            {
                var srcVideoShare = src.FileSize - (long)(src.AudioStreams.Sum(a => a.BitRate ?? 0) * durationSec / 8);
                var bytes = srcVideoShare + (long)(audioBps * durationSec / 8);
                estimate = new SizeEstimate((long)(bytes * 0.95), (long)(bytes * 1.03), "Streams copied without re-encoding");
            }
            else if (videoBps > 0)
            {
                var bytes = (videoBps + audioBps) * durationSec / 8 * 1.01;
                estimate = new SizeEstimate((long)(bytes * 0.85), (long)(bytes * 1.10), "Based on the planned bitrate and the video length");
            }
        }

        return new ConversionPlan
        {
            Arguments = [],
            OutputPath = "",
            ExpectedDuration = duration,
            Notices = notices,
            IsLossy = !canCopyVideo || (audioStreams.Count > 0 && !canCopyAudio),
            IsStreamCopy = canCopyVideo && (audioStreams.Count == 0 || canCopyAudio),
            VideoEncoder = videoEncoder,
            AudioEncoder = audioEncoder,
            UsesHardwareEncoder = hw,
            Estimate = estimate,
            SettingsSummary = string.Join(" · ", summary),
        };
    }

    private static VideoCodecChoice DefaultVideoCodec(string formatId) => formatId switch
    {
        "webm" => VideoCodecChoice.Vp9,
        "avi" => VideoCodecChoice.Mpeg4,
        "wmv" => VideoCodecChoice.Wmv,
        "mpeg" => VideoCodecChoice.Mpeg2,
        _ => VideoCodecChoice.H264,
    };

    private static AudioCodecChoice DefaultAudioCodecForVideo(string formatId) => formatId switch
    {
        "webm" => AudioCodecChoice.Opus,
        "avi" => AudioCodecChoice.Mp3,
        "wmv" => AudioCodecChoice.Wma,
        "mpeg" => AudioCodecChoice.Mp2,
        _ => AudioCodecChoice.Aac,
    };

    private static string CodecName(VideoCodecChoice c) => c switch
    {
        VideoCodecChoice.H264 => "h264",
        VideoCodecChoice.Hevc => "hevc",
        VideoCodecChoice.Av1 => "av1",
        VideoCodecChoice.Vp9 => "vp9",
        VideoCodecChoice.Vp8 => "vp8",
        VideoCodecChoice.Mpeg4 => "mpeg4",
        VideoCodecChoice.Wmv => "wmv2",
        VideoCodecChoice.Mpeg2 => "mpeg2video",
        _ => "h264",
    };

    public static string CodecDisplay(VideoCodecChoice c) => c switch
    {
        VideoCodecChoice.Auto => "Automatic",
        VideoCodecChoice.H264 => "H.264",
        VideoCodecChoice.Hevc => "HEVC (H.265)",
        VideoCodecChoice.Av1 => "AV1",
        VideoCodecChoice.Vp9 => "VP9",
        VideoCodecChoice.Vp8 => "VP8",
        VideoCodecChoice.Mpeg4 => "MPEG-4",
        VideoCodecChoice.Wmv => "Windows Media Video",
        VideoCodecChoice.Mpeg2 => "MPEG-2",
        _ => c.ToString(),
    };

    public static string AudioDisplay(AudioCodecChoice c) => c switch
    {
        AudioCodecChoice.Auto => "Automatic",
        AudioCodecChoice.Aac => "AAC",
        AudioCodecChoice.Mp3 => "MP3",
        AudioCodecChoice.Opus => "Opus",
        AudioCodecChoice.Vorbis => "Vorbis",
        AudioCodecChoice.Flac => "FLAC (lossless)",
        AudioCodecChoice.Wma => "WMA",
        AudioCodecChoice.Mp2 => "MP2",
        AudioCodecChoice.Copy => "Keep original",
        _ => c.ToString(),
    };

    private bool EncoderIsHardwareCandidate(VideoCodecChoice codec, ConversionRequest r) =>
        r.AllowHardwareAcceleration && codec == VideoCodecChoice.Av1 && encoders.FirstUsable("av1_nvenc", "av1_qsv", "av1_amf") is not null;

    private static long PlannedVideoBitrate(VideoStreamInfo v, MediaInfo src, string targetCodec, QualityPreset level, int w, int h, double fps)
    {
        var bpp = level switch { QualityPreset.High => 0.095, QualityPreset.Balanced => 0.060, _ => 0.035 };
        var efficiency = CodecEfficiency(targetCodec);
        var model = bpp * efficiency * w * h * Math.Clamp(fps, 1, 120);

        // Never plan more data than the source effectively has: re-encoding cannot add detail.
        var srcVideoBps = v.BitRate ?? (src.BitRate is long total ? total - src.AudioStreams.Sum(a => a.BitRate ?? 0) : null);
        if (srcVideoBps is long sb && sb > 0)
        {
            var pixelRatio = (double)w * h / Math.Max(1, v.DisplayWidth * v.DisplayHeight);
            var presetShare = level switch { QualityPreset.High => 1.0, QualityPreset.Balanced => 0.75, _ => 0.5 };
            var cap = sb * pixelRatio * (efficiency / CodecEfficiency(v.Codec)) * presetShare;
            model = Math.Min(model, cap);
        }
        return Math.Max(150_000, (long)model);
    }

    private static long PlannedAudioBitrateForVideo(ConversionRequest r, IReadOnlyList<AudioStreamInfo> streams)
    {
        if (r.Video.AudioBitrateKbps is int custom && r.Preset == QualityPreset.Custom) return custom * 1000L;
        if (r.Video.TargetSizeBytes is not null) return 96_000;
        var level = r.Preset is QualityPreset.Original or QualityPreset.Custom ? QualityPreset.High : r.Preset;
        long planned = level switch { QualityPreset.High => 192_000, QualityPreset.Balanced => 160_000, _ => 128_000 };
        var channels = streams.Count > 0 ? streams.Max(a => a.Channels) : 2;
        if (channels > 2) planned = Math.Min(512_000, planned * channels / 2);
        // Don't inflate an already-compressed source.
        var src = streams.FirstOrDefault();
        if (src is not null && !src.IsLossless && src.BitRate is long sb && sb > 0)
            planned = Math.Min(planned, Math.Max(64_000, sb));
        return planned;
    }

    private (string encoder, bool hardware) AddVideoEncoder(ArgsBuilder args, VideoCodecChoice codec, ConversionRequest r, long? bps, int? crf, double fps, string formatId)
    {
        var allowHw = r.AllowHardwareAcceleration;
        string? Pick(params string[] hwCandidates) => allowHw ? encoders.FirstUsable(hwCandidates) : null;

        string enc;
        switch (codec)
        {
            case VideoCodecChoice.H264:
                // H.264 and HEVC are patent-encumbered. Only encoders that carry a licence are used: the GPU
                // vendor's hardware encoder or Windows Media Foundation. The bundled OpenH264/Kvazaar builds are
                // deliberately never selected (Cisco's patent grant covers only Cisco-distributed binaries).
                enc = Pick("h264_nvenc", "h264_qsv", "h264_amf")
                      ?? encoders.FirstUsable("h264_mf")
                      ?? throw new PlanException("No licensed H.264 encoder is available on this PC. On Windows N editions, install the Media Feature Pack (Settings > Apps > Optional features), or choose WebM.");
                break;
            case VideoCodecChoice.Hevc:
                enc = Pick("hevc_nvenc", "hevc_qsv", "hevc_amf")
                      ?? encoders.FirstUsable("hevc_mf")
                      ?? throw new PlanException("No HEVC encoder is available on this PC. Install the HEVC Video Extensions from the Microsoft Store, or choose H.264.");
                break;
            case VideoCodecChoice.Av1:
                enc = Pick("av1_nvenc", "av1_qsv", "av1_amf")
                      ?? encoders.FirstUsable("libsvtav1", "libaom-av1")
                      ?? throw new PlanException("No AV1 encoder is available.");
                break;
            case VideoCodecChoice.Vp9: enc = "libvpx-vp9"; break;
            case VideoCodecChoice.Vp8: enc = "libvpx"; break;
            case VideoCodecChoice.Mpeg4: enc = "mpeg4"; break;
            case VideoCodecChoice.Wmv: enc = "wmv2"; break;
            case VideoCodecChoice.Mpeg2: enc = "mpeg2video"; break;
            default: throw new PlanException("Unsupported video codec.");
        }
        if (!encoders.IsUsable(enc)) throw new PlanException($"The {CodecDisplay(codec)} encoder isn't available in this build.");

        args.Add("-c:v", enc);
        var b = bps ?? 0;
        var maxrate = Kbps((long)(b * 1.5));
        var bufsize = Kbps(b * 2);

        switch (enc)
        {
            case "h264_amf" or "hevc_amf" or "av1_amf":
                args.Add("-usage", "transcoding", "-quality", "quality", "-rc", "vbr_peak", "-b:v", Kbps(b), "-maxrate", maxrate, "-bufsize", bufsize);
                break;
            case "h264_nvenc" or "hevc_nvenc" or "av1_nvenc":
                args.Add("-preset", "p5", "-rc", "vbr", "-b:v", Kbps(b), "-maxrate", maxrate, "-bufsize", bufsize);
                break;
            case "h264_qsv" or "hevc_qsv" or "av1_qsv":
                args.Add("-preset", "medium", "-b:v", Kbps(b), "-maxrate", maxrate);
                break;
            case "h264_mf" or "hevc_mf":
                args.Add("-rate_control", "pc_vbr", "-scenario", "archive", "-b:v", Kbps(b), "-maxrate", maxrate);
                break;
            case "libopenh264":
                args.Add("-rc_mode", "bitrate", "-b:v", Kbps(b), "-maxrate", maxrate);
                break;
            case "libkvazaar":
                args.Add("-b:v", Kbps(b));
                break;
            case "libsvtav1":
                if (crf is int c1) args.Add("-crf", c1.ToString(Inv), "-preset", "8");
                else args.Add("-b:v", Kbps(b), "-preset", "8");
                break;
            case "libaom-av1":
                if (crf is int c2) args.Add("-crf", c2.ToString(Inv), "-b:v", "0", "-cpu-used", "6", "-row-mt", "1");
                else args.Add("-b:v", Kbps(b), "-cpu-used", "6", "-row-mt", "1");
                break;
            case "libvpx-vp9":
                if (crf is int c3) args.Add("-crf", c3.ToString(Inv), "-b:v", "0");
                else args.Add("-b:v", Kbps(b), "-maxrate", maxrate);
                args.Add("-row-mt", "1", "-deadline", "good", "-cpu-used", "4");
                break;
            case "libvpx":
                args.Add("-b:v", Kbps(b), "-crf", "10", "-deadline", "good", "-cpu-used", "4");
                break;
            case "mpeg4" or "wmv2":
                args.Add("-b:v", Kbps(b), "-maxrate", maxrate, "-bufsize", bufsize);
                break;
            case "mpeg2video":
                args.Add("-b:v", Kbps(b), "-maxrate", maxrate, "-bufsize", Kbps(Math.Max(b * 2, 1_835_000)));
                break;
        }

        if (codec == VideoCodecChoice.Hevc && formatId is "mp4" or "mov") args.Add("-tag:v", "hvc1");
        // A keyframe every ~2 seconds keeps seeking responsive in players.
        args.Add("-g", Math.Max(12, (int)Math.Round(fps * 2)).ToString(Inv));
        return (enc, EncoderSupport.HardwareEncoders.Contains(enc));
    }

    private static string AddAudioEncoderForVideo(ArgsBuilder args, AudioCodecChoice codec, long bps)
    {
        switch (codec)
        {
            case AudioCodecChoice.Aac: args.Add("-c:a", "aac", "-b:a", Kbps(bps)); return "aac";
            case AudioCodecChoice.Mp3: args.Add("-c:a", "libmp3lame", "-b:a", Kbps(Math.Min(bps, 320_000))); return "libmp3lame";
            case AudioCodecChoice.Opus: args.Add("-c:a", "libopus", "-b:a", Kbps(bps)); return "libopus";
            case AudioCodecChoice.Vorbis: args.Add("-c:a", "libvorbis", "-b:a", Kbps(bps)); return "libvorbis";
            case AudioCodecChoice.Flac: args.Add("-c:a", "flac"); return "flac";
            case AudioCodecChoice.Wma: args.Add("-c:a", "wmav2", "-b:a", Kbps(Math.Min(bps, 320_000))); return "wmav2";
            case AudioCodecChoice.Mp2: args.Add("-c:a", "mp2", "-b:a", Kbps(Math.Clamp(bps, 128_000, 384_000))); return "mp2";
            default: throw new PlanException("Unsupported audio codec.");
        }
    }

    internal static string FormatSize(long bytes) => bytes switch
    {
        >= 1L << 30 => (bytes / (double)(1L << 30)).ToString("0.0#", Inv) + " GB",
        >= 1L << 20 => (bytes / (double)(1L << 20)).ToString("0.0", Inv) + " MB",
        >= 1L << 10 => (bytes / (double)(1L << 10)).ToString("0", Inv) + " KB",
        _ => bytes.ToString(Inv) + " bytes",
    };
}
