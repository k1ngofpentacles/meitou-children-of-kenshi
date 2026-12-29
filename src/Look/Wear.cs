namespace MeitouChildrenOfKenshi;

/// <summary>
/// The skin of an old face (design/aging.md 11): furrows in the paint and in the relief, blotches, spots and less colour. The game has one painted face for every age, and every head of a
/// sex has the same places on its sheet, so the furrows are laid from the places of the eyes, the nose and the mouth (<see cref="Creases.PlacesOf"/>), whatever head somebody has.
/// <para>Choice, all of it by eye: where the furrows run, in which order they come and how deep they get. The player has approved the shapes of the old, drawn without any of this.</para>
/// <para>Pure arithmetic on planes of 0 to 255, no files; it runs on a worker.</para>
/// </summary>
internal static class Wear
{
    /// <summary>How many steps the skin is made at, beside the plain one.</summary>
    internal const int Steps = 6;

    /// <param name="Width">Its half width.</param>
    /// <param name="Steep">How far its walls turn the relief at its deepest, in the map's 127 for a right angle. The game's own furrows on a forehead have 18.</param>
    /// <param name="From">The share of the wear at which it begins.</param>
    private sealed record Furrow((double X, double Y)[] Line, double Width, double Steep, double From);

    private const double Authored = 1024;

    // ---- where they run ----

    /// <summary>The furrows of a head, on the sheet of 1024. Those of one side are given outward from the middle, and laid on both.</summary>
    private static List<Furrow> Furrows(CreaseFace face)
    {
        FacePlaces p = Creases.PlacesOf(face);
        bool shek = face is CreaseFace.ShekBoy or CreaseFace.ShekGirl;
        double u = (p.Right.X - p.Left.X) / 198, middle = (p.Left.X + p.Right.X) / 2, eyes = (p.Left.Y + p.Right.Y) / 2;
        var all = new List<Furrow>();
        void Add(double width, double steep, double from, params (double X, double Y)[] line) => all.Add(new Furrow(line, width * u, shek ? steep * 0.8 : steep, from));

        foreach (int side in new[] { -1, 1 })
        {
            // Not quite the same on both sides, as in no face.
            double uneven = side < 0 ? 1 : 0.93;
            (double X, double Y) eye = side < 0 ? p.Left : p.Right, corner = (p.Lips.X + side * p.Lips.Rx, p.Lips.Y), wing = (p.Nose.X + side * p.Nose.Rx, p.Nose.Y);
            (double, double) E(double x, double y) => (eye.X + side * x * u * uneven, eye.Y + y * u);
            (double, double) C(double x, double y) => (corner.X + side * x * u, corner.Y + y * u * uneven);
            (double, double) N(double x, double y) => (wing.X + side * x * u, wing.Y + y * u);
            (double, double) M(double x, double y) => (middle + side * x * u * uneven, eyes + y * u);

            // From the outer corner of the eye.
            Add(3, 24, 0.12, E(55, -5), E(75, -15), E(98, -21));
            Add(3, 28, 0.05, E(57, 6), E(80, 7), E(106, 5));
            Add(3, 26, 0.2, E(54, 15), E(77, 25), E(99, 38));
            Add(3, 20, 0.5, E(48, 24), E(66, 42), E(82, 64));

            // Under the eye, and the fold over it.
            Add(4, 22, 0.1, E(-40, 24), E(-18, 38), E(10, 42), E(38, 31));
            Add(7, 28, 0.3, E(-46, 33), E(-24, 54), E(10, 62), E(46, 46));
            Add(4, 18, 0.3, E(-32, -27), E(0, -38), E(36, -29), E(56, -13));

            // Beside the nose to the mouth, from the mouth to the chin, and down the cheek.
            Add(8, 40, 0, N(6, -12), N(26, 12), C(20, -28), C(29, 8));
            Add(6, 30, 0.3, C(7, 8), C(16, 32), C(14, 62));
            Add(5, 18, 0.55, C(50, -62), C(58, -10), C(48, 52));
            Add(5, 14, 0.75, C(78, -52), C(86, 0), C(70, 58));

            // Between the brows.
            Add(4, 30, 0.05, M(13, -26), M(17, -56), M(11, -86));
        }

        (double, double) O(double x, double y) => (middle + x * u, eyes + y * u);
        (double, double) L(double x, double y) => (p.Lips.X + x * p.Lips.Rx, p.Lips.Y + y * u);
        Add(3, 15, 0.4, O(-17, -20), O(0, -17), O(17, -20));
        Add(3, 13, 0.55, O(-15, -5), O(0, -2), O(15, -5));
        Add(7, 20, 0.35, L(-0.6, 50), L(0, 42), L(0.6, 50));

        // The lips draw together.
        for (int i = -3; i <= 3; i++)
        {
            double x = i * 0.24 + 0.04 * (i % 2);
            Add(2.4, 17, 0.5, L(x, -p.Lips.Ry / u - 4), L(x * 1.07, -p.Lips.Ry / u - 22));
            Add(2.4, 12, 0.7, L(x + 0.1, p.Lips.Ry / u + 3), L((x + 0.1) * 1.06, p.Lips.Ry / u + 17));
        }

        if (shek) return all;

        // The forehead, and the neck below the chin. A Shek has its plates there.
        (double Y, double Half, double Steep, double From)[] forehead = [(-116, 104, 30, 0), (-143, 128, 34, 0.1), (-171, 120, 28, 0.25), (-198, 98, 22, 0.5)];
        foreach ((double y, double half, double steep, double from) in forehead)
            Add(4.5, steep, from, [.. Enumerable.Range(0, 9).Select(i => i / 4.0 - 1).Select(t => O(t * half + 3, y + 7 * t * t + 4 * Math.Sin(5 * t + y)))]);
        foreach ((double y, double from) in new[] { (186.0, 0.3), (212.0, 0.45) })
            Add(6, 20, from, L(-2.3, y - 16), L(-1.1, y), L(0.1, y + 5), L(1.2, y), L(2.3, y - 14));
        return all;
    }

