using ConvertStudio.Core.Conversion;
using ConvertStudio.Core.Engine;
using ConvertStudio.Core.Files;
using ConvertStudio.Core.History;
using ConvertStudio.Core.Licensing;
using ConvertStudio.Core.Media;
using ConvertStudio.Core.Reports;
using ConvertStudio.Core.Settings;

namespace ConvertStudio.Core.Tests;

public sealed class FileNameTests
{
    [Theory]
    [InlineData("holiday", "holiday")]
    [InlineData("a/b\\c:d*e?f\"g<h>i|j", "a_b_c_d_e_f_g_h_i_j")]
    [InlineData("CON", "_CON")]
    [InlineData("nul.backup", "_nul.backup")]
    [InlineData("trailing dots...", "trailing dots")]
    [InlineData("..", "Converted")]
    [InlineData("   ", "Converted")]
    [InlineData("tab\there", "tab_here")]
    [InlineData("日本語", "日本語")]
    public void Sanitize(string input, string expected) => Assert.Equal(expected, FileNames.SanitizeBaseName(input));

    [Fact]
    public void Sanitize_truncates_long_names() => Assert.True(FileNames.SanitizeBaseName(new string('x', 400)).Length <= FileNames.MaxBaseNameLength);

    [Fact]
    public void Redact_removes_profile_path()
    {
        var profile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        Assert.DoesNotContain(profile, FileNames.Redact(Path.Combine(profile, "Videos", "x.mp4")), StringComparison.OrdinalIgnoreCase);
    }
}

public sealed class OutputPathTests : IDisposable
{
    private readonly string _dir = Directory.CreateTempSubdirectory("cs-paths").FullName;

    [Fact]
    public void Reserve_avoids_existing_files_and_other_reservations()
    {
        var r = new OutputPathResolver();
        File.WriteAllText(Path.Combine(_dir, "clip.mp4"), "x");
        var a = r.Reserve(Path.Combine(_dir, "clip.mov"), _dir, null, ".mp4", false);
        var b = r.Reserve(Path.Combine(_dir, "clip.mov"), _dir, null, ".mp4", false);
        Assert.Equal("clip (1).mp4", Path.GetFileName(a.FinalPath));
        Assert.Equal("clip (2).mp4", Path.GetFileName(b.FinalPath));
        Assert.False(a.WillOverwrite);
        Assert.StartsWith(OutputPathResolver.TempPrefix, Path.GetFileName(a.TempPath));
        Assert.True(TempFileManager.IsOwnTempName(a.TempPath));
    }

    [Fact]
    public void Overwrite_only_with_approval_and_never_the_source()
    {
        var r = new OutputPathResolver();
        var src = Path.Combine(_dir, "song.mp3");
        File.WriteAllText(src, "x");
        var t = r.Reserve(src, _dir, null, ".mp3", overwriteApproved: true);
        Assert.Equal("song (1).mp3", Path.GetFileName(t.FinalPath));

        File.WriteAllText(Path.Combine(_dir, "other.wav"), "x");
        var t2 = r.Reserve(Path.Combine(_dir, "a.flac"), _dir, "other", ".wav", overwriteApproved: true);
        Assert.True(t2.WillOverwrite);
        Assert.Equal("other.wav", Path.GetFileName(t2.FinalPath));
    }

    [Theory]
    [InlineData("..\\..\\escape")]
    [InlineData("../escape")]
    [InlineData("C:\\Windows\\evil")]
    public void Crafted_names_cannot_escape_the_folder(string baseName)
    {
        var t = new OutputPathResolver().Reserve(Path.Combine(_dir, "x.wav"), _dir, baseName, ".mp3", false);
        Assert.Equal(Path.GetFullPath(_dir), Path.GetDirectoryName(t.FinalPath));
    }

    [Fact]
    public void Missing_or_device_destinations_are_rejected()
    {
        Assert.Throws<OutputPathException>(() => OutputPathResolver.ValidateDirectory(Path.Combine(_dir, "nope")));
        Assert.Throws<OutputPathException>(() => OutputPathResolver.ValidateDirectory(@"\\.\PhysicalDrive0"));
        Assert.Throws<OutputPathException>(() => OutputPathResolver.ValidateDirectory(""));
    }

    public void Dispose() => Directory.Delete(_dir, true);
}

public sealed class TempFileTests : IDisposable
{
    private readonly string _dir = Directory.CreateTempSubdirectory("cs-temp").FullName;

