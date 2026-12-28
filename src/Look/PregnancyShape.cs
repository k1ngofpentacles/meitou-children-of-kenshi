using System.Numerics;
using Meitou.Data.Characters;
using Meitou.Data.Fcs;

namespace MeitouChildrenOfKenshi;

/// <summary>What is drawn on a woman at one step of her belly: the sliders to write, the side entry and the belly's bulges.</summary>
/// <param name="Step">0 to <see cref="PregnancyShape.Steps"/>; 0 also for a pregnancy that is over, whose shape is taken off.</param>
/// <param name="Floats">The sliders of which her own value is known, and no other.</param>
internal sealed record ShapeLook(int Step, IReadOnlyDictionary<string, float> Floats, LookSide Side, LayerState Belly)
{
    /// <summary>Whether a record has each of the sliders at exactly this value.</summary>
    internal bool Written(FcsRecord record) =>
        Floats.All(f => record.Floats.TryGetValue(f.Key, out float live) && BitConverter.SingleToInt32Bits(live) == BitConverter.SingleToInt32Bits(f.Value));
}

/// <summary>
/// The shape of a pregnancy (design/look.md 3.9 C), as the player chose it (answers 61, 74, 75): the three sliders of the original move a
/// little, a layer of bulges makes the round belly, the breasts grow by the same volume in every woman, and the painted navel moves down onto
/// the belly. Everything follows the share of the term that has passed, squared, in 32 steps. Pure functions of the pregnancy's numbers:
/// when a look is drawn is <see cref="LookQueue"/>'s.
/// </summary>
internal static class PregnancyShape
{
    internal const string Stomach = "Stomach", Waist = "Waist", Posture = "Posture";

    /// <summary>The bone factor of <see cref="BoneFactors.Names"/> the breasts grow by; above 100 a point is 10 ml in each.</summary>
    internal const string Breast = "Breast";

    /// <summary>The steps of the belly (V9).</summary>
    internal const int Steps = 32;

    // What the sliders gain at term. A woman whose own value is at the original's end value already keeps it, as in the original.
    private const double StomachGain = 18, StomachEnd = 190, WaistGain = 12, WaistEnd = 155, PostureEnd = 10;

    /// <summary>The breasts at term, in points above 100: 227 ml each (answer 75).</summary>
    private const double BreastGain = 22.7;

    private const int NavelSteps = 3;

    private const string Bone = "Bip01 Spine1";
    private const float Gain = 4;

    /// <summary>The patch's six bulges (<c>PregnancyLook.Shapes</c>), in the bind pose's units: a dome from under the ribs to the pubic bone.
    /// The second lies near the first because the engine caps one bulge at 0.45 of its reach.</summary>
    internal static readonly IReadOnlyList<LookBulge> Bulges =
    [
        new(Bone, new Vector3(0, -0.2f, 0.6f), 2.7f, 0.29f * Gain) { Direction = new Vector3(0, 0, 1), Stretch = new Vector3(1, 1.15f, 1) },
        new(Bone, new Vector3(0, -0.45f, 0.9f), 2.3f, 0.2f * Gain) { Direction = new Vector3(0, 0, 1) },
        new(Bone, new Vector3(0, -1.0f, 0.7f), 2.1f, 0.2f * Gain) { Direction = new Vector3(0, 0, 1) },
        new(Bone, new Vector3(0, 0.7f, 0.7f), 1.9f, 0.12f * Gain) { Direction = new Vector3(0, 0, 1) },
        new(Bone, new Vector3(1.1f, -0.2f, 0.3f), 1.6f, 0.07f * Gain) { Direction = new Vector3(1, 0, 0.3f) },
        new(Bone, new Vector3(-1.1f, -0.2f, 0.3f), 1.6f, 0.07f * Gain) { Direction = new Vector3(-1, 0, 0.3f) },
    ];

    /// <summary>The step for a share of the term: rounded, not cut off.</summary>
    internal static int StepOf(double progress) => (int)Math.Round(progress * progress * Steps);

    /// <summary>The step a woman's belly is at on this day; 0 without a pregnancy.</summary>
    internal static int StepOf(Cycle woman, double day) => woman.Pregnancy is { } pregnancy ? StepOf(ConceptionMath.Progress(pregnancy, day)) : 0;

    /// <summary>
    /// The step to draw her at (V214): that of this day, but the one she died with for the body of a woman who died with a shape on her, whose
    /// pregnancy is over. One brought back to life (the game's own debug command) is drawn like any other woman without a pregnancy.
    /// </summary>
    internal static int StepOf(Cycle woman, double day, bool dead) => KeptByTheDead(woman, dead) ?? StepOf(woman, day);

    /// <summary>The step of the shape a dead woman keeps; null for one who is alive or had none on her when she died. Her body is dead a tick before
    /// the mod is told and the number is set: in that tick it is the shape that was drawn on her last.</summary>
    internal static int? KeptByTheDead(Cycle woman, bool dead) => dead ? woman.DiedAtStep ?? Drawn(woman) : null;

