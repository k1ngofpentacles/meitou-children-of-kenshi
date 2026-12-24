namespace MeitouChildrenOfKenshi;

/// <summary>
/// A head sheet split into the skin and what is painted on it (design/faceskin.md 3.2, "How a variant is made"): the port of
/// the prototype <c>facelayers.py</c> with the helpers of <c>facepaint.py</c>, number for number. The skin under the paint is
/// the sheet with everything darker than its surroundings blurred away; a layer is how much the sheet darkens that skin inside
/// its mask; <see cref="Compose"/> puts each layer back at a stage's strength. Freckles and the eyeliner are taken out by a
/// closing of the sheet (thin dark marks go, broad shading stays).
/// <para>
/// A picture here is three planes of red, green and blue, 0 to 255, each <c>Size * Size</c> values row by row (the caller
/// decodes the file's top level into them). Nothing here reads or writes a file, and nothing is kept but numbers: the
/// masks are ellipses in the sheet's pixels, one set per sex, mirrored about the middle, and hold for every sheet of a sex,
/// because all use one mesh. Not here: the freckle library and its patterns (unit 7), the file with its mip levels (unit 6).
/// </para>
/// </summary>
internal sealed class SheetLayers
{
    /// <summary>The prototype takes at most this share of a boy's beard shading away, so a strength of 0 leaves 15% of it
    /// (design/faceskin.md 3.2: "the port keeps that factor until skin-layers says otherwise").</summary>
    internal const double BeardReach = 0.85;

    /// <summary>The size the prototype's numbers are written for.</summary>
    internal const int Authored = 1024;

    internal int Size { get; }

    internal bool Female { get; }

    /// <summary>The sheet as it was given.</summary>
    internal float[][] Sheet { get; }

    /// <summary>The skin without what is painted darker on it.</summary>
    internal float[][] Skin { get; }

    /// <summary>The sheet against the skin under it: 1 is bare skin, lower is paint.</summary>
    internal float[][] Paint { get; }

    /// <summary>The sheet without thin dark marks.</summary>
    internal float[][] Closed { get; }

    internal float[] Brows { get; }

    internal float[] Eyes { get; }

    internal float[] Lips { get; }

    internal float[] Nostrils { get; }

    /// <summary>A girl's: the outer corners of the eyes, where the painted flicks are. Null for a boy.</summary>
    internal float[]? Flicks { get; }

    /// <summary>A boy's three areas of beard shading: the upper lip, the chin, and cheeks and jaw. Null for a girl.</summary>
    internal float[]? UpperLip { get; }

    internal float[]? Chin { get; }

    internal float[]? Jaw { get; }

    /// <summary>
    /// Choice: a sheet of another size than 1024 is taken, with every length of the prototype times <c>size / 1024</c> (the
    /// ellipses, the radii of the blurs and of the closing, never below one pixel). The prototype knows 1024 only, and the
    /// design leaves to unit 6 how the smaller levels of a file are made; a 1024 sheet meets the prototype's numbers exactly.
    /// </summary>
    internal SheetLayers(float[][] sheet, int size, bool female)
    {
        if (sheet.Length != 3 || sheet.Any(p => p.Length != size * size)) throw new ArgumentException("three planes of size x size are expected", nameof(sheet));

        Size = size;
        Female = female;
        Sheet = sheet;
        double k = size / (double)Authored;
        int Radius(int r) => Math.Max(1, (int)Math.Round(r * k));

        if (female)
        {
            Skin = SkinOf(sheet, size, Radius(14), 4, Radius(3));
            Brows = Both(size, k, 428, 547, 70, 24);
            Eyes = Both(size, k, 420, 583, 60, 40);
            Lips = Ellipse(size, k, 512, 728, 80, 30, 0.4);
            Nostrils = Ellipse(size, k, 512, 665, 45, 16, 0.5);
            Flicks = Both(size, k, 384, 576, 24, 22, 0.5);
        }
        else
        {
            Skin = SkinOf(sheet, size, Radius(18), 5, Radius(3));
            Brows = Both(size, k, 420, 482, 92, 28);
            Eyes = Both(size, k, 413, 520, 62, 34);
            Lips = Ellipse(size, k, 512, 705, 85, 36, 0.4);
            Nostrils = Ellipse(size, k, 512, 628, 50, 20, 0.5);

            // The beard's areas leave the lips and nostrils out, and each leaves out the one before it.
            float[] lip = Ellipse(size, k, 512, 662, 95, 24, 0.5), chin = Ellipse(size, k, 512, 775, 115, 60, 0.5);
            float[] low = Ellipse(size, k, 512, 800, 330, 150, 0.5), sides = Both(size, k, 250, 690, 120, 170, 0.5);
            var jaw = new float[size * size];
            for (int i = 0; i < lip.Length; i++)
            {
                float keep = (1 - Lips[i]) * (1 - Nostrils[i]);
                lip[i] *= keep;
                chin[i] = chin[i] * keep * (1 - lip[i]);
                jaw[i] = Math.Max(low[i], sides[i]) * keep * (1 - Math.Clamp(lip[i] + chin[i], 0, 1));
            }

            UpperLip = lip;
            Chin = chin;
            Jaw = jaw;
        }

        Paint = new float[3][];
        Closed = new float[3][];
        for (int c = 0; c < 3; c++)
        {
            float[] t = sheet[c], b = Skin[c];
            var a = new float[t.Length];
            for (int i = 0; i < a.Length; i++) a[i] = Math.Clamp(t[i] / Math.Max(b[i], 1), 0, 1);
            Paint[c] = a;
            Closed[c] = Closing(t, size, Radius(4));
        }
    }

