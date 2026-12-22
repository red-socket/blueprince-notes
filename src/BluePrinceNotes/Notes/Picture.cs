using System;
using System.Buffers.Binary;
using System.IO;
using System.IO.Compression;
using System.Text;

namespace BluePrinceNotes.Notes;

/// <summary>
/// An opaque RGB picture: 3 bytes a pixel, top row first. Reads what the Windows clipboard holds (a DIB), and reads
/// and writes PNG files. Done here instead of with Unity's ImageConversion so it can run on a worker thread and
/// doesn't depend on which engine functions the game kept. Only 8-bit RGB(A) PNGs without interlacing are read,
/// which covers everything this class writes.
/// </summary>
internal sealed class Picture
{
    private const int MaxSide = 16384;
    private const long MaxPixels = 64L * 1024 * 1024;
    private static readonly byte[] Signature = { 0x89, (byte)'P', (byte)'N', (byte)'G', 0x0D, 0x0A, 0x1A, 0x0A };

    public readonly int Width, Height;
    public readonly byte[] Rgb;

    public Picture(int width, int height, byte[] rgb)
    {
        Width = width;
        Height = height;
        Rgb = rgb;
    }

    private static bool SaneSize(long w, long h) => w > 0 && h > 0 && w <= MaxSide && h <= MaxSide && w * h <= MaxPixels;

    // ------------------------------------------------------------------ clipboard (DIB)

    /// <summary>Reads a packed DIB (CF_DIB): 24 or 32 bits a pixel, uncompressed. Alpha is ignored.</summary>
    public static Picture FromDib(byte[] d)
    {
        if (d == null || d.Length < 40) throw new InvalidDataException("no bitmap header");
        int I32(int at) => BinaryPrimitives.ReadInt32LittleEndian(d.AsSpan(at, 4));
        uint U32(int at) => BinaryPrimitives.ReadUInt32LittleEndian(d.AsSpan(at, 4));

        int header = I32(0), w = I32(4), rawH = I32(8), compression = I32(16);
        int bpp = BinaryPrimitives.ReadUInt16LittleEndian(d.AsSpan(14, 2));
        long h = Math.Abs((long)rawH), colors = U32(32);
        if (header < 40 || header > d.Length || !SaneSize(w, h)) throw new InvalidDataException("bad bitmap header");
        if (bpp != 24 && bpp != 32) throw new NotSupportedException($"{bpp}-bit bitmaps aren't supported");
        if (compression != 0 && compression != 3 && compression != 6)
            throw new NotSupportedException($"bitmap compression {compression} isn't supported");

        // Channel masks follow a plain header, and are part of the longer ones.
        uint rMask = 0xFF0000, gMask = 0x00FF00, bMask = 0x0000FF;
        long offset = header + colors * 4;
        if (compression != 0)
        {
            if (d.Length < 52) throw new InvalidDataException("the bitmap is cut short");
            rMask = U32(40);
            gMask = U32(44);
            bMask = U32(48);
            if (header == 40) offset += compression == 6 ? 16 : 12;
        }
        int rs = Shift(rMask), gs = Shift(gMask), bs = Shift(bMask);

        int stride = (w * bpp + 31) / 32 * 4, size = bpp / 8, height = (int)h;
        if (offset + (long)stride * height > d.Length) throw new InvalidDataException("the bitmap is cut short");
        var rgb = new byte[w * height * 3];
        int o = 0;
        for (int y = 0; y < height; y++)
        {
            int i = (int)offset + stride * (rawH > 0 ? height - 1 - y : y);  // bottom row first, unless the height is negative
            for (int x = 0; x < w; x++, i += size, o += 3)
            {
                uint v = (uint)(d[i] | d[i + 1] << 8 | d[i + 2] << 16);
                if (size == 4) v |= (uint)d[i + 3] << 24;
                rgb[o] = (byte)(v >> rs);
                rgb[o + 1] = (byte)(v >> gs);
                rgb[o + 2] = (byte)(v >> bs);
            }
        }
        return new Picture(w, height, rgb);
    }

    private static int Shift(uint mask)
    {
        for (int s = 0; s <= 24; s++)
            if (mask == 0xFFu << s) return s;
        throw new NotSupportedException("the bitmap's colour layout isn't supported");
    }

    // ------------------------------------------------------------------ resizing

