using System.Numerics;
using Meitou.Data.Characters;
using Meitou.Modding;

namespace MeitouChildrenOfKenshi;

/// <summary>
/// The hold of the bigger baby and the toddler (V248 A, third addition; answers 429 to 437): it sits on the carrier's left forearm at the front of the hip,
/// the carrier's hand on its left lower leg, its left hand on the carrier's chest, its right arm over the shoulder with the hand on the back. Two things
/// make it. The seat is a point of the carrier's skin and goes with the bones that carry the skin there. And the child is held by pins: a pin is a point
/// of the child and a place on the carrier's skin, and in every frame the child's spine, neck, legs and arms are turned from how it sits on a standing
/// carrier just so far that each point comes back to within a small distance of its place. So it is drawn along as the carrier runs, and nothing is
/// remembered. The places were found once on the growth lane's bench, for a woman and for a man. The axes are <see cref="Hold2"/>'s; the child's own are
/// x to its left, y up, z out of its face, which looks into the carrier.
/// </summary>
/// <remarks>
/// No number here is changed by hand: the block between the two marks is written, and compared, by tools/cok-offline/hip-numbers.py from the bench's
/// files. One that has to change goes to the growth lane.
/// </remarks>
internal static class HipCarry
{
    // ---- what the numbers say ----------------------------------------------------------------------------------------------------------------

    // The bones of the carrier whose skin the child touches, by their place in Bones.
    private const int Pelvis = 0, Spine = 1, Spine1 = 2, Spine2 = 3, Clavicle = 4, Arm = 5, Neck = 6, Head = 7, Breast = 8;

    /// <summary>Their names. A man has no <c>L Boob</c>, and his numbers do not name it.</summary>
    internal static readonly string[] Bones = [Bundle.Bone, "Bip01 Spine", "Bip01 Spine1", "Bip01 Spine2", Cradle.Clavicle, Cradle.Upper, "Bip01 Neck", "Bip01 Head", "L Boob"];

    /// <summary>One leg, in degrees: how far the thigh is spread, raised at the hip, and turned about its own length.</summary>
    internal readonly record struct Leg(float Spread, float Raise, float Twist);

    /// <summary>A skin point of the child as one bone of its own carries it: the bone's share, and the way from its joint, in its axes at rest.</summary>
    internal readonly record struct Skin(string Bone, float Share, Vector3 From);

    /// <summary>A place on the carrier as one bone carries it.</summary>
    /// <param name="Bone">Which of <see cref="Bones"/>.</param>
    /// <param name="Share">The bone's share in the skin there.</param>
    /// <param name="At">Where the child's point is from the bone's joint, in the bone's axes at rest.</param>
    /// <param name="Out">Out of the skin there.</param>
    /// <param name="Way">For a hand: where its fingers point.</param>
    /// <param name="Palm">And where its palm looks.</param>
    internal readonly record struct Spot(int Bone, float Share, Vector3 At, Vector3 Out, Vector3 Way = default, Vector3 Palm = default);

    /// <summary>One pin's place on the carrier, blended from the bones as the skin itself is.</summary>
    /// <param name="In">How deep in the carrier's skin the child's point lies when the carrier stands; below 0 it is that far outside.</param>
    /// <param name="Loose">How far the point may be from its place before it is brought back.</param>
    /// <param name="Deepest">And how deep in the skin it may come.</param>
    internal sealed record Pin(float In, float Loose, float Deepest, Spot[] On);

    /// <summary>One child on one carrier.</summary>
    internal sealed class Child
    {
        /// <summary>The place under its bottom, from the carrier's left hip joint in the pelvis's axes.</summary>
        internal required Vector3 Seat { get; init; }

        /// <summary>Degrees the child is turned from facing straight at the carrier's side towards the front.</summary>
        internal required float Yaw { get; init; }

        /// <summary>Its hip joint from the seat, in its own axes.</summary>
        internal required Vector3 Hips { get; init; }

        /// <summary>Where the carrier's left elbow points, in the chest's axes as the carrier stands.</summary>
        internal required Vector3 Pole { get; init; }

        /// <summary>The carrier's left wrist from the seat, in the child's axes; and where that hand points, and where its palm looks.</summary>
        internal required Vector3 Hand { get; init; }

        internal required Vector3 HandWay { get; init; }
        internal required Vector3 HandPalm { get; init; }

        /// <summary>The shares of <c>Spine</c>, <c>Spine1</c> and <c>Spine2</c> in the skin under the seat; what is left is the pelvis's.</summary>
        internal required Vector3 Rides { get; init; }

        /// <summary>How each of the three is turned from the pelvis as the carrier stands: axis times angle, in radians.</summary>
        internal required Vector3[] Stands { get; init; }

        internal required Leg LeftLeg { get; init; }
        internal required Leg RightLeg { get; init; }

        /// <summary>The child's pinned skin points: the navel, the middle of the chest, and the right jaw or the right side of the neck.</summary>
        internal required Skin[] NavelAt { get; init; }

        internal required Skin[] ChestAt { get; init; }
        internal required Skin[] HeadAt { get; init; }

        /// <summary>The way from each shoulder to its wrist as the child sits on a standing carrier, in the child's axes; and the side its left elbow takes.</summary>
        internal required Vector3 LeftReach { get; init; }

        internal required Vector3 RightReach { get; init; }
        internal required Vector3 LeftElbowSide { get; init; }

        internal required Pin Navel { get; init; }
        internal required Pin Chest { get; init; }
        internal required Pin Shoulder { get; init; }
        internal required Pin Head { get; init; }
        internal required Pin LeftKnee { get; init; }
        internal required Pin RightKnee { get; init; }
        internal required Pin LeftElbow { get; init; }
        internal required Pin RightElbow { get; init; }
        internal required Pin LeftHand { get; init; }
        internal required Pin RightHand { get; init; }

        /// <summary>The places of the right elbow and the right hand on a strong carrier. Muscle stands out at the shoulder further than the child's arm can reach
        /// round, so there the hand lies nearer and the elbow goes over it, the upper arm about level
        /// with the ground.</summary>
        internal required Pin StrongElbow { get; init; }

        internal required Pin StrongHand { get; init; }

        /// <summary>By how much the thickness of the upper arm, the breadth of the collar bone and the depth of the chest count, each beyond a size of 1.</summary>
        internal required Vector3 StrongBy { get; init; }

        /// <summary>How far elbow and hand go from the one place to the other: nothing on a body like the bench's, 1 on the strong two the places were found on.
        /// Choice: up to 1.3 on a still broader one; further the child's upper arm would rise beside its head and its shoulder lose its shape.</summary>
        internal float Strong(Build build) => Math.Clamp(Vector3.Dot(StrongBy, new Vector3(build.UpperArm, build[Clavicle].X, build[Spine2].Z) - Vector3.One), 0, 1.3f);

        /// <summary>The places on a carrier who is very broad as well. No point of the back is in the child's reach there: its arm went straight through the
        /// muscle. It lies over the shoulder still, a woman's about level, a man's rising by some 30 degrees, and the hand rests on the shoulder.</summary>
        internal required Pin BroadElbow { get; init; }

        internal required Pin BroadHand { get; init; }

        /// <summary>By how much the same three sizes count for these.</summary>
        internal required Vector3 BroadBy { get; init; }

        /// <summary>And what they have to come to before anything goes over: more than on any body the look was approved on.</summary>
        internal required float BroadFrom { get; init; }

        /// <summary>How far out of the skin the way there leads halfway, for the elbow and for the hand: the straight way from the back to the shoulder goes through the muscle.</summary>
        internal required Vector2 BroadOver { get; init; }

        /// <summary>How far elbow and hand go on from there to the places on a very broad carrier, 0 to 1.</summary>
        internal float Broad(Build build) => Math.Clamp(Vector3.Dot(BroadBy, new Vector3(build.UpperArm, build[Clavicle].X, build[Spine2].Z) - Vector3.One) - BroadFrom, 0, 1);

        /// <summary>The places of the right hand and the right elbow beyond the bench's own, each with how far they go over to it, one after the other.</summary>
        internal (Pin Hand, Pin Elbow, float Share, Vector2 Over)[] RightGoesTo(Build build)
        {
            float strong = Strong(build), broad = Broad(build);
            return broad > 0 ? [(StrongHand, StrongElbow, strong, default), (BroadHand, BroadElbow, broad, BroadOver)] : strong > 0 ? [(StrongHand, StrongElbow, strong, default)] : [];
        }

