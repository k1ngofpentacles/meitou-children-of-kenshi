using System.Collections.Concurrent;
using System.Numerics;
using System.Runtime.InteropServices;
using Meitou.Data.Characters;
using Meitou.Data.Fcs;
using Meitou.Modding;
using Meitou.Simulation;
using Meitou.Simulation.Carrying;

namespace MeitouChildrenOfKenshi;

/// <summary>
/// The hold of a carried infant (design/look.md 3.11; V78 j; V247): the wrapped newborn of the first step lies curled along the carrier's left
/// forearm by <see cref="Hold2"/>, the bigger baby and the toddler sit on that forearm at the hip by <see cref="HipCarry"/> (V248 A). Two things make it:
/// where the infant hangs, which the serial step sets on it, and how the two are posed, which this object does as the engine draws them. All or
/// none. The newborn's bones are bent beside that, in her arms, on the ground and in a bed alike (V247 C 5). It is display alone: no rule reads any of it,
/// nothing of it is saved, and after a load it comes back by itself, because every step goes by who carries whom now. One object for the run of
/// the game, as the engine takes a pose modifier only in <c>Initialize</c>.
/// Choice: the carrier is told by <c>PoseModifierContext.Character</c>, a public member that Meitou 0.43.3, for which the design was written,
/// did not have; the formula of the engine's draw key is not rebuilt.
/// Choice: her arm is turned in <c>AdjustPose</c>, before the engine skins the body, and not in <c>ModifyPalette</c> after it, which the
/// design names. What she wears and holds follows by itself then, and so does the second half of the bones of a carrier with a backpack.
/// </summary>
internal sealed class Cradle(Action<string> log) : IPoseModifier
{
    /// <summary>The name <c>cok-hook-fail</c> knows it by.</summary>
    internal const string HookName = "cradle";

    /// <summary>For so many frames a carrier may be drawn without the engine asking this object about her, before it is given up.</summary>
    internal const int Patience = 60;

    /// <summary>The bone the engine hangs a carried body on: her left upper arm.</summary>
    internal const string Upper = CarrySystem.AttachBone;

    internal const string Clavicle = "Bip01 L Clavicle", Fore = "Bip01 L Forearm", Hand = "Bip01 L Hand", Root = "Bip01";

    /// <summary>The step that is held by <see cref="Hold2"/>: the wrapped newborn. The others sit on the hip.</summary>
    internal const int Newborn = 1;

    // ---- what the engine's drawing told -----------------------------------------------------------------------------------------------------

    /// <summary>An infant as last posed: its hip joint, from the place the engine has for the body, and the turn of its hips from their rest.</summary>
    internal sealed record Lying(Vector3 Middle, Quaternion Turn);

    // Written on the engine's pose threads, read in the serial step and on the host's thread. Only of those in _held.
    private readonly ConcurrentDictionary<CharacterId, Lying> _bundles = new();

    /// <summary>What the hold left of a carrier in the last frame: her shoulder joint and the turn of her left upper arm as posed, in her model space,
    /// where the infant is to be in that space, and the scale she is drawn at.</summary>
    /// <param name="Step">The step of the infant for which she was posed.</param>
    /// <param name="Man">For an older baby: a carrier without breasts, who has numbers of his own.</param>
    /// <param name="Hip">And what it goes by.</param>
    /// <param name="Before">The same of the frame drawn before; null when that one does not lead to this.</param>
    internal sealed record Cradled(Vector3 Shoulder, Quaternion Turn, BundlePose Baby, float Scale, int Step = Newborn, bool Man = false, HipCarry.Ride? Hip = null, HipCarry.Ride? Before = null);

    // The same; null for a carrier without the bones.
    private readonly ConcurrentDictionary<CharacterId, Cradled?> _cradled = new();

    /// <summary>For each older baby its carrier as she very nearly is in the frame about to be drawn (<see cref="HipCarry.Ahead"/>), and what that was made of.
    /// Made on the host's thread, before the frame's poses, for the baby's place on her pelvis; its pose, on another thread, goes by the same one. So its hands
    /// and its hips cannot be of two moments, and it does not matter which of the two is posed first.</summary>
    private readonly ConcurrentDictionary<CharacterId, (Cradled Of, HipCarry.Ride Ride)> _ahead = new();

