using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using ConvertStudio.Core.Engine;
using ConvertStudio.Core.Queue;
using ConvertStudio.Services;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml.Media.Imaging;

namespace ConvertStudio.ViewModels;

/// <summary>UI mirror of a <see cref="ConversionJob"/>. Updates arrive on worker threads and are marshalled here.</summary>
public sealed partial class JobViewModel : ObservableObject
{
    private readonly QueueViewModel _owner;
    private readonly DispatcherQueue _ui;
    private bool _pending;

    public JobViewModel(ConversionJob job, QueueViewModel owner, DispatcherQueue ui)
    {
        Job = job;
        _owner = owner;
        _ui = ui;
        job.Changed += _ =>
        {
            // Coalesce bursts of progress updates into one UI refresh.
            if (_pending) return;
            _pending = true;
            _ui.TryEnqueue(DispatcherQueuePriority.Low, () => { _pending = false; Refresh(); });
        };
        Refresh();
    }

    public ConversionJob Job { get; }
    public string Name => Job.Request.Source.FileName;
    [ObservableProperty] public partial string Route { get; set; } = "";
    public string KindGlyph => Format.KindGlyph(Job.Request.Source.Kind);

    [ObservableProperty] public partial BitmapImage? Thumbnail { get; set; }
    [ObservableProperty] public partial JobStatus Status { get; set; }
    [ObservableProperty] public partial double ProgressPercent { get; set; }
    [ObservableProperty] public partial bool IsIndeterminate { get; set; }
    [ObservableProperty] public partial string StatusText { get; set; } = "";
    [ObservableProperty] public partial string? DetailText { get; set; }
    [ObservableProperty] public partial string? ResultText { get; set; }
    [ObservableProperty] public partial string? ErrorTitle { get; set; }
    [ObservableProperty] public partial string? ErrorMessage { get; set; }
    [ObservableProperty] public partial string? TechnicalDetails { get; set; }
    [ObservableProperty] public partial bool IsActive { get; set; }
    [ObservableProperty] public partial bool IsRunning { get; set; }
    [ObservableProperty] public partial bool IsPaused { get; set; }
    [ObservableProperty] public partial bool IsCompleted { get; set; }
    [ObservableProperty] public partial bool IsFailed { get; set; }
    [ObservableProperty] public partial bool CanRetry { get; set; }
    [ObservableProperty] public partial bool ShowProgress { get; set; }
    [ObservableProperty] public partial bool ShowPlainStatus { get; set; }

    // Before / after bars for finished jobs
    [ObservableProperty] public partial string? BeforeText { get; set; }
    [ObservableProperty] public partial string? AfterText { get; set; }
    [ObservableProperty] public partial Microsoft.UI.Xaml.GridLength BeforeFill { get; set; } = Star(1);
    [ObservableProperty] public partial Microsoft.UI.Xaml.GridLength BeforeRest { get; set; } = Star(0);
    [ObservableProperty] public partial Microsoft.UI.Xaml.GridLength AfterFill { get; set; } = Star(1);
    [ObservableProperty] public partial Microsoft.UI.Xaml.GridLength AfterRest { get; set; } = Star(0);

    private static Microsoft.UI.Xaml.GridLength Star(double v) => new(Math.Max(v, 0), Microsoft.UI.Xaml.GridUnitType.Star);

    public bool HasThumbnail => Thumbnail is not null;
    partial void OnThumbnailChanged(BitmapImage? value) => OnPropertyChanged(nameof(HasThumbnail));