        /// <summary>How it sits, seen from the axes it rides in: its face to the carrier's side, its trunk leaning in.</summary>
        internal Quaternion Seated => Hold2.Facing(Vector3.Normalize(new Vector3(-MathF.Sin(Hold2.Radians(Lean)), MathF.Cos(Hold2.Radians(Lean)), 0)),
            Vector3.Normalize(new Vector3(-MathF.Cos(Hold2.Radians(Yaw)), 0, MathF.Sin(Hold2.Radians(Yaw)))));
    }

    // ---- the numbers -------------------------------------------------------------------------------------------------------------------------
    // <numbers>
    internal const float LeanAway = 4f;   // degrees her trunk leans away from the child
    internal const float ClavicleUp = 7f;   // degrees her left shoulder is raised under its weight
    internal const float Lean = 4f;   // degrees its trunk leans in to her
    internal const float Knee = 115f;   // degrees its knees are bent
    internal const float Curl = 6f;   // degrees its back is rounded
    internal const float Turn = 20f;   // degrees its chest is turned to its left, which is her front
    internal const float HeadTurn = 50f;   // and its head, beyond the chest
    internal static readonly Child WomanOne = new()
    {
        Seat = new(0.916f, 2.87f, 1.1f),
        Yaw = -16f,
        Hips = new(0f, 0.4151f, 0f),
        Pole = new(0.5f, -1f, 0.35f),
        Hand = new(0.76f, -0.404f, -0.095f),
        HandWay = new(0.321f, -0.241f, 0.916f),
        HandPalm = new(-0.96f, -0.026f, 0.278f),
        Rides = new(0.019f, 0.012f, 0.372f),
        Stands = [new(0.01442f, -0.0022f, 0.042f), new(0.07991f, 0.01457f, 0.06323f), new(0.02475f, 0.02711f, 0.08265f)],
        LeftLeg = new(12f, 95f, 0f),
        RightLeg = new(38f, 95f, 15f),
        NavelAt = [new("Bip01 Spine", 0.389655f, new(-0.0002f, 0.4029f, 0.7852f)), new("Bip01 Pelvis", 0.338326f, new(-0.0002f, 0.489f, 0.5463f)), new("Bip01 Spine2", 0.272019f, new(-0.0009f, -0.9817f, 0.5435f))],
        ChestAt = [new("Bip01 Spine2", 1f, new(-0.0071f, 0.4894f, 0.6336f))],
        HeadAt = [new("Bip01 Head", 0.994903f, new(-0.6554f, 0.316f, -0.5177f)), new("Bip01 Neck", 0.00509689f, new(-0.583f, 0.226f, 0.0524f))],
        LeftReach = new(-0.42f, -0.5626f, 1.6442f),
        RightReach = new(-0.798f, -0.7306f, 1.0511f),
        LeftElbowSide = new(0.3051f, -0.8813f, -0.3608f),
        Navel = new(-0.0389f, 0.1f, 0.2f, [new(Breast, 0.649f, new(0.4711f, -0.4178f, 0.1657f), new(0.8301f, -0.5575f, -0.0044f)), new(Spine2, 0.351f, new(1.4282f, 0.4626f, 0.9944f), new(0.8301f, -0.5576f, -0.0044f))]),
        Chest = new(-0.1799f, 0.1f, 0.35f, [new(Spine2, 0.842f, new(1.3315f, 1.8918f, 1.0819f), new(0.5576f, 0.5878f, 0.5861f)), new(Breast, 0.158f, new(0.3745f, 1.0114f, 0.2532f), new(0.5576f, 0.5878f, 0.5861f))]),
        Shoulder = new(0.0415f, 0.05f, 0.0415f, [new(Clavicle, 0.516f, new(1.9744f, -0.0349f, 0.0075f), new(0.8662f, 0.2144f, 0.4514f)), new(Arm, 0.484f, new(0.39f, -0.234f, 0.0341f), new(0.8961f, -0.3674f, -0.2491f))]),
        Head = new(-0.2863f, 0.15f, 0.1f, [new(Clavicle, 0.819f, new(1.5181f, 0.8356f, 0.1721f), new(0.2782f, 0.8939f, 0.3515f)), new(Arm, 0.135f, new(0.6168f, 0.7336f, -0.0382f), new(0.78f, 0.5244f, -0.3416f)), new(Spine2, 0.046f, new(1.4578f, 3.2938f, 0.2137f), new(0.1672f, 0.9211f, 0.3515f))]),
        LeftKnee = new(-0.0801f, 0.1f, -0.0801f, [new(Spine2, 0.688f, new(0.6418f, 0.1293f, 1.3571f), new(0.226f, 0.1118f, 0.9677f)), new(Breast, 0.259f, new(-0.3153f, -0.7511f, 0.5284f), new(0.226f, 0.1118f, 0.9677f)), new(Spine1, 0.053f, new(0.6594f, 1.7842f, 1.3363f), new(0.2379f, 0.1689f, 0.9565f))]),
        RightKnee = new(-0.1061f, 0.1f, -0.1061f, [new(Spine2, 0.876f, new(1.4171f, 0.0767f, -0.3031f), new(0.9261f, -0.2055f, -0.3162f)), new(Spine1, 0.124f, new(1.4114f, 1.6544f, -0.3304f), new(0.9252f, -0.2058f, -0.3189f))]),
        LeftElbow = new(-0.6202f, 0f, -0.6202f, [new(Breast, 0.785f, new(0.5843f, 0.8036f, 1.0392f), new(0.3995f, 0.6336f, 0.6626f)), new(Spine2, 0.215f, new(1.5413f, 1.684f, 1.8679f), new(0.3995f, 0.6336f, 0.6626f))]),
        RightElbow = new(-0.224f, 0f, -0.224f, [new(Arm, 0.673f, new(-0.277f, -0.701f, -0.6378f), new(-0.0482f, 0.0208f, -0.9986f)), new(Clavicle, 0.272f, new(2.2569f, -0.3404f, -0.9627f), new(0.4866f, 0.4859f, -0.7261f)), new(Spine2, 0.054f, new(2.3344f, 2.2166f, -0.9211f), new(0.4237f, 0.5415f, -0.7261f))]),
        LeftHand = new(-0.1106f, 0.05f, -0.1106f, [new(Spine2, 0.946f, new(0.6522f, 2f, 1.1379f), new(0.2087f, 0.5024f, 0.8391f), new(-0.8318f, 0.4961f, -0.249f), new(0.1194f, -0.2782f, -0.9531f)), new(Breast, 0.054f, new(-0.3049f, 1.1196f, 0.3093f), new(0.2087f, 0.5024f, 0.8391f), new(-0.8318f, 0.4961f, -0.249f), new(0.1194f, -0.2782f, -0.9531f))]),
        RightHand = new(-0.1021f, 0.05f, -0.1021f, [new(Spine2, 0.845f, new(1.2454f, 1.7377f, -1.0097f), new(0.3015f, -0.2279f, -0.9258f), new(-0.8925f, -0.4167f, -0.1726f), new(-0.0956f, -0.1991f, 0.9753f)), new(Clavicle, 0.108f, new(1.1176f, -0.683f, -1.0514f), new(0.2715f, -0.2629f, -0.9258f), new(-0.9367f, -0.3048f, -0.1726f), new(-0.1192f, -0.1859f, 0.9753f)), new(Arm, 0.046f, new(-1.118f, -0.237f, 0.0698f), new(-0.6235f, -0.4249f, -0.6563f), new(-0.7727f, 0.3584f, 0.524f), new(0.5569f, -0.0136f, 0.8305f))]),
        StrongBy = new(1.0112f, 2.2247f, 0.3742f),
        StrongElbow = new(-0.224f, 0f, -0.224f, [new(Arm, 0.673f, new(0.1343f, -0.4051f, -0.4538f), new(-0.2856f, -0.0315f, -0.9578f)), new(Clavicle, 0.272f, new(2.5558f, -0.1195f, -0.5937f), new(0.433f, 0.104f, -0.8954f)), new(Spine2, 0.054f, new(2.453f, 2.5175f, -0.4952f), new(0.4171f, 0.156f, -0.8954f))]),
        StrongHand = new(-0.1021f, 0.05f, -0.1021f, [new(Spine2, 0.845f, new(1.7193f, 2.0353f, -0.8641f), new(0.4671f, -0.362f, -0.8067f), new(-0.8718f, -0.3406f, -0.352f), new(-0.4671f, 0.362f, 0.8067f)), new(Clavicle, 0.108f, new(1.7368f, -0.4508f, -1.0684f), new(0.4195f, -0.4162f, -0.8067f), new(-0.9068f, -0.2319f, -0.352f), new(-0.4195f, 0.4162f, 0.8067f)), new(Arm, 0.046f, new(-0.6882f, -0.2547f, -0.2348f), new(-0.428f, -0.4974f, -0.7546f), new(-0.9036f, 0.2188f, 0.3683f), new(0.428f, 0.4974f, 0.7546f))]),
        BroadBy = new(1.1246f, 0.1875f, 0.9158f),
        BroadFrom = 0.9759f,
        BroadOver = new(0.6349f, 0.2426f),
        BroadElbow = new(-0.224f, 0f, -0.224f, [new(Arm, 0.711f, new(0.487f, -0.9026f, -0.0288f), new(0.9909f, -0.0719f, -0.1134f)), new(Clavicle, 0.289f, new(2.606f, -0.3878f, 0.1173f), new(0.7282f, 0.2945f, 0.6188f))]),
        BroadHand = new(-0.1021f, 0.05f, -0.1021f, [new(Arm, 0.537f, new(-0.0124f, -0.3529f, -0.3345f), new(0.254f, 0.4474f, -0.8575f), new(-0.9466f, 0.297f, -0.1254f), new(-0.254f, -0.4474f, 0.8575f)), new(Clavicle, 0.424f, new(2.4798f, -0.2618f, -0.6021f), new(0.706f, 0.4605f, -0.5381f), new(-0.5693f, -0.0829f, -0.8179f), new(-0.706f, -0.4605f, 0.5381f)), new(Spine2, 0.039f, new(2.9727f, 2.4192f, -0.5937f), new(0.6446f, 0.5431f, -0.5381f), new(-0.555f, -0.1517f, -0.8179f), new(-0.6446f, -0.5431f, 0.5381f))]),
    };
    internal static readonly Child WomanTwo = new()
    {
        Seat = new(0.916f, 2.83f, 1.1f),
        Yaw = -16f,
        Hips = new(0f, 0.4482f, 0f),
        Pole = new(0.5f, -1.06f, 0.35f),
        Hand = new(0.897f, -0.688f, 0.062f),
        HandWay = new(0.308f, -0.241f, 0.92f),
        HandPalm = new(-0.959f, -0.015f, 0.282f),
        Rides = new(0.019f, 0.012f, 0.371f),
        Stands = [new(0.01442f, -0.0022f, 0.042f), new(0.07991f, 0.01457f, 0.06323f), new(0.02475f, 0.02711f, 0.08265f)],
        LeftLeg = new(14f, 95f, 0f),
        RightLeg = new(38f, 95f, 15f),
        NavelAt = [new("Bip01 Spine", 0.389655f, new(-0.0002f, 0.4599f, 0.9125f)), new("Bip01 Pelvis", 0.338326f, new(-0.0003f, 0.5582f, 0.5469f)), new("Bip01 Spine2", 0.272019f, new(-0.001f, -1.1206f, 0.5316f))],
        ChestAt = [new("Bip01 Spine2", 1f, new(-0.0066f, 0.6418f, 0.6396f))],
        HeadAt = [new("Bip01 Neck", 0.487877f, new(-0.4333f, 0.2373f, -0.1021f)), new("Bip01 Head", 0.409693f, new(-0.4829f, -0.3073f, -0.7201f)), new("Bip01 Spine2", 0.10243f, new(-0.3403f, 2.0716f, 0.0266f))],
        LeftReach = new(-0.4313f, -0.8007f, 1.9446f),
        RightReach = new(-0.7696f, -1.0876f, 1.0184f),
        LeftElbowSide = new(0.3069f, -0.8477f, -0.4328f),
        Navel = new(0.0309f, 0.1f, 0.2f, [new(Breast, 0.652f, new(0.4283f, -0.3563f, 0.155f), new(0.8301f, -0.5575f, -0.0044f)), new(Spine2, 0.348f, new(1.3854f, 0.5241f, 0.9836f), new(0.8301f, -0.5576f, -0.0044f))]),
        Chest = new(-0.3404f, 0.1f, 0.35f, [new(Spine2, 0.926f, new(1.3082f, 2.2438f, 1.073f), new(0.5199f, 0.4882f, 0.701f)), new(Clavicle, 0.041f, new(1.2416f, -0.1884f, 1.0314f), new(0.5755f, 0.4212f, 0.701f)), new(Breast, 0.033f, new(0.3511f, 1.3634f, 0.2443f), new(0.5199f, 0.4882f, 0.701f))]),
        Shoulder = new(-0.1196f, 0.05f, -0.1196f, [new(Clavicle, 0.666f, new(2.0012f, 0.3133f, -0.0374f), new(0.7139f, 0.5344f, 0.4525f)), new(Arm, 0.334f, new(0.5065f, 0.0348f, -0.2091f), new(0.9249f, 0.0148f, -0.38f))]),
        Head = new(-0.5657f, 0.15f, 0.1f, [new(Clavicle, 0.845f, new(1.8132f, 0.9251f, 0.3756f), new(0.4752f, 0.6841f, 0.5534f)), new(Arm, 0.155f, new(0.9596f, 0.6336f, -0.082f), new(0.9348f, 0.2724f, -0.228f))]),
        LeftKnee = new(-0.087f, 0.1f, -0.087f, [new(Spine2, 0.806f, new(0.3223f, 0.1551f, 1.4213f), new(0.0022f, 0.2188f, 0.9758f)), new(Breast, 0.117f, new(-0.6347f, -0.7253f, 0.5926f), new(0.0022f, 0.2188f, 0.9758f)), new(Spine1, 0.077f, new(0.3405f, 1.8077f, 1.4039f), new(0.0122f, 0.2721f, 0.9622f))]),
        RightKnee = new(-0.1147f, 0.1f, -0.1147f, [new(Spine2, 0.855f, new(1.2564f, 0.0914f, -0.5918f), new(0.4374f, -0.2181f, -0.8724f)), new(Spine1, 0.145f, new(1.2462f, 1.6503f, -0.6169f), new(0.4287f, -0.2577f, -0.8659f))]),
        LeftElbow = new(-0.733f, 0f, -0.733f, [new(Breast, 0.768f, new(0.5128f, 0.958f, 1.0863f), new(0.3103f, 0.7107f, 0.6314f)), new(Spine2, 0.232f, new(1.4698f, 1.8384f, 1.915f), new(0.3103f, 0.7107f, 0.6314f))]),
        RightElbow = new(-0.4498f, 0f, -0.4498f, [new(Arm, 0.685f, new(-0.2071f, -0.7456f, -0.877f), new(-0.0746f, 0.0216f, -0.997f)), new(Clavicle, 0.267f, new(2.4968f, -0.3183f, -0.9964f), new(0.5739f, 0.4125f, -0.7074f)), new(Spine2, 0.048f, new(2.5699f, 2.2677f, -0.9548f), new(0.5194f, 0.4794f, -0.7074f))]),
        LeftHand = new(-0.0903f, 0.05f, -0.0903f, [new(Spine2, 1f, new(0.3532f, 2.1149f, 1.0681f), new(-0.0152f, 0.4289f, 0.9032f), new(-0.8731f, 0.4596f, -0.1629f), new(0.0217f, -0.2971f, -0.9546f))]),
        RightHand = new(-0.1041f, 0.05f, -0.1041f, [new(Spine2, 0.848f, new(1.2474f, 1.7304f, -1.0086f), new(0.3064f, -0.2226f, -0.9255f), new(-0.8998f, -0.3988f, -0.1768f), new(-0.18f, -0.0299f, 0.9832f)), new(Clavicle, 0.107f, new(1.1187f, -0.6905f, -1.0502f), new(0.277f, -0.2583f, -0.9255f), new(-0.9417f, -0.2862f, -0.1768f), new(-0.1823f, -0.0077f, 0.9832f)), new(Arm, 0.044f, new(-1.1143f, -0.2537f, 0.1107f), new(-0.6569f, -0.3502f, -0.6677f), new(-0.7384f, 0.3132f, 0.5971f), new(0.6465f, 0.077f, 0.759f))]),
        StrongBy = new(1.0112f, 2.2247f, 0.3742f),
        StrongElbow = new(-0.4498f, 0f, -0.4498f, [new(Arm, 0.685f, new(-0.1329f, -0.3835f, -0.6164f), new(-0.5435f, -0.2504f, -0.8012f)), new(Clavicle, 0.267f, new(2.508f, -0.2406f, -0.8578f), new(0.3191f, -0.2804f, -0.9053f)), new(Spine2, 0.048f, new(2.4259f, 2.3926f, -0.7491f), new(0.3509f, -0.2394f, -0.9053f))]),
        StrongHand = new(-0.1041f, 0.05f, -0.1041f, [new(Spine2, 0.848f, new(1.4356f, 1.6896f, -0.8782f), new(0.341f, -0.316f, -0.8853f), new(-0.8976f, -0.3892f, -0.2068f), new(-0.341f, 0.316f, 0.8853f)), new(Clavicle, 0.107f, new(1.4045f, -0.7152f, -1.0835f), new(0.2999f, -0.3552f, -0.8853f), new(-0.9384f, -0.2769f, -0.2068f), new(-0.2999f, 0.3552f, 0.8853f)), new(Arm, 0.044f, new(-0.9563f, -0.3696f, -0.0159f), new(-0.5669f, -0.3153f, -0.7611f), new(-0.8184f, 0.1102f, 0.564f), new(0.5669f, 0.3153f, 0.7611f))]),
        BroadBy = new(0.7887f, 0.7432f, 0.5208f),
        BroadFrom = 0.7545f,
        BroadOver = new(0.138f, 0.1507f),
        BroadElbow = new(-0.4498f, 0f, -0.4498f, [new(Arm, 0.575f, new(0.4651f, -0.344f, -0.2619f), new(0.7855f, 0.4625f, -0.4112f)), new(Clavicle, 0.425f, new(2.6754f, -0.0479f, -0.1714f), new(0.76f, 0.6353f, 0.1372f))]),
        BroadHand = new(-0.1041f, 0.05f, -0.1041f, [new(Clavicle, 0.457f, new(2.11f, -0.2454f, -0.8842f), new(0.3542f, 0.1712f, -0.9194f), new(-0.885f, -0.2562f, -0.3887f), new(-0.3542f, -0.1712f, 0.9194f)), new(Arm, 0.429f, new(-0.4092f, -0.0128f, -0.2563f), new(-0.3721f, 0.4593f, -0.8066f), new(-0.9096f, -0.0074f, 0.4154f), new(0.3721f, -0.4593f, 0.8066f)), new(Spine2, 0.114f, new(2.542f, 2.378f, -0.8828f), new(0.3307f, 0.2131f, -0.9194f), new(-0.8472f, -0.3622f, -0.3887f), new(-0.3307f, -0.2131f, 0.9194f))]),
    };
    internal static readonly Child ManOne = new()
    {
        Seat = new(0.947f, 2.862f, 1.118f),
        Yaw = -8.6f,
        Hips = new(0f, 0.4151f, 0f),
        Pole = new(0.5f, -1f, 0.35f),
        Hand = new(0.649f, -0.389f, -0.065f),
        HandWay = new(0.36f, -0.239f, 0.902f),
        HandPalm = new(-0.962f, -0.06f, 0.266f),
        Rides = new(0.017f, 0.345f, 0.638f),
        Stands = [new(0.01486f, -0.00194f, 0.04584f), new(0.08028f, 0.01743f, 0.06505f), new(0.02495f, 0.03347f, 0.08121f)],
        LeftLeg = new(6f, 95f, 0f),
        RightLeg = new(58f, 95f, 0f),
        NavelAt = [new("Bip01 Spine", 0.389655f, new(-0.0002f, 0.4029f, 0.7852f)), new("Bip01 Pelvis", 0.338326f, new(-0.0002f, 0.489f, 0.5463f)), new("Bip01 Spine2", 0.272019f, new(-0.0009f, -0.9817f, 0.5435f))],
        ChestAt = [new("Bip01 Spine2", 1f, new(-0.0071f, 0.4894f, 0.6336f))],
        HeadAt = [new("Bip01 Head", 0.994903f, new(-0.6554f, 0.316f, -0.5177f)), new("Bip01 Neck", 0.00509689f, new(-0.583f, 0.226f, 0.0524f))],
        LeftReach = new(-0.7678f, -0.5437f, 1.4601f),
        RightReach = new(-1.2706f, -0.8281f, 0.7049f),
        LeftElbowSide = new(0.2904f, -0.8985f, -0.3293f),
        Navel = new(-0.4111f, 0.1f, 0.2f, [new(Spine2, 0.758f, new(1.437f, 0.4861f, 1.5921f), new(0.7726f, 0.1243f, 0.6226f)), new(Spine1, 0.242f, new(1.4577f, 2.1286f, 1.2104f), new(0.7817f, 0.1696f, 0.6002f))]),
        Chest = new(-0.3829f, 0.1f, 0.35f, [new(Spine2, 0.552f, new(1.3545f, 1.9154f, 1.6923f), new(0.3515f, 0.2648f, 0.898f)), new(Clavicle, 0.448f, new(1.1042f, -0.398f, 1.1419f), new(0.3811f, 0.22f, 0.898f))]),
        Shoulder = new(0.0582f, 0.05f, 0.0582f, [new(Arm, 0.619f, new(0.3514f, 0.0685f, 0.0826f), new(0.8913f, 0.3048f, -0.3358f)), new(Clavicle, 0.381f, new(1.7269f, 0.1237f, 0.0333f), new(0.4469f, 0.7839f, 0.431f))]),
        Head = new(-0.4544f, 0.15f, 0.1f, [new(Clavicle, 0.727f, new(1.2964f, 0.9918f, 0.2661f), new(0.5782f, 0.6538f, 0.488f)), new(Neck, 0.159f, new(1.3711f, 0.3254f, 0.3346f), new(0.4789f, 0.7601f, 0.4392f)), new(Spine2, 0.08f, new(1.3759f, 3.3182f, 0.8166f), new(0.4942f, 0.7194f, 0.488f)), new(Arm, 0.034f, new(0.662f, 1.0127f, 0.0117f), new(0.9472f, 0.124f, -0.2957f))]),
        LeftKnee = new(-0.3602f, 0.1f, -0.3602f, [new(Spine2, 0.543f, new(0.7038f, 0.1503f, 1.9166f), new(0.3299f, -0.0409f, 0.9431f)), new(Spine1, 0.457f, new(0.7358f, 1.8006f, 1.5664f), new(0.3475f, 0.0158f, 0.9375f))]),
        RightKnee = new(-0.0807f, 0.1f, -0.0807f, [new(Spine2, 0.709f, new(1.6393f, 0.0916f, 0.0766f), new(0.9921f, -0.1254f, 0.0082f)), new(Spine1, 0.291f, new(1.6387f, 1.6543f, -0.2849f), new(0.9939f, -0.1104f, -0.0036f))]),
        LeftElbow = new(-1.0397f, 0f, -1.0397f, [new(Spine2, 0.587f, new(1.7699f, 1.6699f, 2.2903f), new(0.3981f, -0.0037f, 0.9173f)), new(Clavicle, 0.413f, new(1.4866f, -0.6923f, 1.7398f), new(0.3947f, -0.0522f, 0.9173f))]),
        RightElbow = new(-0.102f, 0f, -0.102f, [new(Arm, 0.683f, new(-0.2186f, -0.4433f, -0.6437f), new(-0.3357f, 0.0285f, -0.9415f)), new(Clavicle, 0.225f, new(2.1312f, -0.1242f, -0.9098f), new(0.277f, 0.3637f, -0.8893f)), new(Spine2, 0.092f, new(2.3405f, 2.3123f, -0.3594f), new(0.2306f, 0.3948f, -0.8893f))]),
        LeftHand = new(-0.1163f, 0.05f, -0.1163f, [new(Spine2, 0.538f, new(0.9319f, 2.0327f, 1.5225f), new(0.2973f, 0.1905f, 0.9356f), new(-0.7838f, 0.6109f, -0.1117f), new(0.1901f, 0.0647f, -0.9796f)), new(Clavicle, 0.462f, new(0.699f, -0.23f, 0.9721f), new(0.3183f, 0.1528f, 0.9356f), new(-0.7035f, 0.7019f, -0.1117f), new(0.1966f, 0.041f, -0.9796f))]),
        RightHand = new(-0.1077f, 0.05f, -0.1077f, [new(Spine2, 0.855f, new(1.4372f, 1.6511f, -0.7721f), new(0.2826f, 0.0506f, -0.9579f), new(-0.7916f, -0.5687f, -0.2237f), new(-0.0492f, -0.3054f, 0.9509f)), new(Arm, 0.095f, new(-1.2803f, -0.2153f, -0.1495f), new(-0.5303f, -0.239f, -0.8134f), new(-0.8254f, 0.2152f, 0.5219f), new(0.5121f, -0.1039f, 0.8526f)), new(Clavicle, 0.05f, new(1.1541f, -0.6703f, -1.3225f), new(0.2867f, 0.0158f, -0.9579f), new(-0.855f, -0.468f, -0.2237f), new(-0.0861f, -0.2971f, 0.9509f))]),
        StrongBy = new(1.0876f, 1.582f, 1.1865f),
        StrongElbow = new(-0.102f, 0f, -0.102f, [new(Arm, 0.683f, new(0.1071f, 0.1787f, -0.5486f), new(-0.3958f, -0.0193f, -0.9181f)), new(Clavicle, 0.225f, new(2.1028f, 0.5037f, -0.7649f), new(0.3324f, 0.1563f, -0.9301f)), new(Spine2, 0.092f, new(2.4865f, 3.0797f, -0.3648f), new(0.3108f, 0.1957f, -0.9301f))]),
        StrongHand = new(-0.1077f, 0.05f, -0.1077f, [new(Spine2, 0.855f, new(1.8468f, 2.2006f, -0.8681f), new(0.0979f, -0.0333f, -0.9946f), new(-0.8013f, -0.5953f, -0.0589f), new(-0.0979f, 0.0333f, 0.9946f)), new(Arm, 0.095f, new(-0.5892f, 0.0693f, -0.3469f), new(-0.6647f, -0.0317f, -0.7464f), new(-0.743f, 0.1329f, 0.656f), new(0.6647f, 0.0317f, 0.7464f)), new(Clavicle, 0.05f, new(1.454f, -0.1694f, -1.1956f), new(0.0931f, -0.045f, -0.9946f), new(-0.8679f, -0.4933f, -0.0589f), new(-0.0931f, 0.045f, 0.9946f))]),
        BroadBy = new(0.1085f, 0.5408f, 2.2376f),
        BroadFrom = 0.427f,
        BroadOver = new(0.4468f, 0.3144f),
        BroadElbow = new(-0.102f, 0f, -0.102f, [new(Arm, 0.781f, new(0.5314f, -0.3181f, 0.1302f), new(0.884f, 0.4672f, 0.0166f)), new(Clavicle, 0.219f, new(2.4293f, 0.0962f, 0.1806f), new(0.3889f, 0.8259f, 0.4081f))]),
        BroadHand = new(-0.1077f, 0.05f, -0.1077f, [new(Clavicle, 0.497f, new(1.9154f, 0.372f, -0.2125f), new(0.2445f, 0.9605f, 0.133f), new(-0.77f, 0.2757f, -0.5753f), new(-0.2445f, -0.9605f, -0.133f)), new(Arm, 0.486f, new(0.1209f, 0.5192f, 0.2339f), new(0.6813f, 0.7304f, -0.0483f), new(-0.7068f, 0.6735f, 0.2164f), new(-0.6813f, -0.7304f, 0.0483f)), new(Spine2, 0.017f, new(2.358f, 3.0626f, 0.1019f), new(0.1256f, 0.9831f, 0.133f), new(-0.7979f, 0.1798f, -0.5753f), new(-0.1256f, -0.9831f, -0.133f))]),
    };
    internal static readonly Child ManTwo = new()
    {
        Seat = new(0.947f, 2.852f, 1.118f),
        Yaw = -8.6f,
        Hips = new(0f, 0.4482f, 0f),
        Pole = new(0.5f, -1f, 0.35f),
        Hand = new(0.729f, -0.552f, 0.149f),
        HandWay = new(0.36f, -0.239f, 0.902f),
        HandPalm = new(-0.962f, -0.06f, 0.266f),
        Rides = new(0.017f, 0.345f, 0.638f),
        Stands = [new(0.01486f, -0.00194f, 0.04584f), new(0.08028f, 0.01743f, 0.06505f), new(0.02495f, 0.03347f, 0.08121f)],
        LeftLeg = new(6f, 95f, 0f),
        RightLeg = new(60f, 95f, 0f),
        NavelAt = [new("Bip01 Spine", 0.389655f, new(-0.0002f, 0.4599f, 0.9125f)), new("Bip01 Pelvis", 0.338326f, new(-0.0003f, 0.5582f, 0.5469f)), new("Bip01 Spine2", 0.272019f, new(-0.001f, -1.1206f, 0.5316f))],
        ChestAt = [new("Bip01 Spine2", 1f, new(-0.0066f, 0.6418f, 0.6396f))],
        HeadAt = [new("Bip01 Head", 0.994903f, new(-0.679f, 0.2808f, -0.5433f)), new("Bip01 Neck", 0.00509689f, new(-0.6093f, 0.4353f, 0.055f))],
        LeftReach = new(-0.6691f, -0.6971f, 1.9123f),
        RightReach = new(-1.0674f, -1.77f, 0.3341f),
        LeftElbowSide = new(0.3414f, -0.8715f, -0.352f),
        Navel = new(-0.3866f, 0.1f, 0.2f, [new(Spine2, 0.814f, new(1.3957f, 0.5776f, 1.5857f), new(0.7726f, 0.1243f, 0.6226f)), new(Spine1, 0.186f, new(1.415f, 2.219f, 1.1997f), new(0.7817f, 0.1696f, 0.6002f))]),
        Chest = new(-0.4718f, 0.1f, 0.35f, [new(Clavicle, 0.6f, new(1.1298f, -0.0163f, 1.1352f), new(0.3727f, 0.2666f, 0.8888f)), new(Spine2, 0.4f, new(1.3334f, 2.2973f, 1.6856f), new(0.3374f, 0.31f, 0.8888f))]),
        Shoulder = new(-0.2306f, 0.05f, -0.2306f, [new(Arm, 0.554f, new(0.4996f, 0.3204f, -0.1664f), new(0.8363f, 0.5438f, -0.0706f)), new(Clavicle, 0.446f, new(1.7551f, 0.502f, -0.0099f), new(0.0876f, 0.8052f, 0.5865f))]),
        Head = new(-0.6126f, 0.15f, 0.1f, [new(Neck, 0.68f, new(1.2155f, 0.8739f, 0.2739f), new(0.9455f, 0.3097f, 0.1009f)), new(Clavicle, 0.174f, new(1.2243f, 1.5598f, 0.2375f), new(0.979f, 0.16f, 0.1266f)), new(Head, 0.146f, new(1.0481f, -0.7143f, -0.321f), new(0.987f, 0.1092f, -0.1181f))]),
        LeftKnee = new(-0.3294f, 0.1f, -0.3294f, [new(Spine2, 0.561f, new(0.3956f, 0.2043f, 1.9325f), new(0.0077f, 0.0164f, 0.9998f)), new(Spine1, 0.439f, new(0.4272f, 1.8509f, 1.5852f), new(0.0255f, 0.0715f, 0.9971f))]),
        RightKnee = new(-0.0906f, 0.1f, -0.0906f, [new(Spine2, 0.784f, new(1.5871f, 0.1332f, -0.2651f), new(0.9414f, -0.1875f, -0.2805f)), new(Spine1, 0.216f, new(1.5798f, 1.6764f, -0.6273f), new(0.939f, -0.189f, -0.2875f))]),
        LeftElbow = new(-1.1068f, 0f, -1.1068f, [new(Spine2, 0.605f, new(1.566f, 1.9186f, 2.4029f), new(0.2973f, 0.1905f, 0.9356f)), new(Clavicle, 0.395f, new(1.3145f, -0.4205f, 1.8525f), new(0.3183f, 0.1528f, 0.9356f))]),
        RightElbow = new(-0.0921f, 0f, -0.0921f, [new(Arm, 0.806f, new(-0.1468f, -0.628f, -0.6634f), new(-0.3715f, 0.0273f, -0.928f)), new(Clavicle, 0.153f, new(2.3595f, -0.2576f, -0.7986f), new(0.3665f, 0.3123f, -0.8764f)), new(Spine2, 0.041f, new(2.5834f, 2.2076f, -0.2482f), new(0.3257f, 0.3547f, -0.8764f))]),
        LeftHand = new(-0.1638f, 0.05f, -0.1638f, [new(Spine2, 0.535f, new(0.461f, 2.2669f, 1.5673f), new(-0.0353f, 0.2892f, 0.9566f), new(-0.8946f, 0.3335f, -0.2974f), new(0.2307f, -0.2252f, -0.9466f)), new(Clavicle, 0.465f, new(0.2602f, 0.0598f, 1.0169f), new(0.0002f, 0.2913f, 0.9566f), new(-0.8473f, 0.4401f, -0.2974f), new(0.2015f, -0.2517f, -0.9466f))]),
        RightHand = new(-0.0977f, 0.05f, -0.0977f, [new(Spine2, 1f, new(1.7355f, 1.0915f, -0.5237f), new(0.7044f, -0.186f, -0.685f), new(-0.5375f, -0.8002f, -0.2659f), new(-0.4369f, -0.0053f, 0.8994f))]),
        StrongBy = new(1.0876f, 1.582f, 1.1865f),
        StrongElbow = new(-0.0921f, 0f, -0.0921f, [new(Arm, 0.806f, new(0.0609f, -0.065f, -0.6859f), new(-0.4603f, -0.4025f, -0.7913f)), new(Clavicle, 0.153f, new(2.4143f, 0.3499f, -0.8898f), new(0.5346f, -0.2687f, -0.8013f)), new(Spine2, 0.041f, new(2.8545f, 2.9545f, -0.5151f), new(0.5633f, -0.2015f, -0.8013f))]),
        StrongHand = new(-0.0977f, 0.05f, -0.0977f, [new(Spine2, 1f, new(2.14f, 1.6741f, -0.6523f), new(0.1996f, -0.4244f, -0.8832f), new(-0.752f, -0.6442f, 0.1396f), new(-0.1996f, 0.4244f, 0.8832f))]),
        BroadBy = new(1.9615f, 1.5321f, 2.3768f),
        BroadFrom = 2.5394f,
        BroadOver = new(0.0002f, 0.0187f),
        BroadElbow = new(-0.0921f, 0f, -0.0921f, [new(Arm, 0.781f, new(0.4522f, 0.2368f, -0.0281f), new(0.8838f, 0.4676f, 0.0163f)), new(Clavicle, 0.219f, new(2.4442f, 0.3759f, -0.1228f), new(0.3881f, 0.8241f, 0.4126f))]),
        BroadHand = new(-0.0977f, 0.05f, -0.0977f, [new(Arm, 0.459f, new(-0.2325f, 0.2856f, -0.305f), new(-0.3237f, 0.5903f, -0.7394f), new(-0.9071f, -0.4159f, 0.065f), new(0.3237f, -0.5903f, 0.7394f)), new(Clavicle, 0.439f, new(2.2886f, -0.0607f, -0.8568f), new(0.2901f, 0.2927f, -0.9111f), new(-0.4769f, -0.7812f, -0.4028f), new(-0.2901f, -0.2927f, 0.9111f)), new(Spine2, 0.102f, new(2.8494f, 2.5695f, -0.5588f), new(0.2523f, 0.3259f, -0.9111f), new(-0.3782f, -0.8335f, -0.4028f), new(-0.2523f, -0.3259f, 0.9111f))]),
    };
    // </numbers>

