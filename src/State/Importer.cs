using System.Globalization;
using Meitou.Data.Fcs;
using Meitou.Data.Save;
using Meitou.Simulation;

namespace MeitouChildrenOfKenshi;

/// <summary>
/// The import (design/state.md 5): what the originals' scripts kept as keys in a character's look record becomes the mod's own
/// state, once for each character. The record is only read, and <c>Seen</c> alone says that it was. It runs in <c>Ready</c> for
/// everybody who is there (4.2, step 6) and in step 2 of the serial step for whoever comes later (4.5). Reading draws nothing: what
/// an import leaves to be drawn or finished is <see cref="Complete"/> (5.7) and <see cref="FillPregnancy"/>, both in the serial step.
/// </summary>
public sealed class Importer(CokWorld world)
{
    /// <summary>From this share of its growth on, a child marked grown in Kenshi counts as grown (5.3; decision V118).</summary>
    private const double KeptBelow = 0.5;

    private const string Father = "CKBloodlinesFather";

    /// <summary>One character of a batch.</summary>
    private sealed class Entry(CharacterId id, long lasting, GrowthBody body)
    {
        public readonly CharacterId Id = id;
        public readonly long Lasting = lasting;
        public readonly GrowthBody Body = body;

        /// <summary>Its look record when it holds keys to read; null for everybody else.</summary>
        public FcsRecord? Look;
        public Child? Child;
        public bool Failed;
    }

    // In memory only: the characters an observer told of, in that order.
    private readonly List<CharacterId> _queue = [];
    private readonly HashSet<CharacterId> _queued = [];
    private readonly List<CharacterId> _scratch = [];
    private bool _firstTold;

    // In memory only: the next step completes everybody and not only those it reads; and whether Ready is running, where nothing is drawn.
    private bool _completeAll, _inReady;

    // In memory only: the children linked in Kenshi that wait for the end of the ten ticks after a join (5.7, line 5).
    private readonly SortedSet<long> _justJoined = [];

    /// <summary>How many characters wait to be looked at.</summary>
    internal int QueueCount => _queue.Count;

    // ---- when (5.1) --------------------------------------------------------------------------------------------------------------

    /// <summary>A character that was loaded or joined; from an observer, so it is only noted.</summary>
    public void Queue(CharacterId id)
    {
        if (!world.ReadyTold || world.Suspended is not null || id.IsNone) return;

        if (_queued.Add(id)) _queue.Add(id);
    }

    /// <summary>The world became ready, or was started afresh. Step 6 of <c>Ready</c>: every resident character of a player's faction that
    /// was not looked at before; then step 7, the completion of every child without what draws, which the first step does.</summary>
    internal void Ready(bool import)
    {
        _queue.Clear();
        _queued.Clear();
        _firstTold = false;
        _completeAll = true;
        if (!import || world.Growth.Engine is not { } engine) return;

        _inReady = true;
        try
        {
            QueueAll(engine);
            RunQueue(engine);
            CompleteAll();
        }
        finally
        {
            _inReady = false;
        }
    }

    /// <summary>The race files were read again and say something else: a child whose entry was missing may have one now.
    /// Choice: the next step completes them, not the command itself, because line 1 draws and draws are made in the serial step;
    /// and a reload that brought the same content completes nobody, because nothing a line asks for has changed.</summary>
    internal void RacesTaken() => _completeAll = true;

    /// <summary>Step 2 of the serial step.</summary>
    internal void Step()
    {
        if (world.Growth.Engine is not { } engine) return;

        if (_queue.Count > 0) RunQueue(engine);

        if (_justJoined.Count > 0)
        {
            // Emptied first: whoever still waits is noted again.
            long[] waited = [.. _justJoined];
            _justJoined.Clear();
            foreach (long lasting in waited) InheritLater(lasting);
        }

        if (_completeAll)
        {
            // Emptied first, like the queue. After this step's own imports (4.5).
            _completeAll = false;
            CompleteAll();
            foreach (long lasting in world.Women.Keys.Order().ToList())
            {
                // One who is not in the world is handled when she is loaded (4.5).
                if (engine.Find(lasting) is { IsNone: false }) FillPregnancy(engine, lasting);
            }
        }

        // The sweep growth makes too: "tracking never rests on the recruit notice alone" (V31), because a script can put a character
        // into the squad without one. Whoever it meets is looked at in the next step, before growth considers it there.
        if (engine.Tick % Growth.SweepTicks == 0) QueueAll(engine);
    }

