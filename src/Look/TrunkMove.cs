using System.Numerics;
using Meitou.Data.Ogre;

namespace MeitouChildrenOfKenshi;

/// <summary>
/// The one move of a girl's trunk (design/look.md 3.5, "The move"; V163 to V170 of research/decisions-sitting-bodies-2026-12-25.md): it takes
/// the grown woman's mesh, which every girl is drawn with, to the body a girl of her age should have. Its parts are marked items of the look:
/// the chest's marker (<see cref="ChestMorph.Marker"/>, how flat the bust still is), "trunk" and "trunk flank" (<c>gen/look.json</c>, on the
/// clock of <c>PubDown</c>). An item is known by its stretch and says nothing but its strength by its push. The tables are worked out on the
/// bench (<c>gen/gen_trunk_cs.py</c>, <c>gen/trunk-move.json</c>), whose move this follows line by line, and are the same for the body and
/// for every part bound to its skeleton:
/// <list type="number">
/// <item>in the chest's front, along each ray from the trunk's axis: a point at or under the grown body's surface goes to the smooth base
/// under the bust plus the bust's share of its height over the base; a point between the body and a sheet drawn tight over the grown
/// bust keeps <see cref="Eps"/> of its distance to the body; a point beyond the sheet keeps its distance to the sheet;</item>
/// <item>at each level between hip joint and neck joint: breadth, front depth and back depth scaled about the section's middle, as far
/// out as the grown body's own outline; a point beyond the outline moves with the outline and is not stretched;</item>
/// <item>arms do not move, by bone weight, down to the fingers and the collar bones.</item>
/// </list>
/// Normals: each moved point's own normal is carried through the move (two tangents mapped), so a garment's hard edges stay; where the
/// bust is laid flat the normals are taken again from the faces (<see cref="ChestMorph.Normals"/>).
/// </summary>
internal static class TrunkMove
{
    /// <summary>The share of its distance to the body a point between the body and the sheet keeps when the bust is flat (V169).</summary>
    internal const float Eps = 0.15f;

    /// <summary>The names of the two items in <c>gen/look.json</c>.</summary>
    internal const string Trunk = "trunk", Flank = "trunk flank";

    /// <summary>One item of the move for one mesh family: its mark, the radius whose box holds what it can move, and its lines by level
    /// (logarithms of the factors at full strength; empty: it leaves that line alone).</summary>
    internal sealed record Part(string Name, Vector3 Stretch, float Radius, float[] Side, float[] Front, float[] Back);

    /// <summary>One mesh family's tables: the chest's grids (rows by height, columns by angle from straight ahead) and the levels' lines.</summary>
    internal sealed record Family(float X0, float Zax, float Tm, int Nh, float Y0, float Y1, int Ny, float Dmax,
        float[] Base, float[] H, float[] Sheet, float[] Dist, float[] Region, float Yt, float Yn, float[] W, float[] Zf, float[] Zb, float[] Zc,
        Part Trunk, Part Flank);

    /// <summary>
    /// Whether a girl is given the move: only while the chest's hooks and the bones' are both in place (V170, V182). Without the first nothing
    /// could move her mesh; without the second her breast bones could not be tied to the chest bone (<see cref="BoneFactors.BreastTie"/>), and
    /// the move without the tie draws hollows. She is given the five trunk pushes and no tie instead.
    /// </summary>
    internal static bool Available => ChestBake.Available && BoneFactors.Available;

    /// <summary>The mark and the radius of an item of the move for a mesh family.</summary>
    internal static Part PartOf(string name, bool shek)
    {
        Family family = TrunkMoveData.Families[shek ? 1 : 0];
        return name == Trunk ? family.Trunk : name == Flank ? family.Flank : throw new ArgumentException($"no item '{name}' of the trunk move", nameof(name));
    }

    /// <summary>Every mark: the chest's, and each item of each family.</summary>
    internal static readonly IReadOnlyList<Vector3> Marks = [ChestMorph.Mark, .. TrunkMoveData.Families.SelectMany(static f => new[] { f.Trunk.Stretch, f.Flank.Stretch })];

    internal static bool IsMarked(Vector3 stretch)
    {
        foreach (Vector3 mark in Marks)
            if (stretch == mark) return true;
        return false;
    }

    /// <summary>What a set of marked items asks for: the family, the three lines' factors by level, and how far the bust has come.</summary>
    internal readonly struct Setup(Family f, float[] sx, float[] sf, float[] sb, float g)
    {
        internal readonly Family F = f;
        internal readonly float[] Sx = sx, Sf = sf, Sb = sb;
        internal readonly float G = g;
    }

