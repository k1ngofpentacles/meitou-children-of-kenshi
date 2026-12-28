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
    /// drawing is read from its look record (<see cref="StrangerMarks"/>); else it is rolled here. A child of a Kenshi save is what the import will make
    /// of it at the meeting: at the age of its keys, held or growing, on its way to the adult they name (design/npc.md 4.3).
    /// </summary>
    internal Child? Stranger(CharacterId id)
    {
        if (Engine is not { } engine || engine.Body(id) is not { Dead: false, Humanoid: true, Player: false, InCreation: false } body) return null;
        if (body.Lasting is long lasting && (world.Children.ContainsKey(lasting) || world.Genes.ContainsKey(lasting))) return null;

        // An infant whose record is lost and not made anew yet: a look would be drawn over the bundle.
        if (Bundle.IsOn(engine.LookRecord(id))) return null;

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
        double? estimate = Estimate(entry.Growth, rule, body.Female);

        // Not a lasting id, which are hashes: one of them would have to be this very number.
        long key = -1 - (((long)id.Generation << 32) | (uint)id.Slot);

        // Nobody's in creation: a body file can carry another person's keys (design/state.md 5.1).
        Child? kenshi = world.Importer.Shown(id, body, key);
        Child child = kenshi ?? new Child(key) { TemplateId = body.TemplateId, Female = body.Female, RaceKey = entry.ChildRaceId, Phase = Phase.Growing };
        foreach ((string name, float value) in rule) child.Rule[name] = value;
        double days = EffectiveDays(child);
        child.DaysInForce = days;

        // Choice: while the setting "Children you have met grow up" is off, the age is that of the day it was switched off, or such a child would be older at
        // each load. 4.8 has "Off: they stay as they are" and speaks of met children alone; like them it has its right age when it joins.
        double day = world.PausedDay ?? DayFor(child);
        double? held = null, grown = null;

        // Choice: one whose time is up by its keys is drawn at 18 and not passed over like one whose body is found grown: it comes of age in its first
        // turn after the meeting, and until then has the size it will have. 4.3 does not name the case.
        if (child.Phase == Phase.Held) held = world.Hold.Progress(child, day);
        else if (child is { Phase: Phase.Growing, GrowthBornDay: double born }) grown = GrowthMath.Progress(day, born, days);
        else
        {
            // No keys, or keys that give no day of birth: one that was released and not tagged yet, or marked grown while it is still a child. The import
            // goes by the body of these too (design/state.md 5.3).
            if (estimate is not double t0 || t0 >= GrownAt) return null;

            (child.Phase, child.GrowthBornDay, grown) = (Phase.Growing, GrowthMath.BornDay(DayFor(child), t0, days), t0);
        }

        if (kenshi is not null) StrangerMarks.GiveOpen(body.Look, child);
        if (!(kenshi is null ? StrangerMarks.Give(body.Look, child) : StrangerMarks.GiveSkin(body.Look, child)))
        {
            if (engine.HasBodyFile(body.TemplateId)) FaceCurves.GiveBodyFileState(dice ?? world.Dice, key, body.Female, child);
            else
                FaceCurves.RollFounder(dice ?? world.Dice, key, record?.Floats ?? body.Look ?? child.Rule,
                    record is not null && record.Vector3S.TryGetValue("Skin Tone", out var tone) ? tone : null, child);
        }

        // Choice: what the keys of a held or a released child leave open is rolled here, with the dice of its first drawing, stays in its look, and the import takes it
        // from there. design/state.md 5.7, line 1 rolls it at the import, by the lasting id, which such a child need not have yet, and the hour its hold began.
        RollTargets(child, entry.Growth, seed: null, dice);
        if (dice is not null) ChildLook.TakeBase(child, entry, record!);
        ModelAge.Enter(child, world.Races, world.Hold.Length(child), days, estimate);
        ModelAge.Advance(child, world.Hold.Length(child), days, held, grown, ModelAge.HoldByCommand(child, world.Races));
        return child;
    }
}
