using System.Numerics;
using Meitou.Data;
using Meitou.Data.Characters;
using Meitou.Data.Ogre;
using Meitou.Data.Textures;

namespace MeitouChildrenOfKenshi;

/// <summary>
/// Which parts of a body nobody would miss under a worn piece: the game's own movements are played and body and piece looked at from all sides, without the game's
/// picture. Skin that is seen now with the outer side of cloth close behind it comes through the cloth; skin with none behind it would leave a hole, and so would skin
/// before the inner side of a piece that has one: whoever sees that looks into an open sleeve, where the arm belongs.
/// </summary>
internal static class ClothMeasure
{
    internal const int Regions = (int)BodyRegion.RightFoot + 1, Size = 420;

    /// <summary>How far behind the skin the cloth may lie for the skin to be one that comes through it, in the meshes' units (one is about 10 cm).</summary>
    internal const float Behind = 0.6f;

    /// <summary>The movements, by their records, and how many steps of each.</summary>
    internal static readonly (string Kind, string[] Layers, int Steps)[] Movements =
    [
        (Standing, ["idle_stand_relax"], 1), ("walk", ["walk lower", "walk upper"], 6), ("jog", ["jog lower", "jog upper"], 4), ("run", ["run lower", "run upper"], 6),
        ("sneak", ["crouch walk lower", "crouch walk upper"], 3), ("chair", ["sitting chair"], 1), ("sit", ["sitting idle"], 2), ("crawl", ["crawling move"], 3),
        ("fight", ["mid blow light"], 3), ("mine", ["stonemine"], 3), ("kneel", ["kneeling hostage idle"], 1),
    ];

    private const string Standing = "stand";

    /// <summary>Pixels to a unit of the meshes, and what one pixel covers in square centimetres.</summary>
    private const float Scale = Size / 26f, PixelArea = 100 / (Scale * Scale);
    private static readonly (int Yaw, int Pitch)[] Views = [(0, 10), (45, 10), (90, 10), (135, 10), (180, 10), (225, 10), (270, 10), (315, 10), (0, 40), (90, 40), (180, 40), (270, 40)];

    internal sealed class Shape
    {
        public Vector3[] P = [];
        public int[] T = [];
        public Vector2[] Uv = [];
        public (int Bone, float Weight)[][] W = [];
    }

    /// <summary>A worn piece: its shape, the normal maps it can have, whose alpha cuts holes into it, and whether its inner side is drawn.</summary>
    internal sealed record Piece(Shape Shape, IReadOnlyList<RgbaImage> Holes, bool BothSides);

    /// <summary>In percent of the part's size, by region: the most and the mean of what would be missing and of what comes through now; and the most that would be missing on
    /// somebody who stands, in square centimetres.</summary>
    internal sealed record Found(float[] Missing, float[] MissingMean, float[] Through, float[] ThroughMean, string[] Where, float[] Standing);

    internal static Shape Read(OgreMesh mesh)
    {
        List<Vector3> points = []; List<int> triangles = []; List<Vector2> uvs = []; List<List<(int, float)>> weights = [];
        int shared = -1;
        void Add(OgreVertexData data, IEnumerable<OgreBoneAssignment> bones)
        {
            int at = points.Count;
            Vector3[] p = data.ReadPositions() ?? [];
            points.AddRange(p);
            float[]? uv = data.Find(OgreVertexSemantic.TextureCoordinates) is { } texture ? data.ReadFloats(texture) : null; int wide = uv is null || p.Length == 0 ? 0 : uv.Length / p.Length;
            for (int i = 0; i < p.Length; i++) { uvs.Add(wide < 2 ? default : new(uv![i * wide], uv[i * wide + 1])); weights.Add([]); }
            foreach (OgreBoneAssignment one in bones) weights[at + (int)one.VertexIndex].Add((one.BoneIndex, one.Weight));
        }

        if (mesh.SharedVertexData is { } all) { shared = 0; Add(all, mesh.BoneAssignments); }
        foreach (OgreSubMesh sub in mesh.SubMeshes)
        {
            int at = shared;
            if (!sub.UseSharedVertices) { at = points.Count; Add(sub.VertexData!, sub.BoneAssignments); }
            if (sub.Operation == OgreOperationType.TriangleList) triangles.AddRange(sub.Indices.Indices.Select(i => (int)i + at));
        }

        return new Shape { P = [.. points], T = [.. triangles], Uv = [.. uvs], W = [.. weights.Select(static l => { var k = l.OrderByDescending(static x => x.Item2).Take(4).ToArray(); float sum = k.Sum(static x => x.Item2); return k.Select(x => (x.Item1, x.Item2 / sum)).ToArray(); })] };
    }

