namespace MeitouChildrenOfKenshi;

/// <summary>
/// A DXT5 .dds file as the painted maps and the face skin read and write it (design/faceskin.md 8, unit 2): the header, the chain
/// of mip levels, and the decode and encode of one 4 x 4 block. Moved from the patch's <c>ChestFlatten</c>, arithmetic unchanged:
/// the offline program holds the flattened bytes of both against each other. Pure .NET, no engine types; it runs on workers.
/// <para>
/// Every map involved is DXT5 (the body sheets, the vest layers, the 22 child head sheets: design/_consistency.md 10.2). A block
/// is 16 bytes: 8 of alpha (two end values and sixteen 3-bit indices), then 8 of colour (two 5:6:5 end colours and sixteen 2-bit
/// indices, read in four-colour mode, as the hardware does for BC3).
/// </para>
/// </summary>
internal static class Dxt5
{
    internal const int HeaderSize = 128;

    /// <summary>The bytes of one block.</summary>
    internal const int BlockBytes = 16;

    private const uint Magic = 0x20534444;   // "DDS "
    private const uint FourCc = 0x35545844;  // "DXT5"

    /// <summary>One level of the chain: where its blocks start in the file, and its size in pixels.</summary>
    internal readonly record struct Level(int Index, int Offset, int Width, int Height)
    {
        /// <summary>A level narrower than a block still has one.</summary>
        internal int BlocksWide => Math.Max(Width / 4, 1);

        internal int BlocksHigh => Math.Max(Height / 4, 1);

        internal int Bytes => BlocksWide * BlocksHigh * BlockBytes;

        /// <summary>Where the block at (bx, by) starts in the file.</summary>
        internal int Block(int bx, int by) => Offset + (by * BlocksWide + bx) * BlockBytes;
    }

    /// <summary>Width, height and the number of levels the header names (at least 1). Throws <see cref="InvalidDataException"/>
    /// for a file that is no .dds and <see cref="NotSupportedException"/> for one that is not DXT5.</summary>
    internal static (int Width, int Height, int Levels) Header(ReadOnlySpan<byte> file)
    {
        if (file.Length < HeaderSize || BitConverter.ToUInt32(file) != Magic) throw new InvalidDataException("not a DDS file");
        int h = BitConverter.ToInt32(file[12..]), w = BitConverter.ToInt32(file[16..]), mips = Math.Max(BitConverter.ToInt32(file[28..]), 1);
        if (BitConverter.ToUInt32(file[84..]) != FourCc) throw new NotSupportedException("only DXT5 is handled");
        return (w, h, mips);
    }

    /// <summary>The bytes a whole file of this shape has: the header and every level of the chain.</summary>
    internal static long FileLength(int width, int height, int levels)
    {
        long bytes = HeaderSize;
        for (int l = 0; l < levels; l++) bytes += new Level(l, 0, Math.Max(width >> l, 1), Math.Max(height >> l, 1)).Bytes;
        return bytes;
    }

    /// <summary>
    /// The level chain of a file, largest first. A level that would end beyond the file is left out, and so is every one after it:
    /// a file cut short keeps the levels it has whole.
    /// </summary>
    internal static List<Level> Levels(ReadOnlySpan<byte> file)
    {
        (int w, int h, int mips) = Header(file);
        var levels = new List<Level>(mips);
        int offset = HeaderSize;
        for (int l = 0; l < mips; l++)
        {
            var level = new Level(l, offset, Math.Max(w >> l, 1), Math.Max(h >> l, 1));
            if (offset + level.Bytes > file.Length) break;
            levels.Add(level);
            offset += level.Bytes;
        }

        return levels;
    }

    /// <summary>
    /// Whether the bytes are a whole DXT5 file: the header reads, the size is a positive one, and the length is exactly the header
    /// and its chain. The face skin gives a file's name to the engine only after this (design/faceskin.md 3.6, point 4: "its length
    /// and header were checked"): the texture cache remembers a name that failed for the whole session.
    /// </summary>
    internal static bool IsWhole(ReadOnlySpan<byte> header, long fileLength)
    {
        if (header.Length < HeaderSize || BitConverter.ToUInt32(header) != Magic || BitConverter.ToUInt32(header[84..]) != FourCc) return false;
        int h = BitConverter.ToInt32(header[12..]), w = BitConverter.ToInt32(header[16..]), mips = Math.Max(BitConverter.ToInt32(header[28..]), 1);
        // A chain longer than the size allows is not one a writer of this mod makes; 16,384 is the largest side a device takes.
        if (w <= 0 || h <= 0 || w > 16384 || h > 16384 || mips > 15) return false;
        return fileLength == FileLength(w, h, mips);
    }

