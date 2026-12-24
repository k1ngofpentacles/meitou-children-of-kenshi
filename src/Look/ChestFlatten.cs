using System.Globalization;

namespace MeitouChildrenOfKenshi;

/// <summary>Which map a file is, which decides the channels that are flattened.</summary>
internal enum FlattenKind
{
    /// <summary>A vest layer's normal map (an undershirt sheet): X in red, Y in green, <b>alpha is the vest's coverage and is never touched</b>.</summary>
    VestNormal,

    /// <summary>A body normal map in the engine's swizzle: X in alpha, Y in green (CharacterContent.cs:2529, CharacterShaders.cs:834).</summary>
    BodyNormal,

    /// <summary>A colour map (a vest's or the body's): dark smudges are lifted, the weave and the alpha (gloss) stay.</summary>
    Diffuse,
}

/// <summary>
/// Flattens the painted chest of a female body or undershirt sheet (PORT.md answer 38) and writes the result as a DXT5 .dds the engine loads like the
/// original. Pure .NET, no engine types. Only DXT5 is read (every map involved is: see the patch's README.md); the mip chain is rebuilt level by level, and every
/// block outside the chest (plus its feather) is copied byte for byte from the source.
/// Moved from the patch (design/look.md 1.1); its block and level code is in <see cref="Dxt5"/>, which the face skin shares.
/// <para>
/// The chest is the UV footprint of the triangles of the female body mesh with a vertex weighted at least 0.2 to <c>L Boob</c>/<c>R Boob</c>
/// (tools: research script in the README), as a 128x128 bit grid over the texture. The child meshes and the adult one share it (measured).
/// </para>
/// </summary>
/// <summary>Which painted feature is flattened: the chest of a girl before puberty, or the navel of a pregnant woman (PORT.md answer 62).</summary>
internal enum FlattenRegion
{
    Chest,

    /// <summary>
    /// The navel's dimple and the shadow above it on the woman's body sheet: an ellipse at UV (0.1724, 0.309), 0.014 wide and 0.026 high as half-axes
    /// (found with research/bench/navel.py on human_female_body_diffuse: the dimple at pixel 353, 644 of 2048). The painted navel is taken off there and
    /// painted again lower and fainter: by strength x 0.0146 of the sheet's height (30 of 2048: just above where a skirt's band sits, the player's choice; the belly's most forward point is at 61, the mesh point
    /// that carries pixel 358, 704), keeping 1 - 0.45 x strength of its shading. The skin stretches downward over a pregnant belly and the navel flattens.
    /// </summary>
    Navel,
}

internal static class ChestFlatten
{
    const float NavelU = 0.1724f, NavelV = 0.309f, NavelRu = 0.014f, NavelRv = 0.026f;
    /// <summary>How deep a dark patch the colour lift still fills: the chest's smudges are shallow (a deeper gap is the band's painted edge); the navel is a deep dimple.</summary>
    const float NavelLiftReach = 140;
    const float NavelShift = 0.0146f, NavelFade = 0.45f;

    /// <summary>Bump when the arithmetic changes: it is part of the cache file's name.</summary>
    internal const int AlgorithmVersion = 1;

    const int Grid = 128;
    const int FirstRow = 12;

    // Rows FirstRow.. of the footprint: 128 bits each as 32 hex digits, column 0 the top bit of the first digit.
    static readonly string[] FootprintRows =
    [
        "00000000000000000000000000000000",
        "00000000000000000000000000000000",
        "00000000000000000000000000000000",
        "006f0000100000000000000000000000",
        "00ffe003f80000000000000000000000",
        "00fff8fff80000000000000000000000",
        "00fffdfff80000000000000000000000",
        "01fffffffc0000000000000000000000",
        "03fffffffe0000000000000000000000",
        "03fffffffe0000000000000000000000",
        "03fffffffe0000000000000000000000",
        "01fffffffc0000000000000000000000",
        "01fffffffc0000000000000000000000",
        "01fffffffc0000000000000000000000",
        "01fffffffc0000000000000000000000",
        "01fffffff80000000000000000000000",
        "00fffffff80000000000000000000000",
        "003ff8ffe00000000000000000000000",
        "0001f8f8000000000000000000000000",
        "00006070000000000000000000000000",
        "00000000000000000000000000000000",
        "00000000000000000000000000000000",
        "00000000000000000000000000000000",
        "00000000000000000000000000000000"
    ];