    /// <summary>
    /// The sheet with its paint at a stage's strengths (the prototype's <c>compose</c>, with the stage's values where it reads
    /// its curves at an age). <paramref name="beard"/> counts for a boy only. A girl's painted freckles are taken out, unless
    /// <paramref name="keepFreckles"/>: every variant of the stages 0 to 6 is without them, and only the authored stage of a
    /// grown woman without a skin state keeps them (3.2, V114). The disc of the eye is not touched here.
    /// </summary>
    internal float[][] Compose(BrowStage brow, BeardStage beard, bool keepFreckles = false)
    {
        int n = Size * Size;
        double k = Size / (double)Authored;
        var result = new float[3][];
        for (int c = 0; c < 3; c++)
        {
            float[] t = Sheet[c], b = Skin[c], closed = Closed[c];

            // Brows: slightly finer (the strokes eaten a little from their edges) and lighter.
            float[] thin = GreyDilate(Paint[c], Size, brow.Thinning * k);
            var o = new float[n];
            for (int i = 0; i < n; i++)
            {
                double v = t[i];
                if (Female && !keepFreckles)
                {
                    // Everywhere but brows, eyes, lips and nostrils: the sheet without its thin dark marks.
                    double zone = (1 - Math.Min(Brows[i] * 3, 1)) * (1 - Math.Min(Eyes[i] * 3, 1)) * (1 - Math.Min(Lips[i] * 3, 1)) * (1 - Math.Min(Nostrils[i] * 3, 1));
                    v = v * (1 - zone) + closed[i] * zone;
                }

                double m = Brows[i];
                v = v * (1 - m) + b[i] * (1 - brow.Darkness * (1 - thin[i])) * m;

                if (Female)
                {
                    // Eyeliner: the flicks off and the rest of the line at its share, by the closing.
                    double gone = Math.Max(Flicks![i] * (1 - brow.Flicks), Eyes[i] * (1 - brow.Line));
                    v = v * (1 - gone) + closed[i] * gone;
                }
                else
                {
                    // Beard shading, area by area: the skin shows through where the shading is not there yet.
                    m = UpperLip![i] * (1 - beard.Lip) * BeardReach;
                    v = v * (1 - m) + b[i] * m;
                    m = Chin![i] * (1 - beard.Chin) * BeardReach;
                    v = v * (1 - m) + b[i] * m;
                    m = Jaw![i] * (1 - beard.Jaw) * BeardReach;
                    v = v * (1 - m) + b[i] * m;
                }

                o[i] = (float)Math.Clamp(v, 0, 255);
            }

            result[c] = o;
        }

        return result;
    }

    // ---- the helpers of facepaint.py ---------------------------------------------------------------------------------------

    /// <summary>The lightness the prototype measures paint by.</summary>
    internal static double Luma(double r, double g, double b) => r * 0.299 + g * 0.587 + b * 0.114;

