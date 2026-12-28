using Meitou.Data.Characters;
using Meitou.Modding;
using Meitou.Simulation;

namespace MeitouChildrenOfKenshi;

/// <summary>
/// Every layer of look bulges the mod has (design/look.md 3.5), in one fixed order, set or cleared together. The engine neither saves nor
/// hashes a layer: the look is computed again after a load. What a child's layers are is pure (<see cref="For"/>); the engine's layer
/// objects are of the run, not of a world, as the engine takes them only in <c>Initialize</c>.
/// </summary>
internal static class LookLayers
{
    internal const string Head = "Head", Chest = "Chest", Shape = "Shape", Belly = "Belly";

    /// <summary>The engine rounds a strength to this many steps and rebuilds the look at each: the look moves by the day, without jumps
    /// that show.</summary>
    internal const int Steps = 64;

    /// <summary>
    /// The curves that have an item in the table, so a new table brings its layer and an empty one is never registered.
    /// Choice: design/look.md 3.5 names today's order (Stat, PubUp, BustDown) and not its rule for a later table; the order of
    /// <see cref="BodySculpt.Curves"/> is taken, which is the patch's order of registration.
    /// </summary>
    private static readonly string[] Sculpted = [.. BodySculpt.Curves.Where(curve => BodySculpt.Table.Any(item => item.Curve == curve))];

    /// <summary>The layers in their order. <see cref="Belly"/> is the last one and the pregnancy's; the others are a child's. <see cref="Shape"/> stands after those that were
    /// there before it, so that each of them keeps its place.</summary>
    internal static readonly IReadOnlyList<string> Names = [Head, Chest, .. Sculpted, Shape, Belly];

    /// <summary>The place of <see cref="Belly"/> in <see cref="Names"/>.</summary>
    internal static readonly int BellyAt = Names.Count - 1;

    /// <summary>The engine's layers in the order of <see cref="Names"/>; null without a game.</summary>
    private static ModLookBulges[]? _layers;

    /// <summary>Registers every layer. Only from <c>IMod.Initialize</c>: the engine refuses it later.</summary>
    internal static void Register(ModContext context)
    {
        var layers = new ModLookBulges[Names.Count];
        for (int i = 0; i < layers.Length; i++)
        {
            layers[i] = context.AddLookBulges();
            layers[i].Steps = Steps;
        }

        _layers = layers;
    }

    /// <summary>
    /// The state of every layer of a child at model age <paramref name="q"/>, in the order of <see cref="Names"/>.
    /// Choice: the strengths are the formulas' own, not rounded to 64ths; design/look.md 3.5 does not say who rounds. The engine does it
    /// when it takes them, so a strength under 1/128 is set and drawn as 0 and not cleared: the same picture, one entry more.
    /// </summary>
    /// <param name="shek">Whether the child is drawn on the Shek's meshes (<see cref="ChildLook.BoneNamed"/> of its race): the marks of a girl's
    /// trunk are her mesh family's, and the head has the pushes of the horns and plates.</param>
    /// <param name="faceStrength">The player's setting. It is the sliders' (<see cref="ChildLook.Compute"/>), and of the layers only the Shek pushes go by it.</param>
    internal static IReadOnlyList<LayerState> For(Child child, double q, bool shek = false, double faceStrength = 1)
    {
        bool female = child.Female, hooks = TrunkMove.Available;
        var states = new LayerState[Names.Count];
        for (int i = 0; i < states.Length; i++)
        {
            states[i] = Names[i] switch
            {
                Head => new LayerState(HeadShapes.For(female, q, shek, faceStrength), (float)HeadShapes.Strength(female, q)),

                // The marker is no bulge: it asks for the bust's part of the one move. Never without its hooks, as the engine would bake a bump.
                Chest => female && hooks ? new LayerState([ChestMorph.Marker], (float)ChestMorph.Strength(q)) : LayerState.None,

                // No bulge either: the age that the tables of the head, trunk and limbs are read at (GrowthShape). It says the age itself, so its strength is whole.
                Shape => hooks && GrowthShape.Item(female, shek, q) is { } shape ? new LayerState([shape], 1) : LayerState.None,

                // The pregnancy's (design/look.md 3.9 C): no child has it, and Apply does not touch it.
                Belly => LayerState.None,
                var curve => BodySculpt.For(curve, female, child, hooks, shek) is { Count: > 0 } bulges
                    ? new LayerState(bulges, (float)BodySculpt.Strength(curve, female, q))
                    : LayerState.None,
            };
        }

        return states;
    }

    /// <summary>
    /// Brings a character's child layers to the states. Serial phases only. A layer that draws nothing is cleared and gets nothing else:
    /// setting an empty list removes the engine's entry, and a strength after it would make a new one and throw away the engine's built
    /// look each time (design/look.md 3.5). Equal input costs nothing, the engine compares it. Without <see cref="Register"/> it does nothing.
    /// </summary>
    internal static void Apply(CharacterCold cold, IReadOnlyList<LayerState> layers)
    {
        if (_layers is not { } mine) return;

        // Choice: design/look.md 3.5 does not speak of a list of another length. It is refused before the first change: it would put a
        // state on the wrong layer or leave half a model.
        if (layers.Count != mine.Length) throw new ArgumentException($"{layers.Count} layer states for {mine.Length} layers", nameof(layers));

        for (int i = 0; i < mine.Length; i++)
        {
            if (Names[i] == Belly) continue;

            if (layers[i].Draws)
            {
                mine[i].Set(cold, layers[i].Bulges);
                mine[i].SetStrength(cold, layers[i].Strength);
            }
            else
            {
                mine[i].Clear(cold);
            }
        }
    }