    [Fact]
    public void Cleanup_deletes_only_own_temp_files()
    {
        var mgr = new TempFileManager(_dir);
        var victim = Path.Combine(_dir, "important.docx");
        File.WriteAllText(victim, "keep me");
        var own = Path.Combine(_dir, $"{OutputPathResolver.TempPrefix}{Guid.NewGuid():N}{OutputPathResolver.TempSuffix}");
        File.WriteAllText(own, "partial");
        mgr.Register(own);

        Assert.Throws<ArgumentException>(() => mgr.Register(victim));
        Assert.False(mgr.TryDeleteOwnTemp(victim));

        Assert.Equal(1, mgr.CleanupAbandoned(TimeSpan.FromDays(1)));
        Assert.False(File.Exists(own));
        Assert.True(File.Exists(victim));
    }

    public void Dispose() => Directory.Delete(_dir, true);
}

public sealed class ProgressParserTests
{
    [Fact]
    public void Parses_blocks_and_computes_fraction()
    {
        var p = new ProgressParser();
        Assert.Null(p.Feed("frame=120"));
        Assert.Null(p.Feed("out_time_us=4000000"));
        Assert.Null(p.Feed("speed=2.5x"));
        var s = p.Feed("progress=continue");
        Assert.NotNull(s);
        Assert.Equal(TimeSpan.FromSeconds(4), s!.Processed);
        Assert.Equal(2.5, s.Speed);
        Assert.Equal(0.4, ProgressParser.Fraction(s, TimeSpan.FromSeconds(10))!.Value, 3);
        Assert.Null(ProgressParser.Fraction(s, null)); // unknown duration → indeterminate, never invented
        Assert.Equal(1, ProgressParser.Fraction(p.Feed("progress=end")!, TimeSpan.FromSeconds(10)));
    }

    [Fact]
    public void Ignores_garbage_and_NA_values()
    {
        var p = new ProgressParser();
        p.Feed("garbage");
        p.Feed("out_time_us=N/A");
        p.Feed("speed=N/A");
        var s = p.Feed("progress=continue")!;
        Assert.Equal(TimeSpan.Zero, s.Processed);
        Assert.Null(s.Speed);
    }
}

public sealed class ProbeParserTests
{
    private const string Json = """
        {"streams":[
          {"index":0,"codec_name":"h264","codec_type":"video","width":1920,"height":1080,"pix_fmt":"yuv420p","avg_frame_rate":"30000/1001",
           "side_data_list":[{"side_data_type":"Display Matrix","rotation":-90}],"disposition":{"attached_pic":0}},
          {"index":1,"codec_name":"aac","codec_type":"audio","sample_rate":"48000","channels":6,"bit_rate":"384000","tags":{"language":"eng"}},
          {"index":2,"codec_name":"subrip","codec_type":"subtitle","tags":{"language":"spa"}},
          {"index":3,"codec_name":"mjpeg","codec_type":"video","width":500,"height":500,"disposition":{"attached_pic":1}}
        ],"format":{"format_name":"mov,mp4,m4a,3gp,3g2,mj2","duration":"12.5","bit_rate":"5000000","tags":{"major_brand":"isom","title":"x"}}}
        """;

    [Fact]
    public void Parses_streams_rotation_and_kind()
    {
        var m = ProbeParser.Parse(Json, "a.mp4", 1000);
        Assert.Equal(MediaKind.Video, m.Kind);
        Assert.Equal(1080, m.PrimaryVideo!.DisplayWidth); // rotated portrait
        Assert.Equal(1920, m.PrimaryVideo.DisplayHeight);
        Assert.Equal(29.97, m.PrimaryVideo.FrameRate!.Value, 2);
        Assert.NotNull(m.CoverArt);
        Assert.Equal(6, m.PrimaryAudio!.Channels);
        Assert.True(Assert.Single(m.SubtitleStreams).IsTextBased);
        Assert.Equal(12.5, m.Duration!.Value.TotalSeconds);
    }

    [Fact]
    public void Detects_images_and_audio()
    {
        var img = ProbeParser.Parse("""{"streams":[{"index":0,"codec_name":"png","codec_type":"video","width":10,"height":10,"pix_fmt":"rgba"}],"format":{"format_name":"png_pipe"}}""", "a.png", 10);
        Assert.Equal(MediaKind.Image, img.Kind);
        Assert.True(img.HasAlpha);

        var aud = ProbeParser.Parse("""{"streams":[{"index":0,"codec_name":"mp3","codec_type":"audio","sample_rate":"44100","channels":2}],"format":{"format_name":"mp3","duration":"3"}}""", "a.mp3", 10);
        Assert.Equal(MediaKind.Audio, aud.Kind);
    }

    [Fact]
    public void Malformed_values_do_not_throw()
    {
        var m = ProbeParser.Parse("""{"streams":[{"index":"x","codec_type":"video","width":"NaN","avg_frame_rate":"0/0"}],"format":{"duration":"N/A"}}""", "a", 1);
        Assert.Null(m.Duration);
        Assert.Null(m.PrimaryVideo!.FrameRate);
    }
}

public sealed class PlannerTests
{
    private static readonly ConversionPlanner Planner = new(EncoderSupport.Everything(includeHardware: false));

