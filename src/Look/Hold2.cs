using System.Collections.Concurrent;
using System.Numerics;
using Meitou.Data.Characters;
using Meitou.Modding;

namespace MeitouChildrenOfKenshi;

/// <summary>One clip a character plays, as the engine tells a pose modifier.</summary>
internal readonly record struct Playing(string Animation, float Time, float Weight);

/// <summary>
/// Where the wrapped baby is to be, in its carrier's model space. <paramref name="Position"/> is the place of the wrap's own 0, its middle mark, and
/// <paramref name="Rotation"/> the turn of its axes (x to the baby's left, y to its crown, z out of its face) at the hips.
/// </summary>
/// <param name="Bones">The turn of each of <see cref="Hold2.BoneNames"/> from its rest; none for an older baby, whose <see cref="Position"/> is its hip.</param>
/// <param name="Joints">And the place of its joint. The first is the hip, which lies some 9 cm below the middle mark.</param>
internal readonly record struct BundlePose(Vector3 Position, Quaternion Rotation, Quaternion[] Bones, Vector3[] Joints);

/// <summary>What <see cref="Hold2.Carrier"/> is told of a carrier who is posed now.</summary>
internal sealed class CarrierInput
{
    public required PosedSkeleton Pose { get; init; }
    public required IReadOnlyList<Playing> Animations { get; init; }
    public double Seconds { get; init; }
    public bool WeaponDrawn { get; init; }
    public bool RightHandBusy { get; init; }

    /// <summary>Whose pose it is: what is remembered of her from frame to frame goes by it.</summary>
    public long Key { get; init; }

    /// <summary>The older baby on her hip, whose hold takes only the trunk from here; null for the newborn.</summary>
    public HipCarry.Child? OnHip { get; init; }

    /// <summary>The sizes of her body under that baby.</summary>
    public HipCarry.Build Build { get; init; } = HipCarry.Build.Bare;

    /// <summary>The size she is drawn at. The baby's own sizes are divided by it, because they are real ones.</summary>
    public float Scale { get; init; } = 1;
}