    /// <summary>Who holds whom, at which step; and whether hang and pose are set. The step replaces it as a whole, and the pose threads read it.</summary>
    private volatile Hold[] _held = [];

    /// <param name="Busy">Her right hand has something else to do; asked for the newborn alone.</param>
    /// <param name="Lowering">How much lower than its place the infant is drawn (<see cref="Bundle.LoweringOf"/>).</param>
    /// <param name="Build">The sizes of the carrier's body; asked for an older baby alone, which lies against it.</param>
    private readonly record struct Hold(CharacterId Infant, CharacterId Carrier, int Step, bool Set, bool Busy, float Lowering, HipCarry.Build Build);

    /// <summary>Every infant at the step <see cref="Newborn"/>, whether somebody holds it or not. Replaced and read as <see cref="_held"/>.</summary>
    private volatile CharacterId[] _newborns = [];

    // The step's own.
    private readonly List<CharacterId> _wrapped = [];
    private readonly List<(CharacterId Infant, CharacterId Carrier)> _carried = [];
    private readonly List<Hold> _next = [];
    private bool _firstLogged;

    // The host thread's own: for how many frames each carrier was drawn unasked.
    private readonly Dictionary<CharacterId, int> _unasked = [];

    private volatile bool _failed, _asMissing;

    /// <summary>Whether hang and pose are set for this infant or this carrier.</summary>
    internal bool Holds(CharacterId id)
    {
        foreach (Hold hold in _held)
        {
            if (hold.Set && (hold.Infant == id || hold.Carrier == id)) return true;
        }

        return false;
    }

    // ---- the serial step --------------------------------------------------------------------------------------------------------------------

    /// <summary>
    /// After everything else that draws, in every step: the engine has written its own hang in this tick. The hang is set only when the
    /// drawing has told both her arm and the bundle, and her arm is posed only for whom it is set.
    /// </summary>
    /// <param name="bundled">Everybody whose look record has the bundle key.</param>
    /// <param name="step">The step whose model is drawn for one of them.</param>
    internal void Step(IInfantWorld? engine, IReadOnlyList<CharacterId> bundled, Func<CharacterId, int> step)
    {
        if (engine is null || bundled.Count == 0 || _failed)
        {
            Rest();
            return;
        }

        _wrapped.Clear();
        foreach (CharacterId infant in bundled)
        {
            if (step(infant) == Newborn) _wrapped.Add(infant);
        }

        if (!_newborns.AsSpan().SequenceEqual(CollectionsMarshal.AsSpan(_wrapped))) _newborns = [.. _wrapped];

        _carried.Clear();
        engine.Carried(bundled, _carried);
        if (_carried.Count == 0)
        {
            Drop();
            return;
        }

        _next.Clear();
        foreach ((CharacterId infant, CharacterId carrier) in _carried)
        {
            // The day it becomes a bigger baby her arm still is the other hold's for one frame, and so is its place then.
            int drawn = step(infant);
            FcsRecord? look = engine.Look(infant);
            bool set = _bundles.TryGetValue(infant, out Lying? lying) && _cradled.TryGetValue(carrier, out Cradled? cradled) && cradled is not null
                && engine.Hang(infant, Hang(cradled, lying));
            _next.Add(new Hold(infant, carrier, drawn, set, drawn == Newborn && engine.RightHandBusy(carrier), look is null ? 0 : Bundle.LoweringOf(look), drawn > Newborn ? engine.BuildOf(carrier) : HipCarry.Build.Bare));
            if (!set || _firstLogged) continue;

            _firstLogged = true;
            log("first cradle");
        }

        if (_held.AsSpan().SequenceEqual(CollectionsMarshal.AsSpan(_next))) return;

        // Whoever is put down is seen anew when it is taken up again.
        _held = [.. _next];
        foreach (CharacterId id in _cradled.Keys.Except(_held.Select(static hold => hold.Carrier))) _cradled.TryRemove(id, out _);
        foreach (CharacterId id in _bundles.Keys.Except(_held.Select(static hold => hold.Infant))) _bundles.TryRemove(id, out _);
        foreach (CharacterId id in _ahead.Keys.Except(_held.Select(static hold => hold.Infant))) _ahead.TryRemove(id, out _);
    }