    /// <summary>
    /// The child at a step of the carried days on a carrier: at the second as the bench has a girl of about one year, at the third one of about two.
    /// Choice: one of the two for the whole step, also where the child is drawn between them in age. Its arms reach their places from its own
    /// shoulders at any size.
    /// </summary>
    /// <param name="man">A carrier without breasts, by the skeleton.</param>
    internal static Child At(int step, bool man) => step < Bundle.Steps ? man ? ManOne : WomanOne : man ? ManTwo : WomanTwo;

    /// <summary>Whether this skeleton is a man's.</summary>
    internal static bool IsMan(PosedSkeleton pose) => pose.Bone(Bones[Breast]) is null;

    /// <summary>
    /// The size each of <see cref="Bones"/> is drawn at by the carrier's own body, in the bone's axes. The places above are of the bench's bare body with
    /// every size 1; on a broader one the skin lies further out, and the hand sank into a woman's back (seen in the game).
    /// The engine sizes the skin about the bone's joint, and so are the places here.
    /// </summary>
    internal sealed class Build(Vector3[] sizes) : IEquatable<Build>
    {
        internal static readonly Build Bare = new([.. Enumerable.Repeat(Vector3.One, Bones.Length)]);

        internal Vector3 this[int bone] => sizes[bone];

        public bool Equals(Build? other) => other is not null && sizes.AsSpan().SequenceEqual(other.Sizes);