/// <summary>
/// The hold of the wrapped newborn (V247 B and C; answers 397 to 403): how its carrier's trunk and arms are posed, and how the baby is curled and laid
/// against her. Made on the growth lane's bench (runs/_sitting-carry/hold/Hold2.cs), whose sums these are. Model space: +X her left, +Y up, +Z ahead,
/// 10 cm a unit. The baby lies along her left forearm, which is round its outer side: its head on the elbow, its bottom at the wrist, its back
/// rounded. Her right hand lies under its bottom unless it is busy.
/// </summary>
/// <remarks>
/// No number here is changed by hand: the block between the two marks is written, and compared, by tools/cok-offline/hold-numbers.py from the bench's
/// file, where each says what it rests on. One that has to change goes to the growth lane.
/// </remarks>
internal static class Hold2
{
    // ---- the numbers -------------------------------------------------------------------------------------------------------------------------
    // <numbers>
    internal const float Slope = 22;   // degrees her forearm falls from the elbow to the hand
    internal const float Across = 35;   // and points ahead of straight across her front
    internal const float AcrossFlat = 33;   // the same for a carrier without breasts
    internal static readonly Vector3 UpperArm = new(0.55f, -0.92f, 0.40f);   // where her upper arm points, in her chest's axes
    internal static readonly Vector3 UpperArmFlat = new(0.29f, -0.92f, 0.26f);   // the same for a carrier without breasts
    internal const float HandUp = 15;   // degrees her left hand is bent up at the wrist
    internal const float HandIn = 40;   // and curls in round the baby's feet end
    internal const float ClavicleUp = 2;   // degrees her left shoulder stays raised
    internal const float Roll = 52.18f;   // degrees the baby's face is turned from up towards her
    internal const float HeadAlong = 0.32f;   // the middle of the baby's head from her elbow: along her forearm
    internal const float HeadUp = 1.16f;   // above it
    internal const float HeadIn = 0.03f;   // and towards her
    internal const float BottomAlong = 0.18f;   // the baby's bottom from her wrist: along her forearm
    internal const float FeetUp = 0.65f;   // above it
    internal const float FeetIn = 0.60f;   // and towards her
    internal const float Closer = 0;   // the whole baby this much nearer to her
    internal static readonly Vector3 HeadMiddle = new(0, 1.76f, 0.15f);   // the middle of the head in the wrap's axes
    internal static readonly Vector3 Bottom = new(0, -0.924f, 0);   // and of the wrap at the hips
    internal static readonly Vector3[] Joint = [new(0, -0.924f, 0.355f), new(0, -0.863f, 0.322f), new(0, -0.395f, 0.322f), new(0, 0.126f, 0.322f), new(0, 1.139f, 0.381f), new(0, 1.247f, 0.439f), new(0, -0.924f, 0.355f), new(0, -1.508f, 0.356f)];   // the joints of BoneNames in the wrap's axes, the newborn's own
    internal static readonly Vector3 BendPelvis = new(0, 0, 0);   // degrees each bone is bent from its parent: the curl, a twist, to the side
    internal static readonly Vector3 BendSpine = new(9.0f, 0.0f, -1.0f);
    internal static readonly Vector3 BendSpine1 = new(13.7f, 2.3f, -2.0f);
    internal static readonly Vector3 BendSpine2 = new(16.4f, 2.3f, -2.0f);
    internal static readonly Vector3 BendNeck = new(-4.3f, 0.0f, -0.2f);
    internal static readonly Vector3 BendHead = new(5.0f, -1.4f, 0.0f);
    internal static readonly Vector3 BendHips = new(50.0f, 0.0f, -1.8f);
    internal static readonly Vector3 BendKnees = new(56.5f, 0.0f, 0.0f);
    internal const float Baby = 0.89f;   // the bundle's size, for her right hand
    internal const float RightAt = -1.35f;   // where along the baby her right hand holds it, from the middle mark
    internal const float RightRadius = 1.1f;   // the baby's half thickness there with the hand's own
    internal static readonly Vector3 RightWay = new(0.90f, 0.10f, 0.35f);   // where that hand points, in her chest's axes
    internal static readonly Vector3 RightUnder = new(-0.30f, -0.95f, 0);   // the side of the baby it lies on: towards her, up, to the baby's crown
    internal static readonly Vector3 RightPole = new(-0.65f, -0.75f, -0.05f);   // where her right elbow points, in her chest's axes
    internal const float ShoulderIn = 2;   // degrees her right shoulder comes forward
    internal const float HandSeconds = 0.2f;   // how fast that hand comes and goes
    internal const float LeanBack = 3;   // degrees her trunk leans back
    internal const float Hunch = 3;   // and her upper back rounds forward
    internal const float LookDown = 13;   // degrees her head is bowed to the baby
    internal const float LookLeft = 16;   // and turned to it
    internal const float TrunkSeconds = 1.0f;   // the time of the mean of her chest's turning
    internal const float TrunkKeep = 0.8f;   // the share of that turning that is taken out while she moves
    internal const float Upright = 0.7f;   // the share of the load clips' stoop that is taken out
    internal const float BounceSeconds = 0.25f;   // the time of the mean of her shoulder's height
    internal const float BounceKeep = 0.6f;   // the share of its quick up and down that does not reach the baby
    internal const float BounceMost = 0.3f;   // and at most so much
    // </numbers>

    /// <summary>The bones of the wrapped baby, parents first. The last two stand for the left and the right bone alike.</summary>
    internal static readonly string[] BoneNames = ["Bip01 Pelvis", "Bip01 Spine", "Bip01 Spine1", "Bip01 Spine2", "Bip01 Neck", "Bip01 Head", "Thighs", "Calves"];

    private static readonly int[] BoneParent = [-1, 0, 1, 2, 3, 4, 0, 6];

    private const int Head = 5;

    /// <summary>A bone's bend from its parent: X the curl, Y a twist about its length, Z to the side.</summary>
    private static readonly Quaternion[] Bends = Array.ConvertAll([BendPelvis, BendSpine, BendSpine1, BendSpine2, BendNeck, BendHead, -BendHips, BendKnees], static bend => Quaternion.Normalize(
        Quaternion.CreateFromAxisAngle(Vector3.UnitY, Radians(bend.Y)) * Quaternion.CreateFromAxisAngle(Vector3.UnitZ, Radians(bend.Z)) * Quaternion.CreateFromAxisAngle(Vector3.UnitX, Radians(bend.X))));

    /// <summary>The bent baby in its own axes: each bone's turn and the place of its joint. It is bent alike in every hold.</summary>
    private static readonly (Quaternion Turn, Vector3 Place)[] Bent = Bend();

