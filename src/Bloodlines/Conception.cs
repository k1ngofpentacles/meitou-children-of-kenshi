using System.Collections.Immutable;
using System.Globalization;
using Meitou.Data.Fcs;
using Meitou.Simulation;
using Meitou.Simulation.Dialogue;
using Meitou.Simulation.Locks;

namespace MeitouChildrenOfKenshi;

/// <summary>
/// From fertility to a conception, and the end of a pregnancy (design/conception.md 3.1, 3.3 to 3.5, 3.7 and 4.2): the list of the
/// player's women, their fertile window with its line, the hours a couple shares a bed with the draw of each, what a conception keeps
/// of both parents, the miscarriage and the death of the mother; the late slowdown is <see cref="Slowdown"/>'s and the birth itself <see cref="Birth"/>'s. It looks every 40 ticks, because a wound, a bed or the
/// room in the faction changes within an hour. A beat in which nothing happens allocates nothing and raises no revision.
/// </summary>
public sealed class Conception(CokWorld world)
{
    /// <summary>How long the count of shared hours stands still during a break before it starts anew, in game hours (answer 110).</summary>
    public const double Grace = 1;

    /// <summary>The period of the step, the original's own (4.1), and the tick of it in which this area works; any would do.</summary>
    internal const int BeatTicks = 40, BeatPhase = 23;

    /// <summary>The most hours one look draws; when the clock jumps, the rest follows at the next ones.</summary>
    private const int MostHours = 4;

    /// <summary>Choice: where <c>cok-odds conception</c> stops counting, for a table of chances that ends in 0. No text names an end.</summary>
    private const int MostOddsHours = 100;

    private World? _engine;
    private readonly Slowdown _slowdown = new(world);

    // The women the step looks at, by lasting id. In memory only, as are the characters told of and not looked at yet.
    private readonly List<Cycle> _active = [];
    private readonly List<(CharacterId Id, bool AtReady)> _queue = [];
    private readonly HashSet<CharacterId> _queued = [];
    private readonly List<CharacterId> _scratch = [];
    private bool _stepTold, _speechTold, _drawTold;

    /// <summary>The living women of the player's who are in the world, in ascending order of lasting id.</summary>
    public IReadOnlyList<Cycle> Active => _active;

    /// <summary>The engine's world, handed in by <c>CokSystem</c> at each call into the mod, as that of <see cref="Eligibility"/> is.</summary>
    internal void Bind(World engine) => _engine = engine;

    // ---- the active list (4.2) -----------------------------------------------------------------------------------------------------

    /// <summary>The world became ready, or was started afresh: everybody of the player's is looked at in the first step.</summary>
    internal void Ready()
    {
        // Choice: the speed caps go with the list, which is empty after a load. After a restart in the same world a woman who left while the
        // mod was paused would else keep hers until the next load, because nobody looks at her any more; design/conception.md 3.6 names
        // only the leaving of the list. Whoever is still there gets hers again at the next beat.
        foreach (Cycle cycle in _active)
        {
            _slowdown.TakeOff(_engine, cycle);
            cycle.Id = CharacterId.None;
        }

        _active.Clear();
        _queue.Clear();
        _queued.Clear();
        (_stepTold, _speechTold, _drawTold) = (false, false, false);
        _slowdown.Ready();
        QueueAll(atReady: true);

        // Choice: only for a mother who is known to be dead already, whose pregnancy an earlier version of the mod left standing: no
        // Died will come for her. design/conception.md 3.7 has Ready do it for every dead body and mark the person dead itself; here a
        // body found dead at a load is told as a death in the first step (CokWorld.Start), and that ends the pregnancy (record CH-137).
        foreach (Cycle woman in world.Women.Values.Where(static woman => woman.Pregnancy is not null).OrderBy(static woman => woman.Lasting).ToList())
        {
            if (world.People.Find(woman.Lasting) is { Dead: true }) world.Guard("the end of a pregnancy", () => EndPregnancy(woman, PregnancyEnd.MotherDied));
        }
    }

    /// <summary>A character that was loaded, joined, left or came of age; from an observer, so it is only noted.</summary>
    internal void Queue(CharacterId id) => Queue(id, atReady: false);