    private static MediaInfo Video(string path = @"C:\in\clip.mov") => new()
    {
        FilePath = path, FileSize = 10_000_000, Kind = MediaKind.Video, ContainerName = "mov,mp4", Duration = TimeSpan.FromSeconds(10),
        VideoStreams = [new VideoStreamInfo { Index = 0, Codec = "h264", Width = 1920, Height = 1080, FrameRate = 30, PixelFormat = "yuv420p", BitRate = 8_000_000 }],
        AudioStreams = [new AudioStreamInfo { Index = 1, Codec = "aac", SampleRate = 48000, Channels = 2, BitRate = 192_000 }],
    };

    private static MediaInfo Image(string pix = "rgba", int frames = 1) => new()
    {
        FilePath = @"C:\in\pic.png", FileSize = 1000, Kind = MediaKind.Image, ContainerName = "png_pipe", ImageFrameCount = frames,
        VideoStreams = [new VideoStreamInfo { Index = 0, Codec = "png", Width = 400, Height = 300, PixelFormat = pix }],
    };

    [Fact]
    public void Paths_use_file_protocol_and_never_overwrite()
    {
        var plan = Planner.Plan(new ConversionRequest { Source = Video(@"C:\in\-y concat:evil.mov"), FormatId = "mp4" }, @"C:\out\.~cs-x.partial");
        var args = plan.Arguments;
        Assert.Contains(@"file:C:\in\-y concat:evil.mov", args);
        Assert.Equal(@"file:C:\out\.~cs-x.partial", args[^1]);
        Assert.Equal("-n", args[^2]);
        Assert.DoesNotContain("-y", args);
        Assert.Equal("mp4", args[args.ToList().LastIndexOf("-f") + 1]);
    }

    [Fact]
    public void Nul_characters_are_rejected() =>
        Assert.Throws<PlanException>(() => Planner.Plan(new ConversionRequest { Source = Video("C:\\in\\a\0b.mov"), FormatId = "mp4" }));

    [Fact]
    public void Original_preset_remuxes_compatible_streams()
    {
        var plan = Planner.Plan(new ConversionRequest { Source = Video(), FormatId = "mkv", Preset = QualityPreset.Original });
        Assert.True(plan.IsStreamCopy);
        Assert.False(plan.IsLossy);
        Assert.Contains(plan.Notices, n => n.Code == NoticeCode.StreamCopy);
    }

    [Fact]
    public void Reencode_is_labelled_lossy_and_bitrate_never_exceeds_source()
    {
        var plan = Planner.Plan(new ConversionRequest { Source = Video(), FormatId = "mp4", Preset = QualityPreset.High });
        Assert.True(plan.IsLossy);
        Assert.Contains(plan.Notices, n => n.Code == NoticeCode.QualityLoss);
        var bv = plan.Arguments[plan.Arguments.ToList().IndexOf("-b:v") + 1];
        Assert.True(int.Parse(bv.TrimEnd('k')) <= 8000);
        Assert.NotNull(plan.Estimate);
    }

    [Fact]
    public void Invalid_codec_for_container_is_rejected() =>
        Assert.Throws<PlanException>(() => Planner.Plan(new ConversionRequest { Source = Video(), FormatId = "webm", Video = new VideoOptions { Codec = VideoCodecChoice.H264 } }));

    [Fact]
    public void Kind_mismatches_are_rejected()
    {
        Assert.Throws<PlanException>(() => Planner.Plan(new ConversionRequest { Source = Image(), FormatId = "mp4" }));
        Assert.Throws<PlanException>(() => Planner.Plan(new ConversionRequest { Source = Video(), FormatId = "png" }));
    }

    [Fact]
    public void Transparency_loss_requires_confirmation()
    {
        var blocked = Planner.Plan(new ConversionRequest { Source = Image(), FormatId = "jpeg" });
        Assert.True(blocked.IsBlocked);
        var ok = Planner.Plan(new ConversionRequest { Source = Image(), FormatId = "jpeg", Image = new ImageOptions { AllowFlattenTransparency = true, BackgroundColor = "#101010" } });
        Assert.False(ok.IsBlocked);
        Assert.Contains(ok.Arguments, a => a.Contains("color=c=0x101010"));
        Assert.False(Planner.Plan(new ConversionRequest { Source = Image(), FormatId = "webp" }).IsBlocked);
    }

    [Fact]
    public void Bad_background_colour_cannot_inject_filters()
    {
        var plan = Planner.Plan(new ConversionRequest { Source = Image(), FormatId = "jpeg", Image = new ImageOptions { AllowFlattenTransparency = true, BackgroundColor = "red;[x]movie=evil" } });
        Assert.DoesNotContain(plan.Arguments, a => a.Contains("movie"));
    }

