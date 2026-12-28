using System.Collections.Concurrent;
using System.Numerics;
using Meitou.Data.Characters;
using Meitou.Data.Ogre;

namespace MeitouChildrenOfKenshi;

/// <summary>
/// The shape of a child's head, trunk and limbs by the growth tables (V244, V245, V246 of research/decisions-sitting-carried-baby-2026-12-26.md;
/// answer 391): what neither a slider nor a bone can size apart, as a rule by a point's place in the bind shape. It is laid on by
/// <see cref="ChestBake"/> after the face's own poses, the head's bulges and the one move of a girl's trunk (<see cref="TrunkMove"/>), and before
/// every other push: the bench's order. Its tables are by age, not one profile with a strength, so the look carries one marked item whose push says
/// the age (<see cref="Item"/>); the tables are read in straight lines between the years, and at 18 every factor is 1.
/// <list type="number">
/// <item>the head: every point sized about the ear mark, by the side of the ear and by level, the ear and each eyeball as one piece
/// (<see cref="HeadRule"/>);</item>
/// <item>a girl's trunk: breadth and depth by level, about the level's own middle;</item>
/// <item>arms and legs: the girth by the place along the limb, about the limb's own middle line;</item>
/// <item>a Shek's horns and spikes: each about its own root (<see cref="HornRule"/>), after the head and before the body.</item>
/// </list>
/// In 2 and 3 a point beyond the body's own surface moves with the surface and is not stretched (V166, rule 8), so a loose sleeve keeps its width
/// over a thicker wrist. The same rule goes over the body and over all that is worn on its skeleton.
/// </summary>
internal static class GrowthShape
{
    /// <summary>A limb: the heights of its profile, rising, and the girth factor at each by year; its middle line and the body's surface about it.</summary>
    internal sealed record Limb(float Lo, float Hi, float[] Heights, float[][] Factors, float[] LeftX, float[] LeftZ, float[] RightX, float[] RightZ, float[] LeftOut, float[] RightOut);

    /// <summary>A trunk: by level the middle, the grown surface about it (levels by angles), and by year the factors on breadth and depth.</summary>
    internal sealed record Trunk(float[] Middle, float[] Ring, float[][] Breadth, float[][] Depth);

    /// <summary>One mesh family of one sex. Lengths in mesh units, bind shape.</summary>
    internal sealed record Family(string Name, string Mesh, Vector3 Stretch, float Radius, float X0, float Crotch, float Hip, float Neck, HeadRule.Table Head, Limb Arm, Limb Leg, Trunk? Trunk, HornRule.Table? Horns);

    internal const string Bone = "Bip01 Spine1";

    /// <summary>The item's push: so small that whatever the engine reckons from a bulge itself (boxes for the mouse, the foot's height) does not notice it.</summary>
    private const float PushAt0 = 0.001f, PushPerYear = 0.001f;

    /// <summary>
    /// The table by people and sex: a boy and a girl of the human mesh, then of the Shek's.
    /// </summary>
    internal static Family Of(bool female, bool shek) => GrowthShapeData.Families[(shek ? 2 : 0) + (female ? 1 : 0)];

    /// <summary>The marked item a child of this drawn age is given, or null: grown.</summary>
    internal static LookBulge? Item(bool female, bool shek, double q)
    {
        double age = HeadShapes.Step(q);
        if (age >= GrowthCurve.AdultAge) return null;

        Family family = Of(female, shek);
        return new LookBulge(Bone, Vector3.Zero, family.Radius, PushAt0 + PushPerYear * (float)age) { Stretch = family.Stretch };
    }

    internal static readonly IReadOnlyList<Vector3> Marks = [.. GrowthShapeData.Families.Select(static f => f.Stretch)];

    internal static bool IsMine(Vector3 stretch)
    {
        foreach (Vector3 mark in Marks)
            if (stretch == mark) return true;
        return false;
    }

    /// <summary>The age an item says, in the steps of the drawn age.</summary>
    internal static float AgeOf(MeshBulge item) => (float)HeadShapes.Step((item.Push - PushAt0) / PushPerYear);