    /// <summary>
    /// The import of one character, also one of the world (stage 3, design/npc.md 4.3). It returns the <see cref="Child"/> it made, or
    /// null, and raises nothing: its caller does, after it has attached what is its own.
    /// </summary>
    public Child? ImportOne(CharacterId id) =>
        world.Growth.Engine is { } engine && engine.Body(id) is not null && !world.Seen.Contains(engine.Lasting(id))
            ? Import(engine, [id], raise: false).FirstOrDefault()?.Child
            : null;

    /// <summary>
    /// The child an import of this character would make now, for its drawing as a child of the world that nobody has met yet (answer 217; design/npc.md 4.3): an
    /// object of its own under the key <paramref name="key"/>, in no table. Nothing is written and nobody counts as seen: the import stays the meeting's. Its rule
    /// values are its caller's to fill, as <c>Growth.Adopt</c> does at an import. Null: there are no keys to read, they were read before, or they make no child.
    /// Choice: null too when the keys name another race than the body's. Growth tags such a child anew for the race it has (design/growth.md 3.5, step 2), so it is
    /// drawn by its body, as one without keys.
    /// </summary>
    internal Child? Shown(CharacterId id, in GrowthBody body, long key)
    {
        if (!MayRead(body, body.Lasting) || (body.Lasting is long lasting && world.Seen.Contains(lasting))
            || world.LookEngine?.Look(id)?.Record is not { } look || !LegacyKeys.Any(look))
            return null;

        return Made(key, body, look) is { } child && child.RaceKey == body.RaceId ? child : null;
    }

    // ---- completion (5.7) --------------------------------------------------------------------------------------------------------

    /// <summary>
    /// What an import leaves to be finished, and what a race file or a module that was missing held up (5.7). Each line tests its own
    /// condition, so a second run does nothing. It runs for every child in <c>Ready</c> and after a reload of the races, for each
    /// child an import made, and on <c>Events.Tagged</c>. In <c>Ready</c> lines 1 and 5 are left out, and the first step makes up for
    /// them: line 1 draws, and line 5 asks who is with the player.
    /// </summary>
    public void Complete(Child child)
    {
        // 1: the adult targets of a held child, which the originals roll only after the release (answer 87). Never in Ready.
        // Choice: without a day of the hold's beginning, from which the number of the draw is made, nothing is drawn; the import
        // gives every held child one, and the release rolls what is missing.
        if (!_inReady && child is { Phase: Phase.Held, Target.Count: 0, HoldBornDay: double born } && !world.Growth.RaceMissing(child))
        {
            (child.RollKind, child.RollEntity, child.RollIndex) = (DrawKind.TargetRoll, child.Lasting, (long)Math.Floor(born * 24));
            world.Growth.PlanTargets(child, new DrawKey(null, child.RollEntity, child.RollIndex));
        }

        // 2: a release that failed half-way in Kenshi has left the seven stats lowered.
        if (child is { Phase: not Phase.Held, HoldStatMult: not null }) world.Hold.SetStatMult(child, null);

        // 3: a child in the middle of its follow. Kenshi keeps the share of growth at which it began, and its formula runs from the
        // landing, not from the value of now.
        if (child is { Phase: Phase.Growing, FollowStartProgress: not null, FollowFrom.Count: 0 } && world.Races.ByChildRace(child.RaceKey)?.Preset is { } preset)
        {
            foreach (string name in world.Follow.Followed(child))
            {
                // Choice: of two entries for one slider the last, whose value the hold leaves standing; 5.7 names no second.
                if (preset.LastOrDefault(entry => entry.Name == name && PresetRule.Applies(entry, child.Female)) is { } landed)
                    child.FollowFrom[name] = (float)PresetRule.Landing(landed, child.Goal[name]);
                else if (child.Rule.TryGetValue(name, out float value))
                    child.FollowFrom[name] = value;
            }

            if (child.FollowFrom.Count > 0) world.Touch();
        }

        // 4: a child released in Kenshi and not tagged there, or one whose follow was given up. Arm asks for the whole condition: goals,
        // a place in growth, and no follow that has begun or is done.
        world.Follow.Arm(child);

        InheritOnce(child);                                                                                                         // 5
    }