    [Fact]
    public void Animation_loss_requires_confirmation()
    {
        Assert.True(Planner.Plan(new ConversionRequest { Source = Image("pal8", 20), FormatId = "jpeg", Image = new() { AllowFlattenTransparency = true } }).IsBlocked);
        Assert.False(Planner.Plan(new ConversionRequest { Source = Image("pal8", 20), FormatId = "webp" }).IsBlocked);
    }

    [Fact]
    public void Decompression_bomb_images_are_rejected()
    {
        var huge = Image() with { VideoStreams = [new VideoStreamInfo { Index = 0, Codec = "png", Width = 60000, Height = 60000, PixelFormat = "rgb24" }] };
        Assert.Throws<PlanException>(() => Planner.Plan(new ConversionRequest { Source = huge, FormatId = "png" }));
    }

    [Fact]
    public void Target_size_too_small_is_rejected()
    {
        Assert.Throws<PlanException>(() => Planner.Plan(new ConversionRequest
        {
            Source = Video(), FormatId = "mp4", Video = new VideoOptions { TargetSizeBytes = 50_000 },
        }));
    }

    [Fact]
    public void Fit_within_preserves_aspect()
    {
        Assert.Equal((400, 300), ConversionPlanner.FitWithin(1600, 1200, 400, 400));
        Assert.Equal((1600, 1200), ConversionPlanner.FitWithin(1600, 1200, 4000, null));
        Assert.Equal((300, 400), ConversionPlanner.FitWithin(1200, 1600, null, 400));
    }

    [Fact]
    public void Hardware_is_used_only_when_verified_and_allowed()
    {
        var hw = new ConversionPlanner(EncoderSupport.Everything(includeHardware: true));
        var a = hw.Plan(new ConversionRequest { Source = Video(), FormatId = "mp4" });
        Assert.True(a.UsesHardwareEncoder);
        var b = hw.Plan(new ConversionRequest { Source = Video(), FormatId = "mp4", AllowHardwareAcceleration = false });
        Assert.False(b.UsesHardwareEncoder);
        Assert.Equal("h264_mf", b.VideoEncoder);
    }
}

public sealed class EntitlementTests
{
    /// <summary>Simulated Store with controllable outcome, latency and licence-propagation delay.</summary>
    private sealed class FakeProvider(bool premium) : ILicenseProvider
    {
        public bool Premium = premium;
        public PurchaseStatus Next = PurchaseStatus.Succeeded;
        public bool ConfirmAfterPurchase = true;
        /// <summary>Licence reads after the purchase that still report "not owned" (Store propagation delay).</summary>
        public int PropagationReads;
        public TimeSpan PurchaseLatency = TimeSpan.Zero;
        public bool ThrowOnLicenceRead;
        public int PurchaseCalls;
        private bool _purchased;
        public LicenseSource Source => LicenseSource.MicrosoftStore;
        public event Action? LicenseChanged { add { } remove { } }

        public Task<LicenseState> GetLicenseAsync(CancellationToken ct = default)
        {
            if (ThrowOnLicenceRead) throw new System.Runtime.InteropServices.COMException("Store unavailable");
            if (_purchased && ConfirmAfterPurchase)
            {
                if (PropagationReads > 0) PropagationReads--;
                else Premium = true;
            }
            return Task.FromResult(new LicenseState(Premium, Source, DateTimeOffset.Now));
        }

        public Task<PremiumProduct?> GetPremiumProductAsync(CancellationToken ct = default) => Task.FromResult<PremiumProduct?>(null);

        public async Task<PurchaseOutcome> PurchasePremiumAsync(CancellationToken ct = default)
        {
            Interlocked.Increment(ref PurchaseCalls);
            if (PurchaseLatency > TimeSpan.Zero) await Task.Delay(PurchaseLatency, ct);
            if (Next == PurchaseStatus.Succeeded) _purchased = true;
            return StoreMessages.For(Next);
        }
    }

    private static readonly TimeSpan[] FastRetries = [TimeSpan.FromMilliseconds(10), TimeSpan.FromMilliseconds(10), TimeSpan.FromMilliseconds(10)];

    [Fact]
    public async Task Double_click_and_concurrent_purchases_reach_the_store_only_once()
    {
        var provider = new FakeProvider(false) { PurchaseLatency = TimeSpan.FromMilliseconds(300) };
        var svc = new EntitlementService(provider, EntitlementPolicy.LoadEmbedded()) { ConfirmationRetryDelays = FastRetries };
        var attempts = Enumerable.Range(0, 5).Select(_ => svc.PurchaseAsync(TestContext.Current.CancellationToken)).ToArray();
        var outcomes = await Task.WhenAll(attempts);
        Assert.Equal(1, provider.PurchaseCalls);
        Assert.Single(outcomes, o => o.Status == PurchaseStatus.Succeeded);
        Assert.Equal(4, outcomes.Count(o => o.Status == PurchaseStatus.Failed && o.Message.Contains("already in progress")));
        Assert.True(svc.IsPremium);
    }

