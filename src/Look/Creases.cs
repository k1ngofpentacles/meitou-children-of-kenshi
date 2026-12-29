namespace MeitouChildrenOfKenshi;

/// <summary>The four kinds of child head whose creases are known (V238).</summary>
internal enum CreaseFace
{
    Girl,
    Boy,
    ShekGirl,
    ShekBoy,
}

/// <summary>Where the eyes, the mouth and the nose of a head are on its sheet of 1024, each with its half axes.</summary>
internal sealed record FacePlaces((double X, double Y) Left, (double X, double Y) Right, (double Rx, double Ry) Eye, (double X, double Y, double Rx, double Ry) Lips, (double X, double Y, double Rx, double Ry) Nose);

/// <summary>
/// A child's face without the creases of a grown one (V238 of research/decisions-sitting-carried-baby-2026-12-26.md; the numbers are those of
/// research/baby-2026-12-26/crease.py, which counts where a text differs): inside the places of the creases the paint is replaced by the skin
/// around it and the relief is filled from around it, and the fine grain of both stays. On a Shek the plates are also less accentuated over the
/// whole face. Everything is multiplied by a strength, 1 for a newborn.
/// <para>Pure arithmetic on planes of 0 to 255, no files; it runs on a worker.</para>
/// </summary>
internal static class Creases
{
    /// <summary>The width the places and the radii are measured on; a sheet of another size takes them scaled.</summary>
    private const double Authored = 1024;

    // The shares of the strength (V238, point 2): what the eye's line, the brows, the lips and the nostrils get less, what a Shek's plate gets less,
    // and how far the plates are drawn back over the whole face, in paint and in relief.
    private const float FeaturesLess = 0.5f, PlatesLess = 0.6f, CalmPaint = 0.4f, CalmRelief = 0.45f;

    private const double Soft = 0.55;

    private static readonly int[] PaintRadii = [8, 18, 34, 60], ReliefRadii = [6, 14, 28, 50];

    /// <summary>An ellipse on the sheet of 1024: its centre, its two half axes and its weight.</summary>
    private readonly record struct Ellipse(double X, double Y, double Rx, double Ry, double Weight = 1);

    /// <summary>The places of one head.</summary>
    /// <param name="Middle">The middle of the face, about which <paramref name="Sides"/> and <paramref name="Wide"/> are mirrored.</param>
    /// <param name="Left">The centre of the left eye, <paramref name="Right"/> of the right one: <paramref name="Eyes"/> are laid on each.</param>
    /// <param name="Eye">The half axes of an eye's opening.</param>
    /// <param name="Brow">Where the strokes of the left brow are looked for; null on a Shek.</param>
    /// <param name="Cheek">A Shek: bare skin, against which the plates are found.</param>
    /// <param name="Whole">A Shek: the face over which the plates are drawn back.</param>
    /// <param name="Share">The share of the change this head gets.</param>
    private sealed record Places(double Middle, (double X, double Y) Left, (double X, double Y) Right, (double Rx, double Ry) Eye, Ellipse Lips, Ellipse Nose,
        Ellipse[] Eyes, Ellipse[] Sides, Ellipse[] Central, Ellipse[] Wide, Ellipse? Brow, (int X, int Y)? Cheek, Ellipse? Whole, float Share);

