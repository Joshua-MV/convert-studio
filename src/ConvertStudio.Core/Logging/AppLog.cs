using System.Globalization;
using ConvertStudio.Core.Files;

namespace ConvertStudio.Core.Logging;

public enum LogLevel { Debug, Info, Warning, Error }

/// <summary>
/// Minimal local diagnostic log. Stays on this PC; nothing is ever sent anywhere.
/// Messages are redacted so the user's profile path is not recorded, and callers log job IDs and error
/// categories rather than file names. Logs older than 7 days are deleted.
/// </summary>
public static class AppLog
{
    private static readonly Lock Gate = new();
    private static string? _directory;

    public static void Initialize(string appDataRoot)
    {
        _directory = Path.Combine(appDataRoot, "Logs");
        System.IO.Directory.CreateDirectory(_directory);
        try
        {
            foreach (var f in new DirectoryInfo(_directory).EnumerateFiles("app-*.log"))
                if (f.LastWriteTimeUtc < DateTime.UtcNow.AddDays(-7)) f.Delete();
        }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }

    public static string? Directory => _directory;

    public static void Debug(string message) => Write(LogLevel.Debug, message);
    public static void Info(string message) => Write(LogLevel.Info, message);
    public static void Warn(string message) => Write(LogLevel.Warning, message);
    public static void Error(string message, Exception? e = null) =>
        Write(LogLevel.Error, e is null ? message : $"{message} ({e.GetType().Name}: {e.Message})");

    private static void Write(LogLevel level, string message)
    {
#if !DEBUG
        if (level == LogLevel.Debug) return;
#endif
        if (_directory is null) return;
        var line = $"{DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss.fff", CultureInfo.InvariantCulture)} [{level}] {FileNames.Redact(message)}";
        try
        {
            lock (Gate)
                File.AppendAllLines(Path.Combine(_directory, $"app-{DateTime.Now:yyyyMMdd}.log"), [line]);
        }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }
}