    /// <summary>How deep a furrow is at a wear, 0 to 1.</summary>
    private static double Deep(Furrow furrow, double wear) => Math.Clamp((wear - furrow.From) / (1 - furrow.From), 0, 1);

    /// <summary>A furrow laid on a plane: 1 along its line, falling off to its sides, and thinning out to its ends.</summary>
    private static void Lay(float[] plane, int size, Furrow furrow, double by, Action<float[], int, float> put)
    {
        double k = size / Authored, width = Math.Max(furrow.Width * k, 0.8);
        (double X, double Y)[] line = [.. furrow.Line.Select(p => (p.X * k, p.Y * k))];
        var laid = new Dictionary<int, float>();
        double length = 0, total = 0;
        for (int i = 1; i < line.Length; i++) total += Distance(line[i - 1], line[i]);
        for (int i = 1; i < line.Length; i++)
        {
            double part = Distance(line[i - 1], line[i]);
            int steps = Math.Max((int)Math.Ceiling(part), 1);
            for (int s = 0; s < steps; s++)
            {
                double t = (double)s / steps, along = (length + part * t) / total, thin = Math.Sin(Math.PI * Math.Clamp(along, 0, 1));
                (double x, double y) = Smooth(line[Math.Max(i - 2, 0)], line[i - 1], line[i], line[Math.Min(i + 1, line.Length - 1)], t);
                double w = width * (0.55 + 0.45 * thin), reach = 3 * w, strength = Math.Pow(thin, 0.6);
                for (int py = Math.Max((int)(y - reach), 0); py <= Math.Min((int)(y + reach) + 1, size - 1); py++)
                    for (int px = Math.Max((int)(x - reach), 0); px <= Math.Min((int)(x + reach) + 1, size - 1); px++)
                    {
                        double d = ((px - x) * (px - x) + (py - y) * (py - y)) / (w * w);
                        if (d > 9) continue;

                        float value = (float)(strength * Math.Exp(-d));
                        int at = py * size + px;
                        if (!laid.TryGetValue(at, out float was) || value > was) laid[at] = value;
                    }
            }

            length += part;
        }

        foreach ((int at, float value) in laid) put(plane, at, (float)(value * by));
    }

