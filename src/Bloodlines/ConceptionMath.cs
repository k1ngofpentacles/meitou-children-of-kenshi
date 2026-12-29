using System.Collections.Immutable;

namespace MeitouChildrenOfKenshi;

/// <summary>Where a woman stands in her cycle. <c>DaysLeft</c>: until the window closes when it is open, until it opens when it is
/// closed. <c>Number</c>: the cycle's number, which the once-per-cycle marks of <see cref="Cycle"/> are compared with.</summary>
public readonly record struct FertileWindow(bool Open, double DaysLeft, long Number);

/// <summary>
/// The arithmetic of cycle, pregnancy and late slowdown (design/conception.md 3.2, 3.5 and 3.6, and the chance of
/// design/interface.md 3.3.1), in <c>double</c> and with no engine type. It draws nothing and changes nothing.
/// </summary>
public static class ConceptionMath
{
    /// <summary>The walking speed that the slowdown leaves alone: the original's measured speed is 10.99 + k * multiplier.</summary>
    private const double SpeedBase = 10.99;

    /// <summary>The chance shown is that of the whole night (answer 120).</summary>
    private const int NightHours = 8;

    /// <summary>A window as long as the cycle, or longer, is always open; the number still goes up once per cycle.</summary>
    public static FertileWindow Window(double now, double offset, double cycle, double window)
    {
        double x = now + offset, number = Math.Floor(x / cycle), phase = x - number * cycle;
        bool open = phase < window;
        return new FertileWindow(open, (open ? window : cycle) - phase, (long)number);
    }

    /// <summary>The days from conception to birth: a quarter of <c>holdDays</c>, rounded up to a whole day once it is a day or more.</summary>
    public static double Term(double holdDays)
    {
        double term = holdDays / 4;
        return term >= 1 ? Math.Ceiling(term) : term;
    }

    /// <summary>The share of the term that has passed, 0 to 1; it stays 1 while a birth is held up. 0 when the due day is not after
    /// the conception.</summary>
    public static double Progress(Pregnancy pregnancy, double now)
    {
        double term = pregnancy.DueDay - pregnancy.ConceptionDay;
        return term > 0 ? GrowthMath.Clamp01((now - pregnancy.ConceptionDay) / term) : 0;
    }

    /// <summary>The slow factor of a pregnant woman: 1 up to <paramref name="start"/> (below 1), then a straight line to
    /// <paramref name="minFactor"/> on the due day. <paramref name="progress"/> is that of <see cref="Progress"/>: its limits change
    /// nothing here, because the factor is 1 before the start and stays at the minimum after the due day.</summary>
    public static double SlowFactor(double progress, double start, double minFactor) =>
        progress <= start ? 1 : 1 - Math.Min((progress - start) / (1 - start), 1) * (1 - minFactor);

    /// <summary>The slow factor after a birth or a miscarriage: a straight line from <paramref name="from"/> to 1 over
    /// <paramref name="recoveryHours"/>. Exactly 1 means that the recovery is over. A clock set back before the recovery's start gives
    /// the factor at its start, not a smaller one.</summary>
    public static double RecoveryFactor(double from, double recoverDay, double now, double recoveryHours)
    {
        double t = Math.Max(0, (now - recoverDay) * 24 / recoveryHours);
        return t >= 1 ? 1 : from + t * (1 - from);
    }

    /// <summary>The speed cap for a normal top speed, which must be above 0, and a slow factor. Never above the normal speed.</summary>
    public static float SpeedCap(double normal, double factor) =>
        (float)Math.Clamp(SpeedBase + (normal - SpeedBase) * factor, 0, normal);

    /// <summary>The slow factor that gives this cap at this normal top speed: <see cref="SpeedCap"/> turned round.</summary>
    public static double CapFactor(double normal, double cap) => (cap - SpeedBase) / (normal - SpeedBase);

    /// <summary>The chance of the draw of shared hour <paramref name="hour"/>, counted from 1. The table's last entry holds for every
    /// later hour.</summary>
    public static double HourChance(ImmutableArray<double> chances, int hour) => chances[Math.Min(hour, chances.Length) - 1];

    /// <summary>The chance that at least one of the next <paramref name="draws"/> hourly draws succeeds, after
    /// <paramref name="rolled"/> hours already drawn. 0 without a draw.</summary>
    public static double ChanceOver(ImmutableArray<double> chances, int rolled, int draws, double share = 1)
    {
        double none = 1;
        for (int hour = rolled + 1; hour <= rolled + draws; hour++) none *= 1 - HourChance(chances, hour) * share;
        return 1 - none;
    }

    /// <summary>
    /// The draws still to come tonight: <paramref name="elapsed"/> hours of the session count so far, the window closes in
    /// <paramref name="left"/> hours (infinity when it never closes).
    /// Choice: this count stands here beside the chance it feeds, because design/conception.md 7.3 checks both together; the panel
    /// keeps the rounding to whole percent.
    /// </summary>
    public static int NightDraws(double elapsed, double left, int rolled) =>
        // The small addend keeps a window that closes on a whole hour from losing that hour to rounding.
        (int)Math.Clamp(Math.Floor(elapsed + left + 0.000001) - rolled, 0, NightHours);

    /// <summary>The check <c>term</c> (design/tests.md 4.2, the values of design/conception.md 7.3). Empty when correct.</summary>
    public static IEnumerable<string> Check()
    {
        var bad = new List<string>();
        void Expect(string what, double got, double expected)
        {
            if (!(Math.Abs(got - expected) <= 0.0005)) bad.Add($"{what}: {got}, expected {expected}");
        }

        foreach ((double hold, double term) in new[] { (35.0, 9.0), (36, 9), (37, 10), (2, 0.5) }) Expect($"term for {hold}", Term(hold), term);

        var pregnancy = new Pregnancy { ConceptionDay = 10, DueDay = 19 };
        double At(double share) => Progress(pregnancy, 10 + 9 * share);
        const double Start = 2.0 / 3, Min = 0.3;
        Expect("factor at 1/2", SlowFactor(At(0.5), Start, Min), 1);
        Expect("factor at 5/6", SlowFactor(At(5.0 / 6), Start, Min), 0.65);
        Expect("factor at 0.99", SlowFactor(At(0.99), Start, Min), 0.321);
        Expect("progress squared at 0.99", At(0.99) * At(0.99), 0.98);

        // Choice: 0.6605 (0.321 + half of 0.679), where the table of design/conception.md 7.3 prints 0.66. In double the value is a
        // hair more than the 0.0005 of design/tests.md 4.2 away from 0.66; a wider tolerance for this line would check less.
        Expect("factor 3 hours after 0.321", RecoveryFactor(0.321, 16, 16 + 3 / 24.0, 6), 0.6605);
        Expect("factor 7 hours after 0.321", RecoveryFactor(0.321, 16, 16 + 7 / 24.0, 6), 1);

        ImmutableArray<double> chances = ShippedLists.HourlyChance;
        Expect("chance after 8 hours", ChanceOver(chances, 0, 8), 0.414);
        Expect("chance after 12 hours", ChanceOver(chances, 0, 12), 0.770);
        Expect("chance after 16 hours", ChanceOver(chances, 0, 16), 0.970);
        Expect("chance of the next hour", HourChance(chances, 1), 0.01);
        Expect("chance tonight", ChanceOver(chances, 0, NightDraws(0, 96, 0)), 0.414);
        Expect("chance tonight, the window closes in 2 hours", ChanceOver(chances, 0, NightDraws(0, 2, 0)), 0.030);
        return bad;
    }
}
