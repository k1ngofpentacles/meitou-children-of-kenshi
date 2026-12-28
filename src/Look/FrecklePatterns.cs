using System.Collections.Concurrent;
using System.Diagnostics;
using System.Globalization;

namespace MeitouChildrenOfKenshi;

/// <summary>One texel of a spot, from the spot's middle, and how much of the freckle colour covers the skin there (0 to 0.5).</summary>
internal readonly record struct SpotTexel(int Dx, int Dy, float Cover);

/// <summary>A painted freckle of the girls' sheet: where its middle is, and its texels.</summary>
internal sealed record FreckleShape(int X, int Y, SpotTexel[] Texels);

/// <summary>A spot of a pattern: its shape, its middle in both head layouts, and the step (1 to 8) it appears with.</summary>
/// <param name="OnBoy">False for a spot that would lie on a boy's brow, eye, lips or nostrils: his layout goes without it.</param>
internal sealed record PatternSpot(FreckleShape Shape, int GirlX, int GirlY, int BoyX, int BoyY, bool OnBoy, int Step);

/// <summary>
/// The freckles (design/faceskin.md 3.4): the library of spots read from the girls' brown-eyed sheet on the player's PC, the eight
/// patterns made from it, and the mask files. A pattern is one ordered list of spots, of which a character shows the first
/// <c>step / 8</c>; a file holds four such nested amounts in its four channels. No art is shipped or changed.
/// <para>
/// How a spot is found, its middle and its order are the prototype's (<c>facelayers.py</c>: <c>Sheet.spots</c>, <c>schedule</c>), number
/// for number. The eight patterns, the mapping to a boy's face and the nested amounts are the design's; the prototype has none of them
/// (it drew a set of spots for each character, placed a boy's with one shift and scale, and faded each in over a year).
/// </para>
/// Pure .NET, no engine types; it runs on workers.
/// </summary>
internal static class FrecklePatterns
{
    internal const int Patterns = 8, Steps = 8, StepsInFile = 4;

    /// <summary>A spot covers <c>min(MostCover, Strength * d)</c>, where d is how much the authored spot darkens the skin under it.</summary>
    internal const double Strength = 1.15, MostCover = 0.5;

    /// <summary>The bridge of the nose the order and the density are measured from, in the girls' layout, and the distance that counts
    /// as far (the prototype's numbers; a step sideways counts 0.6 of one up or down).</summary>
    internal const double BridgeX = 512, BridgeY = 615, FarReach = 230, Sideways = 0.6;

    private const int Size = SheetLayers.Authored;

    // The prototype's rule for a painted freckle: this much darker than the closed sheet, 2 to 90 texels.
    private const double DarkerBy = 9;
    private const int FewestTexels = 2, MostTexels = 90;

    #region The library

    /// <summary>The spots of one girls' sheet, and where in each layout a spot may lie.</summary>
    internal sealed class Library(List<FreckleShape> shapes, bool[] girlFace, bool[] girlFree, bool[] boyFree)
    {
        internal List<FreckleShape> Shapes { get; } = shapes;

        /// <summary>The girls' face without brows, eyes, lips and nostrils: where painted freckles are looked for and new ones placed.</summary>
        internal bool[] GirlFace { get; } = girlFace;

        /// <summary>Outside brows, eyes, lips and nostrils, by layout.</summary>
        internal bool[] Free(bool female) => female ? girlFree : boyFree;

        private readonly ConcurrentDictionary<int, Lazy<PatternSpot[]>> _patterns = new();

        /// <summary>A pattern's spots in their order, made once.</summary>
        internal PatternSpot[] Pattern(int pattern) => _patterns.GetOrAdd(pattern, p => new Lazy<PatternSpot[]>(() => Arrange(this, p))).Value;
    }

