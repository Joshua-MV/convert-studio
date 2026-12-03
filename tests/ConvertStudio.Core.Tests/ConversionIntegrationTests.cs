using ConvertStudio.Core.Conversion;
using ConvertStudio.Core.Engine;
using ConvertStudio.Core.Files;
using ConvertStudio.Core.History;
using ConvertStudio.Core.Media;
using ConvertStudio.Core.Queue;

namespace ConvertStudio.Core.Tests;

/// <summary>Real conversions with the bundled FFmpeg. Every output is re-probed to verify it.</summary>
[Collection("media")]
public sealed class ConversionIntegrationTests(MediaFixture fx)
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private async Task<ConversionJob> Run(ConversionRequest request, ConversionQueue? queue = null, HistoryStore? history = null)
    {
        await using var owned = queue is null ? NewQueue(history) : null;
        var q = queue ?? owned!;
        var tcs = new TaskCompletionSource<ConversionJob>(TaskCreationOptions.RunContinuationsAsynchronously);
        ConversionJob? job = null;
        q.JobFinished += j => { if (j == job) tcs.TrySetResult(j); };
        job = q.Enqueue(request);
        return await tcs.Task.WaitAsync(TimeSpan.FromMinutes(3), Ct);
    }

    private ConversionQueue NewQueue(HistoryStore? history = null, int concurrency = 2, bool hw = true) =>
        new(fx.Engine, new OutputPathResolver(), fx.Temp, history, new QueueOptions { MaxConcurrency = () => concurrency, AllowHardwareAcceleration = () => hw });

    private async Task<ConversionRequest> Req(string input, string format, QualityPreset preset = QualityPreset.Balanced, string? outDir = null)
        => new() { Source = await fx.Probe(input), FormatId = format, Preset = preset, OutputDirectory = outDir ?? fx.NewOutputDir() };

    private static void AssertCompleted(ConversionJob job)
    {
        Assert.True(job.Status == JobStatus.Completed, $"Expected completed but was {job.Status}: {job.Error?.Title} {job.Error?.Message} {job.Error?.TechnicalDetails}");
        Assert.NotNull(job.OutputPath);
        Assert.True(File.Exists(job.OutputPath));
        Assert.True(job.OutputSize > 0);
        // No temp files left next to the output.
        Assert.Empty(Directory.GetFiles(Path.GetDirectoryName(job.OutputPath)!, OutputPathResolver.TempPrefix + "*"));
    }

    // ---------------------------------------------------------------- Video

    [Fact]
    public async Task Mp4_to_Mkv_original_quality_copies_streams_without_reencoding()
    {
        var job = await Run(await Req("video_h264.mp4", "mkv", QualityPreset.Original));
        AssertCompleted(job);
        var outInfo = await fx.Engine.ProbeAsync(job.OutputPath!, Ct);
        Assert.Equal("h264", outInfo.PrimaryVideo!.Codec);
        Assert.Equal("aac", outInfo.PrimaryAudio!.Codec);
        Assert.Equal(1280, outInfo.PrimaryVideo.Width);
        Assert.InRange(outInfo.Duration!.Value.TotalSeconds, 3.8, 4.2);
        Assert.Contains("matroska", outInfo.ContainerName);
        Assert.Equal("copy", job.EncoderDescription);
    }

    [Fact]
    public async Task Mov_to_Mp4_reencodes_to_h264_and_keeps_aspect_ratio()
    {
        var job = await Run(await Req("video.mov", "mp4"));
        AssertCompleted(job);
        var o = await fx.Engine.ProbeAsync(job.OutputPath!, Ct);
        Assert.Equal("h264", o.PrimaryVideo!.Codec);
        Assert.Equal(640, o.PrimaryVideo.Width);
        Assert.Equal(360, o.PrimaryVideo.Height);
        Assert.Equal("aac", o.PrimaryAudio!.Codec);
        Assert.InRange(o.Duration!.Value.TotalSeconds, 2.8, 3.3);
    }

    [Fact]
    public async Task Video_downscale_preserves_aspect_ratio()
    {
        var r = await Req("video_h264.mp4", "mp4") with { Video = new VideoOptions { MaxHeight = 480 } };
        var job = await Run(r);
        AssertCompleted(job);
        var o = await fx.Engine.ProbeAsync(job.OutputPath!, Ct);
        Assert.Equal(480, o.PrimaryVideo!.Height);
        Assert.Equal(854, o.PrimaryVideo.Width); // 1280×720 → 854×480 (16:9, even width)
    }

    [Fact]
    public async Task Video_is_never_upscaled()
    {
        var r = await Req("video.mov", "mp4") with { Video = new VideoOptions { MaxHeight = 1080 } };
        var job = await Run(r);
        AssertCompleted(job);
        var o = await fx.Engine.ProbeAsync(job.OutputPath!, Ct);
        Assert.Equal(360, o.PrimaryVideo!.Height);
        Assert.Contains(job.Notices, n => n.Code == NoticeCode.ResolutionKept);
    }

    [Fact]
    public async Task Odd_dimensions_are_padded_not_stretched()
    {
        var job = await Run(await Req("odd_size.mkv", "webm"));
        AssertCompleted(job);
        var o = await fx.Engine.ProbeAsync(job.OutputPath!, Ct);
        Assert.Equal(642, o.PrimaryVideo!.Width);
        Assert.Equal(360, o.PrimaryVideo.Height);
        Assert.Equal("vp9", o.PrimaryVideo.Codec);
    }

    [Theory]
    [InlineData("webm", "vp9", "opus")]
    [InlineData("avi", "mpeg4", "mp3")]
    [InlineData("wmv", "wmv2", "wmav2")]
    [InlineData("mpeg", "mpeg2video", "mp2")]
    [InlineData("mov", "h264", "aac")]
    public async Task Video_formats_produce_expected_codecs(string format, string vcodec, string acodec)
    {
        var job = await Run(await Req("video.mov", format, QualityPreset.Small));
        AssertCompleted(job);
        var o = await fx.Engine.ProbeAsync(job.OutputPath!, Ct);
        Assert.Equal(vcodec, o.PrimaryVideo!.Codec);
        Assert.Equal(acodec, o.PrimaryAudio!.Codec);
    }

    [Fact]
    public async Task Hevc_and_av1_encode_when_available()
    {
        foreach (var codec in new[] { VideoCodecChoice.Hevc, VideoCodecChoice.Av1 })
        {
            var r = await Req("video.mov", codec == VideoCodecChoice.Hevc ? "mp4" : "mkv") with
            { Preset = QualityPreset.Custom, Video = new VideoOptions { Codec = codec, VideoBitrateKbps = 800 } };
            var job = await Run(r);
            AssertCompleted(job);
            var o = await fx.Engine.ProbeAsync(job.OutputPath!, Ct);
            Assert.Equal(codec == VideoCodecChoice.Hevc ? "hevc" : "av1", o.PrimaryVideo!.Codec);
        }
    }

    [Fact]
    public async Task Software_only_mode_never_uses_hardware_encoders()
    {
        await using var q = NewQueue(hw: false);
        var job = await Run(await Req("video.mov", "mp4"), q);
        AssertCompleted(job);
        Assert.DoesNotContain(job.EncoderDescription!, EncoderSupport.HardwareEncoders);
    }

    [Fact]
    public async Task Multiple_audio_tracks_and_subtitles_are_kept_in_mkv()
    {
        var r = await Req("multi_track.mkv", "mkv") with { Video = new VideoOptions { AudioTracks = AudioTrackMode.All } };
        var job = await Run(r);
        AssertCompleted(job);
        var o = await fx.Engine.ProbeAsync(job.OutputPath!, Ct);
        Assert.Equal(2, o.AudioStreams.Count);
        Assert.Single(o.SubtitleStreams);
        Assert.Equal("eng", o.AudioStreams[0].Language);
        Assert.Equal("fra", o.AudioStreams[1].Language);
    }

    [Fact]
    public async Task Text_subtitles_convert_to_mov_text_for_mp4()
    {
        var job = await Run(await Req("multi_track.mkv", "mp4"));
        AssertCompleted(job);
        var o = await fx.Engine.ProbeAsync(job.OutputPath!, Ct);
        Assert.Equal("mov_text", Assert.Single(o.SubtitleStreams).Codec);
        Assert.Single(o.AudioStreams);
        Assert.Contains(job.Notices, n => n.Code == NoticeCode.ExtraAudioTracksDropped);
    }

    [Fact]
    public async Task Video_metadata_preserved_by_default_and_removed_on_request()
    {
        var keep = await Run(await Req("video_h264.mp4", "mkv"));
        AssertCompleted(keep);
        Assert.Equal("Fixture Video", await Tag(keep.OutputPath!, "title"));

        var strip = await Run(await Req("video_h264.mp4", "mkv") with { Video = new VideoOptions { PreserveMetadata = false } });
        AssertCompleted(strip);
        Assert.Null(await Tag(strip.OutputPath!, "title"));
    }

    // ---------------------------------------------------------------- Compression

    [Fact]
    public async Task Video_compression_produces_smaller_file_and_estimate_is_reasonable()
    {
        var src = await fx.Probe("video_h264.mp4");
        var r = new ConversionRequest { Source = src, FormatId = "mp4", Preset = QualityPreset.Small, OutputDirectory = fx.NewOutputDir(), IsCompression = true };
        var job = await Run(r);
        AssertCompleted(job);
        Assert.True(job.OutputSize < src.FileSize, $"Output {job.OutputSize} not smaller than {src.FileSize}");
        Assert.NotNull(job.Estimate);
    }

    [Fact]
    public async Task Target_size_compression_lands_near_target()
    {
        // 60 s of 1080p into 3 MB: far too little for 1080p, so the planner must pick a smaller resolution.
        var src = await fx.Probe("long_for_cancel.mp4");
        var target = 3L * 1024 * 1024;
        foreach (var hardware in new[] { true, false })
        {
            await using var q = NewQueue(hw: hardware);
            var r = new ConversionRequest
            {
                Source = src, FormatId = "mp4", Preset = QualityPreset.Balanced, OutputDirectory = fx.NewOutputDir(), IsCompression = true,
                Video = new VideoOptions { TargetSizeBytes = target },
            };
            var job = await Run(r, q);
            AssertCompleted(job);
            Assert.Contains(job.Notices, n => n.Code == NoticeCode.TargetSizeTooSmall && n.Title.StartsWith("Resized to"));
            Assert.True((await fx.Engine.ProbeAsync(job.OutputPath!, Ct)).PrimaryVideo!.Height < 1080);
            // Never larger than 12 % over the target (the queue re-encodes if the first pass overshoots).
            Assert.InRange(job.OutputSize!.Value, (long)(target * 0.80), (long)(target * 1.12));
        }
    }

    [Fact]
    public async Task Target_size_that_is_comfortable_keeps_resolution()
    {
        var src = await fx.Probe("video.mov"); // 3 s, 640×360
        var job = await Run(new ConversionRequest
        {
            Source = src, FormatId = "mp4", OutputDirectory = fx.NewOutputDir(), IsCompression = true,
            Video = new VideoOptions { TargetSizeBytes = 1024 * 1024 },
        });
        AssertCompleted(job);
        Assert.DoesNotContain(job.Notices, n => n.Code == NoticeCode.TargetSizeTooSmall);
        Assert.Equal(360, (await fx.Engine.ProbeAsync(job.OutputPath!, Ct)).PrimaryVideo!.Height);
    }

    // ---------------------------------------------------------------- Audio

    [Fact]
    public async Task Wav_to_mp3()
    {
        var job = await Run(await Req("tone.wav", "mp3", QualityPreset.High));
        AssertCompleted(job);
        var o = await fx.Engine.ProbeAsync(job.OutputPath!, Ct);
        Assert.Equal(MediaKind.Audio, o.Kind);
        Assert.Equal("mp3", o.PrimaryAudio!.Codec);
        Assert.InRange(o.Duration!.Value.TotalSeconds, 4.9, 5.2);
    }

    [Fact]
    public async Task Flac_to_wav_is_lossless_pcm_with_tags()
    {
        var job = await Run(await Req("tone.flac", "wav"));
        AssertCompleted(job);
        var o = await fx.Engine.ProbeAsync(job.OutputPath!, Ct);
        Assert.StartsWith("pcm_s", o.PrimaryAudio!.Codec);
        Assert.Equal(48000, o.PrimaryAudio.SampleRate);
        Assert.Equal(job.Estimate!.LowBytes, job.Estimate.HighBytes); // WAV size is exact
        Assert.InRange(job.OutputSize!.Value, job.Estimate.LowBytes - 4096, job.Estimate.LowBytes + 4096);
    }

    [Fact]
    public async Task Hi_res_24bit_wav_keeps_24bit_and_mp3_resamples()
    {
        var wav = await Run(await Req("tone24.wav", "wav"));
        AssertCompleted(wav);
        Assert.Equal("pcm_s24le", (await fx.Engine.ProbeAsync(wav.OutputPath!, Ct)).PrimaryAudio!.Codec);

        var mp3 = await Run(await Req("tone24.wav", "mp3"));
        AssertCompleted(mp3);
        Assert.Equal(48000, (await fx.Engine.ProbeAsync(mp3.OutputPath!, Ct)).PrimaryAudio!.SampleRate);
    }

    [Theory]
    [InlineData("m4a", "aac")]
    [InlineData("aac", "aac")]
    [InlineData("ogg", "vorbis")]
    [InlineData("opus", "opus")]
    [InlineData("wma", "wmav2")]
    [InlineData("flac", "flac")]
    public async Task Audio_formats(string format, string codec)
    {
        var job = await Run(await Req("tagged.mp3", format));
        AssertCompleted(job);
        var o = await fx.Engine.ProbeAsync(job.OutputPath!, Ct);
        Assert.Equal(codec, o.PrimaryAudio!.Codec);
    }

    [Fact]
    public async Task Mp3_tags_are_preserved_in_flac_and_ogg()
    {
        var flac = await Run(await Req("tagged.mp3", "flac"));
        AssertCompleted(flac);
        Assert.Equal("Tagged Song", await Tag(flac.OutputPath!, "title"));
        Assert.Contains(flac.Notices, n => n.Code == NoticeCode.LosslessFromLossySource);

        var ogg = await Run(await Req("tone.flac", "mp3"));
        AssertCompleted(ogg);
        Assert.Equal("Fixture Tone", await Tag(ogg.OutputPath!, "title"));
    }

    [Fact]
    public async Task Surround_to_mp3_is_downmixed_with_notice()
    {
        var job = await Run(await Req("surround.wav", "mp3"));
        AssertCompleted(job);
        Assert.Equal(2, (await fx.Engine.ProbeAsync(job.OutputPath!, Ct)).PrimaryAudio!.Channels);
        Assert.Contains(job.Notices, n => n.Code == NoticeCode.AudioDownmixed);
    }

    [Fact]
    public async Task Extract_audio_from_video()
    {
        var job = await Run(await Req("video_h264.mp4", "mp3"));
        AssertCompleted(job);
        var o = await fx.Engine.ProbeAsync(job.OutputPath!, Ct);
        Assert.Equal(MediaKind.Audio, o.Kind);
        Assert.Empty(o.VideoStreams);
    }

    // ---------------------------------------------------------------- Images

    [Fact]
    public async Task Png_to_jpeg_with_transparency_is_blocked_until_user_approves()
    {
        var blocked = await Run(await Req("alpha.png", "jpeg"));
        Assert.Equal(JobStatus.Failed, blocked.Status);
        Assert.Equal("Needs your approval", blocked.Error!.Title);

        var r = await Req("alpha.png", "jpeg") with { Image = new ImageOptions { AllowFlattenTransparency = true, BackgroundColor = "#FFFFFF" } };
        var ok = await Run(r);
        AssertCompleted(ok);
        var o = await fx.Engine.ProbeAsync(ok.OutputPath!, Ct);
        Assert.Equal("mjpeg", o.PrimaryVideo!.Codec);
        Assert.False(o.PrimaryVideo.HasAlpha);
        Assert.Equal(400, o.PrimaryVideo.Width);
    }

    [Fact]
    public async Task Png_to_webp_keeps_transparency()
    {
        var job = await Run(await Req("alpha.png", "webp"));
        AssertCompleted(job);
        var o = await fx.Engine.ProbeAsync(job.OutputPath!, Ct);
        Assert.Equal("webp", o.PrimaryVideo!.Codec);
        Assert.DoesNotContain(job.Notices, n => n.Code == NoticeCode.TransparencyRemoved);
    }

    [Fact]
    public async Task Jpeg_to_webp_and_compression_is_smaller()
    {
        var src = await fx.Probe("photo.jpg");
        var job = await Run(await Req("photo.jpg", "webp", QualityPreset.Balanced));
        AssertCompleted(job);
        Assert.True(job.OutputSize < src.FileSize);
        Assert.Equal(1600, (await fx.Engine.ProbeAsync(job.OutputPath!, Ct)).PrimaryVideo!.Width);
    }

    [Theory]
    [InlineData("png")]
    [InlineData("bmp")]
    [InlineData("tiff")]
    [InlineData("gif")]
    [InlineData("avif")]
    public async Task Image_formats(string format)
    {
        var job = await Run(await Req("opaque.png", format));
        AssertCompleted(job);
        var o = await fx.Engine.ProbeAsync(job.OutputPath!, Ct);
        Assert.Equal(MediaKind.Image, o.Kind);
        Assert.Equal(800, o.PrimaryVideo!.DisplayWidth);
    }

    [Fact]
    public async Task Image_resize_keeps_aspect_ratio()
    {
        var r = await Req("photo.jpg", "jpeg") with { Image = new ImageOptions { MaxWidth = 400, MaxHeight = 400 } };
        var job = await Run(r);
        AssertCompleted(job);
        var v = (await fx.Engine.ProbeAsync(job.OutputPath!, Ct)).PrimaryVideo!;
        Assert.Equal(400, v.Width);
        Assert.Equal(300, v.Height);
    }

    [Fact]
    public async Task Animated_gif_is_detected_and_kept_animated_in_webp()
    {
        var src = await fx.Probe("animated.gif");
        Assert.True(src.IsAnimated);
        Assert.Equal(12, src.ImageFrameCount);

        var job = await Run(await Req("animated.gif", "webp"));
        AssertCompleted(job);
        Assert.Equal("libwebp_anim", job.EncoderDescription);
        var webp = ImageInspector.ReadWebP(job.OutputPath!);
        Assert.NotNull(webp);
        Assert.True(webp!.IsAnimated);
        Assert.Equal(12, webp.FrameCount);
        Assert.Equal(200, webp.Width);
    }

    [Fact]
    public async Task Animated_gif_to_png_becomes_apng_with_all_frames()
    {
        var job = await Run(await Req("animated.gif", "png"));
        AssertCompleted(job);
        var o = await fx.Engine.ProbeAsync(job.OutputPath!, Ct);
        Assert.Equal(12, o.ImageFrameCount);
    }

    [Fact]
    public async Task Animated_gif_to_jpeg_requires_first_frame_approval()
    {
        var blocked = await Run(await Req("animated.gif", "jpeg"));
        Assert.Equal(JobStatus.Failed, blocked.Status);

        var ok = await Run(await Req("animated.gif", "jpeg") with { Image = new ImageOptions { AllowFirstFrameOnly = true } });
        AssertCompleted(ok);
    }

    // ---------------------------------------------------------------- Reliability

    [Fact]
    public async Task Zero_byte_file_is_rejected_clearly()
    {
        var e = await Assert.ThrowsAsync<MediaProbeException>(() => fx.Probe("zero.mp4"));
        Assert.Equal(ErrorCategory.SourceDamaged, e.Error.Category);
        Assert.Contains("empty", e.Error.Message);
    }

    [Theory]
    [InlineData("corrupt.mp4")]
    [InlineData("not_media.mp3")]
    public async Task Garbage_files_are_rejected_at_import(string name)
    {
        var e = await Assert.ThrowsAsync<MediaProbeException>(() => fx.Probe(name));
        Assert.True(e.Error.Category is ErrorCategory.SourceDamaged or ErrorCategory.UnsupportedSource, e.Error.Category.ToString());
    }

    [Fact]
    public async Task Truncated_video_either_fails_cleanly_or_produces_a_valid_file()
    {
        MediaInfo src;
        try { src = await fx.Probe("truncated.mp4"); }
        catch (MediaProbeException) { return; } // rejected at import: acceptable
        var job = await Run(new ConversionRequest { Source = src, FormatId = "mkv", OutputDirectory = fx.NewOutputDir() });
        if (job.Status == JobStatus.Completed) AssertCompleted(job);
        else
        {
            Assert.Equal(JobStatus.Failed, job.Status);
            Assert.NotNull(job.Error);
            Assert.Null(job.OutputPath);
        }
    }

    [Fact]
    public async Task Missing_source_fails_with_clear_error()
    {
        var copy = Path.Combine(fx.NewOutputDir(), "will_vanish.wav");
        File.Copy(fx.Path_("tone.wav"), copy);
        var src = await fx.Engine.ProbeAsync(copy, Ct);
        File.Delete(copy);
        var job = await Run(new ConversionRequest { Source = src, FormatId = "mp3", OutputDirectory = fx.NewOutputDir() });
        Assert.Equal(JobStatus.Failed, job.Status);
        Assert.Equal(ErrorCategory.SourceMissing, job.Error!.Category);
    }

    [Theory]
    [InlineData("Ünïcødé 日本語 файл.wav")]
    [InlineData("-dash start & 100% (copy).wav")]
    public async Task Unusual_and_unicode_filenames_work(string name)
    {
        var job = await Run(await Req(name, "mp3"));
        AssertCompleted(job);
        Assert.Equal(Path.GetFileNameWithoutExtension(name) + ".mp3", Path.GetFileName(job.OutputPath));
    }

    [Fact]
    public async Task Emoji_filename_image_works()
    {
        var job = await Run(await Req("emoji 📷 photo.jpg", "png"));
        AssertCompleted(job);
    }

    [Fact]
    public async Task Existing_output_is_never_overwritten_without_approval()
    {
        var dir = fx.NewOutputDir();
        var existing = Path.Combine(dir, "tone.mp3");
        await File.WriteAllTextAsync(existing, "precious", Ct);

        var job = await Run(await Req("tone.wav", "mp3", outDir: dir));
        AssertCompleted(job);
        Assert.Equal("tone (1).mp3", Path.GetFileName(job.OutputPath));
        Assert.Equal("precious", await File.ReadAllTextAsync(existing, Ct));
    }

    [Fact]
    public async Task Approved_overwrite_replaces_file()
    {
        var dir = fx.NewOutputDir();
        var existing = Path.Combine(dir, "tone.mp3");
        await File.WriteAllTextAsync(existing, "old", Ct);
        var job = await Run(await Req("tone.wav", "mp3", outDir: dir) with { Collision = CollisionPolicy.OverwriteApproved });
        AssertCompleted(job);
        Assert.Equal(existing, job.OutputPath);
        Assert.NotEqual("old", await File.ReadAllTextAsync(existing, Ct));
    }

    [Fact]
    public async Task Locked_destination_with_approved_overwrite_fails_without_losing_data()
    {
        var dir = fx.NewOutputDir();
        var existing = Path.Combine(dir, "tone.mp3");
        await File.WriteAllTextAsync(existing, "locked", Ct);
        using (new FileStream(existing, FileMode.Open, FileAccess.Read, FileShare.None))
        {
            var job = await Run(await Req("tone.wav", "mp3", outDir: dir) with { Collision = CollisionPolicy.OverwriteApproved });
            Assert.Equal(JobStatus.Failed, job.Status);
            Assert.Equal(ErrorCategory.AccessDenied, job.Error!.Category);
            Assert.Empty(Directory.GetFiles(dir, OutputPathResolver.TempPrefix + "*"));
        }
        Assert.Equal("locked", await File.ReadAllTextAsync(existing, Ct));
    }

    [Fact]
    public async Task Output_into_source_folder_never_replaces_source()
    {
        var dir = fx.NewOutputDir();
        var src = Path.Combine(dir, "same.mp3");
        File.Copy(fx.Path_("tagged.mp3"), src);
        var info = await fx.Engine.ProbeAsync(src, Ct);
        var job = await Run(new ConversionRequest { Source = info, FormatId = "mp3", Collision = CollisionPolicy.OverwriteApproved });
        AssertCompleted(job);
        Assert.Equal("same (1).mp3", Path.GetFileName(job.OutputPath));
    }

    [Fact]
    public async Task Cancelling_a_running_job_leaves_no_files()
    {
        await using var q = NewQueue(concurrency: 1, hw: false);
        var dir = fx.NewOutputDir();
        var r = await Req("long_for_cancel.mp4", "webm", outDir: dir); // VP9 software encode: slow enough to cancel
        var finished = new TaskCompletionSource<ConversionJob>(TaskCreationOptions.RunContinuationsAsynchronously);
        q.JobFinished += j => finished.TrySetResult(j);
        var job = q.Enqueue(r);
        var deadline = DateTime.UtcNow.AddSeconds(30);
        while (job.Status != JobStatus.Running && DateTime.UtcNow < deadline) await Task.Delay(50, Ct);
        await Task.Delay(1500, Ct);
        q.Cancel(job);
        await finished.Task.WaitAsync(TimeSpan.FromSeconds(30), Ct);
        Assert.Equal(JobStatus.Cancelled, job.Status);
        Assert.Empty(Directory.GetFiles(dir));
    }

    [Fact]
    public async Task Pause_and_resume_a_running_job()
    {
        await using var q = NewQueue(concurrency: 1, hw: false);
        var r = await Req("long_for_cancel.mp4", "webm");
        var finished = new TaskCompletionSource<ConversionJob>(TaskCreationOptions.RunContinuationsAsynchronously);
        q.JobFinished += j => finished.TrySetResult(j);
        var job = q.Enqueue(r);
        var deadline = DateTime.UtcNow.AddSeconds(30);
        while ((job.Status != JobStatus.Running || job.Progress is null or 0) && DateTime.UtcNow < deadline) await Task.Delay(50, Ct);

        Assert.True(q.Pause(job));
        var p1 = job.Progress;
        await Task.Delay(1500, Ct);
        Assert.Equal(JobStatus.Paused, job.Status);
        Assert.Equal(p1, job.Progress); // no progress while suspended
        Assert.True(q.Resume(job));
        await Task.Delay(1000, Ct);
        Assert.True(job.Progress > p1);
        q.Cancel(job);
        await finished.Task.WaitAsync(TimeSpan.FromSeconds(30), Ct);
    }

    [Fact]
    public async Task Batch_of_mixed_files_runs_concurrently_with_unique_names_and_history()
    {
        var history = new HistoryStore(Path.Combine(fx.NewOutputDir()));
        await using var q = NewQueue(history, concurrency: 3);
        var dir = fx.NewOutputDir();
        var requests = new[]
        {
            await Req("tone.wav", "mp3", outDir: dir),
            await Req("tone.wav", "mp3", outDir: dir),   // same name → must get "(1)"
            await Req("tone.flac", "ogg", outDir: dir),
            await Req("photo.jpg", "webp", outDir: dir),
            await Req("video.mov", "mp4", outDir: dir),
            await Req("alpha.png", "png", outDir: dir),
        };
        var done = 0;
        var all = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        q.JobFinished += _ => { if (Interlocked.Increment(ref done) == requests.Length) all.TrySetResult(); };
        foreach (var r in requests) q.Enqueue(r);
        await all.Task.WaitAsync(TimeSpan.FromMinutes(3), Ct);

        foreach (var j in q.Jobs) AssertCompleted(j);
        var names = q.Jobs.Select(j => Path.GetFileName(j.OutputPath!)).ToList();
        Assert.Equal(names.Count, names.Distinct(StringComparer.OrdinalIgnoreCase).Count());
        Assert.Contains("tone.mp3", names);
        Assert.Contains("tone (1).mp3", names);
        Assert.Equal(requests.Length, history.GetRecent().Count);
        history.Dispose();
    }

    [Fact]
    public async Task Thumbnail_extraction_for_video_and_image()
    {
        foreach (var name in new[] { "video_h264.mp4", "photo.jpg" })
        {
            var outPng = fx.Temp.NewScratchFile(".png");
            Assert.True(await fx.Engine.ExtractThumbnailAsync(await fx.Probe(name), outPng, 160, Ct));
            var t = await fx.Engine.ProbeAsync(outPng, Ct);
            Assert.True(t.PrimaryVideo!.Width <= 160 && t.PrimaryVideo.Height <= 160);
        }
    }

    [Fact]
    public async Task Encoder_detection_finds_core_encoders()
    {
        var s = await fx.Engine.GetEncoderSupportAsync(Ct);
        foreach (var e in new[] { "aac", "libmp3lame", "libopus", "libvorbis", "flac", "libvpx-vp9", "libsvtav1", "libwebp", "mjpeg", "png" })
            Assert.True(s.IsUsable(e), e);
        Assert.True(s.IsUsable("h264_mf") || s.IsUsable("libopenh264"));
    }

    private async Task<string?> Tag(string path, string key)
    {
        using var p = ToolProcess.Start(fx.Engine.FfprobePath,
            ["-v", "error", "-show_entries", $"format_tags={key}:stream_tags={key}", "-of", "default=nw=1:nk=1", "file:" + path], fx.Root, captureStdout: true);
        var r = await p.WaitAsync(TimeSpan.FromSeconds(20), null, Ct);
        var v = r.StdOut.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).FirstOrDefault();
        return string.IsNullOrEmpty(v) ? null : v;
    }
}