    /// <summary><see cref="IsWhole(ReadOnlySpan{byte}, long)"/> for a file on disk; false when it cannot be read.</summary>
    internal static bool IsWholeFile(string path)
    {
        try
        {
            using FileStream stream = File.OpenRead(path);
            Span<byte> header = stackalloc byte[HeaderSize];
            return stream.ReadAtLeast(header, HeaderSize, throwOnEndOfStream: false) == HeaderSize && IsWhole(header, stream.Length);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or NotSupportedException or ArgumentException)
        {
            return false;
        }
    }

    private static float C565(int v, int bits) => bits == 5 ? (v << 3 | v >> 2) : (v << 2 | v >> 4);

    /// <summary>Decodes the block at <paramref name="blockOffset"/> into 16 RGBA values, row by row.</summary>
    internal static void DecodeBlock(ReadOnlySpan<byte> f, int blockOffset, Span<float> r, Span<float> g, Span<float> b, Span<float> a)
    {
        int a0 = f[blockOffset], a1 = f[blockOffset + 1];
        ulong ab = 0;
        for (int i = 0; i < 6; i++) ab |= (ulong)f[blockOffset + 2 + i] << (8 * i);
        Span<int> al = stackalloc int[8];
        al[0] = a0; al[1] = a1;
        if (a0 > a1) for (int i = 0; i < 6; i++) al[2 + i] = ((6 - i) * a0 + (1 + i) * a1) / 7;
        else { for (int i = 0; i < 4; i++) al[2 + i] = ((4 - i) * a0 + (1 + i) * a1) / 5; al[6] = 0; al[7] = 255; }
        int c0 = f[blockOffset + 8] | f[blockOffset + 9] << 8, c1 = f[blockOffset + 10] | f[blockOffset + 11] << 8;
        uint bits = BitConverter.ToUInt32(f[(blockOffset + 12)..]);
        Span<float> pr = stackalloc float[4], pg = stackalloc float[4], pb = stackalloc float[4];
        pr[0] = C565(c0 >> 11 & 31, 5); pg[0] = C565(c0 >> 5 & 63, 6); pb[0] = C565(c0 & 31, 5);
        pr[1] = C565(c1 >> 11 & 31, 5); pg[1] = C565(c1 >> 5 & 63, 6); pb[1] = C565(c1 & 31, 5);
        for (int i = 0; i < 2; i++)
        {
            pr[2 + i] = i == 0 ? (2 * pr[0] + pr[1]) / 3 : (pr[0] + 2 * pr[1]) / 3;
            pg[2 + i] = i == 0 ? (2 * pg[0] + pg[1]) / 3 : (pg[0] + 2 * pg[1]) / 3;
            pb[2 + i] = i == 0 ? (2 * pb[0] + pb[1]) / 3 : (pb[0] + 2 * pb[1]) / 3;
        }

        for (int k = 0; k < 16; k++)
        {
            int ci = (int)(bits >> (2 * k) & 3);
            r[k] = pr[ci]; g[k] = pg[ci]; b[k] = pb[ci];
            a[k] = al[(int)(ab >> (3 * k) & 7)];
        }
    }

    private static int Q565(float v, int bits)
    {
        int max = (1 << bits) - 1;
        return Math.Clamp((int)MathF.Round(v / 255f * max), 0, max);
    }

