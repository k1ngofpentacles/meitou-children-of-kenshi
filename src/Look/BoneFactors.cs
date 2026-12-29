using System.Numerics;
using System.Reflection;
using HarmonyLib;
using Meitou.Data;
using Meitou.Data.Characters;

namespace MeitouChildrenOfKenshi;

/// <summary>
/// Bone factors (design/look.md 1.1, 2.3 and 5; moved from the patch's <c>ChildBones</c>): per-character multipliers in percent on
/// the size of named bones, which the sliders cannot give (arm length follows the trunk, the head scales only whole or in width,
/// hands and feet only partly). A character's factors are in the side entry of its look's record (<see cref="LookSides"/>), not in
/// the record. Two engine postfixes: <see cref="InputForHook"/> copies the entry's factors into the shape input's sliders as
/// <c>cok:&lt;name&gt;</c>, <see cref="ComputeHook"/> multiplies them into the bone sizes. With every factor absent or 100 the
/// engine's result is not touched at all.
/// </summary>
internal static class BoneFactors
{
    /// <summary>The prefix of a factor in a shape input and of its row in <see cref="GrowthCurveData"/>.</summary>
    internal const string Prefix = "cok:";

    /// <summary>The factors, without the prefix. Also the order of the log.</summary>
    internal static readonly string[] Names =
    [
        "UpperArm", "Forearm", "Hand", "HandBreadth", "Thigh", "Calf", "Foot", "FootHeight", "FootLength", "Trunk", "HeadWidth",
        "HeadHeight", "HeadDepth", "Breast", "JawHeight", "JawDepth", "ChestDepth", "SpineWidth", "SpineDepth", "WaistWidth",
        "WaistDepth", "PelvisWidth", "PelvisDepth",
    ];

    /// <summary>
    /// How far a girl's breast bones are tied to the chest bone, 0 to 100 (design/look.md 3.3, value 6; V165): while her chest is flat they have
    /// the chest bone's own size and place, or the flattened patch would sit in or out against the breastbone. Not one of <see cref="Names"/>,
    /// where 100 means unchanged and a name without a row is 100: here absent is none (V187). Only with the one move of her trunk.
    /// </summary>
    internal const string BreastTie = "BreastTie";

    /// <summary>The age a child's muscle is counted at, as it travels in the shape input beside the factors (design/growth.md 3.12). No factor.</summary>
    internal const string MuscleAge = "MuscleAge";

    /// <summary>What age has taken of an old person's muscle value, as it travels in the shape input (design/aging.md 11). No factor.</summary>
    internal const string OldMuscle = "OldMuscle";

    /// <summary>The input with a child's muscle counted against its age, or with what age took of an old one's, which the shapes of old age hold already; the same input for anybody else.</summary>
    internal static CharacterShapeInput Muscled(CharacterShapeInput input) =>
        input.Sliders.TryGetValue(Prefix + OldMuscle, out float taken) && float.IsFinite(taken) ? input with { Muscle = input.Muscle + taken } : input.Sliders.TryGetValue(Prefix + MuscleAge, out float age) && float.IsFinite(age) && float.IsFinite(input.Muscle)
            ? input with { Muscle = (float)MuscleCap.Drawn(input.Female, age, input.Muscle) }
            : input;

    /// <summary>The tie a girl of this age has with the move: by how much of the bust is still to come.</summary>
    internal static double TieAt(bool female, double age) => female ? ChestMorph.Strength(age) * 100 : 0;

    private static float Tie(CharacterShapeInput input) =>
        input.Sliders.TryGetValue(Prefix + BreastTie, out float v) && float.IsFinite(v) && v > 0 ? Math.Min(v * 0.01f, 1f) : 0;

    /// <summary>The name <c>cok-hook-fail</c> knows the two hooks by (design/tests.md 3.8).</summary>
    internal const string HookName = "bones";

    /// <summary>False when one of the two hooks is not in place, or is treated as missing: no factor is then put into a side entry
    /// (<c>ChildLook.Compute</c> leaves them out) and neither postfix acts. The sliders still make a child.</summary>
    internal static bool Available => _available;

