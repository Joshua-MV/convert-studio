using System.Globalization;

namespace ConvertStudio.Core.Engine;

/// <summary>A real progress sample reported by FFmpeg (<c>-progress pipe:1</c>).</summary>
public sealed record ProgressSample(TimeSpan Processed, double? Speed, long? Frame, bool IsEnd);

/// <summary>
/// Accumulates FFmpeg's key=value progress blocks. Each block ends with <c>progress=continue|end</c>.
/// Percentages are derived only from these values and the probed duration; nothing is invented.
/// </summary>
public sealed class ProgressParser
{
    private TimeSpan _processed;
    private double? _speed;
    private long? _frame;

    /// <summary>Feeds one line. Returns a sample when a complete block has been read.</summary>
    public ProgressSample? Feed(string line)
    {
        var eq = line.IndexOf('=');
        if (eq <= 0) return null;
        var key = line.AsSpan(0, eq).Trim();
        var value = line.AsSpan(eq + 1).Trim();

        switch (key)
        {
            case "out_time_us":
            case "out_time_ms": // despite the name, FFmpeg reports microseconds here too
                if (long.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var us) && us >= 0)
                    _processed = TimeSpan.FromTicks(us * 10);
                break;
            case "speed":
                var s = value.TrimEnd('x');
                _speed = double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out var sp) && sp > 0 ? sp : null;
                break;
            case "frame":
                _frame = long.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var f) ? f : null;
                break;
            case "progress":
                return new ProgressSample(_processed, _speed, _frame, value.SequenceEqual("end"));
        }
        return null;
    }

    /// <summary>Fraction complete in [0,1], or null when the total duration is unknown (indeterminate).</summary>
    public static double? Fraction(ProgressSample sample, TimeSpan? total)
    {
        if (sample.IsEnd) return 1;
        if (total is not TimeSpan t || t <= TimeSpan.Zero) return null;
        return Math.Clamp(sample.Processed.TotalSeconds / t.TotalSeconds, 0, 0.999);
    }
}