        public override bool Equals(object? other) => Equals(other as Build);

        public override int GetHashCode() => sizes[Spine2].GetHashCode();

        private Vector3[] Sizes => sizes;

        /// <summary>
        /// Whether the upper arm is thicker than the bench's, 0 to 1: the child's right shoulder, which lies against it, gets <see cref="ShoulderRoom"/> there.
        /// Choice: whole from a quarter thicker on.
        /// </summary>
        internal float Thick => Math.Clamp((UpperArm - 1) * 4, 0, 1);

        /// <summary>How thick the left upper arm is, the mean of its two ways across.</summary>
        internal float UpperArm => (sizes[Arm].X + sizes[Arm].Z) / 2;
    }

    // Choice: a centimetre more for the hands, out of the skin, for what the carrier wears.
    internal const float Clothes = 0.1f;

    internal const float ShoulderRoom = 0.1f;

    // ---- the carrier's side ------------------------------------------------------------------------------------------------------------------

    /// <summary>
    /// Poses the carrier's left arm under the child, after the trunk, and tells where the child's hips are to be. The arm is led to a point on the child,
    /// not pointed by angles.
    /// </summary>
    /// <param name="size">A real unit in the carrier's: 1 over the size the carrier is drawn at.</param>
    /// <param name="on">How much of the hold shows.</param>
    internal static BundlePose Carry(PosedSkeleton pose, Child child, Build build, int pelvis, int leftHip, int chest, float size, float on)
    {
        SkeletonRig rig = pose.Rig;
        int clavicle = pose.Bone(Cradle.Clavicle)!.Value, upper = pose.Bone(Cradle.Upper)!.Value, fore = pose.Bone(Cradle.Fore)!.Value, hand = pose.Bone(Cradle.Hand)!.Value;

        // The trunk leans a little away from the weight.
        if (pose.Bone(Bones[Spine]) is int spine) pose.Turn(spine, Quaternion.CreateFromAxisAngle(Vector3.Transform(Vector3.UnitZ, Hold2.Rest(pose, chest)), Hold2.Radians(LeanAway) * on));

        Quaternion trunk = Hold2.Rest(pose, chest);
        (Vector3 seat, Quaternion axes) = Seat(pose, child, build, pelvis, leftHip);
        Quaternion turn = Quaternion.Normalize(axes * child.Seated);
        Vector3 hips = seat + Vector3.Transform(child.Hips, turn) * size;

        // The elbow is aimed in the axes the child rides in, so that the arm keeps its lie against the child while the chest swings.
        Vector3 pole = Vector3.Transform(Vector3.Transform(Vector3.Normalize(child.Pole), Standing(child, Spine2)), axes);
        Hold2.Blend(pose, clavicle, Quaternion.Normalize(trunk * Quaternion.CreateFromAxisAngle(Vector3.UnitZ, Hold2.Radians(ClavicleUp)) * Hold2.Bind(rig, clavicle)), on);
        Vector3 shoulder = pose.Position(upper), at = pose.Position(fore);
        (Vector3 elbow, Vector3 wrist) = Reach(shoulder, seat + Vector3.Transform(child.Hand, turn) * size, Vector3.Distance(shoulder, at), Vector3.Distance(at, pose.Position(hand)), pole);
        Vector3 upperWay = Vector3.Normalize(elbow - shoulder), foreWay = Vector3.Normalize(wrist - elbow), bend = Vector3.Normalize(Vector3.Cross(upperWay, foreWay));
        Vector3 hinge = Vector3.Cross(Hold2.Along(rig, upper, fore), Vector3.UnitZ);

        // The inside of the arm looks to the child, as its face looks into the carrier.
        Hold2.Blend(pose, upper, Hold2.Aim(rig, upper, fore, upperWay, hinge, bend), on);
        Hold2.Blend(pose, fore, Hold2.Aim(rig, fore, hand, foreWay, hinge, Vector3.Normalize(bend + Vector3.Transform(Vector3.UnitZ, turn))), on);
        Hold2.Blend(pose, hand, Hold2.AimHand(rig, hand, fore, Vector3.Normalize(Vector3.Transform(child.HandWay, turn)), hinge, Vector3.Normalize(Vector3.Transform(child.HandPalm, turn))), on);
        return new BundlePose(hips, turn, [], [hips]);
    }