    private void Queue(CharacterId id, bool atReady)
    {
        if (!world.ReadyTold || world.Suspended is not null || id.IsNone) return;

        // The first notice stands: a resident is told as loaded too, after Ready has queued it.
        if (_queued.Add(id)) _queue.Add((id, atReady));
    }

    private void QueueAll(bool atReady)
    {
        if (world.Growth.Engine is not { } engine) return;

        _scratch.Clear();
        engine.PlayerCharacters(_scratch);
        foreach (CharacterId id in _scratch) Queue(id, atReady);
    }

    /// <summary>Step 3's part, after the deaths and the bodies that left: the list is brought up to date.</summary>
    internal void Track()
    {
        if (world.Growth.Engine is not { } engine) return;

        if (_queue.Count > 0)
        {
            foreach ((CharacterId id, bool atReady) in _queue)
            {
                try
                {
                    Consider(engine, id, atReady);
                }
                catch (Exception e)
                {
                    // One character's error skips that character; the sweep meets it again.
                    world.Failed("the list of women", e);
                }
            }

            _queue.Clear();
            _queued.Clear();
        }

        if (engine.Tick % Growth.SweepTicks != 0) return;

        // The slow sweep, for what no observer tells: a changed race or sex, or a character a script put into the squad. Whoever it finds
        // is looked at in the next step, because the import has to come first: it passes over a character that has a Cycle.
        for (int i = _active.Count - 1; i >= 0; i--)
        {
            if (!IsWoman(engine, _active[i].Id)) Off(_active[i], "no longer a woman of the squad");
        }

        QueueAll(atReady: false);
        world.Outside.Sweep();
    }

    /// <summary>
    /// The design's word "woman": a living player character, human, female, of an adult race.
    /// Choice: not while the editor of a new game is open, where she may still be made a man, a child or another race; the sweep finds
    /// her after it. The design names this for growth, the kept looks and the families, and not for this list.
    /// </summary>
    private bool IsWoman(IGrowthWorld engine, CharacterId id) =>
        engine.Body(id) is { Dead: false, Player: true, Humanoid: true, Female: true, InCreation: false } body && world.Races.ChildrenOf(body.RaceId) is not null;

    private void Consider(IGrowthWorld engine, CharacterId id, bool atReady)
    {
        if (!IsWoman(engine, id))
        {
            // She left the player, or is no woman any more.
            for (int i = 0; i < _active.Count; i++)
            {
                if (_active[i].Id != id) continue;

                Off(_active[i], "left");
                return;
            }

            return;
        }

        long lasting = engine.Lasting(id);
        if (!world.Women.TryGetValue(lasting, out Cycle? woman))
        {
            world.Women[lasting] = woman = new Cycle(lasting);
            world.Touch();
        }

        // Back before her child was born out there: the rules of home hold whole (design/conception.md 3.13).
        world.Outside.Over(woman);
        if (woman.Id == id) return;

        if (woman.Id.IsNone)
        {
            int at = 0;
            while (at < _active.Count && _active[at].Lasting < lasting) at++;
            _active.Insert(at, woman);
        }

        // The engine keeps no speed cap over a load, and none for a body made anew.
        (woman.Id, woman.CapSet) = (id, float.NaN);

        // Her window did not open just now for one who joined, came back or came of age inside it, so it is not told as news.
        if (!atReady && woman.Offset is { } offset) SeenOpen(woman, WindowOf(world.Clock.Day, offset));
    }

    /// <summary>She died (<c>Events.Died</c>): she comes off the list, and a pregnancy ends with her, also that of a woman who is not on it.</summary>
    internal void Died(long lasting)
    {
        Leave(lasting, "died");
        if (!world.Women.TryGetValue(lasting, out Cycle? woman)) return;

        // Her pregnancy can have ended in the ticks before, with its shape still on her: the dead keep that too (V218, point 5). Not a woman the
        // game keeps no more (Outside.LookForGone), who is told as dead and has no body.
        // Choice: not after a save in the very tick of her death. That save has neither the step nor a pregnancy to work it out from, and the
        // load takes the shape off her body; V214, point 3 has that save for one who died pregnant, and no text names it for this one.
        if (PregnancyShape.Drawn(woman) is int step && world.Growth.Engine is { } engine && engine.Body(engine.Find(lasting)) is { Dead: true })
        {
            woman.DiedAtStep = step;
            world.Touch();
        }

        EndPregnancy(woman, PregnancyEnd.MotherDied);
    }

