using System.Numerics;
using Meitou.Data.Characters;
using Meitou.Data.Fcs;

namespace MeitouChildrenOfKenshi;

/// <summary>Whose face an old person has: a human's, a Shek's, whose face keys have a prefix of their own, or none that is known here (a Hiver, another mod's people).</summary>
internal enum OldFace : byte
{
    None,
    Human,
    Shek,
}

/// <summary>
/// How old somebody is drawn, in the steps a look is made anew at (design/aging.md 11). It stands in the look's side entry and never in the record: a save, the character
/// screen and whoever asks for the person's own sliders have the ones it was given.
/// </summary>
/// <param name="Body">The age of the body in years, as if the age of death were 90.</param>
/// <param name="Last">How much of the look of the last years, in 16ths.</param>
/// <param name="Muscle">What of the engine's muscle value age has taken, in hundredths: the shapes hold that loss already.</param>
/// <param name="Grey">How grey the hair is, in 16ths.</param>
internal readonly record struct OldSide(byte Body, byte Last, byte Muscle, byte Grey, OldFace Face)
{
    internal const int Steps = 16;
}

/// <summary>What is needed of a person to draw its age; not rounded.</summary>
/// <param name="Keeps">1 for who keeps winning back the stats of the body, 0 for who does not (answer 514): it holds the back.</param>
/// <param name="Muscle">As <see cref="OldSide.Muscle"/>, in the engine's own unit.</param>
internal readonly record struct OldState(double Body, double Last, double Keeps, double Muscle);

/// <summary>How somebody bears itself, in degrees and shares; for <see cref="Stoop"/>.</summary>
internal readonly record struct Bearing(bool Female, float Back, float BackRun, float Knee, float LegsWalk, float ArmsWalk, float KneeWalk, float LegsRun, float ArmsRun, float KneeRun, float Elbow)
{
    internal bool IsPlain => Back == 0 && BackRun == 0 && Knee == 0 && LegsWalk == 1 && ArmsWalk == 1 && LegsRun == 1 && ArmsRun == 1;
}

/// <summary>
/// The shapes of the old (answers 512, 514, 516 and 522): body, face and bearing by the age of the body. Numbers only. The tables are <see cref="OldLookData"/>'s, drawn on the
/// bench and approved by the player (<c>runs/_lane-posing/elder/sheets/elder-8-rules.png</c>). Every row has five columns: four ages of the body with straight lines between them,
/// and the look of the last years, which is mixed in by itself.
/// </summary>
internal static class OldLook
{
    internal sealed record Slider(string Name, float Min, float Max, double[] Row, string? Opposite = null);

    internal sealed record Bulge(string Bone, Vector3 Offset, Vector3 Direction, float Radius, Vector3 Stretch, double[] Push, bool Face);

    /// <summary>A walking or running clip: the mean direction of the upper and the lower part of the limb over it, left and right, in degrees ahead of straight down.</summary>
    internal sealed record Gait(bool Run, float[] Upper, float[] Lower, bool Legs);

    /// <param name="Spine">The share of the back's bend that each of the three bones of the spine takes.</param>
    /// <param name="Foot">The direction of the foot of who stands.</param>
    internal sealed record Table(double[] Spine, Slider[] Body, Slider[] Face, Bulge[] Bulges, float Foot, Dictionary<string, Gait> Gaits);

    /// <summary>Those past the age of death who have at most this many years left have something of the look of the last years (answer 512: "the final 18 year stretch of their life").</summary>
    internal const double LastYears = 18;

    /// <summary>The column of the back that who keeps training does not go past: hunched, not stooped (answer 512).</summary>
    private const int Hunched = 2;

    internal static Table Of(bool female) => female ? OldLookData.Woman : OldLookData.Man;

    /// <summary>
    /// The age of a body as if the age of death were 90: by it the columns are read, so that who dies at 70 has looked as old by then as others at 90.
    /// Choice: proposed by the posing lane (<c>runs/_lane-posing/elder/next.md</c>); no answer names it.
    /// </summary>
    internal static double Scaled(double body, double deathAge) =>
        body <= AgingMath.Peak ? body : Math.Min(AgingMath.Peak + (body - AgingMath.Peak) * (AgingMath.DefaultDeathAge - AgingMath.Peak) / (deathAge - AgingMath.Peak), AgingMath.DefaultDeathAge);

    /// <summary>
    /// How much of the look of the last years somebody has: past the age of death and near the end, both (answer 512).
    /// Choice: it comes on evenly over the last 18 years and over the first 18 past the age of death (the posing lane's).
    /// </summary>
    internal static double Last(double years, double left, double deathAge) =>
        Math.Clamp((LastYears - left) / LastYears, 0, 1) * Math.Clamp((years - deathAge) / LastYears, 0, 1);

    internal static double Value(double[] row, double body, double last)
    {
        double[] ages = OldLookData.Ages;
        int i = 1;
        while (i < ages.Length - 1 && body > ages[i]) i++;
        double share = Math.Clamp((body - ages[i - 1]) / (ages[i] - ages[i - 1]), 0, 1), value = row[i - 1] + (row[i] - row[i - 1]) * share;
        return value + last * (row[^1] - value);
    }

    /// <summary>The back: as the rest, but no more bent than hunched for who keeps winning back what age takes. By the share between, so that nobody who gives up is bent overnight.</summary>
    private static double Held(double[] row, in OldState state)
    {
        double value = Value(row, state.Body, state.Last);
        return value - state.Keeps * Math.Max(0, value - row[Hunched]);
    }

