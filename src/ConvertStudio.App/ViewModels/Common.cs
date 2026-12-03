using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using ConvertStudio.Core.Conversion;
using ConvertStudio.Core.Media;
using Microsoft.UI.Xaml.Controls;

namespace ConvertStudio.ViewModels;

public enum WorkspaceMode { Home, Video, Audio, Image, Compress }

/// <summary>A labelled choice for combo boxes.</summary>
public sealed record Option<T>(string Label, T Value)
{
    public override string ToString() => Label;
}

public static class Format
{
    private static readonly CultureInfo Culture = CultureInfo.CurrentCulture;

    public static string Size(long bytes) => bytes switch
    {
        >= 1L << 30 => (bytes / (double)(1L << 30)).ToString("0.00", Culture) + " GB",
        >= 1L << 20 => (bytes / (double)(1L << 20)).ToString(bytes >= 100L << 20 ? "0" : "0.0", Culture) + " MB",
        >= 1L << 10 => (bytes / (double)(1L << 10)).ToString("0", Culture) + " KB",
        _ => bytes.ToString(Culture) + " bytes",
    };

    /// <summary>"MOV → MP4 · 14.2 MB → 8.6 MB" for a history row.</summary>
    public static string Route(string sourceFormat, string targetFormat, long sourceSize, long? outputSize) =>
        $"{sourceFormat} → {targetFormat}" + (outputSize is long o && sourceSize > 0 ? $" · {Size(sourceSize)} → {Size(o)}" : "");

    public static string Duration(TimeSpan t) => t.TotalHours >= 1
        ? $"{(int)t.TotalHours}:{t.Minutes:00}:{t.Seconds:00}"
        : $"{t.Minutes}:{t.Seconds:00}";

    public static string Estimate(SizeEstimate e) =>
        Math.Abs(e.HighBytes - e.LowBytes) < Math.Max(1024, e.LowBytes * 0.02)
            ? Size(e.MidBytes)
            : $"{Size(e.LowBytes)} – {Size(e.HighBytes)}";

    public static string Relative(DateTimeOffset at)
    {
        var d = DateTimeOffset.Now - at;
        if (d.TotalMinutes < 1) return "Just now";
        if (d.TotalHours < 1) return $"{(int)d.TotalMinutes} min ago";
        if (at.Date == DateTimeOffset.Now.Date) return "Today, " + at.ToString("t", Culture);
        if (at.Date == DateTimeOffset.Now.Date.AddDays(-1)) return "Yesterday, " + at.ToString("t", Culture);
        return at.ToString("d MMM yyyy, t", Culture);
    }

    public static string Describe(MediaInfo m)
    {
        var parts = new List<string>();
        switch (m.Kind)
        {
            case MediaKind.Video when m.PrimaryVideo is { } v:
                parts.Add($"{v.DisplayWidth}×{v.DisplayHeight}");
                if (m.Duration is TimeSpan d) parts.Add(Duration(d));
                if (v.FrameRate is double fps) parts.Add(fps.ToString("0.##", Culture) + " fps");
                parts.Add(Codecs.FriendlyVideoName(v.Codec));
                if (v.IsHdr) parts.Add("HDR");
                break;
            case MediaKind.Audio when m.PrimaryAudio is { } a:
                if (m.Duration is TimeSpan ad) parts.Add(Duration(ad));
                parts.Add(Codecs.FriendlyAudioName(a.Codec));
                if (a.SampleRate > 0) parts.Add((a.SampleRate / 1000.0).ToString("0.#", Culture) + " kHz");
                parts.Add(a.Channels switch { 1 => "Mono", 2 => "Stereo", 6 => "5.1", 8 => "7.1", _ => $"{a.Channels} ch" });
                break;
            case MediaKind.Image when m.PrimaryVideo is { } i:
                parts.Add($"{i.DisplayWidth}×{i.DisplayHeight}");
                parts.Add(Codecs.FriendlyVideoName(i.Codec));
                if (m.IsAnimated) parts.Add($"Animated, {m.ImageFrameCount} frames");
                if (i.HasAlpha) parts.Add("Transparency");
                break;
        }
        parts.Add(Size(m.FileSize));
        return string.Join("  ·  ", parts);
    }

    public static string KindGlyph(MediaKind kind) => kind switch
    {
        MediaKind.Video => "",
        MediaKind.Audio => "",
        MediaKind.Image => "",
        _ => "",
    };
}

public sealed partial class NoticeViewModel : ObservableObject
{
    public required PlanNotice Notice { get; init; }
    public int FileCount { get; init; } = 1;
    public string? ActionText { get; init; }
    public Action? Action { get; init; }

    public string Title => FileCount > 1 ? $"{Notice.Title} ({FileCount} files)" : Notice.Title;
    public string Message => Notice.Message;
    public bool HasAction => Action is not null;

    public void Invoke() => Action?.Invoke();

    public InfoBarSeverity Severity => Notice.RequiresConfirmation || Notice.Severity == NoticeSeverity.Warning
        ? InfoBarSeverity.Warning
        : Notice.Code is NoticeCode.StreamCopy ? InfoBarSeverity.Success : InfoBarSeverity.Informational;
}