    /// <summary>She died or left the world; nothing when she is not on the list.</summary>
    internal void Leave(long lasting, string reason)
    {
        if (_active.Find(cycle => cycle.Lasting == lasting) is { } woman) Off(woman, reason);
    }

    /// <summary>Her <see cref="Cycle"/> stays in <c>Women</c>, a pregnancy with it, which goes on out there when she is not the player's any more
    /// (<see cref="Outside.Left"/>).</summary>
    private void Off(Cycle woman, string reason)
    {
        Drop(woman, reason);
        _slowdown.TakeOff(_engine, woman);
        if (woman.NoRoomSince is not null)
        {
            // Her leaving frees a place, and nobody asks for room while she is away: she is warned anew when she is back.
            woman.NoRoomSince = null;
            if (woman.Waiting == Waiting.Faction) woman.Waiting = Waiting.None;
            world.Touch();
        }

        woman.Id = CharacterId.None;
        _active.Remove(woman);
        world.Outside.Left(woman);
    }

    /// <summary><c>cok-forget</c>: her <see cref="Cycle"/> is thrown away, so nothing of it is ended or told.</summary>
    internal void Forget(long lasting)
    {
        _active.RemoveAll(cycle => cycle.Lasting == lasting);
        world.Outside.Forget(lasting);
    }

    /// <summary>What steers the step and is not in the save (design/state.md 2.3): who is on the list, who waits to be looked at, and
    /// when each couple was last looked at.</summary>
    internal void AddTo(ref StateHasher hasher)
    {
        hasher.Add(_queue.Count);
        foreach ((CharacterId id, bool atReady) in _queue)
        {
            hasher.Add(id);
            hasher.Add(atReady);
        }

        hasher.Add(_active.Count);
        foreach (Cycle woman in _active)
        {
            hasher.Add(woman.Lasting);
            hasher.Add(woman.Id);
            if (woman.Session is { } session) hasher.Add(session.LastHour);
        }
    }

    // ---- the step (3.1) ------------------------------------------------------------------------------------------------------------

    /// <summary>Bloodlines' first part of step 4: at each beat every woman once, in ascending order of lasting id.</summary>
    internal void Step()
    {
        if (_engine is { } engine && engine.Beat(BeatTicks, BeatPhase)) Beat(engine);
    }

    internal void Beat(World engine)
    {
        if (!_stepTold && _active.Count > 0)
        {
            _stepTold = true;
            world.Log($"first conception step: {_active.Count} women");
        }

        double now = world.Clock.Day, hour = world.Clock.Hour;
        for (int i = 0; i < _active.Count; i++)
        {
            try
            {
                Turn(engine, _active[i], now, hour);
            }
            catch (Exception e)
            {
                world.Failed("the conception step of a woman", e);
            }
        }
    }

