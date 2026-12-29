using Meitou.Data.Gameplay.Bodies;
using Meitou.Simulation.Bodies;

namespace MeitouChildrenOfKenshi;

/// <summary>What ended a life of old age (design/aging.md 7; answer 504). Saved by name.</summary>
public enum NaturalCause
{
    None = 0,
    Asleep,
    HeartFailure,
    Stroke,
    Pneumonia,
    Frailty,
    Fall,
    BloodClot,
}

/// <summary>
/// How a grown person's body goes down with age (design/aging.md 3 to 7; answers 500 and 504): numbers only. The tables are <see cref="AgingData"/>'s. It is the mirror of
/// <see cref="BodyShare"/> and <see cref="MuscleCap"/>, which bring a child up to a grown body.
/// </summary>
internal static class AgingMath
{
    /// <summary>One stat that falls: what is left of it for who does nothing, and what the best on record had, both as a share of the peak.</summary>
    /// <param name="Fit">Whether it says how well the body was kept: what holds old age back, and what names a cause of death.</param>
    internal sealed record Falling(string Name, StatsEnumerated Stat, double[] Left, double[] Top, bool Fit = false);

    /// <summary>The age after which anything falls.</summary>
    internal const double Peak = 35;

    /// <summary>18 years are this many days at the default lengths of childhood (answer 500), which are the two settings' 35 and 70.</summary>
    private const double GrownInDays = 120, DefaultDays = 105;

    /// <summary>Whoever has no birth day in the mod is drawn between these (answer 502).</summary>
    internal const double DrawnFrom = 20, DrawnTo = 40;

    // The engine's muscle value is 0 at 20 of the stat, and rises by 1 over 79.
    private const double Plain = 20, Span = 79;

    internal static readonly Falling[] Stats =
    [
        new("_strength", StatsEnumerated.Strength, AgingData.StrengthLeft, AgingData.StrengthTop, Fit: true),
        new("_toughness", StatsEnumerated.Toughness, AgingData.ToughnessLeft, AgingData.ToughnessTop, Fit: true),
        new("_dexterity", StatsEnumerated.Dexterity, AgingData.DexterityLeft, AgingData.DexterityTop, Fit: true),
        new("_athletics", StatsEnumerated.Athletics, AgingData.AthleticsLeft, AgingData.AthleticsTop, Fit: true),
        new("swimming", StatsEnumerated.Swimming, AgingData.SwimmingLeft, AgingData.SwimmingTop),

        // The eye and the mind, in the last years and faster (answer 507). Choice: these eight; what the hand has learned stays, and so does fighting.
        new("perception", StatsEnumerated.Perception, AgingData.EyeLeft, AgingData.EyeTop),
        new("bows", StatsEnumerated.Crossbows, AgingData.EyeLeft, AgingData.EyeTop),
        new("turrets", StatsEnumerated.Turrets, AgingData.EyeLeft, AgingData.EyeTop),
        new("friendlyFire", StatsEnumerated.FriendlyFire, AgingData.EyeLeft, AgingData.EyeTop),
        new("medic", StatsEnumerated.Medic, AgingData.MindLeft, AgingData.MindTop),
        new("engineer", StatsEnumerated.Engineering, AgingData.MindLeft, AgingData.MindTop),
        new("robotics", StatsEnumerated.Robotics, AgingData.MindLeft, AgingData.MindTop),
        new("science", StatsEnumerated.Science, AgingData.MindLeft, AgingData.MindTop),
    ];

    /// <summary>The days of one year of a grown person's life. It goes with the days of childhood, so that a child never catches up with its parents, and a people that grows up more slowly,
    /// as the Shek, lives longer by as much (answer 510).</summary>
    /// <param name="growthDays">The setting, times the race's own pace.</param>
    internal static double YearDays(double growthDays, double holdDays) => GrownInDays / GrowthCurve.AdultAge * (growthDays + holdDays) / DefaultDays;

    /// <summary>The value of a row of <see cref="AgingData"/> at an age, in straight lines between its years. Before the row it is the first; past it, where nobody has measured
    /// anything, the value goes on sinking by the share it lost in the row's last ten years.</summary>
    internal static double At(double[] row, double age)
    {
        double at = Math.Max((age - Peak) / 5, 0), past = at - (row.Length - 1);
        if (past > 0) return row[^1] * Math.Pow(row[^1] / row[^3], past / 2);

        int low = Math.Min((int)at, row.Length - 2);
        return row[low] + (row[low + 1] - row[low]) * (at - low);
    }

    /// <summary>What the best on record had at an age: as far as somebody gets who was never that strong before. At the peak and before it the game's own end of the curve.</summary>
    internal static double Record(Falling stat, double age) => CharacterStats.XpCap * At(stat.Top, age);