    private static Vector3[] Move(Shape shape, Matrix4x4[] bones)
    {
        var moved = new Vector3[shape.P.Length];
        for (int i = 0; i < moved.Length; i++)
        {
            Vector3 v = default;
            foreach ((int bone, float weight) in shape.W[i]) if ((uint)bone < (uint)bones.Length) v += Vector3.Transform(shape.P[i], bones[bone]) * weight;
            moved[i] = v;
        }
        return moved;
    }

    /// <summary>All pieces on one body. <paramref name="regions"/>: the set of regions each triangle of the body touches.</summary>
    internal static Found[] Of(SkeletonRig rig, GameDatabase db, CharacterShapeResult build, Shape body, uint[] regions, IReadOnlyList<Piece> pieces, int threads)
    {
        var size = new double[Regions]; int looks = 0;
        var most = pieces.Select(static _ => new double[Regions]).ToArray(); var sum = pieces.Select(static _ => new double[Regions]).ToArray();
        var through = pieces.Select(static _ => new double[Regions]).ToArray(); var throughSum = pieces.Select(static _ => new double[Regions]).ToArray();
        var where = pieces.Select(static _ => new string[Regions]).ToArray(); var standing = pieces.Select(static _ => new float[Regions]).ToArray();
        var shape = rig.Shape(build.BoneSize, build.PositionalSize, build.MovementScale);
        var bodyZ = new float[Size * Size]; var bodyId = new int[Size * Size];
        using var buffers = new ThreadLocal<float[]>(static () => new float[Size * Size]); using var sides = new ThreadLocal<bool[]>(static () => new bool[Size * Size]);
        foreach ((string kind, string[] layers, int steps) in Movements)
        {
            var defs = layers.Select(l => rig.Layer(db, l)).OfType<LayerDef>().ToArray();
            if (defs.Length != layers.Length) continue;

            for (int step = 0; step < steps; step++)
            {
                var pose = rig.Rent(); var bones = new Matrix4x4[rig.BoneCount];
                pose.Pose(shape, [.. defs.Select(d => new ActiveLayer(d, d.Clip.Length * step / steps, 1))], bones);
                rig.Return(pose);
                Vector3[] skin = Move(body, bones); Vector3 low = new(float.MaxValue), high = new(float.MinValue);
                foreach (Vector3 p in skin) { low = Vector3.Min(low, p); high = Vector3.Max(high, p); }
                var cloth = pieces.Select(p => Move(p.Shape, bones)).ToArray();
                foreach ((int yaw, int pitch) in Views)
                {
                    Matrix4x4 view = Matrix4x4.CreateTranslation(-(low + high) / 2) * Matrix4x4.CreateRotationY(yaw * MathF.PI / 180) * Matrix4x4.CreateRotationX(pitch * MathF.PI / 180);
                    Array.Fill(bodyZ, float.NegativeInfinity); Array.Fill(bodyId, -1);
                    Draw(skin, body, view, bodyZ, bodyId, null, false, null);
                    var bare = new int[Regions];
                    foreach (int t in bodyId) if (t >= 0) for (uint m = regions[t]; m != 0; m &= m - 1) bare[BitOperations.TrailingZeroCount(m)]++;
                    for (int r = 0; r < Regions; r++) size[r] += bare[r];
                    looks++;
                    Parallel.For(0, pieces.Count, new ParallelOptions { MaxDegreeOfParallelism = threads }, i =>
                    {
                        float[] z = buffers.Value!; Array.Fill(z, float.NegativeInfinity); bool[] inner = sides.Value!;
                        Draw(cloth[i], pieces[i].Shape, view, z, null, pieces[i].Holes, pieces[i].BothSides, inner);
                        var hole = new int[Regions]; var comes = new int[Regions];
                        for (int k = 0; k < z.Length; k++)
                        {
                            if (bodyId[k] < 0 || z[k] >= bodyZ[k]) continue;
                            int[] into = bodyZ[k] - z[k] <= Behind && !inner[k] ? comes : hole;
                            for (uint m = regions[bodyId[k]]; m != 0; m &= m - 1) into[BitOperations.TrailingZeroCount(m)]++;
                        }
                        for (int r = 0; r < Regions; r++)
                        {
                            if (kind == Standing) standing[i][r] = Math.Max(standing[i][r], hole[r] * PixelArea);
                            sum[i][r] += hole[r]; throughSum[i][r] += comes[r]; through[i][r] = Math.Max(through[i][r], comes[r]);
                            if (hole[r] > most[i][r]) (most[i][r], where[i][r]) = (hole[r], $"{kind} {step} {yaw}/{pitch}");
                        }
                    });
                }
            }
        }

        float Percent(double pixels, int r) => size[r] > 0 ? (float)(100 * pixels * looks / size[r]) : 100;
        return [.. pieces.Select((_, i) => new Found([.. most[i].Select(Percent)], [.. sum[i].Select((x, r) => Percent(x / looks, r))], [.. through[i].Select(Percent)], [.. throughSum[i].Select((x, r) => Percent(x / looks, r))], where[i], standing[i]))];
    }

