using ConvertStudio.Core.Conversion;
using ConvertStudio.Core.Engine;

namespace ConvertStudio.Core.Queue;

public enum JobStatus
{
    Queued,
    Preparing,
    Running,
    Paused,
    Finalizing,
    Completed,
    Failed,
    Cancelled,
}

/// <summary>
/// A conversion in the queue. State changes are raised on background threads through <see cref="Changed"/>;
/// the UI layer marshals them to the dispatcher.
/// </summary>
public sealed class ConversionJob
{
    private readonly Lock _gate = new();
    internal CancellationTokenSource? Cancellation;
    internal readonly ConversionControl Control = new();

    public ConversionJob(ConversionRequest request)
    {
        Request = request;
    }

    public Guid Id { get; } = Guid.NewGuid();
    public ConversionRequest Request { get; private set; }
    public JobStatus Status { get; private set; } = JobStatus.Queued;

    /// <summary>0–1, or null when progress can't be measured (shown as indeterminate).</summary>
    public double? Progress { get; private set; }

    public TimeSpan Elapsed { get; private set; }
    public TimeSpan? Remaining { get; private set; }
    public double? Speed { get; private set; }
    public string? EncoderDescription { get; private set; }
    public string? SettingsSummary { get; private set; }
    public IReadOnlyList<PlanNotice> Notices { get; private set; } = [];
    public SizeEstimate? Estimate { get; private set; }
    public ConversionError? Error { get; private set; }
    public string? OutputPath { get; private set; }
    public long? OutputSize { get; private set; }
    public bool UsedHardwareFallback { get; private set; }
    public DateTimeOffset? StartedAt { get; private set; }
    public DateTimeOffset? FinishedAt { get; private set; }

    public bool IsFinished => Status is JobStatus.Completed or JobStatus.Failed or JobStatus.Cancelled;
    public bool IsActive => Status is JobStatus.Preparing or JobStatus.Running or JobStatus.Paused or JobStatus.Finalizing;

    public event Action<ConversionJob>? Changed;

    internal void Update(Action<ConversionJob> change)
    {
        lock (_gate) change(this);
        Changed?.Invoke(this);
    }

    internal void SetStatus(JobStatus s) => Update(j => j.Status = s);

    internal void SetPlan(ConversionPlan plan) => Update(j =>
    {
        j.SettingsSummary = plan.SettingsSummary;
        j.Notices = plan.Notices;
        j.Estimate = plan.Estimate;
        j.EncoderDescription = plan.VideoEncoder ?? plan.AudioEncoder;
    });

    internal void SetProgress(double? fraction, TimeSpan elapsed, TimeSpan? remaining, double? speed) => Update(j =>
    {
        j.Progress = fraction;
        j.Elapsed = elapsed;
        j.Remaining = remaining;
        j.Speed = speed;
    });

    internal void MarkStarted() => Update(j => { j.StartedAt = DateTimeOffset.Now; j.Status = JobStatus.Preparing; });

    internal void MarkHardwareFallback() => Update(j => j.UsedHardwareFallback = true);

    /// <summary>True when a target-size job needed a second, corrected encode.</summary>
    public bool UsedSecondPass { get; private set; }

    internal void MarkSecondPass() => Update(j => j.UsedSecondPass = true);

    internal void Complete(string outputPath, long size) => Update(j =>
    {
        j.Status = JobStatus.Completed;
        j.OutputPath = outputPath;
        j.OutputSize = size;
        j.Progress = 1;
        j.Remaining = TimeSpan.Zero;
        j.FinishedAt = DateTimeOffset.Now;
    });

    internal void Fail(ConversionError error) => Update(j =>
    {
        j.Status = error.Category == ErrorCategory.Cancelled ? JobStatus.Cancelled : JobStatus.Failed;
        j.Error = error.Category == ErrorCategory.Cancelled ? null : error;
        j.Remaining = null;
        j.FinishedAt = DateTimeOffset.Now;
    });

    internal void ResetForRetry() => Update(j =>
    {
        j.Status = JobStatus.Queued;
        j.Progress = null;
        j.Error = null;
        j.OutputPath = null;
        j.OutputSize = null;
        j.Elapsed = TimeSpan.Zero;
        j.Remaining = null;
        j.Speed = null;
        j.StartedAt = null;
        j.FinishedAt = null;
        j.UsedSecondPass = false;
        j.UsedHardwareFallback = false;
        j.Request = j.Request with { Id = Guid.NewGuid() };
    });
}
