using System.Collections.Concurrent;
using System.Numerics;
using System.Reflection;
using HarmonyLib;
using Meitou.Data.Characters;
using Meitou.Data.Ogre;

namespace MeitouChildrenOfKenshi;

/// <summary>
/// A girl's flat chest before puberty (design/look.md 1.1, 3.5, 5; moved from the patch's file of the same name). Sizing the breast
/// bones cannot do it: their vertices are a mound in the mesh's bind shape, and any scale leaves a mound or a point. So the mesh
/// itself is edited, on a copy, by <see cref="ChestBake"/>: one marked bulge on the <c>L Boob</c> bone carries the strength, and a
/// prefix on the engine's <c>OgreMeshBulge.Apply</c> does this instead of a bulge:
/// <list type="number">
/// <item>the chest is read in cylinder coordinates about the trunk's axis (angle round the body, height, radius);</item>
/// <item>one smooth radius surface, even left to right, is laid over the front of the ribcage as an envelope of the chest round the
/// breasts: the dips between and under the breasts count little, so the surface is the ribcage, not a hollow;</item>
/// <item>the breast vertices move onto it radially by the strength, and the dips round them rise to it; nothing outside a breast is
/// pushed in;</item>
/// <item>the moved vertices' normals are taken again from the faces, so the shading is the new surface's;</item>
/// <item>the breast bones' weights go to the chest bone by the strength (a baked delta cannot carry that part, see <see cref="ChestBake"/>).</item>
/// </list>
/// Display only, nothing is shipped or written: the game's own mesh is read as the engine reads it.
/// </summary>
internal static class ChestMorph
{
    /// <summary>The mark: a stretch no real bulge has. The bulge's push is the strength.</summary>
    internal static readonly Vector3 Mark = new(0.731f, 0.519f, 0.377f);

    internal const string Bone = "L Boob";

    /// <summary>The marked bulge for a look layer (the layer's strength scales the push).</summary>
    internal static LookBulge Marker => new(Bone, Vector3.Zero, 1.6f, 1f) { Stretch = Mark };

    /// <summary>
    /// The bust's own clock, not the stature's (moved from the patch): mean ages of breast stages B2 to B5 (Marshall and Tanner 1969,
    /// as recalled: 11.15, 12.15, 13.11, 15.33; not re-read), and how far along each stage is taken to be (judgement: 0.15, 0.40,
    /// 0.70, 1). Nothing before 9.5.
    /// </summary>
    private static readonly (double Age, double Share)[] BustTable = [(9.5, 0), (11.15, 0.15), (12.15, 0.40), (13.11, 0.70), (15.33, 1)];

    /// <summary>How far the bust has come at an age, 0 to 1.</summary>
    internal static double Bust(double age)
    {
        if (age <= BustTable[0].Age) return 0;
        for (int i = 1; i < BustTable.Length; i++)
            if (age <= BustTable[i].Age)
                return BustTable[i - 1].Share + (BustTable[i].Share - BustTable[i - 1].Share) * (age - BustTable[i - 1].Age) / (BustTable[i].Age - BustTable[i - 1].Age);
        return 1;
    }

    /// <summary>The strength at an age: 1 (flat) until the bust starts, 0 once it is grown.</summary>
    internal static double Strength(double age) => 1 - Bust(age);

    /// <summary>What the rig says about a marked mesh's bones (mesh bone indices are the rig's handles): the breasts, the arms, the mid line.</summary>
    internal sealed record Bones(int Left, int Right, int[] Arms, float MidX);

    /// <summary>By the marked bulge's centre (the left breast bone's bind position), filled where the engine places bulges (<see cref="PlaceHook"/>).</summary>
    internal static readonly ConcurrentDictionary<Vector3, Bones> Rigs = new();

    // Shares of the breast patch's height: how far above and below it the chest is read, and how far round it the dips rise.
    private const float Top = 0.5f, Bottom = 0.35f, Reach = 0.3f;
    /// <summary>The weight of a point under the surface in the fit: low, so the surface rides the ribcage.</summary>
    private const double Low = 0.12;