    // In the order of CreaseFace; dict H of crease.py: Eyes is its eyesoft, Sides its side, Central its middle, Wide its extra.
    private static readonly Places[] Heads =
    [
        new(512, (420, 584), (605, 583), (42, 20), new(512, 727, 64, 18), new(511, 670, 30, 10),
            [new(425, 612, 78, 36), new(468, 604, 26, 32), new(418, 562, 72, 20)],
            [new(450, 700, 34, 44), new(436, 746, 34, 26)],
            [new(512, 560, 46, 42), new(512, 478, 170, 52), new(512, 768, 80, 24)],
            [new(512, 640, 62, 52, 0.7), new(512, 695, 50, 18, 0.8), new(440, 735, 34, 30), new(512, 775, 90, 34), new(452, 700, 40, 50)],
            new(428, 545, 84, 28), null, null, 1),
        new(512, (415, 523), (613, 525), (47, 28), new(512, 703, 68, 22), new(513, 630, 34, 11),
            [new(414, 556, 80, 38), new(466, 544, 26, 34), new(414, 498, 74, 18)],
            [new(430, 668, 36, 46), new(398, 714, 38, 28)],
            [new(512, 482, 46, 46), new(512, 408, 175, 56), new(512, 756, 86, 26)],
            [new(512, 596, 70, 60, 0.7), new(512, 665, 54, 18, 0.8), new(432, 705, 40, 32), new(512, 752, 100, 36), new(430, 668, 44, 52)],
            new(418, 478, 104, 30), null, null, 1),
        new(529, (445, 632), (613, 632), (40, 20), new(529, 792, 64, 18), new(531, 727, 32, 10),
            [new(448, 668, 58, 30), new(486, 660, 18, 24), new(445, 610, 50, 14), new(400, 640, 22, 26)],
            [new(466, 752, 24, 34), new(466, 800, 16, 14)],
            [new(529, 826, 46, 12)],
            [new(529, 715, 60, 44, 0.7), new(529, 762, 46, 16, 0.8), new(462, 796, 30, 26), new(529, 832, 80, 28), new(466, 752, 34, 44)],
            null, (400, 740), new(529, 700, 300, 320), 0.85f),
        new(504, (417, 690), (590, 690), (40, 20), new(504, 837, 76, 16), new(505, 781, 32, 10),
            [new(417, 720, 60, 30), new(458, 708, 18, 24), new(417, 668, 52, 14), new(370, 696, 22, 26)],
            [new(436, 806, 24, 32), new(424, 850, 16, 14)],
            [new(504, 876, 50, 12)],
            [new(504, 768, 66, 46, 0.7), new(504, 808, 50, 16, 0.8), new(420, 842, 32, 26), new(504, 880, 90, 28), new(436, 806, 34, 44)],
            null, (384, 780), new(504, 720, 300, 320), 0.85f),
    ];

    /// <summary>The places of a kind of head, for the furrows of the old (<see cref="Wear"/>): the game's grown heads have the child heads' places, as both lie on the same mesh.</summary>
    internal static FacePlaces PlacesOf(CreaseFace face)
    {
        Places z = Heads[(int)face];
        return new FacePlaces(z.Left, z.Right, z.Eye, (z.Lips.X, z.Lips.Y, z.Lips.Rx, z.Lips.Ry), (z.Nose.X, z.Nose.Y, z.Nose.Rx, z.Nose.Ry));
    }

    /// <summary>The part of a sheet that is worked on: whatever a blur can reach from a place.</summary>
    private readonly record struct Window(int X, int Y, int Width, int Height, int Sheet)
    {
        internal int Count => Width * Height;

        internal double Scale => Sheet / Authored;

        internal int Radius(int r) => Math.Max((int)Math.Round(r * Scale), 1);
    }

    /// <summary>The colour sheet's three planes without the creases, in place.</summary>
    internal static void Paint(float[][] sheet, int size, CreaseFace face, double strength)
    {
        if (strength <= 0) return;

        Places z = Heads[(int)face];
        Window w = WindowOf(z, size);
        float[][] now = Cut(sheet, w);
        (float[] change, float[] known) = Where(z, w, now, strength);
        if (z.Whole is { } whole) Calm(now, w, whole, CalmPaint * strength);

        Fill fill = new(known, w, PaintRadii);
        foreach (float[] plane in now)
        {
            float[] skin = fill.Of(plane), low = Blur(plane, w, w.Radius(5));
            for (int i = 0; i < plane.Length; i++)
                plane[i] += (skin[i] + Math.Clamp(plane[i] - low[i], -10, 10) - plane[i]) * change[i];
        }

        Back(sheet, now, w);
    }

    /// <summary>
    /// The relief map's four planes without the creases, in place: Y is in green, which red and blue repeat, and X in alpha.
    /// <paramref name="paint"/> is the colour sheet of the same head and size, on which the places are found.
    /// </summary>
    internal static void Relief(float[][] map, float[][] paint, int size, CreaseFace face, double strength)
    {
        if (strength <= 0) return;

        Places z = Heads[(int)face];
        Window w = WindowOf(z, size);
        float[][] now = Cut(map, w);
        (float[] change, float[] known) = Where(z, w, Cut(paint, w), strength);
        if (z.Whole is { } whole) Calm(now, w, whole, CalmRelief * strength);

        Fill fill = new(known, w, ReliefRadii);
        float[] moved = [], alpha = now[3];
        foreach (float[] plane in new[] { alpha, now[1] })
        {
            // The grain is held to 0.05 of a direction, whose whole range of -1 to 1 is the map's 0 to 255.
            const float grain = 0.05f * 127.5f;
            float[] flat = fill.Of(plane), low = Blur(plane, w, w.Radius(3));
            moved = new float[plane.Length];
            for (int i = 0; i < plane.Length; i++) moved[i] = (flat[i] + Math.Clamp(plane[i] - low[i], -grain, grain) - plane[i]) * change[i];
            if (ReferenceEquals(plane, alpha)) Add(alpha, moved);
        }

        for (int c = 0; c < 3; c++) Add(now[c], moved);
        Back(map, now, w);

        static void Add(float[] plane, float[] change)
        {
            for (int i = 0; i < plane.Length; i++) plane[i] += change[i];
        }
    }

