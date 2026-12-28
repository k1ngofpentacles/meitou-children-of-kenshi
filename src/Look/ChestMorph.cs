using System.Collections.Concurrent;
using System.Numerics;
using System.Reflection;
using HarmonyLib;
using Meitou.Data.Characters;
using Meitou.Data.Ogre;

namespace MeitouChildrenOfKenshi;

/// <summary>
/// A girl's flat chest before puberty (design/look.md 1.1, 3.5, 5): the bust's clock, the marked item of the look that carries it, and what
/// the one move of her trunk (<see cref="TrunkMove"/>) takes from the engine. Sizing the breast bones cannot flatten a chest: their
/// vertices are a mound in the mesh's bind shape, and any scale leaves a mound or a point. So the mesh itself is edited, on a copy, by
/// <see cref="ChestBake"/>. Until unit look-16 this file fitted a surface to each mesh at run time, as the patch did; the move's tables,
/// worked out beforehand, took its place (V163, V180). Display only, nothing is shipped or written: the game's own mesh is read as the
/// engine reads it.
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

    /// <summary>What the rig says about a marked mesh's bones (mesh bone indices are the rig's handles): every bone of an arm, from the collar
    /// bone down to the fingers, because the hands hang beside the trunk's levels. For <see cref="GrowthShape"/> each bone of the limbs and the head by the part it
    /// belongs to (1 the left arm from the upper arm down, 2 the right, 3 the left leg, 4 the right, 5 the head), and where the head's bone stands.</summary>
    internal sealed record Bones(int[] Arms, IReadOnlyDictionary<int, int> LimbOf, Vector3 Head);

    /// <summary>By a marked item's centre (its bone's bind position), filled where the engine places bulges (<see cref="PlaceHook"/>).</summary>
    internal static readonly ConcurrentDictionary<Vector3, Bones> Rigs = new();

    /// <summary>The bones of a marked set's rig. Throws when nobody noted it.</summary>
    internal static Bones BonesOf(IEnumerable<MeshBulge> marked)
    {
        foreach (MeshBulge b in marked)
            if (Rigs.TryGetValue(b.Centre, out Bones? bones)) return bones;
        throw new InvalidOperationException("the rig of a marked set was not noted");
    }

    private static readonly string[][] Limbs = [["L UpperArm", "L Forearm", "L Hand", "L Finger"], ["R UpperArm", "R Forearm", "R Hand", "R Finger"], ["L Thigh", "L Calf", "L Foot", "L Toe"], ["R Thigh", "R Calf", "R Foot", "R Toe"]];

    private static Bones? Note(SkeletonRig rig)
    {
        static bool Any(string name, string[] parts) => parts.Any(name.Contains);
        // Without one the rig is none the move knows, and its arms would go with the trunk: the set stays unknown, which counts as a fault.
        int[] arms = [.. rig.ByHandle.Where(static bone => bone is not null && Any(bone.Name, PlaceHook.ArmBones)).Select(static bone => (int)bone!.Handle)];
        if (arms.Length == 0) return null;

        var limbs = new Dictionary<int, int>();
        int head = rig.Handle("Bip01 Head") ?? -1;
        for (int bone = 0; bone < rig.ByHandle.Length; bone++)
        {
            if (rig.ByHandle[bone]?.Name is not { } name) continue;

            for (int limb = 0; limb < Limbs.Length; limb++)
                if (Any(name, Limbs[limb])) limbs[bone] = limb + 1;
            for (int up = bone; up >= 0; up = rig.Parent[up])
                if (up == head) limbs[bone] = 5;
        }

        return new Bones(arms, limbs, head >= 0 ? rig.BindPosition[head] : Vector3.Zero);
    }

    internal static Vector3 Read(OgreVertexBuffer b, OgreVertexElement e, int v)
    {
        var span = b.Data.AsSpan(v * b.VertexSize + e.Offset, 12);
        return new Vector3(BitConverter.ToSingle(span), BitConverter.ToSingle(span[4..]), BitConverter.ToSingle(span[8..]));
    }

    internal static void Write(OgreVertexBuffer b, OgreVertexElement e, int v, Vector3 value)
    {
        var span = b.Data.AsSpan(v * b.VertexSize + e.Offset, 12);
        BitConverter.TryWriteBytes(span, value.X);
        BitConverter.TryWriteBytes(span[4..], value.Y);
        BitConverter.TryWriteBytes(span[8..], value.Z);
    }

    /// <summary>
    /// The moved vertices' normals from the faces round them (area weighted, vertices at one place counted as one so a texture seam stays smooth),
    /// eased in by how far the vertex moved so the rim keeps the mesh's own.
    /// </summary>
    internal static void Normals(OgreVertexData data, Vector3[] pos, uint[][] faces, float[] share)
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

    /// <summary>
    /// A marked bulge is never a bulge: applied by itself it moves nothing. The move is made once for a set, with all of its marked items
    /// (V166; <see cref="ChestBake.Deltas"/>), and the engine's own bulge in its place would be a bump.
    /// </summary>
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

        private static bool Prefix(MeshBulge bulge, ref int __result)
        {
            if (!ChestBake.IsMarked(bulge.Stretch)) return true;

            __result = 0;
            return false;
        }
    }

    /// <summary>
    /// Where the engine places a look's bulges on a rig (the internal <c>MeshEdits.Place</c>): for a marked look, the rig's handles of
    /// the arms' bones are noted under each marked item's centre, because a mesh names its bones only by those handles.
    /// </summary>
    [HarmonyPatch]
    internal static class PlaceHook
    {
        internal const string Member = "MeshEdits.Place";

        internal static readonly string[] ArmBones = ["UpperArm", "Forearm", "Hand", "Finger", "Clavicle"];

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
                    if (!ChestBake.IsMarked(b.Stretch) || Rigs.ContainsKey(b.Centre)) continue;

                    if (Note(rig) is { } bones) Rigs[b.Centre] = bones;
                }
            }
            catch (Exception e)
            {
                ChestBake.Fault(Member, e);
            }
        }
    }
}