    /// <summary>A table by year read at an age, in straight lines; from 18 on the last.</summary>
    internal static float[] At(float[][] years, float age)
    {
        int i = Math.Clamp((int)age, 0, years.Length - 2);
        float u = Math.Clamp(age - i, 0f, 1f);
        var line = new float[years[i].Length];
        for (int k = 0; k < line.Length; k++) line[k] = years[i][k] + (years[i + 1][k] - years[i][k]) * u;
        return line;
    }

    /// <summary>A line through points whose places rise, held at both ends.</summary>
    internal static float Interp(float x, ReadOnlySpan<float> at, ReadOnlySpan<float> value)
    {
        if (x <= at[0]) return value[0];
        for (int i = 1; i < at.Length; i++)
            if (x < at[i]) return value[i - 1] + (value[i] - value[i - 1]) * (x - at[i - 1]) / (at[i] - at[i - 1]);
        return value[at.Length - 1];
    }

    internal static float Smooth(float t)
    {
        t = Math.Clamp(t, 0f, 1f);
        return t * t * (3 - 2 * t);
    }

    /// <summary>A grid of levels by angles (0 straight ahead, rising to the left) read at a place between them.</summary>
    private static float Grid(float[] grid, float level, float dx, float dz)
    {
        const int N = GrowthShapeData.Angles;
        int rows = grid.Length / N;
        level = Math.Clamp(level, 0f, rows - 1.0001f);
        int r = (int)level;
        float a = level - r, turn = MathF.Atan2(dx, dz) / MathF.Tau * N;
        if (turn < 0) turn += N;
        int j = (int)turn % N, k = (j + 1) % N;
        float b = turn - MathF.Floor(turn);
        float Row(int i) => grid[i * N + j] * (1 - b) + grid[i * N + k] * b;
        return Row(r) * (1 - a) + Row(r + 1) * a;
    }

    /// <summary>What an item asks for at its age: every table read there.</summary>
    internal sealed class Setup
    {
        internal readonly Family F;
        internal readonly float Age;
        internal readonly HeadRule.Setup? Head;
        private readonly float[] _arm, _leg;
        private readonly float[]? _breadth, _depth, _side, _front, _back;

        /// <param name="girl">The one move of a girl's trunk, which comes before: her outline is taken as it leaves it.</param>
        internal Setup(Family family, float age, HeadRule.Setup? head, TrunkMove.Setup? girl)
        {
            (F, Age, Head) = (family, age, head);
            (_arm, _leg) = (At(family.Arm.Factors, age), At(family.Leg.Factors, age));
            if (family.Trunk is not { } t) return;

            (_breadth, _depth) = (At(t.Breadth, age), At(t.Depth, age));
            int levels = t.Middle.Length;
            (_side, _front, _back) = (new float[levels], new float[levels], new float[levels]);
            for (int i = 0; i < levels; i++)
            {
                // Logarithms: half the way out of a level's weight is half the way in proportion.
                (_breadth[i], _depth[i]) = (MathF.Log(_breadth[i]), MathF.Log(_depth[i]));
                float y = HeightOf(GrowthShapeData.Level0 + i * GrowthShapeData.LevelStep);
                for (int j = 0; j < GrowthShapeData.Angles; j++)
                {
                    (float sin, float cos) = MathF.SinCos(j * MathF.Tau / GrowthShapeData.Angles);
                    float r = t.Ring[i * GrowthShapeData.Angles + j];
                    var p = new Vector3(family.X0 + r * sin, y, t.Middle[i] + r * cos);
                    if (girl is { } move) p = TrunkMove.Map(move, p, out _);
                    _side[i] = MathF.Max(_side[i], MathF.Abs(p.X - family.X0));
                    _front[i] = MathF.Max(_front[i], p.Z - t.Middle[i]);
                    _back[i] = MathF.Max(_back[i], t.Middle[i] - p.Z);
                }
            }
        }

        /// <summary>0 the hip joint, 1 the neck joint; below the hip joint -0.16 is the crotch.</summary>
        internal float LevelOf(float y) => y >= F.Hip ? (y - F.Hip) / (F.Neck - F.Hip) : 0.16f * (y - F.Hip) / (F.Hip - F.Crotch);

