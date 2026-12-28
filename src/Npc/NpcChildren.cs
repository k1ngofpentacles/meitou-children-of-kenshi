using System.Globalization;
using System.Numerics;
using Meitou.Simulation;

namespace MeitouChildrenOfKenshi;

/// <summary>
/// The children of the world whom the player has met (design/npc.md): from the first time one of the player's characters comes near
/// a child, the mod keeps a <see cref="Child"/> for it, with a <see cref="NpcPart"/>, and only such children age. This file is unit 2: who
/// was loaded, who may be met, the test of the distance, and the meeting with the import; the ageing (unit 3) is in <c>NpcChildren.Ageing.cs</c>,
/// the pace of one that is away (unit 3b) in <c>NpcChildren.Pace.cs</c>, the coming of age (unit 4) in <c>NpcChildren.Maturity.cs</c>, joining, leaving and death (unit 5) in
/// <c>NpcChildren.Joining.cs</c>, and the pause of the setting (unit 6) in <c>NpcChildren.Pause.cs</c>.
/// </summary>
public sealed partial class NpcChildren(CokWorld world)
{
    /// <summary>A child is met within this distance of a living character of the player's, on the ground plane: 50 m (4.1).</summary>
    public const double MeetDistance = 500;

    /// <summary>The distance test runs once in this many ticks, three seconds of game time, on this phase of them (4.1).</summary>
    public const int MeetEvery = 90, MeetPhase = 17;

    /// <summary>How many loaded characters a tick looks at (4.5).</summary>
    public const int EnterPerTick = 16;

    /// <summary>A met child's body and face move on in twentieths of its growth (4.4).</summary>
    public const int StepsPerGrowth = 20;

    /// <summary>The tests of <see cref="MayAge"/> are numbered as in 4.2; line 8 of 4.5 leaves the first and the last out, because both can
    /// change while a character is loaded.</summary>
    private const int FirstTest = 1, LastTest = 7;

    // None of these is saved; all are filled from the engine's loaded notices (2.1). _cursor and _busy stand with the ageing, _gone with the pace,
    // _moved with the joining.
    private readonly Queue<CharacterId> _entered = [];

    // Somebody was added to _entered since the last step: the children among them are looked for once, not in every step until the queue is empty.
    private bool _newcomers;
    private readonly List<CharacterId> _unmet = [];
    private readonly List<(CharacterId Id, long Lasting)> _here = [];
    private readonly Queue<(CharacterId Id, long Lasting)> _due = [];

    // Used within one test of the distance.
    private readonly List<CharacterId> _scratch = [];
    private readonly List<Vector2> _party = [];
    private bool _firstTold;

    /// <summary>The lengths of the lists, for <c>cok-npc list</c>.</summary>
    public (int Entered, int Unmet, int Here, int Due) Counts => (_entered.Count, _unmet.Count, _here.Count, _due.Count);

    /// <summary>How many met children there are, loaded or not.</summary>
    public int MetCount => world.Children.Values.Count(static child => child.Npc is not null);

    /// <summary>How many children are the player's own.
    /// Choice: this is the number after <c>children=</c> in <c>cok-state</c>, in the line <c>started:</c> and in <c>cok-perf report</c>, as the save keeps the two kinds
    /// in two sections; the met ones are counted by <c>cok-npc list</c> and after <c>npc=</c>. Counted together the number would hang on who happens to stand near the player.</summary>
    public int OwnCount => world.Children.Count - MetCount;

    /// <summary>The step a share of growth stands in, 0 to 19.</summary>
    public static int StepOf(double t) => Math.Clamp((int)Math.Floor(StepsPerGrowth * t), 0, StepsPerGrowth - 1);

    // ---- who was loaded (4.5) ----------------------------------------------------------------------------------------------------

    /// <summary>From the loaded observer, which may not change the world: only noted.</summary>
    public void Queue(CharacterId id)
    {
        if (!world.ReadyTold || world.Suspended is not null || id.IsNone) return;

        _entered.Enqueue(id);
        _newcomers = true;
    }

