using System.Numerics;
using Meitou.Data.Ogre;

namespace MeitouChildrenOfKenshi;

/// <summary>
/// A Shek child's horns and spikes as nubs that grow (V246, answers 320 and 338; the bench's <c>shek.horn_rule</c>). Every horn and spike, on the head and on the body, is a
/// piece of the mesh of its own. Each is sized about its root, along its long line by one factor and across it by another. The length's factor comes on top of what the horn
/// sliders give the child already, so a child's own horns differ from another's as before; the nape's and the body's spikes have no slider and had their grown length from birth.
/// </summary>
internal static class HornRule
{
    /// <param name="Roots">For each piece the places of its root's points in the mesh at rest, and how many points of the file stand there. By place and not by number: the engine's
    /// weld numbers the points anew.</param>
    /// <param name="Length">By year, for each piece.</param>
    /// <param name="Across">By year, for all of them.</param>
    /// <param name="Never">The pieces that these children have at no age, drawn in to nothing: the four on top of a boy's head, which no grown Shek man has (answer 410).</param>
    internal sealed record Table(Vector4[][] Roots, float[][] Length, float[] Across, int[] Never);

    /// <summary>What is left of a piece drawn in to nothing: not 0, which would leave its points no normal.</summary>
    internal const float Nothing = 0.002f;

    /// <summary>The horns of one mesh as it is moved: which of its loose pieces is which horn, and for each place of a root one point that stands there.</summary>
    internal sealed record Found(IReadOnlyDictionary<int, int> OfPiece, int[][] Roots);

    /// <summary>Finds every horn of the table among a mesh's loose pieces. Null when one is missing: then the mesh is another than the table's, and its horns are left alone.</summary>
    internal static Found? Find(IReadOnlyList<Vector3> points, HeadRule.Pieces pieces, Table table)
    {
        const float Near = 0.0002f;
        int[] loose = [.. Enumerable.Range(0, points.Count).Where(v => pieces.Of(v) >= 0)];
        var ofPiece = new Dictionary<int, int>();
        var roots = new int[table.Roots.Length][];
        for (int horn = 0; horn < roots.Length; horn++)
        {
            Vector3[] places = [.. table.Roots[horn].Select(static p => new Vector3(p.X, p.Y, p.Z))];
            int[] at = [.. loose.Where(v => places.Any(p => Vector3.DistanceSquared(p, points[v]) < Near * Near))];
            if (at.Length == 0) return null;

            int piece = at.GroupBy(pieces.Of).MaxBy(static g => g.Count())!.Key;
            roots[horn] = [.. places.Select(p => at.Where(v => pieces.Of(v) == piece && Vector3.DistanceSquared(p, points[v]) < Near * Near).FirstOrDefault(-1))];
            if (roots[horn].Contains(-1) || !ofPiece.TryAdd(piece, horn)) return null;
        }

        return new Found(ofPiece, roots);
    }

    /// <summary>One horn at one age, on the mesh as the head's rule has left it.</summary>
    internal readonly record struct Sized(Vector3 Root, Vector3 Along, float Length, float Across)
    {
        internal Vector3 Map(Vector3 p)
        {
            Vector3 q = p - Root;
            float t = Vector3.Dot(q, Along);
            return Root + t * Length * Along + (q - t * Along) * Across;
        }
    }

    /// <summary>Every horn at an age; <paramref name="points"/>: where the mesh's points stand now.</summary>
    internal static Sized[] At(Table table, Found found, float age, Vector3[] points, HeadRule.Pieces pieces)
    {
        float[] length = GrowthShape.At(table.Length, age);
        float year = Math.Clamp(age, 0f, table.Across.Length - 1.0001f), across = float.Lerp(table.Across[(int)year], table.Across[(int)year + 1], year - (int)year);
        var sized = new Sized[found.Roots.Length];
        var far = new float[sized.Length];
        for (int horn = 0; horn < sized.Length; horn++)
        {
            Vector3 root = Vector3.Zero;
            float all = 0;
            for (int i = 0; i < found.Roots[horn].Length; i++)
            {
                float count = table.Roots[horn][i].W;
                root += count * points[found.Roots[horn][i]];
                all += count;
            }

            bool never = table.Never.Contains(horn);
            sized[horn] = new Sized(root / all, Vector3.UnitY, never ? Nothing : length[horn], never ? Nothing : across);
        }

        // The long line: from the root's middle to the farthest point.
        for (int v = 0; v < points.Length; v++)
            if (pieces.Of(v) is int piece and >= 0 && found.OfPiece.TryGetValue(piece, out int horn) && (points[v] - sized[horn].Root).LengthSquared() is float d && d > far[horn])
                (far[horn], sized[horn]) = (d, sized[horn] with { Along = Vector3.Normalize(points[v] - sized[horn].Root) });
        return sized;
    }
}
