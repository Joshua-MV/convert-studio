using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using ConvertStudio.Core.Conversion;
using ConvertStudio.Core.Media;

namespace ConvertStudio.Core.Presets;

/// <summary>
/// A named set of output settings the user saved (Premium). Every field is optional: null means "leave as is".
/// Contains settings only, never file names or file contents (except an optional destination folder).
/// </summary>
public sealed record SavedPreset
{
    public Guid Id { get; init; } = Guid.NewGuid();
    public string Name { get; init; } = "";
    public DateTimeOffset CreatedAt { get; init; } = DateTimeOffset.Now;

    public string? VideoFormat { get; init; }
    public string? AudioFormat { get; init; }
    public string? ImageFormat { get; init; }
    public QualityPreset Quality { get; init; } = QualityPreset.Balanced;

    // Video
    public int? MaxHeight { get; init; }
    public double? MaxFrameRate { get; init; }
    public VideoCodecChoice VideoCodec { get; init; } = VideoCodecChoice.Auto;
    public AudioCodecChoice VideoAudioCodec { get; init; } = AudioCodecChoice.Auto;
    public AudioTrackMode AudioTracks { get; init; } = AudioTrackMode.First;
    public int? VideoBitrateKbps { get; init; }
    public bool KeepSubtitles { get; init; } = true;
    public double? TargetSizeMb { get; init; }

    // Audio
    public int? AudioBitrateKbps { get; init; }
    public int? SampleRate { get; init; }
    public int? Channels { get; init; }
    public int? BitDepth { get; init; }

    // Image
    public int? ImageMaxWidth { get; init; }
    public int? ImageMaxHeight { get; init; }
    public int? ImageQuality { get; init; }
    public bool WebpLossless { get; init; }
    public string BackgroundColor { get; init; } = "#FFFFFF";

    public bool PreserveMetadata { get; init; } = true;
    public string? OutputFolder { get; init; }

    public const int MaxNameLength = 60;

    /// <summary>Cleans a preset name: trims, removes control characters, limits length. Empty if nothing usable.</summary>
    public static string CleanName(string? name)
    {
        if (string.IsNullOrWhiteSpace(name)) return "";
        var sb = new StringBuilder();
        foreach (var c in name.Trim())
            if (!char.IsControl(c)) sb.Append(c);
        var result = sb.ToString().Trim();
        return result.Length > MaxNameLength ? result[..MaxNameLength].TrimEnd() : result;
    }

    /// <summary>Repairs values so a damaged or hand-edited file can't produce invalid settings.</summary>
    public SavedPreset Sanitized()
    {
        static string? Fmt(string? id, MediaKind kind) => FormatCatalog.Find(id) is { } f && f.Kind == kind ? f.Id : null;
        static int? Range(int? v, int min, int max) => v is int x && x >= min && x <= max ? x : null;
        static double? RangeD(double? v, double min, double max) => v is double x && double.IsFinite(x) && x >= min && x <= max ? x : null;
        static T Def<T>(T value, T fallback) where T : struct, Enum => Enum.IsDefined(value) ? value : fallback;

        var folder = OutputFolder;
        if (folder is not null && (folder.Length > 1024 || !Path.IsPathFullyQualified(folder) || folder.Contains('\0'))) folder = null;
        var color = BackgroundColor is { Length: 7 } c && c[0] == '#' && c.Skip(1).All(Uri.IsHexDigit) ? BackgroundColor.ToUpperInvariant() : "#FFFFFF";

        return this with
        {
            Name = CleanName(Name),
            VideoFormat = Fmt(VideoFormat, MediaKind.Video),
            AudioFormat = Fmt(AudioFormat, MediaKind.Audio),
            ImageFormat = Fmt(ImageFormat, MediaKind.Image),
            Quality = Def(Quality, QualityPreset.Balanced),
            MaxHeight = Range(MaxHeight, 144, 4320),
            MaxFrameRate = RangeD(MaxFrameRate, 1, 240),
            VideoCodec = Def(VideoCodec, VideoCodecChoice.Auto),
            VideoAudioCodec = Def(VideoAudioCodec, AudioCodecChoice.Auto),
            AudioTracks = AudioTracks == AudioTrackMode.Specific ? AudioTrackMode.First : Def(AudioTracks, AudioTrackMode.First),
            VideoBitrateKbps = Range(VideoBitrateKbps, 100, 200_000),
            TargetSizeMb = RangeD(TargetSizeMb, 1, 100_000),
            AudioBitrateKbps = Range(AudioBitrateKbps, 32, 512),
            SampleRate = Range(SampleRate, 8000, 192_000),
            Channels = Range(Channels, 1, 8),
            BitDepth = BitDepth is 16 or 24 ? BitDepth : null,
            ImageMaxWidth = Range(ImageMaxWidth, 1, 16384),
            ImageMaxHeight = Range(ImageMaxHeight, 1, 16384),
            ImageQuality = Range(ImageQuality, 1, 100),
            BackgroundColor = color,
            OutputFolder = folder,
        };
    }
}