    /// <summary>
    /// Line 5: a child whose start family was linked in Kenshi, where it got nothing, inherits once (answer 118), if every parent on
    /// record is with the player at this moment. The mark goes with this one try, whatever comes of it.
    /// Choice: a child that is dead, not in the world or not the player's keeps its mark, and the step that is told of it again tries.
    /// 5.7 says so of a child of the world alone ("keeps the mark until it is with the player"); 4.5 has the areas skip whoever is away.
    /// </summary>
    private void InheritOnce(Child child)
    {
        if (_inReady || !child.Has(ChildFlags.LinkedInKenshi) || world.Growth.Engine is not { } engine) return;

        CharacterId id = engine.Find(child.Lasting);
        if (engine.Body(id) is not { Dead: false, Player: true }) return;

        // The editor at recruiting may still change its look.
        if (world.Growth.JustJoined(id))
        {
            _justJoined.Add(child.Lasting);
            return;
        }

        if (child is not { Phase: Phase.Growing, GrowthBornDay: not null, Npc: null } || world.Growth.RaceMissing(child)
            || world.People.Find(child.Lasting) is not { } person)
            return;

        child.Set(ChildFlags.LinkedInKenshi, false);
        world.Touch();
        if (ParentsHere(person)) world.Inheritance.AtImport(child, person.Father, person.Mother);
        else world.Inheritance.Skipped(child, "linked in Kenshi, and a parent on record is not with the player");   // Choice: the words
    }

    /// <summary>Whether everybody on record as a parent is with the player now. Nobody on record: true, and the inheritance says why it gives nothing.
    /// Choice: on record are the persons, the stored names and the ancestors of the first degree, as the line <c>import:</c> counts
    /// them (<see cref="ForeignKeys.SetParents"/>); so a parent known by a key alone is away too. 5.7 names one "known by name only".</summary>
    private bool ParentsHere(Person child)
    {
        bool Here(PersonId? parent, string? name) => parent is { } known ? world.People.WithPlayer(known) : name is null;

        int found = (child.Father is null ? 0 : 1) + (child.Mother is null ? 0 : 1);
        return Here(child.Father, child.FatherText) && Here(child.Mother, child.MotherText)
            && Math.Min(2, child.Known?.Values.Count(static depth => depth == 1) ?? 0) <= found;
    }

    /// <summary>Line 5 for one who is met again: after the wait, or loaded, or with the player once more.</summary>
    private void InheritLater(long lasting)
    {
        if (world.Children.TryGetValue(lasting, out Child? child)) world.Guard("the completion of an import", () => InheritOnce(child));
    }

    private void CompleteAll()
    {
        foreach (long lasting in world.Children.Keys.Order().ToList())
        {
            if (world.Children.TryGetValue(lasting, out Child? child)) world.Guard("the completion of an import", () => Complete(child));
        }
    }

    /// <summary>What an imported pregnancy still lacks, each once, in the step that first handles the woman (4.5) and not in Ready: its number,
    /// from which on the child is settled (7.2; V73 a 4), and the mother's own values, which the originals did not keep (5.4; answer
    /// 127). What is done to her after that changes neither.</summary>
    private void FillPregnancy(IGrowthWorld engine, long lasting)
    {
        if (_inReady || world.Women.GetValueOrDefault(lasting)?.Pregnancy is not { } pregnancy) return;

        if (pregnancy.ChildSeed is null)
        {
            pregnancy.ChildSeed = world.Dice.Bits(lasting, DrawKind.ChildSeed, (long)Math.Floor(world.Clock.Hour));
            world.Touch();
        }

        if (pregnancy.MotherValues is not null) return;

        // One whose look cannot be read does not keep the others from theirs.
        world.Guard("the values of a mother", () =>
        {
            if (engine.Parent(engine.Find(lasting)) is not { } hers) return;

            pregnancy.MotherValues = hers;
            world.Touch();
        });
    }

    /// <summary>Who waits steers the next step and is not in the save, and so does whether that step completes everybody.</summary>
    internal void AddTo(ref StateHasher hasher)
    {
        hasher.Add(_completeAll);
        hasher.Add(_justJoined.Count);
        foreach (long lasting in _justJoined) hasher.Add(lasting);
        hasher.Add(_queue.Count);
        foreach (CharacterId id in _queue)
        {
            hasher.Add(id.Slot);
            hasher.Add(id.Generation);
        }
    }

    private void QueueAll(IGrowthWorld engine)
    {
        _scratch.Clear();
        engine.PlayerCharacters(_scratch);
        foreach (CharacterId id in _scratch)
        {
            if (engine.Body(id) is { Lasting: long known } && world.Seen.Contains(known)) continue;

            Queue(id);
        }
    }