    /// <summary>The largest scale (at most 1) that fits the picture in a box.</summary>
    public static (int w, int h) Fit(int width, int height, float maxW, float maxH)
    {
        float k = Math.Min(1f, Math.Min(maxW / width, maxH / height));
        return (Math.Max(1, (int)(width * k)), Math.Max(1, (int)(height * k)));
    }

    /// <summary>A smaller copy; each new pixel averages the area it covers, so small text stays readable.</summary>
    public Picture Shrink(int w, int h)
    {
        if (w >= Width && h >= Height) return this;
        w = Math.Min(w, Width);
        h = Math.Min(h, Height);

        // Rows first, then columns.
        var mid = new float[w * Height * 3];
        double step = (double)Width / w;
        for (int x = 0; x < w; x++)
        {
            double from = x * step, to = Math.Min(Width, from + step);
            for (int sx = (int)from; sx < Width && sx < to; sx++)
            {
                float part = (float)((Math.Min(to, sx + 1) - Math.Max(from, sx)) / step);
                for (int y = 0, i = sx * 3, o = x * 3; y < Height; y++, i += Width * 3, o += w * 3)
                {
                    mid[o] += Rgb[i] * part;
                    mid[o + 1] += Rgb[i + 1] * part;
                    mid[o + 2] += Rgb[i + 2] * part;
                }
            }
        }
        var rgb = new byte[w * h * 3];
        var row = new float[w * 3];
        step = (double)Height / h;
        for (int y = 0; y < h; y++)
        {
            Array.Clear(row, 0, row.Length);
            double from = y * step, to = Math.Min(Height, from + step);
            for (int sy = (int)from; sy < Height && sy < to; sy++)
            {
                float part = (float)((Math.Min(to, sy + 1) - Math.Max(from, sy)) / step);
                for (int x = 0, i = sy * w * 3; x < row.Length; x++, i++) row[x] += mid[i] * part;
            }
            for (int x = 0, o = y * w * 3; x < row.Length; x++, o++) rgb[o] = (byte)Math.Clamp(row[x] + 0.5f, 0f, 255f);
        }
        return new Picture(w, h, rgb);
    }

    /// <summary>RGBA, bottom row first: what Texture2D.LoadRawTextureData takes.</summary>
    public byte[] ToTexture()
    {
        var px = new byte[Width * Height * 4];
        for (int y = 0, i = 0; y < Height; y++)
        {
            int o = (Height - 1 - y) * Width * 4;
            for (int x = 0; x < Width; x++, i += 3, o += 4)
            {
                px[o] = Rgb[i];
                px[o + 1] = Rgb[i + 1];
                px[o + 2] = Rgb[i + 2];
                px[o + 3] = 255;
            }
        }
        return px;
    }

    // ------------------------------------------------------------------ PNG

    public byte[] ToPng()
    {
        using var ms = new MemoryStream();
        ms.Write(Signature);
        var head = new byte[13];
        BinaryPrimitives.WriteInt32BigEndian(head.AsSpan(0, 4), Width);
        BinaryPrimitives.WriteInt32BigEndian(head.AsSpan(4, 4), Height);
        head[8] = 8;  // bits a channel
        head[9] = 2;  // RGB
        WriteChunk(ms, "IHDR", head);

        using (var data = new MemoryStream())
        {
            using (var z = new ZLibStream(data, CompressionLevel.Fastest, leaveOpen: true))
            {
                int stride = Width * 3;
                var line = new byte[stride + 1];
                for (int y = 0; y < Height; y++)
                {
                    // Filter "up" (the difference to the row above): cheap, and good on screenshots.
                    line[0] = 2;
                    int i = y * stride;
                    for (int x = 0; x < stride; x++)
                        line[x + 1] = (byte)(Rgb[i + x] - (y > 0 ? Rgb[i + x - stride] : 0));
                    z.Write(line, 0, line.Length);
                }
            }
            WriteChunk(ms, "IDAT", data.ToArray());
        }
        WriteChunk(ms, "IEND", Array.Empty<byte>());
        return ms.ToArray();
    }

