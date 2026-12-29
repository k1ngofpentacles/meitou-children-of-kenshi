using Meitou.Data.Fcs;
using Meitou.Data.Gameplay.Bodies;
using Meitou.Simulation;
using Meitou.Simulation.Bodies;

namespace MeitouChildrenOfKenshi;

/// <summary>
/// Unit 6 of growth (design/growth.md 3.7): coming of age, "finish now", the race change in two ticks with the wounds kept, the
/// head of the adult, and the retry. The race change is ordered through the engine's own command in tick N and finished here in
/// tick N+1; the engine can refuse the order without a word and a save between the two ticks loses it, so the retry is part of the
/// rule.
/// </summary>
public sealed partial class Growth
{
    /// <summary>How often <c>FinishSwap</c> may throw before the child is let go as the adult it is.</summary>
    public const int MaxFinishThrows = 3;

    /// <summary>One part's share of its maximum before the race change (answer 101).</summary>
    private readonly record struct Wound(string Part, double Flesh, double Stun, double Bandage, double Rig);

    /// <summary>
    /// A try at the race change, in memory only. <see cref="Pending"/>: ordered and not yet finished. After a failure it stays for
    /// its day and its registry, which decide when the next try may come.
    /// </summary>
    private sealed class SwapTry
    {
        public long Tick;
        public double Day;
        public RaceRegistry? Races;
        public bool Pending;
        public string? OldHead;
        public FcsRecord? Before;     // the record the character had at the order
        public FcsRecord? Written;    // the last one the look had written then
        public List<Wound>? Wounds;
        public double? BloodShare;
        public bool WoundsDone;
        public int Throws;
    }

    private readonly Dictionary<long, SwapTry> _tries = [];
    private readonly HashSet<long> _failedTold = [];
    private bool _firstChangeTold;

    private void ForgetSwaps()
    {
        _tries.Clear();
        _failedTold.Clear();
    }

    private void AddSwapsTo(ref StateHasher hasher)
    {
        // The race changes under way, with the number of throws of FinishSwap (2.1). Summed, so that the order does not count.
        int pending = 0;
        ulong sum = 0;
        foreach ((long lasting, SwapTry attempt) in _tries)
        {
            if (!attempt.Pending) continue;

            pending++;
            sum += unchecked(Rng.Mix((ulong)lasting) ^ Rng.Mix((ulong)attempt.Tick * 4 + (ulong)attempt.Throws));
        }

        hasher.Add(pending);
        hasher.Add(sum);
    }

    /// <summary>Whether a race change of this child was ordered and is not finished yet.</summary>
    public bool SwapUnderWay(long lasting) => _tries.TryGetValue(lasting, out SwapTry? attempt) && attempt.Pending;

    // ---- maturity (3.7) ----------------------------------------------------------------------------------------------------------

    /// <summary>The update with t at 1 or more: steps 2 to 6. Step 1 was the update itself.</summary>
    private void Mature(IGrowthWorld engine, Child child, GrowthBody body, RaceEntry entry)
    {
        world.Body.Release(child.Lasting);
        ComeOfAge(child, body, entry.Growth);
        AfterGenes(engine, child, body, entry, byCommand: false);
    }

    /// <summary>
    /// Steps 2 to 4 of maturity: Bloodlines' follow makes its final write on <c>Maturing</c>, the ramp is finished, the child is
    /// <see cref="Phase.Grown"/> and its <see cref="Genes"/> are written, one tick before the race changes, so a save between the
    /// two ticks has them.
    /// </summary>
    private void ComeOfAge(Child child, GrowthBody body, GrowthEntry growth)
    {
        world.Events.RaiseMaturing(child);
        Ramp(child, growth, body, 1, finish: true);

        // Before the child's own length of growth is cleared.
        double yearDays = (world.Hold.Length(child) + EffectiveDays(child)) / 15;
        (child.Phase, child.GrowthBornDay, child.LastGrowthDay, child.GrowthDaysOverride) = (Phase.Grown, null, null, null);
        child.Start.Clear();
        _nextDue.Remove(child.Lasting);
        WriteGenes(child, yearDays);
        world.Touch();
    }