    [Fact]
    public async Task Buying_again_after_owning_never_contacts_the_store()
    {
        var provider = new FakeProvider(false);
        var svc = new EntitlementService(provider, EntitlementPolicy.LoadEmbedded()) { ConfirmationRetryDelays = FastRetries };
        await svc.PurchaseAsync(TestContext.Current.CancellationToken);
        var again = await svc.PurchaseAsync(TestContext.Current.CancellationToken);
        Assert.Equal(PurchaseStatus.AlreadyOwned, again.Status);
        Assert.Contains("Nothing was charged", again.Message);
        Assert.Equal(1, provider.PurchaseCalls);
    }

    [Fact]
    public async Task Owned_on_another_device_is_restored_instead_of_charged()
    {
        // Not cached locally at start-up, but the Store knows the account owns it.
        var provider = new FakeProvider(true);
        var svc = new EntitlementService(provider, EntitlementPolicy.LoadEmbedded());
        Assert.False(svc.IsPremium);
        var outcome = await svc.PurchaseAsync(TestContext.Current.CancellationToken);
        Assert.Equal(PurchaseStatus.AlreadyOwned, outcome.Status);
        Assert.Equal(0, provider.PurchaseCalls);
        Assert.True(svc.IsPremium);
    }

    [Fact]
    public async Task Delayed_licence_after_purchase_is_confirmed_by_retrying()
    {
        var provider = new FakeProvider(false) { PropagationReads = 2 };
        var svc = new EntitlementService(provider, EntitlementPolicy.LoadEmbedded()) { ConfirmationRetryDelays = FastRetries };
        var outcome = await svc.PurchaseAsync(TestContext.Current.CancellationToken);
        Assert.Equal(PurchaseStatus.Succeeded, outcome.Status);
        Assert.True(svc.IsPremium);
    }

    [Fact]
    public async Task Store_errors_while_reading_licence_keep_last_verified_state()
    {
        var provider = new FakeProvider(true);
        var svc = new EntitlementService(provider, EntitlementPolicy.LoadEmbedded());
        await svc.RefreshAsync(TestContext.Current.CancellationToken);
        provider.ThrowOnLicenceRead = true;
        var s = await svc.RefreshAsync(TestContext.Current.CancellationToken);
        Assert.True(s.IsPremium);   // offline / Store hiccup doesn't take Premium away
        Assert.NotNull(s.Problem);

        var fresh = new EntitlementService(new FakeProvider(false) { ThrowOnLicenceRead = true }, EntitlementPolicy.LoadEmbedded());
        Assert.False((await fresh.RefreshAsync(TestContext.Current.CancellationToken)).IsPremium); // and never grants it
    }

    private static MediaInfo Song => new()
    {
        FilePath = "a.wav", FileSize = 1, Kind = MediaKind.Audio, Duration = TimeSpan.FromSeconds(1),
        AudioStreams = [new AudioStreamInfo { Index = 0, Codec = "pcm_s16le", SampleRate = 44100, Channels = 2 }],
    };

    [Fact]
    public void Policy_loads_from_embedded_resource()
    {
        var p = EntitlementPolicy.LoadEmbedded();
        Assert.Equal(1, p.Free.MaxFilesPerConversion);
        Assert.Contains("mp4", p.Free.VideoFormats);
    }

    [Fact]
    public async Task Free_tier_limits_apply_until_store_confirms_premium()
    {
        var provider = new FakeProvider(false);
        var svc = new EntitlementService(provider, EntitlementPolicy.LoadEmbedded());
        await svc.RefreshAsync(TestContext.Current.CancellationToken);
        Assert.False(svc.IsPremium);
        Assert.Equal(1, svc.MaxFilesPerConversion);
        Assert.False(svc.IsFormatAllowed(FormatCatalog.Get("mkv")));
        Assert.True(svc.IsFormatAllowed(FormatCatalog.Get("mp3")));
        Assert.NotNull(svc.CheckRequest(new ConversionRequest { Source = Song, FormatId = "wma" }));
        Assert.NotNull(svc.CheckRequest(new ConversionRequest { Source = Song, FormatId = "mp3", Preset = QualityPreset.Custom }));
        Assert.Null(svc.CheckRequest(new ConversionRequest { Source = Song, FormatId = "mp3" }));

        var outcome = await svc.PurchaseAsync(TestContext.Current.CancellationToken);
        Assert.Equal(PurchaseStatus.Succeeded, outcome.Status);
        Assert.True(svc.IsPremium);
        Assert.Null(svc.CheckRequest(new ConversionRequest { Source = Song, FormatId = "wma" }));
    }

