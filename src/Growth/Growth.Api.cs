using Meitou.Simulation;
using Meitou.Simulation.Bodies;

namespace MeitouChildrenOfKenshi;

/// <summary>
/// Unit 7 of growth (design/growth.md 3.9): what the other modules call. All are for the serial step. <c>Waiting</c>,
/// <c>JustJoined</c> and <c>OverrideOf</c> stand with the tagging, <c>FinishNow</c> with the race change.
/// </summary>
public sealed partial class Growth
{
    /// <summary>The entry for the child's race key is not there now. Lets a caller tell "waiting" from "finished"; "finished" is
    /// <see cref="Phase.Grown"/> or the event <c>Matured</c>.</summary>
    public bool RaceMissing(Child child) => world.Races.ByChildRace(child.RaceKey) is null;

    /// <summary>The share of growth that has passed at this moment, while the child grows, has a birth day and its race has an
    /// entry; otherwise null. It moves continuously, not once a day.</summary>
    public double? Progress(Child child) =>
        Steps(child) && !RaceMissing(child) ? GrowthMath.Progress(DayFor(child), child.GrowthBornDay!.Value, child.DaysInForce) : null;

    /// <summary>The days of growth that are left, and its whole length; null in the cases in which <see cref="Progress"/> is.</summary>
    public (double Left, double Total)? DaysLeft(Child child) =>
        Steps(child) && !RaceMissing(child)
            ? (Math.Max(0, child.DaysInForce - (DayFor(child) - child.GrowthBornDay!.Value)), child.DaysInForce)
            : null;

    /// <summary>
    /// The target rolls with a key (3.4): for a child just born, whose goals and roll arguments its birth has filled and whose key
    /// carries the pregnancy's number; for a held child just imported, in the first serial step; and for a growing child that
    /// <c>cok-hold</c> holds. Called once; for a birth and for <c>cok-hold</c>, before the hold begins. Nothing without a race entry.
    /// </summary>
    public void PlanTargets(Child child, DrawKey key)
    {
        if (world.Races.ByChildRace(child.RaceKey) is not { } entry) return;

        RollTargets(child, entry.Growth, key.Seed);
        // A changed target is a reason for a look (design/look.md 3.1 point 3).
        world.Looks.Request(child.Lasting, LookReason.Changed);
    }

    /// <summary>
    /// The end of the hold. Without a <paramref name="t0"/> the child's place in growth is estimated from its own rule values,
    /// nothing being copied from the look record, and an override "full" keeps it a child. With one (from <c>cok-tag</c> with a
    /// number) that number is the starting point and the override is not asked. It tags in the same step: targets are kept, missing
    /// ones are rolled. Without an estimate the child stays growing without a birth day, and the sweep tries again.
    /// </summary>
    /// <param name="meeting">At the first meeting of a child of the world: one found grown does not change its race here (npc.md 4.3 step 7).</param>
    public void Begin(Child child, double? t0, bool meeting = false)
    {
        (child.Phase, child.GrowthBornDay) = (Phase.Growing, null);
        world.Touch();
        if (Engine is not { } engine || engine.Find(child.Lasting) is not { IsNone: false } id || engine.Body(id) is not { } body
            || world.Races.ByChildRace(body.RaceId) is not { } entry)
            return;

        if (t0 is null)
        {
            if (OverrideOf(child.TemplateId.Length > 0 ? child.TemplateId : body.TemplateId) is { Full: true })
            {
                MarkFull(child, body);
                return;
            }

            t0 = Estimate(entry.Growth, child.Rule, body.Female);
            if (t0 is null) return;
        }

        if (t0 >= GrownAt)
        {
            (child.RaceKey, child.Female) = (body.RaceId, body.Female);
            if (meeting) GrownAtMeeting(child, body, entry);
            else GrownAtFirstSight(engine, child, body, entry);
            return;
        }

        Tag(engine, child, body, entry, t0.Value);
    }

