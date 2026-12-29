using System.Numerics;
using Meitou.Data.Ogre;

namespace MeitouChildrenOfKenshi;

/// <summary>
/// The faces of the youngest children (1.2.1; answers 561 to 565, 570 and 571): the skin of the face goes on from the shape by age (<see cref="GrowthShape"/>) to a face that has aged as real children's
/// faces do, with half of what is our people's own. Sliders and factors by level cannot say it, so it is a table of moves of the head mesh's own points, by year from birth to 5, in the bind shape.
/// Whole up to 3 years, from then on evenly less, gone at 6 (answer 570). A newborn has the face of 1 year at its own size (answer 571): no study at hand has a child under 1 year.
/// <list type="bullet">
/// <item>The body's own mesh: each point by its place at rest, as the bench has it. The lids and the eyeballs stay; a horn stands in the table with the move of the skin at its root.</item>
/// <item>What is worn on the head (hair, beards, masks, hats): each point goes with the skin nearest to it, by its share of the head bone.</item>
/// </list>
/// The bench is <c>runs/_lane-looks/toddler-data</c> (step-3.md; the newborn's: <c>newborn-data/step-5.md</c>); what the moves were made after is named in <c>THIRD_PARTY_NOTICES.md</c>.
/// </summary>
internal static class FaceMove
{
    /// <param name="Places">Points of the head at rest; points of the mesh at one place go together.</param>
    /// <param name="Moves">By year from birth to 5: x, y and z of each place's move, in steps of <see cref="FaceMoveData.Unit"/>.</param>
    internal sealed record Table(Vector3[] Places, short[][] Moves);

    private const int FirstYear = 0, LastYear = 5;

    /// <summary>The age up to which the move is whole, and the one it is gone at: the player's.</summary>
    private const float WholeUntil = 3, GoneAt = 6;

    /// <summary>How much of the move an age has.</summary>
    internal static float Share(float age) => Math.Clamp((GoneAt - age) / (GoneAt - WholeUntil), 0, 1);

    /// <summary>The moves of every place at an age.</summary>
    internal static Vector3[] At(Table table, float age)
    {
        float share = Share(age), year = Math.Clamp(age, FirstYear, LastYear) - FirstYear;
        int y = Math.Min((int)year, table.Moves.Length - 2);
        short[] from = table.Moves[y], to = table.Moves[y + 1];
        var moves = new Vector3[table.Places.Length];
        for (int p = 0; p < moves.Length; p++)
        {
            Vector3 Of(short[] row) => new(row[3 * p], row[3 * p + 1], row[3 * p + 2]);
            moves[p] = Vector3.Lerp(Of(from), Of(to), year - y) * share * FaceMoveData.Unit;
        }

        return moves;
    }

    /// <summary>The table's places on one body mesh.</summary>
    /// <param name="Table">The table.</param>
    /// <param name="RowOf">For each point of the mesh as it is moved its place in the table, or -1.</param>
    /// <param name="Skin">The head's skin at rest, each place once, with its place in the table or -1: what a garment's points look for their neighbours in.</param>
    internal sealed record Found(Table Table, int[] RowOf, (Vector3 Place, int Row)[] Skin);

    /// <summary>How far under the lowest moved point the skin still counts as a neighbour, in mesh units: about the length of a neck.</summary>
    private const float Below = 1;

    /// <summary>Finds the table's places on a mesh. By place and not by number: the engine's weld numbers the points anew. Null where one is missing: another mesh.</summary>
    internal static Found? Find(IReadOnlyList<Vector3> points, HeadRule.Pieces pieces, Table table)
    {
        const float Near = 0.0006f;
        float low = table.Places.Min(static p => p.Y) - Below;
        var row = new int[points.Count];
        var seen = new bool[table.Places.Length];
        var skin = new Dictionary<Vector3, int>();
        for (int v = 0; v < row.Length; v++)
        {
            row[v] = -1;
            if (points[v].Y < low) continue;

            for (int p = 0; p < table.Places.Length && row[v] < 0; p++)
                if (Vector3.DistanceSquared(points[v], table.Places[p]) < Near * Near) row[v] = p;
            if (row[v] >= 0) seen[row[v]] = true;
            if (pieces.Of(v) < 0) skin[points[v]] = row[v];
        }

        return seen.All(static s => s) ? new Found(table, row, [.. skin.Select(static s => (s.Key, s.Value))]) : null;
    }

