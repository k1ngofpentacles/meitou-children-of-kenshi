using Meitou.Data.Gameplay.Bodies;
using Meitou.Simulation.Bodies;

namespace MeitouChildrenOfKenshi;

/// <summary>One inherited stat: its position in <see cref="StatNames.All"/>, the bonus before any multiplier, and whose stat it is a
/// tenth of.
/// Choice: <see cref="FromMother"/> names the parent whose value was taken, not the one the split gave the stat to; design/childhood.md
/// 4.6 does not say which of the two the letter of <c>cok-statsplit</c> means when step 4 falls back to the other parent.</summary>
public readonly record struct InheritedStat(int Index, double Bonus, bool FromMother)
{
    public string Name => StatNames.All[Index];
}

/// <summary>
/// The stats a child inherits (design/childhood.md 4.6): the 33 stats are shuffled and shared out, half to each parent, and the
/// child gets a tenth of the owner's value on top of its own. Static and without a world, as <see cref="StatRamp"/> is: the caller
/// hands in the dice, the child's record and the character's stats.
/// </summary>
public static class StatSplit
{
    /// <summary>The original's <c>statInheritDivisor</c>. No setting reaches it (rule I19).</summary>
    private const double Divisor = 10;

    /// <summary>The draw that says who gets the odd stat, after the 32 of the shuffle.</summary>
    private const int OddStatDraw = StatNames.Count - 1;

    private static readonly string?[] GroupOf = MakeGroups();

    /// <summary>What a child of these two inherits, in the order of <see cref="StatNames.All"/>; a stat without a bonus is left out.</summary>
    /// <param name="father">Null: not known. A parent who is only a template of the starting child's page passes on no stats
    /// (V22), so the caller hands in null for one.</param>
    /// <param name="mother">As <paramref name="father"/>.</param>
    public static IReadOnlyList<InheritedStat> Bonus(ParentValues? father, ParentValues? mother, Dice dice, DrawKey key) =>
        Bonus(father, mother, n => dice.Next(key, DrawKind.StatShuffle, n));

    private static List<InheritedStat> Bonus(ParentValues? father, ParentValues? mother, Func<int, double> u)
    {
        (int[] order, int half) = Split(u);
        var ofMother = new bool[StatNames.Count];
        for (int i = 0; i < half; i++) ofMother[order[i]] = true;

        bool both = father is not null && mother is not null;
        var bonus = new List<InheritedStat>();
        for (int stat = 0; stat < StatNames.Count; stat++)
        {
            bool fromMother = ofMother[stat];
            double value = Value(fromMother ? mother : father, stat);
            if (!(value > 0) && both)                                       // 5: only with two known parents
            {
                fromMother = !fromMother;
                value = Value(fromMother ? mother : father, stat);
            }

            if (value > 0) bonus.Add(new InheritedStat(stat, value / Divisor, fromMother));
        }

        return bonus;
    }

    /// <summary>
    /// Puts the bonus on the child's stats and keeps it in <c>Child.StatBonus</c>. The bonus is multiplied by what the stat already
    /// has in it, the ramp of growth or the reduction of the hold, so that it comes out whole when that is taken back. True when a
    /// saved value of the child changed: the caller then raises the world's revision.
    /// </summary>
    public static bool Give(Child child, CharacterStats stats, IReadOnlyList<InheritedStat> bonus)
    {
        foreach (InheritedStat one in bonus)
        {
            StatsEnumerated stat = StatNames.Engine[one.Index];

            // The stored value: what a modifier adds for a time must not be baked in.
            stats[stat] = (float)(stats.Stored(stat) + one.Bonus * Applied(child, one.Index));
            child.StatBonus[one.Name] = (float)one.Bonus;
        }

        return bonus.Count > 0;
    }

    /// <summary>The multiplier that is in this stat of the child now.</summary>
    private static double Applied(Child child, int stat)
    {
        if (child.Phase == Phase.Held && StatNames.IsReduced(StatNames.All[stat])) return child.HoldStatMult ?? 1;

        return GroupOf[stat] is { } group ? child.Stats.GetValueOrDefault(group, 1f) : 1;
    }

    /// <summary>A parent's value; NaN, which is above nothing, for a parent or a stat that is not known.</summary>
    private static double Value(ParentValues? parent, int stat) => parent?.Stats[stat] ?? double.NaN;

    /// <summary>The 33 positions as shuffled, and how many of them, from the front, are the mother's (steps 2 and 3).</summary>
    private static (int[] Order, int Half) Split(Func<int, double> u)
    {
        int[] order = [.. Enumerable.Range(0, StatNames.Count)];
        for (int i = StatNames.Count; i >= 2; i--)
        {
            int j = Dice.Whole(u(StatNames.Count - i), i);
            (order[i - 1], order[j - 1]) = (order[j - 1], order[i - 1]);
        }

        return (order, u(OddStatDraw) < 0.5 ? 17 : 16);
    }

    /// <summary>The growth group of each stat; null for the stats no group ramps.</summary>
    private static string?[] MakeGroups()
    {
        var groups = new string?[StatNames.Count];
        foreach (string group in StatNames.Groups)
        {
            foreach (StatsEnumerated stat in StatRamp.StatsOf(group) ?? [])
            {
                for (int i = 0; i < groups.Length; i++)
                {
                    if (StatNames.Engine[i] == stat) groups[i] = group;
                }
            }
        }

        return groups;
    }

    // ---- the self-check (design/tests.md 4.2, check "split") ---------------------------------------------------------------------

    /// <summary>The two splits calculated by hand (design/childhood.md 6.3): the mother's stats, in the order of the shuffle, when
    /// every draw is 0 and when every draw is a half.</summary>
    private static readonly (double Draw, string[] Mother)[] ByHand =
    [
        (0,
        [
            "_dexterity", "_toughness", "_athletics", "perception", "__meleeAttack", "_meleeDefence", "dodging", "unarmed", "katanas",
            "sabres", "hackers", "heavyWeapons", "blunt", "polearms", "bows", "turrets", "friendlyFire",
        ]),
        (0.5,
        [
            "_strength", "friendlyFire", "_dexterity", "cooking", "_toughness", "assassin", "_athletics", "armourSmith", "perception",
            "thieving", "__meleeAttack", "labouring", "_meleeDefence", "engineer", "dodging", "robotics",
        ]),
    ];

    /// <summary>Empty: correct.</summary>
    public static IReadOnlyList<string> Check()
    {
        var bad = new List<string>();
        foreach ((double draw, string[] expected) in ByHand)
        {
            (int[] order, int half) = Split(_ => draw);
            string got = string.Join(' ', order.Take(half).Select(i => StatNames.All[i]));
            if (got != string.Join(' ', expected)) bad.Add(FormattableString.Invariant($"all draws {draw}: the mother's are {got}"));
        }

        return bad;
    }
}