    private void RunQueue(IGrowthWorld engine)
    {
        // Emptied first: an error is not met again at every tick; the sweep meets the character again.
        CharacterId[] asked = [.. _queue];
        _queue.Clear();
        _queued.Clear();

        // Gone again or no longer the player's: whoever joins is told of anew. In Seen: the engine tells every resident once more
        // after Ready.
        CharacterId[] batch = [.. asked.Where(id => engine.Body(id) is { Player: true } body && !(body.Lasting is long known && world.Seen.Contains(known)))];
        if (batch.Length > 0) Import(engine, batch, raise: true);

        // One who was read before and is met only now: a woman can still lack her number or her values (4.5), a child its inheritance.
        foreach (CharacterId id in asked)
        {
            if (engine.Body(id) is not { Lasting: long known }) continue;

            FillPregnancy(engine, known);
            InheritLater(known);
        }
    }

    // ---- the four passes (5.2) ---------------------------------------------------------------------------------------------------

    private List<Entry> Import(IGrowthWorld engine, IReadOnlyList<CharacterId> ids, bool raise)
    {
        // The engine's Lua host writes keys of the form slot:generation, which are new in every world (5.5).
        bool luaHost = world.ImportEngine?.SaveFolder is { Length: > 0 } folder && File.Exists(Path.Combine(folder, SaveFolder.ModEnvironmentName));

        // 1: a person of everybody, also of an animal and of one that is not read: every character of the player's is one (6.5).
        var batch = new List<Entry>();
        foreach (CharacterId id in ids)
        {
            if (engine.Body(id) is not { } body) continue;

            try
            {
                long lasting = engine.Lasting(id);
                world.People.Touch(id);
                batch.Add(new Entry(id, lasting, body));
            }
            catch (Exception e)
            {
                Fail(body.Name, e);
            }
        }

        batch.Sort(static (a, b) => a.Lasting.CompareTo(b.Lasting));
        var foreign = new List<ForeignCharacter>();
        foreach (Entry entry in batch)
        {
            // Whether keys were found or not, and also when it is passed over: a body file could bring another person's keys later.
            // Choice: an animal is marked too, or every sweep would ask for it again; 5.1 only says that it is not read.
            world.Seen.Add(entry.Lasting);
            IReadOnlyCollection<PersonId> keys = [];
            try
            {
                if (MayRead(entry.Body, entry.Lasting) && world.LookEngine?.Look(entry.Id)?.Record is { } look && LegacyKeys.Any(look))
                {
                    keys = ForeignKeys.KeysOf(look, luaHost);
                    entry.Look = look;
                }
            }
            catch (Exception e)
            {
                Fail(entry.Body.Name, e);
            }

            foreign.Add(new ForeignCharacter(entry.Lasting, world.ImportEngine?.HandOf(entry.Id), keys));
        }

        world.Touch();
        if (batch.All(static entry => entry.Look is null))
        {
            // Nobody has keys. A parent of somebody on record may still have come: 6.3 asks each batch.
            ForeignKeys.Identify(world, foreign);
            ForeignKeys.SetParents(world, foreign);
            foreach (Entry entry in batch) TellDead(entry);
            return batch;
        }

        ForeignKeys.Identify(world, foreign);                                               // 2
        foreach (Entry entry in batch)                                                      // 3
        {
            if (entry.Look is not { } look) continue;

            try
            {
                Read(entry, look, luaHost);
                if (!_firstTold)
                {
                    _firstTold = true;
                    world.Log($"first import: {entry.Body.Name}");
                }
            }
            catch (Exception e)
            {
                Drop(entry);
                Fail(entry.Body.Name, e);
            }
        }

        ParentCounts parents = ForeignKeys.SetParents(world, foreign);                      // 4
        foreach (Entry entry in batch) TellDead(entry);
        Tell(batch, parents);
        world.Touch();
        if (raise) Raise(batch);
        foreach (Entry entry in batch)
        {
            if (entry.Child is { } made) world.Guard("the completion of an import", () => Complete(made));
            FillPregnancy(engine, entry.Lasting);
        }

        return batch;
    }

    private void Raise(List<Entry> batch)
    {
        foreach (Entry entry in batch)
        {
            // A handler's error is not the import's: what was read stays.
            if (entry.Child is { Phase: Phase.Growing } growing) world.Guard("an imported child", () => world.Events.RaiseTagged(growing));
            if (entry.Child is { Phase: Phase.Held } held) world.Guard("an imported child", () => world.Events.RaiseHeld(held));
        }
    }

    /// <summary>Whether its keys are to be read (5.1). In creation a body file can carry another person's keys.</summary>
    private bool MayRead(in GrowthBody body, long? lasting) => body is { Humanoid: true, InCreation: false }
        && !(lasting is long id && (world.Children.ContainsKey(id) || world.Women.ContainsKey(id) || world.Genes.ContainsKey(id)));

    // Choice: the error with its type before it, as the mod's other lines of an error have it.
    private void Fail(string name, Exception e) => world.Log($"import failed: {name}: {e.GetType().Name}: {e.Message.ReplaceLineEndings(" ")}");