    /// <summary>
    /// Growth is taken back, before a hold of a growing child and by <c>cok-untag</c>: both ramps are undone, the body parts
    /// included, and the start values and the child's clock are cleared. Rule values and targets stay. It needs the character in
    /// the world: the ramps stand in its stats and body parts.
    /// </summary>
    public void Stop(Child child)
    {
        if (Engine is not { } engine || engine.Find(child.Lasting) is not { IsNone: false } id || engine.Body(id) is not { } body)
            throw new InvalidOperationException("the character is not in the world");

        StatRamp.Undo(child, skipLimbs: false, body.Stats, body.Parts, body.Robotic);
        child.Start.Clear();
        (child.GrowthBornDay, child.LastGrowthDay, child.GrowthDaysOverride) = (null, null, null);
        _nextDue.Remove(child.Lasting);
        world.Touch();
    }

    /// <summary>
    /// A child gets inherited goals after it was rolled (a family link, answer 118). It keeps its place in its range (V73 d): for
    /// each applying slider with a goal the old roll is worked back out of the saved target and put round the goal; where that
    /// cannot be done the slider takes the recovered roll of its group, and else it is rolled anew. Sliders without a goal keep
    /// target and start. The clock is not touched.
    /// </summary>
    public void SetGoals(Child child, IReadOnlyDictionary<string, float> goals)
    {
        foreach ((string name, float goal) in goals) child.Goal[name] = goal;
        world.Touch();
        if (world.Races.ByChildRace(child.RaceKey) is not { } entry) return;

        GrowthEntry growth = entry.Growth;

        // The old rolls, from the targets as they were saved, before any is changed.
        var recovered = new Dictionary<GrowthSlider, double>();
        foreach (GrowthSlider slider in growth.Sliders)
        {
            if (GrowthMath.Applies(slider, child.Female) && OldRoll(child, growth, slider) is double roll) recovered[slider] = roll;
        }

        long? index = null;
        Dictionary<string, double>? rolled = null;
        double? t = Progress(child);
        foreach (GrowthSlider slider in growth.Sliders)
        {
            if (!GrowthMath.Applies(slider, child.Female) || !goals.TryGetValue(slider.Name, out float goal)) continue;

            double range = slider.RandomRange ?? growth.RandomRange ?? 0;
            if (!(range > 0))
            {
                // No spread: the goal is the target, no number is drawn, and it does not count as rolled anew.
                child.Target[slider.Name] = goal;
            }
            else
            {
                double? roll = recovered.TryGetValue(slider, out double own) ? own : null;

                // 2: the recovered roll of the first member of its group, in the race's list order, with or without a goal.
                if (roll is null && slider.Group is not null)
                {
                    foreach (GrowthSlider member in growth.Sliders)
                    {
                        if (member.Group != slider.Group || !recovered.TryGetValue(member, out double shared)) continue;

                        roll = shared;
                        break;
                    }
                }

                // 3: rolled anew, with an index that all sliders rolled anew at this link share.
                if (roll is null)
                {
                    index ??= Math.Max((long)Math.Floor(world.Clock.Hour), child.RollIndex + 1);
                    string rollKey = slider.Group ?? $"slider:{slider.Name}:{SexText(slider.Sex)}";
                    rolled ??= new Dictionary<string, double>(StringComparer.Ordinal);
                    if (!rolled.TryGetValue(rollKey, out double fresh))
                    {
                        var key = new DrawKey(null, child.Lasting, index.Value);
                        int h = Dice.NameHash(rollKey);
                        double first = world.Dice.Next(key, DrawKind.TargetRoll, 2 * h);
                        double second = world.Dice.Next(key, DrawKind.TargetRoll, 2 * h + 1);
                        rolled[rollKey] = fresh = GrowthMath.Roll(first, second);
                    }

                    roll = fresh;
                }

                child.Target[slider.Name] = (float)GrowthMath.Target(goal, range, hasGoal: true, roll.Value);
            }

            // 5: the start anew at the present t, so that the rule value does not jump. A held child gets none: Begin computes it
            // at the release.
            if (t is double now && child.Rule.TryGetValue(slider.Name, out float rule))
                child.Start[slider.Name] = (float)GrowthMath.StartFor(rule, child.Target[slider.Name], GrowthMath.Curve(slider.Curve, now));
        }

        if (index is long used) (child.RollKind, child.RollEntity, child.RollIndex) = (DrawKind.TargetRoll, child.Lasting, used);
        world.Touch();

        // "A changed Target or Goal, also by a family link, which writes no look itself" (design/look.md 3.1 point 3): the queue
        // draws the child from its new anchors. Not with the race entry missing, where nothing is requested.
        world.Looks.Request(child.Lasting, LookReason.Changed);
    }