    /// <summary>
    /// The set's strengths are the pushes as they reach the bake: the item's own times its layer's strength. They are read from the raw bulge;
    /// a prepared one (<c>OgreMeshBulge.Prepare</c>) caps them. Choice: a set with the chest's marker alone is taken as the human family's.
    /// No child has one (<c>PubDown</c> ends after the bust's clock), and the marker is one for both families.
    /// </summary>
    internal static Setup For(IEnumerable<MeshBulge> marked)
    {
        Family family = TrunkMoveData.Families[0];
        float trunk = 0, flank = 0, chest = 0;
        foreach (MeshBulge b in marked)
        {
            if (b.Stretch == ChestMorph.Mark) chest += b.Push;
            foreach (Family f in TrunkMoveData.Families)
            {
                if (b.Stretch == f.Trunk.Stretch) (family, trunk) = (f, trunk + b.Push);
                else if (b.Stretch == f.Flank.Stretch) (family, flank) = (f, flank + b.Push);
            }
        }

        float[] Factors(float[] t, float[] fl)
        {
            var line = new float[t.Length];
            for (int i = 0; i < line.Length; i++) line[i] = MathF.Exp(trunk * t[i] + (fl.Length > 0 ? flank * fl[i] : 0));
            return line;
        }

        return new Setup(family, Factors(family.Trunk.Side, family.Flank.Side), Factors(family.Trunk.Front, family.Flank.Front),
            Factors(family.Trunk.Back, family.Flank.Back), 1f - Math.Clamp(chest, 0f, 1f));
    }

    private static float Smooth(float t) => t * t * (3 - 2 * t);

    private static float Level(float[] line, float u)
    {
        float x = Math.Clamp((u - TrunkMoveData.Level0) / TrunkMoveData.LevelStep, 0f, line.Length - 1);
        int i = Math.Min((int)x, line.Length - 2);
        return line[i] + (line[i + 1] - line[i]) * (x - i);
    }

    /// <summary>Where a bind point of the whole trunk goes; <paramref name="flat"/>: how far the bust was laid flat there, 0 to 1.</summary>
    internal static Vector3 Map(in Setup s, Vector3 p, out float flat)
    {
        Family f = s.F;
        flat = 0;
        float dx = p.X - f.X0, dz = p.Z - f.Zax;
        if (dz > 0 && p.Y > f.Y0 && p.Y < f.Y1)
        {
            float ang = MathF.Atan2(dx, dz), ta = MathF.Abs(ang);
            if (ta < f.Tm)
            {
                float fa = ta / f.Tm * (f.Nh - 1), fb = (p.Y - f.Y0) / (f.Y1 - f.Y0) * (f.Ny - 1);
                int i = Math.Clamp((int)fa, 0, f.Nh - 2), j = Math.Clamp((int)fb, 0, f.Ny - 2);
                float a = fa - i, b = fb - j;
                int at = j * f.Nh + i;
                float Read(float[] t) => (t[at] * (1 - a) + t[at + 1] * a) * (1 - b) + (t[at + f.Nh] * (1 - a) + t[at + f.Nh + 1] * a) * b;

                float ground = Read(f.Base), h = Read(f.H), sheet = MathF.Max(Read(f.Sheet), h), region = Read(f.Region);

                // The bust's share of its grown height here: a bud round the apex first, the whole footprint when grown (V168).
                float inner = 0.2f + 0.8f * s.G + (f.Dmax - 1) * Smooth(Math.Clamp((s.G - 0.7f) / 0.3f, 0f, 1f));
                float m = s.G * (1 - Smooth(Math.Clamp((Read(f.Dist) - inner) / 0.45f, 0f, 1f))), c = Eps + (1 - Eps) * m;
                float rad = MathF.Sqrt(dx * dx + dz * dz), rho = rad - ground;
                float to = rho <= h ? m * rho : rho <= sheet ? m * h + c * (rho - h) : m * h + c * (sheet - h) + rho - sheet;
                float r = rad + region * (ground + to - rad);
                p = new Vector3(f.X0 + r * MathF.Sin(ang), p.Y, f.Zax + r * MathF.Cos(ang));
                flat = region * (1 - m);
            }
        }

        float u = (p.Y - f.Yt) / (f.Yn - f.Yt);
        float w = Level(f.W, u), zf = Level(f.Zf, u), zb = Level(f.Zb, u), zc = Level(f.Zc, u);
        float ax = MathF.Abs(p.X - f.X0), inX = MathF.Min(ax, w);
        float x = f.X0 + MathF.Sign(p.X - f.X0) * (Level(s.Sx, u) * inX + ax - inX);
        float d = p.Z - zc, z;
        if (d >= 0)
        {
            float inZ = MathF.Min(d, zf - zc);
            z = zc + Level(s.Sf, u) * inZ + d - inZ;
        }
        else
        {
            float inZ = MathF.Min(-d, zc - zb);
            z = zc - (Level(s.Sb, u) * inZ - d - inZ);
        }

        return new Vector3(x, p.Y, z);
    }