    /// <summary>
    /// The seat and the axes the child rides in, which are the pelvis's as the carrier stands. The spine turns by some 25 degrees against the pelvis in a
    /// walk and the skin under the child goes with it, so on the pelvis bone alone the child slid along the waist. The seat is taken as a point of each
    /// bone that carries that skin, as the carrier stands, and blended by the skin's shares.
    /// Choice: it is a place on the carrier and goes with the carrier's size and build, as the pins do; the bench has a carrier of size 1 alone.
    /// </summary>
    private static (Vector3 Seat, Quaternion Axes) Seat(PosedSkeleton pose, Child child, Build build, int pelvis, int leftHip)
    {
        Quaternion hers = Hold2.Rest(pose, pelvis);
        Vector3 onPelvis = pose.Position(leftHip) + Vector3.Transform(child.Seat * build[Pelvis], hers);
        if (pose.Bone(Bones[Spine]) is not int low || pose.Bone(Bones[Spine1]) is not int middle || pose.Bone(Bones[Spine2]) is not int high) return (onPelvis, hers);

        // Where the joints and the seat are as the carrier stands, from the pelvis's joint in its axes.
        var bind = pose.Rig.BindPosition;
        Vector3 rest = bind[leftHip] - bind[pelvis] + child.Seat, joint = Vector3.Zero;
        float left = 1 - child.Rides.X - child.Rides.Y - child.Rides.Z;
        Vector3 seat = onPelvis * left;
        Quaternion axes = hers * left, stood = Quaternion.Identity;
        int before = pelvis;
        for (int i = Spine; i <= Spine2; i++)
        {
            int bone = i == Spine ? low : i == Spine1 ? middle : high;
            float share = i == Spine ? child.Rides.X : i == Spine1 ? child.Rides.Y : child.Rides.Z;
            joint += Vector3.Transform(bind[bone] - bind[before], stood);
            stood = Standing(child, i);
            before = bone;
            Quaternion now = Hold2.Rest(pose, bone), carried = Quaternion.Normalize(now * Quaternion.Conjugate(stood));
            seat += share * (pose.Position(bone) + Vector3.Transform(Vector3.Transform(rest - joint, Quaternion.Conjugate(stood)) * build[i], now));
            axes += (Quaternion.Dot(carried, hers) < 0 ? -carried : carried) * share;
        }

        return (seat, Quaternion.Normalize(axes));
    }

