using System.Text.Json;
using System.Text.Json.Serialization;
using ConvertStudio.Core.Conversion;

namespace ConvertStudio.Core.Settings;

public enum ThemePreference { System, Light, Dark }

public enum HardwareAccelerationMode { Auto, Off }

/// <summary>User preferences. Stored as JSON in the app's local data folder. Contains no licence information.</summary>
public sealed record AppSettings
{
    public ThemePreference Theme { get; init; } = ThemePreference.System;

    /// <summary>Null means "same folder as the original file".</summary>
    public string? DefaultOutputDirectory { get; init; }

    public string DefaultVideoFormat { get; init; } = "mp4";
    public string DefaultAudioFormat { get; init; } = "mp3";
    public string DefaultImageFormat { get; init; } = "jpeg";
    public QualityPreset DefaultVideoPreset { get; init; } = QualityPreset.Balanced;
    public QualityPreset DefaultAudioPreset { get; init; } = QualityPreset.High;
    public QualityPreset DefaultImagePreset { get; init; } = QualityPreset.High;

    /// <summary>0 = automatic (based on CPU cores).</summary>
    public int MaxConcurrentJobs { get; init; }

    public HardwareAccelerationMode HardwareAcceleration { get; init; } = HardwareAccelerationMode.Auto;
    public bool HistoryEnabled { get; init; } = true;
    public bool CleanTempFilesOnStart { get; init; } = true;
    public bool NotifyWhenComplete { get; init; } = true;
    public bool ShowThumbnails { get; init; } = true;

    public static int AutomaticConcurrency => Math.Clamp(Environment.ProcessorCount / 4, 1, 3);
    public static int MaxAllowedConcurrency => Math.Clamp(Environment.ProcessorCount / 2, 1, 6);

    public int EffectiveConcurrency => MaxConcurrentJobs <= 0 ? AutomaticConcurrency : Math.Clamp(MaxConcurrentJobs, 1, MaxAllowedConcurrency);

    /// <summary>Clamps and repairs values so a hand-edited or damaged file can't put the app in a bad state.</summary>
    public AppSettings Sanitized()
    {
        static QualityPreset P(QualityPreset p) => Enum.IsDefined(p) ? p : QualityPreset.Balanced;
        static string F(string? id, string fallback, Media.MediaKind kind) =>
            Media.FormatCatalog.Find(id) is { } f && f.Kind == kind ? f.Id : fallback;

        var dir = DefaultOutputDirectory;
        if (dir is not null && (dir.Length > 1024 || !Path.IsPathFullyQualified(dir))) dir = null;

        return this with
        {
            Theme = Enum.IsDefined(Theme) ? Theme : ThemePreference.System,
            DefaultOutputDirectory = dir,
            DefaultVideoFormat = F(DefaultVideoFormat, "mp4", Media.MediaKind.Video),
            DefaultAudioFormat = F(DefaultAudioFormat, "mp3", Media.MediaKind.Audio),
            DefaultImageFormat = F(DefaultImageFormat, "jpeg", Media.MediaKind.Image),
            DefaultVideoPreset = P(DefaultVideoPreset),
            DefaultAudioPreset = P(DefaultAudioPreset),
            DefaultImagePreset = P(DefaultImagePreset),
            MaxConcurrentJobs = Math.Clamp(MaxConcurrentJobs, 0, MaxAllowedConcurrency),
            HardwareAcceleration = Enum.IsDefined(HardwareAcceleration) ? HardwareAcceleration : HardwareAccelerationMode.Auto,
        };
    }
}

public sealed class SettingsStore
{
    private static readonly JsonSerializerOptions Json = new()
    {
        WriteIndented = true,
        Converters = { new JsonStringEnumConverter() },
        MaxDepth = 8,
    };

    private readonly string _path;
    private readonly Lock _gate = new();

    public SettingsStore(string appDataRoot)
    {
        _path = Path.Combine(appDataRoot, "settings.json");
        Current = Load();
    }

    public AppSettings Current { get; private set; }

    public event Action<AppSettings>? Changed;

    private AppSettings Load()
    {
        try
        {
            if (!File.Exists(_path)) return new AppSettings();
            var info = new FileInfo(_path);
            if (info.Length > 64 * 1024) throw new InvalidDataException("Settings file is unexpectedly large.");
            var loaded = JsonSerializer.Deserialize<AppSettings>(File.ReadAllText(_path), Json);
            return (loaded ?? new AppSettings()).Sanitized();
        }
        catch (Exception e) when (e is JsonException or IOException or InvalidDataException or NotSupportedException or UnauthorizedAccessException)
        {
            // Keep the damaged file for inspection and start fresh.
            try { File.Move(_path, _path + $".corrupt-{DateTime.UtcNow:yyyyMMddHHmmss}", true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
            return new AppSettings();
        }
    }

    public void Update(Func<AppSettings, AppSettings> change)
    {
        AppSettings next;
        lock (_gate)
        {
            next = change(Current).Sanitized();
            if (next == Current) return;
            Current = next;
            var tmp = _path + ".tmp";
            File.WriteAllText(tmp, JsonSerializer.Serialize(next, Json));
            File.Move(tmp, _path, overwrite: true);
        }
        Changed?.Invoke(next);
    }
}