    /// <summary>For code that runs on the engine's threads: given at start, null without a game.</summary>
    internal static Action<string>? Log { get; set; }

    private static volatile bool _available;
    private static int _firstLogged, _faultLogged, _missingLogged;

    /// <summary>Counts shapes the postfix changed since the start: what a scenario and <c>cok-look-stats</c> read. Not of a world.</summary>
    internal static long Applied => Interlocked.Read(ref _applied);

    private static long _applied;

    #region Engine side

    /// <summary>The factor as a multiplier: 1 when the input does not carry it or it is 100.</summary>
    private static float Factor(CharacterShapeInput input, string name) =>
        input.Sliders.TryGetValue(Prefix + name, out float v) && float.IsFinite(v) && v >= 0 ? v * 0.01f : 1;

    /// <summary>Whether the input carries any factor other than 100, or a tie.</summary>
    internal static bool Any(CharacterShapeInput input)
    {
        if (Tie(input) > 0) return true;

        foreach (string name in Names)
            if (Factor(input, name) != 1)
                return true;
        return false;
    }

    private static void Mul(CharacterShapeResult r, string bone, float fx, float fy, float fz)
    {
        if (r.BoneSize.TryGetValue(bone, out Vector3 v)) r.BoneSize[bone] = new Vector3(v.X * fx, v.Y * fy, v.Z * fz);
    }

    private static void Both(CharacterShapeResult r, string bone, float fx, float fy, float fz)
    {
        Mul(r, "Bip01 L " + bone, fx, fy, fz);
        Mul(r, "Bip01 R " + bone, fx, fy, fz);
    }

    private static readonly string[] Toes = ["Bip01 L Toe0", "Bip01 R Toe0"];
    private static readonly string[] TrunkBones = ["Bip01 Pelvis", "Bip01 Spine", "Bip01 Spine1", "Bip01 Spine2"];
    private static readonly string[] Boobs = ["L Boob", "R Boob"];

    /// <summary>A leg's own length by the factors of its two bones, which the engine's movement scale follows: the body is drawn that much higher or lower.</summary>
    private static float Leg(float thigh, float calf) => (0.95f * thigh + calf) / 1.95f;

    /// <summary>The same of a look's side entry; 1 without one.</summary>
    internal static float LegOf(LookSide? side) =>
        side is null ? 1 : Leg(side.Factors.GetValueOrDefault("Thigh", 100) * 0.01f, side.Factors.GetValueOrDefault("Calf", 100) * 0.01f);