    // Sizes in pixels at 2048; they scale with the level's width.
    const float GrainLimit = 7, LiftReach = 22;
    const float DilateAt2048 = 8, FeatherAt2048 = 8, FillAt2048 = 22, DetailAt2048 = 1.3f, LiftAt2048 = 20;

    /// <summary>The cache file's name for a source file, kind and strength: changes with the file's size and time, the strength and the algorithm.</summary>
    internal static string CacheName(string source, FlattenKind kind, float strength, FlattenRegion region = FlattenRegion.Chest)
    {
        var info = new FileInfo(source);
        uint h = 2166136261;
        foreach (char c in Path.GetFullPath(source).ToLowerInvariant()) h = (h ^ c) * 16777619;
        return string.Create(CultureInfo.InvariantCulture,
            $"{Path.GetFileNameWithoutExtension(source)}.{h:x8}.{kind}.s{(int)MathF.Round(Math.Clamp(strength, 0, 1) * 100):D3}.{info.Length:x}-{info.LastWriteTimeUtc.Ticks:x}.a{AlgorithmVersion}{(region == FlattenRegion.Chest ? "" : "." + region + "6")}.dds");
    }

    /// <summary>
    /// The flattened variant of <paramref name="source"/> in <paramref name="cacheDir"/>: its path (made now when missing, the file written whole to a
    /// temporary name and moved into place), or null when strength is 0, the file is not a DXT5 .dds of the expected shape, or anything fails (one line to
    /// <paramref name="log"/>): the caller then keeps the game's own file.
    /// </summary>
    internal static string? Build(string source, FlattenKind kind, float strength, string cacheDir, Action<string>? log = null, FlattenRegion region = FlattenRegion.Chest)
    {
        if (!(strength > 0)) return null;
        try
        {
            string target = Path.Combine(cacheDir, CacheName(source, kind, strength, region));
            if (File.Exists(target)) return target;
            Directory.CreateDirectory(cacheDir);
            var started = System.Diagnostics.Stopwatch.StartNew();
            var data = Flatten(File.ReadAllBytes(source), kind, Math.Min(strength, 1), region);
            string temp = target + "." + Environment.ProcessId + ".tmp";
            File.WriteAllBytes(temp, data);
            File.Move(temp, target, overwrite: true);
            log?.Invoke($"chest flatten: made {Path.GetFileName(target)} in {started.ElapsedMilliseconds} ms");
            return target;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidDataException or NotSupportedException or ArgumentException)
        {
            log?.Invoke($"chest flatten: {Path.GetFileName(source)} not flattened ({e.Message})");
            return null;
        }
    }

    /// <summary>The flattened bytes of a DXT5 .dds (the input is not changed).</summary>
    internal static byte[] Flatten(byte[] file, FlattenKind kind, float strength, FlattenRegion region = FlattenRegion.Chest)
    {
        (int w, int h, _) = Dxt5.Header(file);
        if (w < 256 || h != w || (w & (w - 1)) != 0) throw new NotSupportedException("a square power-of-two sheet is expected");
        var result = (byte[])file.Clone();
        // The small levels are left: below 64 pixels the chest is a few blocks, and the patch never changed them.
        foreach (Dxt5.Level level in Dxt5.Levels(result))
            if (level.Width >= 64) FlattenLevel(result, level.Offset, level.Width, level.Height, kind, strength, region);

        return result;
    }

    #region One mip level

    /// <summary>The window a level's chest work covers, in pixels, and the footprint bit at a pixel of that level.</summary>
    static bool Footprint(int x, int y, int w, int h, FlattenRegion region, float strength)
    {
        if (region == FlattenRegion.Navel)
        {
            // The navel where it is painted and where it goes: one ellipse over both.
            float half = NavelShift * strength / 2;
            float du = ((x + 0.5f) / w - NavelU) / NavelRu, dv = ((y + 0.5f) / h - NavelV - half) / (NavelRv + half);
            return du * du + dv * dv <= 1;
        }

        int cx = x * Grid / w, cy = y * Grid / h - FirstRow;
        if (cy < 0 || cy >= FootprintRows.Length) return false;
        int digit = Convert.ToInt32(FootprintRows[cy][cx >> 2].ToString(), 16);
        return (digit >> (3 - (cx & 3)) & 1) != 0;
    }