    /// <summary>A box blur of a radius, the edges held: each value is the mean of the 2r + 1 around it in a row, then in a column.</summary>
    internal static float[] Box(float[] plane, int size, int r)
    {
        var across = new float[plane.Length];
        var down = new float[plane.Length];
        Pass(plane, across, size, r, rows: true);
        Pass(across, down, size, r, rows: false);
        return down;

        static void Pass(float[] from, float[] to, int size, int r, bool rows)
        {
            int step = rows ? 1 : size, line = rows ? size : 1;
            double width = 2 * r + 1;
            for (int l = 0; l < size; l++)
            {
                int start = l * line;
                double sum = 0;
                for (int d = -r; d <= r; d++) sum += from[start + Math.Clamp(d, 0, size - 1) * step];
                for (int i = 0; i < size; i++)
                {
                    to[start + i * step] = (float)(sum / width);
                    sum += from[start + Math.Min(i + r + 1, size - 1) * step] - from[start + Math.Max(i - r, 0) * step];
                }
            }
        }
    }

    /// <summary>Three boxes: close to a Gaussian.</summary>
    internal static float[] Blur(float[] plane, int size, int r) => Box(Box(Box(plane, size, r), size, r), size, r);

    /// <summary>The skin without what is painted darker on it: a pixel darker than its surroundings is replaced by them, a few
    /// times over, and the result smoothed.</summary>
    internal static float[][] SkinOf(float[][] sheet, int size, int r, int passes, int last, double dark = 6.0)
    {
        float[][] s = [.. sheet.Select(static p => (float[])p.Clone())];
        for (int pass = 0; pass < passes; pass++)
        {
            float[][] b = [.. s.Select(p => Blur(p, size, r))];
            for (int i = 0; i < size * size; i++)
            {
                double d = Math.Clamp((Luma(b[0][i], b[1][i], b[2][i]) - Luma(s[0][i], s[1][i], s[2][i])) / dark, 0, 1);
                for (int c = 0; c < 3; c++) s[c][i] = (float)(s[c][i] * (1 - d) + b[c][i] * d);
            }
        }

        return [.. s.Select(p => Blur(p, size, last))];
    }

    /// <summary>An ellipse in the pixels of a 1024 sheet, 1 inside and falling to 0 over the outer <paramref name="feather"/> of its radius.</summary>
    internal static float[] Ellipse(int size, double k, double cx, double cy, double rx, double ry, double feather)
    {
        var mask = new float[size * size];
        for (int y = 0; y < size; y++)
        {
            double dy = (y - cy * k) / (ry * k);
            for (int x = 0; x < size; x++)
            {
                double dx = (x - cx * k) / (rx * k);
                mask[y * size + x] = (float)Math.Clamp((1 - Math.Sqrt(dx * dx + dy * dy)) / feather, 0, 1);
            }
        }

        return mask;
    }

    /// <summary>An ellipse and its mirror image about the middle of the sheet.</summary>
    internal static float[] Both(int size, double k, double cx, double cy, double rx, double ry, double feather = 0.35)
    {
        float[] one = Ellipse(size, k, cx, cy, rx, ry, feather), other = Ellipse(size, k, Authored - cx, cy, rx, ry, feather);
        for (int i = 0; i < one.Length; i++) one[i] = Math.Max(one[i], other[i]);
        return one;
    }

    /// <summary>The largest (or smallest) value within <paramref name="r"/> in a row, then in a column.</summary>
    private static float[] Extreme(float[] plane, int size, int r, bool largest)
    {
        if (r <= 0) return plane;

        var across = new float[plane.Length];
        var down = new float[plane.Length];
        Pass(plane, across, rows: true);
        Pass(across, down, rows: false);
        return down;

        void Pass(float[] from, float[] to, bool rows)
        {
            int step = rows ? 1 : size, line = rows ? size : 1;
            for (int l = 0; l < size; l++)
            {
                int start = l * line;
                for (int i = 0; i < size; i++)
                {
                    int lo = Math.Max(i - r, 0), hi = Math.Min(i + r, size - 1);
                    float best = from[start + lo * step];
                    for (int j = lo + 1; j <= hi; j++)
                    {
                        float v = from[start + j * step];
                        if (largest ? v > best : v < best) best = v;
                    }

                    to[start + i * step] = best;
                }
            }
        }
    }