    /// <summary>What becomes of a stat that nobody trains while its owner goes from one age to another.</summary>
    internal static double Aged(Falling stat, double value, double from, double to) => to <= Peak ? value : value * At(stat.Left, to) / At(stat.Left, from);

    // ---- winning back (answers 513 and 515) ----

    /// <summary>
    /// The part of what age has taken that training can win back (answer 520: "All at first, half when old"). Choice: all of it up to 55, the middle of middle age, from there
    /// down to <see cref="AgingData.KeptByTraining"/> at 90, and that from then on. The bend keeps the cap from sinking faster than any stat does by itself: training would do nothing then.
    /// </summary>
    internal static double Winnable(double age) =>
        1 - (1 - AgingData.KeptByTraining) * Math.Pow(Math.Clamp((age - AllUntil) / (DefaultDeathAge - AllUntil), 0, 1), 0.9);

    private const double AllUntil = 55;

    /// <summary>How far training brings a stat back. It lies between what is left without training and the old best, and never rises with age.</summary>
    /// <param name="bestAge">The age of that best.</param>
    internal static double Cap(Falling stat, double best, double bestAge, double age) => best * (1 - (1 - Winnable(age)) * (1 - Aged(stat, 1, bestAge, age)));

    /// <summary>The most anybody can have at an age: who was at the end of the game's curve at the peak and has won back all that can be.</summary>
    internal static double Most(Falling stat, double age) => Cap(stat, CharacterStats.XpCap, Peak, age);

    /// <summary>
    /// What a gain adds to a stat below its cap. The levels are won back as if from level 1: the first of them costs what level 1 costs, and who has let more go pays up to the
    /// price of as many levels (answer 513). The curve is the engine's own (<see cref="CharacterStats.CoreGain"/>).
    /// </summary>
    /// <param name="low">Where the stat stood lowest since everything was last won back.</param>
    /// <param name="top">The top of the engine's curve, or a training dummy's level: that counts for the counted level as well.</param>
    internal static double WonBack(double amount, double level, double low, double cap, double top)
    {
        double counted = Counted(level, low), left = (top - counted) / top;
        return left <= 0 ? 0 : Math.Min(amount * left * left, Math.Max(cap - level, 0));
    }

    /// <summary>The level whose price is paid for the next one: 1 at the bottom of what was lost, and never more than the real one.</summary>
    internal static double Counted(double level, double low) => Math.Min(level, 1 + Math.Max(level - low, 0));

    /// <summary>How much of what can be won back stands, 0 to 1: 1 as long as nothing is lost, whatever the level is (answer 513: levels are earned again).</summary>
    internal static double Held(Falling stat, double value, double best, double bestAge, double age)
    {
        double bottom = best * Aged(stat, 1, bestAge, age), span = Cap(stat, best, bestAge, age) - bottom;
        return span <= 1e-6 * best || age <= Peak ? 1 : Math.Clamp((value - bottom) / span, 0, 1);
    }

    // ---- who left the player (answer 529) ----

    /// <summary>
    /// What becomes of a stat while its owner is not with the player: they keep themselves up as they did when they left. What was not won back then stays lost, and all that age takes
    /// after it is won back as far as it can be. So who stood at the cap goes on standing there, and who had given up goes down as anybody who does nothing.
    /// </summary>
    internal static double Carried(Falling stat, double value, double best, double bestAge, double from, double to)
    {
        if (to <= Peak) return value;

        double lost = Math.Max(Cap(stat, best, bestAge, from) - value, 0), whole = GivenUp(stat, best, bestAge, from);
        double share = whole > 0 ? Math.Min(lost / whole, 1) : 0, next = Cap(stat, best, bestAge, to) - share * GivenUp(stat, best, bestAge, to);
        return Math.Max(Math.Min(next, value), Aged(stat, value, from, to));
    }

    /// <summary>
    /// The levels below the cap at which somebody counts as one who has given up. Choice: all that could be won back at that age, but never less than what it is at 65, the end of
    /// middle age, for a stat that sinks only from then on at 75, and ten years after the best. Without that floor somebody of 36 who lost a tenth of a level would count as one who has given up for good.
    /// </summary>
    internal static double GivenUp(Falling stat, double best, double bestAge, double age)
    {
        double at = Math.Max(Math.Max(age, bestAge + 10), At(stat.Left, AgingData.MiddleAgeEnds) < 1 ? AgingData.MiddleAgeEnds : AgingData.MiddleAgeEnds + 10);
        return Cap(stat, best, bestAge, at) - best * Aged(stat, 1, bestAge, at);
    }

