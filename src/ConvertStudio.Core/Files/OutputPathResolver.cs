namespace ConvertStudio.Core.Files;

public sealed record OutputTarget(string FinalPath, string TempPath, bool WillOverwrite);

/// <summary>Raised when the destination can't be used. The message is suitable for users.</summary>
public sealed class OutputPathException(string message) : Exception(message);

/// <summary>
/// Decides where a conversion writes. Guarantees:
/// <list type="bullet">
/// <item>never overwrites an existing file unless the request explicitly carries the user's approval;</item>
/// <item>never writes over the source file, even with approval;</item>
/// <item>two queued jobs never get the same output name (names are reserved until released);</item>
/// <item>output always lands inside the chosen directory (no traversal via crafted names).</item>
/// </list>
/// FFmpeg writes to a hidden temporary file in the destination folder, which is renamed on success.
/// Keeping it on the same volume makes the final rename atomic.
/// </summary>
public sealed class OutputPathResolver
{
    public const string TempPrefix = ".~cs-";
    public const string TempSuffix = ".partial";

    private readonly HashSet<string> _reserved = new(StringComparer.OrdinalIgnoreCase);
    private readonly Lock _gate = new();

    public static string ValidateDirectory(string directory)
    {
        if (string.IsNullOrWhiteSpace(directory)) throw new OutputPathException("Choose a destination folder.");
        if (directory.StartsWith(@"\\?\", StringComparison.Ordinal) || directory.StartsWith(@"\\.\", StringComparison.Ordinal))
            throw new OutputPathException("This destination path isn't supported.");
        string full;
        try { full = Path.GetFullPath(directory); }
        catch (Exception e) when (e is ArgumentException or NotSupportedException or PathTooLongException)
        { throw new OutputPathException("The destination folder path isn't valid."); }
        if (!Directory.Exists(full)) throw new OutputPathException("The destination folder doesn't exist. It may have been moved or disconnected.");
        return full;
    }

    public OutputTarget Reserve(string sourcePath, string? outputDirectory, string? baseName, string extension, bool overwriteApproved)
    {
        var dir = ValidateDirectory(outputDirectory ?? Path.GetDirectoryName(Path.GetFullPath(sourcePath)) ?? "");
        var stem = FileNames.SanitizeBaseName(baseName ?? Path.GetFileNameWithoutExtension(sourcePath));
        var sourceFull = Path.GetFullPath(sourcePath);

        lock (_gate)
        {
            string candidate = Path.Combine(dir, stem + extension);
            var willOverwrite = false;
            for (var n = 1; ; n++)
            {
                EnsureInside(dir, candidate);
                var isSource = string.Equals(Path.GetFullPath(candidate), sourceFull, StringComparison.OrdinalIgnoreCase);
                var exists = File.Exists(candidate) || Directory.Exists(candidate);
                var reserved = _reserved.Contains(candidate);
                if (!isSource && !reserved && (!exists || overwriteApproved && File.Exists(candidate)))
                {
                    willOverwrite = exists;
                    break;
                }
                if (n > 9999) throw new OutputPathException("Couldn't find a free file name in the destination folder.");
                candidate = Path.Combine(dir, $"{stem} ({n}){extension}");
            }

            _reserved.Add(candidate);
            var temp = Path.Combine(dir, $"{TempPrefix}{Guid.NewGuid():N}{TempSuffix}");
            if (temp.Length >= 32_000 || candidate.Length >= 32_000) throw new OutputPathException("The destination path is too long.");
            return new OutputTarget(candidate, temp, willOverwrite);
        }
    }

    public void Release(string finalPath)
    {
        lock (_gate) _reserved.Remove(finalPath);
    }

    /// <summary>
    /// Moves the finished temporary file into place. If a file appeared at the destination in the meantime and
    /// overwriting wasn't approved, a new free name is chosen instead.
    /// </summary>
    public string Finalize(OutputTarget target, string sourcePath)
    {
        var final = target.FinalPath;
        if (!target.WillOverwrite && File.Exists(final))
        {
            var dir = Path.GetDirectoryName(final)!;
            var ext = Path.GetExtension(final);
            var replacement = Reserve(sourcePath, dir, Path.GetFileNameWithoutExtension(final), ext, false);
            Release(final);
            final = replacement.FinalPath;
        }
        File.Move(target.TempPath, final, overwrite: target.WillOverwrite);
        return final;
    }

    private static void EnsureInside(string dir, string candidate)
    {
        var full = Path.GetFullPath(candidate);
        var root = Path.TrimEndingDirectorySeparator(Path.GetFullPath(dir)) + Path.DirectorySeparatorChar;
        if (!full.StartsWith(root, StringComparison.OrdinalIgnoreCase) || Path.GetDirectoryName(full)!.Length + 1 != root.Length)
            throw new OutputPathException("The output name isn't valid.");
    }
}