    /// <summary>The half-made entries of a character whose import threw. Its person stays, and it counts as seen.</summary>
    private void Drop(Entry entry)
    {
        world.Growth.Forget(entry.Lasting);
        world.Children.Remove(entry.Lasting);
        world.Women.Remove(entry.Lasting);
        world.Genes.Remove(entry.Lasting);
        world.Families.Remove(entry.Lasting);
        (entry.Child, entry.Failed) = (null, true);
    }

    /// <summary>
    /// The engine reports no death for a body that was dead already when it was loaded: it is queued as one, and step 3 handles it.
    /// A dead woman's pregnancy ends here (design/conception.md 2.6), like any other whose mother has died.
    /// </summary>
    private void TellDead(Entry entry)
    {
        if (!entry.Body.Dead) return;

        world.NoteDead(entry.Lasting);
        if (world.Women.GetValueOrDefault(entry.Lasting) is { } woman) world.Guard("the end of a pregnancy", () => world.Conception.EndPregnancy(woman, PregnancyEnd.MotherDied));
    }

    /// <summary>The line <c>import:</c>, for a batch with at least one key (6.3).
    /// Choice: "characters" counts those whose keys were read, and "grown" those who got <see cref="Genes"/> or a grown <see cref="Child"/>.</summary>
    private void Tell(List<Entry> batch, ParentCounts parents)
    {
        int characters = 0, growing = 0, held = 0, grown = 0, pregnant = 0;
        foreach (Entry entry in batch)
        {
            if (entry.Look is null || entry.Failed) continue;

            characters++;
            if (entry.Child?.Phase == Phase.Growing) growing++;
            else if (entry.Child?.Phase == Phase.Held) held++;
            else if (entry.Child is not null || world.Genes.ContainsKey(entry.Lasting)) grown++;
            if (world.Women.GetValueOrDefault(entry.Lasting)?.Pregnancy is not null) pregnant++;
        }

        world.Log($"import: {characters} characters, {growing} growing, {held} held, {grown} grown, {pregnant} pregnant, "
            + $"parents {parents.ByHandle} by handle, {parents.ByName} by name, {parents.Unidentified} unidentified");
    }

    // ---- one character: the phase (5.3) and the tables (5.4) ---------------------------------------------------------------------

    private void Read(Entry entry, FcsRecord look, bool luaHost)
    {
        Person person = world.People.Find(entry.Lasting) ?? throw new InvalidOperationException("no person");
        Families(entry.Lasting, look, luaHost);
        ReadChild(entry, look, person);
        Mother(entry, look, luaHost);

        // Lineage: who the parents are is pass 4's.
        if (ForeignKeys.Ancestry(LegacyKeys.Text(look, "CKBloodlinesAncestry"), luaHost) is { } known) person.Known = known;
        person.FatherText = Known(LegacyKeys.Text(look, "CKBloodlinesParentFatherName")) ?? person.FatherText;
        person.MotherText = Known(LegacyKeys.Text(look, "CKBloodlinesParentMotherName")) ?? person.MotherText;
    }

    private static string? Known(string? name) => name is null or "" or "unknown" ? null : name;

    private void ReadChild(Entry entry, FcsRecord look, Person person)
    {
        GrowthBody body = entry.Body;
        if (LegacyKeys.Number(look, "CKBloodlinesBirthDay") is double born) person.BornDay = born;

        RaceEntry? race = world.Races.ByChildRace(body.RaceId);
        if (Made(entry.Lasting, body, look) is not { } child)
        {
            // 5.3, the row of one who is grown and in an adult race.
            if (race is null && LegacyKeys.Flag(look, "GrowthMature")) WriteGenes(entry.Lasting, look, body, world.Races.ByAdultRace(body.RaceId));
            return;
        }

        Phase phase = child.Phase;
        world.Children.Add(entry.Lasting, child);
        entry.Child = child;
        bool linked = world.Families.GetValueOrDefault(entry.Lasting) is { } marks && (marks.Done || marks.LinkedParents.Count > 0);
        child.Set(ChildFlags.LinkedInKenshi, linked && phase == Phase.Growing && !child.Has(ChildFlags.Inherited) && child.Goal.Count == 0);

        // Drawn before its import, by these keys or by an earlier version without them: what they leave open was rolled then, and its look shows it (answer 217;
        // V225). Not for a grown child, whose finished body no target is ever rolled for.
        if (phase != Phase.Grown) StrangerMarks.GiveOpen(look.Floats, child);

        world.Growth.Adopt(child);
        if (phase == Phase.Held && TagOf(look) is not null)
        {
            // Both at once: the ramp is in its stats and body parts and has to come out, as the original's removal of the tag does.
            // Choice: the line's text.
            world.Log($"import of {body.Name}: held in Early Childhood and growing at once; the growth is taken out");
            world.Growth.Stop(child);
        }

        if (phase != Phase.Grown) return;

        if (!child.Has(ChildFlags.SwapFailed)) child.GrownBy = KeptBy(child, body, race!);
        if (child.GrownBy == GrownBy.None) WriteGenes(entry.Lasting, look, body, race);
    }