    [Theory]
    [InlineData(PurchaseStatus.Cancelled)]
    [InlineData(PurchaseStatus.NetworkError)]
    [InlineData(PurchaseStatus.ServerError)]
    public async Task Failed_or_cancelled_purchases_never_unlock(PurchaseStatus status)
    {
        var svc = new EntitlementService(new FakeProvider(false) { Next = status }, EntitlementPolicy.LoadEmbedded());
        var outcome = await svc.PurchaseAsync(TestContext.Current.CancellationToken);
        Assert.Equal(status, outcome.Status);
        Assert.False(svc.IsPremium);
    }

    [Fact]
    public async Task Reported_success_without_confirmed_licence_does_not_unlock()
    {
        var svc = new EntitlementService(new FakeProvider(false) { ConfirmAfterPurchase = false }, EntitlementPolicy.LoadEmbedded()) { ConfirmationRetryDelays = FastRetries };
        var outcome = await svc.PurchaseAsync(TestContext.Current.CancellationToken);
        Assert.Equal(PurchaseStatus.Failed, outcome.Status);
        Assert.Contains("Don't buy again", outcome.Message);
        Assert.False(svc.IsPremium);
    }

    [Fact]
    public async Task Restore_reads_existing_entitlement()
    {
        var svc = new EntitlementService(new FakeProvider(true), EntitlementPolicy.LoadEmbedded());
        Assert.False(svc.IsPremium);
        await svc.RefreshAsync(TestContext.Current.CancellationToken);
        Assert.True(svc.IsPremium);
    }

    [Fact]
    public async Task Unavailable_provider_is_free_with_explanation()
    {
        var svc = new EntitlementService(new UnavailableLicenseProvider("Store needs the packaged app"), EntitlementPolicy.LoadEmbedded());
        var s = await svc.RefreshAsync(TestContext.Current.CancellationToken);
        Assert.False(s.IsPremium);
        Assert.Equal(PurchaseStatus.NotAvailable, (await svc.PurchaseAsync(TestContext.Current.CancellationToken)).Status);
    }
}

public sealed class StorageTests : IDisposable
{
    private readonly string _dir = Directory.CreateTempSubdirectory("cs-store").FullName;

    [Fact]
    public void Settings_round_trip_and_are_sanitized()
    {
        var s = new SettingsStore(_dir);
        s.Update(x => x with { MaxConcurrentJobs = 999, DefaultVideoFormat = "mp3", DefaultOutputDirectory = "relative\\path", Theme = ThemePreference.Dark });
        var reloaded = new SettingsStore(_dir).Current;
        Assert.Equal(ThemePreference.Dark, reloaded.Theme);
        Assert.Equal(AppSettings.MaxAllowedConcurrency, reloaded.MaxConcurrentJobs);
        Assert.Equal("mp4", reloaded.DefaultVideoFormat);
        Assert.Null(reloaded.DefaultOutputDirectory);
    }

    [Fact]
    public void Corrupt_settings_fall_back_to_defaults()
    {
        File.WriteAllText(Path.Combine(_dir, "settings.json"), "{ not json");
        var s = new SettingsStore(_dir);
        Assert.Equal(new AppSettings(), s.Current);
        Assert.Single(Directory.GetFiles(_dir, "settings.json.corrupt-*"));
    }

    [Fact]
    public void History_add_search_remove_clear()
    {
        using var h = new HistoryStore(_dir);
        var id = h.Add(Entry("C:\\a\\100%_done.mp4"));
        h.Add(Entry("C:\\a\\other.wav"));
        Assert.Equal(2, h.GetRecent().Count);
        Assert.Single(h.GetRecent(search: "100%"));
        Assert.Single(h.GetRecent(search: "'; DROP TABLE history; --").Concat(h.GetRecent(search: "other")));
        h.Remove(id);
        Assert.Single(h.GetRecent());
        h.Clear();
        Assert.Empty(h.GetRecent());
    }

    [Fact]
    public void Corrupt_history_database_is_replaced()
    {
        File.WriteAllBytes(Path.Combine(_dir, "history.db"), Enumerable.Repeat((byte)0xAB, 8192).ToArray());
        using var h = new HistoryStore(_dir);
        h.Add(Entry("x.mp4"));
        Assert.True(h.RecoveredFromCorruption);
        Assert.Single(h.GetRecent());
    }

    [Fact]
    public void Csv_export_neutralises_formulas()
    {
        var csv = ReportExporter.ToCsv([Entry("=HYPERLINK(\"http://evil\").mp4")]);
        Assert.Contains("\"'=HYPERLINK", csv);
        var html = ReportExporter.ToHtml([Entry("<script>alert(1)</script>.mp4")], DateTimeOffset.Now);
        Assert.DoesNotContain("<script>alert", html);
    }

