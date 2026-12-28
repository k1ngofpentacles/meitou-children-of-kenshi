namespace MeitouChildrenOfKenshi;

/// <summary>
/// Where a preset slider stands during Early Childhood (design/childhood.md 4.1, rules H8, H9 and R17), in <c>double</c> and with no
/// engine type. A goal is the adult value the child inherits for the slider; it is null when <see cref="Child.Goal"/> has no such
/// key, and a goal of 0 is a goal.
/// </summary>
public static class PresetRule
{
    /// <summary>How far past <c>To</c> a slider that has one lands, as a share of the way to the goal. Growth goes the rest.</summary>
    private const double LandingNudge = 0.10;

    /// <summary>How far a slider without a <c>To</c> goes towards its goal, as a share of the way from <c>From</c>. The follow goes
    /// the rest.</summary>
    private const double FaceFraction = 0.5;

    public static bool Applies(PresetEntry entry, bool female) =>
        entry.Sex == SliderSex.Any || entry.Sex == (female ? SliderSex.Female : SliderSex.Male);

    /// <summary>The value at the end of the hold.</summary>
    public static double Landing(PresetEntry entry, double? goal) => (entry.To, goal) switch
    {
        (var to, null) => to ?? entry.From,
        (double to, double aim) => GrowthMath.Lerp(to, aim, LandingNudge),
        (null, double aim) => GrowthMath.Lerp(entry.From, aim, FaceFraction),
    };

    /// <summary>The value at progress <paramref name="p"/> of the hold, which is held within 0 and 1.</summary>
    public static double Value(PresetEntry entry, double p, double? goal) =>
        GrowthMath.Value(entry.Curve, entry.From, Landing(entry, goal), p);

    /// <summary>The check <c>hold</c> (design/tests.md 4.2, the values of design/childhood.md 6.3). Empty when correct.</summary>
    public static IEnumerable<string> Check()
    {
        var bad = new List<string>();
        void Expect(string what, double got, double expected)
        {
            if (!(Math.Abs(got - expected) <= 0.0005)) bad.Add($"{what}: {got}, expected {expected}");
        }

        var height = new PresetEntry("Height", SliderSex.Any, 70, 80, Curve.Smoothstep);
        Expect("Height landing", Landing(height, 102), 82.2);
        Expect("Height at half", Value(height, 0.5, 102), 76.1);

        var neck = new PresetEntry("Neck position", SliderSex.Any, 40, null, Curve.Linear);
        Expect("Neck position landing", Landing(neck, 100), 70);
        Expect("Neck position at half", Value(neck, 0.5, 100), 55);
        return bad;
    }
}