    /// <summary>
    /// The world became ready, or was started afresh: the lists begin anew. After <c>Ready</c> the engine tells of every character that is
    /// there.
    /// Choice: after <c>cok-state restart</c> it tells of nobody, so everybody who is there is noted here; no text names the case.
    /// </summary>
    internal void Ready(bool restart)
    {
        _entered.Clear();
        _unmet.Clear();
        _here.Clear();
        _due.Clear();
        ForgetTurns();
        ForgetGone();
        ForgetMoved();
        _firstTold = false;
        if (!restart || world.LookEngine is not { } looks) return;

        _scratch.Clear();
        looks.Loaded(_scratch);
        foreach (CharacterId id in _scratch) _entered.Enqueue(id);
        _newcomers = _entered.Count > 0;
    }

    /// <summary>For <c>cok-forget</c>: the character is met anew.</summary>
    internal void Forget(CharacterId id, long lasting)
    {
        _unmet.Remove(id);
        Unlist(lasting);
        if (_busy?.Lasting == lasting) (_busy, _stands) = (null, null);
        Queue(id);
    }

    /// <summary>The table of 4.5 for one character that was loaded, the first line that applies.</summary>
    private void Enter(IGrowthWorld growth, CharacterId id)
    {
        if (growth.Body(id) is not { Player: false } body) return;                                          // 1
        Child? child = body.Lasting is long known ? world.Children.GetValueOrDefault(known) : null;
        if (child is { Phase: Phase.Infant }) return;                                                       // 1b
        if (child is null && !body.Dead && world.Infant.HasKey(id))
        {
            // One that was out of the loaded world when its record was lost (design/childhood.md 4.12 d).
            world.Infant.MakeAnew(growth, id, body);
            return;
        }

        if (body.Dead)                                                                                      // 2
        {
            if (child is not null) Restore(child);
            return;
        }

        if (child is not null)                                                                              // 4 to 7
        {
            // It left before there were former children, or between the notice and a save.
            if (child.Npc is null) TurnFormer(id, child);                                                   // 3
            Settle(child);                                                                                  // 3b
            Return(id, child, body);
            return;
        }

        if (body.Lasting is long lasting && Held(lasting)) return;                                          // 7
        if (FailedTest(id, body, FirstTest + 1, LastTest - 1) is null && !_unmet.Contains(id)) _unmet.Add(id);   // 8
    }

    /// <summary>One of the tables has the character already: a child, or somebody who has grown up.</summary>
    private bool Held(long lasting) =>
        world.Children.ContainsKey(lasting) || world.Genes.ContainsKey(lasting) || world.NpcGrown.ContainsKey(lasting);

    // ---- who may be met (4.2) ----------------------------------------------------------------------------------------------------

    /// <summary>Whether the character is one the mod may let age. The only place that decides it; the answer is never kept.</summary>
    public bool MayAge(CharacterId id) => world.Growth.Engine?.Body(id) is { } body && FailedTest(id, body) is null;

    /// <summary>The number of the first of the tests <paramref name="first"/> to <paramref name="last"/> that fails; null when none does.</summary>
    internal int? FailedTest(CharacterId id, in GrowthBody body, int first = FirstTest, int last = LastTest)
    {
        for (int test = first; test <= last; test++)
        {
            if (!Passes(test, id, body)) return test;
        }

        return null;
    }

    private bool Passes(int test, CharacterId id, in GrowthBody body) => test switch
    {
        1 => world.Settings.NpcChildren,
        2 => body is { Player: false, Dead: false },
        3 => body.Humanoid,
        4 => world.Races.ByChildRace(body.RaceId) is not null,
        5 => world.Growth.OverrideOf(body.TemplateId) is not { Full: true },
        6 => world.NpcEngine?.IsUnique(body.TemplateId) != true,
        _ => !StorySquads.Has(world.NpcEngine?.SquadTemplate(id)),
    };

    // ---- the serial step, 6 ------------------------------------------------------------------------------------------------------