    /// <summary>The race a growing child was tagged for. Choice: an empty race key counts as none; no race has that id.</summary>
    private static string? TagOf(FcsRecord look) => LegacyKeys.Text(look, "GrowthRaceKey") is { Length: > 0 } key ? key : null;

    /// <summary>The child these keys make: its phase by the first row of 5.3 that applies, and what the tables of 5.4 say of it, but its rule values. Null: no
    /// child. It writes nothing but the new object, for the drawing before the meeting asks it too (<see cref="Shown"/>).</summary>
    private Child? Made(long lasting, in GrowthBody body, FcsRecord look)
    {
        string? tag = TagOf(look);
        bool active = LegacyKeys.Flag(look, "CKBloodlinesActive");

        // 5.3, the first row that applies.
        Phase phase;
        if (active) phase = Phase.Held;
        else if (tag is not null) phase = Phase.Growing;
        else if (world.Races.ByChildRace(body.RaceId) is null) return null;
        else if (LegacyKeys.Flag(look, "GrowthMature")) phase = Phase.Grown;
        else if (LegacyKeys.Flag(look, "CKBloodlinesReleased")) phase = Phase.Growing;
        else return null;

        var child = new Child(lasting)
        {
            Phase = phase, TemplateId = body.TemplateId, Female = body.Female, RaceKey = active ? body.RaceId : tag ?? body.RaceId,
        };
        child.Model.FromImport = true;
        Childhood(child, look, LegacyKeys.Number(look, "CKBloodlinesBirthDay"));

        // Choice: without the tag the growth keys are what an earlier growth left behind, and they are read for a grown child alone,
        // whose targets go into its Genes: a released child is to have empty targets, a held one is rolled by 5.7.
        if (tag is not null || phase == Phase.Grown) GrowthKeys(child, look, tag is not null);

        // Its fixed sliders are newborn values although no mark says so (design/look.md 2.1). The model asks the same when it first
        // sees the child, by FromImport, which is not saved: a save made in the pause before that step has the mark by this line.
        if (child.Has(ChildFlags.Released) || (child.Phase == Phase.Held && child.Has(ChildFlags.Preset))
            || world.Races.ByNewbornTemplate(child.TemplateId) is { Preset: not null })
            child.Model.PresetSeen = true;
        return child;
    }

    /// <summary>"Marked grown, but still a child" (5.3; answer 194; V74 c, V118): a Kenshi save does not say why, so its body does.</summary>
    private GrownBy KeptBy(Child child, GrowthBody body, RaceEntry race)
    {
        if (world.Growth.OverrideOf(child.TemplateId) is { Full: true }) return GrownBy.Mark;

        // The same test as the retry's: a race that does not change leaves nothing to decide.
        if (!race.Growth.SwapOnMaturity || race.Growth.AdultRaceName.Length == 0) return GrownBy.None;

        double? t0 = Growth.Estimate(race.Growth, child.Rule, body.Female);
        if (t0 >= KeptBelow) return GrownBy.None;

        string share = t0 is double measured ? measured.ToString("F3", CultureInfo.InvariantCulture) : "none";
        world.Log($"import keeps a child: {body.Name}, marked grown in Kenshi, estimate {share}");
        return GrownBy.KenshiMark;
    }

    /// <summary>The table "Growth". The rule values are copied by <c>Growth.Adopt</c>.</summary>
    /// <param name="tagged">It carries the tag of a growing child. Choice: a grown child has no clock and no start values in this mod
    /// (design/growth.md 3.7, step 4), so of those keys nothing is read for it; the original takes them away at maturity too.</param>
    private static void GrowthKeys(Child child, FcsRecord look, bool tagged)
    {
        if (tagged)
        {
            child.GrowthBornDay = LegacyKeys.Number(look, "GrowthBirthDay");
            child.LastGrowthDay = LegacyKeys.Number(look, "GrowthLastCheckedDay") is >= 0 and var last ? last : null;
            child.GrowthDaysOverride = Positive(LegacyKeys.Number(look, "GrowthDebugDays"));

            // Without a birth day growth tags the child again, with the targets it has and starts of its own.
            if (child.GrowthBornDay is not null) Copy(look, "GrowthStart_", child.Start);
        }

        Copy(look, "GrowthTarget_", child.Target);
        foreach ((string group, double multiplier) in LegacyKeys.Numbers(look, "GrowthMult_"))
        {
            if (multiplier > 0) child.Stats[group] = (float)multiplier;
        }

        child.Set(ChildFlags.SwapFailed, child.Phase == Phase.Grown && LegacyKeys.Flag(look, "GrowthSwapFailed"));
    }