    /// <summary>Thin dark features (lines up to about 2r wide) removed, large dark areas kept: a max filter, then a min filter.</summary>
    internal static float[] Closing(float[] plane, int size, int r) => Extreme(Extreme(plane, size, r, largest: true), size, r, largest: false);

    /// <summary>A max filter of a radius that need not be whole (a blend of the two whole radii). On the paint it eats dark
    /// strokes from their edges.</summary>
    internal static float[] GreyDilate(float[] plane, int size, double r)
    {
        int whole = (int)Math.Floor(r);
        double part = r - whole;
        float[] lo = Extreme(plane, size, whole, largest: true);
        if (part < 1e-6) return lo;

        float[] hi = Extreme(plane, size, whole + 1, largest: true);
        var mixed = new float[plane.Length];
        for (int i = 0; i < mixed.Length; i++) mixed[i] = (float)(lo[i] * (1 - part) + hi[i] * part);
        return mixed;
    }
}

/// <summary>What was measured of the eye painted on one head sheet (<c>research/eyes/scripts/q.txt</c>), in the pixels of a
/// 1024 sheet: the centre and the diameter of the iris, the diameter of the pupil, and the mean colour of the iris ring
/// (between pupil and rim, the highlight left out).</summary>
internal readonly record struct EyeMeasure(double X, double Y, double Iris, double Pupil, double Red, double Green, double Blue)
{
    /// <summary>"Lightness" is the mean's largest channel (design/faceskin.md 3.2).</summary>
    internal double Lightness => Math.Max(Red, Math.Max(Green, Blue));
}

/// <summary>
/// The painted eyeball of a head sheet (design/faceskin.md 3.2, "The eye that grows up"; V38, V41, V42): the grown eye of an
/// eye line, a new one recoloured from its donor, and the mix of the child's disc with it by a stage's share. The port of the
/// sitting's prototype <c>research/eyes/prototype/strips.py</c>, number for number. It works on the level-0 picture; the
/// prototype's known faults (a faint ring at the disc's edge, a bright arc at the top of some irises) are in it as they are in
/// the prototype, to be tuned on strips and judged by a sitting (design/faceskin.md 8).
/// </summary>
internal static class EyeDisc
{
    /// <summary>The mix has full weight up to this radius of the disc and none from <see cref="NoneFrom"/>, so the outermost
    /// rim stays the child sheet's (V38).</summary>
    internal const double FullTo = 47, NoneFrom = 55;

    /// <summary>The disc's radius: nothing outside it is read or changed.</summary>
    internal const double Radius = 56;

    /// <summary>A new eye's ring has the child's mean colour a tenth less saturated (V41).</summary>
    internal const double Saturation = 0.9;

    /// <summary>The centre of the disc on a sheet of a sex: all sheets of a sex use one mesh.</summary>
    internal static (double X, double Y) Centre(bool female) => female ? (168.8, 856.2) : (113.4, 760.7);