    /// <summary>What is left of a woman's chance to conceive at an age (design/aging.md 6).</summary>
    internal static double ChildBearing(double age)
    {
        (double Age, double Share)[] line = AgingData.ChildBearing;
        if (age <= line[0].Age) return line[0].Share;

        for (int i = 1; i < line.Length; i++)
            if (age < line[i].Age) return line[i - 1].Share + (line[i].Share - line[i - 1].Share) * (age - line[i - 1].Age) / (line[i].Age - line[i - 1].Age);
        return 0;
    }

    // ---- the body ----

    /// <summary>What is left of the volume of a part (a row of <see cref="BodyShare"/>) without training. A head stays as it is.</summary>
    internal static double Volume(bool female, int part, double age) => part switch
    {
        BodyShare.Arm or BodyShare.Leg => At(female ? AgingData.LimbWoman : AgingData.LimbMan, age),
        BodyShare.Chest or BodyShare.Stomach => At(female ? AgingData.TrunkWoman : AgingData.TrunkMan, age),
        _ => 1,
    };

    /// <summary>The muscle value a person of this stat counts as: the engine's own line, and no more than the muscle of the most muscular on record at that age. That holds the arms of
    /// an old smith, whose skill does not sink.</summary>
    internal static double Muscle(bool female, double age, double stat) => Math.Min((stat - Plain) / Span, At(female ? AgingData.MostWoman : AgingData.MostMan, age));

    /// <summary>
    /// What of the engine's muscle value is gone when strength has sunk from a best to what is left of it at the age of the body. The shapes of the old were drawn for a body whose
    /// limbs thin by them alone, so the look gives this much back (design/aging.md 11): what shows of the strength is then what somebody has won back beyond it, or lost sooner.
    /// </summary>
    /// <param name="smith">The higher of the two smithing skills, which the engine counts as muscle too and which age leaves alone.</param>
    internal static double MuscleTaken(double best, double left, double smith) => Math.Max(0, Math.Max(best, smith) - Math.Max(Math.Min(left, best), smith)) / Span;

    /// <summary>The part of its health a body part has: its volume with its muscle, never more than the whole.</summary>
    internal static double Health(BodyShare.Table table, int part, double age, double muscle) =>
        Math.Min(Volume(table.Female, part, age) * BodyShare.Gain(table, part, muscle), 1);

    // ---- the age of the body ----

    /// <summary>The mean of a number over the four stats of the body.</summary>
    internal static double OfTheBody(Func<Falling, double> number)
    {
        double sum = 0;
        int count = 0;
        foreach (Falling stat in Stats)
        {
            if (!stat.Fit) continue;

            sum += Math.Clamp(number(stat), 0, 1);
            count++;
        }

        return sum / count;
    }

    /// <summary>The most years training adds to a life (answer 510).</summary>
    internal const double MostAdded = 36;

    /// <summary>
    /// How much older the body gets between two ages (answers 510, 512 and 516). Of who does not train it is as old as the person. Of who holds all that can be held it falls
    /// behind, at first by almost all of a year and then by ever less. In between by the share. The level somebody holds does not matter (answer 513).
    /// </summary>
    internal static double BodyYears(double from, double to, double deathAge, double kept) =>
        to <= from ? 0 : (to - from) * (1 - kept) + kept * (Trained(to, deathAge) - Trained(from, deathAge));

    /// <summary>
    /// The same of the heart and the vessels, by which the blood thins and life ends. Here the level counts: the curve of who holds everything reaches the age of death at
    /// <see cref="Longest"/>, so the best get <see cref="MostAdded"/> years more and others their share of them. Apart from the body, or who holds little would go from the look
    /// and the health of 64 to those of 90 in the last week of its life.
    /// </summary>
    internal static double HeartYears(double from, double to, double deathAge, double kept, double near) =>
        to <= from ? 0 : (to - from) * (1 - kept) + kept * (Curve(to, deathAge, Longest(deathAge, near)) - Curve(from, deathAge, Longest(deathAge, near)));

    /// <summary>
    /// The age at which somebody dies who always held all that can be held at this level. Choice: the share of <see cref="MostAdded"/> is the cube of the level's, so that a best of 30
    /// ends within a year of the age of death and one of 60 at 97 (answers 524 and 525).
    /// </summary>
    internal static double Longest(double deathAge, double near) => deathAge + MostAdded * near * near * near;

    /// <summary>The age of the body of who always held all that can be held. The bend of the curve is that of the approved pictures (<c>runs/_lane-posing/elder/data.md</c>).</summary>
    internal static double Trained(double age, double deathAge) => Curve(age, deathAge, deathAge + MostAdded);

    private static double Curve(double age, double deathAge, double end) =>
        age <= Peak ? age : Peak + (deathAge - Peak) * Math.Pow((age - Peak) / (end - Peak), 1.3);