/// <summary>
/// Stores saved presets as JSON in the app's local data folder. Atomic writes; a damaged file is set aside
/// and replaced; at most <see cref="MaxPresets"/> presets; names are unique (case-insensitive).
/// </summary>
public sealed class PresetStore
{
    public const int MaxPresets = 50;

    private static readonly JsonSerializerOptions Json = new()
    {
        WriteIndented = true,
        Converters = { new JsonStringEnumConverter() },
        MaxDepth = 8,
    };

    private readonly string _path;
    private readonly Lock _gate = new();
    private List<SavedPreset> _presets;

    public PresetStore(string appDataRoot)
    {
        _path = Path.Combine(appDataRoot, "presets.json");
        _presets = Load();
    }

    public event Action? Changed;

    public IReadOnlyList<SavedPreset> All
    {
        get { lock (_gate) return [.. _presets]; }
    }

    public SavedPreset? FindByName(string name)
    {
        var clean = SavedPreset.CleanName(name);
        lock (_gate) return _presets.FirstOrDefault(p => string.Equals(p.Name, clean, StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>Adds a preset, or replaces the one with the same name. Throws if the name is empty or the limit is reached.</summary>
    public SavedPreset Save(SavedPreset preset)
    {
        var clean = preset.Sanitized();
        if (clean.Name.Length == 0) throw new ArgumentException("Give the preset a name.");
        lock (_gate)
        {
            var existing = _presets.FindIndex(p => string.Equals(p.Name, clean.Name, StringComparison.OrdinalIgnoreCase));
            if (existing >= 0)
            {
                clean = clean with { Id = _presets[existing].Id };
                _presets[existing] = clean;
            }
            else
            {
                if (_presets.Count >= MaxPresets) throw new InvalidOperationException($"You can keep up to {MaxPresets} presets. Delete one to save another.");
                _presets.Add(clean);
            }
            _presets.Sort((a, b) => string.Compare(a.Name, b.Name, StringComparison.CurrentCultureIgnoreCase));
            Persist();
        }
        Changed?.Invoke();
        return clean;
    }

    public bool Delete(Guid id)
    {
        bool removed;
        lock (_gate)
        {
            removed = _presets.RemoveAll(p => p.Id == id) > 0;
            if (removed) Persist();
        }
        if (removed) Changed?.Invoke();
        return removed;
    }

    private List<SavedPreset> Load()
    {
        try
        {
            if (!File.Exists(_path)) return [];
            if (new FileInfo(_path).Length > 512 * 1024) throw new InvalidDataException("Presets file is unexpectedly large.");
            var loaded = JsonSerializer.Deserialize<List<SavedPreset>>(File.ReadAllText(_path), Json) ?? [];
            return loaded
                .Select(p => p.Sanitized())
                .Where(p => p.Name.Length > 0)
                .GroupBy(p => p.Name, StringComparer.OrdinalIgnoreCase).Select(g => g.First())
                .Take(MaxPresets)
                .OrderBy(p => p.Name, StringComparer.CurrentCultureIgnoreCase)
                .ToList();
        }
        catch (Exception e) when (e is JsonException or IOException or InvalidDataException or NotSupportedException or UnauthorizedAccessException)
        {
            try { File.Move(_path, _path + $".corrupt-{DateTime.UtcNow:yyyyMMddHHmmss}", true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
            return [];
        }
    }

    private void Persist()
    {
        var tmp = _path + ".tmp";
        File.WriteAllText(tmp, JsonSerializer.Serialize(_presets, Json));
        File.Move(tmp, _path, overwrite: true);
    }
}