    private static void Draw(Vector3[] moved, Shape shape, Matrix4x4 view, float[] z, int[]? id, IReadOnlyList<RgbaImage>? holes, bool bothSides, bool[]? inner)
    {
        var p = new Vector3[moved.Length];
        for (int i = 0; i < p.Length; i++) { Vector3 v = Vector3.Transform(moved[i], view); p[i] = new(v.X * Scale + Size / 2f, Size / 2f - v.Y * Scale, v.Z); }
        int[] tri = shape.T;
        for (int t = 0; t + 2 < tri.Length; t += 3)
        {
            Vector3 a = p[tri[t]], b = p[tri[t + 1]], c = p[tri[t + 2]];
            float area = (b.X - a.X) * (c.Y - a.Y) - (b.Y - a.Y) * (c.X - a.X);
            // Counter-clockwise as the mesh has it is the outer side; the picture's Y points down, so that is a negative area.
            if (MathF.Abs(area) < 1e-6f || (area > 0 && !bothSides)) continue;

            int x0 = Math.Max(0, (int)MathF.Floor(MathF.Min(a.X, MathF.Min(b.X, c.X)))), x1 = Math.Min(Size - 1, (int)MathF.Ceiling(MathF.Max(a.X, MathF.Max(b.X, c.X))));
            int y0 = Math.Max(0, (int)MathF.Floor(MathF.Min(a.Y, MathF.Min(b.Y, c.Y)))), y1 = Math.Min(Size - 1, (int)MathF.Ceiling(MathF.Max(a.Y, MathF.Max(b.Y, c.Y))));
            for (int y = y0; y <= y1; y++)
                for (int x = x0; x <= x1; x++)
                {
                    float px = x + 0.5f, py = y + 0.5f;
                    float u = ((b.X - px) * (c.Y - py) - (b.Y - py) * (c.X - px)) / area, v = ((c.X - px) * (a.Y - py) - (c.Y - py) * (a.X - px)) / area, w = 1 - u - v;
                    if (u < 0 || v < 0 || w < 0) continue;
                    float d = u * a.Z + v * b.Z + w * c.Z; int at = y * Size + x;
                    if (d <= z[at]) continue;
                    if (holes is { Count: > 0 } && Cut(holes, shape.Uv[tri[t]] * u + shape.Uv[tri[t + 1]] * v + shape.Uv[tri[t + 2]] * w)) continue;
                    z[at] = d;
                    if (id is not null) id[at] = t / 3;
                    if (inner is not null) inner[at] = area > 0;
                }
        }
    }

    internal static bool HasHoles(RgbaImage map)
    {
        for (int i = 3; i < map.Pixels.Length; i += 4) if (map.Pixels[i] < CutUnder) return true;
        return false;
    }

    private const byte CutUnder = 153;