    /// <summary>One woman's turn; the numbers are those of the design's steps.</summary>
    private void Turn(World engine, Cycle woman, double now, double hour)
    {
        // 1 and 2: whoever fails here is left as she is; the list is brought up to date by the tracking. A race whose file is missing lets
        // a pregnancy stand still.
        if (!engine.Characters.TryResolveNext(woman.Id, out int slot) || !engine.Characters.Next[slot].Alive
            || engine.Characters.Cold(slot) is not { IsPlayer: true, DiedTick: < 0, Race: { } race } her
            || world.Races.ChildrenOf(race.StringId) is null || CokSystem.RecordOf(her) is null)
            return;

        // 3: before 4, which takes her factor of this moment over into the recovery.
        _slowdown.Update(engine, slot, her, woman, now);

        // 4: the miscarriage, also on the due day and while a birth is held up; then the warning of a full faction, and the birth, which goes
        // by what the warning has just found. In every case a pregnant woman's turn ends here.
        if (woman.Pregnancy is { } pregnancy)
        {
            if (Miscarries(her))
            {
                EndPregnancy(woman, PregnancyEnd.Miscarriage);
                return;
            }

            if (now >= pregnancy.DueDay - Birth.WarnDays) world.Birth.Watch(woman, her, now);
            if (now >= pregnancy.DueDay) world.Birth.Try(woman, slot, her, now);
            return;
        }

        // 4b: with the family features off (answer 108) there is no cycle, no window, no line and no session. What is saved stays.
        SettingsSnapshot settings = world.Settings;
        if (!settings.FamilyFeatures)
        {
            Drop(woman, "family features off");
            return;
        }

        // 5: rolled once in her life, also during a cooldown or at the most children.
        FertileWindow window;
        if (woman.Offset is { } offset) window = WindowOf(now, offset);
        else
        {
            woman.Offset = offset = world.Dice.Draw(woman.Lasting, DrawKind.FertilityOffset, 0) * settings.CycleDays;
            world.Touch();

            // A window she was first seen in did not open just now.
            window = WindowOf(now, offset);
            SeenOpen(woman, window);
        }

        string? closed = woman.CooldownEnd is { } end && now < end ? "cooldown"                                              // 6
            : woman.ChildCount >= settings.MaxChildren ? "the most children"                                                 // 7
            : world.Aging.ChildBearing(woman.Lasting) <= 0 ? "past childbearing age"
            : !window.Open ? "window closed"                                                                                 // 8
            : null;
        if (closed is not null)
        {
            Drop(woman, closed);
            return;
        }

        // 9: the mark is set whether or not anybody shows a notice. A window that never closes does not open either.
        if (woman.NoticedWindow != window.Number && settings.WindowDays < settings.CycleDays)
        {
            woman.NoticedWindow = window.Number;
            world.Touch();
            world.Log(string.Create(CultureInfo.InvariantCulture, $"window: {her.Name} open, {window.DaysLeft:0.##} days, cycle {window.Number}"));
            world.Events.RaiseWindowOpened(woman.Lasting, window.DaysLeft);
        }

        SayFertile(engine, woman, her, window.Number, now, hour);                                                            // 10

        // 11: the setting stops pregnancies, not cycles.
        if (!settings.AutomaticPregnancy)
        {
            Drop(woman, "automatic pregnancy off");
            return;
        }

        CharacterId man = FindMan(engine, woman, her, now, out CharacterCold? him);                                          // 12
        Hours(engine, woman, her, man, him, window.Number, hour);
    }

    private FertileWindow WindowOf(double now, double offset) => ConceptionMath.Window(now, offset, world.Settings.CycleDays, world.Settings.WindowDays);

    /// <summary>Marks a window that is open already as told, without telling it.</summary>
    private void SeenOpen(Cycle woman, FertileWindow window)
    {
        if (!window.Open || woman.NoticedWindow == window.Number) return;

        woman.NoticedWindow = window.Number;
        world.Touch();
    }

    /// <summary>
    /// Ends the count of shared hours. The reason a man was refused goes in any case.
    /// Choice: the words of the reasons in the line; the design has only "break" and "another man".
    /// </summary>
    private void Drop(Cycle woman, string reason)
    {
        woman.Refusal = Verdict.Nothing;
        if (woman.Session is null) return;

        woman.Session = null;
        world.Touch();
        world.Log($"stopped trying: {NameOf(woman)}, {reason}");
    }

    private string NameOf(Cycle woman) => world.NameOf(woman.Lasting) is { Length: > 0 } name ? name : "#" + unchecked((ulong)woman.Lasting);

    // ---- the fertility line (3.3) ----------------------------------------------------------------------------------------------------

    /// <summary>Once per fertile window, as soon as nothing about her stands in the way; no man has to be near (answer 114).</summary>
    private void SayFertile(World engine, Cycle woman, CharacterCold her, long number, double now, double hour)
    {
        ImmutableArray<string> lines = world.Settings.FertilityLines;
        if (woman.AnnouncedCycle == number || lines.Length == 0 || world.Eligibility.HerSide(her, woman, now) != Block.None) return;

        woman.AnnouncedCycle = number;
        world.Touch();
        Say(engine, her, "fertile", lines, hour, n: 0);
    }