    private static readonly Dictionary<string, EyeMeasure> Measured = new(StringComparer.OrdinalIgnoreCase)
    {
        ["human_female_head_diffuse_HI.dds"] = new(167.8, 856.2, 48, 19, 39, 24, 13),
        ["human_female_head_variant2_diffuse_HI.dds"] = new(166.8, 858.2, 47, 15, 19, 16, 8),
        ["human_female_head_variant3_diffuse_HI.dds"] = new(167.8, 858.2, 46, 7, 81, 65, 31),
        ["human_female_head_variant5_diffuse_HI.dds"] = new(167.8, 858.2, 48, 18, 48, 56, 50),
        ["human_female_head_variant6_diffuse_HI.dds"] = new(165.8, 855.2, 42, 17, 50, 25, 15),
        ["human_male_head_diffuse_HI.dds"] = new(113.4, 758.7, 51, 26, 81, 64, 64),
        ["human_male_head_variant2_diffuse_HI.dds"] = new(114.4, 757.7, 53, 20, 52, 44, 44),
        ["human_male_head_variant3_diffuse_HI.dds"] = new(113.4, 757.7, 50, 10, 70, 56, 25),
        ["human_male_head_variant5_diffuse_HI.dds"] = new(114.4, 757.7, 51, 11, 46, 23, 23),
        ["human_male_head_variant6_diffuse_HI.dds"] = new(113.4, 756.7, 46, 17, 58, 41, 34),
        ["headFemaleChildDiffuse.dds"] = new(166.8, 857.2, 48, 16, 58, 39, 28),
        ["headFemaleChildDiffuse_eyes_blue.dds"] = new(165.8, 859.2, 50, 13, 55, 77, 82),
        ["headFemaleChildDiffuse_eyes_green.dds"] = new(165.8, 858.2, 49, 15, 49, 72, 45),
        ["headFemaleChildDiffuse_eyes_grey.dds"] = new(165.8, 858.2, 49, 16, 45, 41, 39),
        ["headFemaleChildDiffuse_eyes_hazel.dds"] = new(167.8, 860.2, 50, 16, 88, 71, 52),
        ["headFemaleChildDiffuse_eyes_lbrown.dds"] = new(165.8, 859.2, 50, 14, 89, 56, 27),
        ["headFemaleChildDiffuse_eyes_lgreen.dds"] = new(164.8, 859.2, 50, 13, 76, 80, 55),
        ["headFemaleChildDiffuse_eyes_yellow.dds"] = new(165.8, 859.2, 50, 14, 116, 76, 25),
        ["headFemaleChildDiffuse_eyes_gold.dds"] = new(166.8, 860.2, 50, 6, 115, 85, 42),
        ["headFemaleChildDiffuse_eyes_ruby.dds"] = new(166.8, 860.2, 50, 6, 113, 56, 62),
        ["headFemaleChildDiffuse_eyes_silver.dds"] = new(166.8, 860.2, 50, 6, 98, 82, 69),
        ["headMaleChildDiffuse.dds"] = new(113.4, 758.7, 52, 17, 56, 37, 27),
        ["headMaleChildDiffuse_eyes_blue.dds"] = new(113.4, 758.7, 52, 13, 53, 61, 65),
        ["headMaleChildDiffuse_eyes_green.dds"] = new(113.4, 759.7, 51, 16, 48, 70, 44),
        ["headMaleChildDiffuse_eyes_grey.dds"] = new(113.4, 759.7, 52, 16, 44, 40, 37),
        ["headMaleChildDiffuse_eyes_hazel.dds"] = new(114.4, 759.7, 52, 14, 88, 71, 51),
        ["headMaleChildDiffuse_eyes_lbrown.dds"] = new(113.4, 758.7, 52, 14, 87, 54, 26),
        ["headMaleChildDiffuse_eyes_lgreen.dds"] = new(113.4, 758.7, 52, 14, 75, 78, 54),
        ["headMaleChildDiffuse_eyes_yellow.dds"] = new(113.4, 758.7, 52, 15, 114, 74, 25),
        ["headMaleChildDiffuse_eyes_gold.dds"] = new(113.4, 759.7, 52, 7, 107, 79, 39),
        ["headMaleChildDiffuse_eyes_ruby.dds"] = new(113.4, 759.7, 52, 7, 105, 53, 58),
        ["headMaleChildDiffuse_eyes_silver.dds"] = new(113.4, 759.7, 52, 6, 92, 77, 64),
    };

    /// <summary>What was measured of a sheet's eye, by its bare file name; null for a sheet that is none of the 32.</summary>
    internal static EyeMeasure? MeasureOf(string sheet) =>
        Measured.TryGetValue(sheet[(sheet.LastIndexOfAny(['/', '\\']) + 1)..], out EyeMeasure measure) ? measure : null;

    /// <summary>
    /// The mean colour of a new eye's iris ring (V41): the child iris's mean colour, a tenth less saturated, at the child's
    /// lightness times the factor of its sex and race, and never lighter than the cap.
    /// </summary>
    internal static (double Red, double Green, double Blue) Target(EyeMeasure child, bool female, bool scorchlander)
    {
        (double factor, double cap) = FaceCurves.NewEye(female, scorchlander);
        double top = child.Lightness, scale = Math.Min(top * factor, cap) / top;
        return (Less(child.Red), Less(child.Green), Less(child.Blue));

        double Less(double channel) => (top + (channel - top) * Saturation) * scale;
    }

    private static double Smooth(double from, double to, double x)
    {
        double t = Math.Clamp((x - from) / (to - from), 0, 1);
        return t * t * (3 - 2 * t);
    }