    /// <summary>The roll a saved target was made with, when the child had no goal: the target's distance from the race's value in
    /// units of the spread. Null where it cannot be worked out: no target, a centre or a range of 0, or a result outside -1.05 to
    /// 1.05, which means that the race's numbers changed since the roll.</summary>
    private static double? OldRoll(Child child, GrowthEntry growth, GrowthSlider slider)
    {
        if (!child.Target.TryGetValue(slider.Name, out float target)) return null;

        double range = slider.RandomRange ?? growth.RandomRange ?? 0;
        if (slider.To == 0 || !(range > 0)) return null;

        double roll = (target - slider.To) / (Math.Abs(slider.To) * range);
        return roll is >= -1.05 and <= 1.05 ? roll : null;
    }

    /// <summary>A test length of growth for one child; null ends it. Its share of growth stays: the birth day is moved to the new
    /// length, and the child is due at once.</summary>
    public void SetDaysOverride(Child child, double? days)
    {
        double? t = child.GrowthBornDay is double born && child.DaysInForce > 0 ? GrowthMath.Progress(DayFor(child), born, child.DaysInForce) : null;
        child.GrowthDaysOverride = days;
        if (t is double share)
        {
            double length = EffectiveDays(child);
            (child.GrowthBornDay, child.DaysInForce, child.LastGrowthDay) = (GrowthMath.BornDay(DayFor(child), share, length), length, null);
            if (Steps(child)) DueAt(child, double.NegativeInfinity);
        }

        world.Touch();
    }

    /// <summary>
    /// The last act of an import, for every imported child, with a stat record or without (section 10, row "State (import)"): what
    /// the originals' keys do not hold is filled from the character, the length in force is set, and the body parts get the
    /// maximum their multiplier stands for, their flesh untouched: in a Kenshi save the flesh is stored already scaled and the
    /// maximum is not. A child that is held or growing is noted for the founder's skin roll, which <see cref="Tag"/> will not make
    /// for it. Not built here: the mark <c>GrownBy</c> of a child that arrives grown, which waits for its check (section 9, point 12).
    /// </summary>
    public void Adopt(Child child)
    {
        if (Engine is { } engine && engine.Find(child.Lasting) is { IsNone: false } id && engine.Body(id) is { } body)
        {
            if (child.TemplateId.Length == 0) child.TemplateId = body.TemplateId;
            child.Female = body.Female;
            foreach ((string name, float value) in Merged(child, body)) child.Rule.TryAdd(name, value);

            if (child.Stats.TryGetValue(StatRamp.Limbs, out float limbs) && limbs > 0 && body.Parts is { } parts)
            {
                foreach (HealthPart part in parts)
                {
                    if (part.Limb == LimbState.Stump || body.Robotic(part) || part.ScriptBaseHp is not null || !(part.BaseHp > 0)) continue;

                    part.ScriptBaseHp = limbs == 1 ? null : part.BaseHp * limbs;
                }
            }
        }

        // While the race entry is missing EffectiveDays gives the length in force, which an import has not set: a length of 0
        // would be divided by.
        double days = EffectiveDays(child);
        child.DaysInForce = days > 0 ? days : world.Settings.GrowthDays;
        if (Steps(child)) DueAt(child, DueFrom(child));
        NoteSkin(child);
        world.Touch();
    }
}