    private void Refresh()
    {
        var j = Job;
        Status = j.Status;
        var route = $"{Core.Queue.ConversionQueue.FriendlySourceFormat(j.Request.Source.FilePath)}  →  {j.Request.Format.DisplayName}";
        Route = j.OutputPath is { } output ? $"{route}  ·  saved as {System.IO.Path.GetFileName(output)}" : route;
        IsActive = j.IsActive || j.Status == JobStatus.Queued;
        IsRunning = j.Status == JobStatus.Running;
        IsPaused = j.Status == JobStatus.Paused;
        IsCompleted = j.Status == JobStatus.Completed;
        IsFailed = j.Status == JobStatus.Failed;
        CanRetry = j.Status is JobStatus.Failed or JobStatus.Cancelled && (j.Error?.CanRetry ?? true);
        ShowProgress = j.Status is JobStatus.Preparing or JobStatus.Running or JobStatus.Paused or JobStatus.Finalizing;
        ShowPlainStatus = !IsRunning && !IsCompleted && !IsFailed;

        // Determinate only when FFmpeg is reporting real progress against a known duration.
        IsIndeterminate = j.Status is JobStatus.Preparing or JobStatus.Finalizing || j.Status == JobStatus.Running && j.Progress is null;
        ProgressPercent = (j.Progress ?? 0) * 100;

        StatusText = j.Status switch
        {
            JobStatus.Queued => "Waiting",
            JobStatus.Preparing => "Preparing",
            JobStatus.Running when j.Progress is double p => $"{p * 100:0}%",
            JobStatus.Running => "Converting",
            JobStatus.Paused => "Paused",
            JobStatus.Finalizing => "Checking result",
            JobStatus.Completed => "Done",
            JobStatus.Failed => "Failed",
            JobStatus.Cancelled => "Cancelled",
            _ => "",
        };

        var detail = new List<string>();
        if (j.Status is JobStatus.Running or JobStatus.Paused)
        {
            detail.Add(Format.Duration(j.Elapsed) + " elapsed");
            if (j.Remaining is TimeSpan r && j.Status == JobStatus.Running) detail.Add("about " + Format.Duration(r) + " left");
            if (j.Speed is double s && s > 0) detail.Add($"{s:0.0}× speed");
        }
        if (j.SettingsSummary is { Length: > 0 } summary && j.Status != JobStatus.Completed) detail.Add(summary);
        if (j.UsedHardwareFallback) detail.Add("used software encoding");
        DetailText = detail.Count > 0 ? string.Join("  ·  ", detail) : null;

        if (j.Status == JobStatus.Completed && j.OutputSize is long outSize)
        {
            var src = j.Request.Source.FileSize;
            var saved = src - outSize;
            BeforeText = Format.Size(src);
            AfterText = Format.Size(outSize);
            var scale = (double)Math.Max(Math.Max(src, outSize), 1);
            BeforeFill = Star(src / scale); BeforeRest = Star(1 - src / scale);
            AfterFill = Star(outSize / scale); AfterRest = Star(1 - outSize / scale);
            ResultText = saved > 0
                ? $"Saved {Format.Size(saved)} ({(double)saved / src * 100:0}%)"
                : outSize > src * 1.02 ? $"{((double)outSize / src - 1) * 100:0}% larger than the original" : "About the same size";
            if (j.Request.Video.TargetSizeBytes is long wanted)
                ResultText += outSize > wanted * 1.12
                    ? $"  ·  {Format.Size(outSize - wanted)} over your {Format.Size(wanted)} target"
                    : $"  ·  target {Format.Size(wanted)}" + (j.UsedSecondPass ? " (refined in a second pass)" : "");
            else if (j.Request.IsCompression && j.Estimate is { } e)
                ResultText += $"  ·  estimated {Format.Estimate(e)}";
            if (j.FinishedAt is { } done && j.StartedAt is { } started)
                ResultText += done - started < TimeSpan.FromSeconds(1) ? "  ·  took under a second" : $"  ·  took {Format.Duration(done - started)}";
        }
        else ResultText = null;

        ErrorTitle = j.Error?.Title;
        ErrorMessage = j.Error?.Message;
        TechnicalDetails = j.Error?.TechnicalDetails;
        _owner.OnJobUpdated();
    }

    public override string ToString() => $"{Name}, {StatusText}";

    [RelayCommand] private void Pause() => _owner.Queue.Pause(Job);
    [RelayCommand] private void Resume() => _owner.Queue.Resume(Job);
    [RelayCommand] private void Cancel() => _owner.Queue.Cancel(Job);
    [RelayCommand] private void Retry() => _owner.Queue.Retry(Job);
    [RelayCommand] private void Remove() => _owner.Queue.Remove(Job);
    [RelayCommand] private void OpenFile() => _owner.Shell.OpenFile(Job.OutputPath);
    [RelayCommand] private void Reveal() => _owner.Shell.RevealInExplorer(Job.OutputPath ?? Job.Request.OutputDirectory ?? Job.Request.Source.FilePath);
    [RelayCommand] private Task ShowErrorAsync() => Job.Error is { } e ? _owner.Dialogs.ShowErrorAsync(e) : Task.CompletedTask;
}

public enum SegmentKind { Done, Converting, Failed, Waiting }

public sealed record JobSegment(SegmentKind Kind, double Progress);

public sealed partial class QueueViewModel : ObservableObject
{
    private DispatcherQueue? _ui;
    private readonly ThumbnailService _thumbnails;
    private readonly NotificationService _notifications;
    private int _finishedSinceIdle;
    private int _failedSinceIdle;

    public QueueViewModel(ConversionQueue queue, ShellService shell, DialogService dialogs, ThumbnailService thumbnails, NotificationService notifications)
    {
        Queue = queue;
        Shell = shell;
        Dialogs = dialogs;
        _thumbnails = thumbnails;
        _notifications = notifications;
    }

    public ConversionQueue Queue { get; }
    public ShellService Shell { get; }
    public DialogService Dialogs { get; }
    public ObservableCollection<JobViewModel> Jobs { get; } = [];

    [ObservableProperty] public partial int ActiveCount { get; set; }
    [ObservableProperty] public partial string OverallText { get; set; } = "";
    [ObservableProperty] public partial double OverallPercent { get; set; }
    [ObservableProperty] public partial bool HasJobs { get; set; }
    [ObservableProperty] public partial bool HasFinished { get; set; }
    [ObservableProperty] public partial bool HasActive { get; set; }
    [ObservableProperty] public partial bool HasFailed { get; set; }
    [ObservableProperty] public partial bool IsQueuePaused { get; set; }
    [ObservableProperty] public partial string? FailedText { get; set; }
    [ObservableProperty] public partial string? SoFarText { get; set; }