    /// <summary>Step 6 of the mod's serial step, in the order of section 4: the setting, who was loaded, the distance test, who is due
    /// for a step, and one turn.</summary>
    public void Step()
    {
        if (world.Growth.Engine is not { } growth || world.NpcEngine is not { } engine) return;

        TakeSetting();
        if (_newcomers) EnterKnown(growth);
        for (int i = 0; i < EnterPerTick && _entered.TryDequeue(out CharacterId id); i++) TryEnter(growth, id);

        if (_unmet.Count > 0 && engine.Beat(MeetEvery, MeetPhase)) MeetNear(growth, engine);
        if (_here.Count > 0) CheckHere(growth);
        if (_due.Count > 0 || _busy is not null) TakeTurn(growth, engine);
    }

    private void TryEnter(IGrowthWorld growth, CharacterId id)
    {
        try
        {
            Enter(growth, id);
        }
        catch (Exception e)
        {
            world.Failed("a loaded child of the world", e);
        }
    }

    /// <summary>
    /// The children the mod holds a record for come before everybody else, all in one tick and outside the 16 (V232 A): after a load they stand there with
    /// the proportions of small adults until they are put back. The load's own path (<c>LookQueue.Ready</c>) cannot take them: the engine brings the people
    /// of the world into the loaded world after it. The others keep their order.
    /// </summary>
    private void EnterKnown(IGrowthWorld growth)
    {
        _newcomers = false;
        for (int left = _entered.Count; left > 0; left--)
        {
            CharacterId id = _entered.Dequeue();
            if (growth.Body(id) is { Player: false, Lasting: long lasting } && world.Children.ContainsKey(lasting)) TryEnter(growth, id);
            else _entered.Enqueue(id);
        }
    }

    /// <summary>The distance test (4.1). Whoever has gone, died or joined the player leaves the list here.</summary>
    private void MeetNear(IGrowthWorld growth, INpcWorld engine)
    {
        PlaceParty(growth, engine);
        _scratch.Clear();
        int kept = 0;
        for (int i = 0; i < _unmet.Count; i++)
        {
            CharacterId id = _unmet[i];
            if (growth.Body(id) is not { Player: false, Dead: false } body) continue;

            _unmet[kept++] = id;

            // Choice: a child whose look is still to be drawn waits for it, and is met at a later test. By answer 217 every child of the
            // world is drawn as the mod draws children from its first look on, one a tick; one that was met before its turn would keep
            // the engine's look until its next step, some days later. 4.3 was written before that answer.
            if (Distance(engine.Place(id)) <= MeetDistance && FailedTest(id, body) is null && !world.Looks.StrangerWaits(id)) _scratch.Add(id);
        }

        _unmet.RemoveRange(kept, _unmet.Count - kept);
        foreach (CharacterId id in _scratch)
        {
            try
            {
                Meet(growth, id);
            }
            catch (Exception e)
            {
                // Not tried again until it is loaded anew: one broken record must not fail every three seconds (5). It has left the list.
                world.Failed("the meeting of a child", e);
            }
        }
    }

    /// <summary>Where the player's living characters stand. One that is unconscious, carried or in a cage counts.</summary>
    private void PlaceParty(IGrowthWorld growth, INpcWorld engine)
    {
        _party.Clear();
        _scratch.Clear();
        growth.PlayerCharacters(_scratch);
        foreach (CharacterId id in _scratch)
        {
            if (growth.Body(id) is { Dead: false } && engine.Place(id) is { } place) _party.Add(place);
        }
    }

    private double Distance(Vector2? place)
    {
        double nearest = double.PositiveInfinity;
        if (place is not { } at) return nearest;

        foreach (Vector2 one in _party) nearest = Math.Min(nearest, Math.Sqrt(Math.Pow((double)one.X - at.X, 2) + Math.Pow((double)one.Y - at.Y, 2)));
        return nearest;
    }

    // ---- the first meeting (4.3) -------------------------------------------------------------------------------------------------

