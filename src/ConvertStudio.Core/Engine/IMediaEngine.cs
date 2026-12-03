using ConvertStudio.Core.Conversion;
using ConvertStudio.Core.Media;

namespace ConvertStudio.Core.Engine;

/// <summary>Lets the queue pause, resume and observe a running conversion.</summary>
public sealed class ConversionControl
{
    private ToolProcess? _process;
    private bool _pauseRequested;

    internal void Attach(ToolProcess process)
    {
        _process = process;
        if (_pauseRequested) process.Pause();
    }

    internal void Detach() => _process = null;

    public bool IsPaused => _process?.IsPaused ?? _pauseRequested;

    public bool Pause()
    {
        _pauseRequested = true;
        return _process?.Pause() ?? true;
    }

    public bool Resume()
    {
        _pauseRequested = false;
        return _process?.Resume() ?? true;
    }
}

public sealed class MediaProbeException(ConversionError error) : Exception(error.Message)
{
    public ConversionError Error { get; } = error;
}

public sealed class EngineUnavailableException(ConversionError error) : Exception(error.Message)
{
    public ConversionError Error { get; } = error;
}

/// <summary>The media processing engine. Implemented with FFmpeg; kept behind this interface so it can be replaced.</summary>
public interface IMediaEngine
{
    string Version { get; }

    Task VerifyAsync(CancellationToken ct = default);

    Task<MediaInfo> ProbeAsync(string path, CancellationToken ct = default);

    Task<EncoderSupport> GetEncoderSupportAsync(CancellationToken ct = default);

    Task<ToolResult> RunAsync(ConversionPlan plan, Action<ProgressSample>? onProgress, ConversionControl? control, CancellationToken ct);

    /// <summary>Checks a finished output is a readable media file of the expected kind.</summary>
    Task<(bool ok, string? problem)> ValidateOutputAsync(string path, MediaKind expectedKind, bool expectAudio, CancellationToken ct = default);

    Task<bool> ExtractThumbnailAsync(MediaInfo source, string outputPngPath, int maxSize, CancellationToken ct = default);
}