    /// <summary>One line of the list over her head, picked evenly; an empty list is silent.</summary>
    /// <param name="what">The word of the log line: <c>fertile</c>, <c>conceived</c> or <c>command</c>.</param>
    /// <param name="n">Keeps the pick of one hour apart from that of another kind of line in it: 0, 1 and 2 in the order of the words.</param>
    private void Say(World engine, CharacterCold her, string what, ImmutableArray<string> lines, double hour, int n)
    {
        if (lines.Length == 0) return;

        string line = Pick(lines, Ids.Of(her.LastingId), hour, n);
        Speak(engine, engine.LastingIds.Find(her.LastingId), her.Name, what, line, Spoken(line));
    }

    /// <summary>
    /// The line of whoever holds an infant that has got hungry (design/interface.md 3.11), in the same way. The pick is the infant's, so it does not
    /// depend on who holds it, and has the number 3 (V105).
    /// </summary>
    internal void SayHungry(CharacterId holder, long infant, ImmutableArray<string> lines)
    {
        if (lines.Length == 0 || _engine is not { } engine || world.Eligibility.Find(holder) is not { } cold) return;

        string line = Pick(lines, infant, world.Clock.Hour, n: 3);
        Speak(engine, holder, cold.Name, "hungry", line, Spoken(line));
    }

    /// <summary>A shipped line is spoken in the game's language, one of the player's own as it is written (design/interface.md 3.6).</summary>
    private string Spoken(string line) => ShippedLists.Lines.Contains(line) ? world.Host.Tr(line, []) : line;

    private string Pick(ImmutableArray<string> lines, long lasting, double hour, int n) =>
        lines[(int)(world.Dice.Draw(lasting, DrawKind.Line, (long)Math.Floor(hour), n) * lines.Length)];

    /// <param name="line">As the list has it, for the log.</param>
    /// <param name="shown">As it is spoken.</param>
    private void Speak(World engine, CharacterId who, string name, string what, string line, string shown)
    {
        if (!_speechTold)
        {
            _speechTold = true;
            world.Log($"first speech: {name}");
        }

        world.Log($"line: {name} {what} \"{line}\"");
        engine.SystemOf<DialogueSystem>()?.Say(engine, who, shown);
    }

    // ---- sharing a bed (3.4) ---------------------------------------------------------------------------------------------------------

    /// <summary>
    /// The first who may, in the order of entering, of those who lie in her bed (3.4.1); nobody when there is none. The first refusal
    /// of a grown man stays on <see cref="Cycle.Refusal"/> for the panel. A boy in his mother's bed is no candidate, so his refusal never shows.
    /// </summary>
    private CharacterId FindMan(World engine, Cycle woman, CharacterCold her, double now, out CharacterCold? him)
    {
        woman.Refusal = Verdict.Nothing;
        him = null;
        CharacterTable table = engine.Characters;
        if (her.InSomething != HeldState.Bed || her.InWhat is not { } where || engine.Fixtures.Find(where) is not { Capacity: >= 2 } bed
            || !FixtureRegistry.Holds(table, bed, woman.Id))
            return CharacterId.None;

        // By index: a foreach over the interface would allocate at every beat.
        IReadOnlyList<CharacterId> occupants = bed.Occupants;
        for (int i = 0; i < occupants.Count; i++)
        {
            CharacterId id = occupants[i];
            if (id == woman.Id || !FixtureRegistry.Holds(table, bed, id) || !table.TryResolveNext(id, out int slot) || table.Cold(slot) is not { } other) continue;

            Verdict verdict = world.Eligibility.Couple(her, other, woman, now, ignoreWindow: false);
            if (verdict.Block == Block.None)
            {
                him = other;
                return id;
            }

            if (woman.Refusal.Block == Block.None && other is { Appearance.Female: false, Race: { } race } && world.Races.ChildrenOf(race.StringId) is not null)
                woman.Refusal = verdict;
        }

        return CharacterId.None;
    }