    /// <summary>Multiplies the factors into a computed shape. The whole table of the patch's CHILD-MODEL.md 19.1 is here.</summary>
    internal static void Apply(CharacterShapeInput input, CharacterShapeResult r)
    {
        float upper = Factor(input, "UpperArm"), fore = Factor(input, "Forearm"), hand = Factor(input, "Hand"),
            handB = Factor(input, "HandBreadth"), thigh = Factor(input, "Thigh"), calf = Factor(input, "Calf"),
            foot = Factor(input, "Foot"), footH = Factor(input, "FootHeight"), footL = Factor(input, "FootLength"),
            trunk = Factor(input, "Trunk"), hw = Factor(input, "HeadWidth"), hh = Factor(input, "HeadHeight"),
            hd = Factor(input, "HeadDepth"), breast = Factor(input, "Breast"), jawH = Factor(input, "JawHeight"),
            jawD = Factor(input, "JawDepth"), chestD = Factor(input, "ChestDepth");

        Both(r, "UpperArm", 1, upper, 1);
        Both(r, "Forearm", 1, fore, 1);
        Both(r, "Hand", hand, hand, hand);
        // Breadth only (fit v3.1, model.py): X and Z of the hand; the length stays on the Hand factor and the Hands slider.
        Both(r, "Hand", handB, 1, handB);
        Both(r, "Thigh", 1, thigh, 1);
        Both(r, "Calf", 1, calf, 1);
        Both(r, "Foot", foot, foot, foot);
        Both(r, "Toe0", foot, foot, foot);
        foreach (string toe in Toes)
            if (r.PositionalSize.TryGetValue(toe, out Vector3 p)) r.PositionalSize[toe] = new Vector3(p.X, p.Y, p.Z * foot);
        // FootHeight: the foot bone's Y; FootLength: its Z, the toe's Z and the toe's positional Z (fit/model.py BONE_FACTORS).
        Both(r, "Foot", 1, footH, footL);
        Both(r, "Toe0", 1, 1, footL);
        foreach (string toe in Toes)
            if (r.PositionalSize.TryGetValue(toe, out Vector3 q)) r.PositionalSize[toe] = new Vector3(q.X, q.Y, q.Z * footL);
        // The engine places the toe by the foot's height on all three axes (its size's Y): a lower foot alone would pull the toe joint back under the foot,
        // whose own front then lies over the toes and shows their undersides (seen in the game, 2026-12-27). So the height is taken out of its place again ahead (the foot bone's own Z)
        // and to the side (Y); down (X) it stays, or the toes would hang under the heel.
        // Choice: for every people alike. A Shek has the height factor below 3 only, at the ages of the test command, and there its toe joint stands further ahead than before.
        if (footH > 0 && footH != 1)
            foreach (string toe in Toes)
                if (r.PositionalSize.TryGetValue(toe, out Vector3 joint)) r.PositionalSize[toe] = new Vector3(joint.X, joint.Y / footH, joint.Z / footH);
        foreach (string bone in TrunkBones) Mul(r, bone, 1, trunk, 1);
        // ChestDepth (a girl's row by eye; a boy's solved to the tables' chest girth, answer 278): the chest bone's front-to-back size alone, because the Chest slider takes depth 0.9 of its
        // change and width only 0.45. Spine1 takes half so there is no step.
        Mul(r, "Bip01 Spine2", 1, 1, chestD);
        Mul(r, "Bip01 Spine1", 1, 1, 1f + (chestD - 1f) * 0.5f);
        // Torso segments one by one: width = X, depth = Z of the pelvis, the belly bone (Spine) and the waist bone (Spine1).
        Mul(r, "Bip01 Pelvis", Factor(input, "PelvisWidth"), 1, Factor(input, "PelvisDepth"));
        Mul(r, "Bip01 Spine", Factor(input, "SpineWidth"), 1, Factor(input, "SpineDepth"));
        Mul(r, "Bip01 Spine1", Factor(input, "WaistWidth"), 1, Factor(input, "WaistDepth"));
        Mul(r, "Bip01 Head", hw, hh, hd);
        Mul(r, "Bip01 Jaw", hw, hh, hd);
        // JawHeight and JawDepth: Y and Z of the jaw bone alone, on top of the head factors; no effect where the skeleton has no
        // jaw bone (the female one).
        Mul(r, "Bip01 Jaw", 1, jawH, jawD);
        // Breast above 100 (a pregnancy): each point is 10 ml more in each breast. The engine's own size is made larger on every
        // axis by what gives that volume on the mesh, from her own size: a small breast needs a far larger factor for the same
        // millilitres. Below 100 nothing is done: the chest morph flattens a girl's mesh itself (design/look.md 1.1).
        if (breast > 1f)
            foreach (string boob in Boobs)
                if (r.BoneSize.TryGetValue(boob, out Vector3 grown))
                    r.BoneSize[boob] = grown * BreastScaleFor(MathF.Cbrt(grown.X * grown.Y * grown.Z), (breast - 1f) * 1000f);
        // The tie: a point the breast bones hold then moves as if the chest bone held it (the bench: within 0.00002 mesh units). Their place
        // is the parent's size along each of the parent's own axes over its length: the engine places a child bone by the parent's Y.
        float tie = Tie(input);
        if (tie > 0 && r.BoneSize.TryGetValue("Bip01 Spine2", out Vector3 chest) && chest.Y > 0)
            foreach (string boob in Boobs)
                if (r.BoneSize.TryGetValue(boob, out Vector3 own))
                {
                    r.BoneSize[boob] = Vector3.Lerp(own, chest, tie);
                    Vector3 place = r.PositionalSize.TryGetValue(boob, out Vector3 at) ? at : Vector3.One;
                    r.PositionalSize[boob] = Vector3.Lerp(place, new Vector3(1, chest.X / chest.Y, chest.Z / chest.Y), tie);
                }

        // The feet's height above the ground is the movement scale (CharacterRigs.GroundOffset): follow the leg's own length.
        r.MovementScale *= Leg(thigh, calf);
    }