        private float HeightOf(float u) => u >= 0 ? F.Hip + u * (F.Neck - F.Hip) : F.Hip + u / 0.16f * (F.Hip - F.Crotch);

        /// <summary>A bind point under the trunk's and the limbs' rules, with the shares of its weight that hang on the arms and on each limb.</summary>
        internal Vector3 Body(Vector3 p, in Shares w)
        {
            float u = LevelOf(p.Y), below = Smooth((u + 0.20f) / 0.09f);
            if (F.Trunk is { } t && w.Arms < 1)
            {
                float share = (1 - Smooth(w.Arms)) * below * (1 - Smooth((u - 0.80f) / 0.12f));
                if (share > 0)
                {
                    float at = Math.Clamp((u - GrowthShapeData.Level0) / GrowthShapeData.LevelStep, 0f, t.Middle.Length - 1.0001f), cz = Line(t.Middle, at);
                    float sx = MathF.Exp(share * Line(_breadth!, at)), sd = MathF.Exp(share * Line(_depth!, at)), dx = p.X - F.X0, dz = p.Z - cz;
                    dx += MathF.Sign(dx) * MathF.Min(MathF.Abs(dx), Line(_side!, at)) * (sx - 1);
                    dz += MathF.Sign(dz) * MathF.Min(MathF.Abs(dz), Line(dz > 0 ? _front! : _back!, at)) * (sd - 1);
                    p = new Vector3(F.X0 + dx, p.Y, cz + dz);
                }
            }

            if (w.LeftArm > 0) p = Girth(p, F.Arm, _arm, left: true, w.LeftArm, 1);
            if (w.RightArm > 0) p = Girth(p, F.Arm, _arm, left: false, w.RightArm, 1);
            // A girl's trunk and her legs share the top of the thighs: what the trunk's rule still holds there the leg's leaves alone.
            float leg = F.Trunk is null ? 1 : 1 - below;
            if (w.LeftLeg > 0 && leg > 0) p = Girth(p, F.Leg, _leg, left: true, w.LeftLeg, leg);
            if (w.RightLeg > 0 && leg > 0) p = Girth(p, F.Leg, _leg, left: false, w.RightLeg, leg);
            return p;
        }

        private static float Line(float[] line, float at)
        {
            int i = (int)at;
            return line[i] + (line[i + 1] - line[i]) * (at - i);
        }

        private static Vector3 Girth(Vector3 p, Limb limb, float[] factors, bool left, float share, float strength)
        {
            if (p.Y <= limb.Lo || p.Y >= limb.Hi) return p;

            float f = 1 + strength * (Interp(p.Y, limb.Heights, factors) - 1);
            if (f == 1) return p;

            // The middle line's points stand in the middle of the bins from Lo to Hi.
            float[] xs = left ? limb.LeftX : limb.RightX, zs = left ? limb.LeftZ : limb.RightZ;
            float at = Math.Clamp((p.Y - limb.Lo) / (limb.Hi - limb.Lo) * xs.Length - 0.5f, 0f, xs.Length - 1.0001f);
            float dx = p.X - Line(xs, at), dz = p.Z - Line(zs, at), r = MathF.Sqrt(dx * dx + dz * dz);
            if (r < 1e-6f) return p;

            float more = share * MathF.Min(1f, Grid(left ? limb.LeftOut : limb.RightOut, at, dx, dz) / r) * (f - 1);
            return new Vector3(p.X + dx * more, p.Y, p.Z + dz * more);
        }
    }

    /// <summary>How a point hangs on the skeleton: the share of all arm bones, of each limb (whole from three quarters on, none under a quarter), and of the head.</summary>
    internal readonly record struct Shares(float Arms, float LeftArm, float RightArm, float LeftLeg, float RightLeg, float Head)
    {
        /// <summary>The share by which a point takes the move of the head's rule: whole from half a head share on (answers 438 and 439). The rule lifts a child's
        /// chin; the skin behind the chin hangs on the neck too, and by its head share alone it stayed behind and stood out under the jaw.</summary>
        internal float Lifted => Smooth(Head / 0.5f);
    }