    /// <summary>
    /// The count of the hours a couple has shared, and the draw of each full one (3.4.3). A break of up to <see cref="Grace"/> is
    /// forgiven when the same man comes back; after a longer one, and with another man after any, the count begins at the first hour.
    /// </summary>
    /// <param name="him">Null: nobody who may is with her.</param>
    private void Hours(World engine, Cycle woman, CharacterCold her, CharacterId man, CharacterCold? him, long number, double hour)
    {
        Session? session = woman.Session;
        if (session is not null)
        {
            // The clock was set back: the count moves with it, so that no time passes and none is lost. False after a load, where the
            // hour of the last look is not known.
            if (hour < session.LastHour)
            {
                double back = session.LastHour - hour;
                session.StartHour -= back;
                session.PausedAt -= back;
                world.Touch();
            }

            session.LastHour = hour;
        }

        if (him is null)
        {
            if (session is null) return;

            if (session.PausedAt is null)
            {
                session.PausedAt = hour;
                world.Touch();
                world.Log(string.Create(CultureInfo.InvariantCulture, $"pause: {her.Name} after {hour - session.StartHour:0.##} hours"));
            }

            if (hour - session.PausedAt > Grace)
            {
                // The reason the man beside her was refused is still true.
                Verdict refusal = woman.Refusal;
                Drop(woman, "break");
                woman.Refusal = refusal;
            }

            return;
        }

        long lasting = Ids.Of(him.LastingId.IsNone ? engine.LastingIds.GetOrGive(man) : him.LastingId);
        if (session?.PausedAt is { } paused)
        {
            if (hour - paused > Grace)
            {
                Drop(woman, "break");
                session = null;
            }
            else if (session.Father != PersonId.Of(lasting))
            {
                // By the person and not by the lasting id, which the session does not know after a load.
                Drop(woman, "another man");
                session = null;
            }
            else
            {
                session.StartHour += Math.Max(0, hour - paused);
                session.PausedAt = null;
                world.Touch();

                // Choice: the hours of this line and of "pause" are those shared so far; the design writes "<n> hours" for both.
                world.Log(string.Create(CultureInfo.InvariantCulture, $"resume: {her.Name}, {hour - session.StartHour:0.##} hours"));
            }
        }

        bool started = session is null;
        if (session is null)
        {
            woman.Session = session = new Session(PersonId.Of(lasting)) { StartHour = hour, FirstHour = (long)Math.Floor(hour), LastHour = hour, FatherLasting = lasting };
            world.Touch();
        }

        if (session.FatherLasting != lasting)
        {
            // Another man without a break between goes on with the first one's hours. After a load it is the same man, and nothing saved changes.
            session.FatherLasting = lasting;
            PersonId father = PersonId.Of(lasting);
            if (session.Father != father)
            {
                session.Father = father;
                world.Touch();
            }
        }

        woman.Refusal = Verdict.Nothing;
        if (started && woman.NoticedTrying != number)
        {
            woman.NoticedTrying = number;
            world.Touch();
            world.Log($"trying: {her.Name} with {him.Name}, bed {her.InWhat}");
            world.Events.RaiseTryingStarted(woman.Lasting, lasting);
        }

        int first = session.Rolled + 1;
        int last = (int)Math.Min(Math.Floor(hour - session.StartHour), session.Rolled + MostHours);
        for (int h = first; h <= last; h++)
        {
            // Set first: the hour is used up also when the conception fails with an error.
            session.Rolled = h;
            world.Touch();
            double chance = ConceptionMath.HourChance(world.Settings.HourlyChance, h) * world.Aging.ChildBearing(woman.Lasting);
            double roll = world.Dice.Draw(woman.Lasting, DrawKind.Conception, session.FirstHour + h);
            if (!_drawTold)
            {
                _drawTold = true;
                world.Log($"first draw: {her.Name}");
            }

            world.Log(string.Create(CultureInfo.InvariantCulture,
                $"draw: {her.Name} hour {h} chance {chance:0.######} roll {roll:0.######} {(roll < chance ? "yes" : "no")}"));
            if (!(roll < chance)) continue;

            Conceive(engine, woman, her, man, byCommand: false, session.FirstHour + h, n: 0);
            return;
        }
    }

    // ---- the conception (3.5) --------------------------------------------------------------------------------------------------------