    /// <summary>Copies a side entry's factors into a shape input, as <c>cok:&lt;name&gt;</c>: all or, when it throws, none. True when
    /// it copied one.</summary>
    internal static bool CopyInto(LookSide? side, CharacterShapeInput input)
    {
        if (side is null || (side.Factors.Count == 0 && side.MuscleAge is null && side.Old is null) || input.Sliders is not IDictionary<string, float> into || into.IsReadOnly)
            return false;

        try
        {
            foreach ((string name, float value) in side.Factors) into[Prefix + name] = value;
            if (side.MuscleAge is { } age) into[Prefix + MuscleAge] = age;
            if (side.Old is { } old)
            {
                // Worked out before the first is written, so that a throw leaves the engine's own.
                var sliders = new List<(string Name, float Value)>();
                OldLook.Shape(old, input.Female, input.Sliders, (name, value) => sliders.Add((name, value)));
                foreach ((string name, float value) in sliders) into[name] = value;
                if (old.Muscle > 0) into[Prefix + OldMuscle] = old.Muscle * 0.01f;
            }
        }
        catch (Exception)
        {
            // The input is the engine's: a throw half-way must leave it as it was (design/look.md 5). No other hand writes the prefix.
            foreach (string name in Names) into.Remove(Prefix + name);
            into.Remove(Prefix + BreastTie);
            into.Remove(Prefix + MuscleAge);
            into.Remove(Prefix + OldMuscle);
            throw;
        }

        return true;
    }

    #endregion

    #region Draw (model side)

    /// <summary>
    /// Millilitres one breast of the woman's mesh has more than at bone size 1, for sizes 0.2 to 3.0 by 0.1 (the patch's
    /// research/bench/breastvol.py: the mesh's volume with the breast bones' vertices scaled about the bone, a figure 163 cm tall
    /// giving the scale).
    /// </summary>
    private static readonly float[] BreastMl =
    [
        -572, -533, -488, -434, -370, -296, -211, -112, 0, 127, 270, 430, 608, 806, 1024, 1263, 1524, 1809, 2119, 2454, 2816, 3206,
        3625, 4074, 4553, 5065, 5611, 6190, 6805,
    ];

    private static float BreastMlAt(float size)
    {
        float x = Math.Clamp((size - 0.2f) * 10f, 0, BreastMl.Length - 1.001f);
        int i = (int)x;
        return BreastMl[i] + (BreastMl[i + 1] - BreastMl[i]) * (x - i);
    }

    /// <summary>The factor on a breast bone of size <paramref name="size"/> that adds <paramref name="ml"/> millilitres to the breast.</summary>
    internal static float BreastScaleFor(float size, float ml)
    {
        size = Math.Clamp(size, 0.2f, 3f);
        float want = BreastMlAt(size) + ml, lo = size, hi = 3f;
        for (int i = 0; i < 24; i++)
        {
            float mid = (lo + hi) / 2;
            if (BreastMlAt(mid) < want) lo = mid;
            else hi = mid;
        }

        return lo / size;
    }

    /// <summary>
    /// The factor a child of this age draws, in percent: the fitted table's value for an anchor of 100. A name without a row is 100
    /// (design/look.md 1.1), and so is <c>Breast</c>, which the model leaves at the engine's own: the chest morph flattens the mesh.
    /// </summary>
    internal static double Drawn(bool female, bool shek, string name, double age) =>
        name != "Breast" && GrowthCurve.IsModelled(female, shek, Prefix + name) ? GrowthCurve.Drawn(female, shek, Prefix + name, 100, age) : 100;