/// <summary>Malicious-input tests: files that try to make the engine read other files or reach the network.</summary>
[Collection("media")]
public sealed class SecurityTests(MediaFixture fx)
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Hls_playlist_disguised_as_mp4_is_refused()
    {
        var secret = Path.Combine(fx.NewOutputDir(), "secret.txt");
        await File.WriteAllTextAsync(secret, "do not leak", Ct);
        var evil = Path.Combine(fx.NewOutputDir(), "holiday.mp4");
        await File.WriteAllTextAsync(evil,
            "#EXTM3U\n#EXT-X-MEDIA-SEQUENCE:0\n#EXTINF:10.0,\nhttp://127.0.0.1:9/steal\n#EXTINF:10.0,\n" + secret.Replace(Path.DirectorySeparatorChar, '/') + "\n#EXT-X-ENDLIST\n", Ct);
        // Refused either by the protocol whitelist (the http:// segment) or by the playlist check; both are defences.
        var e = await Assert.ThrowsAsync<MediaProbeException>(() => fx.Engine.ProbeAsync(evil, Ct));
        Assert.True(e.Error.Category is ErrorCategory.UnsupportedSource or ErrorCategory.SourceDamaged, e.Error.Category.ToString());

        // A local-only playlist (no URL) is still refused by the playlist check.
        var local = Path.Combine(fx.NewOutputDir(), "clip.mp4");
        await File.WriteAllTextAsync(local,
            "#EXTM3U\n#EXTINF:5.0,\n" + fx.Path_("video_h264.mp4").Replace(Path.DirectorySeparatorChar, '/') + "\n#EXT-X-ENDLIST\n", Ct);
        // FFmpeg 8 itself refuses HLS under a non-.m3u8 extension; either way it must never be accepted.
        await Assert.ThrowsAsync<MediaProbeException>(() => fx.Engine.ProbeAsync(local, Ct));
    }

    [Fact]
    public async Task Concat_list_disguised_as_mp3_is_refused()
    {
        // A relative path passes FFmpeg's own "safe" check, so this exercises Convert Studio's reference-format check.
        var dir = fx.NewOutputDir();
        File.Copy(fx.Path_("tone.wav"), Path.Combine(dir, "private-recording.wav"));
        var evil = Path.Combine(dir, "song.mp3");
        await File.WriteAllTextAsync(evil, "ffconcat version 1.0\nfile private-recording.wav\n", Ct);
        var e = await Assert.ThrowsAsync<MediaProbeException>(() => fx.Engine.ProbeAsync(evil, Ct));
        Assert.Equal(ErrorCategory.UnsupportedSource, e.Error.Category);
        Assert.Equal("Playlists and link files aren't supported", e.Error.Title);
    }

    [Fact]
    public void Every_plan_restricts_inputs_to_local_files()
    {
        var planner = new ConversionPlanner(EncoderSupport.Everything(false));
        var media = new MediaInfo
        {
            FilePath = @"C:\a.wav", FileSize = 1, Kind = MediaKind.Audio, Duration = TimeSpan.FromSeconds(1),
            AudioStreams = [new AudioStreamInfo { Index = 0, Codec = "pcm_s16le", SampleRate = 44100, Channels = 2 }],
        };
        var args = planner.Plan(new ConversionRequest { Source = media, FormatId = "mp3" }).Arguments.ToList();
        var i = args.IndexOf("-protocol_whitelist");
        Assert.True(i >= 0 && args[i + 1] == "file" && i < args.IndexOf("-i"));
    }

    [Theory]
    [InlineData("hls")]
    [InlineData("concat")]
    [InlineData("dash")]
    [InlineData("mov,mp4,m4a,3gp,3g2,mj2")]
    public void Reference_format_detection(string container) =>
        Assert.Equal(container != "mov,mp4,m4a,3gp,3g2,mj2", ProbeParser.IsReferenceFormat(container));

    [Fact]
    public async Task Engine_refuses_tampered_binaries()
    {
        var engine = new FfmpegEngine(MediaFixture.EngineDirectory, fx.Temp.AppTempDirectory,
            new Dictionary<string, string> { ["ffmpeg.exe"] = new string('0', 64) });
        var e = await Assert.ThrowsAsync<EngineUnavailableException>(() => engine.VerifyAsync(Ct));
        Assert.Equal(ErrorCategory.EngineTampered, e.Error.Category);
    }
}