    internal static int Flatten(OgreMesh mesh, Vector3 left, float strength)
    {
        float s = Math.Clamp(strength, 0f, 1f);
        if (s <= 0 || !Rigs.TryGetValue(left, out var bones)) return 0;

        int moved = 0;
        if (mesh.SharedVertexData is { } shared)
            moved += Block(shared, mesh.BoneAssignments, [.. mesh.SubMeshes.Where(m => m.UseSharedVertices).Select(m => m.Indices.Indices)], bones, s);
        foreach (var sub in mesh.SubMeshes)
            if (!sub.UseSharedVertices && sub.VertexData is { } own) moved += Block(own, sub.BoneAssignments, [sub.Indices.Indices], bones, s);
        return moved;
    }

    private static Vector3 Read(OgreVertexBuffer b, OgreVertexElement e, int v)
    {
        var span = b.Data.AsSpan(v * b.VertexSize + e.Offset, 12);
        return new Vector3(BitConverter.ToSingle(span), BitConverter.ToSingle(span[4..]), BitConverter.ToSingle(span[8..]));
    }

    private static void Write(OgreVertexBuffer b, OgreVertexElement e, int v, Vector3 value)
    {
        var span = b.Data.AsSpan(v * b.VertexSize + e.Offset, 12);
        BitConverter.TryWriteBytes(span, value.X);
        BitConverter.TryWriteBytes(span[4..], value.Y);
        BitConverter.TryWriteBytes(span[8..], value.Z);
    }

    private static double[] Basis(double a, double y) => [1, y, y * y, a * a, a * a * y, a * a * a * a];