    /// <summary>Choice: the bench gives a point to a limb by its strongest bone, whole or not at all. A garment has points on both sides of that edge, so here the
    /// share eases in between a quarter and three quarters; at the shoulder and the hip, where that is, the factors are near 1.</summary>
    private static float Whole(float share) => Smooth((share - 0.25f) * 2);

    /// <summary>The family of a set's item and its age; null without one.</summary>
    internal static (Family Family, float Age, MeshBulge Item)? Asked(IEnumerable<MeshBulge> items)
    {
        foreach (MeshBulge b in items)
            foreach (Family f in GrowthShapeData.Families)
                if (b.Stretch == f.Stretch) return (f, AgeOf(b), b);
        return null;
    }

    /// <summary>The rule on a mesh as the engine read it, already under the face's poses, the head's bulges and the trunk's move. Returns how many points moved.</summary>
    /// <param name="body">The body's own mesh, with its loose pieces and horns; null for all that is worn on it.</param>
    internal static int Apply(OgreMesh mesh, Setup setup, ChestMorph.Bones bones, HeadRule.Head? body)
    {
        int moved = 0, first = 0;
        HeadRule.Pieces? pieces = body?.Loose;
        int points = (int)(mesh.SharedVertexData?.VertexCount ?? 0) + mesh.SubMeshes.Sum(static s => s.UseSharedVertices ? 0 : (int)(s.VertexData?.VertexCount ?? 0));
        if (pieces is not null && pieces.Points != points) throw new InvalidOperationException($"the loose pieces are of a mesh of {pieces.Points} points, not {points}");

        var blocks = new List<Points>();
        void Take(OgreVertexData data, List<OgreBoneAssignment> weights)
        {
            if (Points.Read(data, weights, bones, setup.Head is not null, first) is { } block) blocks.Add(block);
            first += (int)data.VertexCount;
        }

        if (mesh.SharedVertexData is { } shared) Take(shared, mesh.BoneAssignments);
        foreach (var sub in mesh.SubMeshes)
            if (!sub.UseSharedVertices && sub.VertexData is { } own) Take(own, sub.BoneAssignments);

        Dictionary<int, Vector3>? shifts = pieces is not null && setup.Head is { } head ? Shifts(blocks, pieces, head) : null;
        HornRule.Sized[]? horns = null;
        if (body?.Horns is { } found && setup.F.Horns is { } table)
        {
            var now = new Vector3[points];
            foreach (Points block in blocks)
                for (int v = 0; v < block.From.Length; v++) now[block.First + v] = Whither(block, v, setup, pieces, shifts, null, null).Head(block.From[v]);
            horns = HornRule.At(table, found, setup.Age, now, pieces!);
        }

        foreach (Points block in blocks) moved += Move(block, setup, pieces, shifts, horns, body?.Horns);
        return moved;
    }

    /// <summary>A mesh's points of one buffer: where they stand, how they hang on the skeleton, and their number among all the mesh's points.</summary>
    private sealed class Points
    {
        internal required OgreVertexBuffer Positions;
        internal required OgreVertexElement Position;
        internal OgreVertexBuffer? Normals;
        internal OgreVertexElement? Normal;
        internal required Vector3[] From;
        internal required Shares[] Share;
        internal required bool[] Hangs;
        internal required int First;