    static void FlattenLevel(byte[] f, int offset, int w, int h, FlattenKind kind, float strength, FlattenRegion region)
    {
        float scale = w / 2048f;
        int dilate = Math.Max((int)MathF.Round(DilateAt2048 * scale), 1);
        float feather = MathF.Max(FeatherAt2048 * scale, 0.8f), fill = MathF.Max(FillAt2048 * scale, 2f), detail = MathF.Max(DetailAt2048 * scale, 0.8f),
            lift = MathF.Max(LiftAt2048 * scale, 2f);

        // The chest's pixel box (footprint cells of the whole sheet), then the window: the box plus what the widest blur reads, on block borders.
        int fx0 = 0, fx1 = w, fy0 = FirstRow * h / Grid, fy1 = (FirstRow + FootprintRows.Length) * h / Grid;
        int cellMinX = Grid, cellMaxX = -1;
        foreach (string row in FootprintRows)
            for (int c = 0; c < Grid; c++)
                if ((Convert.ToInt32(row[c >> 2].ToString(), 16) >> (3 - (c & 3)) & 1) != 0) { cellMinX = Math.Min(cellMinX, c); cellMaxX = Math.Max(cellMaxX, c); }
        fx0 = cellMinX * w / Grid; fx1 = (cellMaxX + 1) * w / Grid;
        if (region == FlattenRegion.Navel)
        {
            fx0 = (int)((NavelU - NavelRu) * w); fx1 = (int)((NavelU + NavelRu) * w) + 1; fy0 = (int)((NavelV - NavelRv) * h); fy1 = (int)((NavelV + NavelRv + NavelShift * strength) * h) + 1;
        }

        float reach = region == FlattenRegion.Navel ? NavelLiftReach : LiftReach;
        int pad = (int)MathF.Ceiling(MathF.Max(8 * fill, 3 * lift)) + dilate + (int)(3 * feather) + 8;
        int x0 = Math.Max(fx0 - pad, 0) & ~3, y0 = Math.Max(fy0 - pad, 0) & ~3, x1 = Math.Min((fx1 + pad + 3) & ~3, w), y1 = Math.Min((fy1 + pad + 3) & ~3, h);
        int ww = x1 - x0, wh = y1 - y0;

        // Decode the window.
        int bw = w / 4;
        var R = new float[ww * wh]; var G = new float[ww * wh]; var B = new float[ww * wh]; var A = new float[ww * wh];
        Span<float> br = stackalloc float[16], bg = stackalloc float[16], bb = stackalloc float[16], ba = stackalloc float[16];
        for (int by = y0 / 4; by < y1 / 4; by++)
            for (int bx = x0 / 4; bx < x1 / 4; bx++)
            {
                Dxt5.DecodeBlock(f, offset + (by * bw + bx) * Dxt5.BlockBytes, br, bg, bb, ba);
                for (int j = 0; j < 4; j++)
                    for (int i = 0; i < 4; i++)
                    {
                        int p = (by * 4 + j - y0) * ww + bx * 4 + i - x0;
                        R[p] = br[j * 4 + i]; G[p] = bg[j * 4 + i]; B[p] = bb[j * 4 + i]; A[p] = ba[j * 4 + i];
                    }
            }

        // Masks: the footprint dilated (hard), the feathered strength mask, the outside weight.
        var hard = new float[ww * wh];
        for (int y = 0; y < wh; y++)
            for (int x = 0; x < ww; x++) hard[y * ww + x] = Footprint(x0 + x, y0 + y, w, h, region, strength) ? 1 : 0;
        var grown = Dilate(hard, ww, wh, dilate);
        var mask = Blur(grown, ww, wh, feather);
        var outside = new float[ww * wh];
        for (int i = 0; i < outside.Length; i++) outside[i] = 1 - grown[i];

        // The navel: every changed channel is flattened in full, then the painted navel (what the flattening took off) is put back lower and fainter.
        float[][]? before = null;
        float asked = strength;
        if (region == FlattenRegion.Navel)
        {
            before = [(float[])R.Clone(), (float[])G.Clone(), (float[])B.Clone(), (float[])A.Clone()];
            strength = 1;
        }

        // The target of each changed channel.
        switch (kind)
        {
            case FlattenKind.VestNormal: Normal(R, ww, wh, outside, mask, strength, fill, detail); Normal(G, ww, wh, outside, mask, strength, fill, detail); break;
            case FlattenKind.BodyNormal: Normal(A, ww, wh, outside, mask, strength, fill, detail); Normal(G, ww, wh, outside, mask, strength, fill, detail); break;
            default:
                bool grain = region == FlattenRegion.Chest;   // the navel's fine speckle goes with it; a shirt's weave stays
                Diffuse(R, ww, wh, mask, strength, detail, lift, reach, grain); Diffuse(G, ww, wh, mask, strength, detail, lift, reach, grain); Diffuse(B, ww, wh, mask, strength, detail, lift, reach, grain);
                break;
        }

        if (before is not null)
        {
            int down = (int)MathF.Round(NavelShift * asked * h);
            float keep = 1 - NavelFade * asked;
            float[][] now = [R, G, B, A];
            for (int ch = 0; ch < 4; ch++)
            {
                float[] flat = (float[])now[ch].Clone(), was = before[ch], c = now[ch];
                for (int y = down; y < wh; y++)
                    for (int x = 0; x < ww; x++)
                    {
                        int from = (y - down) * ww + x;
                        c[y * ww + x] = Math.Clamp(flat[y * ww + x] + keep * (was[from] - flat[from]), 0, 255);
                    }
            }

            strength = asked;
        }

        // Encode the blocks the mask reaches; every other block stays as it was.
        for (int by = y0 / 4; by < y1 / 4; by++)
            for (int bx = x0 / 4; bx < x1 / 4; bx++)
            {
                bool touched = false;
                for (int j = 0; j < 4 && !touched; j++)
                    for (int i = 0; i < 4; i++)
                        if (mask[(by * 4 + j - y0) * ww + bx * 4 + i - x0] * strength > 0.002f) { touched = true; break; }
                if (!touched) continue;
                for (int j = 0; j < 4; j++)
                    for (int i = 0; i < 4; i++)
                    {
                        int p = (by * 4 + j - y0) * ww + bx * 4 + i - x0;
                        br[j * 4 + i] = R[p]; bg[j * 4 + i] = G[p]; bb[j * 4 + i] = B[p]; ba[j * 4 + i] = A[p];
                    }

                int o = offset + (by * bw + bx) * Dxt5.BlockBytes;
                if (kind == FlattenKind.BodyNormal) Dxt5.EncodeAlpha(f, o, ba); // alpha is X there; elsewhere the original alpha bytes are kept
                Dxt5.EncodeColour(f, o + 8, br, bg, bb);
            }
    }