    /// <summary>Everything rests, and the game's own shows: there is no infant, the mod is suspended, or the world is another one, whose people can
    /// have the numbers of this one's.</summary>
    internal void Rest()
    {
        if (_newborns.Length > 0) _newborns = [];
        Drop();
    }

    /// <summary>Nobody carries an infant.</summary>
    private void Drop()
    {
        if (_held.Length > 0) _held = [];
        if (!_bundles.IsEmpty) _bundles.Clear();
        if (!_cradled.IsEmpty) _cradled.Clear();
        if (!_ahead.IsEmpty) _ahead.Clear();
        Hold2.Reset();
    }

    /// <summary>
    /// Where the engine is to hang the infant's body, in the frame of her upper arm, so that it lies where the hold has it, which tells its place and
    /// turn in her model space. The engine puts the body's node at that bone's joint + (offset x her scale) turned by the bone, and turns it by the
    /// bone, then by the rotation (<c>BoneAnchor.Node</c>). The infant's hip lies from that node by <see cref="Lying.Middle"/>, turned with the body
    /// and not sized by her scale (<c>CharacterRenderer.Turned</c>); seen from her model space, which is sized by it, that way is so much shorter.
    /// </summary>
    internal static CarryOnBone Hang(Cradled her, Lying infant) => Hang(her.Baby.Joints[0], her.Baby.Rotation, her.Scale, infant, her.Shoulder, her.Turn);

    /// <summary>The same on any bone of hers, by the place of its joint and its turn, for hips that are to be there and turned so.</summary>
    private static CarryOnBone Hang(Vector3 hips, Quaternion rotation, float scale, Lying infant, Vector3 joint, Quaternion turn)
    {
        Quaternion body = rotation * Quaternion.Conjugate(infant.Turn), back = Quaternion.Conjugate(turn);
        Vector3 at = hips - Vector3.Transform(infant.Middle, body) / scale;
        return new CarryOnBone(Vector3.Transform(at - joint, back), Quaternion.Normalize(back * body));
    }

    /// <summary>
    /// The place of an older baby on its carrier's pelvis bone; null for everybody else, and as long as its hang is not set. Asked on the host's thread for
    /// whoever is about to be drawn (<see cref="HipAnchor"/>). The engine hangs a carried body on the upper arm, by a place the step gives once a tick;
    /// the child goes with her trunk, against which her arm moves as she walks, so there it would swim.
    /// </summary>
    internal CarryOnBone? OnHip(CharacterId infant)
    {
        if (_asMissing) return null;

        foreach (Hold hold in _held)
        {
            if (hold.Infant != infant) continue;

            // Seen from her pelvis's joint in its axes, where the bone itself is turned as at rest.
            return hold is { Set: true, Step: > Newborn } && _bundles.TryGetValue(infant, out Lying? lying) && Ahead(hold) is var (her, ride)
                ? Hang(ride.Hips, ride.Axes, her.Scale, lying, Vector3.Zero, ride.Bind) : null;
        }

        return null;
    }

    /// <summary>The carrier of an older baby as she very nearly is in the coming frame; made anew when she was posed since. On the host's thread.</summary>
    private (Cradled Of, HipCarry.Ride Ride)? Ahead(in Hold hold)
    {
        if (!_cradled.TryGetValue(hold.Carrier, out Cradled? her) || her?.Hip is not { } last) return null;
        if (_ahead.TryGetValue(hold.Infant, out var ahead) && ReferenceEquals(ahead.Of, her)) return ahead;

        return _ahead[hold.Infant] = (her, HipCarry.Ahead(last, her.Before));
    }

    // ---- the engine's drawing ---------------------------------------------------------------------------------------------------------------

    /// <summary>Asked on the host's thread for everybody who could be drawn: a carrier, her infant and every newborn are posed anew in every frame,
    /// also in a pause and far off, or they would keep an old pose.</summary>
    bool IPoseModifier.NeedsRepose(long characterKey, CharacterId? character)
    {
        Hold[] held = _held;
        if (_asMissing || character is not { } who) return false;
        if (Array.IndexOf(_newborns, who) >= 0) return true;

        foreach (Hold hold in held)
        {
            if (hold.Infant == who && hold.Step > Newborn) Ahead(hold);
            if (hold.Infant == who || hold.Carrier == who) return true;
        }

        return false;
    }

