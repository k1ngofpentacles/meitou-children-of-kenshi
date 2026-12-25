using System.Collections.Concurrent;
using Meitou.Data.Fcs;
using Meitou.Simulation;

namespace MeitouChildrenOfKenshi;

public sealed partial class Growth
{
    // The children the character screen shows in creation, in memory only. Written by the thread that draws the screen.
    private readonly ConcurrentDictionary<CharacterId, Child> _previewed = [];

    /// <summary>
    /// A child of the world as it would be tagged now, for its drawing alone (answer 217): it is in no list, has no lasting id, is not
    /// saved and does not grow. Null for everybody who would not be tagged as a growing child on joining. What was rolled at its first
    /// drawing is read from its look record (<see cref="StrangerMarks"/>); else it is rolled here.
    /// </summary>
    internal Child? Stranger(CharacterId id)
    {
        if (Engine is not { } engine || engine.Body(id) is not { Dead: false, Humanoid: true, Player: false, InCreation: false } body) return null;
        if (body.Lasting is long lasting && (world.Children.ContainsKey(lasting) || world.Genes.ContainsKey(lasting))) return null;

        world.Dice.Unlisted = true;
        try
        {
            return AsTagged(engine, id, body, engine.LookRecord(id), null);
        }
        finally
        {
            world.Dice.Unlisted = false;
        }
    }

    /// <summary>
    /// The child a draft of the creation screen would be (answer 223), for its drawing alone; null when it would not grow. Rolled with dice of
    /// its own, because the world's belong to the serial step, and always the same for one character, race and sex: the figure must not change
    /// when a slider is moved. <paramref name="keep"/>: it is what the player sees, so the tagging takes over what was rolled for it.
    /// </summary>
    internal Child? Previewed(CharacterId id, string templateId, string raceId, FcsRecord draft, bool keep)
    {
        if (Engine is not { } engine) return null;

        bool female = draft.Bools.TryGetValue("sex female", out bool f) && f;
        var body = new GrowthBody(id, null, "", false, true, true, true, raceId, templateId, female, draft.Floats, null, null, null, static _ => false);
        Child? child = AsTagged(engine, id, body, draft, world.PreviewDice);
        if (!keep) return child;

        if (child is null) _previewed.TryRemove(id, out _);
        else _previewed[id] = child;
        return child;
    }

    /// <summary>At the tagging: the adult targets and the skin the creation screen showed for this child, if it was confirmed in that race and sex.</summary>
    private void TakePreviewed(CharacterId id, Child child)
    {
        if (!_previewed.TryRemove(id, out Child? shown) || shown.RaceKey != child.RaceKey || shown.Female != child.Female) return;

        foreach ((string name, float value) in shown.Target) child.Target[name] = value;
        (child.Freckles, child.Pattern, child.BeardShift) = (shown.Freckles, shown.Pattern, shown.BeardShift);
        world.Log($"growth: {shown.Target.Count} adult targets as the character screen showed them");
    }

    /// <param name="dice">Null: the world's.</param>
    private Child? AsTagged(IGrowthWorld engine, CharacterId id, in GrowthBody body, FcsRecord? record, Dice? dice)
    {
        if (world.Races.ByChildRace(body.RaceId) is not { } entry || OverrideOf(body.TemplateId) is { Full: true }) return null;

        Dictionary<string, float> rule = Merged(null, body);
        if (Estimate(entry.Growth, rule, body.Female) is not double t0 || t0 >= GrownAt) return null;

        // Not a lasting id, which are hashes: one of them would have to be this very number.
        long key = -1 - (((long)id.Generation << 32) | (uint)id.Slot);
        var child = new Child(key) { TemplateId = body.TemplateId, Female = body.Female, RaceKey = entry.ChildRaceId, Phase = Phase.Growing };
        foreach ((string name, float value) in rule) child.Rule[name] = value;
        double days = EffectiveDays(child);
        child.GrowthBornDay = GrowthMath.BornDay(DayFor(child), t0, days);
        child.DaysInForce = days;
        if (!StrangerMarks.Give(body.Look, child))
        {
            if (engine.HasBodyFile(body.TemplateId)) FaceCurves.GiveBodyFileState(dice ?? world.Dice, key, body.Female, child);
            else
                FaceCurves.RollFounder(dice ?? world.Dice, key, record?.Floats ?? body.Look ?? child.Rule,
                    record is not null && record.Vector3S.TryGetValue("Skin Tone", out var tone) ? tone : null, child);
        }

        RollTargets(child, entry.Growth, seed: null, dice);
        if (dice is not null) ChildLook.TakeBase(child, entry, record!);
        ModelAge.Enter(child, world.Races, world.Hold.Length(child), days, t0);
        ModelAge.Advance(child, world.Hold.Length(child), days, null, t0, false);
        return child;
    }
}