    /// <summary>
    /// Reads the library from a girls' sheet (three planes, 0 to 255, 1024 x 1024).
    /// Choice: a sheet of another size is refused, and no freckles are drawn from it. The rule for a spot counts texels (2 to 90) and
    /// the landmarks and files are 1024; the original's sheet is.
    /// </summary>
    internal static Library Read(float[][] sheet, int size)
    {
        if (size != Size) throw new NotSupportedException($"a sheet of {size} pixels; the freckles are read from one of {Size}");

        var girl = new SheetLayers(sheet, size, female: true);
        float[] face = SheetLayers.Ellipse(size, 1, 512, 640, 330, 250, 0.3);
        float[] zone = Zone(girl.Brows, girl.Eyes, girl.Lips, girl.Nostrils);
        var inFace = new bool[size * size];
        var spot = new bool[size * size];
        for (int i = 0; i < spot.Length; i++)
        {
            inFace[i] = face[i] * zone[i] > 0.5;
            spot[i] = inFace[i] && Luma(girl.Closed, i) - Luma(sheet, i) > DarkerBy;
        }

        var shapes = new List<FreckleShape>();
        foreach (List<int> texels in Components(spot, size))
        {
            if (texels.Count is < FewestTexels or > MostTexels) continue;

            // The middle is the prototype's: the mean, cut to a whole texel.
            int cx = (int)texels.Average(i => i % size), cy = (int)texels.Average(i => i / size);
            // Choice: d is the darkening in lightness (luma) against SheetLayers.Skin, and a spot has only its own texels, with no softened
            // rim. The design says "how much the authored spot darkens the skin under it" and names no channel; on the original's sheet
            // this gives 0.12 at the median of the spots' darkest texels and 0.23 at the 95th percentile (the design: 0.12 and 0.24), and
            // 285 spots in 622 blocks (the design: 272 and 604; its picture of the sheet was rounded down to whole numbers first).
            shapes.Add(new FreckleShape(cx, cy, [.. texels.Select(i => new SpotTexel(i % size - cx, i / size - cy, (float)Cover(1 - Luma(sheet, i) / Math.Max(Luma(girl.Skin, i), 1))))]));
        }

        return new Library(shapes, inFace, [.. zone.Select(static z => z > 0.5f)], BoyFree());
    }

    internal static double Cover(double d) => Math.Min(MostCover, Strength * Math.Max(d, 0));

    private static double Luma(float[][] p, int i) => SheetLayers.Luma(p[0][i], p[1][i], p[2][i]);

    /// <summary>1 outside brows, eyes, lips and nostrils, 0 on them (the prototype's zone: each mask counts three times, so its soft
    /// rim is left out too).</summary>
    private static float[] Zone(params float[][] masks)
    {
        var zone = new float[masks[0].Length];
        for (int i = 0; i < zone.Length; i++)
        {
            float z = 1;
            foreach (float[] m in masks) z *= 1 - Math.Min(m[i] * 3, 1);
            zone[i] = z;
        }

        return zone;
    }

    /// <summary>The boys' free skin. The ellipses are those of <see cref="SheetLayers"/> for a boy, which builds them only with a
    /// sheet; the offline checks hold the two against each other.</summary>
    internal static bool[] BoyFree() =>
        [.. Zone(SheetLayers.Both(Size, 1, 420, 482, 92, 28), SheetLayers.Both(Size, 1, 413, 520, 62, 34), SheetLayers.Ellipse(Size, 1, 512, 705, 85, 36, 0.4),
            SheetLayers.Ellipse(Size, 1, 512, 628, 50, 20, 0.5)).Select(static z => z > 0.5f)];

    /// <summary>The connected spots of a mask, corners counted, in the order of their first texel row by row.</summary>
    private static List<List<int>> Components(bool[] mask, int size)
    {
        var seen = new bool[mask.Length];
        var found = new List<List<int>>();
        var open = new Stack<int>();
        for (int first = 0; first < mask.Length; first++)
        {
            if (!mask[first] || seen[first]) continue;

            var texels = new List<int>();
            seen[first] = true;
            open.Push(first);
            while (open.TryPop(out int i))
            {
                texels.Add(i);
                for (int y = Math.Max(i / size - 1, 0); y <= Math.Min(i / size + 1, size - 1); y++)
                    for (int x = Math.Max(i % size - 1, 0); x <= Math.Min(i % size + 1, size - 1); x++)
                    {
                        int j = y * size + x;
                        if (!mask[j] || seen[j]) continue;
                        seen[j] = true;
                        open.Push(j);
                    }
            }

            found.Add(texels);
        }

        return found;
    }

    #endregion

    #region From a girl's face to a boy's

    // Eyes, bridge, mouth ends, cheekbones, read from the meshes (design/faceskin.md 3.4), texels at 1024.
    internal static readonly (double X, double Y)[] GirlMarks = [(419, 584), (604, 580), (511, 606), (451, 735), (575, 732), (364, 658), (660, 652)];
    internal static readonly (double X, double Y)[] BoyMarks = [(416, 521), (615, 523), (515, 554), (419, 703), (613, 704), (344, 596), (686, 597)];