    private static int Block(OgreVertexData data, List<OgreBoneAssignment> weights, uint[][] faces, Bones bones, float s)
    {
        if (weights.Count == 0) return 0;
        if (data.Find(OgreVertexSemantic.Position) is not { Type: OgreVertexElementType.Float3 } pe || !data.Buffers.TryGetValue(pe.Source, out var pb)) return 0;

        int count = (int)data.VertexCount;
        var pos = new Vector3[count];
        for (int v = 0; v < count; v++) pos[v] = Read(pb, pe, v);

        // per vertex: the breast bones' weight, and whether an arm holds it most
        var wb = new float[count];
        var top = new float[count];
        var arm = new bool[count];
        var other = new Dictionary<ushort, float>();
        foreach (var a in weights)
        {
            if (a.VertexIndex >= count || a.Weight <= 0) continue;
            int v = (int)a.VertexIndex;
            if (a.BoneIndex == bones.Left || a.BoneIndex == bones.Right) wb[v] += a.Weight;
            if (a.Weight > top[v]) { top[v] = a.Weight; arm[v] = Array.IndexOf(bones.Arms, a.BoneIndex) >= 0; }
        }

        float yMin = float.MaxValue, yMax = float.MinValue;
        int patchCount = 0;
        for (int v = 0; v < count; v++)
            if (wb[v] > 0) { patchCount++; yMin = Math.Min(yMin, pos[v].Y); yMax = Math.Max(yMax, pos[v].Y); }
        if (patchCount < 8) return 0;

        // the chest bone: the strongest other bone on the breasts' vertices
        foreach (var a in weights)
            if (a.VertexIndex < count && wb[a.VertexIndex] > 0 && a.BoneIndex != bones.Left && a.BoneIndex != bones.Right)
                other[a.BoneIndex] = other.GetValueOrDefault(a.BoneIndex) + a.Weight;
        if (other.Count == 0) return 0;
        ushort chest = other.MaxBy(p => p.Value).Key;

        float height = yMax - yMin, cy = 0;
        for (int v = 0; v < count; v++) if (wb[v] > 0) cy += pos[v].Y / patchCount;
        float y0 = yMin - Bottom * height, y1 = yMax + Top * height, x0 = bones.MidX;

        // the trunk's axis: mid way front to back of the band round the breasts
        float zLo = float.MaxValue, zHi = float.MinValue;
        var band = new bool[count];
        for (int v = 0; v < count; v++)
        {
            band[v] = !arm[v] && pos[v].Y > y0 && pos[v].Y < y1;
            if (band[v] && wb[v] <= 0) { zLo = Math.Min(zLo, pos[v].Z); zHi = Math.Max(zHi, pos[v].Z); }
        }

        if (zLo > zHi) return 0;
        float z0 = 0.5f * (zLo + zHi);
        var ang = new float[count];
        var rad = new float[count];
        float aMax = 0, patchRad = 0;
        for (int v = 0; v < count; v++)
        {
            float dx = pos[v].X - x0, dz = pos[v].Z - z0;
            ang[v] = MathF.Atan2(dx, dz);
            rad[v] = MathF.Sqrt(dx * dx + dz * dz);
            if (wb[v] > 0) { aMax = Math.Max(aMax, Math.Abs(ang[v])); patchRad += rad[v] / patchCount; }
        }

        var front = new List<int>();
        var patch = new List<int>();
        var fit = new List<(double[] F, double R)>();
        for (int v = 0; v < count; v++)
        {
            if (wb[v] > 0) patch.Add(v);
            if (!band[v] || Math.Abs(ang[v]) >= aMax + 0.35f) continue;
            front.Add(v);
            if (wb[v] < 0.05f) fit.Add((Basis(ang[v], pos[v].Y - cy), rad[v]));
        }

        if (fit.Count < 24) return 0;

        // the envelope: least squares again and again, a point under the surface counting little
        var w = new double[fit.Count];
        Array.Fill(w, 1.0);
        double[]? q = null;
        for (int round = 0; round < 12; round++)
        {
            if (Solve(fit, w) is not { } next) break;
            q = next;
            for (int i = 0; i < fit.Count; i++) w[i] = fit[i].R - Dot(fit[i].F, q) >= 0 ? 1.0 : Low;
        }

        if (q is null) return 0;

        float reach = Reach * height;
        var targets = new Dictionary<int, float>(front.Count);
        foreach (int v in front) targets[v] = (float)Dot(Basis(ang[v], pos[v].Y - cy), q);

        // In between (s under 1) the bust is not the grown mound pressed flat: it is a small mound round the apex that widens as it rises (a bud
        // first, the full footprint only when grown). g = 1 - s is how far it has come; keep[v] is the share of the grown mound's height a vertex
        // has at g: all of it inside the footprint so far, none outside, the footprint's edge going from 0.2 of the patch's reach to all of it.
        float g = 1 - s;
        var keep = new Dictionary<int, float>();
        if (g > 0)
            foreach (int sign in new[] { 1, -1 })
            {
                int apex = -1;
                float high = float.MinValue;
                foreach (int p in patch)
                    if (Math.Sign(pos[p].X - x0) == sign && targets.TryGetValue(p, out float tp) && rad[p] - tp > high) { high = rad[p] - tp; apex = p; }
                if (apex < 0) continue;

                float far = 1e-6f;
                var dist = new Dictionary<int, float>();
                foreach (int p in patch)
                {
                    if (Math.Sign(pos[p].X - x0) != sign) continue;
                    float da = (ang[p] - ang[apex]) * patchRad, dy = pos[p].Y - pos[apex].Y;
                    far = Math.Max(far, dist[p] = MathF.Sqrt(da * da + dy * dy));
                }

                float inner = 0.2f + 0.8f * g;
                foreach (var (p, d) in dist) keep[p] = 1 - Smooth(Math.Clamp((d / far - inner) / 0.45f, 0f, 1f));
            }

        var share = new float[count];   // how far each vertex went to the surface, 0 to 1
        int moved = 0;
        foreach (int v in front)
        {
            float target = targets[v];
            float t = wb[v] > 0 ? Smooth(Math.Min(1f, wb[v] / 0.2f)) : 0f;
            if (target > rad[v])
            {
                // a dip: it rises by how near a breast it is (measured along the surface)
                float near = float.MaxValue;
                foreach (int p in patch)
                {
                    float da = (ang[v] - ang[p]) * patchRad, dy = pos[v].Y - pos[p].Y;
                    near = Math.Min(near, da * da + dy * dy);
                }

                t = Math.Max(t, Smooth(Math.Clamp(1 - MathF.Sqrt(near) / reach, 0f, 1f)));
                // nothing moves OUT at the sides: a rise counts fully within 60 degrees of straight ahead and not at all beyond 80 (else the fit's
                // reach round the flank widens the chest: measured on the bench, +23% chest breadth)
                t *= Smooth(Math.Clamp((MathF.Cos(ang[v]) - 0.17f) / 0.33f, 0f, 1f));
            }

            if (t <= 0) continue;

            float by = target > rad[v] ? s : 1 - g * keep.GetValueOrDefault(v, 1f);
            float r = rad[v] + by * t * (target - rad[v]);
            var to = new Vector3(x0 + r * MathF.Sin(ang[v]), pos[v].Y, z0 + r * MathF.Cos(ang[v]));
            if (to == pos[v]) continue;

            pos[v] = to;
            share[v] = by * t;
            Write(pb, pe, v, to);
            moved++;
        }

        if (moved > 0) Normals(data, pos, faces, share);

        // the breast bones let go by the strength: their weight goes to the chest bone
        var add = new Dictionary<uint, float>();
        var kept = new List<OgreBoneAssignment>(weights.Count);
        foreach (var a in weights)
        {
            if (a.BoneIndex != bones.Left && a.BoneIndex != bones.Right) { kept.Add(a); continue; }
            float stay = a.Weight * (1 - s);
            add[a.VertexIndex] = add.GetValueOrDefault(a.VertexIndex) + a.Weight - stay;
            if (stay > 1e-5f) kept.Add(a with { Weight = stay });
        }

        for (int k = 0; k < kept.Count; k++)
            if (kept[k].BoneIndex == chest && add.Remove(kept[k].VertexIndex, out float more)) kept[k] = kept[k] with { Weight = kept[k].Weight + more };
        foreach (var (v, more) in add) kept.Add(new OgreBoneAssignment(v, chest, more));
        weights.Clear();
        weights.AddRange(kept);
        return moved;
    }