        internal static Points? Read(OgreVertexData data, List<OgreBoneAssignment> weights, ChestMorph.Bones bones, bool head, int first)
        {
            if (weights.Count == 0) return null;
            if (data.Find(OgreVertexSemantic.Position) is not { Type: OgreVertexElementType.Float3 } pe || !data.Buffers.TryGetValue(pe.Source, out var pb)) return null;

            int count = (int)data.VertexCount;
            var sums = new float[count, 6];
            foreach (var a in weights)
            {
                if (a.VertexIndex >= count || a.Weight <= 0) continue;
                sums[a.VertexIndex, 0] += a.Weight;
                if (bones.LimbOf.TryGetValue(a.BoneIndex, out int limb)) sums[a.VertexIndex, limb] += a.Weight;
            }

            OgreVertexBuffer? nb = null;
            OgreVertexElement? ne = data.Find(OgreVertexSemantic.Normal) is { Type: OgreVertexElementType.Float3 } found && data.Buffers.TryGetValue(found.Source, out nb) ? found : null;
            var points = new Points { Positions = pb, Position = pe, Normals = nb, Normal = ne, From = new Vector3[count], Share = new Shares[count], Hangs = new bool[count], First = first };
            for (int v = 0; v < count; v++)
            {
                points.From[v] = ChestMorph.Read(pb, pe, v);
                float all = sums[v, 0];
                if (all <= 0) continue;

                float Part(int limb) => sums[v, limb] / all;
                points.Hangs[v] = true;
                points.Share[v] = new Shares(Part(1) + Part(2), Whole(Part(1)), Whole(Part(2)), Whole(Part(3)), Whole(Part(4)), head ? Smooth(Part(5)) : 0);
            }

            return points;
        }
    }

    /// <summary>An eyeball, the teeth or a horn go as one piece: by the mean of where the head's rule would take their points. Only a piece that hangs on the head.</summary>
    private static Dictionary<int, Vector3> Shifts(List<Points> blocks, HeadRule.Pieces pieces, HeadRule.Setup head)
    {
        var sum = new Dictionary<int, (Vector3 Way, float Head, int Count)>();
        foreach (Points block in blocks)
            for (int v = 0; v < block.From.Length; v++)
                if (pieces.Of(block.First + v) is int piece and >= 0)
                {
                    (Vector3 way, float held, int n) = sum.GetValueOrDefault(piece);
                    sum[piece] = (way + block.Share[v].Lifted * (head.MapPiece(block.From[v]) - block.From[v]), held + block.Share[v].Head, n + 1);
                }

        return sum.Where(static s => s.Value.Head > 0.5f * s.Value.Count).ToDictionary(static s => s.Key, static s => s.Value.Way / s.Value.Count);
    }

    /// <summary>Where one point's surroundings go: by the head's rule or with their piece, with their horn, and by the body's rules.</summary>
    private readonly struct Way(Setup setup, Shares share, Vector3? shift, HornRule.Sized? horn)
    {
        internal Vector3 Head(Vector3 at) => shift is { } all ? at + all : share.Head > 0 ? at + share.Lifted * (setup.Head!.Map(at) - at) : at;

        internal Vector3 Whole(Vector3 at)
        {
            at = Head(at);
            if (horn is { } sized) at = sized.Map(at);
            return share.Head < 1 ? setup.Body(at, share) : at;
        }
    }

    private static Way Whither(Points block, int v, Setup setup, HeadRule.Pieces? pieces, Dictionary<int, Vector3>? shifts, HornRule.Sized[]? horns, HornRule.Found? found)
    {
        int piece = pieces is null ? -1 : pieces.Of(block.First + v);
        return new Way(setup, block.Share[v], piece >= 0 && shifts is not null && shifts.TryGetValue(piece, out Vector3 shift) ? shift : null,
            piece >= 0 && horns is not null && found!.OfPiece.TryGetValue(piece, out int horn) ? horns[horn] : null);
    }

    private static int Move(Points block, Setup setup, HeadRule.Pieces? pieces, Dictionary<int, Vector3>? shifts, HornRule.Sized[]? horns, HornRule.Found? found)
    {
        int moved = 0;
        for (int v = 0; v < block.From.Length; v++)
        {
            if (!block.Hangs[v]) continue;

            Vector3 p = block.From[v];
            Way way = Whither(block, v, setup, pieces, shifts, horns, found);
            Vector3 to = way.Whole(p);
            if ((to - p).LengthSquared() < 1e-12f) continue;

            if (block.Normal is { } ne && block.Normals is { } nb && TrunkMove.Turned(way.Whole, p, ChestMorph.Read(nb, ne, v), out Vector3 normal)) ChestMorph.Write(nb, ne, v, normal);
            ChestMorph.Write(block.Positions, block.Position, v, to);
            moved++;
        }

        return moved;
    }
}