    /// <summary>
    /// <c>cok-conceive</c>, after its tests: the conception now, whatever the switches for families and for pregnancies say, because the
    /// player asks for it by name. A woman who joined in this very step is not on record yet and gets her <see cref="Cycle"/> here.
    /// </summary>
    /// <param name="number">The command's number (<see cref="DiceHost.NextCommandNumber"/>).</param>
    internal void ConceiveByCommand(CharacterId her, CharacterId man, int number)
    {
        World engine = _engine ?? throw new InvalidOperationException("the engine's world is not there yet");
        CharacterCold cold = world.Eligibility.Find(her) ?? throw new InvalidOperationException("she is not in the world");
        long lasting = Ids.Of(engine.LastingIds.GetOrGive(her));
        if (!world.Women.TryGetValue(lasting, out Cycle? woman))
        {
            world.Women[lasting] = woman = new Cycle(lasting);
            world.Touch();
        }

        Conceive(engine, woman, cold, man, byCommand: true, (long)Math.Floor(world.Clock.Hour), number);
    }

    /// <summary>
    /// The conception. The caller has made the tests. Both parents are read here, once, and nothing that happens to either of them
    /// afterwards changes the child (answers 127 and 128); it is drawn from the number made here, so no reload changes it either (answer 134).
    /// </summary>
    /// <param name="index">With <paramref name="n"/> the key of the draw of the pregnancy's number.</param>
    private void Conceive(World engine, Cycle woman, CharacterCold her, CharacterId man, bool byCommand, long index, int n)
    {
        // His id first: the values name him by it.
        long father = Ids.Of(engine.LastingIds.GetOrGive(man));
        CharacterCold? him = world.Eligibility.Find(man);
        ParentValues? his = him is null ? null : ParentValues.Read(world, him), hers = ParentValues.Read(world, her);            // 1
        if (his is null || hers is null)
        {
            // Choice: the words. Tests 8 and 8b have refused such a couple, so nobody should see it.
            world.Log($"no conception: {her.Name} and {him?.Name ?? "nobody"}, no look record");
            return;
        }

        world.People.Touch(engine.LastingIds.Find(her.LastingId));                                                               // 2
        world.People.Touch(man);

        double now = world.Clock.Day, hour = world.Clock.Hour;
        SettingsSnapshot settings = world.Settings;
        FcsRecord? look = CokSystem.RecordOf(her);

        // Her body as it is now, which is put back at the end; not that of the kept look. While the shape of an earlier pregnancy has
        // not come off her record yet, the record has that shape and not hers.
        float? Own(string slider) => woman.OwnShape.TryGetValue(slider, out float own) || look?.Floats.TryGetValue(slider, out own) == true ? own : null;
        var pregnancy = woman.Pregnancy = new Pregnancy                                                                          // 3 and 4
        {
            ConceptionDay = now, DueDay = now + ConceptionMath.Term(settings.HoldDays), Father = PersonId.Of(father), FatherValues = his,
            OwnStomach = Own("Stomach"), OwnWaist = Own("Waist"), OwnPosture = Own("Posture"), MotherValues = hers,
            ChildSeed = world.Dice.Bits(woman.Lasting, DrawKind.ChildSeed, index, n),
        };
        ClearCourse(woman);                                                                                                      // 5
        woman.Refusal = Verdict.Nothing;
        world.Touch();

        Say(engine, her, byCommand ? "command" : "conceived", byCommand ? settings.ExplicitLines : settings.ConceptionLines, hour, byCommand ? 2 : 1);   // 6
        world.Log(string.Create(CultureInfo.InvariantCulture,                                                                    // 7
            $"conceived: {her.Name} by {him!.Name}, day {now:0.##}, due {pregnancy.DueDay:0.##}, command {(byCommand ? "true" : "false")}"));
        world.Events.RaiseConceived(woman.Lasting, PersonId.Of(father), byCommand);
    }

    /// <summary>What belongs to the hours before a pregnancy or to its birth begins anew, at its start and at its end.</summary>
    private static void ClearCourse(Cycle woman)
    {
        (woman.Session, woman.Waiting, woman.NoRoomSince) = (null, Waiting.None, null);
        (woman.NoticedWaiting, woman.BirthWarned) = (false, false);
    }