    /// <summary>
    /// The moved vertices' normals from the faces round them (area weighted, vertices at one place counted as one so a texture seam stays smooth),
    /// eased in by how far the vertex moved so the rim keeps the mesh's own.
    /// </summary>
    private static void Normals(OgreVertexData data, Vector3[] pos, uint[][] faces, float[] share)
    {
        if (data.Find(OgreVertexSemantic.Normal) is not { Type: OgreVertexElementType.Float3 } ne || !data.Buffers.TryGetValue(ne.Source, out var nb)) return;

        var place = new Dictionary<(int, int, int), int>();
        var group = new int[pos.Length];
        for (int v = 0; v < pos.Length; v++)
        {
            var key = ((int)MathF.Round(pos[v].X * 2000), (int)MathF.Round(pos[v].Y * 2000), (int)MathF.Round(pos[v].Z * 2000));
            if (!place.TryGetValue(key, out int g)) place[key] = g = place.Count;
            group[v] = g;
        }

        var sum = new Vector3[place.Count];
        foreach (var list in faces)
            for (int i = 0; i + 2 < list.Length; i += 3)
            {
                uint a = list[i], b = list[i + 1], c = list[i + 2];
                if (a >= pos.Length || b >= pos.Length || c >= pos.Length) continue;
                var n = Vector3.Cross(pos[b] - pos[a], pos[c] - pos[a]);
                sum[group[a]] += n;
                sum[group[b]] += n;
                sum[group[c]] += n;
            }

        for (int v = 0; v < pos.Length; v++)
        {
            if (share[v] <= 0 || sum[group[v]].LengthSquared() < 1e-12f) continue;
            var now = Vector3.Lerp(Read(nb, ne, v), Vector3.Normalize(sum[group[v]]), Math.Min(1f, 4 * share[v]));
            if (now.LengthSquared() > 1e-8f) Write(nb, ne, v, Vector3.Normalize(now));
        }
    }

    private static double Dot(double[] a, double[] b)
    {
        double d = 0;
        for (int i = 0; i < a.Length; i++) d += a[i] * b[i];
        return d;
    }

    private static float Smooth(float t) => t * t * (3 - 2 * t);

