using System.Globalization;
using System.Security.Cryptography;
using ConvertStudio.Core.Conversion;
using ConvertStudio.Core.Media;

namespace ConvertStudio.Core.Engine;

/// <summary>
/// FFmpeg-backed <see cref="IMediaEngine"/>. Only ever executes ffmpeg.exe / ffprobe.exe from the application's
/// own engine folder; there is no configuration or environment variable that points it elsewhere. When an
/// integrity manifest is supplied, every engine binary is hashed and compared before first use.
/// </summary>
public sealed class FfmpegEngine : IMediaEngine
{
    private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

    private readonly string _directory;
    private readonly IReadOnlyDictionary<string, string>? _expectedHashes;
    private readonly string _workingDirectory;
    private readonly SemaphoreSlim _verifyGate = new(1, 1);
    private Task<EncoderSupport>? _encoderSupport;
    private bool _verified;

    public FfmpegEngine(string engineDirectory, string workingDirectory, IReadOnlyDictionary<string, string>? expectedSha256 = null)
    {
        _directory = Path.GetFullPath(engineDirectory);
        _workingDirectory = workingDirectory;
        _expectedHashes = expectedSha256;
        Directory.CreateDirectory(workingDirectory);
    }

    public string FfmpegPath => Path.Combine(_directory, "ffmpeg.exe");
    public string FfprobePath => Path.Combine(_directory, "ffprobe.exe");
    public string Version { get; private set; } = "";

    public static readonly TimeSpan StallTimeout = TimeSpan.FromMinutes(3);

    public async Task VerifyAsync(CancellationToken ct = default)
    {
        if (_verified) return;
        await _verifyGate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            if (_verified) return;
            if (!File.Exists(FfmpegPath) || !File.Exists(FfprobePath))
                throw new EngineUnavailableException(new(ErrorCategory.EngineMissing, "Media engine missing",
                    "Convert Studio's media engine files are missing. Reinstall the app to repair it."));

            if (_expectedHashes is { Count: > 0 })
            {
                foreach (var (file, expected) in _expectedHashes)
                {
                    var path = Path.Combine(_directory, Path.GetFileName(file));
                    if (!File.Exists(path))
                        throw new EngineUnavailableException(new(ErrorCategory.EngineMissing, "Media engine incomplete",
                            "Some media engine files are missing. Reinstall the app to repair it."));
                    await using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, 1 << 16, FileOptions.Asynchronous | FileOptions.SequentialScan);
                    var hash = Convert.ToHexString(await SHA256.HashDataAsync(stream, ct).ConfigureAwait(false));
                    if (!hash.Equals(expected, StringComparison.OrdinalIgnoreCase))
                        throw new EngineUnavailableException(new(ErrorCategory.EngineTampered, "Media engine was modified",
                            "Convert Studio's media engine files don't match the versions it was shipped with, so they won't be run. Reinstall the app to repair it."));
                }
            }