    private static HistoryEntry Entry(string src) => new()
    {
        SourcePath = src, OutputPath = src + ".out", SourceFormat = "MP4", TargetFormat = "MKV",
        CompletedAt = DateTimeOffset.Now, SourceSize = 100, OutputSize = 50, Status = HistoryStatus.Completed,
    };

    public void Dispose()
    {
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        try { Directory.Delete(_dir, true); } catch (IOException) { }
    }
}

[Collection("media")]
public sealed class ImageInspectorTests(MediaFixture fx)
{
    [Fact]
    public void Gif_transparency_detection_ignores_interframe_optimisation()
    {
        Assert.False(ImageInspector.GifHasTransparency(fx.Path_("animated.gif")));
        Assert.True(ImageInspector.GifHasTransparency(fx.Path_("transparent.gif")));
        Assert.Null(ImageInspector.GifHasTransparency(fx.Path_("photo.jpg")));
    }

    [Fact]
    public void Webp_reader_rejects_non_webp_and_garbage()
    {
        Assert.Null(ImageInspector.ReadWebP(fx.Path_("photo.jpg")));
        Assert.Null(ImageInspector.ReadWebP(fx.Path_("corrupt.mp4")));
    }

    [Fact]
    public async Task Transparent_gif_to_jpeg_needs_approval_opaque_gif_does_not()
    {
        var planner = new ConversionPlanner(await fx.Engine.GetEncoderSupportAsync(TestContext.Current.CancellationToken));
        var transparent = await fx.Probe("transparent.gif");
        Assert.Contains(planner.Preview(new ConversionRequest { Source = transparent, FormatId = "jpeg" }).Notices, n => n.Code == NoticeCode.TransparencyRemoved && n.RequiresConfirmation);
        var opaque = await fx.Probe("animated.gif");
        Assert.DoesNotContain(planner.Preview(new ConversionRequest { Source = opaque, FormatId = "jpeg", Image = new() { AllowFirstFrameOnly = true } }).Notices,
            n => n.Code == NoticeCode.TransparencyRemoved);
    }
}

public sealed class LogRedactionTests
{
    [Theory]
    [InlineData(@"Could not find file 'D:\Private\holiday trip.mp4'.", "holiday")]
    [InlineData(@"Access to the path ""E:\Clients\Acme contract.mov"" is denied.", "Acme")]
    [InlineData(@"   at Foo.Bar() in C:\src\Secret Project\File.cs:line 24", "Secret")]
    [InlineData(@"Failed opening \\nas\family photos\beach.jpg now", "beach")]
    public void Paths_are_removed(string input, string mustNotContain)
    {
        var output = FileNames.Redact(input);
        Assert.DoesNotContain(mustNotContain, output);
        Assert.Contains("<path>", output);
    }

    [Theory]
    [InlineData("Job 3f2a completed in 3.2s")]
    [InlineData("Window activated after 746 ms; ratio 16:9")]
    public void Ordinary_text_is_kept(string input) => Assert.Equal(input, FileNames.Redact(input));
}

public sealed class PresetStoreTests : IDisposable
{
    private readonly string _dir = Directory.CreateTempSubdirectory("cs-presets").FullName;

    [Fact]
    public void Save_reload_replace_and_delete()
    {
        var store = new Presets.PresetStore(_dir);
        var saved = store.Save(new Presets.SavedPreset { Name = "  Phone video  ", VideoFormat = "mp4", MaxHeight = 720, Quality = QualityPreset.Small });
        Assert.Equal("Phone video", saved.Name);

        var reloaded = new Presets.PresetStore(_dir);
        var p = Assert.Single(reloaded.All);
        Assert.Equal(720, p.MaxHeight);
        Assert.Equal(QualityPreset.Small, p.Quality);

        // Same name (any case) replaces instead of duplicating, keeping the id.
        reloaded.Save(new Presets.SavedPreset { Name = "PHONE VIDEO", VideoFormat = "webm" });
        var replaced = Assert.Single(reloaded.All);
        Assert.Equal("webm", replaced.VideoFormat);
        Assert.Equal(p.Id, replaced.Id);

        Assert.True(reloaded.Delete(replaced.Id));
        Assert.Empty(new Presets.PresetStore(_dir).All);
    }

    [Fact]
    public void Invalid_values_are_repaired()
    {
        var p = new Presets.SavedPreset
        {
            Name = "Bad", VideoFormat = "mp3", AudioFormat = "nope", MaxHeight = 99999, SampleRate = -5, BitDepth = 20,
            BackgroundColor = "red;[x]", OutputFolder = "relative", Quality = (QualityPreset)99, ImageQuality = 500,
        }.Sanitized();
        Assert.Null(p.VideoFormat);
        Assert.Null(p.AudioFormat);
        Assert.Null(p.MaxHeight);
        Assert.Null(p.SampleRate);
        Assert.Null(p.BitDepth);
        Assert.Null(p.ImageQuality);
        Assert.Null(p.OutputFolder);
        Assert.Equal("#FFFFFF", p.BackgroundColor);
        Assert.Equal(QualityPreset.Balanced, p.Quality);
    }

