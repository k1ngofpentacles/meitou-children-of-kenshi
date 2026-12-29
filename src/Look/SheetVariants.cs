using System.Collections.Concurrent;
using System.Diagnostics;
using System.Globalization;

namespace MeitouChildrenOfKenshi;

/// <summary>
/// A variant of a child sheet as a file (design/faceskin.md 3.2, 3.6, 3.9; V43, V115): the sheet's paint at its stages
/// (<see cref="SheetLayers"/>), the disc of the eye mixed with the grown eye by the stage's share (<see cref="EyeDisc"/>), written
/// as a DXT5 .dds of the sheet's own shape. The maker of variants behind <see cref="FaceSkin.Maker"/>; it runs on a worker.
/// <para>
/// The picture is computed at the top level, and each smaller level is the mean of the one above, as the sheets' own levels are,
/// so every level has the same face. A block in which nothing changes against the sheet is copied byte for byte, and so is the
/// alpha (the gloss) of every block (V44).
/// </para>
/// Nothing of the original's or of Kenshi's art is shipped or changed: both are read on the player's machine.
/// </summary>
internal static class SheetVariants
{
    /// <summary>A block is encoded anew only when one of its values moves by at least half a grey level; less cannot be seen,
    /// and encoding a block costs some of its detail.</summary>
    internal const float Moved = 0.5f;

    // Kenshi's sheets of which it was said that they could not be read: once a sheet and session (design/faceskin.md 6).
    private static readonly ConcurrentDictionary<string, bool> Unread = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>For a test: nothing has been said yet.</summary>
    internal static void ForTest() => Unread.Clear();

    /// <summary>
    /// Makes a variant's file: whole under a temporary name, checked, then moved into place (3.6, point 4). False with one line
    /// when it could not be made. A missing or unreadable sheet of Kenshi's is no such failure (V43): the file is made with the
    /// child's eye.
    /// </summary>
    internal static bool Make(SkinFile file)
    {
        return Finish(file.Target, () => Paint(File.ReadAllBytes(file.Source), file.Line, file.Skin, size => GrownEye(file, size)));
    }

    /// <summary>Writes a made file whole under a temporary name, checks it and moves it into place; one line either way.</summary>
    internal static bool Finish(string target, Func<byte[]> make)
    {
        string name = Path.GetFileName(target), temp = $"{target}.{Environment.ProcessId.ToString(CultureInfo.InvariantCulture)}.tmp";
        try
        {
            var clock = Stopwatch.StartNew();
            byte[] made = make();
            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            File.WriteAllBytes(temp, made);
            if (!Dxt5.IsWholeFile(temp)) throw new InvalidDataException("the file written is not whole");

            File.Move(temp, target, overwrite: true);
            FaceSkin.Say(string.Create(CultureInfo.InvariantCulture, $"[cok] skin: made {name} in {clock.ElapsedMilliseconds} ms"));
            return true;
        }
        catch (Exception e)
        {
            FaceSkin.Say($"[cok] skin: {name} not made ({Why(e)})");
            try
            {
                File.Delete(temp);
            }
            catch (Exception left) when (left is IOException or UnauthorizedAccessException)
            {
                // It stays under a name nobody reads.
            }

            return false;
        }
    }

    private static string Why(Exception e) => $"{e.GetType().Name}: {e.Message.ReplaceLineEndings(" ")}";

    /// <summary>
    /// The bytes of the variant (the sheet's are not changed). <paramref name="grownEye"/> gives the picture with the grown eye at
    /// the sheet's size, or null, and then the child's disc stays; it is not asked at a share of 0.
    /// </summary>
    internal static byte[] Paint(byte[] sheet, EyeLine line, SkinSide skin, Func<int, float[][]?> grownEye)
    {
        int size = SizeOf(sheet);
        float[][] own = Planes(sheet, Dxt5.Levels(sheet)[0]);
        float[][] painted = Compose(own, size, line.Female, skin);

        double share = FaceCurves.DiscShare(line.Female, skin.Brow);
        if (share > 0 && grownEye(size) is { } grown) EyeDisc.Fade(painted, grown, size, line.Female, share);

        // The creases after the stage's own paint (V238, point 5): the brows fade with the rest.
        Creases.Paint(painted, size, line.Female ? CreaseFace.Girl : CreaseFace.Boy, FaceCurves.CreaseStrength(line.Female, skin.Crease));
        if (skin.Wear > 0) Wear.Paint(painted, size, line.Female ? CreaseFace.Girl : CreaseFace.Boy, skin.Wear);
        return Repack(sheet, own, painted);
    }