    private static void WriteChunk(Stream s, string type, byte[] data)
    {
        var buf = new byte[data.Length + 12];
        BinaryPrimitives.WriteInt32BigEndian(buf.AsSpan(0, 4), data.Length);
        Encoding.ASCII.GetBytes(type, 0, 4, buf, 4);
        data.CopyTo(buf, 8);
        uint crc = 0xFFFFFFFF;
        for (int i = 4; i < data.Length + 8; i++) crc = CrcTable[(byte)(crc ^ buf[i])] ^ crc >> 8;
        BinaryPrimitives.WriteUInt32BigEndian(buf.AsSpan(data.Length + 8, 4), ~crc);
        s.Write(buf, 0, buf.Length);
    }

    private static readonly uint[] CrcTable = MakeCrcTable();

    private static uint[] MakeCrcTable()
    {
        var table = new uint[256];
        for (uint n = 0; n < 256; n++)
        {
            uint c = n;
            for (int k = 0; k < 8; k++) c = (c & 1) != 0 ? 0xEDB88320 ^ c >> 1 : c >> 1;
            table[n] = c;
        }
        return table;
    }

    /// <summary>The size of a PNG file, from its first bytes. False if it's missing or not a kind we can read.</summary>
    public static bool TryPngSize(string path, out int width, out int height)
    {
        width = height = 0;
        try
        {
            if (!File.Exists(path)) return false;
            var b = new byte[33];
            using (var fs = File.OpenRead(path))
            {
                int got = 0, n;
                while (got < b.Length && (n = fs.Read(b, got, b.Length - got)) > 0) got += n;
                if (got < b.Length) return false;
            }
            return ReadHeader(b, out width, out height, out _);
        }
        catch (Exception e) when (e is IOException || e is UnauthorizedAccessException)
        {
            return false;
        }
    }

    private static bool ReadHeader(byte[] b, out int w, out int h, out int channels)
    {
        w = h = channels = 0;
        if (b.Length < 33 || !b.AsSpan(0, 8).SequenceEqual(Signature) || Encoding.ASCII.GetString(b, 12, 4) != "IHDR") return false;
        w = BinaryPrimitives.ReadInt32BigEndian(b.AsSpan(16, 4));
        h = BinaryPrimitives.ReadInt32BigEndian(b.AsSpan(20, 4));
        channels = b[25] == 2 ? 3 : b[25] == 6 ? 4 : 0;
        return b[24] == 8 && channels != 0 && b[28] == 0 && SaneSize(w, h);
    }

    public static Picture FromPng(byte[] b)
    {
        if (!ReadHeader(b, out int w, out int h, out int ch)) throw new NotSupportedException("not an 8-bit RGB PNG");
        using var packed = new MemoryStream();
        for (int at = 8; at + 12 <= b.Length;)
        {
            int len = BinaryPrimitives.ReadInt32BigEndian(b.AsSpan(at, 4));
            if (len < 0 || len > b.Length - at - 12) throw new InvalidDataException("the PNG is cut short");
            if (Encoding.ASCII.GetString(b, at + 4, 4) == "IDAT") packed.Write(b, at + 8, len);
            at += len + 12;
        }
        packed.Position = 0;
        using var z = new ZLibStream(packed, CompressionMode.Decompress);

        int stride = w * ch;
        byte[] line = new byte[stride], above = new byte[stride], rgb = new byte[w * h * 3];
        for (int y = 0, o = 0; y < h; y++)
        {
            int filter = z.ReadByte();
            for (int got = 0, n; got < stride; got += n)
            {
                n = z.Read(line, got, stride - got);
                if (n <= 0) throw new InvalidDataException("the PNG is cut short");
            }
            for (int x = 0; x < stride; x++)
            {
                int left = x >= ch ? line[x - ch] : 0, up = above[x], corner = x >= ch ? above[x - ch] : 0;
                line[x] += (byte)(filter switch
                {
                    0 => 0,
                    1 => left,
                    2 => up,
                    3 => (left + up) / 2,
                    4 => Paeth(left, up, corner),
                    _ => throw new InvalidDataException("bad PNG filter"),
                });
            }
            for (int x = 0; x < stride; x += ch)
            {
                rgb[o++] = line[x];
                rgb[o++] = line[x + 1];
                rgb[o++] = line[x + 2];
            }
            (line, above) = (above, line);
        }
        return new Picture(w, h, rgb);
    }

    private static int Paeth(int a, int b, int c)
    {
        int p = a + b - c, pa = Math.Abs(p - a), pb = Math.Abs(p - b), pc = Math.Abs(p - c);
        return pa <= pb && pa <= pc ? a : pb <= pc ? b : c;
    }
}
