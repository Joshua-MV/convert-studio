using System.Diagnostics;
using ConvertStudio.Core.Conversion;
using ConvertStudio.Core.Engine;
using ConvertStudio.Core.Files;
using ConvertStudio.Core.History;
using ConvertStudio.Core.Logging;
using ConvertStudio.Core.Media;

namespace ConvertStudio.Core.Queue;

public sealed class QueueOptions
{
    public Func<int> MaxConcurrency { get; init; } = () => 1;
    public Func<bool> AllowHardwareAcceleration { get; init; } = () => true;
    public Func<bool> HistoryEnabled { get; init; } = () => true;

    /// <summary>
    /// Final entitlement gate, checked when each job starts: returns a reason if the request uses features the
    /// user isn't entitled to. Any route into the queue is covered, not just the Convert page.
    /// </summary>
    public Func<ConversionRequest, string?>? Authorize { get; init; }
}

/// <summary>
/// Runs conversions in the background with a bounded number of simultaneous jobs.
///
/// For every job: plan → reserve a unique output name → FFmpeg writes a hidden temp file → validate the output
/// with ffprobe → atomically rename into place → record history. A failed, cancelled or invalid conversion
/// never leaves a file that looks like a finished result.
/// </summary>
public sealed class ConversionQueue : IAsyncDisposable
{
    private readonly IMediaEngine _engine;
    private readonly OutputPathResolver _paths;
    private readonly TempFileManager _temp;
    private readonly HistoryStore? _history;
    private readonly QueueOptions _options;
    private readonly List<ConversionJob> _jobs = [];
    private readonly Lock _gate = new();
    private readonly SemaphoreSlim _wake = new(0);
    private readonly CancellationTokenSource _shutdown = new();
    private readonly Task _dispatcher;
    private int _running;
    private bool _queuePaused;

    public ConversionQueue(IMediaEngine engine, OutputPathResolver paths, TempFileManager temp, HistoryStore? history, QueueOptions options)
    {
        _engine = engine;
        _paths = paths;
        _temp = temp;
        _history = history;
        _options = options;
        _dispatcher = Task.Run(DispatchLoopAsync);
    }

    /// <summary>Raised when jobs are added or removed. Job progress is raised on each job.</summary>
    public event Action? JobsChanged;

    public event Action<ConversionJob>? JobFinished;

    public IReadOnlyList<ConversionJob> Jobs { get { lock (_gate) return [.. _jobs]; } }

    public bool IsPaused => _queuePaused;

    public ConversionJob Enqueue(ConversionRequest request)
    {
        var job = new ConversionJob(request);
        lock (_gate) _jobs.Add(job);
        JobsChanged?.Invoke();
        _wake.Release();
        return job;
    }

    public void Cancel(ConversionJob job)
    {
        if (job.IsFinished) return;
        if (job.Status == JobStatus.Queued)
            job.Fail(new ConversionError(ErrorCategory.Cancelled, "Cancelled", "Cancelled before it started."));
        job.Cancellation?.Cancel();
    }

    public void CancelAll()
    {
        foreach (var j in Jobs.Where(j => !j.IsFinished)) Cancel(j);
    }

    public void Retry(ConversionJob job)
    {
        if (job.Status is not (JobStatus.Failed or JobStatus.Cancelled)) return;
        job.ResetForRetry();
        _wake.Release();
    }

    public void Remove(ConversionJob job)
    {
        if (!job.IsFinished) return;
        lock (_gate) _jobs.Remove(job);
        JobsChanged?.Invoke();
    }

    public void ClearFinished()
    {
        lock (_gate) _jobs.RemoveAll(j => j.IsFinished);
        JobsChanged?.Invoke();
    }

    /// <summary>Pausing the queue stops new jobs starting and suspends running ones.</summary>
    public void PauseAll()
    {
        _queuePaused = true;
        foreach (var j in Jobs.Where(j => j.Status == JobStatus.Running)) Pause(j);
        JobsChanged?.Invoke();
    }

    public void ResumeAll()
    {
        _queuePaused = false;
        foreach (var j in Jobs.Where(j => j.Status == JobStatus.Paused)) Resume(j);
        JobsChanged?.Invoke();
        _wake.Release();
    }

    public bool Pause(ConversionJob job)
    {
        if (job.Status != JobStatus.Running) return false;
        if (!job.Control.Pause()) return false;
        job.SetStatus(JobStatus.Paused);
        return true;
    }