    /// <summary>The table "Hold, inheritance, follow".</summary>
    private void Childhood(Child child, FcsRecord look, double? born)
    {
        bool held = child.Phase == Phase.Held, follow = LegacyKeys.Flag(look, "CKBloodlinesFollow");
        child.HoldBornDay = born ?? (held ? world.Clock.Day : null);
        if (held)
        {
            child.HoldDaysOverride = Positive(LegacyKeys.Number(look, "CKBloodlinesDebugDays"));
            child.LastHoldDay = LegacyKeys.Number(look, "CKBloodlinesLastGrowthDay");
        }

        child.HoldStatMult = (float?)Positive(LegacyKeys.Number(look, "CKBloodlinesStatMult"));
        child.ReleaseDay = LegacyKeys.Number(look, "CKBloodlinesReleaseDay");
        child.FollowStartProgress = follow ? (float?)LegacyKeys.Number(look, "CKBloodlinesFollowF0") : null;
        child.LastFollowDay = LegacyKeys.Number(look, "CKBloodlinesFollowLast");

        bool preset = LegacyKeys.Flag(look, "CKBloodlinesPreset"), goals = LegacyKeys.Flag(look, "CKBloodlinesHasGoalpost");
        child.Set(ChildFlags.Released, !held && (preset || follow || LegacyKeys.Flag(look, "CKBloodlinesReleased")));
        child.Set(ChildFlags.Preset, held && preset);
        child.Set(ChildFlags.FollowFinal, LegacyKeys.Flag(look, "CKBloodlinesFollowFinal"));
        if (!held || goals) Copy(look, "CKBloodlinesAdult_", child.Goal);
        child.Set(ChildFlags.Inherited, goals || child.Goal.Count > 0 || LegacyKeys.Flag(look, "CKBloodlinesStatsInherited"));
        Copy(look, "CKBloodlinesStatBonus_", child.StatBonus);
    }

    /// <summary>What keeps a grown character from being tagged or held again, also when it is empty (5.3, 5.4). No skin state: it keeps
    /// the face it has (answer 96), so of the fields that count only with one just the sex is filled.</summary>
    /// <param name="race">The entry whose growth list says which goals are static; null: no goal is taken.</param>
    private void WriteGenes(long lasting, FcsRecord look, GrowthBody body, RaceEntry? race)
    {
        var genes = new Genes(lasting) { Female = body.Female };
        Copy(look, "GrowthTarget_", genes.Targets);
        if (race is not null)
        {
            foreach ((string name, double goal) in LegacyKeys.Numbers(look, "CKBloodlinesAdult_"))
            {
                if (!race.Grows(name, body.Female)) genes.Targets.TryAdd(name, (float)goal);
            }
        }

        Copy(look, "CKBloodlinesStatBonus_", genes.StatBonus);
        world.Genes.Add(lasting, genes);
    }