    /// <summary>The turn of each of <see cref="BoneNames"/> from its rest, seen from the baby's hips.</summary>
    internal static readonly Quaternion[] Curled = Array.ConvertAll(Bent, static bone => bone.Turn);

    private static (Quaternion Turn, Vector3 Place)[] Bend()
    {
        var bent = new (Quaternion Turn, Vector3 Place)[Joint.Length];
        for (int i = 0; i < bent.Length; i++)
        {
            int parent = BoneParent[i];
            bent[i] = parent < 0 ? (Bends[i], Joint[i])
                : (Quaternion.Normalize(bent[parent].Turn * Bends[i]), bent[parent].Place + Vector3.Transform(Joint[i] - Joint[parent], bent[parent].Turn));
        }

        return bent;
    }

    // ---- what is remembered of a carrier -----------------------------------------------------------------------------------------------------

    /// <summary>The means of her chest's turn and of her shoulder's height, and how far her right hand has come to the baby.</summary>
    private sealed class Memory
    {
        public double Seconds = double.NaN;
        public Quaternion Chest;
        public float ShoulderY, Right;
    }

    // One carrier is posed by one thread at a time, several carriers by several.
    private static readonly ConcurrentDictionary<long, Memory> Remembered = new();

    internal static void Reset()
    {
        if (!Remembered.IsEmpty) Remembered.Clear();
    }

    // ---- the hold ----------------------------------------------------------------------------------------------------------------------------

    /// <summary>Poses the carrier and tells where the baby is to be; null, and nothing posed, when her skeleton lacks one of the bones.</summary>
    internal static BundlePose? Carrier(CarrierInput input)
    {
        PosedSkeleton pose = input.Pose;
        if (pose.Bone("Bip01 Spine2") is not int chestBone || pose.Bone(Cradle.Clavicle) is not int clavicle || pose.Bone(Cradle.Upper) is not int upper
            || pose.Bone(Cradle.Fore) is not int fore || pose.Bone(Cradle.Hand) is not int hand) return null;
        if (input.OnHip is not null && (pose.Bone(Bundle.Bone) is null || pose.Bone("Bip01 L Thigh") is null)) return null;

        (float on, float moving) = Shows(input.Animations);
        float size = 1 / MathF.Max(input.Scale, 0.01f);
        SkeletonRig rig = pose.Rig;

        // 1. What her trunk does in the clips, and its mean over the last second: the clips for carrying were made for a body over her shoulder, and
        //    twist her chest so far at a jog that the baby would swing by 25 cm.
        Quaternion chestClip = Rest(pose, chestBone);
        float shoulderClip = pose.Position(upper).Y;
        Memory memory = Remember(input, chestClip, shoulderClip);

        // 2. While she walks or runs her trunk is held quieter and more upright than the clip has it.
        if (pose.Bone("Bip01 Spine") is int spine) Trunk(pose, spine, chestBone, chestClip, memory.Chest, on, moving);
        if (input.OnHip is { } child) return HipCarry.Carry(pose, child, input.Build, pose.Bone(Bundle.Bone)!.Value, pose.Bone("Bip01 L Thigh")!.Value, chestBone, size, on);

        // 3. Her left arm: collar bone nearly at rest, upper arm down and a little ahead, forearm across her front and falling to the hand. The upper
        //    arm's twist about its own length stays under 70 degrees: the game's body has no twist bone, and at 95 her shoulder caved in.
        Quaternion frame = Rest(pose, chestBone);                                       // the axes the arm and the baby are set in
        Vector3 up = Vector3.Transform(Vector3.UnitY, frame), ahead = Vector3.Transform(Vector3.UnitZ, frame), toHer = -ahead;
        bool flat = pose.Bone("L Boob") is null;                                        // the skeleton of a man
        float slope = Radians(Slope), across = Radians(flat ? AcrossFlat : Across);
        Vector3 upperWay = Vector3.Transform(Vector3.Normalize(flat ? UpperArmFlat : UpperArm), frame);
        Vector3 foreWay = Vector3.Transform(new Vector3(-MathF.Cos(slope) * MathF.Cos(across), -MathF.Sin(slope), MathF.Cos(slope) * MathF.Sin(across)), frame);
        Vector3 bend = Vector3.Normalize(Vector3.Cross(upperWay, foreWay));             // the elbow's hinge
        Vector3 above = Vector3.Normalize(up - Vector3.Dot(up, foreWay) * foreWay);     // the upper side of the forearm
        Vector3 inside = Vector3.Normalize(0.8f * toHer + 0.5f * above);                // the inside of the forearm looks at the baby, which lies between it and her

        // Her shoulder takes up a share of each step's bounce: the collar bone is raised and lowered against it.
        float lift = Math.Clamp(-BounceKeep * (shoulderClip - memory.ShoulderY), -BounceMost, BounceMost);
        float collar = MathF.Max(Vector3.Distance(rig.BindPosition[clavicle], rig.BindPosition[upper]), 0.5f);
        Blend(pose, clavicle, Quaternion.Normalize(frame * Quaternion.CreateFromAxisAngle(Vector3.UnitZ, Radians(ClavicleUp) + lift / collar) * Bind(rig, clavicle)), on);
        Vector3 hinge = Vector3.Cross(Along(rig, upper, fore), Vector3.UnitZ);          // the elbow's hinge at rest; her palm looks the same way there, to her body
        Blend(pose, upper, Aim(rig, upper, fore, upperWay, hinge, bend), on);
        Blend(pose, fore, Aim(rig, fore, hand, foreWay, hinge, Vector3.Normalize(bend + inside)), on);

        // The hand is curled in round the baby's feet end, its palm to the baby and up.
        float handUp = Radians(HandUp), handIn = Radians(HandIn);
        Vector3 handWay = Vector3.Normalize(MathF.Cos(handUp) * (MathF.Cos(handIn) * foreWay + MathF.Sin(handIn) * toHer) + MathF.Sin(handUp) * above);
        Blend(pose, hand, AimHand(rig, hand, fore, handWay, hinge, Vector3.Normalize(toHer + 0.5f * above - 0.4f * foreWay)), on);

        // 4. The baby, from her arm as it now is; 5. her right hand under it, as far as it is free.
        BundlePose baby = Lay(pose, fore, hand, up, ahead, size, out Vector3 inwards, out Vector3 off);
        Support(pose, baby, frame, inwards, off, size, memory.Right * on);
        return baby;
    }