    /// <summary>On the engine's pose threads, several at once. A portrait of somebody who is not in view keeps the game's pose.</summary>
    void IPoseModifier.AdjustPose(in PoseModifierContext context, PosedSkeleton pose)
    {
        Hold[] held = _held;
        if (_asMissing || context.IsPortrait || context.Character is not { } who) return;

        foreach (Hold hold in held)
        {
            if (hold.Infant == who && Seen(pose, hold.Lowering) is { } lying) _bundles[who] = lying;
            if (hold.Infant == who && hold is { Set: true, Step: > Newborn } && _ahead.TryGetValue(who, out var ahead)) HipCarry.Pose(pose, HipCarry.At(hold.Step, ahead.Of.Man), ahead.Ride, hold.Build, ahead.Of.Scale);
            if (hold.Carrier == who) _cradled[who] = Wrap(context, pose, hold);
        }

        // Choice: also in the one frame in which it is carried and not hung yet, so that the wrap does not stretch and fold again as it is taken up.
        if (Array.IndexOf(_newborns, who) >= 0) Curl(pose);
    }

    /// <summary>The layer by which the game holds a carrier's left arm; <see cref="Hold2"/> takes its weight for how much of the hold shows.</summary>
    internal const string Overlay = "carrying left arm only";

    /// <summary>
    /// Poses her by <see cref="Hold2"/> and tells what the hang needs of it. As long as the hang is not set she keeps the game's pose, or one
    /// frame would show her arms without the baby: the hold is then worked out on her and taken off again.
    /// </summary>
    private Cradled? Wrap(in PoseModifierContext context, PosedSkeleton pose, Hold hold)
    {
        var playing = new List<Playing>();
        bool overlay = false;
        foreach (var layer in context.Animations ?? [])
        {
            playing.Add(new Playing(layer.Animation, layer.Time, layer.Weight));
            overlay |= layer.Animation == Overlay;
        }

        // Choice: the engine drops a layer whose weight has come to 0, and Hold2 takes a list without this one for a bare clip and shows the whole
        // hold. As she lifts the baby or puts it down that is the time in which the game's own clip has both her arms, and they would jump back
        // into the hold there. So the layer is told with the weight it has, 0.
        if (!overlay && playing.Count > 0) playing.Add(new Playing(Overlay, 0, 0));

        bool man = HipCarry.IsMan(pose);
        Quaternion[]? before = hold.Set ? null : [.. Enumerable.Range(0, pose.Rig.BoneCount).Select(pose.Rotation)];
        BundlePose? baby = Hold2.Carrier(new CarrierInput
        {
            Pose = pose, Animations = playing, Seconds = context.MotionSeconds, WeaponDrawn = context.WeaponDrawn, RightHandBusy = hold.Busy,
            Key = context.CharacterKey, Scale = context.Scale, OnHip = hold.Step > Newborn ? HipCarry.At(hold.Step, man) : null, Build = hold.Build,
        });
        Cradled? cradled = null;
        if (baby is { } place && pose.Bone(Upper) is int upper)
        {
            float scale = MathF.Max(context.Scale, 0.01f);
            cradled = new Cradled(pose.Position(upper), pose.Rotation(upper), place, scale, hold.Step, man);
            if (hold.Step > Newborn && pose.Bone(Bundle.Bone) is int pelvis)
            {
                // Choice: a frame in which the engine lets her jump to a new pose, and the one in which the baby grows a step, have none before them.
                HipCarry.Ride? last = !context.Snap && _cradled.TryGetValue(hold.Carrier, out Cradled? was) && was?.Step == hold.Step ? was.Hip : null;
                cradled = cradled with { Hip = HipCarry.Seen(pose, pelvis, place, context.MotionSeconds), Before = last };
            }
        }

        if (before is not null) TurnBack(pose, before);
        return cradled;
    }

    /// <summary>Turns every bone back to where it was, parents first. <see cref="Hold2"/> only turns bones, so their places come back with it.</summary>
    private static void TurnBack(PosedSkeleton pose, Quaternion[] before)
    {
        foreach (int bone in pose.Rig.Order)
        {
            Quaternion now = pose.Rotation(bone);
            if (now != before[bone]) pose.Turn(bone, Quaternion.Normalize(before[bone] * Quaternion.Conjugate(now)));
        }
    }

