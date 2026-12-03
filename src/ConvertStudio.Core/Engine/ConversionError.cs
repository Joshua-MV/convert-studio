namespace ConvertStudio.Core.Engine;

public enum ErrorCategory
{
    Unknown,
    SourceMissing,
    SourceDamaged,
    UnsupportedSource,
    DiskFull,
    AccessDenied,
    OutputInvalid,
    EncoderFailed,
    TimedOut,
    Cancelled,
    EngineMissing,
    EngineTampered,
    OutputValidationFailed,
}

/// <summary>A failure explained for people, with the raw engine output kept separately for advanced users.</summary>
public sealed record ConversionError(ErrorCategory Category, string Title, string Message, string? TechnicalDetails = null)
{
    public bool CanRetry => Category is not (ErrorCategory.SourceMissing or ErrorCategory.UnsupportedSource or ErrorCategory.EngineTampered);
}

public static class ErrorClassifier
{
    public static ConversionError Classify(ToolResult result, string? technicalDetails = null)
    {
        var details = technicalDetails ?? string.Join(Environment.NewLine, result.StdErrTail);
        var text = details.ToLowerInvariant();

        if (result.Cancelled)
            return new(ErrorCategory.Cancelled, "Cancelled", "The conversion was cancelled. No output file was kept.", null);
        if (result.TimedOut)
            return new(ErrorCategory.TimedOut, "Conversion stopped responding",
                "The media engine stopped making progress, so the conversion was stopped. The file may be damaged or unusually complex.", details);
        if (text.Contains("no space left") || text.Contains("disk full") || text.Contains("not enough space"))
            return new(ErrorCategory.DiskFull, "Not enough disk space",
                "The destination drive ran out of space. Free up some space or choose another destination, then retry.", details);
        if (text.Contains("permission denied") || text.Contains("access is denied") || text.Contains("operation not permitted"))
            return new(ErrorCategory.AccessDenied, "Can't write to the destination",
                "Windows denied access to the destination folder or file. It may be read-only, protected, or open in another app.", details);
        if (text.Contains("no such file or directory") && text.Contains("file:"))
            return new(ErrorCategory.SourceMissing, "Source file not found",
                "The original file was moved, renamed or deleted after it was added.", details);
        if (text.Contains("invalid data found when processing input") || text.Contains("moov atom not found")
            || text.Contains("error while decoding") || text.Contains("corrupt") || text.Contains("invalid nal")
            || text.Contains("end of file") || text.Contains("truncat"))
            return new(ErrorCategory.SourceDamaged, "The file appears to be damaged",
                "The source file couldn't be read completely. It may be incomplete, corrupted, or not really a media file.", details);
        if (text.Contains("decoder") && (text.Contains("not found") || text.Contains("unsupported")) || text.Contains("unknown codec"))
            return new(ErrorCategory.UnsupportedSource, "Unsupported format inside this file",
                "This file uses a compression format that Convert Studio can't read.", details);
        if (text.Contains("error while opening encoder") || text.Contains("could not open encoder") || text.Contains("encoder")
            || text.Contains("amf") || text.Contains("mft") || text.Contains("nvenc") || text.Contains("qsv"))
            return new(ErrorCategory.EncoderFailed, "The encoder couldn't process this file",
                "The selected encoder failed with these settings. Try a different format or quality preset.", details);
        return new(ErrorCategory.Unknown, "Conversion failed",
            "Something went wrong while converting this file. See the technical details for more information.", details);
    }
}