    /// <summary>How much of the hold shows, by the weight of the game's own arm for carrying, which fades in and out by itself (all of it without that
    /// layer), and how much she moves, by the clips for walking, jogging and sneaking with a load.</summary>
    private static (float On, float Moving) Shows(IReadOnlyList<Playing> animations)
    {
        float on = 1, moving = 0;
        bool any = false;
        foreach (Playing one in animations)
        {
            if (one.Animation == Cradle.Overlay)
            {
                on = any ? MathF.Max(on, one.Weight) : one.Weight;
                any = true;
            }
            else if (one.Animation.Contains("carrying", StringComparison.Ordinal)) moving += one.Weight;
        }

        return (Math.Clamp(on, 0, 1), Math.Clamp(moving, 0, 1));
    }

    private static Memory Remember(CarrierInput input, Quaternion chest, float shoulder)
    {
        Memory memory = Remembered.GetOrAdd(input.Key, static _ => new Memory());
        double since = input.Seconds - memory.Seconds;
        float right = input.RightHandBusy || input.WeaponDrawn ? 0 : 1;
        if (double.IsNaN(memory.Seconds) || since is < 0 or > 0.5)
        {
            (memory.Chest, memory.ShoulderY, memory.Right) = (chest, shoulder, right);
        }
        else if (since > 0)
        {
            memory.Chest = Quaternion.Normalize(Quaternion.Slerp(memory.Chest, chest, Share(TrunkSeconds)));
            memory.ShoulderY += (shoulder - memory.ShoulderY) * Share(BounceSeconds);
            memory.Right += (right - memory.Right) * Share(HandSeconds);
        }

        memory.Seconds = input.Seconds;
        return memory;

        float Share(float seconds) => 1 - MathF.Exp(-(float)since / seconds);
    }

