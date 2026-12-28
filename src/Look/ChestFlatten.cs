using System.Globalization;
using System.Numerics;
using System.Text.RegularExpressions;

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

/// <summary>Which painted feature is flattened: the chest of a girl before puberty, or the navel of a pregnant woman (PORT.md answer 62).</summary>
internal enum FlattenRegion
{
    /// <summary>A girl's chest on the human child mesh.</summary>
    Chest,

    /// <summary>A girl's chest on the Shek's mesh: the same place on the sheet, by the other family's table.
    /// Choice: files of her own. Both peoples wear the same shirts, so a shirt both wear is made twice, two files of 5 MB a step; by one table for
    /// both a Shek girl's share would be up to 0.43 off at step 1, where the bud comes, and V178 asks for the same share as the shape.</summary>
    ChestShek,

    /// <summary>
    /// The navel's dimple and the shadow above it on the woman's body sheet: an ellipse at UV (0.1724, 0.309), 0.014 wide and 0.026 high as half-axes
    /// (found with research/bench/navel.py on human_female_body_diffuse: the dimple at pixel 353, 644 of 2048). The painted navel is taken off there and
    /// painted again lower and fainter: by strength x 0.0146 of the sheet's height (30 of 2048: just above where a skirt's band sits, the player's choice; the belly's most forward point is at 61, the mesh point
    /// that carries pixel 358, 704), keeping 1 - 0.45 x strength of its shading. The skin stretches downward over a pregnant belly and the navel flattens.
    /// </summary>
    Navel,
}

/// <summary>
/// Flattens the painted chest of a female body or undershirt sheet (PORT.md answer 38) and writes the result as a DXT5 .dds the engine loads like the
/// original. Pure .NET, no engine types. Only DXT5 is read (every map involved is: see the patch's README.md); the mip chain is rebuilt level by level, and every
/// block outside the region is copied byte for byte from the source.
/// Moved from the patch (design/look.md 1.1); its block and level code is in <see cref="Dxt5"/>, which the face skin shares.
/// <para>
/// Where a girl's paint goes is the body model's to say (unit look-21, V178): each texel by the share by which the one move of her trunk
/// (<see cref="TrunkMove"/>) lays the bust flat there, so shape, lighting and paint agree. The surface that carries it is
/// <see cref="ChestFootprint"/>. Until that unit it was the patch's grid of 16 by 16 texels under the breast bones' triangles, one strength over
/// all of it: it left out what lies between the breasts above and below, and the sides under the arms.
/// </para>
/// </summary>
internal static class ChestFlatten
{
    const float NavelU = 0.1724f, NavelV = 0.309f, NavelRu = 0.014f, NavelRv = 0.026f;
    /// <summary>How deep a dark patch the colour lift still fills: the chest's smudges are shallow (a deeper gap is the band's painted edge); the navel is a deep dimple.</summary>
    const float NavelLiftReach = 140;
    const float NavelShift = 0.0146f, NavelFade = 0.45f;