    [Fact]
    public void Names_are_required_and_limited()
    {
        var store = new Presets.PresetStore(_dir);
        Assert.Throws<ArgumentException>(() => store.Save(new Presets.SavedPreset { Name = "   " }));
        Assert.Equal(Presets.SavedPreset.MaxNameLength, Presets.SavedPreset.CleanName(new string('x', 200)).Length);
        for (var i = 0; i < Presets.PresetStore.MaxPresets; i++) store.Save(new Presets.SavedPreset { Name = "P" + i });
        Assert.Throws<InvalidOperationException>(() => store.Save(new Presets.SavedPreset { Name = "One too many" }));
    }

    [Fact]
    public void Corrupt_file_is_set_aside()
    {
        File.WriteAllText(Path.Combine(_dir, "presets.json"), "[{ not json");
        Assert.Empty(new Presets.PresetStore(_dir).All);
        Assert.Single(Directory.GetFiles(_dir, "presets.json.corrupt-*"));
    }

    public void Dispose() => Directory.Delete(_dir, true);
}

public sealed class NewPremiumFeatureTests
{
    private sealed class Fixed(bool premium) : ILicenseProvider
    {
        public LicenseSource Source => LicenseSource.MicrosoftStore;
        public event Action? LicenseChanged { add { } remove { } }
        public Task<LicenseState> GetLicenseAsync(CancellationToken ct = default) => Task.FromResult(new LicenseState(premium, Source, DateTimeOffset.Now));
        public Task<PremiumProduct?> GetPremiumProductAsync(CancellationToken ct = default) => Task.FromResult<PremiumProduct?>(null);
        public Task<PurchaseOutcome> PurchasePremiumAsync(CancellationToken ct = default) => Task.FromResult(StoreMessages.For(PurchaseStatus.Cancelled));
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, true)]
    public async Task Hardware_and_presets_follow_premium(bool premium, bool expected)
    {
        var svc = new EntitlementService(new Fixed(premium), EntitlementPolicy.LoadEmbedded());
        await svc.RefreshAsync(TestContext.Current.CancellationToken);
        Assert.Equal(expected, svc.IsAllowed(Feature.HardwareAcceleration));
        Assert.Equal(expected, svc.IsAllowed(Feature.SavedPresets));
    }

    [Fact]
    public void Free_tier_switches_can_be_turned_on_in_the_policy()
    {
        var policy = EntitlementPolicy.LoadEmbedded() with { Free = EntitlementPolicy.LoadEmbedded().Free with { HardwareAcceleration = true } };
        var svc = new EntitlementService(new Fixed(false), policy);
        Assert.True(svc.IsAllowed(Feature.HardwareAcceleration));
        Assert.False(svc.IsAllowed(Feature.SavedPresets));
    }
}

public sealed class StoreLicenceMatchingTests
{
    private const string Id = "9NBLGGH4R2R6";

    [Theory]
    [InlineData("9NBLGGH4R2R6/0010", null, true, Id, true)]          // our add-on, active
    [InlineData("9NBLGGH4R2R6", null, true, Id, true)]
    [InlineData("9NBLGGH4R2R6/0010", null, false, Id, false)]        // refunded / inactive
    [InlineData("9OTHERADDON1/0010", null, true, Id, false)]         // a different add-on
    [InlineData("9NBLGGH4R2R6X/0010", null, true, Id, false)]        // longer id sharing a prefix
    [InlineData("9OTHERADDON1/0010", "premium", true, Id, true)]     // matched by product ID
    [InlineData("9OTHERADDON1/0010", "premium", false, Id, false)]   // ...but only when active
    [InlineData("9ANYTHING123/0010", null, true, "", false)]         // empty Store ID must never match everything
    [InlineData("9ANYTHING123/0010", null, true, "9PLACEHOLDER0", false)]
    [InlineData("9ANYTHING123/0010", null, true, null, false)]
    [InlineData("", null, true, Id, false)]
    public void Only_the_active_premium_add_on_counts(string key, string? token, bool active, string? storeId, bool expected) =>
        Assert.Equal(expected, PremiumLicenseMatcher.IsPremium(key, token, active, storeId));

    [Fact]
    public void Placeholder_store_id_is_not_configured()
    {
        Assert.False(PremiumLicenseMatcher.IsConfigured(EntitlementPolicy.LoadEmbedded().PremiumStoreId));
        Assert.True(PremiumLicenseMatcher.IsConfigured(Id));
        Assert.False(PremiumLicenseMatcher.IsConfigured(""));
    }
}
