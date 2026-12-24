using CurveName = MeitouChildrenOfKenshi.Curve;

namespace MeitouChildrenOfKenshi;

/// <summary>
/// The arithmetic of growth (design/growth.md 3.1, the roll of 3.4 and the next due day of 3.3), in <c>double</c> and with no engine
/// type. It draws no number itself: a roll takes its two numbers from its caller, which draws them with <see cref="Dice"/> and the
/// seed of the roll's key (decision V73 b).
/// </summary>
public static class GrowthMath
{
    public static double Clamp01(double x) => Math.Clamp(x, 0, 1);

    public static double Lerp(double a, double b, double c) => a + c * (b - a);

    public static double Curve(CurveName curve, double t)
    {
        t = Clamp01(t);
        return curve switch
        {
            CurveName.Smoothstep => t * t * (3 - 2 * t),
            CurveName.EaseOutQuad => 1 - (1 - t) * (1 - t),
            _ => t,
        };
    }

    /// <summary>The t at which the curve reaches y.</summary>
    public static double Inverse(CurveName curve, double y)
    {
        y = Clamp01(y);
        return curve switch
        {
            CurveName.Smoothstep => 0.5 - Math.Sin(Math.Asin(1 - 2 * y) / 3),
            CurveName.EaseOutQuad => 1 - Math.Sqrt(1 - y),
            _ => y,
        };
    }

    /// <summary>A slider's value at progress t.</summary>
    public static double Value(CurveName curve, double start, double target, double t) => Lerp(start, target, Curve(curve, t));

    /// <summary>The start value from which the growth reaches the present value at the share c0 of the curve, so that nothing
    /// jumps at a tagging. Close to the end there is no such value: the present one is kept.</summary>
    public static double StartFor(double current, double target, double c0) =>
        c0 >= 0.999 ? current : (current - target * c0) / (1 - c0);

    public static bool Applies(GrowthSlider slider, bool female) =>
        slider.Sex == SliderSex.Any || slider.Sex == (female ? SliderSex.Female : SliderSex.Male);

    /// <summary>A face slider: its name begins with a lowercase letter.</summary>
    private static bool IsFace(string name) => name.Length > 0 && char.IsLower(name[0]);

    /// <summary>Whether a face slider's value was never set for this character. No other slider is ever unset.</summary>
    public static bool LooksUnset(GrowthSlider slider, double current, bool faceUnset)
    {
        if (!IsFace(slider.Name)) return false;

        double low = Math.Min(slider.From, slider.To), high = Math.Max(slider.From, slider.To);
        double tolerance = Math.Max(0.5 * (high - low), 0.2);
        return current < low - tolerance || current > high + tolerance || faceUnset;
    }

    /// <summary>Whether the whole face is unset: at least one applying face slider has a value, and all of those are about 0.</summary>
    public static bool FaceUnset(GrowthEntry entry, IReadOnlyDictionary<string, float> rule, bool female)
    {
        bool any = false;
        foreach (GrowthSlider slider in entry.Sliders)
        {
            if (!IsFace(slider.Name) || !Applies(slider, female) || !rule.TryGetValue(slider.Name, out float value)) continue;

            if (!(value > -0.005 && value < 0.005)) return false;
            any = true;
        }

        return any;
    }

    /// <summary>A roll in [-1, 1), more often near 0, from two numbers in [0, 1).</summary>
    public static double Roll(double first, double second) => first + second - 1;

    /// <summary>The adult target round a centre. With a goal the spread is wider. Not clamped. A slider whose range is missing or
    /// not above 0 takes the centre as its target and draws no number; the caller decides that.</summary>
    public static double Target(double centre, double range, bool hasGoal, double roll) =>
        centre + Math.Abs(centre) * (hasGoal ? range * 1.2 : range) * roll;

    /// <summary>The share of the growth that has passed. A clock before the birth day gives 0.</summary>
    public static double Progress(double day, double bornDay, double days) => Clamp01((day - bornDay) / days);

    /// <summary>The birth day at which a child has the given progress today.</summary>
    public static double BornDay(double day, double progress, double days) => day - progress * days;

