using Meitou.Simulation;

namespace MeitouChildrenOfKenshi;

public sealed partial class Growth
{
    /// <summary>
    /// A child of the world as it would be tagged now, for its drawing alone (answer 217): it is in no list, has no lasting id, is not
    /// saved and does not grow. Null for everybody who would not be tagged as a growing child on joining. What was rolled at its first
    /// drawing is read from its look record (<see cref="StrangerMarks"/>); else it is rolled here.
    /// </summary>
    internal Child? Stranger(CharacterId id)
    {
        if (Engine is not { } engine || engine.Body(id) is not { Dead: false, Humanoid: true, Player: false, InCreation: false } body) return null;
        if (body.Lasting is long lasting && (world.Children.ContainsKey(lasting) || world.Genes.ContainsKey(lasting))) return null;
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
        world.Dice.Unlisted = true;
        try
        {
            Roll(engine, id, key, child, body, entry);
        }
        finally
        {
            world.Dice.Unlisted = false;
        }

        ModelAge.Enter(child, world.Races, world.Hold.Length(child), days, t0);
        ModelAge.Advance(child, world.Hold.Length(child), days, null, t0, false);
        return child;
    }

    private void Roll(IGrowthWorld engine, CharacterId id, long key, Child child, in GrowthBody body, RaceEntry entry)
    {
        if (!StrangerMarks.Give(body.Look, child))
        {
            Meitou.Data.Fcs.FcsRecord? record = engine.LookRecord(id);
            if (engine.HasBodyFile(body.TemplateId)) FaceCurves.GiveBodyFileState(world.Dice, key, body.Female, child);
            else
                FaceCurves.RollFounder(world.Dice, key, record?.Floats ?? body.Look ?? child.Rule,
                    record is not null && record.Vector3S.TryGetValue("Skin Tone", out var tone) ? tone : null, child);
        }

        RollTargets(child, entry.Growth, seed: null);
    }
}
