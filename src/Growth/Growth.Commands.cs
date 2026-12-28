using Meitou.Simulation;

namespace MeitouChildrenOfKenshi;

/// <summary>
/// The rule halves of growth's commands (design/growth.md 8): what <c>cok-tag</c>, <c>cok-untag</c>, <c>cok-swap</c> and
/// <c>cok-race</c> do to a child, without the console. Each returns the reason it could not act, or null. They are carried out in
/// step 4, where a lasting id may be given.
/// </summary>
public sealed partial class Growth
{
    public const string JoinedError = "joined less than 10 ticks ago";

    // cok-race: the commands whose answer waits for the engine's race change, one tick after the order.
    private readonly List<(CommandCall Call, CharacterId Id, string Race, long Tick)> _raceAsked = [];

    /// <summary>How many of the ten ticks after a join are still to pass for this character; 0 when none.</summary>
    public long JoinTicksLeft(CharacterId id) =>
        Engine is { } engine && _joined.TryGetValue(id, out long tick) ? Math.Max(0, JoinTicks - (engine.Tick - tick)) : 0;

    /// <summary>
    /// <c>cok-tag</c>: tags now. Without a number it estimates and asks for the override, so a "full" child becomes grown by its
    /// mark; with one it tags at that share and does not ask. It clears <c>GrowthOff</c>, works on a grown child still in a child
    /// race, and on a held child it ends the hold through the hold's own release. A child that is already growing is refused.
    /// </summary>
    public string? CommandTag(CharacterId id, double? t0)
    {
        if (Engine is not { } engine || engine.Body(id) is not { } body) return "not in the world";
        if (JustJoined(id)) return JoinedError;

        // Choice: the texts of these two; rows R1 and R2 hold for a command too.
        if (body.Dead || !body.Humanoid) return "not a living humanoid";
        if (!body.Player) return "not the player's";

        long lasting = engine.Lasting(id);
        world.Children.TryGetValue(lasting, out Child? child);
        if (child is { Phase: Phase.Growing, GrowthBornDay: not null } && !child.Has(ChildFlags.GrowthOff)) return "already growing; use cok-untag first";

        // Choice: refused while the engine's race change of this child is ordered and not finished; the tagging would drop the try.
        if (SwapUnderWay(lasting)) return "its race change is under way";

        // Choice: the race entry is asked before a hold is ended. Asked after it, a held child whose race has no entry lost its
        // hold, was tagged by nothing and the command answered no error.
        if (world.Races.ByChildRace(body.RaceId) is not { } entry) return $"no race entry for {body.RaceId}";
        if (child is { Phase: Phase.Held }) return world.Hold.Release(child, world.Clock.Day, "command", t0) ? null : JoinedError;

        string template = child is { TemplateId.Length: > 0 } ? child.TemplateId : body.TemplateId;
        if (t0 is null && OverrideOf(template) is { Full: true })
        {
            child ??= Make(lasting, body);
            child.Set(ChildFlags.GrowthOff, false);
            _tries.Remove(lasting);
            MarkFull(child, body);
            return null;
        }

        // The look's numbers that the child does not hold yet, as row R7 copies them.
        Dictionary<string, float> rule = Merged(child, body);
        if ((t0 ?? Estimate(entry.Growth, rule, body.Female)) is not double start) return $"no slider of race {body.RaceId} could be read";

        child ??= MakeSeen(id, lasting, body);
        foreach ((string name, float value) in rule) child.Rule.TryAdd(name, value);

        // Choice: the mark of a failed race change and a try of this session go with the new tagging; section 8 says only that
        // the command works on a grown child still in a child race.
        bool stopped = child.Has(ChildFlags.GrowthOff);
        child.Set(ChildFlags.GrowthOff | ChildFlags.SwapFailed, false);
        _tries.Remove(lasting);
        if (start >= GrownAt)
        {
            (child.RaceKey, child.Female) = (body.RaceId, body.Female);
            GrownAtFirstSight(engine, child, body, entry);
            return null;
        }

        // Drawn as a child of the world, it grows on towards the adult of that drawing, as with row R9 (V217). After cok-untag it is rolled for anew.
        if (!stopped) StrangerMarks.GiveOpen(body.Look, child);
        Tag(engine, child, body, entry, start);
        return null;
    }

    /// <summary>
    /// <c>cok-untag</c>: only for a growing child that is not stopped already. Both ramps are taken back, the targets and the roll
    /// are cleared so that <c>cok-tag</c> rolls anew, and the child is kept out of growth until then. The <see cref="Child"/>, its
    /// rule values and its goals stay.
    /// </summary>
    public string? CommandUntag(CharacterId id)
    {
        if (Engine is not { } engine || engine.Body(id) is not { } body) return "not in the world";
        if (body.Dead || body.Lasting is not long lasting || !world.Children.TryGetValue(lasting, out Child? child)
            || child.Phase != Phase.Growing || child.Has(ChildFlags.GrowthOff))
            return "not growing";

        // The child leaves the model: its sliders go back to their rule values, with no factor and no layer (design/look.md 3.1).
        // Before the targets are cleared: a look that is not in memory (after a load) is computed once more to know its sliders.
        world.Looks.ApplyNow(lasting, LookReason.Left);

        Stop(child);
        child.Target.Clear();
        child.RollKind = null;
        child.Set(ChildFlags.GrowthOff, true);
        world.Touch();
        return null;
    }