    /// <summary>
    /// A normal channel: the smooth fill from the pixels outside the chest (the surroundings' own slow variation, so the shirt and the neck and belly stay
    /// continuous) plus the fine weave (<paramref name="detail"/>), blended in by the mask. In place.
    /// </summary>
    static void Normal(float[] c, int w, int h, float[] outside, float[] mask, float strength, float fill, float detail)
    {
        var lo = FillFrom(c, outside, w, h, fill);
        var low = Blur(c, w, h, detail);
        for (int i = 0; i < c.Length; i++)
        {
            float target = lo[i] + Math.Clamp(c[i] - low[i], -GrainLimit, GrainLimit); // the weave's grain stays, a sharp crease (larger) does not
            c[i] = Math.Clamp(c[i] + mask[i] * strength * (target - c[i]), 0, 255);
        }
    }

    /// <summary>
    /// A colour channel: its slow part is lifted where it is darker than its neighbourhood's own (blurred twice, kept where brighter), the weave on top
    /// is kept. In place.
    /// </summary>
    static void Diffuse(float[] c, int w, int h, float[] mask, float strength, float detail, float lift, float reach, bool grain)
    {
        var low = Blur(c, w, h, detail);
        var r1 = Blur(low, w, h, lift);
        for (int i = 0; i < r1.Length; i++) r1[i] = MathF.Max(low[i], r1[i]);
        var r2 = Blur(r1, w, h, lift);
        for (int i = 0; i < c.Length; i++)
        {
            // A gap this deep is a painted edge (the band's own border against skin), not a smudge: the lift fades out above LiftReach.
            float d = MathF.Max(r2[i] - low[i], 0), q = d / reach;
            float target = low[i] + d * MathF.Exp(-q * q) + (grain ? c[i] - low[i] : 0);
            c[i] = Math.Clamp(c[i] + mask[i] * strength * (target - c[i]), 0, 255);
        }
    }