    // Which bones of the infant each of Hold2.BoneNames stands for. Arms, hands and feet are not seen under the cloth and stay as the clip has them.
    private static readonly string[][] Own = Array.ConvertAll(Hold2.BoneNames, static name => name switch
    {
        "Thighs" => new[] { "Bip01 L Thigh", "Bip01 R Thigh" },
        "Calves" => ["Bip01 L Calf", "Bip01 R Calf"],
        _ => [name],
    });

    /// <summary>
    /// Bends the newborn's own bones as the hold has them, seen from its hips as they are posed, parents first. They are set and not added to: the
    /// game's clip of a carried body already bends the hips, so nothing of it may stay.
    /// </summary>
    internal static void Curl(PosedSkeleton pose)
    {
        if (pose.Bone(Bundle.Bone) is not int pelvis) return;

        SkeletonRig rig = pose.Rig;
        Quaternion hips = pose.Rotation(pelvis) * rig.BindRotationInverse[pelvis];
        for (int i = 0; i < Own.Length; i++)
        {
            foreach (string name in Own[i])
            {
                if (pose.Bone(name) is not int bone) continue;

                Quaternion to = hips * Hold2.Curled[i] * Quaternion.Conjugate(rig.BindRotationInverse[bone]);
                pose.Turn(bone, Quaternion.Normalize(to * Quaternion.Conjugate(pose.Rotation(bone))));
            }
        }
    }

    /// <summary>An infant as it is posed now. The engine draws the body lower than its place, which counts here.</summary>
    /// <param name="lowering">By how much, as a share of the height of its root bone.</param>
    internal static Lying? Seen(PosedSkeleton pose, float lowering)
    {
        if (pose.Bone(Bundle.Bone) is not int bone || pose.Bone(Root) is not int root) return null;

        return new Lying(pose.Position(bone) - new Vector3(0, lowering * pose.Rig.BindPosition[root].Y, 0), pose.Rotation(bone) * pose.Rig.BindRotationInverse[bone]);
    }

    /// <summary>The turn that takes the model's crown (its +Y) to <paramref name="crown"/> and its face (its +Z) towards <paramref name="face"/>.</summary>
    internal static Quaternion Facing(Vector3 crown, Vector3 face)
    {
        Vector3 y = Vector3.Normalize(crown), z = Vector3.Normalize(face - Vector3.Dot(face, y) * y), x = Vector3.Cross(y, z);
        return Quaternion.Normalize(Quaternion.CreateFromRotationMatrix(new Matrix4x4(x.X, x.Y, x.Z, 0, y.X, y.Y, y.Z, 0, z.X, z.Y, z.Z, 0, 0, 0, 0, 1)));
    }

    // ---- the fallback (answer 105) -----------------------------------------------------------------------------------------------------------

    /// <summary>
    /// Once a frame, on the host's thread: when a carrier has been drawn for <see cref="Patience"/> frames and the engine has not asked about
    /// her once, a Meitou release no longer tells the mod who is posed. Hang and pose then rest until the game is closed, with one line.
    /// </summary>
    /// <param name="drawn">Whether the engine says that the character is drawn now.</param>
    internal void OnFrame(Func<CharacterId, bool> drawn)
    {
        Hold[] held = _held;
        if (held.Length == 0 || _failed)
        {
            if (_unasked.Count > 0) _unasked.Clear();
            return;
        }

        foreach (Hold hold in held)
        {
            if (_cradled.ContainsKey(hold.Carrier)) _unasked.Remove(hold.Carrier);
            else if (drawn(hold.Carrier) && (_unasked[hold.Carrier] = _unasked.GetValueOrDefault(hold.Carrier) + 1) >= Patience)
            {
                _failed = true;

                // Choice: the words of the line.
                log("look: the cradle of a carried infant is off: the game does not say whom it draws; the game's own hold stays");
                return;
            }
        }
    }

    /// <summary><c>cok-hook-fail cradle</c>: the engine's questions count as never asked, so what follows is what would follow after such a
    /// release: the game's own hang and pose at once, and the line when a carrier has been drawn for a moment.</summary>
    internal void TreatAsMissing()
    {
        _asMissing = true;
        Rest();
    }
}