    private static Quaternion Standing(Child child, int bone)
    {
        Vector3 turn = child.Stands[bone - Spine];
        return turn.LengthSquared() < 1e-12f ? Quaternion.Identity : Quaternion.CreateFromAxisAngle(Vector3.Normalize(turn), turn.Length());
    }

    // ---- from the carrier to the child -------------------------------------------------------------------------------------------------------

    /// <summary>
    /// A carrier as posed in one frame, seen from the joint of the pelvis in its axes: <see cref="Bones"/>, each joint and its turn from rest, and the child's
    /// hip joint and axes. Seen from there because the engine draws the child on the pelvis as it is in the same frame (<see cref="HipAnchor"/>).
    /// </summary>
    /// <param name="Seconds">The time of the frame.</param>
    /// <param name="Bind">How the pelvis bone itself is turned at rest.</param>
    internal sealed record Ride(Vector3[] At, Quaternion[] Turn, Vector3 Hips, Quaternion Axes, double Seconds, Quaternion Bind);

    /// <summary>What the child goes by, of a carrier that <see cref="Carry"/> has posed.</summary>
    internal static Ride Seen(PosedSkeleton pose, int pelvis, in BundlePose baby, double seconds)
    {
        Quaternion back = Quaternion.Conjugate(Hold2.Rest(pose, pelvis));
        Vector3 from = pose.Position(pelvis);
        var at = new Vector3[Bones.Length];
        var turn = new Quaternion[Bones.Length];
        for (int i = 0; i < Bones.Length; i++)
        {
            // A bone this skeleton lacks counts as lying at rest on the pelvis; the numbers of its sex do not ask for it.
            (at[i], turn[i]) = pose.Bone(Bones[i]) is int bone ? (Vector3.Transform(pose.Position(bone) - from, back), Quaternion.Normalize(back * Hold2.Rest(pose, bone))) : (Vector3.Zero, Quaternion.Identity);
        }

        return new Ride(at, turn, Vector3.Transform(baby.Position - from, back), Quaternion.Normalize(back * baby.Rotation), seconds, Hold2.Bind(pose.Rig, pelvis));
    }

