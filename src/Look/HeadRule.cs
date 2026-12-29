using System.Collections.Concurrent;
using System.Numerics;
using Meitou.Data.Characters;
using Meitou.Data.Ogre;
using Meitou.Game.Rendering.Frame;

namespace MeitouChildrenOfKenshi;

/// <summary>
/// The head's part of <see cref="GrowthShape"/> (V244 with its additions; the bench's <c>asbuilt.rule</c>, followed line by line). One bone sizes a head's skull,
/// face and ears alike, and the tables size them apart on the two sides of the ear. So every point is sized about the ear mark: front to back by one factor
/// behind the ear and by one of its level ahead of it; up and down by two factors about the ear beside it, and in the face by three heights of its own
/// (crown to nose root, nose, under-nose to chin); side to side by a factor that changes smoothly between five places. The crown keeps its height. Then
/// the ear is put back as one piece, the forehead's corner is evened, and the skin beside the eyes is set as deep as on scans of real heads. Last, the
/// lids go with the eyeball, which is moved as one piece: sized by their own places they let the edge of the iris through (seventh addition).
/// The marks are read off the child's own head (its face poses and the head's bulges), so its own nose and chin are sized and not the bench's.
/// </summary>
internal static class HeadRule
{
    /// <summary>The marks, in the order of <see cref="Table.Points"/>.</summary>
    internal enum Mark { NoseRoot, UnderNose, Chin, EarLeft, EarRight, LidTop, LidBottom, SkullSide, Crown, CrownFront, CrownBack, F60, F80, F99 }

    /// <summary>What the grown head of a sex gives, and the numbers by year.</summary>
    /// <param name="Middle">x of the middle; <paramref name="EarY"/>, <paramref name="EarZ"/>: the ear mark; <paramref name="Top"/>: the crown's height; <paramref name="Size"/>: crown to chin.</param>
    /// <param name="Ear">The ear's outline against its mark: up, forward, half height, half depth.</param>
    /// <param name="Levels">The heights of the forehead's levels, rising: the columns of <paramref name="Forward"/>.</param>
    /// <param name="Places">Height and depth of the five places of <paramref name="Across"/>.</param>
    /// <param name="Points">The place of each <see cref="Mark"/> at rest and its number among the mesh's points.</param>
    /// <param name="Sizes">By year: behind the ear, up from the ear, crown to nose root, nose, under-nose to chin.</param>
    /// <param name="Corner">By year: up and forward for the three points between forehead and crown.</param>
    /// <param name="Eyes">By year: the depth beside the eye above, at and under it.</param>
    internal sealed record Table(float Middle, float EarY, float EarZ, float Top, float Size, Vector4 Ear, float[] Levels, Vector2[] Places, (int Index, Vector3 Place)[] Points,
        float[][] Sizes, float[][] Forward, float[][] Across, float[][] Corner, float[][] Eyes);

    /// <summary>A body mesh as the rule needs it: where its marks stand and what each face pose does to them, and its loose pieces.</summary>
    internal sealed class Head
    {
        internal required Vector3[] Rest;
        internal required Dictionary<string, Vector3[]> Poses;
        internal required Pieces Loose;

        /// <summary>The points of the two eyeballs at rest, and what each face pose does to them.</summary>
        internal required (Vector3[] Still, Dictionary<string, Vector3[]> Poses)[] Eyes;

        /// <summary>A Shek's horns among the pieces; null on a human mesh.</summary>
        internal HornRule.Found? Horns;

        /// <summary>The places of the youngest children's faces (<see cref="FaceMove"/>); null where the mesh lacks one of them.</summary>
        internal FaceMove.Found? Face;
    }

    /// <summary>The pieces of a mesh that hang together with nothing (eyeballs, teeth), by the number of a point among all its points; -1 on the body's own skin.</summary>
    internal sealed class Pieces(int[] of)
    {
        internal int Of(int point) => of[point];

        /// <summary>The points of the mesh the numbers go by: the welded one, as it is moved.</summary>
        internal int Points => of.Length;

        internal int Count => of.Length == 0 ? 0 : of.Max() + 1;
    }