    public bool Resume(ConversionJob job)
    {
        if (job.Status != JobStatus.Paused) return false;
        if (!job.Control.Resume()) return false;
        job.SetStatus(JobStatus.Running);
        return true;
    }

    private async Task DispatchLoopAsync()
    {
        var ct = _shutdown.Token;
        while (!ct.IsCancellationRequested)
        {
            try { await _wake.WaitAsync(TimeSpan.FromSeconds(1), ct).ConfigureAwait(false); }
            catch (OperationCanceledException) { break; }

            while (!_queuePaused && Volatile.Read(ref _running) < Math.Max(1, _options.MaxConcurrency()))
            {
                ConversionJob? next;
                lock (_gate) next = _jobs.FirstOrDefault(j => j.Status == JobStatus.Queued);
                if (next is null) break;
                Interlocked.Increment(ref _running);
                next.MarkStarted();
                _ = Task.Run(async () =>
                {
                    try { await RunJobAsync(next, ct).ConfigureAwait(false); }
                    finally
                    {
                        Interlocked.Decrement(ref _running);
                        _wake.Release();
                    }
                }, CancellationToken.None);
            }
        }
    }

    private int ThreadsPerJob()
    {
        var concurrency = Math.Max(1, _options.MaxConcurrency());
        // Leave headroom so the rest of Windows stays responsive.
        return Math.Clamp((Environment.ProcessorCount - 1) / concurrency, 1, 16);
    }