    /// <summary>The factors of a child of this age that are other than 100 as the record's floats would hold them, for a side
    /// entry. Empty when the hooks are not in place.</summary>
    internal static Dictionary<string, float> For(bool female, bool shek, double age)
    {
        var factors = new Dictionary<string, float>(StringComparer.Ordinal);
        if (!Available) return factors;

        foreach (string name in Names)
        {
            // A factor within 1e-9 of 100 is left out (design/look.md 3.3, value 6).
            double value = Drawn(female, shek, name, age);
            if (Math.Abs(value - 100) >= 1e-9) factors[name] = (float)value;
        }

        // Never without the flattening: it would draw her bust at the chest bone's size (V165).
        if (TrunkMove.Available && TieAt(female, age) is > 0 and double tie) factors[BreastTie] = (float)tie;
        return factors;
    }

    #endregion

    #region Self-check

    private static bool Same(CharacterShapeResult a, CharacterShapeResult b) =>
        a.MovementScale == b.MovementScale && a.BoneSize.Count == b.BoneSize.Count && a.PositionalSize.Count == b.PositionalSize.Count
        && a.BoneSize.All(p => b.BoneSize.TryGetValue(p.Key, out Vector3 v) && v == p.Value)
        && a.PositionalSize.All(p => b.PositionalSize.TryGetValue(p.Key, out Vector3 v) && v == p.Value);

    /// <summary>The engine's own result with the factors multiplied in by <see cref="Apply"/>: the check does not need the hooks.</summary>
    private static CharacterShapeResult Shaped(Dictionary<string, float> sliders, bool female, Func<string, bool> hasBone,
        params (string Name, float Value)[] factors)
    {
        var with = new Dictionary<string, float>(sliders, StringComparer.Ordinal);
        foreach ((string name, float value) in factors) with[Prefix + name] = value;
        var input = new CharacterShapeInput { Sliders = with, Female = female };
        CharacterShapeResult result = CharacterShape.Compute(input, hasBone);

        // With the hooks in place and acting, Compute has applied them already; otherwise do it here. Never twice.
        if (!(HooksIn && _available) && Any(input)) Apply(input, result);
        return result;
    }

    /// <summary>True once both postfixes are on the engine's methods, whatever <see cref="Available"/> says.</summary>
    internal static bool HooksIn { get; private set; }