    /// <summary>
    /// The next due day after a full update at day <paramref name="updated"/>: one update a day, every quarter of a day in the last
    /// day, and one when the time is up. With a child's own length of growth set, every tenth of a day.
    /// </summary>
    public static double NextDue(double updated, double end, bool ownLength) =>
        ownLength
            ? Math.Min(end, updated + 0.1)
            : Math.Min(end, Math.Min(updated + 1, Math.Max(end - 1, updated + 0.25)));

    /// <summary>The check <c>curves</c> (design/tests.md 4.2). Empty when correct.
    /// Choice: two checks sit in this class, so they are CheckCurves and CheckGrowth, not the Check() of that section.</summary>
    public static IEnumerable<string> CheckCurves()
    {
        var bad = new List<string>();
        Expect(bad, "smoothstep 0.25", Curve(CurveName.Smoothstep, 0.25), 0.15625);
        Expect(bad, "inverse smoothstep 0.15625", Inverse(CurveName.Smoothstep, 0.15625), 0.25);
        Expect(bad, "easeOutQuad 0.5", Curve(CurveName.EaseOutQuad, 0.5), 0.75);
        Expect(bad, "inverse easeOutQuad 0.75", Inverse(CurveName.EaseOutQuad, 0.75), 0.5);
        return bad;
    }

    /// <summary>
    /// The check <c>growth</c> (design/tests.md 4.2, the table of design/growth.md 8.1). Empty when correct. The stat ends are the
    /// default table's; each value is compared at the places the table prints.
    /// </summary>
    public static IEnumerable<string> CheckGrowth()
    {
        var bad = new List<string>();

        // Greenlander Height, 80 to 102, range 0.05, both numbers 0.75.
        double roll = Roll(0.75, 0.75);
        double target = Target(102, 0.05, false, roll);
        Expect(bad, "roll", roll, 0.5);
        Expect(bad, "target", target, 104.55);
        Expect(bad, "target with a goal of 96", Target(96, 0.05, true, roll), 98.88);
        Expect(bad, "value at half", Value(CurveName.Smoothstep, StartFor(80, target, 0), target, 0.5), 92.275);

        Expect(bad, "strength multiplier at half", Lerp(1, 1.09, 0.5), 1.045);
        Expect(bad, "dexterity multiplier at half", Lerp(1, 0.91, 0.5), 0.955);
        Expect(bad, "limb multiplier at half", Lerp(1, 1.4286, 0.5), 1.2143, 0.00005);
        Expect(bad, "part of 70 at half", 70 * Lerp(1, 1.4286, 0.5), 85.0, 0.05);
        Expect(bad, "part of 70 at the end", 70 * Lerp(1, 1.4286, 1), 100.0, 0.05);
        Expect(bad, "part of 87 at half", 87 * Lerp(1, 1.4286, 0.5), 105.6, 0.05);
        Expect(bad, "part of 87 at the end", 87 * Lerp(1, 1.4286, 1), 124.3, 0.05);

        // Tagged on day 10 at t0 = 0.2 with 70 days.
        double born = BornDay(10, 0.2, 70), end = born + 70;
        Expect(bad, "birth day", born, -4);
        Expect(bad, "end day", end, 66);
        var days = new List<double>();
        for (double day = 10; day < end && days.Count < 100;) days.Add(day = NextDue(day, end, false));
        double[] expected = [.. Enumerable.Range(11, 55).Select(d => (double)d), 65.25, 65.5, 65.75, 66];
        if (days.Count != expected.Length || days.Where((d, i) => Math.Abs(d - expected[i]) > 0.0005).Any())
            bad.Add($"update days: {days.Count} of them, the last {string.Join(", ", days.TakeLast(5))}");

        // The growth time changed from 70 to 140 days at half.
        double at = born + 35, progress = Progress(at, born, 70), moved = BornDay(at, progress, 140);
        Expect(bad, "progress kept", Progress(at, moved, 140), 0.5);
        Expect(bad, "days left", moved + 140 - at, 70);

        return bad;
    }

    private static void Expect(List<string> bad, string what, double got, double expected, double tolerance = 0.0005)
    {
        if (!(Math.Abs(got - expected) <= tolerance)) bad.Add($"{what}: {got}, expected {expected}");
    }
}