    /// <summary>Sets or clears the pregnancy's layer alone (design/look.md 3.9 C), by the rule of <see cref="Apply"/>. Serial phases only.</summary>
    internal static void SetBelly(CharacterCold cold, LayerState belly)
    {
        if (_layers?[BellyAt] is not { } layer) return;

        if (belly.Draws)
        {
            layer.Set(cold, belly.Bulges);
            layer.SetStrength(cold, belly.Strength);
        }
        else
        {
            layer.Clear(cold);
        }
    }

    /// <summary>
    /// The bulges a look gets from these states as the engine would add them (<c>CharacterBulges.Combined</c>): behind its own, each push times
    /// its layer's strength in steps. Null when no layer pushes anything. For the character screen, whose figure has no layers of its own.
    /// </summary>
    internal static List<LookBulge>? Pushes(IReadOnlyList<LookBulge> own, IReadOnlyList<LayerState> layers)
    {
        List<LookBulge>? all = null;
        foreach (LayerState layer in layers)
        {
            float strength = MathF.Round(layer.Strength * Steps) / Steps;
            if (!layer.Draws || strength == 0) continue;

            foreach (LookBulge bulge in layer.Bulges)
                if (bulge.Push != 0) (all ??= [.. own]).Add(bulge with { Push = bulge.Push * strength });
        }

        return all;
    }

    /// <summary>Takes every child layer off a character: at the hand-over, and when a child stops being tracked. The pregnancy's stays.</summary>
    internal static void ClearChild(CharacterCold cold)
    {
        if (_layers is not { } mine) return;

        for (int i = 0; i < mine.Length; i++)
            if (Names[i] != Belly) mine[i].Clear(cold);
    }

    /// <summary>What the engine holds for a character now, one entry a layer in the order of <see cref="Names"/>: how many bulges and
    /// which strength (<c>cok-look</c>, <c>cok-look-check</c>). Empty without the registration.</summary>
    internal static IReadOnlyList<(int Bulges, float Strength)> Read(CharacterCold cold) =>
        _layers is null ? [] : [.. _layers.Select(layer => (layer.Of(cold).Count, layer.StrengthOf(cold)))];

    /// <summary>
    /// Every strength is 0 at 18, so that nothing jumps at the hand-over, and every sculpt push is finite (design/tests.md 4.2 and
    /// design/look.md 3.7). The curves without a layer are checked too, and that the table names no curve without a formula, which would
    /// be left out without a word. Returns what failed.
    /// </summary>
    internal static IReadOnlyList<string> SelfCheck()
    {
        var bad = new List<string>(HeadShapes.SelfCheck());
        foreach (BodySculpt.Item item in BodySculpt.Table)
            if (Array.IndexOf(BodySculpt.Curves, item.Curve) < 0) bad.Add($"{item.Name}: no curve '{item.Curve}'");

        foreach (bool female in new[] { false, true })
        {
            string tag = female ? "F" : "M";
            if (HeadShapes.Strength(female, GrowthCurve.AdultAge) != 0) bad.Add($"{tag} {Head}: strength {HeadShapes.Strength(female, GrowthCurve.AdultAge)} at 18");
            foreach (string curve in BodySculpt.Curves)
                if (BodySculpt.Strength(curve, female, GrowthCurve.AdultAge) != 0)
                    bad.Add($"{tag} {curve}: strength {BodySculpt.Strength(curve, female, GrowthCurve.AdultAge)} at 18");

            // Without values, at the ends of what a slider can hold, and far outside.
            foreach (float? value in new float?[] { null, 0, 100, 200, -10000, 10000 })
            {
                var child = new Child(0) { Female = female };
                if (value is { } all)
                    foreach (BodySculpt.Item item in BodySculpt.Table)
                        foreach ((string key, _) in item.Mod) child.Target[key] = all;

                foreach (string curve in BodySculpt.Curves)
                    foreach (bool hooks in new[] { false, true })
                        foreach (bool shek in new[] { false, true })
                            foreach (LookBulge bulge in BodySculpt.For(curve, female, child, hooks, shek))
                                if (!float.IsFinite(bulge.Push) || bulge.Problem() is not null)
                                    bad.Add($"{tag} {curve} on {bulge.Bone}: push {bulge.Push}, {bulge.Problem() ?? "valid"}, with every value at {value?.ToString() ?? "none"}");
            }
        }

        if (ChestMorph.Strength(GrowthCurve.AdultAge) != 0) bad.Add($"{Chest}: strength {ChestMorph.Strength(GrowthCurve.AdultAge)} at 18");
        return bad;
    }
}