    /// <summary>The grown character's own numbers, kept for good (2.3): every target, a goal where there is no target, what
    /// Bloodlines set (the hair colour of the birth, not one the player chose: 3.10), the skin state and the grown eye (V90). The day is that of this update, also when the time was up while the child was away.</summary>
    private void WriteGenes(Child child, double yearDays)
    {
        if (!world.Genes.TryGetValue(child.Lasting, out Genes? genes)) world.Genes.Add(child.Lasting, genes = new Genes(child.Lasting));

        genes.Targets.Clear();
        foreach ((string name, float value) in child.Target) genes.Targets[name] = value;
        foreach ((string name, float value) in child.Goal) genes.Targets.TryAdd(name, value);
        (genes.Hair, genes.Skin) = (child.BornHair ?? child.Hair, child.Skin);
        genes.StatBonus.Clear();
        foreach ((string name, float value) in child.StatBonus) genes.StatBonus[name] = value;
        (genes.Freckles, genes.Pattern, genes.BeardShift, genes.Female) = (child.Freckles, child.Pattern, child.BeardShift, child.Female);
        (genes.MaturedDay, genes.YearDays, genes.GrownEye) = (world.Clock.Day, yearDays, child.GrownEye);
        NoteRipening(genes);
        world.Touch();
    }

    /// <summary>Steps 5 and 6: a race that does not change, or has no adult race, ends here as a grown child in its child race;
    /// every other gets the race change. A command passes over step 5.</summary>
    private void AfterGenes(IGrowthWorld engine, Child child, GrowthBody body, RaceEntry entry, bool byCommand)
    {
        if (!byCommand && !ChangesRace(entry))
        {
            TellMatured(child, body.Name);
            return;
        }

        // A mark left by an earlier failure does not stop this change.
        BeginSwap(engine, child, body, entry);
    }

    /// <summary>The event, and its line. Choice: the line <c>growth: matured</c> is written wherever the event is raised; section 8
    /// gives it the place "3.7" and no more.</summary>
    private void TellMatured(Child child, string name)
    {
        world.Log($"growth: matured {name}");
        world.Events.RaiseMatured(child);
    }

    /// <summary>
    /// Row R8, and wherever a child goes "as in R8": found fully grown, it gets no stat ramp, no targets and no skin roll. Its
    /// <see cref="Genes"/> are written and it goes on to the race change.
    /// </summary>
    private void GrownAtFirstSight(IGrowthWorld engine, Child child, GrowthBody body, RaceEntry entry)
    {
        FoundGrown(child);
        AfterGenes(engine, child, body, entry, byCommand: false);
    }

    /// <summary>Row R8 as far as the genes.</summary>
    private void FoundGrown(Child child)
    {
        double yearDays = (world.Hold.Length(child) + EffectiveDays(child)) / 15;
        (child.Phase, child.GrownBy, child.GrowthBornDay, child.LastGrowthDay) = (Phase.Grown, GrownBy.None, null, null);
        _nextDue.Remove(child.Lasting);
        world.Events.RaiseMaturing(child);
        WriteGenes(child, yearDays);
    }

    /// <summary>
    /// "Finish now" (V74): makes a child an adult before its time is up. Only <c>cok-swap</c> calls it. A body that is finished (found
    /// grown at first sight, a failed race change, a grown person turned back) is never rolled over: targets are rolled only for a
    /// child that is held, growing, or kept a child by a mark.
    /// </summary>
    public void FinishNow(Child child, bool byCommand)
    {
        if (Engine is not { } engine) throw new InvalidOperationException("no engine world");

        CharacterId id = engine.Find(child.Lasting);
        if (id.IsNone || engine.Body(id) is not { } body) throw new InvalidOperationException("the character is not in the world");
        if (world.Races.ByChildRace(child.RaceKey) is not { } entry) throw new InvalidOperationException($"no race entry for {child.RaceKey}");

        world.Body.Release(child.Lasting);
        GrowthEntry growth = entry.Growth;
        child.Female = body.Female;                                                                         // 0
        if (child.Phase != Phase.Grown || child.GrownBy != GrownBy.None)                                    // 1
        {
            // A child with GrownBy never passed R7: the look's numbers are copied first.
            if (child.GrownBy != GrownBy.None)
            {
                foreach ((string name, float value) in Merged(child, body)) child.Rule.TryAdd(name, value);
            }

            // One that was drawn as a child of the world becomes the adult of that drawing (V217); after cok-untag the targets are rolled anew.
            if (!child.Has(ChildFlags.GrowthOff)) StrangerMarks.GiveOpen(body.Look, child);
            RollTargets(child, growth, seed: null);
        }

        RollSkin(engine, child, body);

        foreach (GrowthSlider slider in growth.Sliders)                                                     // 2
        {
            if (!GrowthMath.Applies(slider, child.Female)) continue;

            child.Rule[slider.Name] = child.Target.TryGetValue(slider.Name, out float target) ? target : (float)slider.To;
        }

        Ramp(child, growth, body, 1, finish: false);
        ComeOfAge(child, body, growth);                                                                     // 3
        child.GrownBy = GrownBy.None;                                                                       // 4
        child.Set(ChildFlags.GrowthOff | ChildFlags.Preset, false);
        world.Touch();
        AfterGenes(engine, child, body, entry, byCommand);                                                  // 5
    }