    /// <summary>
    /// The years somebody has left if everything goes on as now: until the blood has thinned all the way (<see cref="Thinned"/>), and never past the longest life. For the look of
    /// the last years, which asks for it past the age of death only.
    /// </summary>
    internal static double YearsLeft(double years, double heart, double thinned, double deathAge, double pace, double kept, double near)
    {
        double most = Math.Max(deathAge + MostAdded - years, 0);
        double need = Math.Max(AgingData.MiddleAgeEnds - heart, 0) + (1 - Math.Clamp(thinned, 0, 1)) * (deathAge - AgingData.MiddleAgeEnds) / pace;
        if (HeartYears(years, years + most, deathAge, kept, near) <= need) return most;

        (double low, double high) = (0, most);
        for (int i = 0; i < 30; i++)
        {
            double middle = (low + high) / 2;
            if (HeartYears(years, years + middle, deathAge, kept, near) < need) low = middle;
            else high = middle;
        }

        return high;
    }

    // ---- the blood ----

    /// <summary>
    /// How much faster than with whole limbs the blood thins (answers 500 and 511). What counts is the soleus, the calf's muscle that pumps the blood back up in walking: how many of
    /// one's own are used. How much it is comes from how much more often men died who had lost one leg or both, as years of the doubling of that risk; that holds what the smaller
    /// body spares the heart as well. An arm that is gone spares it something, by its volume (answer 500).
    /// </summary>
    internal static double Pace(double arm, int armsLost, int calvesUsed) => (1 - armsLost * arm) * CalfPace[2 - Math.Clamp(calvesUsed, 0, 2)];

    private static readonly double[] CalfPace = [.. AgingData.LegMortality.Select(static risk =>
        (DefaultDeathAge - AgingData.MiddleAgeEnds) / (DefaultDeathAge - AgingData.MiddleAgeEnds - AgingData.DoublingYears * Math.Log2(risk)))];

    /// <summary>How many of its own calves somebody walks on. An artificial leg has none, but lets the other one work; without one the game lets a person only crawl, on neither.</summary>
    internal static int CalvesUsed(int ownLegs, int legsWithoutUse) => legsWithoutUse > 0 ? 0 : ownLegs;

    internal const double DefaultDeathAge = 90;

    /// <summary>How far the thinning goes on between two ages of the heart, as a share of the way from the end of middle age to death.</summary>
    internal static double Thinned(double from, double to, double deathAge, double pace) =>
        Math.Max(0, Math.Max(to, AgingData.MiddleAgeEnds) - Math.Max(from, AgingData.MiddleAgeEnds)) * pace / (deathAge - AgingData.MiddleAgeEnds);

    /// <summary>
    /// What is left of the blood above the floor (<see cref="BodyShare.BloodFloor"/>): slow at first and then ever faster, as the risk of dying grows, doubling every
    /// <see cref="AgingData.DoublingYears"/>; nothing on the last day.
    /// </summary>
    internal static double Blood(double thinned)
    {
        double doublings = (DefaultDeathAge - AgingData.MiddleAgeEnds) / AgingData.DoublingYears;
        return 1 - (Math.Pow(2, Math.Clamp(thinned, 0, 1) * doublings) - 1) / (Math.Pow(2, doublings) - 1);
    }

    // ---- the end ----

    /// <summary>From this share of the most anybody can have at an age a stat names no cause of death.</summary>
    internal const double Hale = 0.6;

    /// <summary>
    /// The natural cause of a death of age (answer 504): the weakest of four stats against the most anybody can have at that age names it. A lost leg comes first, because blood that no
    /// calf pumps clots.
    /// </summary>
    internal static NaturalCause Cause(Func<StatsEnumerated, double> stats, double age, int legsLost)
    {
        if (legsLost > 0) return NaturalCause.BloodClot;

        (NaturalCause cause, double least, double strength) = (NaturalCause.Asleep, Hale, 0);
        foreach (Falling stat in Stats)
        {
            if (!stat.Fit) continue;

            double share = stats(stat.Stat) / Most(stat, age);
            if (stat.Stat == StatsEnumerated.Strength) strength = share;
            if (share >= least) continue;

            least = share;
            cause = stat.Stat switch
            {
                StatsEnumerated.Strength => NaturalCause.Frailty,
                StatsEnumerated.Toughness => NaturalCause.Pneumonia,
                StatsEnumerated.Dexterity => NaturalCause.Fall,
                // A heart that nobody trained: in a strong body it is the vessel that gives way.
                _ => strength >= Hale ? NaturalCause.Stroke : NaturalCause.HeartFailure,
            };
        }

        return cause;
    }
}