    // ---- the end of a pregnancy (3.7) ------------------------------------------------------------------------------------------------

    /// <summary>
    /// Chest and stomach both below the threshold, which can be read of both; exactly at it does not count, and 0 switches it off. The
    /// comparison is in <c>float</c>, as the flesh is: 0.35 as a <c>double</c> is a hair more than the same share of a body part.
    /// </summary>
    internal bool Miscarries(CharacterCold her)
    {
        float threshold = (float)world.Settings.MiscarriageThreshold;
        return Eligibility.Ratio(her.Medical, 1) < threshold && Eligibility.Ratio(her.Medical, 2) < threshold;
    }

    /// <summary>
    /// The end of a pregnancy, whatever the reason; nothing for a woman who has none. No child is counted here and no cooldown starts:
    /// that is the birth's.
    /// </summary>
    internal void EndPregnancy(Cycle woman, PregnancyEnd reason)
    {
        bool outside = woman.Outside;
        if (Close(woman, reason) is { } pregnancy) world.Events.RaisePregnancyEnded(woman.Lasting, pregnancy.Father, reason, outside);
    }

    /// <summary>The end without its event, which a birth raises when the child is there and a stillbirth when it has cost her what it does.
    /// Null when she had no pregnancy.</summary>
    internal Pregnancy? Close(Cycle woman, PregnancyEnd reason)
    {
        if (woman.Pregnancy is not { } pregnancy) return null;

        // Her own shape outlives the pregnancy until it is back on her look record. That of an imported woman may not be kept yet here,
        // because she can die before the look area has met her (design/look.md 2.2).
        PregnancyShape.Keep(woman);

        // Before the pregnancy goes and before anybody asks for a look: the dead keep the shape they died with (V214).
        if (reason == PregnancyEnd.MotherDied) woman.DiedAtStep = PregnancyShape.StepOn(woman, world.Clock.Day);

        _slowdown.End(_engine, woman, reason, world.Clock.Day);
        woman.Pregnancy = null;
        world.Outside.Over(woman);
        ClearCourse(woman);
        world.Touch();
        world.Log($"pregnancy ended: {NameOf(woman)} {Word(woman, reason)}");
        return pregnancy;
    }

    /// <summary>The speed cap she has in the engine, as a factor; null when she has none (<see cref="Slowdown.CapFactor"/>).</summary>
    internal double? CapFactor(CharacterId id) => _engine is { } engine ? Slowdown.CapFactor(engine, id) : null;

    private static string Word(Cycle woman, PregnancyEnd reason) => reason switch
    {
        PregnancyEnd.Birth => "birth",
        PregnancyEnd.Miscarriage => "miscarriage",
        PregnancyEnd.Cancelled => "cancelled",
        PregnancyEnd.MotherDied => "mother died",
        PregnancyEnd.MotherGone => "mother gone",
        PregnancyEnd.Stillbirth => "stillbirth " + (woman.StillbornFor == Waiting.Faction ? "faction" : "place"),
        _ => throw new ArgumentOutOfRangeException(nameof(reason), reason, null),
    };

    // ---- cok-odds conception (V91) ---------------------------------------------------------------------------------------------------

    /// <summary>
    /// The hour in which a couple that never leaves its bed conceives, by the table of chances in force.
    /// Choice: the draw is that hour, and the outcomes are its stretches 1 to 8 and 9 to 16, whose known shares are 41% and, with the
    /// first, 97% (design/conception.md 7.3); design/tests.md names the part without words or outcomes.
    /// </summary>
    internal static void AddOdds(OddsParts parts) => parts.Add("conception", "", static (call, dice) =>
    {
        ImmutableArray<double> chances = call.World.Settings.HourlyChance;
        return entity =>
        {
            for (int hour = 1; hour <= MostOddsHours; hour++)
            {
                if (dice.Draw(entity, DrawKind.Conception, hour) < ConceptionMath.HourChance(chances, hour))
                    return new OddsDraw(hour, hour <= 8 ? "hours 1-8" : hour <= 16 ? "hours 9-16" : "later");
            }

            return new OddsDraw(MostOddsHours, "never");
        };
    });
}