    // ---- the race change (3.7) ---------------------------------------------------------------------------------------------------

    /// <summary>Tick N: the adult race is looked up, what the change would lose is kept, and the engine's command is deferred to
    /// the next tick.</summary>
    private void BeginSwap(IGrowthWorld engine, Child child, GrowthBody body, RaceEntry entry)
    {
        var attempt = new SwapTry { Tick = engine.Tick, Day = world.Clock.Day, Races = world.Races };
        _tries[child.Lasting] = attempt;
        if (!engine.IsRace(entry.AdultRaceId))
        {
            Fail(child, body.Name, $"the adult race {entry.AdultRaceId} is not in the game's data");
            return;
        }

        // The head is read now: the engine replaces one the adult race does not list. The record too: the command makes a new
        // record object and clamps every slider in it, and leaves this one as it was.
        (attempt.OldHead, attempt.Before, attempt.Written) = (body.Head, engine.LookRecord(body.Id), child.Model.Record);

        // The wounds (answer 101): each part's share of its maximum, and the blood's share of its capacity.
        if (body.Parts is { } parts && body.Stats is not null)
        {
            attempt.Wounds = [];
            foreach (HealthPart part in parts)
            {
                if (part.Limb == LimbState.Stump || body.Robotic(part) || !(part.StoredMaxHp > 0)) continue;

                double max = part.StoredMaxHp;
                attempt.Wounds.Add(new Wound(part.Template.StringId, part.Flesh / max, part.Stun / max, part.Bandage / max, part.Rig / max));
            }

            if (engine.Blood(body.Id) is { Capacity: > 0 } blood) attempt.BloodShare = blood.Blood / blood.Capacity;
        }

        attempt.Pending = true;
        engine.OrderRace(body.Id, entry.AdultRaceId);
    }

    /// <summary>The tries that are under way are finished, before anything else of the step that follows their order.</summary>
    private void FinishSwaps(IGrowthWorld engine)
    {
        if (_tries.Count == 0) return;

        long tick = engine.Tick;
        List<long>? due = null;
        foreach ((long lasting, SwapTry attempt) in _tries)
        {
            if (attempt.Pending && tick > attempt.Tick) (due ??= []).Add(lasting);
        }

        if (due is null) return;

        due.Sort();
        foreach (long lasting in due)
        {
            SwapTry attempt = _tries[lasting];
            if (!world.Children.TryGetValue(lasting, out Child? child))
            {
                _tries.Remove(lasting);
                continue;
            }

            try
            {
                FinishSwap(engine, child, attempt);
            }
            catch (Exception e)
            {
                // The try is kept and finished again in the next step, three times at most. Then the character is let go: it is
                // an adult by now, and no child shape may stay on it.
                world.Failed("growth: finishing a race change", e);
                if (++attempt.Throws < MaxFinishThrows) continue;

                world.Log($"growth: the race change of {world.NameOf(lasting)} could not be finished; it is let go as an adult");
                world.Guard("a child's layers", () => world.Looks.ClearChild(child));
                _tries.Remove(lasting);
                TellMatured(child, world.NameOf(lasting));
                Remove(child);
            }
        }
    }