    /// <summary>The engine leaves out a worn piece where the alpha of its normal map is under 0.6. A hole in one of its materials counts: which of them is worn is not told.</summary>
    private static bool Cut(IReadOnlyList<RgbaImage> holes, Vector2 uv)
    {
        foreach (RgbaImage map in holes)
        {
            int x = Math.Min(map.Width - 1, (int)((uv.X - MathF.Floor(uv.X)) * map.Width)), y = Math.Min(map.Height - 1, (int)((uv.Y - MathF.Floor(uv.Y)) * map.Height));
            if (map.Pixels[(y * map.Width + x) * 4 + 3] < CutUnder) return true;
        }
        return false;
    }

    /// <summary>The regions each triangle of a body touches, as the engine marks them (docs/characters.md, "Hidden body regions"): a point's heaviest bone decides, and the
    /// engine leaves out a triangle with one point in a hidden region. The head is in none.</summary>
    internal static uint[] RegionsOf(SkeletonRig rig, Shape body)
    {
        Dictionary<int, OgreBone> bones = rig.Skeleton.Bones.ToDictionary(static b => (int)b.Handle);
        (float Y, float Z)[] spine = [.. bones.Values.Where(static b => Has(b, "Pelvis") || Has(b, "Spine") || Has(b, "Neck")).Select(b => (rig.BindPosition[b.Handle].Y, rig.BindPosition[b.Handle].Z)).OrderBy(static j => j.Y)];
        float chest = bones.Values.Where(static b => Has(b, "Spine2") || Has(b, "Spine3")).Select(b => rig.BindPosition[b.Handle].Y).DefaultIfEmpty(0).Min();
        Dictionary<int, BodyRegion?> named = bones.ToDictionary(static b => b.Key, b => Named(b.Value, bones));

        uint Of(int i)
        {
            if (body.W[i].Length == 0 || !named.TryGetValue(body.W[i][0].Bone, out BodyRegion? region)) return 0;
            Vector3 p = body.P[i];
            region ??= p.Z >= SpineAt(spine, p.Y) ? p.Y >= chest ? BodyRegion.ChestFront : BodyRegion.BellyFront : p.Y >= chest ? BodyRegion.ChestBack : BodyRegion.LowerBack;
            return region == BodyRegion.Head ? 0 : 1u << (int)region;
        }

        var regions = new uint[body.T.Length / 3];
        for (int t = 0; t < regions.Length; t++) regions[t] = Of(body.T[t * 3]) | Of(body.T[t * 3 + 1]) | Of(body.T[t * 3 + 2]);
        return regions;
    }

    /// <summary>The region a bone names by itself or by the bone it hangs on; null for the trunk, which is divided by the point's place.</summary>
    private static BodyRegion? Named(OgreBone bone, Dictionary<int, OgreBone> bones)
    {
        for (OgreBone? b = bone; b is not null; b = b.Parent is { } up && bones.TryGetValue(up, out OgreBone? parent) ? parent : null)
        {
            bool right = Has(b, " R ");
            if (Has(b, "Hand") || Has(b, "Finger")) return right ? BodyRegion.RightHand : BodyRegion.LeftHand;
            if (Has(b, "Foot") || Has(b, "Toe")) return right ? BodyRegion.RightFoot : BodyRegion.LeftFoot;
            if (Has(b, "Forearm")) return right ? BodyRegion.RightForearm : BodyRegion.LeftForearm;
            if (Has(b, "Calf") || Has(b, "Shin")) return right ? BodyRegion.RightShin : BodyRegion.LeftShin;
            if (Has(b, "UpperArm")) return right ? BodyRegion.RightUpperArm : BodyRegion.LeftUpperArm;
            if (Has(b, "Thigh")) return right ? BodyRegion.RightThigh : BodyRegion.LeftThigh;
            if (Has(b, "Head")) return BodyRegion.Head;
            if (Has(b, "Neck")) return BodyRegion.Neck;
            if (Has(b, "Clavicle") || Has(b, "Spine")) return null;
            if (Has(b, "Pelvis")) return BodyRegion.Pelvis;
        }
        return BodyRegion.Pelvis;
    }