    /// <summary>
    /// <c>cok-swap</c>: the forced race change finishes the growth (Q2). A held or growing child, and a grown one that a mark keeps a
    /// child, becomes the adult it was growing into, through "finish now"; a grown child without such a mark only gets the race
    /// change, and its finished body is never replaced. <c>swapOnMaturity = false</c> and the override "full" do not stop it.
    /// </summary>
    public string? CommandSwap(CharacterId id)
    {
        if (Engine is not { } engine || engine.Body(id) is not { } body) return "not in the world";
        if (world.Races.ByChildRace(body.RaceId) is not { Growth.AdultRaceName.Length: > 0 } entry) return $"no adult race for {body.RaceId}";
        if (JustJoined(id)) return JoinedError;
        if (body.Dead || !body.Humanoid) return "not a living humanoid";
        if (!body.Player) return "not the player's";

        long lasting = engine.Lasting(id);
        if (!world.Children.TryGetValue(lasting, out Child? child))
        {
            if (world.Genes.TryGetValue(lasting, out Genes? genes))
            {
                // A grown person turned back into a child race, not met by the sweep yet: as row R4b, so its finished body is
                // never rolled over and it only gets the race change.
                child = FromGenes(genes, body);
            }
            else
            {
                // Choice: a character of a child race that growth has not met yet is taken up here, as rows R7 and R9 would, and
                // then finished; section 8 names only children that exist.
                child = MakeSeen(id, lasting, body);
                foreach ((string name, float value) in Merged(child, body)) child.Rule.TryAdd(name, value);
            }
        }

        if (child.RaceKey != body.RaceId) return $"race mismatch: it grows as {child.RaceKey} and is {body.RaceId}";

        if (child is { Phase: Phase.Grown, GrownBy: GrownBy.None })
        {
            if (SwapUnderWay(lasting)) return null;

            child.Set(ChildFlags.SwapFailed, false);
            world.Touch();
            BeginSwap(engine, child, body, entry);
            return null;
        }

        // The reduction of a held child is taken out first, so the adult has whole stats.
        if (child.Phase == Phase.Held) world.Hold.SetStatMult(child, null);
        FinishNow(child, byCommand: true);
        return null;
    }

    /// <summary><c>cok-race</c>: orders the engine's own race change for the next tick, to test the mismatch. The answer line is
    /// written in the step after, when the engine has changed the race.</summary>
    public string? CommandRace(CommandCall call, CharacterId id, string raceId)
    {
        if (Engine is not { } engine || engine.Body(id) is null) return "not in the world";
        if (!engine.IsRace(raceId)) return $"no race '{raceId}'";

        engine.OrderRace(id, raceId);
        _raceAsked.Add((call, id, raceId, engine.Tick));
        return null;
    }

    /// <summary>The part <c>targets</c> of <c>cok-odds</c>: the adult target of one slider, rolled by the rule itself for a child that has
    /// no goal from its parents and is in no table.
    /// Choice: a race that has the slider twice, once for each sex, is asked for the first of the two; the words name no sex.</summary>
    internal Func<long, OddsDraw> OddsOfTarget(string race, string slider, Dice dice)
    {
        if ((world.Races.ByKey(race) ?? world.Races.ByChildRace(race))?.Growth is not { } growth) throw new CommandError($"no race '{race}' (cok-races)");
        if (growth.Sliders.FirstOrDefault(s => s.Name == slider) is not { } asked)
            throw new CommandError($"'{race}' has no slider '{slider}' (sliders: {string.Join(", ", growth.Sliders.Select(static s => s.Name).Distinct())})");

        GrowthEntry alone = growth with { Sliders = [asked] };
        return entity =>
        {
            var child = new Child(entity) { Female = asked.Sex == SliderSex.Female, RollKind = DrawKind.TargetRoll, RollEntity = entity, RollIndex = 0 };
            RollTargets(child, alone, seed: null, dice);
            return new OddsDraw(child.Target[slider]);
        };
    }

    private void TellRaces(IGrowthWorld engine)
    {
        // In the order the commands were given, as every noted command is answered.
        for (int i = 0; i < _raceAsked.Count; i++)
        {
            (CommandCall call, CharacterId id, string race, long tick) = _raceAsked[i];
            if (engine.Tick <= tick) continue;

            _raceAsked.RemoveAt(i--);
            if (engine.Body(id) is { } body && body.RaceId == race) call.Line($"race {body.Name} = {race}");
            else call.Error($"the engine did not change the race to {race}");
        }
    }
}