    // The hexagon of the marks in six triangles, each with the bridge or the mouth in it, and its outline.
    private static readonly (int A, int B, int C)[] Triangles = [(0, 1, 2), (0, 2, 5), (1, 6, 2), (5, 2, 3), (2, 6, 4), (2, 4, 3)];
    private static readonly int[] Outline = [0, 1, 6, 4, 3, 5];

    /// <summary>
    /// Where a point of the girls' layout lies in the boys'. Choice: within the hexagon of eyes, cheekbones and mouth each triangle of
    /// landmarks is carried onto the boy's; outside it a point keeps its offset from the nearest point of the outline, scaled by how much
    /// wider the boys' cheekbones and how much higher the way from eyes to mouth are. So every landmark is met and nothing jumps at an
    /// edge. The design asks for "a piecewise mapping between the landmarks" and leaves its form open, also for the spots outside them
    /// (on the original's sheet about two in three).
    /// </summary>
    internal static (double X, double Y) ToBoy(double x, double y)
    {
        foreach ((int a, int b, int c) in Triangles)
            if (Within(a, b, c, x, y) is { } at) return at;

        // Outside: from the nearest point of the outline.
        double best = double.MaxValue, nx = 0, ny = 0, bx = 0, by = 0;
        for (int i = 0; i < Outline.Length; i++)
        {
            int a = Outline[i], b = Outline[(i + 1) % Outline.Length];
            double ex = GirlMarks[b].X - GirlMarks[a].X, ey = GirlMarks[b].Y - GirlMarks[a].Y;
            double t = Math.Clamp(((x - GirlMarks[a].X) * ex + (y - GirlMarks[a].Y) * ey) / (ex * ex + ey * ey), 0, 1);
            double px = GirlMarks[a].X + t * ex, py = GirlMarks[a].Y + t * ey, d = (x - px) * (x - px) + (y - py) * (y - py);
            if (d >= best) continue;
            (best, nx, ny) = (d, px, py);
            (bx, by) = (BoyMarks[a].X + t * (BoyMarks[b].X - BoyMarks[a].X), BoyMarks[a].Y + t * (BoyMarks[b].Y - BoyMarks[a].Y));
        }

        double wide = (BoyMarks[6].X - BoyMarks[5].X) / (GirlMarks[6].X - GirlMarks[5].X);
        double high = (BoyMarks[3].Y + BoyMarks[4].Y - BoyMarks[0].Y - BoyMarks[1].Y) / (GirlMarks[3].Y + GirlMarks[4].Y - GirlMarks[0].Y - GirlMarks[1].Y);
        return (bx + (x - nx) * wide, by + (y - ny) * high);
    }

    private static (double X, double Y)? Within(int a, int b, int c, double x, double y)
    {
        ((double ax, double ay), (double bx, double by), (double cx, double cy)) = (GirlMarks[a], GirlMarks[b], GirlMarks[c]);
        double whole = (bx - ax) * (cy - ay) - (cx - ax) * (by - ay);
        double u = ((x - ax) * (cy - ay) - (cx - ax) * (y - ay)) / whole, v = ((bx - ax) * (y - ay) - (x - ax) * (by - ay)) / whole, w = 1 - u - v;
        const double edge = -1e-9;
        if (u < edge || v < edge || w < edge) return null;
        return (w * BoyMarks[a].X + u * BoyMarks[b].X + v * BoyMarks[c].X, w * BoyMarks[a].Y + u * BoyMarks[b].Y + v * BoyMarks[c].Y);
    }

    #endregion

    #region The patterns

    /// <summary>How far a point of the girls' layout is from the bridge, 0 to 1 (the prototype's rule).</summary>
    internal static double Far(double x, double y)
    {
        double dx = (x - BridgeX) * Sideways, dy = y - BridgeY;
        return Math.Min(Math.Sqrt(dx * dx + dy * dy) / FarReach, 1);
    }

    /// <summary>How many of a pattern's spots a character shows at a step.</summary>
    internal static int Shown(int spots, int step) => (2 * spots * step + Steps) / (2 * Steps);

    /// <summary>The step the k-th spot of a pattern's order appears with.</summary>
    internal static int StepOf(int k, int spots)
    {
        int step = 1;
        while (k >= Shown(spots, step)) step++;
        return step;
    }