    /// <summary>Tick N+1, after the engine has applied the command in its inputs: the race is compared, the wounds are written
    /// back, the head is chosen, the adult look is written, and the child is an adult.</summary>
    private void FinishSwap(IGrowthWorld engine, Child child, SwapTry attempt)
    {
        long lasting = child.Lasting;
        CharacterId id = engine.Find(lasting);
        if (id.IsNone || engine.Body(id) is not { } body)
        {
            // Gone or not loaded: the retry finds it later.
            _tries.Remove(lasting);
            return;
        }

        RaceEntry? entry = world.Races.ByChildRace(child.RaceKey);
        if (entry is null || body.RaceId != entry.AdultRaceId)
        {
            if (body.Dead) _tries.Remove(lasting);
            else Fail(child, body.Name, $"the race is {body.RaceId} one tick after the order");
            return;
        }

        // 1b: once per try, also when a later step throws. A blow of this very tick can have killed it: then the look is still
        // finished, so that no adult body keeps a child's look, and the Child goes without Matured.
        if (!body.Dead && !attempt.WoundsDone)
        {
            attempt.WoundsDone = true;
            RestoreWounds(engine, body, attempt);
        }

        // The engine's new parts carry no script maximum; one that did would keep an adult at a child's health.
        if (body.Parts is { } adultParts)
        {
            foreach (HealthPart part in adultParts)
            {
                if (part.ScriptBaseHp is not null) part.ScriptBaseHp = null;
            }
        }

        // 2: the head.
        (string? head, string how) = ChooseHead(engine, child, body, entry, attempt.OldHead);

        // 3: the adult look, in this very step, so that no frame shows the look the command clamped (design/look.md 3.7). It is
        // written from the last record of the child. Choice: 3.7 names Model.Record for it, always. Here that is the one the look wrote, when it wrote one after the order; else the one
        // the character had at the order, which the look need not have seen: it remembers none after a load, and an old one of a
        // child that cok-untag had stopped.
        if (attempt.Before is not null && ReferenceEquals(child.Model.Record, attempt.Written)) child.Model.Record = attempt.Before;
        if (!world.Looks.ApplyNow(lasting, LookReason.Matured, head))
            world.Log($"growth: the adult look of {body.Name} could not be written; it keeps the look the race change gave it");

        // 4, 5
        child.Set(ChildFlags.SwapFailed, false);
        _tries.Remove(lasting);
        world.Log($"growth: race changed {body.Name} {child.RaceKey} -> {entry.AdultRaceId} head {attempt.OldHead ?? "none"} -> {head ?? "none"} ({how})");
        if (!_firstChangeTold)
        {
            _firstChangeTold = true;
            world.Log($"first race change: {body.Name}");
        }

        if (body.Dead)
        {
            world.Log($"growth: {body.Name} died in the tick of its race change; its look is finished");
            Remove(child);
            return;
        }

        TellMatured(child, body.Name);
        Remove(child);
    }

    private void RestoreWounds(IGrowthWorld engine, GrowthBody body, SwapTry attempt)
    {
        if (attempt.Wounds is not { } wounds || body.Parts is not { } parts) return;

        // Each kept part is found again by its template, the first not yet used; one the adult race does not have is dropped.
        var used = new bool[parts.Count];
        foreach (Wound wound in wounds)
        {
            for (int i = 0; i < parts.Count; i++)
            {
                HealthPart part = parts[i];
                if (used[i] || part.Template.StringId != wound.Part) continue;

                used[i] = true;
                if (part.Limb == LimbState.Stump || body.Robotic(part)) break;

                double max = part.StoredMaxHp;
                (part.Flesh, part.Stun, part.Bandage, part.Rig) =
                    ((float)(wound.Flesh * max), (float)(wound.Stun * max), (float)(wound.Bandage * max), (float)(wound.Rig * max));
                break;
            }
        }

        // The blood keeps its share and not its amount: an adult holds more.
        if (attempt.BloodShare is double share && engine.Blood(body.Id) is { } blood) engine.SetBlood(body.Id, share * blood.Capacity);
    }

