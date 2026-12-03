using System.Text;

namespace ConvertStudio.Core.Files;

public static class FileNames
{
    private static readonly HashSet<string> ReservedDeviceNames = new(StringComparer.OrdinalIgnoreCase)
    {
        "CON", "PRN", "AUX", "NUL", "CONIN$", "CONOUT$",
        "COM1", "COM2", "COM3", "COM4", "COM5", "COM6", "COM7", "COM8", "COM9", "COM¹", "COM²", "COM³",
        "LPT1", "LPT2", "LPT3", "LPT4", "LPT5", "LPT6", "LPT7", "LPT8", "LPT9", "LPT¹", "LPT²", "LPT³",
    };

    public const int MaxBaseNameLength = 180;

    /// <summary>
    /// Produces a safe file base name (no extension): strips path separators, control and invalid characters,
    /// trailing dots/spaces, and avoids reserved Windows device names. Never returns an empty string.
    /// </summary>
    public static string SanitizeBaseName(string? name)
    {
        if (string.IsNullOrWhiteSpace(name)) return "Converted";
        var invalid = Path.GetInvalidFileNameChars();
        var sb = new StringBuilder(name.Length);
        foreach (var c in name.Normalize(NormalizationForm.FormC))
        {
            if (char.IsControl(c) || invalid.Contains(c) || c is '/' or '\\' or ':' or '*' or '?' or '"' or '<' or '>' or '|')
                sb.Append('_');
            else
                sb.Append(c);
        }
        var result = sb.ToString().Trim().TrimEnd('.', ' ');
        // Disallow names that are only dots, and anything that could look like a relative path component.
        if (result.Length == 0 || result.All(ch => ch == '.' || ch == '_')) result = "Converted";
        var stem = result.Split('.')[0];
        if (ReservedDeviceNames.Contains(stem)) result = "_" + result;
        if (result.Length > MaxBaseNameLength)
        {
            // Don't cut a surrogate pair in half.
            var cut = MaxBaseNameLength;
            if (char.IsHighSurrogate(result[cut - 1])) cut--;
            result = result[..cut].TrimEnd('.', ' ');
        }
        return result;
    }

    // A drive or UNC path: quoted (up to the closing quote) or unquoted (to the end of the line, since names can contain spaces).
    private static readonly System.Text.RegularExpressions.Regex QuotedPath =
        new(@"(['""])(?:[A-Za-z]:[\\/]|\\\\)[^'""\r\n]*\1", System.Text.RegularExpressions.RegexOptions.Compiled);
    private static readonly System.Text.RegularExpressions.Regex BarePath =
        new(@"(?:\b[A-Za-z]:[\\/]|\\\\[^\\\s]+\\)[^\r\n'""]*", System.Text.RegularExpressions.RegexOptions.Compiled);

    /// <summary>
    /// Removes file and folder paths from text written to the local diagnostic log, so file names never end up
    /// in logs (exception messages often contain them, e.g. "Could not find file 'D:\Private\x.mp4'").
    /// </summary>
    public static string Redact(string text)
    {
        if (string.IsNullOrEmpty(text)) return text;
        var result = QuotedPath.Replace(text, m => m.Groups[1].Value + "<path>" + m.Groups[1].Value);
        result = BarePath.Replace(result, "<path>");
        return result;
    }
}