    internal static Bearing BearingOf(bool female, OldState state)
    {
        float Of(double[] row) => (float)Value(row, state.Body, state.Last);
        return new Bearing(female, (float)Held(OldLookData.Back, state), (float)Held(OldLookData.BackRun, state), Of(OldLookData.Knee), Of(OldLookData.LegsWalk), Of(OldLookData.ArmsWalk),
            Of(OldLookData.KneeWalk), Of(OldLookData.LegsRun), Of(OldLookData.ArmsRun), Of(OldLookData.KneeRun), Of(OldLookData.Elbow));
    }

    /// <summary>The steps somebody is drawn at. A step is left only when it is passed by a quarter, so that who trains and rests by turns is not drawn anew each time.</summary>
    /// <param name="drawn">The steps drawn now.</param>
    /// <param name="greyShift">By how many years sooner or later than others this person turns grey.</param>
    internal static OldSide SideOf(in OldState state, OldFace face, double greyShift, OldSide? drawn)
    {
        static byte Step(double at, byte? was) => was is { } step && Math.Abs(at - step) < 0.75 ? step : (byte)Math.Clamp(Math.Round(at), 0, byte.MaxValue);
        double grey = Grey(state.Body + greyShift, state.Last);
        return new OldSide(Step(state.Body, drawn?.Body), Step(state.Last * OldSide.Steps, drawn?.Last), Step(state.Muscle * 100, drawn?.Muscle), Step(grey * OldSide.Steps, drawn?.Grey), face);
    }

    private static double At(OldSide side, double[] row) => Value(row, side.Body, (double)side.Last / OldSide.Steps);

    /// <summary>
    /// Adds the body's sliders to a shape's: the change of the drawn person on this one's own value. Choice: held to the character editor's limits, or to the person's own value where that
    /// lies outside of them.
    /// </summary>
    internal static void Shape(OldSide side, bool female, IReadOnlyDictionary<string, float> own, Action<string, float> set)
    {
        foreach (Slider slider in Of(female).Body)
        {
            double by = At(side, slider.Row);
            if (by != 0) set(slider.Name, Limited(slider, own.TryGetValue(slider.Name, out float value) ? value : 100, by));
        }
    }

    private static float Limited(Slider slider, float own, double by) => Math.Clamp((float)(own + by), Math.Min(own, slider.Min), Math.Max(own, slider.Max));

    /// <summary>The weights of the face's shape keys. The record holds them in hundredths, and of a pair one is 0.</summary>
    internal static Dictionary<string, float> Weights(OldSide side, bool female, FcsRecord look)
    {
        var weights = new Dictionary<string, float>(StringComparer.Ordinal);
        if (side.Face == OldFace.None) return weights;

        string prefix = side.Face == OldFace.Shek ? ChildLook.BonePrefix : "";
        foreach (Slider slider in Of(female).Face)
        {
            double by = At(side, slider.Row);
            if (by == 0) continue;

            string name = prefix + slider.Name;
            string? other = slider.Opposite is { } opposite ? prefix + opposite : null;
            float plus = look.Floats.GetValueOrDefault(name), minus = other is null ? 0 : look.Floats.GetValueOrDefault(other);
            float value = Limited(slider, (minus > 0 && plus <= 0 ? -minus : plus) * 100, by) * 0.01f;
            weights[name] = other is null ? value : Math.Max(value, 0);
            if (other is not null) weights[other] = Math.Max(-value, 0);
        }

        return weights;
    }

    internal static List<LookBulge> Bulges(OldSide side, bool female)
    {
        var bulges = new List<LookBulge>();
        foreach (Bulge one in Of(female).Bulges)
        {
            if (one.Face && side.Face == OldFace.None) continue;
            if (At(side, one.Push) is var push && Math.Abs(push) >= 0.002) bulges.Add(new LookBulge(one.Bone, one.Offset, one.Radius, (float)push) { Direction = one.Direction, Stretch = one.Stretch });
        }

        return bulges;
    }

    /// <summary>
    /// The source for <c>ModContext.AddLookExtras</c>: face and bulges of a look whose record has an old one's side entry; null for every other. The engine asks on any thread.
    /// </summary>
    internal static LookExtras? Extras(LookExtrasContext context) =>
        LookSides.Of(context.Look)?.Old is { } side ? new LookExtras { PoseWeights = Weights(side, context.Female, context.Look), Bulges = Bulges(side, context.Female) } : null;

    // ---- the hair ----

    /// <summary>
    /// The share of grey hair by the age of the body. From one survey of 4,192 people: between 45 and 65 74 in 100 had some, 27 in 100 of their hair on average (Panhard 2012, PMID 22716034,
    /// the abstract). Choice: the line through that point, white at last, by eye; that it follows the body and with it training, as the face does (answer 512).
    /// </summary>
    internal static double Grey(double age, double last)
    {
        double value = age <= 35 ? 0 : age <= 55 ? 0.27 * Math.Pow((age - 35) / 20, 1.5) : Math.Min(0.27 + 0.63 * (age - 55) / 35, 0.9);
        return value + last * (1 - value);
    }

    /// <summary>Choice, by eye: the colour of hair without any.</summary>
    private static readonly Vector3 White = new(0.72f, 0.71f, 0.69f);

    internal static Vector3 Hair(Vector3 own, OldSide side)
    {
        // Fair hair is not made darker by it.
        Vector3 grey = Vector3.Max(White, new Vector3(Math.Max(own.X, Math.Max(own.Y, own.Z))));
        return Vector3.Lerp(own, grey, (float)side.Grey / OldSide.Steps);
    }

    // ---- the skin ----

    /// <summary>How worn the skin of the face is, in the steps its maps are made at; 0 to <see cref="Wear.Steps"/>. Choice, by eye: furrows from the forties on.</summary>
    internal static byte WearOf(OldSide side) => (byte)Math.Round(At(side, WearRow) * Wear.Steps);

    private static readonly double[] WearRow = [0, 0.2, 0.5, 0.85, 1];
}