    /// <summary>Above so many seconds between two frames a straight line through them misses by more than the last frame does: at a run from about 12 frames a
    /// second down, on the bench's clips (runs/_lane-building/one-frame-late.py).</summary>
    internal const double Far = 1 / 12.0;

    /// <summary>
    /// The carrier as it very nearly is in the frame that is about to be posed. The engine poses carrier and child at once, on threads of its own, so the
    /// child can only read frames that are done. The last two are carried on in a straight line, which halves what it trails (the sitting, 2026-12-28).
    /// The plain last frame counts where no line can be drawn: no time has passed between the two (a pause, in which the last frame is the right one), too
    /// much has, or there is one alone (after a load, or a jump).
    /// </summary>
    internal static Ride Ahead(Ride last, Ride? before)
    {
        if (before is null || last.Seconds - before.Seconds is <= 0 or > Far) return last;

        return last with
        {
            At = [.. last.At.Zip(before.At, static (now, was) => 2 * now - was)], Turn = [.. last.Turn.Zip(before.Turn, On)],
            Hips = 2 * last.Hips - before.Hips, Axes = On(last.Axes, before.Axes),
        };

        static Quaternion On(Quaternion now, Quaternion was) => Quaternion.Normalize(now * Quaternion.Conjugate(was) * now);
    }

    // ---- the child's side --------------------------------------------------------------------------------------------------------------------

    // Degrees by which an elbow is tried further round the line from shoulder to wrist, to either side, until it is out of the carrier.
    private static readonly float[] Aside = [0, 8, -8, 16, -16, 24, -24, 32, -32, 40, -40, 50, -50, 60, -60];