    /// <summary>
    /// Fills the area where <paramref name="known"/> is 0 from where it is 1: normalised blurs at four growing radii, each pixel taking the finest one
    /// that sees enough known weight (so the middle of a wide hole is filled from the far edge smoothly, not clamped to the nearest pixel).
    /// </summary>
    static float[] FillFrom(float[] c, float[] known, int w, int h, float sigma)
    {
        // The fill is smooth by construction, so it is computed on a grid f times coarser and read back bilinearly (the big blurs would be slow at full size).
        int f = Math.Max((int)(sigma / 5), 1), dw = (w + f - 1) / f, dh = (h + f - 1) / f;
        var kn = new float[dw * dh];
        var wt = new float[dw * dh];
        for (int y = 0; y < h; y++)
            for (int x = 0; x < w; x++)
            {
                int d = (y / f) * dw + x / f;
                kn[d] += known[y * w + x];
                wt[d] += known[y * w + x] * c[y * w + x];
            }

        float cell = f * f;
        for (int i = 0; i < kn.Length; i++) { wt[i] /= cell; kn[i] /= cell; }
        var small = new float[dw * dh];
        var done = new bool[dw * dh];
        float s = sigma / f;
        for (int level = 0; level < 4; level++, s *= 2)
        {
            var num = Blur(wt, dw, dh, s);
            var den = Blur(kn, dw, dh, s);
            for (int i = 0; i < small.Length; i++)
            {
                if (done[i]) continue;
                if (den[i] >= 0.25f || level == 3) { small[i] = den[i] > 1e-12f ? num[i] / den[i] : 128; done[i] = true; }
            }
        }

        var result = new float[c.Length];
        for (int y = 0; y < h; y++)
            for (int x = 0; x < w; x++)
            {
                float gx = Math.Clamp((x + 0.5f) / f - 0.5f, 0, dw - 1), gy = Math.Clamp((y + 0.5f) / f - 0.5f, 0, dh - 1);
                int ix = Math.Min((int)gx, dw - 2 < 0 ? 0 : dw - 2), iy = Math.Min((int)gy, dh - 2 < 0 ? 0 : dh - 2);
                float fx = gx - ix, fy = gy - iy;
                int jx = Math.Min(ix + 1, dw - 1), jy = Math.Min(iy + 1, dh - 1);
                result[y * w + x] = (small[iy * dw + ix] * (1 - fx) + small[iy * dw + jx] * fx) * (1 - fy) + (small[jy * dw + ix] * (1 - fx) + small[jy * dw + jx] * fx) * fy;
            }

        return result;
    }

    static float[] Dilate(float[] m, int w, int h, int r)
    {
        var a = new float[m.Length];
        for (int y = 0; y < h; y++)
            for (int x = 0; x < w; x++)
            {
                float v = 0;
                for (int k = Math.Max(x - r, 0); k <= Math.Min(x + r, w - 1) && v < 1; k++) v = MathF.Max(v, m[y * w + k]);
                a[y * w + x] = v;
            }

        var b = new float[m.Length];
        for (int y = 0; y < h; y++)
            for (int x = 0; x < w; x++)
            {
                float v = 0;
                for (int k = Math.Max(y - r, 0); k <= Math.Min(y + r, h - 1) && v < 1; k++) v = MathF.Max(v, a[k * w + x]);
                b[y * w + x] = v;
            }

        return b;
    }

    /// <summary>A separable Gaussian, edges clamped.</summary>
    static float[] Blur(float[] src, int w, int h, float sigma)
    {
        int r = Math.Max((int)MathF.Ceiling(sigma * 3), 1);
        var k = new float[2 * r + 1];
        float sum = 0;
        for (int i = -r; i <= r; i++) sum += k[i + r] = MathF.Exp(-i * i / (2 * sigma * sigma));
        for (int i = 0; i < k.Length; i++) k[i] /= sum;
        var tmp = new float[src.Length];
        for (int y = 0; y < h; y++)
            for (int x = 0; x < w; x++)
            {
                float v = 0;
                for (int i = -r; i <= r; i++) v += k[i + r] * src[y * w + Math.Clamp(x + i, 0, w - 1)];
                tmp[y * w + x] = v;
            }

        var dst = new float[src.Length];
        for (int y = 0; y < h; y++)
            for (int x = 0; x < w; x++)
            {
                float v = 0;
                for (int i = -r; i <= r; i++) v += k[i + r] * tmp[Math.Clamp(y + i, 0, h - 1) * w + x];
                dst[y * w + x] = v;
            }

        return dst;
    }

    #endregion
}