    /// <summary>The box of pixels a disc of a radius round a centre lies in, on a sheet of a size.</summary>
    private static (int X0, int Y0, int X1, int Y1) Box(double cx, double cy, double radius, int size) =>
        (Math.Max((int)Math.Floor(cx - radius) - 1, 0), Math.Max((int)Math.Floor(cy - radius) - 1, 0),
            Math.Min((int)Math.Ceiling(cx + radius) + 1, size), Math.Min((int)Math.Ceiling(cy + radius) + 1, size));

    /// <summary>
    /// A new eye, painted over the donor's (V41): the donor's disc as it is, with the ring of its iris, between pupil and rim,
    /// in the target colour. Each pixel of the ring keeps its own lightness relative to the donor's mean, so the strokes, the
    /// pupil and the white stay Kenshi's. <paramref name="picture"/> is changed in place, inside the disc only.
    /// </summary>
    internal static void Recolour(float[][] picture, int size, EyeMeasure donor, (double Red, double Green, double Blue) target)
    {
        double k = size / (double)SheetLayers.Authored, cx = donor.X * k, cy = donor.Y * k;
        double pupil = donor.Pupil / 2 * k, rim = donor.Iris / 2 * k;
        (int x0, int y0, int x1, int y1) = Box(cx, cy, rim, size);
        for (int y = y0; y < y1; y++)
        {
            for (int x = x0; x < x1; x++)
            {
                double r = Math.Sqrt((x + 0.5 - cx) * (x + 0.5 - cx) + (y + 0.5 - cy) * (y + 0.5 - cy));
                double w = Smooth(pupil, pupil + 2 * k, r) * (1 - Smooth(rim - 3 * k, rim - 0.5 * k, r));
                if (w <= 0) continue;

                int i = y * size + x;
                double light = Math.Max(picture[0][i], Math.Max(picture[1][i], picture[2][i])) / donor.Lightness;
                picture[0][i] = (float)(picture[0][i] * (1 - w) + Math.Clamp(target.Red * light, 0, 255) * w);
                picture[1][i] = (float)(picture[1][i] * (1 - w) + Math.Clamp(target.Green * light, 0, 255) * w);
                picture[2][i] = (float)(picture[2][i] * (1 - w) + Math.Clamp(target.Blue * light, 0, 255) * w);
            }
        }
    }

    /// <summary>
    /// The grown eye of an eye line, made in <paramref name="kenshi"/>, the picture of the line's Kenshi sheet: as painted for
    /// a line that ends in one of Kenshi's own eyes, recoloured for a new one. False, with the picture unchanged, when a
    /// sheet's eye was never measured.
    /// </summary>
    internal static bool GrownEye(float[][] kenshi, int size, EyeLine line)
    {
        if (!line.New) return true;
        if (MeasureOf(line.Eye.Sheet) is not { } donor || MeasureOf(line.ChildSheet) is not { } child) return false;

        Recolour(kenshi, size, donor, Target(child, line.Female, line.Scorchlander));
        return true;
    }

    /// <summary>How much of the grown eye a pixel of the disc takes at a share of 1 (V38).</summary>
    internal static double Weight(bool female, double x, double y, double k = 1)
    {
        (double cx, double cy) = Centre(female);
        double dx = x + 0.5 - cx * k, dy = y + 0.5 - cy * k;
        return 1 - Smooth(FullTo * k, NoneFrom * k, Math.Sqrt(dx * dx + dy * dy));
    }

    /// <summary>
    /// The disc of a variant (V42): the child's disc mixed with the grown eye by a share, written into
    /// <paramref name="child"/>. Nothing outside the disc is read or changed: the lids, the sockets and everything else on
    /// the sheet stay the child sheet's.
    /// </summary>
    internal static void Fade(float[][] child, float[][] grown, int size, bool female, double share)
    {
        if (!(share > 0)) return;

        double k = size / (double)SheetLayers.Authored;
        (double cx, double cy) = Centre(female);
        (int x0, int y0, int x1, int y1) = Box(cx * k, cy * k, NoneFrom * k, size);
        for (int y = y0; y < y1; y++)
        {
            for (int x = x0; x < x1; x++)
            {
                double w = Weight(female, x, y, k) * Math.Min(share, 1);
                if (w <= 0) continue;

                int i = y * size + x;
                for (int c = 0; c < 3; c++) child[c][i] = (float)(child[c][i] * (1 - w) + grown[c][i] * w);
            }
        }
    }
}