    /// <summary>
    /// Sets the child's own bones, seen from its hips as they are posed; nothing of the game's clip of a carried body may stay in them. First it sits as
    /// on a standing carrier. Then each pin, one after another from the hips outwards, turns the part it belongs to the shortest way that brings its point
    /// back to within its distance, and no further.
    /// </summary>
    /// <param name="her">The carrier (<see cref="Ahead"/>).</param>
    /// <param name="scale">The size the carrier is drawn at.</param>
    internal static void Pose(PosedSkeleton pose, Child child, Ride her, Build build, float scale, float clothes = Clothes)
    {
        if (pose.Bone(Bundle.Bone) is not int pelvis) return;

        SkeletonRig rig = pose.Rig;
        Quaternion hips = Hold2.Rest(pose, pelvis), own = Quaternion.Conjugate(hips), into = Quaternion.Conjugate(her.Axes);

        // 1. As it sits.
        Quaternion spine = About(Vector3.UnitY, 0.3f * Turn) * About(Vector3.UnitX, 0.3f * Curl), spine1 = spine * About(Vector3.UnitY, 0.35f * Turn) * About(Vector3.UnitX, 0.35f * Curl);
        Quaternion trunk = spine1 * About(Vector3.UnitY, 0.35f * Turn) * About(Vector3.UnitX, 0.35f * Curl);
        Set(Bones[Spine], spine);
        Set(Bones[Spine1], spine1);
        Set(Bones[Spine2], trunk);
        Set(Bones[Neck], trunk);
        Set(Bones[Head], trunk * About(Vector3.UnitY, HeadTurn));
        Set("Bip01 L Clavicle", trunk);
        Set("Bip01 R Clavicle", trunk);
        Legs("L", 1, child.LeftLeg);
        Legs("R", -1, child.RightLeg);

        // 2. The trunk. The right shoulder comes after the chest and has the last word, or the arm would go through the carrier's shoulder at a run.
        Bring(Bones[Spine], () => Point(child.NavelAt), child.Navel);
        Bring(Bones[Spine1], () => Point(child.ChestAt), child.Chest);
        Bring(Bones[Spine1], () => Joint("Bip01 R UpperArm"), child.Shoulder, build.Thick * ShoulderRoom);
        Bring(Bones[Neck], () => Point(child.HeadAt), child.Head);

        // 3. Legs and arms.
        Bring("Bip01 L Thigh", () => Joint("Bip01 L Calf"), child.LeftKnee);
        Bring("Bip01 R Thigh", () => Joint("Bip01 R Calf"), child.RightKnee);
        Quaternion swung = pose.Bone(Bones[Spine2]) is int chest ? Quaternion.Normalize(own * Hold2.Rest(pose, chest) * Quaternion.Conjugate(trunk)) : Quaternion.Identity;
        Hold("L", -1, child.LeftReach, child.LeftHand, child.LeftElbow, Vector3.Transform(child.LeftElbowSide, swung));
        Hold("R", 1, child.RightReach, child.RightHand, child.RightElbow, null, child.RightGoesTo(build));

        void Set(string name, Quaternion turn)
        {
            if (pose.Bone(name) is not int bone) return;

            pose.Turn(bone, Quaternion.Normalize(hips * turn * Hold2.Bind(rig, bone) * Quaternion.Conjugate(pose.Rotation(bone))));
        }

        void Legs(string side, int outward, Leg leg)
        {
            Quaternion thigh = About(Vector3.UnitY, outward * leg.Spread) * About(Vector3.UnitX, -leg.Raise) * About(Vector3.UnitY, leg.Twist), shin = thigh * About(Vector3.UnitX, Knee);
            Set($"Bip01 {side} Thigh", thigh);
            Set($"Bip01 {side} Calf", shin);
            Set($"Bip01 {side} Foot", shin);
            Set($"Bip01 {side} Toe0", shin);
        }

        // Everything of the child, from its hip joint in its axes.
        Vector3 From(int bone) => Vector3.Transform(pose.Position(bone) - pose.Position(pelvis), own);
        Vector3? Joint(string name) => pose.Bone(name) is int bone ? From(bone) : null;
        Vector3? Point(Skin[] skin)
        {
            Vector3 at = Vector3.Zero;
            foreach (Skin one in skin)
            {
                if (pose.Bone(one.Bone) is not int bone) return null;

                at += one.Share * (From(bone) + Vector3.Transform(one.From, own * Hold2.Rest(pose, bone)));
            }

            return at;
        }

        // And of the carrier. How far the child's point is from the skin is a real length and does not go with the carrier's size.
        Vector3 Hers(int bone, Vector3 way) => Vector3.Transform(Vector3.Transform(way, her.Turn[bone]), into);
        (Vector3 At, Vector3 Out) Place(Pin pin, float further, IEnumerable<(Pin Pin, float Share, float Over)>? then = null)
        {
            if (then is not null)
            {
                (Vector3 one, Vector3 up) = Place(pin, further);
                foreach ((Pin next, float share, float over) in then)
                {
                    (Vector3 two, Vector3 away) = Place(next, further);
                    (one, up) = (Vector3.Lerp(one, two, share), Vector3.Normalize(Vector3.Lerp(up, away, share)));
                    if (over > 0) one += up * (4 * share * (1 - share) * over);
                }

                return (one, up);
            }

            Vector3 at = Vector3.Zero, off = Vector3.Zero;
            foreach (Spot spot in pin.On)
            {
                Vector3 skin = (spot.At + spot.Out * pin.In) * build[spot.Bone], outward = Hers(spot.Bone, spot.Out);
                at += spot.Share * ((Vector3.Transform(her.At[spot.Bone] - her.Hips, into) + Hers(spot.Bone, skin)) * scale + outward * (further - pin.In));
                off += spot.Share * outward;
            }

            return (at, Vector3.Normalize(off));
        }

        // Where a point has to go: to its place as near as the pin asks, and out of the skin as far as it asks.
        Vector3 Goal(Vector3 point, Pin pin, float further = 0, IEnumerable<(Pin Pin, float Share, float Over)>? then = null)
        {
            (Vector3 place, Vector3 off) = Place(pin, further, then);
            Vector3 way = place - point;
            float far = way.Length();
            Vector3 goal = far > pin.Loose ? place - way / far * pin.Loose : point;
            float deep = pin.In - Vector3.Dot(goal - place, off);
            return deep > pin.Deepest ? goal + off * (deep - pin.Deepest) : goal;
        }

        void Bring(string name, Func<Vector3?> of, Pin pin, float further = 0)
        {
            if (pose.Bone(name) is not int bone || of() is not { } point) return;

            Vector3 goal = Goal(point, pin, further), joint = From(bone);
            if (Vector3.DistanceSquared(goal, point) < 1e-12f) return;

            pose.Turn(bone, Quaternion.Normalize(hips * Swing(point - joint, goal - joint) * own));
        }

        // Each bone is swung the shortest way from where it points at rest, or its shoulder, which has no twist bone, would collapse. The left elbow keeps to
        // the side it has as the child sits; the right one has a place of its own, or the arm would not stay over the carrier's shoulder.
        void Hold(string side, int palmX, Vector3 reach, Pin at, Pin elbows, Vector3? elbowSide, params (Pin Hand, Pin Elbow, float Share, Vector2 Over)[] then)
        {
            if (pose.Bone($"Bip01 {side} UpperArm") is not int upper || pose.Bone($"Bip01 {side} Forearm") is not int fore || pose.Bone($"Bip01 {side} Hand") is not int hand) return;

            Vector3 above = AtRest(upper, fore), below = AtRest(fore, hand), shoulder = From(upper), goal = Goal(shoulder + Vector3.Transform(reach, swung), at, clothes, then.Select(static one => (one.Hand, one.Share, one.Over.Y)));
            (Vector3 place, Vector3 off) = Place(elbows, 0, then.Select(static one => (one.Elbow, one.Share, one.Over.X)));
            Vector3 elbow = default, wrist = default;
            foreach (float aside in Aside)
            {
                (elbow, wrist) = Reach(shoulder, goal, above.Length(), below.Length(), elbowSide ?? place - (shoulder + goal) / 2, aside);
                if (elbowSide is null || elbows.In - Vector3.Dot(elbow - place, off) <= MathF.Max(elbows.In, 0) + 0.03f) break;
            }

            Quaternion upperTurn = Swing(above, elbow - shoulder), foreTurn = Quaternion.Normalize(Swing(Vector3.Transform(below, upperTurn), wrist - elbow) * upperTurn);
            Vector3 way = Vector3.Zero, palm = Vector3.Zero;
            foreach ((Pin pin, float share) in then.Select(static one => (one.Hand, one.Share)).Prepend((at, 1)))
            {
                (way, palm) = (way * (1 - share), palm * (1 - share));
                foreach (Spot spot in pin.On)
                {
                    way += share * spot.Share * Hers(spot.Bone, spot.Way);
                    palm += share * spot.Share * Hers(spot.Bone, spot.Palm);
                }
            }

            // The hand goes on along its forearm at rest, its palm to the thigh; it is laid along the way it has on the carrier, then rolled until the palm
            // looks as it did there.
            way = Vector3.Normalize(way);
            Vector3 rest = Vector3.Normalize(below), inner = new(palmX, 0, 0);
            Quaternion laid = Quaternion.Normalize(Swing(Vector3.Transform(rest, foreTurn), way) * foreTurn);
            Vector3 now = Vector3.Transform(Vector3.Normalize(inner - Vector3.Dot(inner, rest) * rest), laid);
            palm = Vector3.Normalize(palm - Vector3.Dot(palm, way) * way);
            Quaternion roll = Quaternion.CreateFromAxisAngle(way, MathF.Atan2(Vector3.Dot(Vector3.Cross(now, palm), way), Vector3.Dot(now, palm)));
            Set($"Bip01 {side} UpperArm", upperTurn);
            Set($"Bip01 {side} Forearm", foreTurn);
            Set($"Bip01 {side} Hand", roll * laid);
        }

        // The way from one joint to the next as it is at rest, at the child's own size.
        Vector3 AtRest(int bone, int next) => Vector3.Transform(pose.Position(next) - pose.Position(bone), Quaternion.Conjugate(Hold2.Rest(pose, bone)));
    }

    // ---- the tools ---------------------------------------------------------------------------------------------------------------------------

    private static Quaternion About(Vector3 axis, float degrees) => Quaternion.CreateFromAxisAngle(axis, Hold2.Radians(degrees));

    /// <summary>Two bones to a point: the elbow on the side of <paramref name="pole"/>, and the wrist at the point or as near as the arm reaches.</summary>
    /// <param name="aside">Degrees the elbow is turned further about the line from shoulder to wrist.</param>
    internal static (Vector3 Elbow, Vector3 Wrist) Reach(Vector3 shoulder, Vector3 to, float above, float below, Vector3 pole, float aside = 0)
    {
        Vector3 reach = to - shoulder, way = Vector3.Normalize(reach);
        float far = Math.Clamp(reach.Length(), MathF.Abs(above - below) + 0.01f, above + below - 0.01f), along = (above * above - below * below + far * far) / (2 * far);
        Vector3 side = Vector3.Normalize(pole - Vector3.Dot(pole, way) * way);
        if (aside != 0) side = Vector3.Transform(side, About(way, aside));
        return (shoulder + way * along + side * MathF.Sqrt(MathF.Max(above * above - along * along, 0)), shoulder + way * far);
    }

    /// <summary>The shortest turn from one direction to another.</summary>
    private static Quaternion Swing(Vector3 from, Vector3 to)
    {
        Vector3 a = Vector3.Normalize(from), b = Vector3.Normalize(to), axis = Vector3.Cross(a, b);
        return axis.LengthSquared() < 1e-12f ? Quaternion.Identity : Quaternion.Normalize(new Quaternion(axis, 1 + Vector3.Dot(a, b)));
    }
}