    /// <summary>One entry per job, oldest first, for the segmented overall bar.</summary>
    [ObservableProperty] public partial IReadOnlyList<JobSegment> Segments { get; set; } = [];

    public void Attach(DispatcherQueue ui)
    {
        _ui = ui;
        Queue.JobsChanged += () => ui.TryEnqueue(Sync);
        Queue.JobFinished += job => ui.TryEnqueue(() => OnFinished(job));
        Sync();
    }

    private void Sync()
    {
        var current = Queue.Jobs;
        foreach (var vm in Jobs.Where(vm => !current.Contains(vm.Job)).ToList()) Jobs.Remove(vm);
        foreach (var job in current.Where(j => Jobs.All(vm => vm.Job != j)))
        {
            var vm = new JobViewModel(job, this, _ui!);
            Jobs.Insert(0, vm);
            _ = LoadThumbAsync(vm);
        }
        IsQueuePaused = Queue.IsPaused;
        OnJobUpdated();
    }

    private async Task LoadThumbAsync(JobViewModel vm)
    {
        var bmp = await _thumbnails.GetAsync(vm.Job.Request.Source);
        if (bmp is not null) vm.Thumbnail = bmp;
    }

    public void OnJobUpdated()
    {
        var jobs = Jobs.Select(j => j.Job).ToList();
        ActiveCount = jobs.Count(j => j.IsActive || j.Status == JobStatus.Queued);
        HasJobs = jobs.Count > 0;
        HasFinished = jobs.Any(j => j.IsFinished);
        HasActive = ActiveCount > 0;
        HasFailed = jobs.Any(j => j.Status == JobStatus.Failed);
        var done = jobs.Count(j => j.Status == JobStatus.Completed);
        var failed = jobs.Count(j => j.Status == JobStatus.Failed);
        var total = jobs.Count(j => j.Status != JobStatus.Cancelled);
        OverallPercent = total == 0 ? 0 : jobs.Where(j => j.Status != JobStatus.Cancelled).Sum(j => j.Status == JobStatus.Completed || j.Status == JobStatus.Failed ? 1 : j.Progress ?? 0) / total * 100;
        OverallText = total == 0 ? "" : ActiveCount > 0
            ? $"{done} of {total} done"
            : failed > 0 ? $"Finished · {done} done" : $"All {done} done";
        FailedText = failed > 0 ? $"{failed} failed" : null;

        var finished = jobs.Where(j => j.Status == JobStatus.Completed && j.OutputSize is not null).ToList();
        if (finished.Count > 0)
        {
            long before = finished.Sum(j => j.Request.Source.FileSize), after = finished.Sum(j => j.OutputSize!.Value);
            SoFarText = $"So far: {Format.Size(before)} → {Format.Size(after)}" + (before > after ? $" · saved {Format.Size(before - after)}" : "");
        }
        else SoFarText = null;

        Segments = jobs.Where(j => j.Status != JobStatus.Cancelled).Reverse().Select(j => new JobSegment(
            j.Status switch
            {
                JobStatus.Completed => SegmentKind.Done,
                JobStatus.Failed => SegmentKind.Failed,
                JobStatus.Queued => SegmentKind.Waiting,
                _ => SegmentKind.Converting,
            },
            j.Status == JobStatus.Completed ? 1 : j.Progress ?? 0)).ToList();
    }

    private void OnFinished(ConversionJob job)
    {
        if (job.Status == JobStatus.Completed) _finishedSinceIdle++;
        if (job.Status == JobStatus.Failed) _failedSinceIdle++;
        if (ActiveCount == 0 && _finishedSinceIdle + _failedSinceIdle > 0)
        {
            var msg = _failedSinceIdle == 0
                ? $"{_finishedSinceIdle} file(s) converted successfully."
                : $"{_finishedSinceIdle} converted, {_failedSinceIdle} failed. Open Convert Studio for details.";
            if (!IsWindowActive) _notifications.Notify("Conversions finished", msg);
            _finishedSinceIdle = _failedSinceIdle = 0;
        }
    }

    public static bool IsWindowActive { get; set; } = true;

    [RelayCommand]
    private void TogglePause()
    {
        if (Queue.IsPaused) Queue.ResumeAll(); else Queue.PauseAll();
        IsQueuePaused = Queue.IsPaused;
    }

    [RelayCommand]
    private async Task CancelAllAsync()
    {
        if (ActiveCount == 0) return;
        if (await Dialogs.ConfirmAsync("Cancel all conversions?", "Conversions that haven't finished will stop, and no partial files will be kept.", "Cancel all", destructive: true))
            Queue.CancelAll();
    }

    [RelayCommand]
    private void ClearFinished() => Queue.ClearFinished();

    [RelayCommand]
    private void RetryFailed()
    {
        foreach (var j in Jobs.Where(j => j.CanRetry && j.IsFailed).ToList()) Queue.Retry(j.Job);
    }
}