    /// <summary>How many neighbours on the skin a point of a garment goes with.</summary>
    private const int Neighbours = 8;

    /// <summary>
    /// Where the skin nearest to a place goes: the mean of its neighbours' moves, the nearer the heavier. The weight ends at nothing at the distance of the next neighbour, so that the way does
    /// not jump where one neighbour takes the place of another.
    /// </summary>
    internal static Vector3 Beside(Found found, Vector3[] moves, Vector3 at)
    {
        Span<float> far = stackalloc float[Neighbours + 1];
        Span<int> who = stackalloc int[Neighbours + 1];
        far.Fill(float.MaxValue);
        for (int s = 0; s < found.Skin.Length; s++)
        {
            float d = Vector3.DistanceSquared(found.Skin[s].Place, at);
            if (d >= far[Neighbours]) continue;

            int i = Neighbours;
            for (; i > 0 && far[i - 1] > d; i--) (far[i], who[i]) = (far[i - 1], who[i - 1]);
            (far[i], who[i]) = (d, s);
        }

        float edge = MathF.Sqrt(far[Neighbours]), all = 0;
        Vector3 sum = Vector3.Zero;
        for (int i = 0; i < Neighbours; i++)
        {
            float d = MathF.Max(MathF.Sqrt(far[i]), 1e-4f), w = MathF.Max(edge - d, 0) / (edge * d);
            w *= w;
            all += w;
            if (found.Skin[who[i]].Row is var row and >= 0) sum += w * moves[row];
        }

        return all > 0 ? sum / all : Vector3.Zero;
    }

    /// <summary>The points of one buffer: where the rest of the shape has left them, and how much of them hangs on the head.</summary>
    private sealed record Block(OgreVertexBuffer Positions, OgreVertexElement Position, OgreVertexData Data, Vector3[] Now, float[] Head, int First);

    /// <summary>All points of a mesh in one row: the shared ones first, then each part's own.</summary>
    internal static Vector3[] PlacesOf(OgreMesh mesh) =>
        [.. mesh.SharedVertexData?.ReadPositions() ?? [], .. mesh.SubMeshes.Where(static s => !s.UseSharedVertices).SelectMany(static s => s.VertexData?.ReadPositions() ?? [])];

    /// <summary>Lays the move on a mesh the rest of the shape by age stands on already. Returns how many points moved.</summary>
    /// <param name="rest">For a garment its points before any shape; null for the body's own mesh.</param>
    internal static int Apply(OgreMesh mesh, Found found, float age, ChestMorph.Bones bones, Vector3[]? rest)
    {
        if (Share(age) <= 0) return 0;

        Vector3[] moves = At(found.Table, age);

        var blocks = new List<Block>();
        int points = 0;
        int Take(OgreVertexData data, List<OgreBoneAssignment> weights)
        {
            int first = points, count = (int)data.VertexCount;
            points += count;
            if (data.Find(OgreVertexSemantic.Position) is not { Type: OgreVertexElementType.Float3 } e || !data.Buffers.TryGetValue(e.Source, out var buffer)) return first;

            var head = new float[count];
            var all = new float[count];
            foreach (var a in weights)
            {
                if (a.VertexIndex >= count || a.Weight <= 0) continue;
                all[a.VertexIndex] += a.Weight;
                if (bones.LimbOf.TryGetValue(a.BoneIndex, out int limb) && limb == 5) head[a.VertexIndex] += a.Weight;
            }

            for (int v = 0; v < count; v++) head[v] = all[v] > 0 ? new GrowthShape.Shares(0, 0, 0, 0, 0, head[v] / all[v]).Lifted : 0;
            blocks.Add(new Block(buffer, e, data, [.. Enumerable.Range(0, count).Select(v => ChestMorph.Read(buffer, e, v))], head, first));
            return first;
        }

        int shared = mesh.SharedVertexData is { } common ? Take(common, mesh.BoneAssignments) : 0;
        int[] firsts = [.. mesh.SubMeshes.Select(s => s.UseSharedVertices || s.VertexData is null ? shared : Take(s.VertexData, s.BoneAssignments))];
        if ((rest?.Length ?? found.RowOf.Length) != points) throw new InvalidOperationException($"the face's places are of a mesh of {rest?.Length ?? found.RowOf.Length} points, not {points}");

        Vector3[] before = new Vector3[points], after = new Vector3[points];
        int moved = 0;
        foreach (Block block in blocks)
            for (int v = 0; v < block.Now.Length; v++)
            {
                int n = block.First + v;
                Vector3 way = rest is null ? found.RowOf[n] is var row and >= 0 ? moves[row] : Vector3.Zero : block.Head[v] > 0 ? block.Head[v] * Beside(found, moves, rest[n]) : Vector3.Zero;
                (before[n], after[n]) = (block.Now[v], block.Now[v] + way);
                if (way.LengthSquared() < 1e-12f) continue;

                ChestMorph.Write(block.Positions, block.Position, v, after[n]);
                moved++;
            }

        if (moved > 0) Turn(mesh, blocks, firsts, before, after);
        return moved;
    }