    /// <summary>
    /// The meeting of a child that passed the whole filter. Its birth day comes from its look (answer 123), unless the originals' keys
    /// have it: such a child was the player's in Kenshi.
    /// </summary>
    private void Meet(IGrowthWorld growth, CharacterId id)
    {
        _unmet.Remove(id);
        long lasting = growth.Lasting(id);                                                                  // 1
        if (lasting == 0) return;

        if (Held(lasting))                                                                                  // 2
        {
            Enter(growth, id);
            return;
        }

        if (!world.Seen.Contains(lasting) && world.LookEngine?.Look(id)?.Record is { } record && LegacyKeys.Any(record)   // 3
            && world.Importer.ImportOne(id) is { } former)
        {
            MeetFormer(id, former, record.Floats);
            return;
        }

        if (world.Seen.Add(lasting)) world.Touch();                                                         // 4

        // 5 to 8. Without an estimate growth has logged it once for the race, and the child is looked at again when it is next loaded.
        if (world.Growth.Meet(id, t0 => new NpcPart
            {
                MetDay = world.Clock.Day, AppliedStep = StepOf(t0), Pace = PaceOf(world.Dice.Draw(lasting, DrawKind.NpcPace, 0)),
            }) is not { } met)
            return;

        (Child child, double share) = met;
        NpcPart part = child.Npc!;
        if (child.Phase != Phase.Grown) _here.Add((id, lasting));
        else if (Growth.ChangesRace(world.Races.ByChildRace(child.RaceKey))) Wait(id, child, world.Clock.Day + 1);

        Told(string.Create(CultureInfo.InvariantCulture,
            $"{Label(child)} race={child.RaceKey} t0={share:F3} age={AgeAt(child, share):F1} pace={part.Pace:F2}"), lasting);
    }

    /// <summary>One the import knew: it goes on as the child the player had, with the birth day, the targets and the multipliers of its keys.</summary>
    /// <param name="look">The numbers of its look record.</param>
    private void MeetFormer(CharacterId id, Child child, IReadOnlyDictionary<string, float> look)
    {
        BecomeFormer(child);
        if (child.Phase != Phase.Grown)
        {
            // Choice: the freckles it was drawn with as a child of the world stay its own (answer 217). One that was not drawn gets the
            // founder's roll in growth's next step, for which the import has noted it (faceskin.md 3.1).
            StrangerMarks.GiveSkin(look, child);
        }

        if (world.Looks.Met(child)) child.Npc!.Shown = true;
        switch (child.Phase)
        {
            case Phase.Held:
                world.Events.RaiseHeld(child);
                break;

            // Choice: one that Bloodlines had released and growth had not tagged yet has no birth day in its keys, and nobody but the
            // meeting looks at a child of the world: it is tagged here by its estimate, as growth.md 3.2 does with the player's own.
            case Phase.Growing when child.GrowthBornDay is null:
                world.Growth.Begin(child, null, meeting: true);
                child.Npc!.AppliedStep = StepOf(world.Growth.Progress(child) ?? 0);
                if (child is { Phase: Phase.Grown, GrownBy: GrownBy.None })
                {
                    // Step 7 speaks for this one too (V212, 5 c): found grown, it changes its race at its turn and not here.
                    child.Npc.AppliedStep = StepsPerGrowth - 1;
                    if (Growth.ChangesRace(world.Races.ByChildRace(child.RaceKey))) Wait(id, child, world.Clock.Day + 1);
                }

                break;

            case Phase.Growing:
                world.Events.RaiseTagged(child);
                break;
        }

        if (child.Phase != Phase.Grown) _here.Add((id, child.Lasting));

        // Choice: "-" for one that has no share of growth: held in Early Childhood, or kept a child by a mark.
        string t = world.Growth.Progress(child) is double share ? share.ToString("F3", CultureInfo.InvariantCulture) : "-";
        Told($"{Label(child)} imported t={t}", child.Lasting);
    }

    /// <summary>
    /// A child of the player's is one of the world now (4.7), with everything it has, a mark that keeps it a child included. Not an infant: that stays the
    /// player's infant wherever it is, until it joins (V109).
    /// </summary>
    internal void BecomeFormer(Child child)
    {
        if (child.Phase == Phase.Infant) return;

        child.Npc = new NpcPart
        {
            MetDay = world.Clock.Day, AppliedStep = StepOf(world.Growth.Progress(child) ?? 0), Former = true,
            Shown = child.Model.Age > ModelAge.Start || child.Model.Drawn is not null,
        };
        world.Touch();
    }