    /// <summary>Her trunk is turned from the lowest joint of the spine, first towards the mean and towards upright, then a little back with her head
    /// kept level; her upper back rounds over the baby, and she bows and turns her head to it, less while she moves.</summary>
    private static void Trunk(PosedSkeleton pose, int spine, int chestBone, Quaternion clip, Quaternion mean, float on, float moving)
    {
        Quaternion calm = Quaternion.Normalize(Quaternion.Slerp(clip, mean, TrunkKeep * moving * on));
        Vector3 heading = Vector3.Transform(Vector3.UnitZ, mean) with { Y = 0 };
        if (heading.LengthSquared() > 1e-6f) calm = Quaternion.Normalize(Quaternion.Slerp(calm, Facing(Vector3.UnitY, Vector3.Normalize(heading)), Upright * moving * on));
        pose.Turn(spine, Quaternion.Normalize(calm * Quaternion.Conjugate(clip)));

        Vector3 side = Vector3.Transform(Vector3.UnitX, calm);
        int? head = pose.Bone("Bip01 Head");
        pose.Turn(spine, Quaternion.CreateFromAxisAngle(side, -Radians(LeanBack) * on));
        if (head is int level) pose.Turn(level, Quaternion.CreateFromAxisAngle(side, Radians(LeanBack) * on));
        pose.Turn(chestBone, Quaternion.CreateFromAxisAngle(side, Radians(Hunch) * on));
        if (head is not int bowed) return;

        float look = on * (1 - 0.5f * moving);
        Quaternion chest = Rest(pose, chestBone);
        pose.Turn(bowed, Quaternion.CreateFromAxisAngle(Vector3.Transform(Vector3.UnitY, chest), Radians(LookLeft) * look));
        pose.Turn(bowed, Quaternion.CreateFromAxisAngle(Vector3.Transform(Vector3.UnitX, chest), Radians(LookDown) * look));
    }

    /// <summary>
    /// The bends of the baby fix the line from its bottom to the middle of its head, and this line is laid from the bottom's place at her wrist to the
    /// head's place on her elbow, so no bend takes the head off her arm.
    /// </summary>
    /// <param name="inwards">Square to her forearm, towards her body.</param>
    /// <param name="off">Square to her forearm, up.</param>
    private static BundlePose Lay(PosedSkeleton pose, int fore, int hand, Vector3 up, Vector3 ahead, float size, out Vector3 inwards, out Vector3 off)
    {
        Vector3 elbow = pose.Position(fore), wrist = pose.Position(hand), along = Vector3.Normalize(wrist - elbow);
        off = Vector3.Normalize(up - Vector3.Dot(up, along) * along);
        inwards = Vector3.Cross(-along, off);
        if (Vector3.Dot(inwards, ahead) > 0) inwards = -inwards;

        Vector3 headAt = elbow + (along * HeadAlong + off * HeadUp + inwards * HeadIn) * size;
        Vector3 bottomAt = wrist + (inwards * FeetIn + off * FeetUp + along * BottomAlong) * size;
        Vector3 crown = Vector3.Normalize(headAt - bottomAt);
        Vector3 faceUp = Vector3.Normalize(off - Vector3.Dot(off, crown) * crown), faceIn = Vector3.Normalize(inwards - Vector3.Dot(inwards, crown) * crown);
        Vector3 face = Vector3.Normalize(MathF.Cos(Radians(Roll)) * faceUp + MathF.Sin(Radians(Roll)) * faceIn);

        Vector3 middle = Bent[Head].Place + Vector3.Transform(HeadMiddle - Joint[Head], Bent[Head].Turn);
        Quaternion root = Quaternion.Normalize(Facing(crown, face) * Quaternion.Conjugate(Facing(Vector3.Normalize(middle - Bottom), Vector3.UnitZ)));
        Vector3 place = headAt - Vector3.Transform(middle, root) * size - ahead * Closer * size;
        return new BundlePose(place, root, Array.ConvertAll(Bent, bone => Quaternion.Normalize(root * bone.Turn)), Array.ConvertAll(Bent, bone => place + Vector3.Transform(bone.Place, root) * size));
    }

