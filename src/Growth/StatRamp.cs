using Meitou.Data.Gameplay.Bodies;
using Meitou.Simulation.Bodies;

namespace MeitouChildrenOfKenshi;

/// <summary>
/// The stat ramp, and with <see cref="LimbRamp"/> the two ramps of growth (design/growth.md 3.8): while a child grows, each group
/// of its stats and the health of its body parts are scaled from 1 towards the group's end value. Static and without a world: the
/// caller hands in the child's record, the character's stats and body parts, and the ends. What was really applied last is kept in
/// <c>Child.Stats</c>, so a step applies only the ratio of the new multiplier to that one.
/// </summary>
public static class StatRamp
{
    /// <summary>The group whose "stats" are the body parts.</summary>
    public const string Limbs = "limbs";

    private static readonly Dictionary<string, StatsEnumerated[]> Groups = new(StringComparer.Ordinal)
    {
        ["strength"] = [StatsEnumerated.Strength],
        ["athletics"] = [StatsEnumerated.Athletics],
        ["swimming"] = [StatsEnumerated.Swimming],
        ["dexterity"] = [StatsEnumerated.Dexterity],
        ["perception"] = [StatsEnumerated.Perception],
        ["toughness"] = [StatsEnumerated.Toughness],
        ["combat"] =
        [
            StatsEnumerated.MeleeAttack, StatsEnumerated.MeleeDefence, StatsEnumerated.Katanas, StatsEnumerated.Sabres,
            StatsEnumerated.Hackers, StatsEnumerated.Blunt, StatsEnumerated.HeavyWeapons, StatsEnumerated.MartialArts,
            StatsEnumerated.Turrets, StatsEnumerated.Crossbows, StatsEnumerated.Polearms,
        ],
    };

    /// <summary>The engine's stats of a group; null for <see cref="Limbs"/> and for a name that is no group.</summary>
    public static IReadOnlyList<StatsEnumerated>? StatsOf(string group) => Groups.GetValueOrDefault(group);

    /// <summary>Whether a race file's group name is one the ramps know.</summary>
    public static bool Known(string group) => group == Limbs || Groups.ContainsKey(group);

    /// <summary>The ends a child's ramp runs to: the race entry's own table, or the settings' when the entry has none. An empty
    /// table of the entry means no ramp.</summary>
    public static IReadOnlyDictionary<string, double> EndsOf(GrowthEntry entry, SettingsSnapshot settings) => entry.StatEnd ?? settings.StatEnd;

    /// <summary>
    /// One step of both ramps at progress <paramref name="t"/>, which the caller has put through the entry's stat curve.
    /// With <paramref name="finish"/> a group of <paramref name="revert"/> goes back to 1, and every group of the table is taken
    /// out of <c>Child.Stats</c> afterwards. True when a saved value of the child changed.
    /// </summary>
    /// <param name="stats">Null: the character has none, and the stat groups are skipped.</param>
    /// <param name="parts">Null: the character has no medical state, and the limbs are skipped.</param>
    /// <param name="robotic">Whether a part is robotic for the character's race (<c>HealthPart.IsRobotic</c>).</param>
    /// <param name="unknown">Told the name of a group that is neither <see cref="Limbs"/> nor a group of stats; it is ignored.</param>
    public static bool Ramp(Child child, IReadOnlyDictionary<string, double> ends, IReadOnlySet<string> revert, double t, bool finish,
        CharacterStats? stats, IReadOnlyList<HealthPart>? parts, Func<HealthPart, bool> robotic, Action<string>? unknown = null)
    {
        bool changed = false;
        foreach ((string group, double end) in ends)
        {
            if (!Known(group))
            {
                unknown?.Invoke(group);
                continue;
            }

            double next = GrowthMath.Lerp(1, end, t);
            if (finish && revert.Contains(group)) next = 1;
            changed |= Step(child, group, next, stats, parts, robotic);
        }

        if (finish)
        {
            // 3.7, step 3: "groups in StatRevert are multiplied back to 1; Stats is emptied." A group the table no longer names
            // (the race file changed while the child grew) still stands in the record: it goes back too when it is to revert,
            // and the record is emptied whole, so nothing of the ramp outlives the growth.
            foreach (string group in child.Stats.Keys.Where(g => !ends.ContainsKey(g) && revert.Contains(g)).Order(StringComparer.Ordinal).ToList())
                Step(child, group, 1, stats, parts, robotic);

            if (child.Stats.Count > 0)
            {
                child.Stats.Clear();
                changed = true;
            }
        }

        return changed;
    }

    /// <summary>
    /// Takes the ramps back: every group in <c>Child.Stats</c> goes to 1, whether or not its race entry is still there, and the
    /// table is emptied. The stats are divided by the last multiplier, so what was trained meanwhile is divided too, as in the
    /// original. With <paramref name="skipLimbs"/> (a mismatch) the body parts are left alone: the race change has made new ones.
    /// </summary>
    public static bool Undo(Child child, bool skipLimbs, CharacterStats? stats, IReadOnlyList<HealthPart>? parts, Func<HealthPart, bool> robotic)
    {
        if (child.Stats.Count == 0) return false;

        // Sorted: a dictionary has no fixed order, and the same child must be undone in the same way everywhere.
        foreach (string group in child.Stats.Keys.Order(StringComparer.Ordinal).ToList())
        {
            if (group == Limbs && skipLimbs) continue;

            Step(child, group, 1, stats, parts, robotic);
        }

        child.Stats.Clear();
        return true;
    }

    /// <summary>One group to the multiplier <paramref name="next"/>: applied as the ratio to what was applied last, and stored.</summary>
    private static bool Step(Child child, string group, double next, CharacterStats? stats, IReadOnlyList<HealthPart>? parts,
        Func<HealthPart, bool> robotic)
    {
        float last = child.Stats.GetValueOrDefault(group, 1f);

        // Choice: the multiplier is taken as the float that will be stored, for the test "equal" and for the ratio. Then a second
        // step at the same progress does nothing, and the product of all steps is exactly the last stored value.
        float stored = (float)next;
        if (!(last > 0) || !(stored > 0) || stored == last) return false;

        if (group == Limbs)
        {
            if (parts is null) return false;

            LimbRamp.Apply(parts, robotic, stored);
        }
        else
        {
            if (stats is null || StatsOf(group) is not { } list) return false;

            // No rounding and no limit; trained points are kept and scaled with the rest.
            double factor = (double)stored / last;
            foreach (StatsEnumerated stat in list) stats[stat] = (float)(stats.Stored(stat) * factor);
        }

        child.Stats[group] = stored;
        return true;
    }
}