    private enum Roll
    {
        Order,
        Count,
        Deck,
        X,
        Y,
        Keep,
    }

    /// <summary>
    /// A number in [0, 1) from the pattern and what it is for. The seed is the pattern's number and no character's (3.4), so this is not
    /// a draw of <see cref="Dice"/>. The hash is written out here and not the engine's: a file is known by its name, and one made
    /// after an engine update has to hold the same pattern as one made before it.
    /// </summary>
    private static double U(int pattern, Roll roll, int index, int n = 0)
    {
        unchecked
        {
            ulong h = 0;
            foreach (int part in (ReadOnlySpan<int>)[pattern, (int)roll, index, n])
            {
                h = (h ^ (uint)part) + 0x9E3779B97F4A7C15UL;
                h = (h ^ (h >> 30)) * 0xBF58476D1CE4E5B9UL;
                h = (h ^ (h >> 27)) * 0x94D049BB133111EBUL;
                h ^= h >> 31;
            }

            return (h >> 11) * (1.0 / (1UL << 53));
        }
    }

    private readonly record struct Drawn(FreckleShape Shape, int X, int Y, double Key);

    /// <summary>
    /// The spots of a pattern in their order. Pattern 0 has the authored spots where they are painted; the others place the same shapes
    /// anew. The order is <c>0.6 * u + 0.4 * distance from the bridge</c>: nearer spots tend to come first.
    /// </summary>
    private static PatternSpot[] Arrange(Library library, int pattern)
    {
        var board = new Board(library);
        List<Drawn> drawn = pattern == 0
            ? [.. library.Shapes.Select((s, i) => new Drawn(s, s.X, s.Y, Key(0, i, s.X, s.Y)))]
            : Scatter(library, board, pattern);

        // OrderBy keeps equal keys as they were, so a pattern is the same on every PC.
        Drawn[] order = [.. drawn.OrderBy(static d => d.Key)];
        var spots = new List<PatternSpot>(order.Length);
        for (int k = 0; k < order.Length; k++)
        {
            Drawn d = order[k];
            int step = StepOf(k, order.Length);
            if (pattern == 0)
            {
                (int bx, int by) = BoyTexel(d.X, d.Y);
                spots.Add(new PatternSpot(d.Shape, d.X, d.Y, bx, by, library.Free(false)[by * Size + bx], step));
            }
            else if (board.Settle(d.Shape, d.X, d.Y, step) is var (x, y))
            {
                (int bx, int by) = BoyTexel(x, y);
                spots.Add(new PatternSpot(d.Shape, x, y, bx, by, true, step));
            }
        }

        return [.. spots];
    }

    private static double Key(int pattern, int index, int x, int y) => 0.6 * U(pattern, Roll.Order, index) + 0.4 * Far(x, y);

    private static (int X, int Y) BoyTexel(int x, int y)
    {
        (double bx, double by) = ToBoy(x, y);
        return (Math.Clamp((int)Math.Round(bx), 0, Size - 1), Math.Clamp((int)Math.Round(by), 0, Size - 1));
    }

    /// <summary>
    /// Choice: a place is kept with the chance <c>(1 - far) ^ 1.5</c>, <c>far</c> being the distance of the order's rule with the way up
    /// to the brow counted one and a half times. The design says "denser near the nose bridge and falling off over nose and cheeks" and
    /// gives no curve. Of twelve tried on the original's sheet this one lies nearest the authored spots (their distances at 10, 25, 50,
    /// 75 and 90%: 24, 52, 100, 147, 172 texels, and 9% above the brows' lower rim; this: 28, 61, 100, 134, 159, and 7%).
    /// </summary>
    internal static double Density(double x, double y) => Math.Pow(1 - Far(x, y < BridgeY ? BridgeY + (y - BridgeY) * 1.5 : y), 1.5);