    /// <summary>Her right hand is led under the baby's bottom, palm up, her elbow down and a little out; her shoulder comes forward with it.</summary>
    private static void Support(PosedSkeleton pose, in BundlePose baby, Quaternion frame, Vector3 inwards, Vector3 off, float size, float weight)
    {
        if (weight <= 0.001f || pose.Bone("Bip01 R UpperArm") is not int upper || pose.Bone("Bip01 R Forearm") is not int fore || pose.Bone("Bip01 R Hand") is not int hand) return;

        SkeletonRig rig = pose.Rig;
        Vector3 crown = Vector3.Transform(Vector3.UnitY, baby.Rotation);                // the baby's own length at its hips
        Vector3 under = Vector3.Normalize(RightUnder.X * inwards + RightUnder.Y * off + RightUnder.Z * crown);
        Vector3 touch = baby.Position + (crown * RightAt + under * RightRadius) * Baby * size;
        Vector3 handWay = Vector3.Normalize(Vector3.Transform(RightWay, frame));
        if (pose.Bone("Bip01 R Clavicle") is int clavicle) pose.Turn(clavicle, Quaternion.CreateFromAxisAngle(Vector3.Transform(Vector3.UnitY, frame), Radians(ShoulderIn) * weight));

        // Two bones to a point: her wrist, so that the palm is at the touch.
        Vector3 shoulder = pose.Position(upper), reach = touch - handWay * 0.55f - shoulder;
        float above = Vector3.Distance(shoulder, pose.Position(fore)), below = Vector3.Distance(pose.Position(fore), pose.Position(hand));
        float far = Math.Clamp(reach.Length(), MathF.Abs(above - below) + 0.01f, above + below - 0.01f);
        Vector3 way = Vector3.Normalize(reach), pole = Vector3.Transform(Vector3.Normalize(RightPole), frame);
        Vector3 aside = Vector3.Normalize(pole - Vector3.Dot(pole, way) * way);
        float along = (above * above - below * below + far * far) / (2 * far), outward = MathF.Sqrt(MathF.Max(above * above - along * along, 0));
        Vector3 elbow = shoulder + way * along + aside * outward, wrist = shoulder + way * far;
        Vector3 upperWay = Vector3.Normalize(elbow - shoulder), foreWay = Vector3.Normalize(wrist - elbow), bend = Vector3.Normalize(Vector3.Cross(upperWay, foreWay));
        Vector3 hinge = Vector3.Cross(Along(rig, upper, fore), Vector3.UnitZ);
        Blend(pose, upper, Aim(rig, upper, fore, upperWay, hinge, bend), weight);
        Blend(pose, fore, Aim(rig, fore, hand, foreWay, hinge, Vector3.Normalize(bend - under)), weight);

        // At rest her right palm looks the other way than her left: to her body, which is +X for it.
        Blend(pose, hand, AimHand(rig, hand, fore, handWay, -hinge, -under), weight);
    }

    // ---- the tools ---------------------------------------------------------------------------------------------------------------------------

    internal static float Radians(float degrees) => degrees * MathF.PI / 180;

    /// <summary>A bone's turn from its rest, in model space.</summary>
    internal static Quaternion Rest(PosedSkeleton pose, int bone) => Quaternion.Normalize(pose.Rotation(bone) * pose.Rig.BindRotationInverse[bone]);

    internal static Quaternion Bind(SkeletonRig rig, int bone) => Quaternion.Conjugate(rig.BindRotationInverse[bone]);

    /// <summary>Where a limb points at rest.</summary>
    internal static Vector3 Along(SkeletonRig rig, int bone, int next) => Vector3.Normalize(rig.BindPosition[next] - rig.BindPosition[bone]);

    /// <summary>The turn of a limb's bone when the limb points to <paramref name="way"/> and what was <paramref name="restSide"/> at rest looks to <paramref name="side"/>.</summary>
    internal static Quaternion Aim(SkeletonRig rig, int bone, int next, Vector3 way, Vector3 restSide, Vector3 side) =>
        Quaternion.Normalize(Facing(way, side) * Quaternion.Conjugate(Facing(Along(rig, bone, next), restSide)) * Bind(rig, bone));

    /// <summary>The same for a hand, whose direction at rest is taken as its forearm's.</summary>
    internal static Quaternion AimHand(SkeletonRig rig, int hand, int fore, Vector3 way, Vector3 restSide, Vector3 side) =>
        Quaternion.Normalize(Facing(way, side) * Quaternion.Conjugate(Facing(Along(rig, fore, hand), restSide)) * Bind(rig, hand));

    internal static void Blend(PosedSkeleton pose, int bone, Quaternion to, float weight)
    {
        if (weight <= 0) return;

        Quaternion now = pose.Rotation(bone), want = weight >= 1 ? to : Quaternion.Normalize(Quaternion.Slerp(now, to, weight));
        pose.Turn(bone, Quaternion.Normalize(want * Quaternion.Conjugate(now)));
    }

    /// <summary>The turn that takes +Y to <paramref name="crown"/> and +Z towards <paramref name="face"/>, also when the two are one direction.</summary>
    internal static Quaternion Facing(Vector3 crown, Vector3 face)
    {
        Vector3 y = Vector3.Normalize(crown), z = face - Vector3.Dot(face, y) * y;
        return Cradle.Facing(y, z.LengthSquared() < 1e-8f ? Vector3.Cross(y, Vector3.UnitX) : z);
    }
}
