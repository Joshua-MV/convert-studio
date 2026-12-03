using System.Buffers.Binary;

namespace ConvertStudio.Core.Media;

public sealed record WebPInfo(int Width, int Height, bool IsAnimated, int FrameCount, bool HasAlpha);

/// <summary>
/// Small, bounded structural readers for image details FFmpeg doesn't report reliably:
/// GIF transparency flags and WebP animation. They read headers and chunk tables only, never
/// decode pixels, and stop after a fixed number of bytes so malformed files can't cause runaway work.
/// </summary>
public static class ImageInspector
{
    private const int MaxScanBytes = 64 * 1024 * 1024;

    /// <summary>
    /// True if the GIF shows transparent pixels: the first frame uses a transparent colour, or a frame is disposed
    /// by restoring the background. Transparency on later frames alone is usually an encoder optimisation
    /// ("keep the previous pixel") and leaves the composed picture opaque. Null if the file isn't a valid GIF.
    /// </summary>
    public static bool? GifHasTransparency(string path)
    {
        try
        {
            using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite, 1 << 16, FileOptions.SequentialScan);
            using var br = new BinaryReader(fs);
            var sig = br.ReadBytes(6);
            if (sig.Length < 6 || sig[0] != 'G' || sig[1] != 'I' || sig[2] != 'F') return null;
            br.ReadBytes(4); // logical screen size
            var packed = br.ReadByte();
            br.ReadBytes(2);
            if ((packed & 0x80) != 0) Skip(fs, 3 * (1 << ((packed & 0x07) + 1)));

            var imagesSeen = 0;
            while (fs.Position < fs.Length && fs.Position < MaxScanBytes)
            {
                var block = br.ReadByte();
                switch (block)
                {
                    case 0x21: // extension
                        var label = br.ReadByte();
                        if (label == 0xF9)
                        {
                            var size = br.ReadByte();
                            var flags = br.ReadByte();
                            var transparentIndex = (flags & 0x01) != 0;
                            var disposal = (flags >> 2) & 0x07;
                            if (transparentIndex && imagesSeen == 0) return true;
                            if (disposal == 2) return true; // restore to background reveals the canvas
                            Skip(fs, size - 1);
                        }
                        SkipSubBlocks(br, fs);
                        break;
                    case 0x2C: // image descriptor
                        imagesSeen++;
                        br.ReadBytes(8);
                        var ip = br.ReadByte();
                        if ((ip & 0x80) != 0) Skip(fs, 3 * (1 << ((ip & 0x07) + 1)));
                        br.ReadByte(); // LZW min code size
                        SkipSubBlocks(br, fs);
                        break;
                    case 0x3B: // trailer
                        return false;
                    default:
                        return false;
                }
            }
            return false;
        }
        catch (EndOfStreamException) { return false; }
        catch (IOException) { return null; }
        catch (UnauthorizedAccessException) { return null; }
    }

    /// <summary>Reads a WebP's RIFF chunk table. Null if not a WebP file.</summary>
    public static WebPInfo? ReadWebP(string path)
    {
        try
        {
            using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite, 1 << 16);
            Span<byte> header = stackalloc byte[12];
            if (fs.Read(header) < 12 || !header[..4].SequenceEqual("RIFF"u8) || !header[8..12].SequenceEqual("WEBP"u8)) return null;

            int width = 0, height = 0, frames = 0;
            bool animated = false, alpha = false;
            Span<byte> chunk = stackalloc byte[8];
            Span<byte> buf = stackalloc byte[10];
            var chunks = 0;
            while (fs.Position + 8 <= fs.Length && chunks++ < 100_000)
            {
                if (fs.Read(chunk) < 8) break;
                var size = BinaryPrimitives.ReadUInt32LittleEndian(chunk[4..]);
                var start = fs.Position;
                var fourcc = chunk[..4];
                if (fourcc.SequenceEqual("VP8X"u8) && size >= 10)
                {
                    fs.ReadExactly(buf);
                    alpha = (buf[0] & 0x10) != 0;
                    animated = (buf[0] & 0x02) != 0;
                    width = 1 + (buf[4] | buf[5] << 8 | buf[6] << 16);
                    height = 1 + (buf[7] | buf[8] << 8 | buf[9] << 16);
                }
                else if (fourcc.SequenceEqual("ANMF"u8)) frames++;
                else if (fourcc.SequenceEqual("VP8 "u8) && size >= 10 && width == 0)
                {
                    fs.ReadExactly(buf);
                    width = BinaryPrimitives.ReadUInt16LittleEndian(buf[6..]) & 0x3FFF;
                    height = BinaryPrimitives.ReadUInt16LittleEndian(buf[8..]) & 0x3FFF;
                }
                else if (fourcc.SequenceEqual("VP8L"u8) && size >= 5 && width == 0)
                {
                    fs.ReadExactly(buf[..5]);
                    var bits = BinaryPrimitives.ReadUInt32LittleEndian(buf[1..]);
                    width = (int)(bits & 0x3FFF) + 1;
                    height = (int)((bits >> 14) & 0x3FFF) + 1;
                    alpha = ((bits >> 28) & 1) != 0;
                }
                fs.Position = start + size + (size & 1);
            }
            return new WebPInfo(width, height, animated, Math.Max(frames, 1), alpha);
        }
        catch (EndOfStreamException) { return null; }
        catch (IOException) { return null; }
        catch (UnauthorizedAccessException) { return null; }
    }

    private static void Skip(Stream s, long count) => s.Seek(count, SeekOrigin.Current);

    private static void SkipSubBlocks(BinaryReader br, Stream s)
    {
        while (true)
        {
            var len = br.ReadByte();
            if (len == 0) return;
            Skip(s, len);
        }
    }
}