    /// <summary>The adult's head: the race file's mapping; else the head it has, when the adult race lists it; else a weighted pick
    /// with one number, which no load changes.</summary>
    private (string? Head, string How) ChooseHead(IGrowthWorld engine, Child child, GrowthBody body, RaceEntry entry, string? oldHead)
    {
        if (oldHead is not null && entry.Growth.HeadMap.TryGetValue(oldHead, out string? mapped)) return (mapped, "mapped");
        if (oldHead is not null && engine.RaceListsHead(entry.AdultRaceId, body.Female, oldHead)) return (oldHead, "kept");

        IReadOnlyList<(string Head, double Weight)> options = engine.HeadOptions(body.Id, entry.AdultRaceId);
        if (options.Count == 0) return (null, "picked");

        double total = 0;
        foreach ((string _, double weight) in options) total += weight;
        if (!(total > 0)) return (options[0].Head, "picked");

        // A born child got its number at the birth, from the pregnancy's number; every other draws a fixed one (V73 c, row 22).
        double number = child.AdultHeadRoll ?? world.Dice.Fixed(child.Lasting, DrawKind.AdultHead, 0);
        double sum = 0;
        foreach ((string head, double weight) in options)
        {
            sum += weight;
            if (sum > number * total) return (head, "picked");
        }

        return (options[^1].Head, "picked");
    }

    /// <summary>The try failed: the mark is set, and the line is written once per child and session.</summary>
    private void Fail(Child child, string name, string reason)
    {
        if (_tries.TryGetValue(child.Lasting, out SwapTry? attempt)) attempt.Pending = false;
        if (!child.Has(ChildFlags.SwapFailed))
        {
            child.Set(ChildFlags.SwapFailed, true);
            world.Touch();
        }

        if (_failedTold.Add(child.Lasting)) world.Log($"growth: swap FAILED {name}: {reason}");
    }

    private void Remove(Child child)
    {
        world.Children.Remove(child.Lasting);
        _nextDue.Remove(child.Lasting);
        _tries.Remove(child.Lasting);
        world.Touch();
    }

    // ---- a grown child found by Consider, and the retry (3.7) --------------------------------------------------------------------

    /// <summary>A <see cref="Phase.Grown"/> child is handled by the race it has now.</summary>
    private void GrownFound(IGrowthWorld engine, Child child, GrowthBody body)
    {
        RaceEntry? entry = world.Races.ByChildRace(child.RaceKey);
        _tries.TryGetValue(child.Lasting, out SwapTry? attempt);
        if (entry is not null && body.RaceId == entry.AdultRaceId)
        {
            // With a try under way the step's own FinishSwaps finishes it.
            if (attempt is { Pending: true }) return;

            // Without one (an import): it grew up before. Genes, empty if need be, keep it from being tagged or held again; no
            // event, no notice, and nothing of the model was drawn in this world.
            if (!world.Genes.ContainsKey(child.Lasting)) world.Genes.Add(child.Lasting, new Genes(child.Lasting) { Female = body.Female });
            Remove(child);
            return;
        }

        if (body.RaceId != child.RaceKey)
        {
            // Choice: the text of the line; 3.7 says "remove the Child, log".
            world.Log($"growth: {body.Name} left growth: its race is {body.RaceId}, not {child.RaceKey}");
            Leave(child);
            _tries.Remove(child.Lasting);
            return;
        }

        // The retry. A child kept by a mark is not touched; one whose race does not change, or whose override is "full", stays.
        if (child.GrownBy != GrownBy.None || entry is null || !entry.Growth.SwapOnMaturity || entry.Growth.AdultRaceName.Length == 0
            || OverrideOf(child.TemplateId) is { Full: true } || attempt is { Pending: true })
            return;

        // At once without a try and without the mark of a failure (a save made between the two ticks, an import). With the mark:
        // once per session (the day of the last try is not saved, so a load is a new chance), once after a reload of the races,
        // and once when a whole day has passed since the last try.
        // A try of this session that is not under way has failed: BeginSwap and FinishSwap leave no other.
        if (attempt is null || !ReferenceEquals(attempt.Races, world.Races) || world.Clock.Day - attempt.Day >= 1)
            BeginSwap(engine, child, body, entry);
    }
}