    #region Places

    private static Window WindowOf(Places z, int size)
    {
        double k = size / Authored, left = Authored, top = Authored, right = 0, bottom = 0;
        void Take(Ellipse e)
        {
            (left, right) = (Math.Min(left, e.X - e.Rx), Math.Max(right, e.X + e.Rx));
            (top, bottom) = (Math.Min(top, e.Y - e.Ry), Math.Max(bottom, e.Y + e.Ry));
        }

        foreach (Ellipse e in All(z)) Take(e);
        if (z.Whole is { } whole) Take(whole);

        // Three box blurs of the widest radius reach this far; the rest is for the small blurs of the brows and the plates.
        const double reach = 3 * 60 + 30;
        int x0 = Math.Max((int)((left - reach) * k), 0), y0 = Math.Max((int)((top - reach) * k), 0);
        int x1 = Math.Min((int)Math.Ceiling((right + reach) * k), size), y1 = Math.Min((int)Math.Ceiling((bottom + reach) * k), size);
        return new Window(x0, y0, x1 - x0, y1 - y0, size);
    }

    /// <summary>Every ellipse in which something changes, those of both sides.</summary>
    private static IEnumerable<Ellipse> All(Places z) => Spots(z).Concat(Features(z)).Concat(Brows(z));

    private static IEnumerable<Ellipse> Spots(Places z)
    {
        foreach (Ellipse e in z.Eyes)
        {
            yield return e;
            yield return e with { X = z.Right.X - (e.X - z.Left.X), Y = z.Right.Y + (e.Y - z.Left.Y) };
        }

        foreach (Ellipse e in z.Central) yield return e;
        foreach (Ellipse e in z.Sides.Concat(z.Wide))
        {
            yield return e;
            yield return e with { X = 2 * z.Middle - e.X };
        }
    }

    private static IEnumerable<Ellipse> Features(Places z) =>
        [z.Lips, z.Nose, new(z.Left.X, z.Left.Y, z.Eye.Rx, z.Eye.Ry), new(z.Right.X, z.Right.Y, z.Eye.Rx, z.Eye.Ry)];

    private static IEnumerable<Ellipse> Brows(Places z) => z.Brow is { } brow ? [brow, brow with { X = 2 * z.Middle - brow.X }] : [];

    /// <summary>How much of the change each pixel gets, and how far the fill may read from it, both 0 to 1 (<c>places</c> of crease.py).</summary>
    private static (float[] Change, float[] Known) Where(Places z, Window w, float[][] paint, double strength)
    {
        var light = new float[w.Count];
        for (int i = 0; i < light.Length; i++) light[i] = paint[0][i] * 0.299f + paint[1][i] * 0.587f + paint[2][i] * 0.114f;

        var spots = new float[w.Count];
        foreach (Ellipse e in Spots(z)) Lay(spots, w, e, Soft);

        // The eye's line, the lips and the nostrils by their places; the brows by their strokes, wherever they are painted.
        var features = new float[w.Count];
        double[] edges = [0.3, 0.4, 0.25, 0.25];
        foreach ((Ellipse e, double edge) in Features(z).Zip(edges)) Lay(features, w, e, edge);
        if (z.Brow is not null)
        {
            var strokes = new float[w.Count];
            foreach (Ellipse e in Brows(z)) Lay(strokes, w, e, 0.3);
            float[] low = Blur(light, w, w.Radius(7));
            for (int i = 0; i < strokes.Length; i++) strokes[i] *= Math.Clamp((low[i] - light[i] - 3) / 6, 0, 1);
            strokes = Blur(strokes, w, w.Radius(2));
            for (int i = 0; i < strokes.Length; i++) features[i] = Math.Max(features[i], Math.Clamp(strokes[i] * 3, 0, 1));
        }

        float[]? plates = z.Cheek is { } cheek ? Plates(light, w, cheek) : null;
        var known = new float[w.Count];
        for (int i = 0; i < spots.Length; i++)
        {
            float feature = Math.Clamp(features[i] * 3, 0, 1), plate = plates?[i] ?? 0, at = Math.Max(spots[i], feature);
            known[i] = (1 - Math.Clamp(at * 5, 0, 1)) * (1 - feature) * (1 - plate);
            spots[i] = at * (1 - FeaturesLess * features[i]) * (1 - PlatesLess * plate) * z.Share * (float)strength;
        }

        return (spots, known);
    }