    /// <summary>The width of a sheet that can be worked on: square, a power of two, whole. Throws for any other.</summary>
    internal static int SizeOf(byte[] sheet)
    {
        (int size, int height, _) = Dxt5.Header(sheet);
        if (height != size || size < 256 || (size & (size - 1)) != 0) throw new NotSupportedException("a square power-of-two sheet is expected");
        if (!Dxt5.IsWhole(sheet, sheet.Length)) throw new InvalidDataException("the sheet is not whole");

        return size;
    }

    /// <summary>
    /// The sheet with a changed picture: only the blocks in which something changes are encoded anew, in every level. With a fourth plane the alpha
    /// of these blocks is written too. <paramref name="own"/>, the sheet's own picture, is used up.
    /// </summary>
    /// <param name="keepLevels">Choice: each smaller level is the sheet's own with the change added, and not made from the one above. For Kenshi's Shek sheets
    /// and the relief maps, whose smaller levels are sharper than such means (2 to 6 grey levels apart): a block made anew would lie as a soft patch
    /// among the others.</param>
    internal static byte[] Repack(byte[] sheet, float[][] own, float[][] painted, bool keepLevels = false)
    {
        // What the paint and the eye change says which blocks are written.
        float[][] change = own;
        for (int c = 0; c < change.Length; c++)
            for (int i = 0; i < change[c].Length; i++) change[c][i] = painted[c][i] - own[c][i];

        var result = (byte[])sheet.Clone();
        foreach (Dxt5.Level level in Dxt5.Levels(sheet))
        {
            // Choice: a pixel of a smaller level is the mean of the four above it. The design says that the disc is mixed "in every
            // mip level" (V43) and not how a level is made. The levels of the original's sheets are such means (measured on two of
            // them: 1 to 3 grey levels apart, which the blocks' compression explains). Adding the change to the sheet's own level
            // was tried: the compression's faults of two eyes then lie over each other and the small eye is full of specks.
            if (level.Index > 0)
            {
                change = [.. change.Select(p => Half(p, level.Width))];
                painted = keepLevels ? Added(sheet, level, change) : [.. painted.Select(p => Half(p, level.Width))];
            }

            Write(result, level, painted, change);
        }

        return result;
    }

    /// <summary>The top level with its paint at the stages. The disc of the eye is the sheet's.</summary>
    internal static float[][] Compose(float[][] own, int size, bool female, SkinSide skin)
    {
        // Choice: with all its paint the sheet is taken as it is. V114: "Brows, eyeliner and freckles are the authored ones"; 3.2: B 6
        // with G 9 "has all the authored paint". The composing of the layers darkens what is lighter than the skin inside the brows'
        // mask even at full strength.
        bool authored = female ? skin.Brow == FaceCurves.AuthoredStage : skin.Brow == FaceCurves.LastStage && skin.Beard == FaceCurves.BeardStages.Count - 1;
        if (authored) return [.. own.Select(static p => (float[])p.Clone())];

        float[][] painted = new SheetLayers(own, size, female).Compose(FaceCurves.BrowStages(female)[skin.Brow], FaceCurves.BeardStages[skin.Beard]);

        // Choice: the child's disc is put back before the grown eye is mixed in. The closing that takes a girl's freckles out runs over
        // the whole sheet but its four masks, and would take the thin dark strokes out of her iris; 3.2 has "the child's disc".
        double k = size / (double)SheetLayers.Authored, reach = EyeDisc.Radius * k;
        (double cx, double cy) = EyeDisc.Centre(female);
        for (int y = 0; y < size; y++)
        {
            double dy = y + 0.5 - cy * k;
            if (Math.Abs(dy) > reach) continue;

            for (int x = 0; x < size; x++)
            {
                double dx = x + 0.5 - cx * k;
                if (dx * dx + dy * dy > reach * reach) continue;

                for (int c = 0; c < 3; c++) painted[c][y * size + x] = own[c][y * size + x];
            }
        }

        return painted;
    }