    /// <summary>
    /// With no factor, or all at 100, the result equals the engine's own bit for bit; one factor changes the bones it names and
    /// nothing else; every drawn factor is exactly 100 at 18; and a Breast factor of 120 is <see cref="BreastScaleFor"/> at 200 ml
    /// (design/look.md 1.1, 6.1). Returns what failed.
    /// </summary>
    internal static IReadOnlyList<string> SelfCheck()
    {
        var bad = new List<string>();
        Func<string, bool> has = static _ => true;
        foreach (bool female in new[] { false, true })
        {
            string tag = female ? "F" : "M";
            var sliders = new Dictionary<string, float> { ["Height"] = 93, ["Frame"] = 90, ["Head size"] = 80, ["Hands"] = 110 };
            CharacterShapeResult a = Shaped(sliders, female, has);
            if (!Same(a, Shaped(sliders, female, has, ("UpperArm", 100), ("Hand", 100)))) bad.Add($"{tag}: factors at 100 change the result");
            if (Any(new CharacterShapeInput { Sliders = sliders, Female = female })) bad.Add($"{tag}: Any() true with nothing to do");

            CharacterShapeResult c = Shaped(sliders, female, has, ("Forearm", 70));
            foreach ((string bone, Vector3 v) in a.BoneSize)
            {
                Vector3 want = bone.EndsWith("Forearm", StringComparison.Ordinal) ? new Vector3(v.X, v.Y * 0.7f, v.Z) : v;
                if (!c.BoneSize.TryGetValue(bone, out Vector3 got) || got != want) bad.Add($"{tag}: Forearm 70 gives {bone} {got} not {want}");
            }

            if (c.MovementScale != a.MovementScale) bad.Add($"{tag}: Forearm changed the movement scale");

            // HandBreadth: X and Z of both hand bones only.
            CharacterShapeResult hb = Shaped(sliders, female, has, ("HandBreadth", 50));
            foreach ((string bone, Vector3 v) in a.BoneSize)
            {
                Vector3 want = bone.EndsWith(" Hand", StringComparison.Ordinal) ? new Vector3(v.X * 0.5f, v.Y, v.Z * 0.5f) : v;
                if (!hb.BoneSize.TryGetValue(bone, out Vector3 got) || got != want) bad.Add($"{tag}: HandBreadth 50 gives {bone} {got} not {want}");
            }

            // Breast 120: 200 ml more in each breast bone, from the engine's own size; the positional size is not touched. Below
            // 100 nothing changes, and a skeleton without the bones is left alone.
            CharacterShapeResult br = Shaped(sliders, female, has, ("Breast", 120));
            foreach (string boob in Boobs)
            {
                if (!a.BoneSize.TryGetValue(boob, out Vector3 was)) { bad.Add($"{tag}: no {boob} in the engine's result"); continue; }

                Vector3 want = was * BreastScaleFor(MathF.Cbrt(was.X * was.Y * was.Z), 200f);
                if ((br.BoneSize[boob] - want).Length() > 1e-5f || !(br.BoneSize[boob].X > was.X)) bad.Add($"{tag}: Breast 120: {boob} is {br.BoneSize[boob]} not {want}");
                if (br.PositionalSize[boob] != a.PositionalSize[boob]) bad.Add($"{tag}: Breast 120 moved {boob}");
            }

            if (!Same(a, Shaped(sliders, female, has, ("Breast", 50)))) bad.Add($"{tag}: Breast 50 changes the result");
            // The tie: whole, the breast bones have the chest bone's size and stand where it would hold them; half, half way; nothing else
            // moves, and none is left at 18.
            CharacterShapeResult tied = Shaped(sliders, female, has, (BreastTie, 100)), half = Shaped(sliders, female, has, (BreastTie, 50));
            Vector3 chest = a.BoneSize["Bip01 Spine2"], stand = new(1, chest.X / chest.Y, chest.Z / chest.Y);
            foreach (string boob in Boobs)
            {
                if (!a.BoneSize.TryGetValue(boob, out Vector3 was)) continue;

                Vector3 place = a.PositionalSize.TryGetValue(boob, out Vector3 at) ? at : Vector3.One;
                if (tied.BoneSize[boob] != chest || tied.PositionalSize[boob] != stand) bad.Add($"{tag}: a whole tie: {boob} is {tied.BoneSize[boob]} at {tied.PositionalSize[boob]}");
                if ((half.BoneSize[boob] - (was + chest) / 2).Length() > 1e-5f || (half.PositionalSize[boob] - (place + stand) / 2).Length() > 1e-5f) bad.Add($"{tag}: half a tie: {boob} is {half.BoneSize[boob]}");
            }

            if (a.BoneSize.Any(p => Array.IndexOf(Boobs, p.Key) < 0 && tied.BoneSize[p.Key] != p.Value)) bad.Add($"{tag}: the tie changed another bone");
            if (TieAt(female, GrowthCurve.AdultAge) != 0) bad.Add($"{tag}: a tie of {TieAt(female, GrowthCurve.AdultAge)} at 18");
            Func<string, bool> noBoob = static n => n is not ("L Boob" or "R Boob");
            if (!Same(Shaped(sliders, female, noBoob), Shaped(sliders, female, noBoob, ("Breast", 120)))) bad.Add($"{tag}: Breast 120 changed a skeleton without breast bones");

            // The foot factors, axis by axis: FootHeight is the foot bone's Y, taken out of the toe's place on the other two; FootLength its Z, the toe's Z and the toe's positional Z.
            foreach ((string key, Vector3 foot, Vector3 toe, Vector3 toePos) in new[]
                     {
                         ("FootHeight", new Vector3(1, 0.5f, 1), Vector3.One, new Vector3(1, 2, 2)),
                         ("FootLength", new Vector3(1, 1, 0.5f), new Vector3(1, 1, 0.5f), new Vector3(1, 1, 0.5f)),
                     })
            {
                CharacterShapeResult f = Shaped(sliders, female, has, (key, 50));
                foreach (string side in new[] { "L", "R" })
                {
                    if (f.BoneSize["Bip01 " + side + " Foot"] != a.BoneSize["Bip01 " + side + " Foot"] * foot) bad.Add($"{tag}: {key} 50: Foot size wrong");
                    if (f.BoneSize["Bip01 " + side + " Toe0"] != a.BoneSize["Bip01 " + side + " Toe0"] * toe) bad.Add($"{tag}: {key} 50: Toe0 size wrong");
                    Vector3 wantPos = a.PositionalSize["Bip01 " + side + " Toe0"];
                    wantPos *= toePos;
                    if (f.PositionalSize["Bip01 " + side + " Toe0"] != wantPos) bad.Add($"{tag}: {key} 50: Toe0 positional size wrong");
                }
            }

            if (Math.Abs(Shaped(sliders, female, has, ("Thigh", 70), ("Calf", 70)).MovementScale - a.MovementScale * 0.7f) > 1e-5)
                bad.Add($"{tag}: legs 70 do not scale the movement scale by 0.7");

            // At 18 a child is drawn as the engine draws an adult: every factor is exactly 100, and so none is in a side entry.
            foreach (string name in Names)
                if (Drawn(female, false, name, 18) != 100) bad.Add($"{tag}: {name} is {Drawn(female, false, name, 18)} at 18");

            // Every row of the table with the prefix is a name of the list, or it would be computed and never applied.
            foreach (string key in GrowthCurve.BodyKeys(female, false))
                if (key.StartsWith(Prefix, StringComparison.Ordinal) && Array.IndexOf(Names, key[Prefix.Length..]) < 0)
                    bad.Add($"{tag}: the curve has {key}, which is no bone factor");
        }

        return bad;
    }

