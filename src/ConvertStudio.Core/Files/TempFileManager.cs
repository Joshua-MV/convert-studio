using System.Text.RegularExpressions;

namespace ConvertStudio.Core.Files;

/// <summary>
/// Tracks every temporary file the app creates so that, after a crash or power loss, leftovers can be removed.
/// Cleanup only ever deletes:
/// <list type="bullet">
/// <item>paths recorded in the journal whose file name matches the app's own temp-name pattern, or</item>
/// <item>files inside the app's private temp directory.</item>
/// </list>
/// It never deletes anything else, never follows directory links, and never recurses outside its own folder.
/// </summary>
public sealed partial class TempFileManager
{
    private readonly string _journalPath;
    private readonly Lock _gate = new();

    [GeneratedRegex(@"^\.~cs-[0-9a-f]{32}\.partial$", RegexOptions.CultureInvariant)]
    private static partial Regex TempNamePattern();

    public TempFileManager(string appDataRoot)
    {
        AppTempDirectory = Path.Combine(appDataRoot, "Temp");
        Directory.CreateDirectory(AppTempDirectory);
        _journalPath = Path.Combine(appDataRoot, "temp-journal.txt");
    }

    /// <summary>Private scratch folder for thumbnails and probes.</summary>
    public string AppTempDirectory { get; }

    public static bool IsOwnTempName(string path) => TempNamePattern().IsMatch(Path.GetFileName(path));

    public void Register(string tempPath)
    {
        if (!IsOwnTempName(tempPath)) throw new ArgumentException("Not an application temp file name.", nameof(tempPath));
        lock (_gate) File.AppendAllLines(_journalPath, [tempPath]);
    }

    public void Unregister(string tempPath)
    {
        lock (_gate)
        {
            if (!File.Exists(_journalPath)) return;
            var remaining = File.ReadAllLines(_journalPath).Where(l => !string.Equals(l, tempPath, StringComparison.OrdinalIgnoreCase)).ToArray();
            WriteJournal(remaining);
        }
    }

    /// <summary>Deletes a temp file this app created. Returns false if it refused or failed.</summary>
    public bool TryDeleteOwnTemp(string tempPath)
    {
        if (!IsOwnTempName(tempPath)) return false;
        try
        {
            var info = new FileInfo(tempPath);
            if (info.Exists && !info.Attributes.HasFlag(FileAttributes.ReparsePoint) && !info.Attributes.HasFlag(FileAttributes.Directory))
            {
                info.Attributes = FileAttributes.Normal;
                info.Delete();
            }
            return true;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return false; }
    }

    /// <summary>Removes leftovers from interrupted sessions. Safe to call at start-up.</summary>
    public int CleanupAbandoned(TimeSpan scratchMaxAge)
    {
        var removed = 0;
        lock (_gate)
        {
            if (File.Exists(_journalPath))
            {
                var keep = new List<string>();
                foreach (var path in File.ReadAllLines(_journalPath).Where(l => l.Length > 0).Distinct(StringComparer.OrdinalIgnoreCase))
                {
                    if (!File.Exists(path)) continue;
                    if (TryDeleteOwnTemp(path)) removed++;
                    else keep.Add(path);
                }
                WriteJournal([.. keep]);
            }
        }

        return removed + ClearScratch(scratchMaxAge);
    }

    /// <summary>Deletes files in the app's private scratch folder (thumbnails, probes) older than <paramref name="maxAge"/>.</summary>
    public int ClearScratch(TimeSpan maxAge)
    {
        var removed = 0;
        try
        {
            var root = new DirectoryInfo(AppTempDirectory);
            var cutoff = DateTime.UtcNow - maxAge;
            foreach (var file in root.EnumerateFiles("*", new EnumerationOptions { RecurseSubdirectories = false, AttributesToSkip = FileAttributes.ReparsePoint }))
            {
                if (file.LastWriteTimeUtc > cutoff) continue;
                try { file.Delete(); removed++; } catch (IOException) { } catch (UnauthorizedAccessException) { }
            }
        }
        catch (DirectoryNotFoundException) { Directory.CreateDirectory(AppTempDirectory); }
        return removed;
    }

    public string NewScratchFile(string extension) =>
        Path.Combine(AppTempDirectory, Guid.NewGuid().ToString("N") + extension);

    private void WriteJournal(string[] lines)
    {
        var tmp = _journalPath + ".tmp";
        File.WriteAllLines(tmp, lines);
        File.Move(tmp, _journalPath, overwrite: true);
    }
}