    /// <summary>Weighted least squares of the radius over the basis; null when the points do not fix it.</summary>
    private static double[]? Solve(List<(double[] F, double R)> pts, double[] w)
    {
        var m = new double[6, 7];
        for (int i = 0; i < pts.Count; i++)
        {
            var (f, z) = pts[i];
            for (int r = 0; r < 6; r++)
            {
                for (int k = 0; k < 6; k++) m[r, k] += w[i] * f[r] * f[k];
                m[r, 6] += w[i] * f[r] * z;
            }
        }

        for (int col = 0; col < 6; col++)
        {
            int pivot = col;
            for (int r = col + 1; r < 6; r++) if (Math.Abs(m[r, col]) > Math.Abs(m[pivot, col])) pivot = r;
            if (Math.Abs(m[pivot, col]) < 1e-9) return null;
            for (int k = 0; k < 7; k++) (m[col, k], m[pivot, k]) = (m[pivot, k], m[col, k]);
            for (int r = 0; r < 6; r++)
            {
                if (r == col) continue;
                double factor = m[r, col] / m[col, col];
                for (int k = col; k < 7; k++) m[r, k] -= factor * m[col, k];
            }
        }

        var q = new double[6];
        for (int r = 0; r < 6; r++) q[r] = m[r, 6] / m[r, r];
        return q.All(double.IsFinite) ? q : null;
    }

    /// <summary>The marked bulge is the chest morph, not a bulge: does it and skips the engine's own.</summary>
    [HarmonyPatch]
    internal static class ApplyHook
    {
        internal const string Member = "OgreMeshBulge.Apply";

        private static MethodBase? _target;

        internal static bool Find()
        {
            _target = AccessTools.Method(typeof(OgreMeshBulge), "Apply", [typeof(OgreMesh), typeof(MeshBulge)]);
            return _target is MethodInfo found && found.ReturnType == typeof(int);
        }

        private static bool Prepare() => _target is not null;

        private static MethodBase TargetMethod() => _target!;

        private static bool Prefix(OgreMesh mesh, MeshBulge bulge, ref int __result)
        {
            if (bulge.Stretch != Mark) return true;

            // A fault moves nothing: the engine's own bulge in its place would be a bump on the chest.
            __result = 0;
            try
            {
                __result = Flatten(mesh, bulge.Centre, bulge.Push);
            }
            catch (Exception e)
            {
                ChestBake.Fault(Member, e);
            }

            return false;
        }
    }

    /// <summary>
    /// Where the engine places a look's bulges on a rig (the internal <c>MeshEdits.Place</c>): for a marked look, the rig's handles of
    /// the breast and arm bones are noted under the marker's centre, because a mesh names its bones only by those handles.
    /// </summary>
    [HarmonyPatch]
    internal static class PlaceHook
    {
        internal const string Member = "MeshEdits.Place";

        private static MethodBase? _target;

        internal static bool Find()
        {
            _target = ChestBake.Renderer("MeshEdits") is { } edits
                ? AccessTools.Method(edits, "Place", [typeof(IReadOnlyList<LookBulge>), typeof(SkeletonRig)])
                : null;
            return _target is MethodInfo found && found.ReturnType == typeof(MeshBulge[]);
        }

        private static bool Prepare() => _target is not null;

        private static MethodBase TargetMethod() => _target!;

        private static void Postfix(SkeletonRig rig, MeshBulge[]? __result)
        {
            if (__result is null) return;

            try
            {
                foreach (MeshBulge b in __result)
                {
                    if (b.Stretch != Mark || Rigs.ContainsKey(b.Centre)) continue;
                    if (rig.Handle(Bone) is not { } left || rig.Handle("R Boob") is not { } right) continue;

                    int[] arms = [.. new[] { "Bip01 L UpperArm", "Bip01 R UpperArm", "Bip01 L Forearm", "Bip01 R Forearm" }.Select(rig.Handle).OfType<int>()];
                    Rigs[b.Centre] = new Bones(left, right, arms, 0.5f * (rig.BindPosition[left].X + rig.BindPosition[right].X));
                }
            }
            catch (Exception e)
            {
                ChestBake.Fault(Member, e);
            }
        }
    }
}