    /// <summary>
    /// The move on a mesh as the engine read it, with every marked item of a set. Returns how many points moved.
    /// Throws when nobody noted the rig (<see cref="ChestMorph.PlaceHook"/>): a girl's part without the move is a fault to be counted.
    /// </summary>
    internal static int Apply(OgreMesh mesh, IReadOnlyCollection<MeshBulge> marked)
    {
        if (marked.Count == 0) return 0;

        ChestMorph.Bones bones = ChestMorph.BonesOf(marked);

        Setup s = For(marked);
        int moved = 0;
        if (mesh.SharedVertexData is { } shared)
            moved += Block(shared, mesh.BoneAssignments, [.. mesh.SubMeshes.Where(m => m.UseSharedVertices).Select(m => m.Indices.Indices)], bones, s);
        foreach (var sub in mesh.SubMeshes)
            if (!sub.UseSharedVertices && sub.VertexData is { } own) moved += Block(own, sub.BoneAssignments, [sub.Indices.Indices], bones, s);
        return moved;
    }

    private static int Block(OgreVertexData data, List<OgreBoneAssignment> weights, uint[][] faces, ChestMorph.Bones bones, in Setup s)
    {
        if (weights.Count == 0) return 0;
        if (data.Find(OgreVertexSemantic.Position) is not { Type: OgreVertexElementType.Float3 } pe || !data.Buffers.TryGetValue(pe.Source, out var pb)) return 0;

        int count = (int)data.VertexCount;
        var arm = new float[count];
        var all = new float[count];
        foreach (var a in weights)
        {
            if (a.VertexIndex >= count || a.Weight <= 0) continue;
            all[a.VertexIndex] += a.Weight;
            if (Array.IndexOf(bones.Arms, (int)a.BoneIndex) >= 0) arm[a.VertexIndex] += a.Weight;
        }

        OgreVertexBuffer? nb = null;
        OgreVertexElement? ne = data.Find(OgreVertexSemantic.Normal) is { Type: OgreVertexElementType.Float3 } found && data.Buffers.TryGetValue(found.Source, out nb) ? found : null;

        var pos = new Vector3[count];
        var share = new float[count];
        int moved = 0;
        bool anyFlat = false;
        for (int v = 0; v < count; v++)
        {
            Vector3 p = pos[v] = ChestMorph.Read(pb, pe, v);
            if (all[v] <= 0) continue;

            float trunk = 1 - Smooth(Math.Clamp(arm[v] / all[v], 0f, 1f));
            if (trunk <= 0) continue;

            Vector3 to = p + trunk * (Map(s, p, out float flat) - p);
            if ((to - p).LengthSquared() < 1e-12f) continue;

            Setup setup = s;
            if (ne is not null && nb is not null && Turned(q => Moved(setup, q, trunk), p, ChestMorph.Read(nb, ne, v), out Vector3 normal)) ChestMorph.Write(nb, ne, v, normal);

            pos[v] = to;
            share[v] = flat * trunk;
            anyFlat |= share[v] > 0;
            ChestMorph.Write(pb, pe, v, to);
            moved++;
        }

        if (anyFlat) ChestMorph.Normals(data, pos, faces, share);
        return moved;
    }

    /// <summary>The point's own normal through the move: two tangents of the surface, mapped; their cross is the new normal. False where it
    /// has none, or where the move folds the tangents on one another.</summary>
    internal static bool Turned(Func<Vector3, Vector3> move, Vector3 p, Vector3 n, out Vector3 normal)
    {
        const float Step = 0.01f;
        normal = n;
        if (n.LengthSquared() <= 1e-8f) return false;

        n = Vector3.Normalize(n);
        Vector3 t1 = Vector3.Normalize(Vector3.Cross(n, MathF.Abs(n.Y) < 0.9f ? Vector3.UnitY : Vector3.UnitX)), t2 = Vector3.Cross(n, t1);
        Vector3 cross = Vector3.Cross(move(p + Step * t1) - move(p - Step * t1), move(p + Step * t2) - move(p - Step * t2));
        if (cross.LengthSquared() <= 1e-4f * (4 * Step * Step) * (4 * Step * Step)) return false;

        normal = Vector3.Normalize(cross);
        return true;
    }

    private static Vector3 Moved(in Setup s, Vector3 q, float trunk) => q + trunk * (Map(s, q, out _) - q);
}