    /// <summary>The picture of Kenshi's sheet with the line's grown eye, or null with one line in the log (V43).</summary>
    private static float[][]? GrownEye(SkinFile file, int size)
    {
        string? why = null;
        try
        {
            if (file.Eye is null)
            {
                why = "not found";
            }
            else
            {
                byte[] bytes = File.ReadAllBytes(file.Eye);
                // Choice: a sheet of another size is read at its level of the child sheet's size; one without such a level counts as
                // not readable. Kenshi's ten sheets and the 22 child sheets are all 1024, so only a replaced file comes here.
                foreach (Dxt5.Level level in Dxt5.Levels(bytes))
                {
                    if (level.Width != size || level.Height != size) continue;

                    float[][] picture = Planes(bytes, level);
                    if (EyeDisc.GrownEye(picture, size, file.Line)) return picture;

                    why = "its eye was never measured";
                }

                why ??= $"no picture of {size} x {size} in it";
            }
        }
        catch (Exception e)
        {
            why = Why(e);
        }

        if (Unread.TryAdd(file.Line.Eye.Sheet, true)) FaceSkin.Say($"[cok] skin: {file.Line.Eye.Sheet} not read ({why}), the child's eye stays");
        return null;
    }

    /// <summary>A level as three planes of red, green and blue, and a fourth of the alpha when it is asked for. For a level whose sides are whole
    /// blocks.</summary>
    internal static float[][] Planes(byte[] file, Dxt5.Level level, bool alpha = false)
    {
        float[][] planes = [.. Enumerable.Range(0, alpha ? 4 : 3).Select(_ => new float[level.Width * level.Height])];
        Span<float> r = stackalloc float[16], g = stackalloc float[16], b = stackalloc float[16], a = stackalloc float[16];
        for (int by = 0; by < level.BlocksHigh; by++)
        {
            for (int bx = 0; bx < level.BlocksWide; bx++)
            {
                Dxt5.DecodeBlock(file, level.Block(bx, by), r, g, b, a);
                for (int k = 0; k < 16; k++)
                {
                    int at = (by * 4 + k / 4) * level.Width + bx * 4 + k % 4;
                    planes[0][at] = r[k];
                    planes[1][at] = g[k];
                    planes[2][at] = b[k];
                    if (alpha) planes[3][at] = a[k];
                }
            }
        }

        return planes;
    }

    /// <summary>A level of the sheet with the change added.</summary>
    private static float[][] Added(byte[] sheet, Dxt5.Level level, float[][] change)
    {
        // A level smaller than a block has one whole block all the same; its first pixels are the level's.
        int across = Math.Max(level.Width, 4);
        float[][] own = Planes(sheet, level with { Width = across, Height = across }, change.Length == 4);
        float[][] sum = [.. change.Select(static plane => (float[])plane.Clone())];
        for (int c = 0; c < sum.Length; c++)
            for (int i = 0; i < sum[c].Length; i++) sum[c][i] = Math.Clamp(sum[c][i] + own[c][i / level.Width * across + i % level.Width], 0, 255);
        return sum;
    }

    /// <summary>The next smaller level of a square plane: each pixel the mean of the four it covers.</summary>
    private static float[] Half(float[] plane, int width)
    {
        var half = new float[width * width];
        int above = width * 2;
        for (int y = 0; y < width; y++)
        {
            for (int x = 0; x < width; x++)
            {
                int at = 2 * y * above + 2 * x;
                half[y * width + x] = (plane[at] + plane[at + 1] + plane[at + above] + plane[at + above + 1]) / 4;
            }
        }

        return half;
    }

    /// <summary>Writes the colours of the blocks of a level in which something changes, and their alpha only from a fourth plane.</summary>
    private static void Write(byte[] file, Dxt5.Level level, float[][] picture, float[][] change)
    {
        Span<float> r = stackalloc float[16], g = stackalloc float[16], b = stackalloc float[16], a = stackalloc float[16];
        Span<int> at = stackalloc int[16];
        for (int by = 0; by < level.BlocksHigh; by++)
        {
            for (int bx = 0; bx < level.BlocksWide; bx++)
            {
                bool moved = false;
                for (int k = 0; k < 16; k++)
                {
                    // A level smaller than a block still fills one: what lies beyond its edge takes the edge's colour.
                    int p = at[k] = Math.Min(by * 4 + k / 4, level.Height - 1) * level.Width + Math.Min(bx * 4 + k % 4, level.Width - 1);
                    foreach (float[] plane in change) moved |= Math.Abs(plane[p]) >= Moved;
                }

                if (!moved) continue;

                for (int k = 0; k < 16; k++)
                {
                    r[k] = picture[0][at[k]];
                    g[k] = picture[1][at[k]];
                    b[k] = picture[2][at[k]];
                }

                Dxt5.EncodeColour(file, level.Block(bx, by) + 8, r, g, b);
                if (picture.Length == 3) continue;

                for (int k = 0; k < 16; k++) a[k] = picture[3][at[k]];
                Dxt5.EncodeAlpha(file, level.Block(bx, by), a);
            }
        }
    }
}