    private static int OtherSide(int region) => (BodyRegion)region switch
    {
        >= BodyRegion.LeftUpperArm and <= BodyRegion.LeftHand or >= BodyRegion.LeftThigh and <= BodyRegion.LeftFoot => region + 3,
        >= BodyRegion.RightUpperArm and <= BodyRegion.RightHand or >= BodyRegion.RightThigh and <= BodyRegion.RightFoot => region - 3,
        _ => region,
    };

    private static bool Has(OgreBone bone, string word) => bone.Name.Contains(word, StringComparison.OrdinalIgnoreCase);

    private static float SpineAt((float Y, float Z)[] spine, float y)
    {
        if (spine.Length == 0 || y <= spine[0].Y) return spine.Length == 0 ? 0 : spine[0].Z;
        for (int i = 1; i < spine.Length; i++)
            if (y <= spine[i].Y) return float.Lerp(spine[i - 1].Z, spine[i].Z, (y - spine[i - 1].Y) / MathF.Max(spine[i].Y - spine[i - 1].Y, 1e-6f));
        return spine[^1].Z;
    }

    /// <summary>The builds a piece has to pass on: every slider at each of these. On a large body cloth and skin lie differently than on a plain one.</summary>
    internal static readonly float[] Builds = [80, 100, 125];

    /// <summary>
    /// What may be missing, in percent of the region: on average over all movements and sides, and in the worst one; and how many times more skin has to come through now.
    /// Set by what was seen in the game to be right, the Drifter's Boots and the Noble's Trousers (up to 0.09 and 4.2), and by what is not: a Shek's spike beside the knee has
    /// 0.2 and more, open pieces far more (research/skin-under-any-clothes-2026-12-28.md). What lies between stays as the game has it: a spot of skin is better than a hole.
    /// </summary>
    private const float MissingOnAverage = 0.10f, MissingAtMost = 5, Gain = 2, Worthwhile = 0.1f;

    /// <summary>
    /// What may be missing on somebody who stands, from any side, in square centimetres. The average takes a sliver that is gone in one step and a strip that is always gone for
    /// the same; the eye does not. Seen in the game on 2026-12-28: the shirt beside the neck was gone in the open collar of the Drifter's Leather Jacket, which has 1.2 to 6.5 here;
    /// the Drifter's Boots and the Noble's Trousers, seen to be right on humans, have at most 0.4, one pixel. Shirts are painted on the body and go with it.
    /// </summary>
    private const float StandingAtMost = 1;

    /// <summary>
    /// For each piece the regions that need not be drawn under it: skin comes through there, and without it nothing would be seen to be missing, on any of the builds.
    /// Neither the head nor the neck: a mask that leaves the face open lies on both.
    /// </summary>
    internal static BodyRegions[] Hidden(SkeletonRig rig, GameDatabase db, bool female, Shape body, IReadOnlyList<Piece> pieces, int threads)
    {
        uint[] regions = RegionsOf(rig, body);
        var keeps = new uint[pieces.Count]; var comes = new uint[pieces.Count];
        foreach (float build in Builds)
        {
            var input = new CharacterShapeInput { Sliders = CharacterShape.Sliders.ToDictionary(static s => s, _ => build), Female = female };
            Found[] found = Of(rig, db, CharacterShape.Compute(input, n => rig.Handle(n) is not null), body, regions, pieces, threads);
            for (int i = 0; i < found.Length; i++)
                for (int r = 0; r < Regions; r++)
                {
                    // Left and right are one part: the movements are not the same on both sides, and nobody has one bare thigh.
                    int other = OtherSide(r); Found f = found[i];
                    float missing = (f.MissingMean[r] + f.MissingMean[other]) / 2, through = (f.ThroughMean[r] + f.ThroughMean[other]) / 2;
                    bool worth = Math.Max(f.Through[r], f.Through[other]) > Worthwhile;
                    if (r is (int)BodyRegion.Head or (int)BodyRegion.Neck || missing > MissingOnAverage || Math.Max(f.Missing[r], f.Missing[other]) > MissingAtMost || Math.Max(f.Standing[r], f.Standing[other]) > StandingAtMost || (worth && through < Gain * missing)) keeps[i] |= 1u << r;
                    if (worth) comes[i] |= 1u << r;
                }
        }
        return [.. pieces.Select((_, i) => (BodyRegions)(comes[i] & ~keeps[i]))];
    }
}