    private static double Distance((double X, double Y) a, (double X, double Y) b) => Math.Sqrt((a.X - b.X) * (a.X - b.X) + (a.Y - b.Y) * (a.Y - b.Y));

    /// <summary>A curve through the points (Catmull and Rom).</summary>
    private static (double X, double Y) Smooth((double X, double Y) a, (double X, double Y) b, (double X, double Y) c, (double X, double Y) d, double t)
    {
        double Of(double p, double q, double r, double s) => 0.5 * (2 * q + (r - p) * t + (2 * p - 5 * q + 4 * r - s) * t * t + (3 * q - p - 3 * r + s) * t * t * t);
        return (Of(a.X, b.X, c.X, d.X), Of(a.Y, b.Y, c.Y, d.Y));
    }

    // ---- the relief ----

    /// <summary>
    /// The relief map's four planes with the furrows, in place: up and down is in green, which red and blue repeat, left and right in alpha. Read off the game's own forehead with furrows
    /// (<c>human_male_head_variant1_normal_HI.dds</c>): above a furrow and left of it the map gets brighter, below and right of it darker.
    /// </summary>
    internal static void Relief(float[][] map, int size, CreaseFace face, int step)
    {
        double wear = (double)step / Steps;
        var height = new float[size * size];
        foreach (Furrow furrow in Furrows(face))
        {
            // The walls of this profile are steepest at 0.7 of its width, with 0.86 of its depth over the width.
            double depth = furrow.Steep * Deep(furrow, wear) * Math.Max(furrow.Width * size / Authored, 0.8) / 0.86;
            if (depth > 0) Lay(height, size, furrow, depth, static (plane, at, value) => plane[at] -= value);
        }

        for (int y = 1; y < size - 1; y++)
            for (int x = 1; x < size - 1; x++)
            {
                int at = y * size + x;
                float down = (height[at + size] - height[at - size]) / 2, right = (height[at + 1] - height[at - 1]) / 2;
                if (down == 0 && right == 0) continue;

                for (int c = 0; c < 3; c++) map[c][at] = Math.Clamp(map[c][at] - down, 0, 255);
                map[3][at] = Math.Clamp(map[3][at] - right, 0, 255);
            }
    }

    // ---- the paint ----

    // Shares by red, green and blue: what a furrow, a spot and the hollow of an eye leave of the light.
    private static readonly float[] InFurrow = [0.30f, 0.38f, 0.40f], InSpot = [0.20f, 0.30f, 0.38f], UnderEye = [0.10f, 0.13f, 0.10f];

    private const int Spots = 34;