    /// <summary>For <c>cok-npc meet</c>, in step 4: whatever the distance. The reason it could not, or null.</summary>
    internal string? CommandMeet(CharacterId id)
    {
        if (world.Growth.Engine is not { } growth || growth.Body(id) is not { } body) return "the character is not in the world";
        if (body.Lasting is long lasting && Held(lasting)) return "it is met already, or grown";
        if (FailedTest(id, body) is int test) return $"refused by test {test}";
        if (world.Looks.StrangerWaits(id)) return "a look of it is still to be drawn (step a tick)";

        Meet(growth, id);
        return growth.Body(id) is { Lasting: long met } && world.Children.ContainsKey(met) ? null : "no slider of its race could be read";
    }

    private void Told(string line, long lasting)
    {
        world.Log("npc met " + line);
        if (_firstTold) return;

        _firstTold = true;
        world.Log("first npc-met: " + world.NameOf(lasting));
    }

    // ---- what the commands show (6.1) ----------------------------------------------------------------------------------------------

    /// <summary>The lasting id as a command takes it, and the name.</summary>
    private string Label(Child child) => Label(child.Lasting);

    private string Label(long lasting) => $"#{unchecked((ulong)lasting)} \"{world.NameOf(lasting).ReplaceLineEndings(" ")}\"";

    /// <summary>The model age a growing child has at the share <paramref name="t"/> of its growth. It changes nothing: the age of a met child is
    /// raised only when a look of it has been applied (design/look.md 3.1, point 7).</summary>
    private double AgeAt(Child child, double t)
    {
        ChildModelState m = child.Model;
        double from = m.GrowthR ?? (m.HeldSeen ? m.Age : ModelAge.R(world.Hold.Length(child), world.Growth.EffectiveDays(child)));
        return Math.Max(m.Age, ModelAge.Grown(from, m.T0 ?? (m.HeldSeen ? t : 0), t));
    }

    /// <summary><c>cok-npc list</c> (design/tests.md 3.12): the met children by lasting id, then the lengths of the lists.</summary>
    internal IEnumerable<string> List()
    {
        CultureInfo inv = CultureInfo.InvariantCulture;
        List<Child> met = [.. world.Children.Values.Where(static child => child.Npc is not null).OrderBy(static child => child.Lasting)];
        foreach (Child child in met)
        {
            NpcPart part = child.Npc!;
            double? t = world.Growth.Progress(child);
            yield return $"npc {Label(child)} race={child.RaceKey} t={t?.ToString("F3", inv) ?? "-"} age={(t is double share ? AgeAt(child, share) : child.Model.Age).ToString("F1", inv)} "
                + $"step={part.AppliedStep} phase={child.Phase} former={YesNo(part.Former)} shown={YesNo(part.Shown)} "
                + $"loaded={YesNo(world.Growth.Engine?.Find(child.Lasting) is { IsNone: false })} pace={part.Pace.ToString("F2", inv)} away-since={part.AwaySince?.ToString("F3", inv) ?? "-"}";
        }

        yield return $"npc lists unmet={_unmet.Count} here={_here.Count} due={_due.Count} grown={world.NpcGrown.Count}";

        // Choice: the design's answer ends with the lengths. These lines are for npc-ages, which asks for the mean t0 of the children of a
        // race: one for each race and sex, over the met children that grow.
        foreach (var kind in met.Select(child => (child.RaceKey, child.Female, T: world.Growth.Progress(child))).Where(static one => one.T is not null)
            .GroupBy(static one => (one.RaceKey, one.Female)).OrderBy(static group => group.Key.RaceKey, StringComparer.Ordinal).ThenBy(static group => group.Key.Female))
        {
            yield return $"npc mean race={kind.Key.RaceKey} sex={(kind.Key.Female ? "girl" : "boy")} n={kind.Count()} t={kind.Average(static one => one.T!.Value).ToString("F3", inv)}";
        }
    }