    private static readonly ConcurrentDictionary<string, Lazy<Head?>> Heads = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>The marks of a body mesh file, found once; null when the file is not the mesh the table was read from (another mod's body): its head is then left alone.</summary>
    internal static Head? HeadOf(string path, GrowthShape.Family family) => Heads.GetOrAdd(path, _ => new Lazy<Head?>(() => Find(OgreMeshReader.ReadFile(path), family))).Value;

    internal static Head? Find(OgreMesh mesh, GrowthShape.Family family)
    {
        Table table = family.Head;
        var points = new List<Vector3>();
        var starts = new List<int>();
        if (mesh.SharedVertexData?.ReadPositions() is { } shared) points.AddRange(shared);
        foreach (var sub in mesh.SubMeshes)
        {
            starts.Add(sub.UseSharedVertices ? 0 : points.Count);
            if (!sub.UseSharedVertices && sub.VertexData?.ReadPositions() is { } own) points.AddRange(own);
        }

        var rest = new Vector3[table.Points.Length];
        for (int m = 0; m < rest.Length; m++)
        {
            (int index, Vector3 at) = table.Points[m];
            if (index >= points.Count || (points[index] - at).Length() > 0.001f) return null;
            rest[m] = points[index];
        }

        Dictionary<string, Vector3[]> PosesOf(int[] of)
        {
            ILookup<int, int> at = Enumerable.Range(0, of.Length).ToLookup(m => of[m]);
            var poses = new Dictionary<string, Vector3[]>(StringComparer.Ordinal);
            foreach (var pose in mesh.Poses)
            {
                int start = pose.Target == 0 ? 0 : starts[pose.Target - 1];
                Vector3[]? moves = null;
                foreach (var v in pose.Vertices)
                    foreach (int m in at[start + (int)v.Index]) (moves ??= new Vector3[of.Length])[m] = v.Offset;
                if (moves is not null) poses[pose.Name] = moves;
            }

            return poses;
        }

        Dictionary<string, Vector3[]> poses = PosesOf([.. table.Points.Select(static p => p.Index)]);
        // The right eye first, as in the bench: their bands meet over the nose, where the second one has the last word.
        var eyes = EyeballsOf(PiecesOf(mesh, out _), points, table.Middle, rest[(int)Mark.Chin].Y).OrderBy(ball => points[ball[0]].X).Select(ball => (ball.Select(v => points[v]).ToArray(), PosesOf(ball))).ToArray();
        if (eyes.Length != 2) return null;

        // The mesh is moved after the engine's weld, which takes points out and numbers the rest anew (2 of the girl's 3262): the pieces go by the welded one.
        if (MeshWeld.Enabled) OgreMeshWeld.Apply(mesh);
        Pieces loose = PiecesOf(mesh, out List<Vector3> welded);
        return new Head { Rest = rest, Poses = poses, Loose = loose, Eyes = eyes, Horns = family.Horns is { } horns ? HornRule.Find(welded, loose, horns) : null, Face = FaceMove.Find(welded, loose, FaceMoveData.Tables[Array.IndexOf(GrowthShapeData.Families, family)]) };
    }

    /// <summary>The eyeballs among the loose pieces: a shallow cap over the chin and beside the middle; teeth, horns and spikes are not.</summary>
    private static IEnumerable<int[]> EyeballsOf(Pieces pieces, List<Vector3> points, float middle, float chin)
    {
        foreach (var piece in Enumerable.Range(0, points.Count).Where(v => pieces.Of(v) >= 0).GroupBy(pieces.Of))
        {
            int[] ball = [.. piece];
            (Vector3 at, Vector3 size) = Ball([.. ball.Select(v => points[v])]);
            if (at.Y > chin && size.Z < 0.6f * MathF.Min(size.X, size.Y) && MathF.Abs(at.X - middle) > 0.5f * size.X) yield return ball;
        }
    }

    /// <summary>The mean of an eyeball's points and its extents.</summary>
    private static (Vector3 At, Vector3 Size) Ball(Vector3[] points)
    {
        Vector3 sum = Vector3.Zero, low = points[0], high = points[0];
        foreach (Vector3 p in points) (sum, low, high) = (sum + p, Vector3.Min(low, p), Vector3.Max(high, p));
        return (sum / points.Length, high - low);
    }

    private static Pieces PiecesOf(OgreMesh mesh, out List<Vector3> points)
    {
        points = [];
        var starts = new List<int>();
        if (mesh.SharedVertexData?.ReadPositions() is { } shared) points.AddRange(shared);
        foreach (var sub in mesh.SubMeshes)
        {
            starts.Add(sub.UseSharedVertices ? 0 : points.Count);
            if (!sub.UseSharedVertices && sub.VertexData?.ReadPositions() is { } own) points.AddRange(own);
        }

        // Points at one place are one: a texture's seam does not part the skin.
        var place = new Dictionary<(int, int, int), int>();
        var group = new int[points.Count];
        for (int v = 0; v < group.Length; v++)
        {
            Vector3 p = points[v];
            var key = ((int)MathF.Round(p.X * 1000), (int)MathF.Round(p.Y * 1000), (int)MathF.Round(p.Z * 1000));
            if (!place.TryGetValue(key, out int g)) place[key] = g = place.Count;
            group[v] = g;
        }

        int[] parent = [.. Enumerable.Range(0, place.Count)];
        int Root(int a)
        {
            while (parent[a] != a) a = parent[a] = parent[parent[a]];
            return a;
        }

        for (int s = 0; s < mesh.SubMeshes.Count; s++)
        {
            uint[] faces = mesh.SubMeshes[s].Indices.Indices;
            for (int i = 0; i + 2 < faces.Length; i += 3)
            {
                int a = Root(group[starts[s] + (int)faces[i]]);
                parent[Root(group[starts[s] + (int)faces[i + 1]])] = a;
                parent[Root(group[starts[s] + (int)faces[i + 2]])] = a;
            }
        }

        var size = new Dictionary<int, int>();
        foreach (int g in group) size[Root(g)] = size.GetValueOrDefault(Root(g)) + 1;
        int skin = size.Count == 0 ? -1 : size.MaxBy(static p => p.Value).Key;
        var number = new Dictionary<int, int>();
        var of = new int[group.Length];
        for (int v = 0; v < of.Length; v++)
        {
            int root = Root(group[v]);
            if (root == skin) of[v] = -1;
            else if (number.TryGetValue(root, out int n)) of[v] = n;
            else of[v] = number[root] = number.Count;
        }

        return new Pieces(of);
    }

    /// <summary>The marks on a child's own head: at rest, moved by its face poses, then by the head's bulges.</summary>
    internal static Vector3[] MarksOf(Head head, IReadOnlyDictionary<string, float> weights, bool cutHorns, IEnumerable<MeshBulge> bulges) =>
        Posed(head.Rest, head.Poses, weights, cutHorns, bulges);

    /// <summary>The points of each eyeball of a child's own head, moved as its marks are.</summary>
    internal static Vector3[][] EyesOf(Head head, IReadOnlyDictionary<string, float> weights, bool cutHorns, IReadOnlyCollection<MeshBulge> bulges) =>
        [.. head.Eyes.Select(eye => Posed(eye.Still, eye.Poses, weights, cutHorns, bulges))];

    private static Vector3[] Posed(Vector3[] rest, Dictionary<string, Vector3[]> poses, IReadOnlyDictionary<string, float> weights, bool cutHorns, IEnumerable<MeshBulge> bulges)
    {
        Vector3[] at = [.. rest];
        foreach ((string name, float stored) in weights)
            if (poses.TryGetValue(name, out Vector3[]? moves) && CharacterShape.BakeWeight(name, stored, cutHorns) is { } w)
                for (int m = 0; m < at.Length; m++) at[m] += moves[m] * w;
        foreach (MeshBulge bulge in bulges)
            for (int m = 0; m < at.Length; m++) at[m] = OgreMeshBulge.Move(at[m], bulge);
        return at;
    }

    /// <summary>Lays a look's face poses on a body mesh as read, as the engine adds them before it draws (<c>MeshMorphs.Deltas</c>): only places, no normals.</summary>
    internal static void Pose(OgreMesh mesh, IReadOnlyDictionary<string, float> weights, bool cutHorns)
    {
        foreach (var pose in mesh.Poses)
        {
            if (!weights.TryGetValue(pose.Name, out float stored) || CharacterShape.BakeWeight(pose.Name, stored, cutHorns) is not { } w) continue;

            OgreVertexData? data = pose.Target == 0 || mesh.SubMeshes[pose.Target - 1].UseSharedVertices ? mesh.SharedVertexData : mesh.SubMeshes[pose.Target - 1].VertexData;
            if (data?.Find(OgreVertexSemantic.Position) is not { Type: OgreVertexElementType.Float3 } e || !data.Buffers.TryGetValue(e.Source, out var buffer)) continue;

            foreach (var v in pose.Vertices)
                if (v.Index < data.VertexCount) ChestMorph.Write(buffer, e, (int)v.Index, ChestMorph.Read(buffer, e, (int)v.Index) + v.Offset * w);
        }
    }

    /// <summary>The rule at one age on one child's head.</summary>
    internal sealed class Setup
    {
        private readonly Table _t;
        private readonly Vector3[] _v;
        private readonly float[] _forward, _across, _eyes;
        private readonly float _back, _up, _earTo, _n0, _s0, _g0, _n1, _s1, _g1, _under;

        // Of the marks once sized, for the parts that come after.
        private readonly Vector3 _earLeft, _earRight, _tragus;
        private readonly float _faceZ, _top, _breadth, _eyeY;
        private readonly float[] _angles, _cornerUp, _cornerOut;
        private readonly bool _even;
        private readonly (Vector3 At, Vector3 Size, Vector3 Way)[] _balls;

        /// <param name="eyes">The points of each eyeball on the child's own head (<see cref="EyesOf"/>).</param>
        internal Setup(Table table, float age, Vector3[] marks, Vector3[][] eyes)
        {
            (_t, _v) = (table, marks);
            float[] size = GrowthShape.At(table.Sizes, age), corner = GrowthShape.At(table.Corner, age);
            (_forward, _across, _eyes) = (GrowthShape.At(table.Forward, age), GrowthShape.At(table.Across, age), GrowthShape.At(table.Eyes, age));
            (_back, _up) = (size[0], size[1]);
            (_n0, _s0, _g0) = (V(Mark.NoseRoot).Y, V(Mark.UnderNose).Y, V(Mark.Chin).Y);
            _earTo = _t.Top - (_t.Top - _t.EarY) * _up;
            _n1 = _t.Top - (_t.Top - _n0) * size[2];
            _s1 = _n1 - (_n0 - _s0) * size[3];
            _g1 = _s1 - (_s0 - _g0) * size[4];
            _under = (_earTo - _g1) / (_t.EarY - _g0);

            (_earLeft, _earRight) = (Sized(V(Mark.EarLeft)), Sized(V(Mark.EarRight)));
            Vector3 At(Mark m) => WithEar(V(m), Sized(V(m)));
            _tragus = At(Mark.EarLeft);
            _faceZ = At(Mark.NoseRoot).Z;
            _top = MathF.Max(At(Mark.Crown).Y, MathF.Max(At(Mark.CrownFront).Y, At(Mark.CrownBack).Y));
            _breadth = 2 * MathF.Abs(At(Mark.SkullSide).X - _t.Middle);
            float Angle(Vector3 p) => MathF.Atan2(p.Y - _tragus.Y, p.Z - _tragus.Z);
            _angles = [Angle(At(Mark.F60)), Angle(At(Mark.F80)), Angle(At(Mark.F99)), Angle(At(Mark.CrownFront)), Angle(At(Mark.Crown))];
            _cornerUp = [0, corner[0], corner[2], corner[4], 0];
            _cornerOut = [0, corner[1], corner[3], corner[5], 0];
            // Choice: a child whose own face puts these five points out of their order keeps its forehead's corner as it is.
            _even = !_angles.Zip(_angles.Skip(1)).Any(static p => p.Second <= p.First);
            _eyeY = 0.5f * (Evened(At(Mark.LidTop)).Y + Evened(At(Mark.LidBottom)).Y);
            _balls = [.. eyes.Select(ball =>
            {
                (Vector3 at, Vector3 size) = Ball(ball);
                return (at, size, ball.Aggregate(Vector3.Zero, (sum, p) => sum + (MapPiece(p) - p)) / ball.Length);
            })];
        }

        private Vector3 V(Mark mark) => _v[(int)mark];

        /// <summary>Where a point of the head goes.</summary>
        internal Vector3 Map(Vector3 p) => WithBalls(p, MapPiece(p));

        /// <summary>The same for a point of a loose piece, which does not go with the lids.</summary>
        internal Vector3 MapPiece(Vector3 p)
        {
            Vector3 sized = WithEar(p, Sized(p));
            return WithEyes(sized, Evened(sized));
        }

        /// <summary>In the ball's half breadths and half heights from its middle, seen from the front: how far a point goes wholly with the ball, and from where not at
        /// all. The band between is wide on purpose: the skin folded over in one of 0.4 in the game, on every child.</summary>
        private const float SocketIn = 1.1f, SocketOut = 3;

        /// <summary>The eye socket keeps its built shape as one: round an eyeball a point takes the ball's own move, and hands over to the rule across a wide band; the
        /// brow goes with it (V244, seventh and eighth addition).</summary>
        private Vector3 WithBalls(Vector3 p, Vector3 q)
        {
            foreach ((Vector3 at, Vector3 size, Vector3 way) in _balls)
            {
                float a = (p.X - at.X) / (0.5f * size.X), b = (p.Y - at.Y) / (0.5f * size.Y), far = a * a + b * b;
                if (far >= SocketOut * SocketOut) continue;

                float w = GrowthShape.Smooth((SocketOut - MathF.Sqrt(far)) / (SocketOut - SocketIn)) * GrowthShape.Smooth((2.5f * size.Z - MathF.Abs(p.Z - at.Z)) / size.Z);
                q += w * (p + way - q);
            }

            return q;
        }

        private Vector3 Sized(Vector3 p)
        {
            float forward = p.Z > _t.EarZ ? GrowthShape.Interp(p.Y, _t.Levels, _forward) : _back, z = _t.EarZ + (p.Z - _t.EarZ) * forward;
            float beside = p.Y >= _t.EarY ? _t.Top - (_t.Top - p.Y) * _up : _earTo - (_t.EarY - p.Y) * _under;
            float y = beside + GrowthShape.Smooth((p.Z - _t.EarZ) / (0.6f * (V(Mark.NoseRoot).Z - _t.EarZ))) * (Face(p.Y) - beside);
            float sum = 0, all = 0;
            for (int i = 0; i < _across.Length; i++)
            {
                Vector2 to = new Vector2(p.Y, p.Z) - _t.Places[i];
                float w = 1 / MathF.Max(to.LengthSquared() / (_t.Size * _t.Size), 1e-4f);
                sum += w * _across[i];
                all += w;
            }

            return new Vector3(_t.Middle + (p.X - _t.Middle) * sum / all, y, z);
        }

        /// <summary>The face's own height: nose root, under-nose and chin each where its table puts it.</summary>
        private float Face(float y) => y < _g0 ? _g1 - (_g0 - y) * _under : GrowthShape.Interp(y, [_g0, _s0, _n0, _t.Top], [_g1, _s1, _n1, _t.Top]);

        /// <summary>Inside the ear's outline a point keeps its place against the ear mark.</summary>
        private Vector3 WithEar(Vector3 p, Vector3 q)
        {
            bool left = p.X >= _t.Middle;
            Vector3 mark = V(left ? Mark.EarLeft : Mark.EarRight), to = left ? _earLeft : _earRight;
            float a = (p.Y - mark.Y - _t.Ear.X) / _t.Ear.Z, b = (p.Z - mark.Z - _t.Ear.Y) / _t.Ear.W;
            float rho = MathF.Pow(a * a * a * a + b * b * b * b, 0.25f);
            float w = GrowthShape.Smooth((1.45f - rho) / 0.45f) * GrowthShape.Smooth((MathF.Abs(p.X - _t.Middle) / MathF.Abs(mark.X - _t.Middle) - 0.55f) / 0.25f);
            return w <= 0 ? q : q + w * (to + (p - mark) - q);
        }

        /// <summary>The corner between forehead and crown, over the forehead's breadth.</summary>
        private Vector3 Evened(Vector3 q)
        {
            if (!_even || q.Y <= _tragus.Y) return q;

            float w = GrowthShape.Smooth(1.6f * (1 - MathF.Abs(q.X - _t.Middle) / (0.5f * _breadth)));
            if (w <= 0) return q;

            float angle = MathF.Atan2(q.Y - _tragus.Y, q.Z - _tragus.Z);
            return q + new Vector3(0, w * GrowthShape.Interp(angle, _angles, _cornerUp), w * GrowthShape.Interp(angle, _angles, _cornerOut));
        }

        /// <summary>The depth beside the eyes: nothing on the middle line, nothing on the head's side. Where a point is beside them its sized place says, before the
        /// corner was evened.</summary>
        private Vector3 WithEyes(Vector3 sized, Vector3 q)
        {
            float far = _faceZ - _tragus.Z, front = GrowthShape.Smooth((sized.Z - (_tragus.Z + 0.45f * far)) / (0.2f * far));
            if (front <= 0) return q;

            float r = MathF.Abs(sized.X - _t.Middle) / _breadth, u = (q.Y - _eyeY) / (_top - _eyeY);
            float depth = GrowthShape.Interp(u, [-0.30f, -0.15f, 0f, 0.15f, 0.5f, 0.9f], [0, _eyes[2], _eyes[1], _eyes[0], _eyes[0], 0]);
            return q with { Z = q.Z + front * GrowthShape.Smooth(r / 0.12f) * GrowthShape.Smooth((0.42f - r) / 0.18f) * depth };
        }
    }
}