    /// <summary>The shapes of the library dealt anew: a number between 0.8 and 1.2 of the authored one, every shape used once before one
    /// is used again, each at a place that is free skin in both layouts and touches no other spot.</summary>
    private static List<Drawn> Scatter(Library library, Board board, int pattern)
    {
        int authored = library.Shapes.Count, count = (int)Math.Round(authored * (0.8 + 0.4 * U(pattern, Roll.Count, 0)));
        int[] deck = [.. Enumerable.Range(0, authored).OrderBy(i => U(pattern, Roll.Deck, i))];
        var drawn = new List<Drawn>(count);
        for (int i = 0; i < count; i++)
        {
            FreckleShape shape = library.Shapes[deck[i % authored]];
            // A face has far more room than spots; the bound only keeps a strange sheet from holding a worker for good.
            for (int attempt = 0; attempt < 2000; attempt++)
            {
                int x = 512 + (int)Math.Round((2 * U(pattern, Roll.X, i, attempt) - 1) * 330), y = 640 + (int)Math.Round((2 * U(pattern, Roll.Y, i, attempt) - 1) * 250);
                if (U(pattern, Roll.Keep, i, attempt) >= Density(x, y) || !board.Fits(shape, x, y)) continue;

                board.Take(shape, x, y, true);
                drawn.Add(new Drawn(shape, x, y, Key(pattern, i, x, y)));
                break;
            }
        }

        return drawn;
    }

    /// <summary>What is taken on the two faces while a pattern is laid out: the texels, and the step each block of 4 x 4 belongs to.</summary>
    private sealed class Board(Library library)
    {
        private const int Blocks = Size / 4;

        private readonly bool[][] _taken = [new bool[Size * Size], new bool[Size * Size]];
        private readonly byte[][] _steps = [new byte[Blocks * Blocks], new byte[Blocks * Blocks]];

        /// <summary>Whether the whole shape is on free skin and a texel away from every other spot, on the girl's and on the boy's face.</summary>
        public bool Fits(FreckleShape shape, int x, int y)
        {
            (int bx, int by) = BoyTexel(x, y);
            return Clear(0, library.GirlFace, shape, x, y) && Clear(1, library.Free(false), shape, bx, by);
        }

        private bool Clear(int face, bool[] skin, FreckleShape shape, int x, int y)
        {
            foreach (SpotTexel t in shape.Texels)
            {
                int tx = x + t.Dx, ty = y + t.Dy;
                if (tx < 1 || ty < 1 || tx > Size - 2 || ty > Size - 2 || !skin[ty * Size + tx]) return false;
                for (int j = ty - 1; j <= ty + 1; j++)
                    for (int i = tx - 1; i <= tx + 1; i++)
                        if (_taken[face][j * Size + i]) return false;
            }

            return true;
        }

        public void Take(FreckleShape shape, int x, int y, bool taken)
        {
            (int bx, int by) = BoyTexel(x, y);
            foreach (SpotTexel t in shape.Texels)
            {
                _taken[0][(y + t.Dy) * Size + x + t.Dx] = taken;
                _taken[1][(by + t.Dy) * Size + bx + t.Dx] = taken;
            }
        }

        /// <summary>
        /// The spot's final place, for spots asked in their order: its own, or the nearest at which no block of 4 x 4 holds a spot of
        /// another step, on either face (3.4: DXT5 keeps one line of colours for a block). Null when there is none within 24 texels.
        /// Choice: a spot moved so keeps the step it was drawn with, and one that finds no place is left out.
        /// </summary>
        public (int X, int Y)? Settle(FreckleShape shape, int x, int y, int step)
        {
            Take(shape, x, y, false);
            for (int r = 0; r <= 24; r++)
                for (int j = -r; j <= r; j++)
                    for (int i = -r; i <= r; i += Math.Abs(j) == r || r == 0 ? 1 : 2 * r)
                    {
                        if (!Fits(shape, x + i, y + j) || !Mark(shape, x + i, y + j, step, write: false)) continue;

                        Mark(shape, x + i, y + j, step, write: true);
                        Take(shape, x + i, y + j, true);
                        return (x + i, y + j);
                    }

            return null;
        }

        private bool Mark(FreckleShape shape, int x, int y, int step, bool write)
        {
            (int bx, int by) = BoyTexel(x, y);
            foreach (SpotTexel t in shape.Texels)
                for (int face = 0; face < 2; face++)
                {
                    ref byte at = ref _steps[face][((face == 0 ? y : by) + t.Dy) / 4 * Blocks + ((face == 0 ? x : bx) + t.Dx) / 4];
                    if (write) at = (byte)step;
                    else if (at != 0 && at != step) return false;
                }

            return true;
        }
    }

    #endregion

    #region The files