    /// <summary>A Shek's plates: much lighter than the skin of the cheek.</summary>
    private static float[] Plates(float[] light, Window w, (int X, int Y) cheek)
    {
        float skin = Percentile(light, w, cheek.X - 25, cheek.Y - 20, cheek.X + 25, cheek.Y + 20, 0.5), top = Percentile(light, w, 250, 400, 800, 1000, 0.97);
        float from = skin + 0.45f * (top - skin);
        var plates = new float[light.Length];
        for (int i = 0; i < plates.Length; i++) plates[i] = Math.Clamp((light[i] - from) / 12, 0, 1);
        plates = Blur(plates, w, w.Radius(3));
        for (int i = 0; i < plates.Length; i++) plates[i] = Math.Clamp(plates[i] * 4, 0, 1);
        return plates;
    }

    /// <summary>The value below which a share of a rectangle of the 1024 sheet lies, between two pixels in a straight line.</summary>
    private static float Percentile(float[] plane, Window w, int left, int top, int right, int bottom, double share)
    {
        int x0 = (int)(left * w.Scale) - w.X, x1 = (int)(right * w.Scale) - w.X, y0 = (int)(top * w.Scale) - w.Y, y1 = (int)(bottom * w.Scale) - w.Y;
        var values = new float[(x1 - x0) * (y1 - y0)];
        for (int y = y0; y < y1; y++) Array.Copy(plane, y * w.Width + x0, values, (y - y0) * (x1 - x0), x1 - x0);
        Array.Sort(values);
        double at = share * (values.Length - 1);
        int below = (int)at, above = Math.Min(below + 1, values.Length - 1);
        return (float)(values[below] + (values[above] - values[below]) * (at - below));
    }

    /// <summary>Lays an ellipse on a mask, 1 inside and falling to 0 at its edge over a share of its radius; the larger value stays.</summary>
    private static void Lay(float[] mask, Window w, Ellipse e, double edge)
    {
        double k = w.Scale, cx = e.X * k, cy = e.Y * k, rx = e.Rx * k, ry = e.Ry * k;
        int x0 = Math.Max((int)(cx - rx) - w.X, 0), x1 = Math.Min((int)(cx + rx) + 1 - w.X, w.Width - 1);
        int y0 = Math.Max((int)(cy - ry) - w.Y, 0), y1 = Math.Min((int)(cy + ry) + 1 - w.Y, w.Height - 1);
        for (int y = y0; y <= y1; y++)
        {
            double dy = (y + w.Y - cy) / ry;
            for (int x = x0; x <= x1; x++)
            {
                double dx = (x + w.X - cx) / rx;
                float value = (float)(Math.Clamp((1 - Math.Sqrt(dx * dx + dy * dy)) / edge, 0, 1) * e.Weight);
                ref float here = ref mask[y * w.Width + x];
                if (value > here) here = value;
            }
        }
    }

    #endregion

    #region Planes

    /// <summary>What stands out from its wide surroundings is drawn back by a share, over the whole face.</summary>
    private static void Calm(float[][] planes, Window w, Ellipse face, double by)
    {
        var mask = new float[w.Count];
        Lay(mask, w, face with { Weight = by }, 0.3);
        foreach (float[] plane in planes)
        {
            float[] low = Blur(plane, w, w.Radius(40));
            for (int i = 0; i < plane.Length; i++) plane[i] -= (plane[i] - low[i]) * mask[i];
        }
    }