    /// <summary>The step of the shape that was drawn on her last and is on her still; null without one. It can outlast the pregnancy by some ticks,
    /// because the queue applies one look a tick at most, and at the birth of an infant that is its bundle.</summary>
    internal static int? Drawn(Cycle woman) => woman.ShapeStep > 0 ? woman.ShapeStep : null;

    /// <summary>The step of the shape that is on her now.
    /// Choice: the one drawn last, which can be a step behind the day, or that of an earlier pregnancy: V214 has "the step of her shape at her death"
    /// and says that the body does not change. Where nothing has been drawn on her since the load, it is that of this day.</summary>
    internal static int StepOn(Cycle woman, double day) => woman.ShapeStep >= 0 ? woman.ShapeStep : StepOf(woman, day);

    /// <summary>Whether a woman is drawn by this file: she is pregnant, the shape has not come off her record yet, or she died with it.
    /// Choice: also while <c>ShapeRecord</c> is set, which design/look.md 3.1 (point 4) does not name: a woman whose record had none of
    /// the three sliders has an empty <c>OwnShape</c>, and her belly and breasts would stay on her after the end.</summary>
    internal static bool Draws(Cycle woman) => woman.Pregnancy is not null || woman.OwnShape.Count > 0 || woman.ShapeRecord is not null || woman.DiedAtStep is not null;

    /// <summary>
    /// Copies the pregnancy's three own values into <c>OwnShape</c> when that is empty (design/look.md 2.2). A table that is filled stays: her
    /// record still has the shape of an earlier pregnancy, and these are her own values. Returns whether anything saved has changed.
    /// </summary>
    internal static bool Keep(Cycle woman)
    {
        if (woman.Pregnancy is not { } pregnancy || woman.OwnShape.Count > 0) return false;

        foreach ((string name, float? own) in new[] { (Stomach, pregnancy.OwnStomach), (Waist, pregnancy.OwnWaist), (Posture, pregnancy.OwnPosture) })
            if (own is float value) woman.OwnShape[name] = value;
        return woman.OwnShape.Count > 0;
    }

    /// <summary>The look at a step, from her own values. Step 0 is she herself: her own sliders, no factor, no navel step, no belly.</summary>
    /// <param name="skin">Her face skin, which is not the pregnancy's but belongs into every side entry (design/faceskin.md 3.6).</param>
    internal static ShapeLook Compute(Cycle woman, int step, SkinSide? skin)
    {
        double p = (double)step / Steps;
        var floats = new Dictionary<string, float>(StringComparer.Ordinal);
        if (woman.OwnShape.TryGetValue(Stomach, out float stomach)) floats[Stomach] = stomach >= StomachEnd ? stomach : (float)(stomach + StomachGain * p);
        if (woman.OwnShape.TryGetValue(Waist, out float waist)) floats[Waist] = waist >= WaistEnd ? waist : (float)(waist + WaistGain * p);
        if (woman.OwnShape.TryGetValue(Posture, out float posture)) floats[Posture] = posture > PostureEnd ? (float)(posture + p * (PostureEnd - posture)) : posture;

        var factors = new Dictionary<string, float>(StringComparer.Ordinal);
        if (step > 0 && BoneFactors.Available) factors[Breast] = (float)Math.Round(100 + BreastGain * Math.Sqrt(p));
        int navel = (int)Math.Round(Math.Clamp((p - 0.2) / 0.7, 0, 1) * NavelSteps);
        return new ShapeLook(step, floats, new LookSide(factors, 0, navel, skin), step > 0 ? new LayerState(Bulges, (float)p) : LayerState.None);
    }
}

/// <summary>What of a pregnancy's shape is on a character now, read off its look record, its side entry and the engine's layer: for
/// <c>cok-preg-look</c> and the golden set <c>preg</c>.</summary>
/// <param name="Belly">The layer's strength; 0 without its bulges, for which the engine names the strength 1.</param>
/// <param name="Breast">100 without a factor.</param>
internal readonly record struct PregnancyDrawn(float? Stomach, float? Waist, float? Posture, float Belly, float Breast, int Navel)
{
    internal static PregnancyDrawn Of(ILookWorld engine, in LookBody body)
    {
        FcsRecord? record = body.Record;
        float? Slider(string name) => record is not null && record.Floats.TryGetValue(name, out float value) ? value : null;
        IReadOnlyList<(int Bulges, float Strength)> layers = engine.LayersOf(body.Id);
        (int bulges, float strength) = layers.Count == LookLayers.Names.Count ? layers[LookLayers.BellyAt] : (0, 0f);
        return new PregnancyDrawn(Slider(PregnancyShape.Stomach), Slider(PregnancyShape.Waist), Slider(PregnancyShape.Posture), bulges > 0 ? strength : 0,
            body.Side?.Factors.GetValueOrDefault(PregnancyShape.Breast, 100) ?? 100, body.Side?.NavelStep ?? 0);
    }
}
