using System.Numerics;
using Meitou.Data.Characters;
using Meitou.Game.Rendering.Frame;
using Meitou.Modding;
using Meitou.Simulation;

namespace MeitouChildrenOfKenshi;

/// <summary>
/// The bearing of the old (design/aging.md 11; answers 512, 514 and 522): the bent back with the head held up, bent knees, shorter steps and arms that hardly swing. It is laid over the
/// game's own clips as the engine draws them, so it is display alone: no rule reads it, no hit goes by it and nothing of it is saved. One object for the run of the game.
/// <para>The sums are those of the bench on which the player approved it (<c>runs/_lane-posing/elder/old.py</c>, <c>bent</c> and <c>shorter</c>).</para>
/// </summary>
internal sealed class Stoop : IPoseModifier
{
    /// <summary>The name <c>cok-hook-fail</c> knows it by.</summary>
    internal const string HookName = "stoop";

    /// <summary>Before the hold of a carried infant (<see cref="Cradle"/>), which lies on the arm as it finds it.</summary>
    int IPoseModifier.Priority => -10;

    /// <summary>For so long after a change somebody is posed in every frame, also in a pause.</summary>
    private const long FreshFor = 500;

    /// <summary>Replaced as a whole by the serial step, read on the engine's pose threads.</summary>
    private volatile Dictionary<CharacterId, Bearing> _bearings = [];
    private volatile bool _off;
    private long _freshUntil;

    /// <summary>Who bears itself how now; nobody while this is off.</summary>
    internal Dictionary<CharacterId, Bearing> Bearings => _off ? Nobody : _bearings;

    private static readonly Dictionary<CharacterId, Bearing> Nobody = [];

    internal void Set(Dictionary<CharacterId, Bearing> bearings)
    {
        Dictionary<CharacterId, Bearing> was = _bearings;
        if (was.Count == bearings.Count && bearings.All(b => was.TryGetValue(b.Key, out Bearing old) && old == b.Value)) return;

        _bearings = bearings;
        Interlocked.Exchange(ref _freshUntil, Environment.TickCount64 + FreshFor);
    }

    internal void TreatAsMissing() => _off = true;

    bool IPoseModifier.NeedsRepose(long characterKey, CharacterId? character) => !_off && Environment.TickCount64 < Interlocked.Read(ref _freshUntil) && character is { } who && _bearings.ContainsKey(who);

    void IPoseModifier.AdjustPose(in PoseModifierContext context, PosedSkeleton pose)
    {
        if (_off || context.IsRagdoll || context.Character is not { } who || !_bearings.TryGetValue(who, out Bearing bearing)) return;

        Bend(pose, bearing, context.Animations ?? []);
    }

    // ---- the sums ----

    // Choice: whoever lies, crawls, swims, is carried or creeps already has the game's pose: a clip that bends the body itself is not bent further.
    private static readonly string[] AsTheyAre = ["carry me", "crawl", "foetal", "gotobed", "knockout", "sleep", "swim", "crouch", "stealth", "standing up", "back blow"];

    // Bent backs, but no bent knees: the clip has the legs somewhere else.
    private static readonly string[] Seated = ["sitting", "kneeling", "medic", "squat", "pickup", "shoulder lift", "stonemine", "chop"];

    private static bool Begins(string clip, string[] names)
    {
        foreach (string name in names)
            if (clip.StartsWith(name, StringComparison.Ordinal)) return true;
        return false;
    }

    private static readonly string[] Thighs = ["Bip01 L Thigh", "Bip01 R Thigh"], Calves = ["Bip01 L Calf", "Bip01 R Calf"], Feet = ["Bip01 L Foot", "Bip01 R Foot"], Toes = ["Bip01 L Toe0", "Bip01 R Toe0"],
        Arms = ["Bip01 L UpperArm", "Bip01 R UpperArm"], Forearms = ["Bip01 L Forearm", "Bip01 R Forearm"], Hands = ["Bip01 L Hand", "Bip01 R Hand"];
    private static readonly string[] Ground = ["Bip01 L Foot", "Bip01 R Foot", "Bip01 L Toe0", "Bip01 R Toe0"];

    /// <summary>What of a gait's clips plays: how much walking and running, and the mean directions the limbs swing about.</summary>
    private struct Gaits
    {
        internal float Walk, Run, UpperLeft, UpperRight, LowerLeft, LowerRight;

        internal void Add(OldLook.Gait clip, float weight)
        {
            if (clip.Run) Run += weight;
            else Walk += weight;
            UpperLeft += clip.Upper[0] * weight;
            UpperRight += clip.Upper[1] * weight;
            LowerLeft += clip.Lower[0] * weight;
            LowerRight += clip.Lower[1] * weight;
        }

        internal readonly float Moving => Walk + Run;

        internal readonly (float Upper, float Lower) Mean(int side) => side == 0 ? (UpperLeft / Moving, LowerLeft / Moving) : (UpperRight / Moving, LowerRight / Moving);
    }