            using var p = ToolProcess.Start(FfmpegPath, ["-hide_banner", "-version"], _workingDirectory, captureStdout: true, priority: System.Diagnostics.ProcessPriorityClass.Normal);
            var r = await p.WaitAsync(TimeSpan.FromSeconds(15), TimeSpan.FromSeconds(15), ct).ConfigureAwait(false);
            var first = r.StdOut.Split('\n').FirstOrDefault() ?? "";
            Version = first.StartsWith("ffmpeg version ", StringComparison.Ordinal) ? first["ffmpeg version ".Length..].Split(' ')[0] : "unknown";
            _verified = true;
        }
        finally
        {
            _verifyGate.Release();
        }
    }

    public async Task<MediaInfo> ProbeAsync(string path, CancellationToken ct = default)
    {
        await VerifyAsync(ct).ConfigureAwait(false);
        FileInfo info;
        try
        {
            info = new FileInfo(path);
            if (!info.Exists)
                throw new MediaProbeException(new(ErrorCategory.SourceMissing, "File not found", "This file no longer exists. It may have been moved or deleted."));
        }
        catch (Exception e) when (e is ArgumentException or NotSupportedException or PathTooLongException or UnauthorizedAccessException)
        {
            throw new MediaProbeException(new(ErrorCategory.SourceMissing, "Can't open file", "This file path can't be opened."));
        }
        if (info.Length == 0)
            throw new MediaProbeException(new(ErrorCategory.SourceDamaged, "Empty file", "This file is empty (0 bytes), so there's nothing to convert."));

        // Make sure we can actually read it (catches files locked exclusively by another app).
        try { using var _ = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, 1); }
        catch (IOException)
        {
            throw new MediaProbeException(new(ErrorCategory.AccessDenied, "File is in use", "Another app is using this file and won't let it be read. Close that app and try again."));
        }
        catch (UnauthorizedAccessException)
        {
            throw new MediaProbeException(new(ErrorCategory.AccessDenied, "No permission", "Windows didn't allow this file to be read."));
        }

        string[] args = ["-v", "error", "-print_format", "json", "-show_format", "-show_streams", "-show_chapters", "-protocol_whitelist", "file", "file:" + path];
        using var p = ToolProcess.Start(FfprobePath, args, _workingDirectory, captureStdout: true, priority: System.Diagnostics.ProcessPriorityClass.Normal);
        var r = await p.WaitAsync(TimeSpan.FromSeconds(30), TimeSpan.FromSeconds(60), ct).ConfigureAwait(false);
        ct.ThrowIfCancellationRequested();
        if (r.ExitCode != 0 || string.IsNullOrWhiteSpace(r.StdOut))
        {
            var classified = ErrorClassifier.Classify(r);
            if (classified.Category is ErrorCategory.Unknown or ErrorCategory.EncoderFailed)
                classified = new(ErrorCategory.UnsupportedSource, "Not a supported media file", "This file couldn't be read as video, audio or an image.", classified.TechnicalDetails);
            throw new MediaProbeException(classified);
        }

        MediaInfo media;
        try { media = ProbeParser.Parse(r.StdOut, path, info.Length); }
        catch (System.Text.Json.JsonException)
        {
            throw new MediaProbeException(new(ErrorCategory.UnsupportedSource, "Not a supported media file", "The file's information couldn't be read."));
        }

        // Formats that point at other files or URLs (playlists, concat lists, manifests) are refused: they could make
        // the engine read other files on this PC or contact the network. Detected by content, not by file extension.
        if (ProbeParser.IsReferenceFormat(media.ContainerName))
            throw new MediaProbeException(new(ErrorCategory.UnsupportedSource, "Playlists and link files aren't supported",
                "This file is a playlist or a list of other files rather than media itself. For your security, Convert Studio only converts files that contain the media directly."));

        if (media.Kind == MediaKind.Image && media.PrimaryVideo is { } v)
        {
            if (v.Codec == "webp" || media.ContainerName.Contains("webp", StringComparison.Ordinal))
            {
                // FFmpeg can encode animated WebP but cannot decode it; detect that up front with a clear message.
                if (ImageInspector.ReadWebP(path) is { IsAnimated: true })
                    throw new MediaProbeException(new(ErrorCategory.UnsupportedSource, "Animated WebP can't be opened yet",
                        "This WebP image is animated. Convert Studio can create animated WebP files, but can't read them as a source yet."));
            }
            else if (v.Codec == "gif")
            {
                var transparent = ImageInspector.GifHasTransparency(path);
                media = media with { VideoStreams = [.. media.VideoStreams.Select(s => s.Index == v.Index ? s with { KnownTransparency = transparent ?? true } : s)] };
            }

            if (ProbeParser.MayBeAnimated(media.ContainerName, v.Codec) && v.Codec != "webp")
            {
                var frames = await CountFramesAsync(path, ct).ConfigureAwait(false);
                media = media with { ImageFrameCount = frames ?? 1 };
            }
        }

        if (media.Kind == MediaKind.Unknown)
            throw new MediaProbeException(new(ErrorCategory.UnsupportedSource, "Not a supported media file", "This file doesn't contain video, audio or an image that Convert Studio can convert."));
        return media;
    }

    private async Task<int?> CountFramesAsync(string path, CancellationToken ct)
    {
        string[] args = ["-v", "error", "-count_frames", "-select_streams", "v:0", "-show_entries", "stream=nb_read_frames", "-of", "csv=p=0", "-protocol_whitelist", "file", "file:" + path];
        using var p = ToolProcess.Start(FfprobePath, args, _workingDirectory, captureStdout: true);
        var r = await p.WaitAsync(TimeSpan.FromSeconds(30), TimeSpan.FromSeconds(60), ct).ConfigureAwait(false);
        return int.TryParse(r.StdOut.Trim().TrimEnd(','), NumberStyles.Integer, Inv, out var n) && n > 0 ? n : null;
    }

    public Task<EncoderSupport> GetEncoderSupportAsync(CancellationToken ct = default) =>
        _encoderSupport ??= DetectEncodersAsync();

    private async Task<EncoderSupport> DetectEncodersAsync()
    {
        await VerifyAsync().ConfigureAwait(false);
        using var p = ToolProcess.Start(FfmpegPath, ["-hide_banner", "-encoders"], _workingDirectory, captureStdout: true, priority: System.Diagnostics.ProcessPriorityClass.Normal);
        var r = await p.WaitAsync(TimeSpan.FromSeconds(15), TimeSpan.FromSeconds(20), CancellationToken.None).ConfigureAwait(false);

        var available = new List<string>();
        foreach (var line in r.StdOut.Split('\n'))
        {
            // Format: " V....D libx264   description"
            var t = line.TrimStart();
            if (t.Length < 8 || t[6] != ' ' || !"VAS".Contains(t[0])) continue;
            var rest = t[7..].TrimStart();
            var name = rest.Split(' ', 2)[0];
            if (name.Length > 0 && name != "=") available.Add(name);
        }

        // Hardware and Media Foundation encoders exist in the build regardless of the PC, so each is test-run once.
        var candidates = EncoderSupport.NeedsFunctionalTest.Where(available.Contains).ToList();
        var verified = new System.Collections.Concurrent.ConcurrentBag<string>();
        await Parallel.ForEachAsync(candidates, new ParallelOptions { MaxDegreeOfParallelism = 3 }, async (enc, ct) =>
        {
            if (await TestEncoderAsync(enc, ct).ConfigureAwait(false)) verified.Add(enc);
        }).ConfigureAwait(false);

        return new EncoderSupport(available, verified);
    }

    private async Task<bool> TestEncoderAsync(string encoder, CancellationToken ct)
    {
        string[] args =
        [
            "-hide_banner", "-nostdin", "-loglevel", "error",
            "-f", "lavfi", "-i", "testsrc2=s=640x360:r=30:d=0.5",
            "-frames:v", "10", "-pix_fmt", "yuv420p", "-c:v", encoder, "-b:v", "1M", "-f", "null", "-",
        ];
        try
        {
            using var p = ToolProcess.Start(FfmpegPath, args, _workingDirectory, priority: System.Diagnostics.ProcessPriorityClass.Normal);
            var r = await p.WaitAsync(TimeSpan.FromSeconds(10), TimeSpan.FromSeconds(15), ct).ConfigureAwait(false);
            return r.ExitCode == 0 && !r.TimedOut;
        }
        catch (Exception e) when (e is IOException or System.ComponentModel.Win32Exception) { return false; }
    }

    public async Task<ToolResult> RunAsync(ConversionPlan plan, Action<ProgressSample>? onProgress, ConversionControl? control, CancellationToken ct)
    {
        await VerifyAsync(ct).ConfigureAwait(false);
        var parser = new ProgressParser();
        using var p = ToolProcess.Start(FfmpegPath, plan.Arguments, _workingDirectory);
        if (onProgress is not null)
        {
            p.StdOutLine += line =>
            {
                var sample = parser.Feed(line);
                if (sample is not null) onProgress(sample);
            };
        }
        control?.Attach(p);
        try
        {
            return await p.WaitAsync(StallTimeout, null, ct).ConfigureAwait(false);
        }
        finally
        {
            control?.Detach();
        }
    }

    public async Task<(bool ok, string? problem)> ValidateOutputAsync(string path, MediaKind expectedKind, bool expectAudio, CancellationToken ct = default)
    {
        var fi = new FileInfo(path);
        if (!fi.Exists) return (false, "The output file was not created.");
        if (fi.Length == 0) return (false, "The output file is empty.");

        // Animated WebP can't be decoded by FFmpeg, so verify its RIFF structure instead.
        if (expectedKind == MediaKind.Image && ImageInspector.ReadWebP(path) is { } webp)
            return webp.Width > 0 && webp.Height > 0 ? (true, null) : (false, "The WebP output has no picture data.");

        string[] args = ["-v", "error", "-print_format", "json", "-show_format", "-show_streams", "-protocol_whitelist", "file", "file:" + path];
        using var p = ToolProcess.Start(FfprobePath, args, _workingDirectory, captureStdout: true);
        var r = await p.WaitAsync(TimeSpan.FromSeconds(30), TimeSpan.FromSeconds(60), ct).ConfigureAwait(false);
        if (r.ExitCode != 0) return (false, "The output file couldn't be read back: " + string.Join(" ", r.StdErrTail.TakeLast(3)));
        MediaInfo m;
        try { m = ProbeParser.Parse(r.StdOut, path, fi.Length); }
        catch (System.Text.Json.JsonException) { return (false, "The output file's information couldn't be read."); }

        switch (expectedKind)
        {
            case MediaKind.Video:
                if (m.PrimaryVideo is null) return (false, "The output has no video track.");
                if (expectAudio && m.AudioStreams.Count == 0) return (false, "The output is missing its audio track.");
                break;
            case MediaKind.Audio:
                if (m.AudioStreams.Count == 0) return (false, "The output has no audio.");
                break;
            case MediaKind.Image:
                if (m.PrimaryVideo is not { Width: > 0, Height: > 0 }) return (false, "The output image has no picture data.");
                break;
        }
        return (true, null);
    }

    public async Task<bool> ExtractThumbnailAsync(MediaInfo source, string outputPngPath, int maxSize, CancellationToken ct = default)
    {
        if (source.PrimaryVideo is null && source.CoverArt is null) return false;
        await VerifyAsync(ct).ConfigureAwait(false);
        var args = new List<string> { "-hide_banner", "-nostdin", "-loglevel", "error" };
        if (source.Kind == MediaKind.Video && source.Duration is TimeSpan d && d.TotalSeconds > 2)
            args.AddRange(["-ss", Math.Min(d.TotalSeconds * 0.1, 10).ToString("0.###", Inv)]);
        args.AddRange(["-protocol_whitelist", "file", "-i", "file:" + source.FilePath]);
        var stream = source.PrimaryVideo ?? source.CoverArt!;
        args.AddRange([
            "-map", "0:" + stream.Index.ToString(Inv),
            "-frames:v", "1",
            "-vf", $"scale=w={maxSize}:h={maxSize}:force_original_aspect_ratio=decrease",
            "-c:v", "png", "-f", "image2", "-update", "1", "-y", "file:" + outputPngPath,
        ]);
        try
        {
            using var p = ToolProcess.Start(FfmpegPath, args, _workingDirectory);
            var r = await p.WaitAsync(TimeSpan.FromSeconds(20), TimeSpan.FromSeconds(30), ct).ConfigureAwait(false);
            return r.ExitCode == 0 && File.Exists(outputPngPath);
        }
        catch (Exception e) when (e is IOException or System.ComponentModel.Win32Exception) { return false; }
    }

    /// <summary>Loads the "file → SHA-256" manifest produced by tools/update-ffmpeg.ps1.</summary>
    public static IReadOnlyDictionary<string, string> ParseManifest(string json)
    {
        var dict = System.Text.Json.JsonSerializer.Deserialize<Dictionary<string, string>>(json) ?? [];
        return dict;
    }
}