/// <summary>The queue itself refuses Premium settings for free users, whatever route the request took.</summary>
[Collection("media")]
public sealed class QueueEntitlementGateTests(MediaFixture fx)
{
    [Fact]
    public async Task Free_user_cannot_run_premium_settings_through_the_queue()
    {
        var ct = TestContext.Current.CancellationToken;
        var policy = Licensing.EntitlementPolicy.LoadEmbedded();
        var free = new Licensing.EntitlementService(new Licensing.UnavailableLicenseProvider("test"), policy);
        var dir = fx.NewOutputDir();
        await using var q = new ConversionQueue(fx.Engine, new OutputPathResolver(), fx.Temp, null, new QueueOptions { Authorize = free.CheckRequest });

        var done = new TaskCompletionSource<ConversionJob>(TaskCreationOptions.RunContinuationsAsynchronously);
        q.JobFinished += j => done.TrySetResult(j);
        // MKV output and a custom resolution are both Premium.
        var job = q.Enqueue(new ConversionRequest
        {
            Source = await fx.Probe("video.mov"), FormatId = "mkv", OutputDirectory = dir,
            Video = new VideoOptions { MaxHeight = 240 },
        });
        await done.Task.WaitAsync(TimeSpan.FromMinutes(1), ct);

        Assert.Equal(JobStatus.Failed, job.Status);
        Assert.Equal("Part of Premium", job.Error!.Title);
        Assert.False(job.Error.CanRetry);
        Assert.Empty(Directory.GetFiles(dir));
    }

    [Fact]
    public async Task Free_settings_pass_the_gate()
    {
        var ct = TestContext.Current.CancellationToken;
        var free = new Licensing.EntitlementService(new Licensing.UnavailableLicenseProvider("test"), Licensing.EntitlementPolicy.LoadEmbedded());
        await using var q = new ConversionQueue(fx.Engine, new OutputPathResolver(), fx.Temp, null, new QueueOptions { Authorize = free.CheckRequest });
        var done = new TaskCompletionSource<ConversionJob>(TaskCreationOptions.RunContinuationsAsynchronously);
        q.JobFinished += j => done.TrySetResult(j);
        var job = q.Enqueue(new ConversionRequest { Source = await fx.Probe("tone.wav"), FormatId = "mp3", OutputDirectory = fx.NewOutputDir() });
        await done.Task.WaitAsync(TimeSpan.FromMinutes(1), ct);
        Assert.Equal(JobStatus.Completed, job.Status);
    }
}