    /// <summary>
    /// Fills a plane where <c>known</c> is 0 from where it is 1, the finest blur that sees enough first (<c>fill</c> of crease-fill.py, after
    /// <see cref="ChestFlatten"/>). What each blur sees is the same for every plane, so it is worked out once.
    /// </summary>
    private sealed class Fill
    {
        private readonly float[] _known;
        private readonly Window _window;
        private readonly (int Radius, float[] Sees, float[] Share)[] _blurs;

        internal Fill(float[] known, Window window, int[] radii)
        {
            (_known, _window) = (known, window);
            _blurs = new (int, float[], float[])[radii.Length];
            var left = new float[known.Length];
            Array.Fill(left, 1f);
            for (int b = 0; b < radii.Length; b++)
            {
                int radius = window.Radius(radii[b]);
                float[] sees = Blur(known, window, radius), share = new float[known.Length];
                bool last = b == radii.Length - 1;
                for (int i = 0; i < share.Length; i++)
                {
                    // What no blur saw enough of is the widest one's.
                    share[i] = last ? left[i] : Math.Clamp(sees[i] / 0.25f, 0, 1) * left[i];
                    left[i] -= share[i];
                }

                _blurs[b] = (radius, sees, share);
            }
        }

        internal float[] Of(float[] plane)
        {
            var source = new float[plane.Length];
            for (int i = 0; i < source.Length; i++) source[i] = plane[i] * _known[i];

            var filled = new float[plane.Length];
            foreach ((int radius, float[] sees, float[] share) in _blurs)
            {
                float[] sum = Blur(source, _window, radius);
                for (int i = 0; i < filled.Length; i++) filled[i] += sum[i] / Math.Max(sees[i], 1e-6f) * share[i];
            }

            return filled;
        }
    }

    /// <summary>Three box blurs, close to a Gaussian; beyond the edge its last pixel goes on. The cost does not grow with the radius.</summary>
    private static float[] Blur(float[] plane, Window w, int radius)
    {
        float[] from = (float[])plane.Clone(), to = new float[plane.Length];
        int width = w.Width, height = w.Height;
        double part = 1.0 / (2 * radius + 1);
        var sums = new double[width];
        for (int pass = 0; pass < 3; pass++)
        {
            for (int y = 0; y < height; y++)
            {
                ReadOnlySpan<float> row = from.AsSpan(y * width, width);
                Span<float> into = to.AsSpan(y * width, width);
                double sum = row[0] * (double)(radius + 1);
                for (int x = 1; x <= radius; x++) sum += row[Math.Min(x, width - 1)];
                for (int x = 0; x < width; x++)
                {
                    into[x] = (float)(sum * part);
                    sum += row[Math.Min(x + radius + 1, width - 1)] - (double)row[Math.Max(x - radius, 0)];
                }
            }

            (from, to) = (to, from);

            // Down the columns, a row at a time, so that the memory is read in its order.
            for (int x = 0; x < width; x++) sums[x] = from[x] * (double)(radius + 1);
            for (int y = 1; y <= radius; y++)
            {
                ReadOnlySpan<float> row = from.AsSpan(Math.Min(y, height - 1) * width, width);
                for (int x = 0; x < row.Length; x++) sums[x] += row[x];
            }

            for (int y = 0; y < height; y++)
            {
                Span<float> into = to.AsSpan(y * width, width);
                ReadOnlySpan<float> next = from.AsSpan(Math.Min(y + radius + 1, height - 1) * width, width), gone = from.AsSpan(Math.Max(y - radius, 0) * width, width);
                Span<double> sum = sums.AsSpan(0, width);
                for (int x = 0; x < into.Length; x++)
                {
                    into[x] = (float)(sum[x] * part);
                    sum[x] += next[x] - (double)gone[x];
                }
            }

            (from, to) = (to, from);
        }

        return from;
    }

    private static float[][] Cut(float[][] sheet, Window w) => [.. sheet.Select(plane =>
    {
        var part = new float[w.Count];
        for (int y = 0; y < w.Height; y++) Array.Copy(plane, (y + w.Y) * w.Sheet + w.X, part, y * w.Width, w.Width);
        return part;
    })];

    private static void Back(float[][] sheet, float[][] part, Window w)
    {
        for (int c = 0; c < sheet.Length; c++)
            for (int y = 0; y < w.Height; y++)
                for (int x = 0; x < w.Width; x++) sheet[c][(y + w.Y) * w.Sheet + w.X + x] = Math.Clamp(part[c][y * w.Width + x], 0, 255);
    }

    #endregion
}