    /// <summary>Encodes 16 pixels' colour into the 8 bytes at <paramref name="o"/> (a block's second half): end colours at the
    /// extremes along the principal axis, the nearest of the four colours per pixel.</summary>
    internal static void EncodeColour(Span<byte> f, int o, ReadOnlySpan<float> r, ReadOnlySpan<float> g, ReadOnlySpan<float> b)
    {
        float mr = 0, mg = 0, mb = 0;
        for (int i = 0; i < 16; i++) { mr += r[i]; mg += g[i]; mb += b[i]; }
        mr /= 16; mg /= 16; mb /= 16;
        float cxx = 0, cxy = 0, cxz = 0, cyy = 0, cyz = 0, czz = 0;
        for (int i = 0; i < 16; i++)
        {
            float x = r[i] - mr, y = g[i] - mg, z = b[i] - mb;
            cxx += x * x; cxy += x * y; cxz += x * z; cyy += y * y; cyz += y * z; czz += z * z;
        }

        float ax = 0.577f, ay = 0.577f, az = 0.577f;
        for (int it = 0; it < 6; it++)
        {
            float nx = cxx * ax + cxy * ay + cxz * az, ny = cxy * ax + cyy * ay + cyz * az, nz = cxz * ax + cyz * ay + czz * az;
            float len = MathF.Sqrt(nx * nx + ny * ny + nz * nz);
            if (len < 1e-6f) break;
            ax = nx / len; ay = ny / len; az = nz / len;
        }

        float lo = float.MaxValue, hi = float.MinValue;
        int ilo = 0, ihi = 0;
        for (int i = 0; i < 16; i++)
        {
            float p = (r[i] - mr) * ax + (g[i] - mg) * ay + (b[i] - mb) * az;
            if (p < lo) { lo = p; ilo = i; }
            if (p > hi) { hi = p; ihi = i; }
        }

        int e0 = Q565(r[ihi], 5) << 11 | Q565(g[ihi], 6) << 5 | Q565(b[ihi], 5);
        int e1 = Q565(r[ilo], 5) << 11 | Q565(g[ilo], 6) << 5 | Q565(b[ilo], 5);
        if (e0 < e1) (e0, e1) = (e1, e0);
        uint indices = 0;
        if (e0 != e1)
        {
            Span<float> pr = stackalloc float[4], pg = stackalloc float[4], pb = stackalloc float[4];
            pr[0] = C565(e0 >> 11 & 31, 5); pg[0] = C565(e0 >> 5 & 63, 6); pb[0] = C565(e0 & 31, 5);
            pr[1] = C565(e1 >> 11 & 31, 5); pg[1] = C565(e1 >> 5 & 63, 6); pb[1] = C565(e1 & 31, 5);
            pr[2] = (2 * pr[0] + pr[1]) / 3; pg[2] = (2 * pg[0] + pg[1]) / 3; pb[2] = (2 * pb[0] + pb[1]) / 3;
            pr[3] = (pr[0] + 2 * pr[1]) / 3; pg[3] = (pg[0] + 2 * pg[1]) / 3; pb[3] = (pb[0] + 2 * pb[1]) / 3;
            for (int k = 0; k < 16; k++)
            {
                int best = 0;
                float bestErr = float.MaxValue;
                for (int c = 0; c < 4; c++)
                {
                    float dr = r[k] - pr[c], dg = g[k] - pg[c], db = b[k] - pb[c];
                    float err = dr * dr + dg * dg + db * db;
                    if (err < bestErr) { bestErr = err; best = c; }
                }

                indices |= (uint)best << (2 * k);
            }
        }

        f[o] = (byte)e0; f[o + 1] = (byte)(e0 >> 8); f[o + 2] = (byte)e1; f[o + 3] = (byte)(e1 >> 8);
        BitConverter.TryWriteBytes(f.Slice(o + 4, 4), indices);
    }

    /// <summary>Encodes 16 pixels' alpha into the 8 bytes at <paramref name="o"/> (a block's first half): the largest and the
    /// smallest value as ends, eight steps between them.</summary>
    internal static void EncodeAlpha(Span<byte> f, int o, ReadOnlySpan<float> a)
    {
        int max = 0, min = 255;
        for (int i = 0; i < 16; i++)
        {
            int v = Math.Clamp((int)MathF.Round(a[i]), 0, 255);
            max = Math.Max(max, v); min = Math.Min(min, v);
        }

        Span<int> pal = stackalloc int[8];
        pal[0] = max; pal[1] = min;
        for (int i = 0; i < 6; i++) pal[2 + i] = ((6 - i) * max + (1 + i) * min) / 7;
        ulong bits = 0;
        if (max != min)
            for (int k = 0; k < 16; k++)
            {
                int v = Math.Clamp((int)MathF.Round(a[k]), 0, 255), best = 0, bestErr = int.MaxValue;
                for (int c = 0; c < 8; c++)
                {
                    int err = Math.Abs(v - pal[c]);
                    if (err < bestErr) { bestErr = err; best = c; }
                }

                bits |= (ulong)best << (3 * k);
            }

        f[o] = (byte)max; f[o + 1] = (byte)min;
        for (int i = 0; i < 6; i++) f[o + 2 + i] = (byte)(bits >> (8 * i));
    }

    /// <summary>Decodes a pixel rectangle of the top level (for previews and tests): RGBA per pixel.</summary>
    internal static float[][] DecodeRegion(byte[] file, int x0, int y0, int x1, int y1)
    {
        int w = BitConverter.ToInt32(file, 16);
        var rgba = new float[(x1 - x0) * (y1 - y0)][];
        Span<float> br = stackalloc float[16], bg = stackalloc float[16], bb = stackalloc float[16], ba = stackalloc float[16];
        for (int by = y0 / 4; by <= (y1 - 1) / 4; by++)
            for (int bx = x0 / 4; bx <= (x1 - 1) / 4; bx++)
            {
                DecodeBlock(file, HeaderSize + (by * (w / 4) + bx) * BlockBytes, br, bg, bb, ba);
                for (int j = 0; j < 4; j++)
                    for (int i = 0; i < 4; i++)
                    {
                        int x = bx * 4 + i, y = by * 4 + j;
                        if (x >= x0 && x < x1 && y >= y0 && y < y1) rgba[(y - y0) * (x1 - x0) + x - x0] = [br[j * 4 + i], bg[j * 4 + i], bb[j * 4 + i], ba[j * 4 + i]];
                    }
            }

        return rgba;
    }
}