    private async Task RunJobAsync(ConversionJob job, CancellationToken shutdown)
    {
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(shutdown);
        job.Cancellation = cts;
        var ct = cts.Token;
        var request = job.Request;
        OutputTarget? target = null;
        var stopwatch = Stopwatch.StartNew();
        AppLog.Info($"Job {job.Id:N} started: {request.Source.Kind} → {request.FormatId}");

        try
        {
            if (_options.Authorize?.Invoke(request) is string notAllowed)
                throw new JobFailure(new(ErrorCategory.UnsupportedSource, "Part of Premium", notAllowed + " Nothing was converted."));

            if (!File.Exists(request.Source.FilePath))
                throw new JobFailure(new(ErrorCategory.SourceMissing, "Source file not found", "The original file was moved, renamed or deleted after it was added."));

            var encoders = await _engine.GetEncoderSupportAsync(ct).ConfigureAwait(false);
            var planner = new ConversionPlanner(encoders);
            request = request with { AllowHardwareAcceleration = request.AllowHardwareAcceleration && _options.AllowHardwareAcceleration() };

            ConversionPlan preview;
            try { preview = planner.Preview(request); }
            catch (PlanException e) { throw new JobFailure(new(ErrorCategory.UnsupportedSource, "Can't convert with these settings", e.Message)); }
            if (preview.IsBlocked)
                throw new JobFailure(new(ErrorCategory.Unknown, "Needs your approval", preview.Notices.First(n => n.RequiresConfirmation).Message));

            try
            {
                target = _paths.Reserve(request.Source.FilePath, request.OutputDirectory, request.OutputBaseName, request.Format.Extension,
                    request.Collision == CollisionPolicy.OverwriteApproved);
            }
            catch (OutputPathException e) { throw new JobFailure(new(ErrorCategory.OutputInvalid, "Destination unavailable", e.Message)); }

            EnsureDiskSpace(target.TempPath, preview, request.Source);

            var plan = planner.Plan(request, target.TempPath, ThreadsPerJob());
            job.SetPlan(plan);
            var result = await RunPlanAsync(job, plan, stopwatch, ct).ConfigureAwait(false);

            // Hardware encoders can fail on unusual inputs; retry once with software encoding.
            if (result.ExitCode != 0 && !result.Cancelled && plan.UsesHardwareEncoder)
            {
                AppLog.Warn($"Job {job.Id:N}: hardware encoder {plan.VideoEncoder} failed, retrying in software.");
                _temp.TryDeleteOwnTemp(target.TempPath);
                _temp.Unregister(target.TempPath);
                job.MarkHardwareFallback();
                plan = planner.Plan(request with { AllowHardwareAcceleration = false }, target.TempPath, ThreadsPerJob());
                job.SetPlan(plan);
                result = await RunPlanAsync(job, plan, stopwatch, ct).ConfigureAwait(false);
            }

            if (result.Cancelled || ct.IsCancellationRequested)
                throw new JobFailure(new(ErrorCategory.Cancelled, "Cancelled", "The conversion was cancelled."));
            if (result.ExitCode != 0)
                throw new JobFailure(ErrorClassifier.Classify(result));

            // Target size: encoders can overshoot. If the result is clearly too big, re-encode once with a
            // bitrate corrected by how much the first attempt missed.
            if (request.Video.TargetSizeBytes is long wanted && request.Format.Kind == MediaKind.Video
                && new FileInfo(target.TempPath).Length is var firstSize && firstSize > wanted * 1.12)
            {
                AppLog.Info($"Job {job.Id:N}: {firstSize * 100 / wanted}% of target size; re-encoding with a corrected bitrate.");
                _temp.TryDeleteOwnTemp(target.TempPath);
                _temp.Unregister(target.TempPath);
                var scale = request.Video.TargetBitrateScale * wanted * 0.95 / firstSize;
                request = request with { Video = request.Video with { TargetBitrateScale = scale } };
                plan = planner.Plan(request with { AllowHardwareAcceleration = request.AllowHardwareAcceleration && !job.UsedHardwareFallback }, target.TempPath, ThreadsPerJob());
                job.SetPlan(plan);
                job.MarkSecondPass();
                result = await RunPlanAsync(job, plan, stopwatch, ct).ConfigureAwait(false);
                if (result.Cancelled || ct.IsCancellationRequested)
                    throw new JobFailure(new(ErrorCategory.Cancelled, "Cancelled", "The conversion was cancelled."));
                if (result.ExitCode != 0)
                    throw new JobFailure(ErrorClassifier.Classify(result));
            }

            job.SetStatus(JobStatus.Finalizing);
            var expectAudio = request.Format.Kind == MediaKind.Video && request.Video.AudioTracks != AudioTrackMode.None && request.Source.AudioStreams.Count > 0;
            var (ok, problem) = await _engine.ValidateOutputAsync(target.TempPath, request.Format.Kind, expectAudio, ct).ConfigureAwait(false);
            if (!ok)
                throw new JobFailure(new(ErrorCategory.OutputValidationFailed, "The result didn't pass checks",
                    "The converted file couldn't be verified, so it wasn't kept.", problem));

            File.SetAttributes(target.TempPath, FileAttributes.Normal);
            string final;
            try { final = _paths.Finalize(target, request.Source.FilePath); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            { throw new JobFailure(new(ErrorCategory.AccessDenied, "Couldn't save the file", "The finished file couldn't be moved into the destination folder. The existing file may be open in another app.", e.Message)); }
            _temp.Unregister(target.TempPath);

            var size = new FileInfo(final).Length;
            job.SetProgress(1, stopwatch.Elapsed, TimeSpan.Zero, job.Speed);
            job.Complete(final, size);
            AppLog.Info($"Job {job.Id:N} completed in {stopwatch.Elapsed.TotalSeconds:0.0}s");
            Record(job, HistoryStatus.Completed, null, stopwatch.Elapsed);
        }
        catch (JobFailure f)
        {
            Cleanup(target);
            job.Fail(f.Error);
            AppLog.Warn($"Job {job.Id:N} ended: {f.Error.Category}");
            Record(job, f.Error.Category == ErrorCategory.Cancelled ? HistoryStatus.Cancelled : HistoryStatus.Failed, f.Error.Title, stopwatch.Elapsed);
        }
        catch (OperationCanceledException)
        {
            Cleanup(target);
            job.Fail(new(ErrorCategory.Cancelled, "Cancelled", "The conversion was cancelled."));
            Record(job, HistoryStatus.Cancelled, null, stopwatch.Elapsed);
        }
        catch (EngineUnavailableException e)
        {
            Cleanup(target);
            job.Fail(e.Error);
            Record(job, HistoryStatus.Failed, e.Error.Title, stopwatch.Elapsed);
        }
        catch (Exception e)
        {
            Cleanup(target);
            AppLog.Error($"Job {job.Id:N} crashed", e);
            job.Fail(new(ErrorCategory.Unknown, "Conversion failed", "An unexpected problem stopped this conversion.", e.ToString()));
            Record(job, HistoryStatus.Failed, "Unexpected error", stopwatch.Elapsed);
        }
        finally
        {
            if (target is not null) _paths.Release(target.FinalPath);
            job.Cancellation = null;
            JobFinished?.Invoke(job);
        }
    }

    private async Task<ToolResult> RunPlanAsync(ConversionJob job, ConversionPlan plan, Stopwatch stopwatch, CancellationToken ct)
    {
        _temp.Register(plan.OutputPath);
        job.SetStatus(JobStatus.Running);
        if (_queuePaused) Pause(job);
        job.SetProgress(plan.ExpectedDuration is null ? null : 0, stopwatch.Elapsed, null, null);

        var lastReport = 0L;
        var result = await _engine.RunAsync(plan, sample =>
        {
            var now = Environment.TickCount64;
            if (now - lastReport < 200 && !sample.IsEnd) return; // throttle UI updates
            lastReport = now;
            var fraction = ProgressParser.Fraction(sample, plan.ExpectedDuration);
            TimeSpan? remaining = null;
            // Only estimate time remaining once there's enough real data to make it meaningful.
            if (fraction is double f and > 0.03 && stopwatch.Elapsed.TotalSeconds > 3)
                remaining = TimeSpan.FromSeconds(stopwatch.Elapsed.TotalSeconds * (1 - f) / f);
            job.SetProgress(fraction, stopwatch.Elapsed, remaining, sample.Speed);
        }, job.Control, ct).ConfigureAwait(false);
        return result;
    }

    private static void EnsureDiskSpace(string tempPath, ConversionPlan preview, MediaInfo source)
    {
        try
        {
            var root = Path.GetPathRoot(Path.GetFullPath(tempPath));
            if (string.IsNullOrEmpty(root) || root.StartsWith(@"\\", StringComparison.Ordinal)) return;
            var drive = new DriveInfo(root);
            var needed = preview.Estimate?.HighBytes ?? source.FileSize;
            if (drive.IsReady && drive.AvailableFreeSpace < needed + 50L * 1024 * 1024)
                throw new JobFailure(new(ErrorCategory.DiskFull, "Not enough disk space",
                    $"The destination drive has {ConversionPlanner.FormatSize(drive.AvailableFreeSpace)} free, but this conversion may need about {ConversionPlanner.FormatSize(needed)}."));
        }
        catch (Exception e) when (e is ArgumentException or IOException or UnauthorizedAccessException) { }
    }

    private void Cleanup(OutputTarget? target)
    {
        if (target is null) return;
        if (_temp.TryDeleteOwnTemp(target.TempPath)) _temp.Unregister(target.TempPath);
    }

    private void Record(ConversionJob job, HistoryStatus status, string? error, TimeSpan elapsed)
    {
        if (_history is null || !_options.HistoryEnabled()) return;
        if (status == HistoryStatus.Cancelled && job.StartedAt is null) return;
        try
        {
            var src = job.Request.Source;
            _history.Add(new HistoryEntry
            {
                SourcePath = src.FilePath,
                OutputPath = job.OutputPath,
                SourceFormat = FriendlySourceFormat(src.FilePath),
                TargetFormat = job.Request.Format.DisplayName,
                CompletedAt = DateTimeOffset.Now,
                SourceSize = src.FileSize,
                OutputSize = job.OutputSize,
                Status = status,
                ErrorMessage = error,
                Settings = job.SettingsSummary,
                DurationSeconds = elapsed.TotalSeconds,
                IsCompression = job.Request.IsCompression,
            });
        }
        catch (Exception e) when (e is Microsoft.Data.Sqlite.SqliteException or IOException)
        {
            AppLog.Error("Couldn't write history entry", e);
        }
    }

    /// <summary>Names the source format the same way output formats are named ("jpg" → "JPEG").</summary>
    public static string FriendlySourceFormat(string path)
    {
        var ext = Path.GetExtension(path).ToLowerInvariant();
        var match = FormatCatalog.All.FirstOrDefault(f => f.Extension == ext);
        return match?.DisplayName ?? ext switch
        {
            ".jpeg" or ".jpe" or ".jfif" => "JPEG",
            ".tif" => "TIFF",
            ".mpeg" => "MPEG",
            ".m4v" => "MP4",
            ".oga" => "OGG",
            _ => ext.TrimStart('.').ToUpperInvariant(),
        };
    }

    public async ValueTask DisposeAsync()
    {
        CancelAll();
        _shutdown.Cancel();
        try { await _dispatcher.WaitAsync(TimeSpan.FromSeconds(5)).ConfigureAwait(false); } catch (TimeoutException) { } catch (OperationCanceledException) { }
        // Give running jobs a moment to clean up their temp files.
        var deadline = Environment.TickCount64 + 5000;
        while (Volatile.Read(ref _running) > 0 && Environment.TickCount64 < deadline) await Task.Delay(50).ConfigureAwait(false);
        _shutdown.Dispose();
    }

    private sealed class JobFailure(ConversionError error) : Exception(error.Message)
    {
        public ConversionError Error { get; } = error;
    }
}