    internal static void Bend(PosedSkeleton pose, in Bearing bearing, IReadOnlyList<CharacterPose> clips)
    {
        OldLook.Table table = OldLook.Of(bearing.Female);
        Gaits legs = default, arms = default;
        float still = 0, seated = 0;
        foreach (CharacterPose clip in clips)
        {
            if (clip.Animation is not { } name) continue;
            if (table.Gaits.TryGetValue(name, out OldLook.Gait? gait))
            {
                if (gait.Legs) legs.Add(gait, clip.Weight);
                else arms.Add(gait, clip.Weight);
            }
            else if (Begins(name, AsTheyAre)) still = Math.Max(still, clip.Weight);
            else if (Begins(name, Seated)) seated = Math.Max(seated, clip.Weight);
        }

        float whole = 1 - Math.Clamp(still, 0, 1);
        if (whole <= 0) return;

        float before = Lowest(pose), running = Math.Clamp(legs.Run, 0, 1), standing = Math.Clamp(1 - legs.Moving - seated - still, 0, 1);

        // All are turns about the body's own left, so they add up in any order. The swings are read off the clip before anything is bent.
        Span<(float Thigh, float Calf, float Foot, float UpperArm, float Forearm)> turns = stackalloc (float, float, float, float, float)[2];
        float back = (bearing.Back + (bearing.BackRun - bearing.Back) * running) * whole;
        for (int side = 0; side < 2; side++)
        {
            float knee = bearing.Knee * standing;
            turns[side] = (-knee, 2 * knee, -knee, -0.55f * back, 0);
            if (legs.Moving > 0.01f)
            {
                // The share of its swing a limb loses, and how much further ahead the thigh stands for knees that stay bent.
                float less = (1 - bearing.LegsWalk) * legs.Walk + (1 - bearing.LegsRun) * legs.Run, bent = bearing.KneeWalk * legs.Walk + bearing.KneeRun * legs.Run;
                (float upper, float lower) = legs.Mean(side);
                float thigh = Shift(pose, Thighs[side], Calves[side], upper, less) + bent, calf = Shift(pose, Calves[side], Feet[side], lower, less) - bent;
                float foot = Shift(pose, Feet[side], Toes[side], table.Foot, less);
                turns[side].Thigh -= thigh;
                turns[side].Calf += thigh - calf;
                turns[side].Foot += calf - foot;
            }

            if (arms.Moving > 0.01f)
            {
                float less = (1 - bearing.ArmsWalk) * arms.Walk + (1 - bearing.ArmsRun) * arms.Run;
                (float upper, float lower) = arms.Mean(side);
                float arm = Shift(pose, Arms[side], Forearms[side], upper, less), fore = Shift(pose, Forearms[side], Hands[side], lower, less) + bearing.Elbow * arms.Walk;
                turns[side].UpperArm -= arm;
                turns[side].Forearm += arm - fore;
            }
        }

        Turn(pose, "Bip01 Spine", (float)table.Spine[0] * back);
        Turn(pose, "Bip01 Spine1", (float)table.Spine[1] * back);
        Turn(pose, "Bip01 Spine2", (float)table.Spine[2] * back);
        Turn(pose, "Bip01 Neck", 0.15f * back);
        Turn(pose, "Bip01 Head", -back);
        for (int side = 0; side < 2; side++)
        {
            Turn(pose, Arms[side], turns[side].UpperArm);
            Turn(pose, Forearms[side], turns[side].Forearm);
            Turn(pose, Thighs[side], turns[side].Thigh);
            Turn(pose, Calves[side], turns[side].Calf);
            Turn(pose, Feet[side], turns[side].Foot);
        }

        // Bent knees and shorter steps would leave the feet in the air: the hips come down by as much.
        if (pose.Bone(Cradle.Root) is int root && Lowest(pose) - before is var up && float.IsFinite(up) && Math.Abs(up) > 1e-4f) pose.Move(root, new Vector3(0, -up, 0));
    }

    /// <summary>How far a limb's part has to move, in degrees ahead, for its swing about the mean to be this much smaller.</summary>
    private static float Shift(PosedSkeleton pose, string from, string to, float mean, float less)
    {
        if (pose.Bone(from) is not int a || pose.Bone(to) is not int b) return 0;

        Vector3 along = pose.Position(b) - pose.Position(a);
        // A part that is gone has no length and no direction.
        if (along.LengthSquared() < 1e-4f) return 0;

        float ahead = MathF.Atan2(along.Z, -along.Y) * (180 / MathF.PI) - mean;
        return -less * (ahead - 360 * MathF.Round(ahead / 360));
    }

    private static void Turn(PosedSkeleton pose, string name, float degrees)
    {
        if (degrees != 0 && float.IsFinite(degrees) && pose.Bone(name) is int bone) pose.Turn(bone, Quaternion.CreateFromAxisAngle(Vector3.UnitX, degrees * (MathF.PI / 180)));
    }

    private static float Lowest(PosedSkeleton pose)
    {
        float lowest = float.PositiveInfinity;
        foreach (string name in Ground)
            if (pose.Bone(name) is int bone) lowest = Math.Min(lowest, pose.Position(bone).Y);
        return lowest;
    }
}