    /// <summary>The table "Mother".</summary>
    private void Mother(Entry entry, FcsRecord look, bool luaHost)
    {
        double? Of(string name) => LegacyKeys.Number(look, "CKBloodlines" + name);

        double? offset = Of("FertilityOffset"), due = Of("DueDay"), conceived = Of("ConceptionDay"), cooldown = Of("NextConceptionDay"),
            children = Of("ChildCount"), stomach = Of("StomachOriginal"), waist = Of("Orig_Waist"), posture = Of("Orig_Posture"),
            recover = Of("SlowRecoverFrom"), recoverDay = Of("SlowRecoverDay");

        // Choice: "any key of this table" is any that is imported and can be read; a father's keys without a due day are left-overs,
        // and those of the original's speed change alone say nothing of a cycle.
        if ((offset ?? due ?? conceived ?? cooldown ?? children ?? stomach ?? waist ?? posture ?? recover ?? recoverDay) is null) return;

        var woman = new Cycle(entry.Lasting) { Offset = offset, CooldownEnd = cooldown, ChildCount = (int)Math.Clamp(children ?? 0, 0, int.MaxValue) };
        world.Women.Add(entry.Lasting, woman);
        if (due is double dueDay)
        {
            if (conceived is not double day || day >= dueDay)
            {
                conceived = dueDay - ConceptionMath.Term(world.Settings.HoldDays);

                // Choice: the line's text; 5.4 says "one log line".
                world.Log(string.Create(CultureInfo.InvariantCulture,
                    $"import of {entry.Body.Name}: no day of conception before the due day {dueDay:0.##}; {conceived:0.##} is taken"));
            }

            woman.Pregnancy = new Pregnancy
            {
                DueDay = dueDay, ConceptionDay = conceived.Value, OwnStomach = (float?)stomach, OwnWaist = (float?)waist, OwnPosture = (float?)posture,
            };
            Expectant(woman.Pregnancy, entry, look, luaHost);
        }
        else if (recover is > 0 and < 1 && recoverDay is not null)
        {
            (woman.RecoverFrom, woman.RecoverDay) = ((float)recover.Value, recoverDay);
        }

        // Old news: a window that is open already gets no notice.
        if (offset is double shift && ConceptionMath.Window(world.Clock.Day, shift, world.Settings.CycleDays, world.Settings.WindowDays) is { Open: true } window)
            (woman.NoticedWindow, woman.NoticedTrying) = (window.Number, window.Number);
    }

    /// <summary>What a pregnancy's keys hold of the father, and his person.</summary>
    private void Expectant(Pregnancy pregnancy, Entry entry, FcsRecord look, bool luaHost)
    {
        ParentValues father = pregnancy.FatherValues;
        string? name = LegacyKeys.Text(look, Father + "Name") is { Length: > 0 } text ? text : null;
        string? race = LegacyKeys.Text(look, Father + "Race") is { Length: > 0 } id ? id : null;
        father.Name = name ?? "unknown";
        father.RaceId = race ?? entry.Body.RaceId;
        Copy(look, Father + "Slider_", father.Floats);
        foreach ((string key, string slider) in new[] { ("HairColour", "Hair Colour"), ("HairSaturation", "Hair Saturation"), ("HairBrightness", "Hair Brightness") })
        {
            if (LegacyKeys.Number(look, Father + key) is double value) father.Floats[slider] = (float)value;
        }

        if (LegacyKeys.Number(look, Father + "SkinX") is double x && LegacyKeys.Number(look, Father + "SkinY") is double y
            && LegacyKeys.Number(look, Father + "SkinZ") is double z)
            father.Skin = new System.Numerics.Vector3((float)x, (float)y, (float)z);
        for (int i = 0; i < StatNames.Count; i++)
        {
            if (LegacyKeys.Number(look, Father + "Stat_" + StatNames.All[i]) is double stat) father.Stats[i] = (float)stat;
        }

        if (ForeignKeys.Key(LegacyKeys.Text(look, Father + "Key"), luaHost) is not { } foreign) return;

        PersonId who = world.People.Resolve(foreign);
        (pregnancy.Father, father.Who) = (who, who);
        if (world.People.Find(who) is not { } person)
        {
            person = new Person(who) { Name = name ?? "", Female = false, RaceKey = race };
            world.People.Table.Add(who, person);
        }

        if (person is { Father: null, Mother: null, Known: null or { Count: 0 } }
            && ForeignKeys.Ancestry(LegacyKeys.Text(look, Father + "Ancestry"), luaHost) is { } ancestors)
            person.Known = ancestors;
    }

    /// <summary>The marks of the table "Lineage and families" that a start family left.</summary>
    private void Families(long lasting, FcsRecord look, bool luaHost)
    {
        var marks = new FamilyMarks { Done = LegacyKeys.Flag(look, "CKStartFamilyDone") };
        foreach (string piece in (LegacyKeys.Text(look, "CKStartFamilyLinked") ?? "").Split(';'))
        {
            if (ForeignKeys.Key(piece, luaHost) is { } parent) marks.LinkedParents.Add(world.People.Resolve(parent));
        }

        marks.LinkedKids.UnionWith((LegacyKeys.Text(look, "CKStartFamilyKidsLinked") ?? "").Split(';', StringSplitOptions.RemoveEmptyEntries));
        if (marks.Done || marks.LinkedParents.Count > 0 || marks.LinkedKids.Count > 0) world.Families[lasting] = marks;
    }

    private static double? Positive(double? value) => value is > 0 ? value : null;

    private static void Copy(FcsRecord look, string prefix, Dictionary<string, float> into)
    {
        foreach ((string name, double value) in LegacyKeys.Numbers(look, prefix)) into[name] = (float)value;
    }
}
