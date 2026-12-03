using ConvertStudio.Core.Engine;
using ConvertStudio.Core.Files;
using ConvertStudio.Core.Media;

namespace ConvertStudio.Core.Tests;

/// <summary>
/// Generates real media test files with the bundled FFmpeg (synthetic test patterns and tones, so no
/// third-party media is needed) and provides an engine instance for integration tests.
/// </summary>
public sealed class MediaFixture : IAsyncLifetime
{
    public string Root { get; } = Path.Combine(Path.GetTempPath(), "ConvertStudioTests", Guid.NewGuid().ToString("N")[..8]);
    public string Inputs => Path.Combine(Root, "in");
    public string AppData => Path.Combine(Root, "appdata");
    public FfmpegEngine Engine { get; private set; } = null!;
    public TempFileManager Temp { get; private set; } = null!;

    public static string EngineDirectory
    {
        get
        {
            var dir = new DirectoryInfo(AppContext.BaseDirectory);
            while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "tools", "ffmpeg", "ffmpeg.exe"))) dir = dir.Parent;
            return dir is null ? throw new InvalidOperationException("tools/ffmpeg not found") : Path.Combine(dir.FullName, "tools", "ffmpeg");
        }
    }

    public string Path_(string name) => Path.Combine(Inputs, name);

    public async ValueTask InitializeAsync()
    {
        Directory.CreateDirectory(Inputs);
        Directory.CreateDirectory(AppData);
        Temp = new TempFileManager(AppData);
        Engine = new FfmpegEngine(EngineDirectory, Temp.AppTempDirectory);
        await Engine.VerifyAsync();

        var srt = Path_("subs.srt");
        await File.WriteAllTextAsync(srt, "1\n00:00:00,500 --> 00:00:02,000\nHello subtitles\n\n2\n00:00:02,500 --> 00:00:03,500\nSecond line\n");

        await Gen("video_h264.mp4", "-f", "lavfi", "-i", "testsrc2=s=1280x720:r=30:d=4", "-f", "lavfi", "-i", "sine=f=440:r=48000:d=4",
            "-c:v", "libopenh264", "-b:v", "2M", "-pix_fmt", "yuv420p", "-c:a", "aac", "-b:a", "128k", "-metadata", "title=Fixture Video", "-shortest");
        await Gen("video.mov", "-f", "lavfi", "-i", "testsrc2=s=640x360:r=25:d=3", "-f", "lavfi", "-i", "sine=f=330:r=44100:d=3",
            "-c:v", "mpeg4", "-q:v", "4", "-c:a", "aac", "-shortest");
        await Gen("multi_track.mkv", "-f", "lavfi", "-i", "testsrc2=s=854x480:r=24:d=3", "-f", "lavfi", "-i", "sine=f=440:d=3",
            "-f", "lavfi", "-i", "sine=f=880:d=3", "-i", srt,
            "-map", "0", "-map", "1", "-map", "2", "-map", "3",
            "-c:v", "libvpx-vp9", "-b:v", "500k", "-deadline", "realtime", "-c:a", "libopus", "-c:s", "srt",
            "-metadata:s:a:0", "language=eng", "-metadata:s:a:1", "language=fra", "-shortest");
        await Gen("odd_size.mkv", "-f", "lavfi", "-i", "testsrc=s=641x359:r=30:d=2", "-c:v", "ffv1");
        await Gen("long_for_cancel.mp4", "-f", "lavfi", "-i", "testsrc2=s=1920x1080:r=30:d=60", "-f", "lavfi", "-i", "sine=d=60",
            "-c:v", "libopenh264", "-b:v", "1M", "-c:a", "aac", "-shortest");

        await Gen("tone.wav", "-f", "lavfi", "-i", "sine=f=440:r=44100:d=5", "-ac", "2", "-c:a", "pcm_s16le");
        await Gen("tone24.wav", "-f", "lavfi", "-i", "sine=f=440:r=96000:d=3", "-ac", "2", "-c:a", "pcm_s24le");
        await Gen("tone.flac", "-f", "lavfi", "-i", "sine=f=523:r=48000:d=5", "-ac", "2", "-c:a", "flac",
            "-metadata", "title=Fixture Tone", "-metadata", "artist=Convert Studio Tests");
        await Gen("tagged.mp3", "-f", "lavfi", "-i", "sine=f=440:d=4", "-c:a", "libmp3lame", "-b:a", "192k",
            "-metadata", "title=Tagged Song", "-metadata", "artist=Test Artist", "-id3v2_version", "3");
        await Gen("surround.wav", "-f", "lavfi", "-i", "sine=f=440:d=2", "-af", "pan=5.1|c0=c0|c1=c0|c2=c0|c3=c0|c4=c0|c5=c0", "-c:a", "pcm_s16le");

        await Gen("alpha.png", "-f", "lavfi", "-i", "color=c=red@0.4:s=400x300,format=rgba", "-frames:v", "1", "-c:v", "png", "-update", "1");
        await Gen("opaque.png", "-f", "lavfi", "-i", "testsrc2=s=800x600", "-frames:v", "1", "-pix_fmt", "rgb24", "-c:v", "png", "-update", "1");
        await Gen("photo.jpg", "-f", "lavfi", "-i", "testsrc2=s=1600x1200", "-frames:v", "1", "-c:v", "mjpeg", "-q:v", "2", "-pix_fmt", "yuvj420p", "-update", "1");
        await Gen("animated.gif", "-f", "lavfi", "-i", "testsrc2=s=200x150:r=10:d=1.2", "-vf", "split[a][b];[a]palettegen[p];[b][p]paletteuse", "-loop", "0");
        await Gen("transparent.gif", "-f", "lavfi", "-i", "color=c=blue@0.0:s=120x80:d=0.1,format=rgba", "-frames:v", "1", "-vf", "split[a][b];[a]palettegen=reserve_transparent=1[p];[b][p]paletteuse=alpha_threshold=128");

        // Problem files
        await File.WriteAllBytesAsync(Path_("zero.mp4"), []);
        var rnd = new Random(42);
        var junk = new byte[200_000];
        rnd.NextBytes(junk);
        await File.WriteAllBytesAsync(Path_("corrupt.mp4"), junk);
        var good = await File.ReadAllBytesAsync(Path_("video_h264.mp4"));
        await File.WriteAllBytesAsync(Path_("truncated.mp4"), good[..(good.Length / 3)]);
        await File.WriteAllTextAsync(Path_("not_media.mp3"), "This is a text file pretending to be an MP3.");

        File.Copy(Path_("tone.wav"), Path_("Ünïcødé 日本語 файл.wav"));
        File.Copy(Path_("tone.wav"), Path_("-dash start & 100% (copy).wav"));
        File.Copy(Path_("photo.jpg"), Path_("emoji 📷 photo.jpg"));
    }

    private async Task Gen(string name, params string[] args)
    {
        var all = new List<string> { "-hide_banner", "-loglevel", "error", "-nostdin", "-y" };
        all.AddRange(args);
        all.Add(Path_(name));
        using var p = ToolProcess.Start(Engine.FfmpegPath, all, Root);
        var r = await p.WaitAsync(TimeSpan.FromMinutes(2), TimeSpan.FromMinutes(4), CancellationToken.None);
        if (r.ExitCode != 0) throw new InvalidOperationException($"Fixture {name} failed: {string.Join("\n", r.StdErrTail)}");
    }

    public string NewOutputDir()
    {
        var dir = Path.Combine(Root, "out", Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(dir);
        return dir;
    }

    public Task<MediaInfo> Probe(string name) => Engine.ProbeAsync(Path_(name));

    public ValueTask DisposeAsync()
    {
        try { Directory.Delete(Root, recursive: true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
        return ValueTask.CompletedTask;
    }
}

[CollectionDefinition("media")]
public sealed class MediaCollection : ICollectionFixture<MediaFixture>;