    /// <summary>
    /// The four planes of one file, 0 to 255: channel c of half h is the amount of step <c>4h + c + 1</c>, every spot up to that step. A
    /// spot has the same value in every channel it is in and 0 in the others.
    /// </summary>
    internal static float[][] Paint(PatternSpot[] spots, bool female, int half)
    {
        float[][] planes = [new float[Size * Size], new float[Size * Size], new float[Size * Size], new float[Size * Size]];
        foreach (PatternSpot s in spots)
        {
            if (!female && !s.OnBoy) continue;

            (int x, int y) = female ? (s.GirlX, s.GirlY) : (s.BoyX, s.BoyY);
            for (int c = Math.Max(s.Step - half * StepsInFile - 1, 0); c < StepsInFile; c++)
                foreach (SpotTexel t in s.Shape.Texels)
                {
                    int tx = x + t.Dx, ty = y + t.Dy;
                    if (tx < 0 || ty < 0 || tx >= Size || ty >= Size) continue;
                    ref float at = ref planes[c][ty * Size + tx];
                    at = Math.Max(at, t.Cover * 255);
                }
        }

        return planes;
    }

    /// <summary>
    /// How much of the skin a beard's sheet covers (design/faceskin.md 3.8), 0 to 255: one of its channels, in every level of a full
    /// chain, as the engine would sample it.
    /// Choice: a sheet of another size than the freckles' files is refused, and that beard stays without freckles, as a girls' sheet of
    /// another size gives none (<see cref="Read"/>). Kenshi's three are DXT5 of 1024 x 1024 with a full chain.
    /// </summary>
    internal static float[][] Coverage(byte[] sheet, int channel)
    {
        (int width, int height, _) = Dxt5.Header(sheet);
        if (width != Size || height != Size) throw new NotSupportedException($"a beard's sheet of {width} x {height}; the freckles' files are {Size} x {Size}");

        List<Dxt5.Level> levels = Dxt5.Levels(sheet);
        if (levels.Count == 0) throw new InvalidDataException("the beard's sheet is not whole");

        var cover = new float[(int)Math.Log2(Size) + 1][];
        float[] r = new float[16], g = new float[16], b = new float[16], a = new float[16];
        float[] picked = channel switch { 1 => g, 2 => b, 3 => a, _ => r };
        for (int l = 0; l < cover.Length; l++)
        {
            // A sheet without small levels: each is the mean of the one above it.
            if (l >= levels.Count)
            {
                cover[l] = Halved(cover[l - 1], Size >> (l - 1));
                continue;
            }

            Dxt5.Level level = levels[l];
            float[] plane = cover[l] = new float[level.Width * level.Height];
            for (int by = 0; by < level.BlocksHigh; by++)
                for (int bx = 0; bx < level.BlocksWide; bx++)
                {
                    Dxt5.DecodeBlock(sheet, level.Block(bx, by), r, g, b, a);
                    for (int k = 0; k < 16; k++)
                    {
                        int x = bx * 4 + k % 4, y = by * 4 + k / 4;
                        if (x < level.Width && y < level.Height) plane[y * level.Width + x] = picked[k];
                    }
                }
        }

        return cover;
    }

    /// <summary>A DXT5 file with its full chain from four square planes. Each level is the mean of the one above it, before any
    /// rounding to blocks. With a beard's coverage by level, each of the four channels is, texel by texel, the larger of the beard's
    /// coverage and its own amount (3.8).</summary>
    internal static byte[] Encode(float[][] planes, int size, float[][]? beard = null)
    {
        int levels = (int)Math.Log2(size) + 1;
        var file = new byte[Dxt5.FileLength(size, size, levels)];
        Header(file, size, levels);
        foreach (Dxt5.Level level in Dxt5.Levels(file))
        {
            if (level.Index > 0) planes = [.. planes.Select(p => Halved(p, level.Width * 2))];
            float[][] from = planes;
            // Choice: the larger of the two is taken anew in each level, from the beard's own level and the freckles' mean, and not by
            // halving the level above: so at every distance the beard is shaded as its own sheet has it.
            float[]? under = beard?[level.Index];
            Parallel.For(0, level.BlocksHigh, by =>
            {
                Span<float> r = stackalloc float[16], g = stackalloc float[16], b = stackalloc float[16], a = stackalloc float[16];
                for (int bx = 0; bx < level.BlocksWide; bx++)
                {
                    bool empty = true;
                    for (int k = 0; k < 16; k++)
                    {
                        // A level narrower than a block repeats its last texel.
                        int i = Math.Min(by * 4 + k / 4, level.Height - 1) * level.Width + Math.Min(bx * 4 + k % 4, level.Width - 1);
                        float u = under is null ? 0 : under[i];
                        (r[k], g[k], b[k], a[k]) = (Math.Max(from[0][i], u), Math.Max(from[1][i], u), Math.Max(from[2][i], u), Math.Max(from[3][i], u));
                        empty &= r[k] == 0 && g[k] == 0 && b[k] == 0 && a[k] == 0;
                    }

                    // A block of zeros is what the file already holds; nearly every block of a mask is one.
                    if (empty) continue;

                    Dxt5.EncodeAlpha(file, level.Block(bx, by), a);
                    Dxt5.EncodeColour(file, level.Block(bx, by) + 8, r, g, b);
                }
            });
        }

        return file;
    }

