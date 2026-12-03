namespace ConvertStudio.Core.Conversion;

public enum NoticeSeverity { Info, Warning }

public enum NoticeCode
{
    QualityLoss,
    LosslessFromLossySource,
    TransparencyRemoved,
    AnimationReduced,
    MetadataNotKept,
    SubtitlesDropped,
    AudioDownmixed,
    HdrToneMapped,
    FrameRateAdjusted,
    ResolutionKept,
    OriginalNotPossible,
    BitDepthReduced,
    GifPaletteLimit,
    TargetSizeTooSmall,
    StreamCopy,
    ExtraAudioTracksDropped,
}

/// <summary>
/// Something the user should know about a conversion. Notices with <see cref="RequiresConfirmation"/> block
/// the conversion until the user explicitly approves (e.g. flattening transparency for JPEG).
/// </summary>
public sealed record PlanNotice(NoticeCode Code, NoticeSeverity Severity, string Title, string Message, bool RequiresConfirmation = false);

/// <summary>An estimated output size. Always presented as an estimate, never as a guarantee.</summary>
public sealed record SizeEstimate(long LowBytes, long HighBytes, string Basis)
{
    public long MidBytes => (LowBytes + HighBytes) / 2;
}

public sealed record ConversionPlan
{
    public required IReadOnlyList<string> Arguments { get; init; }
    public required string OutputPath { get; init; }
    public TimeSpan? ExpectedDuration { get; init; }
    public IReadOnlyList<PlanNotice> Notices { get; init; } = [];
    public bool IsLossy { get; init; }
    public bool IsStreamCopy { get; init; }
    public string? VideoEncoder { get; init; }
    public string? AudioEncoder { get; init; }
    public bool UsesHardwareEncoder { get; init; }
    public SizeEstimate? Estimate { get; init; }

    /// <summary>Human-readable summary of the settings, e.g. "H.264 · 1080p · 6.2 Mbps · AAC 160 kbps".</summary>
    public string SettingsSummary { get; init; } = "";

    public bool IsBlocked => Notices.Any(n => n.RequiresConfirmation);
}

/// <summary>Thrown when a request cannot be planned. The message is safe to show to users.</summary>
public sealed class PlanException(string userMessage) : Exception(userMessage);