    #endregion

    #region Hooks and guards

    /// <summary>
    /// Puts both postfixes on <c>CharacterShape</c>. A member that is not found, or a patch that fails, never stops the mod: it
    /// logs the one line of design/look.md 5 and leaves <see cref="Available"/> false.
    /// </summary>
    /// <param name="inputOf">Where <c>InputFor</c> is looked for; a check hands in a type that has none.</param>
    /// <param name="computeOf">The same for <c>Compute</c>.</param>
    internal static void Install(Harmony harmony, Action<string> log, Type? inputOf = null, Type? computeOf = null)
    {
        Log = log;
        try
        {
            // Both or neither: one without the other would copy factors that nothing applies.
            bool input = InputForHook.Find(inputOf ?? typeof(CharacterShape)), compute = ComputeHook.Find(computeOf ?? typeof(CharacterShape));
            if (!input || !compute)
            {
                Missing(input ? ComputeHook.Member : compute ? InputForHook.Member : BothMembers);
                return;
            }

            harmony.CreateClassProcessor(typeof(InputForHook)).Patch();
            harmony.CreateClassProcessor(typeof(ComputeHook)).Patch();
            HooksIn = true;
            _available = true;
        }
        catch (Exception e)
        {
            Missing($"CharacterShape ({e.GetType().Name}: {e.Message.ReplaceLineEndings(" ")})");
        }
    }

    /// <summary>The line of design/look.md 5, once, and the flag.</summary>
    internal static void Missing(string member)
    {
        _available = false;
        if (Interlocked.Exchange(ref _missingLogged, 1) == 0)
            Log?.Invoke($"[cok] look: {member} not found; children are drawn without bone factors, by the sliders alone");
    }

    /// <summary><c>cok-hook-fail bones</c>: both hooks are treated as missing until the game is closed.</summary>
    internal static void TreatAsMissing() => Missing(BothMembers);

    private const string BothMembers = InputForHook.Member + " and " + ComputeHook.Member;