    private static float[] Halved(float[] p, int size)
    {
        int half = size / 2;
        var small = new float[half * half];
        for (int y = 0; y < half; y++)
            for (int x = 0; x < half; x++)
            {
                int i = 2 * y * size + 2 * x;
                small[y * half + x] = (p[i] + p[i + 1] + p[i + size] + p[i + size + 1]) / 4;
            }

        return small;
    }

    private static void Header(byte[] file, int size, int levels)
    {
        void Put(int at, uint value) => BitConverter.TryWriteBytes(file.AsSpan(at), value);
        "DDS "u8.CopyTo(file);
        Put(4, 124);
        Put(8, 0x000A1007); // caps, height, width, pixel format, mip count, linear size
        Put(12, (uint)size);
        Put(16, (uint)size);
        Put(20, (uint)(size / 4 * (size / 4) * Dxt5.BlockBytes));
        Put(28, (uint)levels);
        Put(76, 32);
        Put(80, 4); // the format is a FourCC
        "DXT5"u8.CopyTo(file.AsSpan(84));
        Put(108, 0x00401008); // complex, texture, mipmap
    }

    // The library is read once for a source file; its patterns are kept with it. By the source's identity as the file names have it.
    private static readonly ConcurrentDictionary<string, Lazy<Library>> Libraries = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// The maker of a mask (<see cref="FaceSkin.Maker"/>), on a worker: the file of <paramref name="file"/>'s pattern, layout and half, with
    /// the beard's shading in it when the file names a beard's sheet, in place, whole. The bytes go to another name first and are moved,
    /// so no file of the target's name is ever half written.
    /// </summary>
    internal static bool Make(SkinFile file)
    {
        string name = Path.GetFileName(file.Target), part = file.Target + ".part";
        long start = Stopwatch.GetTimestamp();
        try
        {
            Library library = Libraries.GetOrAdd(FaceSkin.Identity(file.Source) ?? file.Source, _ => new Lazy<Library>(() => ReadFile(file.Source))).Value;
            Directory.CreateDirectory(Path.GetDirectoryName(file.Target)!);
            float[][]? beard = file.Beard is null ? null : Coverage(File.ReadAllBytes(file.Beard), file.BeardChannel);
            File.WriteAllBytes(part, Encode(Paint(library.Pattern(file.Skin.Pattern), file.Line.Female, file.Half), Size, beard));
            File.Move(part, file.Target, overwrite: true);
            FaceSkin.Say(string.Create(CultureInfo.InvariantCulture, $"[cok] skin: made {name} in {Stopwatch.GetElapsedTime(start).TotalMilliseconds:0} ms"));
            return true;
        }
        catch (Exception e)
        {
            FaceSkin.Say($"[cok] skin: {name} not made ({e.GetType().Name}: {e.Message.ReplaceLineEndings(" ")})");
            try
            {
                File.Delete(part);
            }
            catch (Exception left) when (left is IOException or UnauthorizedAccessException)
            {
                // A leftover under this name is read by nobody, and the next attempt writes over it.
            }

            return false;
        }
    }

    private static Library ReadFile(string source)
    {
        byte[] bytes = File.ReadAllBytes(source);
        (int width, int height, _) = Dxt5.Header(bytes);
        if (width != height) throw new NotSupportedException($"a sheet of {width} x {height}");

        float[][] pixels = Dxt5.DecodeRegion(bytes, 0, 0, width, height);
        float[][] planes = [new float[pixels.Length], new float[pixels.Length], new float[pixels.Length]];
        for (int i = 0; i < pixels.Length; i++)
            for (int c = 0; c < 3; c++) planes[c][i] = pixels[i][c];
        return Read(planes, width);
    }

    #endregion
}