    /// <summary>
    /// <c>cok-npc near</c>: who stands within this distance of a living character of the player's, the nearest first, with the verdict of
    /// the filter.
    /// Choice: every character that is not the player's, adults and animals too, because npc-exclude asks for the failed test of an animal
    /// and of a hive juvenile, who are no children of a race that grows. Choice: <c>met</c> is for one the tables hold; one that passes and is not met yet is
    /// <c>may be met</c>. The distance at the end is for the scenarios.
    /// </summary>
    internal IEnumerable<string> Near(double distance)
    {
        if (world.Growth.Engine is not { } growth || world.NpcEngine is not { } engine || world.LookEngine is not { } looks) yield break;

        PlaceParty(growth, engine);
        var all = new List<CharacterId>();
        looks.Loaded(all);
        foreach ((CharacterId id, double at) in all.Select(id => (id, Distance(engine.Place(id)))).Where(one => one.Item2 <= distance).OrderBy(static one => one.Item2).ToList())
        {
            if (growth.Body(id) is not { Player: false } body) continue;

            string verdict = body.Lasting is long lasting && world.Children.GetValueOrDefault(lasting)?.Npc is not null ? "met"
                : FailedTest(id, body) is int test ? $"refused by test {test}" : "may be met";
            yield return $"npc-test {new CommandTarget(id, body.Lasting, body.Name).Label} \"{body.Name.ReplaceLineEndings(" ")}\" {verdict} at {at.ToString("F0", CultureInfo.InvariantCulture)}";
        }
    }

    /// <summary>
    /// <c>cok-npc worn</c>: of the met children who are in the world, and of the strangers who have come of age, by lasting id: the character record, and what each
    /// wears. The answer has nothing that the coming of age or a load may change, so that a scenario can compare two of them.
    /// </summary>
    internal IEnumerable<string> Worn()
    {
        if (world.Growth.Engine is not { } growth || world.NpcEngine is not { } engine) yield break;

        int count = 0;
        foreach (long lasting in world.Children.Values.Where(static child => child.Npc is not null).Select(static child => child.Lasting).Union(world.NpcGrown.Keys).Order().ToList())
        {
            if (growth.Find(lasting) is not { IsNone: false } id || growth.Body(id) is not { } body) continue;

            count++;
            yield return $"npc worn #{unchecked((ulong)lasting)} {body.TemplateId} {string.Join(' ', engine.Worn(id).Select(static worn => worn.Place + "=" + worn.Item))}".TrimEnd();
        }

        yield return $"npc worn n={count}";
    }

    private static string YesNo(bool yes) => yes ? "yes" : "no";

    // ---- the state hash (2.1; design/state.md 2.3) ---------------------------------------------------------------------------------

    /// <summary>What decides who is handled and when, and is not in the save: the lists in a fixed order, and the unsaved day of each met
    /// child's waiting.</summary>
    internal void AddTo(ref StateHasher hasher)
    {
        hasher.Add(_newcomers ? 1 : 0);
        hasher.Add(_entered.Count);
        foreach (CharacterId id in _entered) Add(ref hasher, id);
        hasher.Add(_unmet.Count);
        foreach (CharacterId id in _unmet) Add(ref hasher, id);
        hasher.Add(_here.Count);
        foreach ((CharacterId id, long lasting) in _here) Add(ref hasher, id, lasting);
        hasher.Add(_due.Count);
        foreach ((CharacterId id, long lasting) in _due) Add(ref hasher, id, lasting);
        AddTurnsTo(ref hasher);
        AddMovedTo(ref hasher);
        AddGoneTo(ref hasher);

        // Summed, so that the order of the table does not count.
        ulong waits = 0;
        foreach (Child child in world.Children.Values)
        {
            if (child.Npc is { } part && !double.IsNaN(part.WaitUntil))
                waits += unchecked(Rng.Mix((ulong)child.Lasting) ^ Rng.Mix(BitConverter.DoubleToUInt64Bits(part.WaitUntil)));
        }

        hasher.Add(waits);
    }

    private static void Add(ref StateHasher hasher, CharacterId id, long lasting = 0)
    {
        hasher.Add(id.Slot);
        hasher.Add(id.Generation);
        hasher.Add(lasting);
    }
}