    /// <summary>The colour sheet's three planes with the furrows, the spots and the blotches, in place.</summary>
    internal static void Paint(float[][] sheet, int size, CreaseFace face, int step)
    {
        double wear = (double)step / Steps, k = size / Authored;
        FacePlaces p = Creases.PlacesOf(face);
        bool shek = face is CreaseFace.ShekBoy or CreaseFace.ShekGirl;
        double u = (p.Right.X - p.Left.X) / 198, middle = (p.Left.X + p.Right.X) / 2, eyes = (p.Left.Y + p.Right.Y) / 2;

        var dark = new float[size * size];
        foreach (Furrow furrow in Furrows(face))
            if (Deep(furrow, wear) is > 0 and var deep) Lay(dark, size, furrow, deep * furrow.Steep / 40, static (plane, at, value) => plane[at] = Math.Min(plane[at] + value, 1));

        var spots = new float[size * size];
        for (int i = 0; i < Spots && !shek; i++)
        {
            // Always the same places: a face that gets older keeps the spots it has.
            double x = middle + (Noise(i, 1) * 2 - 1) * 235 * u, y = eyes + (Noise(i, 2) * 440 - 205) * u, from = 0.3 + 0.6 * Noise(i, 3), r = (3 + 6 * Noise(i, 4)) * u;
            if (wear <= from || Math.Abs(x - p.Lips.X) < p.Lips.Rx * 1.2 && Math.Abs(y - p.Lips.Y) < 45 * u) continue;

            Lay(spots, size, new Furrow([(x - r * 0.4, y), (x + r * 0.4, y + r * 0.3)], r, 0, 0), 0.55 + 0.45 * (wear - from) / (1 - from), static (plane, at, value) => plane[at] = Math.Max(plane[at], value));
        }

        // The whole face: 1 in its middle, nothing where the ears and the eye's own picture lie.
        double reachX = 285 * u, reachY = 330 * u, faceY = eyes + 40 * u;
        for (int y = 0; y < size; y++)
            for (int x = 0; x < size; x++)
            {
                double sx = (x + 0.5) / k, sy = (y + 0.5) / k, fx = (sx - middle) / reachX, fy = (sy - faceY) / reachY;
                float on = (float)Math.Clamp((1 - Math.Sqrt(fx * fx + fy * fy)) / 0.25, 0, 1);
                int at = y * size + x;
                if (on == 0 && dark[at] == 0) continue;

                double eye = Math.Max(Round(sx, sy, p.Left.X, p.Left.Y, p.Eye.Rx, p.Eye.Ry), Round(sx, sy, p.Right.X, p.Right.Y, p.Eye.Rx, p.Eye.Ry));
                float open = 1 - (float)Math.Clamp(eye * 6, 0, 1);
                double hollow = Math.Max(Round(sx, sy, p.Left.X, p.Left.Y + 32 * u, 62 * u, 40 * u), Round(sx, sy, p.Right.X, p.Right.Y + 32 * u, 62 * u, 40 * u));

                // Choice: a Shek's plates are bone and stay as they are; only what is dark enough to be skin is blotched.
                float blotch = shek ? 0 : (float)((Cloud(sx / 70, sy / 70) * 0.6 + Cloud(sx / 26 + 40, sy / 26) * 0.4 - 0.5) * 0.16 * wear) * on;
                float pale = shek ? 0 : (float)(0.2 * wear) * on, under = (float)(Math.Clamp(hollow * 1.6, 0, 1) * wear) * on;
                float grey = (sheet[0][at] * 0.299f + sheet[1][at] * 0.587f + sheet[2][at] * 0.114f) * 1.02f;
                for (int c = 0; c < 3; c++)
                {
                    float own = sheet[c][at], value = own + (grey - own) * pale;
                    value *= (1 + blotch) * (1 - UnderEye[c] * under) * (1 - InSpot[c] * spots[at] * on) * (1 - InFurrow[c] * dark[at]);
                    sheet[c][at] = Math.Clamp(own + (value - own) * open, 0, 255);
                }
            }
    }

    /// <summary>1 in the middle of an ellipse, 0 from its edge on.</summary>
    private static double Round(double x, double y, double cx, double cy, double rx, double ry) => Math.Max(1 - Math.Sqrt((x - cx) * (x - cx) / (rx * rx) + (y - cy) * (y - cy) / (ry * ry)), 0);

    /// <summary>A number from 0 to 1 that is always the same for the same two.</summary>
    private static double Noise(int x, int y)
    {
        uint h = unchecked((uint)x * 374761393u + (uint)y * 668265263u);
        h = unchecked((h ^ (h >> 13)) * 1274126177u);
        return (h ^ (h >> 16)) / (double)uint.MaxValue;
    }

    /// <summary>Soft clouds, 0 to 1.</summary>
    private static double Cloud(double x, double y)
    {
        int ix = (int)Math.Floor(x), iy = (int)Math.Floor(y);
        double fx = x - ix, fy = y - iy;
        (fx, fy) = (fx * fx * (3 - 2 * fx), fy * fy * (3 - 2 * fy));
        double top = Noise(ix, iy) + (Noise(ix + 1, iy) - Noise(ix, iy)) * fx, low = Noise(ix, iy + 1) + (Noise(ix + 1, iy + 1) - Noise(ix, iy + 1)) * fx;
        return top + (low - top) * fy;
    }
}