    /// <summary>The normals, each turned as the triangles about its place turned, by their area (the bench's <c>skin_view.carry</c>): the move is a table and has no slope of its own to turn them by.</summary>
    private static void Turn(OgreMesh mesh, List<Block> blocks, int[] firsts, Vector3[] before, Vector3[] after)
    {
        static (int, int, int) Key(Vector3 p) => ((int)MathF.Round(p.X * 1000), (int)MathF.Round(p.Y * 1000), (int)MathF.Round(p.Z * 1000));
        IEnumerable<(int A, int B, int C)> Faces()
        {
            for (int s = 0; s < mesh.SubMeshes.Count; s++)
            {
                uint[] faces = mesh.SubMeshes[s].Indices.Indices;
                for (int i = 0; i + 2 < faces.Length; i += 3) yield return (firsts[s] + (int)faces[i], firsts[s] + (int)faces[i + 1], firsts[s] + (int)faces[i + 2]);
            }
        }

        // Only the places on a triangle that moved: elsewhere a normal stays to the bit, or the whole mesh would count as moved.
        var near = new HashSet<(int, int, int)>();
        foreach ((int a, int b, int c) in Faces())
            if (before[a] != after[a] || before[b] != after[b] || before[c] != after[c]) near.UnionWith([Key(before[a]), Key(before[b]), Key(before[c])]);

        var turns = new Dictionary<(int, int, int), Matrix4x4>();
        foreach ((int a, int b, int c) in Faces())
        {
            (int, int, int)[] keys = [Key(before[a]), Key(before[b]), Key(before[c])];
            if (!keys.Any(near.Contains)) continue;

            Vector3 was = Vector3.Cross(before[b] - before[a], before[c] - before[a]), now = Vector3.Cross(after[b] - after[a], after[c] - after[a]);
            float area = now.Length();
            if (was.Length() < 1e-12f || area < 1e-12f) continue;

            Matrix4x4 turn = Between(Vector3.Normalize(was), now / area) * area;
            foreach (var key in keys) turns[key] = turns.TryGetValue(key, out Matrix4x4 sum) ? sum + turn : turn;
        }

        foreach (Block block in blocks)
        {
            if (block.Data.Find(OgreVertexSemantic.Normal) is not { Type: OgreVertexElementType.Float3 } e || !block.Data.Buffers.TryGetValue(e.Source, out var buffer)) continue;

            for (int v = 0; v < block.Now.Length; v++)
            {
                var key = Key(before[block.First + v]);
                if (!near.Contains(key) || !turns.TryGetValue(key, out Matrix4x4 turn)) continue;

                Vector3 normal = Vector3.TransformNormal(ChestMorph.Read(buffer, e, v), turn);
                if (normal.LengthSquared() > 1e-12f) ChestMorph.Write(buffer, e, v, Vector3.Normalize(normal));
            }
        }
    }

    /// <summary>The shortest turn from one direction to another, for row vectors.</summary>
    private static Matrix4x4 Between(Vector3 from, Vector3 to)
    {
        Vector3 v = Vector3.Cross(from, to);
        float c = Math.Clamp(Vector3.Dot(from, to), -0.999f, 1);
        var k = new Matrix4x4(0, v.Z, -v.Y, 0, -v.Z, 0, v.X, 0, v.Y, -v.X, 0, 0, 0, 0, 0, 0);
        return Matrix4x4.Identity + k + k * k * (1 / (1 + c));
    }
}