    /// <summary>For a test without a game: the flag alone, as if both hooks were in place.</summary>
    internal static void AssumeAvailable(bool available) => _available = available;

    private static void NoteApplied()
    {
        Interlocked.Increment(ref _applied);
        if (Interlocked.Exchange(ref _firstLogged, 1) == 0) Say("[cok] first bone factors");
    }

    /// <summary>A line from a postfix: a logger that throws must not leave the hook (design/look.md 5: "leaves the engine's result
    /// unchanged"), so its throw is swallowed.</summary>
    private static void Say(string line)
    {
        try
        {
            Log?.Invoke(line);
        }
        catch (Exception)
        {
            // Nothing can be said about a logger that cannot log.
        }
    }

    /// <summary>A postfix runs on the engine's threads, outside the core's catch: it logs once and leaves the engine's result.</summary>
    private static void Fault(string where, Exception e)
    {
        if (Interlocked.Exchange(ref _faultLogged, 1) == 0)
            Say($"[cok] look failed: bone factors in {where}: {e.GetType().Name}: {e.Message.ReplaceLineEndings(" ")}");
    }

    /// <summary>Copies the side entry's factors of the look's record into the shape input (the engine reads only its own names).</summary>
    [HarmonyPatch]
    internal static class InputForHook
    {
        internal const string Member = "CharacterShape.InputFor";

        private static MethodBase? _target;

        internal static bool Find(Type shape)
        {
            _target = AccessTools.Method(shape, "InputFor", [typeof(GameDatabase), typeof(CharacterAppearance)]);
            return _target is not null && ((MethodInfo)_target).ReturnType == typeof(CharacterShapeInput);
        }

        private static bool Prepare() => _target is not null;

        private static MethodBase TargetMethod() => _target!;

        private static void Postfix(CharacterAppearance c, CharacterShapeInput __result)
        {
            if (!_available || c is null || __result is null) return;

            try
            {
                CopyInto(LookSides.Of(c), __result);
            }
            catch (Exception e)
            {
                Fault("InputFor", e);
            }
        }
    }

    /// <summary>Multiplies the factors into the computed bone sizes; a shape with none is left as it is.</summary>
    [HarmonyPatch]
    internal static class ComputeHook
    {
        internal const string Member = "CharacterShape.Compute";

        private static MethodBase? _target;

        internal static bool Find(Type shape)
        {
            _target = AccessTools.Method(shape, "Compute", [typeof(CharacterShapeInput), typeof(Func<string, bool>)]);
            return _target is not null && ((MethodInfo)_target).ReturnType == typeof(CharacterShapeResult);
        }

        private static bool Prepare() => _target is not null;

        private static MethodBase TargetMethod() => _target!;

        /// <summary>Before the engine's sums: everything of theirs that muscle goes into then has the child's.</summary>
        private static void Prefix(ref CharacterShapeInput input)
        {
            if (!_available || input is null) return;

            try
            {
                input = Muscled(input);
            }
            catch (Exception e)
            {
                Fault("Compute", e);
            }
        }

        private static void Postfix(CharacterShapeInput input, CharacterShapeResult __result)
        {
            if (!_available || input is null || __result is null) return;

            try
            {
                if (!Any(input)) return;

                // On a copy first: a throw half-way must leave the engine's result as it was.
                var copy = new CharacterShapeResult { MovementScale = __result.MovementScale };
                foreach ((string bone, Vector3 v) in __result.BoneSize) copy.BoneSize[bone] = v;
                foreach ((string bone, Vector3 v) in __result.PositionalSize) copy.PositionalSize[bone] = v;
                Apply(input, copy);
                foreach ((string bone, Vector3 v) in copy.BoneSize) __result.BoneSize[bone] = v;
                foreach ((string bone, Vector3 v) in copy.PositionalSize) __result.PositionalSize[bone] = v;
                __result.MovementScale = copy.MovementScale;
                NoteApplied();
            }
            catch (Exception e)
            {
                Fault("Compute", e);
            }
        }
    }

    #endregion
}