    /// <summary>Bump when the arithmetic changes: it is part of the cache file's name. The chest's is 2 since its region comes from the model; the
    /// navel's copies are the patch's still.</summary>
    internal const int ChestVersion = 2, NavelVersion = 1;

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
            $"{Path.GetFileNameWithoutExtension(source)}.{h:x8}.{kind}.s{(int)MathF.Round(Math.Clamp(strength, 0, 1) * 100):D3}.{info.Length:x}-{info.LastWriteTimeUtc.Ticks:x}.a{(region == FlattenRegion.Navel ? NavelVersion : ChestVersion)}{region switch { FlattenRegion.Chest => "", FlattenRegion.Navel => ".Navel6", _ => "." + region }}.dds");
    }

    // What CacheName gives a chest's copy: kind, strength, the source's length and time, version. A navel's name goes on after the version.
    static readonly Regex ChestCopy = new($@"\.({nameof(FlattenKind.VestNormal)}|{nameof(FlattenKind.BodyNormal)}|{nameof(FlattenKind.Diffuse)})\.s\d{{3}}\.[0-9a-f]+-[0-9a-f]+\.a(\d+)(\.{nameof(FlattenRegion.ChestShek)})?\.dds$", RegexOptions.CultureInvariant);

    /// <summary>Whether a file of the cache folder is a chest's copy by an earlier arithmetic: no look asks for its name any more.</summary>
    internal static bool IsOutdated(string name) =>
        ChestCopy.Match(name) is { Success: true } m && m.Groups[2].Value != ChestVersion.ToString(CultureInfo.InvariantCulture);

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
        float[]? share = region == FlattenRegion.Navel ? null : ShareMap(w, strength, region == FlattenRegion.ChestShek);
        foreach (Dxt5.Level level in Dxt5.Levels(result))
        {
            if (level.Width < 64) break;
            if (share is null) FlattenNavel(result, level.Offset, level.Width, level.Height, kind, strength);
            else
            {
                if (level.Index > 0) share = Halved(share, level.Width);
                FlattenChest(result, level.Offset, level.Width, level.Height, kind, share);
            }
        }

        return result;
    }

    #region The model's share

    /// <summary>
    /// By the points of <see cref="ChestFootprint"/>: how far the move lays the bust flat there when <paramref name="strength"/> of it is still to
    /// come. That is the model's own number, so the bud is let through round the apex first (V168) and the rest of the breast stays flat.
    /// Choice: the points are the human mesh's for both families. A Shek girl's own points have the same places on the sheet, and with her family's
    /// table the shares at them are at most 0.07 off (tools/cok-offline/paint-region.sh measure).
    /// </summary>
    internal static float[] Shares(float strength, bool shek = false) => Shares(strength, TrunkMoveData.Families[shek ? 1 : 0], ChestFootprint.Points);

    /// <summary>For the bench too (tools/cok-offline/PaintRegion.cs), with the other family's surface.</summary>
    internal static float[] Shares(float strength, TrunkMove.Family family, float[] points)
    {
        float[] line = family.W;   // the levels' lines say where a point goes, which is not asked here
        var girl = new TrunkMove.Setup(family, line, line, line, 1 - Math.Clamp(strength, 0, 1));
        var share = new float[points.Length / ChestFootprint.Stride];
        for (int i = 0; i < share.Length; i++)
        {
            ReadOnlySpan<float> p = points.AsSpan(i * ChestFootprint.Stride, ChestFootprint.Stride);
            TrunkMove.Map(girl, new Vector3(p[0], p[1], p[2]), out float flat);
            share[i] = flat * p[5];
        }

        return share;
    }

    /// <summary>
    /// The share at every texel of a sheet <paramref name="size"/> wide: straight between a triangle's corners, as the mesh itself lies there. Past
    /// the edge of the painted surface (the arm hole, the side seam) the edge's share goes on for a few texels, because the smaller levels and the
    /// texture filter mix across it.
    /// </summary>
    internal static float[] ShareMap(int size, float strength, bool shek = false) => ShareMap(size, Shares(strength, shek), ChestFootprint.Points, ChestFootprint.Faces);

    internal static float[] ShareMap(int size, float[] at, float[] points, ushort[] faces)
    {
        var map = new float[size * size];
        Array.Fill(map, -1);
        int left = size, right = -1, top = size, bottom = -1;
        for (int i = 0; i < faces.Length; i += 3)
        {
            int a = faces[i], b = faces[i + 1], c = faces[i + 2];
            Vector2 Texel(int p) => new(points[p * ChestFootprint.Stride + 3] * size - 0.5f, points[p * ChestFootprint.Stride + 4] * size - 0.5f);
            Vector2 pa = Texel(a), pb = Texel(b), pc = Texel(c), low = Vector2.Min(pa, Vector2.Min(pb, pc)), high = Vector2.Max(pa, Vector2.Max(pb, pc));
            float d = (pb.Y - pc.Y) * (pa.X - pc.X) + (pc.X - pb.X) * (pa.Y - pc.Y);
            if (d == 0) continue;

            int x0 = Math.Max((int)MathF.Ceiling(low.X), 0), x1 = Math.Min((int)high.X, size - 1), y0 = Math.Max((int)MathF.Ceiling(low.Y), 0), y1 = Math.Min((int)high.Y, size - 1);
            (left, right, top, bottom) = (Math.Min(left, x0), Math.Max(right, x1), Math.Min(top, y0), Math.Max(bottom, y1));
            for (int y = y0; y <= y1; y++)
                for (int x = x0; x <= x1; x++)
                {
                    float l0 = ((pb.Y - pc.Y) * (x - pc.X) + (pc.X - pb.X) * (y - pc.Y)) / d, l1 = ((pc.Y - pa.Y) * (x - pc.X) + (pa.X - pc.X) * (y - pc.Y)) / d, l2 = 1 - l0 - l1;
                    if (MathF.Min(l0, MathF.Min(l1, l2)) < -1e-4f) continue;
                    map[y * size + x] = MathF.Max(map[y * size + x], Math.Clamp(l0 * at[a] + l1 * at[b] + l2 * at[c], 0, 1));
                }
        }

        // One ring of texels a round, each with the largest share beside it.
        var ring = new List<(int Texel, float Share)>();
        for (int round = 0; round < Math.Max((int)MathF.Round(DilateAt2048 * size / 2048f), 1); round++)
        {
            (left, right, top, bottom) = (Math.Max(left - 1, 0), Math.Min(right + 1, size - 1), Math.Max(top - 1, 0), Math.Min(bottom + 1, size - 1));
            ring.Clear();
            for (int y = top; y <= bottom; y++)
                for (int x = left; x <= right; x++)
                {
                    if (map[y * size + x] >= 0) continue;

                    float beside = -1;
                    for (int v = Math.Max(y - 1, 0); v <= Math.Min(y + 1, size - 1); v++)
                        for (int u = Math.Max(x - 1, 0); u <= Math.Min(x + 1, size - 1); u++) beside = MathF.Max(beside, map[v * size + u]);
                    if (beside >= 0) ring.Add((y * size + x, beside));
                }

            foreach ((int texel, float share) in ring) map[texel] = share;
        }

        for (int i = 0; i < map.Length; i++) map[i] = MathF.Max(map[i], 0);
        return map;
    }

    /// <summary>The next level's shares: the mean of the four texels each of its texels stands for, as its colours are.</summary>
    static float[] Halved(float[] share, int size)
    {
        var half = new float[size * size];
        for (int y = 0; y < size; y++)
            for (int x = 0; x < size; x++)
            {
                int o = 2 * y * 2 * size + 2 * x;
                half[y * size + x] = (share[o] + share[o + 1] + share[o + 2 * size] + share[o + 2 * size + 1]) / 4;
            }

        return half;
    }

    #endregion

    #region One mip level

    readonly record struct Box(int X0, int Y0, int X1, int Y1)
    {
        internal bool Meets(Box o) => X0 < o.X1 && o.X0 < X1 && Y0 < o.Y1 && o.Y0 < Y1;

        internal Box With(Box o) => new(Math.Min(X0, o.X0), Math.Min(Y0, o.Y0), Math.Max(X1, o.X1), Math.Max(Y1, o.Y1));

        /// <summary>With what the widest blur reads round it, on block borders, inside the level.</summary>
        internal Box Padded(int pad, int w, int h) =>
            new(Math.Max(X0 - pad, 0) & ~3, Math.Max(Y0 - pad, 0) & ~3, Math.Min((X1 + pad + 3) & ~3, w), Math.Min((Y1 + pad + 3) & ~3, h));
    }

    /// <summary>The sizes above at a level's width.</summary>
    readonly struct Sizes(int w)
    {
        internal readonly int Dilate = Math.Max((int)MathF.Round(DilateAt2048 * w / 2048f), 1);
        internal readonly float Feather = MathF.Max(FeatherAt2048 * w / 2048f, 0.8f), Fill = MathF.Max(FillAt2048 * w / 2048f, 2f),
            Detail = MathF.Max(DetailAt2048 * w / 2048f, 0.8f), Lift = MathF.Max(LiftAt2048 * w / 2048f, 2f);

        /// <summary>The navel's margin, as the patch had it.</summary>
        internal int Pad => (int)MathF.Ceiling(MathF.Max(8 * Fill, 3 * Lift)) + Dilate + (int)(3 * Feather) + 8;

        /// <summary>The chest's: a normal map is filled from as far as the widest fill looks, a colour map is blurred twice.</summary>
        internal int ChestPad(FlattenKind kind) => (int)MathF.Ceiling(kind == FlattenKind.Diffuse ? 6 * Lift : 8 * Fill) + 8;
    }

    /// <summary>
    /// A level by the model's shares: the chest's front, and apart from it the two strips on the sheet's back half that lie under the arms. Each is a
    /// window of its own, because what lies between them is most of the sheet; windows that meet are one, or on the small levels a block in both
    /// would be flattened twice.
    /// </summary>
    static void FlattenChest(byte[] f, int offset, int w, int h, FlattenKind kind, float[] share)
    {
        var sizes = new Sizes(w);
        List<Box> windows = [];
        foreach (Box island in Islands(share, w, h))
        {
            Box window = island.Padded(sizes.ChestPad(kind), w, h);
            for (int i = windows.Count - 1; i >= 0; i--)
                if (windows[i].Meets(window))
                {
                    window = window.With(windows[i]);
                    windows.RemoveAt(i);
                    i = windows.Count;   // the larger window can meet one it did not meet before
                }

            windows.Add(window);
        }

        foreach (Box b in windows)
        {
            int ww = b.X1 - b.X0, wh = b.Y1 - b.Y0;
            var mask = new float[ww * wh];
            for (int y = 0; y < wh; y++) share.AsSpan((b.Y0 + y) * w + b.X0, ww).CopyTo(mask.AsSpan(y * ww));

            // The surroundings a normal map is filled from: every texel the model leaves alone.
            var outside = new float[ww * wh];
            for (int i = 0; i < outside.Length; i++) outside[i] = mask[i] > 0 ? 0 : 1;
            FlattenWindow(f, offset, w, h, b, kind, mask, outside, FlattenRegion.Chest, 1, sizes);
        }
    }

    /// <summary>The boxes of what has a share, split where a column of texels has none.</summary>
    static List<Box> Islands(float[] share, int w, int h)
    {
        var top = new int[w + 1];
        var bottom = new int[w + 1];   // one past the last; 0: nothing in this column
        for (int y = 0; y < h; y++)
            for (int x = 0; x < w; x++)
                if (share[y * w + x] > 0)
                {
                    if (bottom[x] == 0) top[x] = y;
                    bottom[x] = y + 1;
                }

        List<Box> islands = [];
        for (int x = 0; x < w; x++)
        {
            if (bottom[x] == 0) continue;

            var island = new Box(x, top[x], x + 1, bottom[x]);
            for (; bottom[x + 1] > 0; x++) island = island.With(new Box(x + 1, top[x + 1], x + 2, bottom[x + 1]));
            islands.Add(island);
        }

        return islands;
    }

    /// <summary>The footprint of a woman's painted navel, where it is painted and where it goes: one ellipse over both.</summary>
    static bool InNavel(int x, int y, int w, int h, float strength)
    {
        float half = NavelShift * strength / 2;
        float du = ((x + 0.5f) / w - NavelU) / NavelRu, dv = ((y + 0.5f) / h - NavelV - half) / (NavelRv + half);
        return du * du + dv * dv <= 1;
    }

    static void FlattenNavel(byte[] f, int offset, int w, int h, FlattenKind kind, float strength)
    {
        var sizes = new Sizes(w);
        Box b = new Box((int)((NavelU - NavelRu) * w), (int)((NavelV - NavelRv) * h), (int)((NavelU + NavelRu) * w) + 1, (int)((NavelV + NavelRv + NavelShift * strength) * h) + 1)
            .Padded(sizes.Pad, w, h);
        int ww = b.X1 - b.X0, wh = b.Y1 - b.Y0;

        // Masks: the footprint dilated (hard), the feathered strength mask, the outside weight.
        var hard = new float[ww * wh];
        for (int y = 0; y < wh; y++)
            for (int x = 0; x < ww; x++) hard[y * ww + x] = InNavel(b.X0 + x, b.Y0 + y, w, h, strength) ? 1 : 0;
        var grown = Dilate(hard, ww, wh, sizes.Dilate);
        var outside = new float[ww * wh];
        for (int i = 0; i < outside.Length; i++) outside[i] = 1 - grown[i];
        FlattenWindow(f, offset, w, h, b, kind, Blur(grown, ww, wh, sizes.Feather), outside, FlattenRegion.Navel, strength, sizes);
    }

    static void FlattenWindow(byte[] f, int offset, int w, int h, Box box, FlattenKind kind, float[] mask, float[] outside, FlattenRegion region, float strength, Sizes sizes)
    {
        (int x0, int y0, int x1, int y1) = box;
        int ww = x1 - x0, wh = y1 - y0;
        float fill = sizes.Fill, detail = sizes.Detail, lift = sizes.Lift, reach = region == FlattenRegion.Navel ? NavelLiftReach : LiftReach;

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
                bool grain = region != FlattenRegion.Navel;   // the navel's fine speckle goes with it; a shirt's weave stays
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
