using Meitou.Data.Characters;
using Meitou.Data.Fcs;
using Meitou.Modding;

namespace MeitouChildrenOfKenshi;

/// <summary>
/// The mark of a carried infant in its look record (V230 A; design/look.md 3.11). The infant is drawn from its own record like every child
/// (<see cref="LookQueue"/>); the mark is one number of that look, and says in which third of the carried days it is. It is also how the mod knows an infant
/// whose own record is gone: the renewal of its knock-out, the net for unreported newborns and a world that starts afresh go by it. How it hangs on
/// its carrier is <see cref="Cradle"/>'s.
/// </summary>
internal static class Bundle
{
    /// <summary>The number in the look record that makes it an infant's; its value is the step, 1 to <see cref="Steps"/>.</summary>
    internal const string Key = "MeitouChildrenOfKenshi:bundle";

    /// <summary>A wrapped baby, a bigger one, a toddler held on the arm: a third of the carried days each (answer 198).</summary>
    internal const int Steps = 3;

    /// <summary>The bone by which the infant hangs on its carrier.</summary>
    internal const string Bone = "Bip01 Pelvis";

    /// <summary>
    /// The engine draws a body lower than its place, in the body's own frame, by this share of the height its root bone has in the skeleton:
    /// 1 less the scale of its movement, which is Height and Leg length together less 1 (<c>CharacterRigs.GroundOffset</c>), times what this mod's own factors make
    /// of the leg (<see cref="BoneFactors.LegOf"/>). Without those a newborn was reckoned 5 to 6 cm too low and a child on the hip about 4, and hung that far from where the hold has it (the game, 2026-12-27).
    /// </summary>
    internal static float LoweringOf(FcsRecord look) =>
        1 - (look.Floats.GetValueOrDefault("Height", 100) + look.Floats.GetValueOrDefault("Leg length", 100) - 100) / 100 * BoneFactors.LegOf(LookSides.Of(look));

    internal static bool IsOn(FcsRecord? record) => record?.Floats.ContainsKey(Key) == true;

    /// <summary>The step a record with the mark shows; one of a later build can hold a number that is none here.</summary>
    internal static int Drawn(FcsRecord record) => Math.Clamp((int)record.Floats[Key], 1, Steps);

    /// <summary>The step of this share of the carried days, by its number alone.</summary>
    internal static int StepAt(double p) => p < 1.0 / Steps ? 1 : p < 2.0 / Steps ? 2 : 3;

    /// <summary>The share of the carried days at which the step in the record begins: 0, 1/3 or 2/3.</summary>
    internal static double StartOf(FcsRecord record) => (Math.Clamp((int)record.Floats[Key], 1, Steps) - 1) / (double)Steps;

    // ---- what is drawn ---------------------------------------------------------------------------------------------------------------------

    /// <summary>Registers the look source. Only from <c>IMod.Initialize</c>: the engine refuses it later.</summary>
    internal static void Register(ModContext context) => context.AddLookExtras(static asked => Extras(asked.Look));

    /// <summary>
    /// A pose weight of 0 for the mark, which the engine would take for a pose of the mesh (V104; design/state.md 5.6), and the closed eyes: always for the
    /// newborn's step, else as the look's side entry says (V247 D). Null for everybody without it. It is
    /// asked on any thread whenever a look is built and knows no world, so it answers from the record alone and never rests, also while the mod is suspended.
    /// </summary>
    internal static LookExtras? Extras(FcsRecord look) =>
        IsOn(look) ? new LookExtras { PoseWeights = Drawn(look) == 1 || LookSides.Of(look)?.EyesClosed == true ? Asleep : Awake } : null;

    /// <summary>The slider that closes the eyes, and how far: one value for every head (answer 330).</summary>
    internal const string EyeSlider = "narrow_eyes";
    internal const float EyesShut = 4;

    private static readonly Dictionary<string, float> Awake = new(StringComparer.Ordinal) { [Key] = 0 };
    private static readonly Dictionary<string, float> Asleep = new(StringComparer.Ordinal) { [Key] = 0, [EyeSlider] = EyesShut };
}
