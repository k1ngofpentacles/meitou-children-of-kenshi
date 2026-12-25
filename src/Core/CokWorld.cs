using Meitou.Simulation;

namespace MeitouChildrenOfKenshi;

/// <summary>How a world got its state (design/state.md 4.2). Not saved; written in the start line.</summary>
public enum WorldOrigin
{
    NewGame,

    /// <summary>A save with this mod's entry.</summary>
    Loaded,

    /// <summary>A Kenshi save, or a Meitou save never played with the mod: the import fills the tables.</summary>
    LoadedWithoutState,

    /// <summary>A world import whose state was taken over from the imported save.</summary>
    Recovered,

    WorldImportWithoutState,
}

/// <summary>Which setting governs a message (design/interface.md 3.8). <c>Suspended</c>, <c>Problem</c>, <c>Story</c> and
/// <c>OwnSquad</c> are always shown.</summary>
public enum NoticeKind
{
    Matured, Conceived, Miscarried, BornGirl, BornBoy, OwnSquad, BirthWaits, Released, WindowOpened, Trying, Problem, Story, Suspended,
}

/// <summary>The error <c>cok-throw</c> makes a part throw. A type of its own, because a failure is logged once per part and type: with a
/// common type the test throw would silence the first real error of that type in the same part for the rest of the world.</summary>
public sealed class CokTestThrow(string message) : Exception(message);

/// <summary>
/// C# events raised in the serial step (design/00-core.md). Choice: only the event this unit raises is here; each area adds its
/// own with its unit, because the argument types of most belong to units that are not built.
/// </summary>
public sealed class CokEvents
{
    /// <summary>A character with a lasting id died. Raised in step 3, in the order the deaths were told.</summary>
    public event Action<long>? Died;

    /// <summary>A person's name is no longer the one the family tree had (design/state.md 6.5). Raised by the people registry.
    /// Choice: the argument is the lasting id; the design lists the event without arguments.</summary>
    public event Action<long>? Renamed;

    /// <summary>A child entered growth (design/growth.md 3.2). Raised for NPC children too; a handler that must not act for them
    /// tests <c>Child.Npc</c>.</summary>
    public event Action<Child>? Tagged;

    /// <summary>Early Childhood began for a child, or the import brought one that is held (design/state.md 5.2, pass 4).</summary>
    public event Action<Child>? Held;

    /// <summary>A child comes of age, before the adult look: Bloodlines' follow makes its final write here (design/growth.md 3.7).</summary>
    public event Action<Child>? Maturing;

    /// <summary>A child has come of age; the <c>Child</c> is still in the table for its handlers.</summary>
    public event Action<Child>? Matured;

    /// <summary>A hold has ended and growth has begun (design/childhood.md 4.2).</summary>
    public event Action<Child>? Released;

    /// <summary>The whole number of a child's model years has risen (design/look.md 2.1): the lasting id and the years.</summary>
    public event Action<long, int>? YearPassed;

    /// <summary>A family member of the quest was handed over: its lasting id and the string id of its new faction (design/content.md 4.4,
    /// row 9, and 10).</summary>
    public event Action<long, string>? HandedOver;

    internal void RaiseHandedOver(long who, string factionId) => HandedOver?.Invoke(who, factionId);

    internal void RaiseYearPassed(long lasting, int years) => YearPassed?.Invoke(lasting, years);

    internal void RaiseReleased(Child child) => Released?.Invoke(child);

    internal void RaiseDied(long lasting) => Died?.Invoke(lasting);

    internal void RaiseTagged(Child child) => Tagged?.Invoke(child);

    internal void RaiseHeld(Child child) => Held?.Invoke(child);

    internal void RaiseMaturing(Child child) => Maturing?.Invoke(child);

    internal void RaiseMatured(Child child) => Matured?.Invoke(child);

    internal void RaiseRenamed(long lasting) => Renamed?.Invoke(lasting);
}

/// <summary>
/// The mod's state for one engine world (design/00-core.md, "The world object"; design/state.md 4): the tables, the clock, the
/// dice, and the lifecycle. A new game, a load, a quickload and a world import each make a new one. It holds no engine object: what
/// it needs of the world is handed in by <c>CokSystem</c>, so the same code runs in the offline program.
/// </summary>
public sealed class CokWorld
{
    /// <summary>The third reason for a suspension (design/state.md 4.4): nothing wrong in the data, but <c>Ready</c> threw.</summary>
    public const string ReadyFailed = "an error while the mod started";

    private readonly List<long> _deaths = [];
    private readonly List<(long Lasting, bool Dead)> _removed = [];
    private readonly HashSet<string> _logged = new(StringComparer.Ordinal);

    // The commands that change the world: noted in step 1, carried out in the next Slow, in the order given (design/tests.md 2.2).
    private readonly List<CommandCall> _notedStep4 = [];
    private readonly List<CommandCall> _notedStep3b = [];

    // Test throws asked by cok-throw, and what the parts of the step that is running were handed.
    private readonly HashSet<StepPart> _throwNext = [];
    private double _hours;
    private Action<string>? _post;
    private ICommandWorld? _engine;
    private Action<string>? _profile;

    // "cok <part>", as the engine's own report is to name the parts (design/tests.md 7.2); made once, so that a tick builds no text.
    private static readonly string[] ProfileNames = [.. Perf.PartNames.Select(name => "cok " + name)];

    private byte[]? _retained;
    private bool _readCalled;
    private bool _restartNoted;
    private StateWriteFaults? _nextFaults;

    // The saved bytes' hash is worked out again only when one of these has changed (design/state.md 2.3).
    private bool _hashKnown;
    private ulong _hashRevision;
    private double? _hashLastDay;
    private double? _hashLastHour;
    private bool _hashSuspended;
    private ulong _hashValue;

    // The hash of the snapshot in Settings, worked out when it is taken: the state hash then adds one number.
    private ulong _settingsHash;

    // The same for the registry in Races.
    private ulong _racesHash;

    /// <param name="worldSeed">Read at each draw: the engine sets a loaded world's seed after the system object is made.</param>
    public CokWorld(CokHost host, Func<ulong> worldSeed)
    {
        Host = host;
        People = new PeopleRegistry(this);
        Growth = new Growth(this);
        Childhood = new Childhood(this);
        Hold = new Hold(this);
        Follow = new Follow(this);
        Looks = new LookQueue(this);
        Notices = new Notices(this);
        KeptLooks = new KeptLooks(this);
        Importer = new Importer(this);
        HandOvers = new HandOverStep(this);
        Voices = new VoiceFeed(this);
        Beardless = new ChildrenFeed(this);

        // The follow's final write comes before the genes are written and before the adult look (design/growth.md 3.7, step 2).
        Events.Maturing += Follow.Finish;

        // What an import left unfinished may be possible once the child is growing (design/state.md 5.7).
        Events.Tagged += Importer.Complete;

        // The family tree refreshes a person that exists when it comes of age, and makes none (design/00-core.md, "Identity").
        Events.Matured += child =>
        {
            if (People.Find(child.Lasting) is not null && Growth.Engine?.Find(child.Lasting) is { IsNone: false } id) People.Touch(id);
        };
        Settings = host.Settings.Current;
        _settingsHash = Settings.StableHash();
        Dice = new Dice(worldSeed, host.Purpose, host.Dice, host.Log);
        PreviewDice = new Dice(worldSeed, host.Purpose, new DiceHost(), host.Log);

        // cok-trace dice: the dice do not know a character's name, the family tree does.
        Dice.Trace = (lasting, kind, index, n, value) =>
        {
            if (!Host.Trace.Contains("dice")) return;

            string name = NameOf(lasting);
            Log(string.Create(System.Globalization.CultureInfo.InvariantCulture,
                $"draw {kind} {(name.Length > 0 ? name : "#" + unchecked((ulong)lasting))} {index} {n} = {value:R}"));
        };
    }

    public CokHost Host { get; }

    /// <summary>Everything that is saved. Replaced as a whole by a read that succeeded, and by <c>cok-state restart</c>.</summary>
    public StateTables Tables { get; private set; } = new();

    /// <summary>Every person the mod knows; the saved table itself is <c>People.Table</c>.</summary>
    public PeopleRegistry People { get; }

    /// <summary>Children of Kenshi's growth (design/growth.md).</summary>
    public Growth Growth { get; }

    /// <summary>Bloodlines' childhood; in stage 1 only the question growth asks of it (design/childhood.md unit 9b).</summary>
    public Childhood Childhood { get; }

    /// <summary>Early Childhood; in stage 1 its length, its progress and the short release (design/childhood.md unit 7b).</summary>
    public Hold Hold { get; }

    /// <summary>The follow of the static sliders; in stage 1 its final write alone (design/childhood.md unit 7b).</summary>
    public Follow Follow { get; }

    /// <summary>The look service (design/look.md 3.1): requests, the queue, the writes outside it.</summary>
    internal LookQueue Looks { get; }

    /// <summary>The messages of this step for the game's message line (design/interface.md 3.8).</summary>
    internal Notices Notices { get; }

    /// <summary>The taking of the kept looks of <see cref="Kept"/> (design/state.md 4.5).</summary>
    internal KeptLooks KeptLooks { get; }

    /// <summary>The import of what the originals' scripts kept in the look records (design/state.md 5).</summary>
    public Importer Importer { get; }

    /// <summary>The transfer of those in <see cref="Quest"/> (design/content.md 4.4), part of step 3b.</summary>
    internal HandOverStep HandOvers { get; }

    /// <summary>Which children are old enough to cry out when hit (design/interface.md 3.9).</summary>
    public VoiceFeed Voices { get; }

    /// <summary>Which characters are children, for the Christmas wardrobe (answer 211).</summary>
    internal ChildrenFeed Beardless { get; }

    /// <summary>What the system publishes with each snapshot (design/interface.md 4), as step 7 left it; null before the first step
    /// and while the mod is suspended.</summary>
    public CokView? View { get; private set; }

    /// <summary>What the look area asks of the engine's world (design/look.md 3.4); null without a game.</summary>
    internal ILookWorld? LookEngine { get; set; }

    /// <summary>What the recovery after a world import asks of the engine's world (design/state.md 4.3); null without a game.</summary>
    internal IImportWorld? ImportEngine { get; set; }

    /// <summary>What the content area asks of the engine's world (design/content.md 11.1); null without a game.</summary>
    internal IContentWorld? ContentEngine { get; set; }

    public Dictionary<long, Child> Children => Tables.Children;

    public Dictionary<long, Cycle> Women => Tables.Women;

    public Dictionary<long, Genes> Genes => Tables.Genes;

    public Dictionary<long, KeptLook> Kept => Tables.Kept;

    public SortedSet<long> Seen => Tables.Seen;

    public Dictionary<long, FamilyMarks> Families => Tables.Families;

    /// <summary>The quest's hand-over (design/content.md 2.1). The one part of the state that the content step goes on with while
    /// the mod is suspended: empty then when the data could not be read, as read when <c>Ready</c> failed after a good read.</summary>
    public QuestState Quest => Tables.Quest;

    public Clock Clock { get; } = new();

    public Dice Dice { get; }

    /// <summary>For what is only shown and drawn from outside the serial step (<c>Growth.Previewed</c>): no list, no trace, no load number.</summary>
    internal Dice PreviewDice { get; }

    /// <summary>Every setting and list as the rules of this step see them (design/00-core.md, "The world object"): a reference to
    /// an immutable snapshot, taken at <c>Ready</c> and in step 1, so no rule sees half of a change. Until <c>Ready</c> it is the
    /// one the store had when the world was made.</summary>
    public SettingsSnapshot Settings { get; private set; }

    /// <summary>The resolved races and families (design/00-core.md, "The world object"): made once at the start of the game,
    /// shared by all worlds, replaced as a whole by a reload. Taken at <c>Ready</c>; until then it is empty. Look a race up here at
    /// each use and keep no entry beyond the step (design/registry.md 2.8).</summary>
    public RaceRegistry Races { get; private set; } = RaceRegistry.Empty;

    public CokEvents Events { get; } = new();

    /// <summary>Names a part that has just ended to the engine's own profiler (<c>World.Profile.Part</c>), which does nothing while it
    /// is off. Set by the system; null without a game.
    /// Choice: only the parts of <c>SlowWorld</c> are named. <c>Inputs</c> also runs in the paused step, where the engine has begun
    /// no tick of its profiler, and the call measures from that tick's last lap.</summary>
    public Action<string>? ProfilePart { get; set; }

    /// <summary>What the step costs, for <c>cok-perf</c>.</summary>
    public Perf Perf { get; } = new();

    public WorldOrigin Origin { get; private set; }

    /// <summary>Null when the mod runs; otherwise the reason it does not. Not saved.</summary>
    public string? Suspended { get; private set; }

    /// <summary>
    /// The engine told this world that it is ready (decision V73 a 5). Set first of all in <see cref="Ready"/>, before anything that
    /// can throw. Without it every step rests, the observers queue nothing and a command that needs a world answers that the world
    /// is not ready; reading, writing and the state hash do not rest. No world the player plays in is without it: only the engine's
    /// own check for mods, and the world behind the title screen, never tell a world ready.
    /// </summary>
    public bool ReadyTold { get; private set; }

    /// <summary>Raised by every area whenever it changes saved state. Not saved.</summary>
    public ulong Revision { get; private set; }

    public void Touch() => Revision++;

    public void Log(string text) => Host.Log(text);

    /// <summary>One message for the game's message line: collected, and posted in step 7 when the settings of its kind say so. The
    /// text is a whole English message with <c>{1}</c>, <c>{2}</c> for the arguments; it is translated here.</summary>
    public void Notice(NoticeKind kind, string text, params object?[] args) => Notices.Add(kind, text, args);

    // ---- the save entry (design/state.md 2.3, 4.4) ----------------------------------------------------------------------------

    /// <summary>
    /// The engine's <c>Read</c>. It never throws: a stream that cannot be read suspends the mod and is kept byte for byte, so that
    /// the next save does not overwrite the player's data with empty tables.
    /// </summary>
    public void Read(byte[] entry)
    {
        // A suspended world with nothing to keep wrote nothing: an entry of zero bytes is as if Read had not been called.
        if (entry.Length == 0) return;

        _readCalled = true;
        TakeState(entry, StateReader.Read(entry));
    }

    /// <summary>
    /// What a read gave, taken over: the tables with the saved part of the clock, or the reason for the suspension. The bytes are kept
    /// in both cases, before anything else can fail. For the engine's <c>Read</c>, and for a world import, which has no such call.
    /// </summary>
    /// <returns>Whether the tables were taken; false: the mod is suspended.</returns>
    internal bool TakeState(byte[] entry, StateReadResult result)
    {
        _retained = entry;
        if (result.Tables is null)
        {
            Suspended = result.Suspended;
            Log($"state not read: {result.Detail}");
            return false;
        }

        Tables = result.Tables;
        Clock.LastDay = Tables.LastDay;
        Clock.LastHour = Tables.LastHour;
        Clock.TestOffsetDays = Tables.TestOffsetDays;
        foreach (string line in result.Lines) Log(line);
        Touch();
        return true;
    }

    /// <summary>
    /// The engine's <c>Write</c>: the whole entry, or null for "write nothing". While the mod is suspended it is the entry that was
    /// read, byte for byte. A world that was never told ready still writes back what it read.
    /// </summary>
    public byte[]? WriteEntry()
    {
        if (Suspended is not null) return _retained;

        StateWriteFaults? faults = _nextFaults;
        _nextFaults = null;
        return Bytes(faults);
    }

    /// <summary>A test fault for the next write (<c>cok-state corrupt</c>, <c>cok-state newer</c>).</summary>
    public void FaultNextWrite(StateWriteFaults faults) => _nextFaults = faults;

    /// <summary>The bytes a write would give now, without a fault. For <c>cok-state roundtrip</c> and the state hash.</summary>
    public byte[] Bytes(StateWriteFaults? faults = null)
    {
        Tables.LastDay = Clock.LastDay;
        Tables.LastHour = Clock.LastHour;
        Tables.TestOffsetDays = Clock.TestOffsetDays;
        return StateWriter.Write(Tables, Host.Version, Clock.Day, faults);
    }

    /// <summary>
    /// The engine's state hash: the saved bytes, then what steers a rule and is not in them, each time and in a fixed order
    /// (design/state.md 2.3). It only reads. Other areas add their part here as they are built.
    /// </summary>
    public void Hash(ref StateHasher hasher)
    {
        bool suspended = Suspended is not null;
        if (!_hashKnown || _hashRevision != Revision || _hashLastDay != Clock.LastDay || _hashLastHour != Clock.LastHour
            || _hashSuspended != suspended)
        {
            _hashValue = StateStream.Check(suspended ? _retained ?? [] : Bytes());
            (_hashKnown, _hashRevision, _hashLastDay, _hashLastHour, _hashSuspended) = (true, Revision, Clock.LastDay, Clock.LastHour, suspended);
        }

        hasher.Add(_hashValue);

        // Choice: the flag is hashed too. V73 lists the number and the command counter for the hash and not the flag; it steers
        // every step, and every world a player plays in has it.
        hasher.Add(ReadyTold);
        Dice.AddTo(ref hasher);
        hasher.Add(_deaths.Count);
        foreach (long lasting in _deaths) hasher.Add(lasting);
        hasher.Add(_removed.Count);
        foreach ((long lasting, bool dead) in _removed)
        {
            hasher.Add(lasting);
            hasher.Add(dead);
        }
        hasher.Add(_restartNoted);

        // Choice: the settings in force are hashed. They steer every rule and are not in the save; design/state.md 2.3 does not
        // name them.
        hasher.Add(_settingsHash);
        hasher.Add(_racesHash);

        // The noted commands steer the next step: how many wait, and which.
        AddNoted(ref hasher, _notedStep3b);
        AddNoted(ref hasher, _notedStep4);

        // Content's part: what decides whether a dismiss command or a notice is sent. While the mod is suspended the saved fields
        // of the quest too, because step 3b goes on with them and the bytes hashed above are then the ones that were read.
        Quest.AddTo(ref hasher, saved: suspended);

        // Growth's part: the queue of characters to consider, the ticks of joining, the race changes under way.
        Growth.AddTo(ref hasher);

        // The characters whose kept look is still to be taken.
        KeptLooks.AddTo(ref hasher);

        // The characters the import has not looked at yet, and whether what draws of its completion still waits for a step.
        Importer.AddTo(ref hasher);

        // A test throw that waits changes what the next step does.
        hasher.Add(_throwNext.Count);
        foreach (StepPart part in Enum.GetValues<StepPart>())
        {
            if (_throwNext.Contains(part)) hasher.Add((int)part);
        }
    }

    private static void AddNoted(ref StateHasher hasher, List<CommandCall> noted)
    {
        hasher.Add(noted.Count);
        foreach (CommandCall call in noted)
        {
            hasher.Add(Rng.StableHash(call.Verb));
            foreach (string word in call.Arguments) hasher.Add(Rng.StableHash(word));
        }
    }

    // ---- Ready (design/state.md 4.2; decision V73 a) --------------------------------------------------------------------------

    /// <param name="inWorld">Whether a character with this lasting id is in the world now.</param>
    /// <param name="deadBody">Whether the character with this lasting id is in the world and dead.</param>
    public void Ready(WorldStartKind kind, bool fromSave, double gameHours, Func<long, bool> inWorld, Func<long, bool> deadBody)
    {
        ReadyTold = true;
        try
        {
            // First of all, before step 1 and before anything that returns, so that a suspended world gets its number too.
            Host.Enqueue(new CokLoadNumber(Host.NewLoadNumber()) { Tick = Host.Tick });

            Clock.Set(gameHours);                                                           // 1

            // Before the recovery, which can throw: 4.2 names two origins for a world import, and this is the one that is true when
            // nothing was recovered.
            if (kind == WorldStartKind.Import) Origin = WorldOrigin.WorldImportWithoutState;
            Origin = kind switch                                                            // 2
            {
                WorldStartKind.Import => WorldImport.TryRecover(this, ImportEngine, inWorld),
                WorldStartKind.Load => _readCalled ? WorldOrigin.Loaded : WorldOrigin.LoadedWithoutState,
                WorldStartKind.NewGame => WorldOrigin.NewGame,
                _ when fromSave => _readCalled ? WorldOrigin.Loaded : WorldOrigin.LoadedWithoutState,
                _ => WorldOrigin.NewGame,
            };

            // The saved part of the clock came with the state, after step 1: the moment is worked out again with its offset.
            if (Origin == WorldOrigin.Recovered) Clock.Set(gameHours);

            if (Suspended is not null)                                                      // 3
            {
                TellSuspended();
                return;
            }

            if (Host.ThrowReady)
            {
                Host.ThrowReady = false;
                throw new InvalidOperationException("the test throw of cok-throw ready");
            }

            Start(inWorld, deadBody, import: true);

            // The load path of the looks (design/look.md 4), after everything the world holds is in place.
            Looks.Ready();
        }
        catch (Exception e)
        {
            // A throw out of Ready would stop the mod's system for this world, and the next save would overwrite the player's data.
            Log($"error while the mod started: {e.GetType().Name}: {e.Message}");
            Suspended = ReadyFailed;
            TellSuspended();
        }
        finally
        {
            // Also for a suspended world, which names no child: the set of the world before must not stay.
            Guard("the Christmas beards", Beardless.Step);
        }
    }

    /// <summary>Steps 4 to 8 of <c>Ready</c>, which <c>cok-state restart</c> runs once more.</summary>
    /// <param name="import">False for the restart, which leaves step 6 out: everybody there counts as seen.</param>
    private void Start(Func<long, bool> inWorld, Func<long, bool> deadBody, bool import)
    {
        // 4: the settings and the race registry.
        TakeSettings();
        TakeRaces();

        // 5: what is derived. The index of parents to children; and a dead person whose body is no longer in the world needs no
        // Child and no kept look (4.5, "Death").
        People.Reindex();
        foreach (long lasting in Children.Keys.Concat(Kept.Keys).Distinct().Order().ToList())
        {
            if (IsDead(lasting) && !inWorld(lasting)) Forget(lasting);
        }

        // What growth keeps in memory begins anew, and every character of the player's is queued to be considered.
        Growth.Ready();
        KeptLooks.Ready();

        // 6: the import, after growth has begun anew, because it tells growth of each child it makes. 7: its completion, but for what
        // draws, which waits for the first step.
        Importer.Ready(import);

        // Still step 5, after the import so that whoever it brought is asked too.
        // Choice: a tracked character whose body lies dead in the world and whose death this mod never handled is queued as a
        // death, and the first step handles it like any other. The engine never reports a body that was already dead at a load,
        // and a death told between the last step and a save is not in the save; without this such a character would count as
        // alive until its body leaves the world. design/state.md 4.5 names neither case. The persons are asked too: one that has
        // no other entry (an animal of the player's, a resident before its first step) is tracked as well.
        // Open, for a decision: design/conception.md 3.7 says of such a body that Ready "calls People.MarkDead itself, because no
        // Died will come", and here Died does come, in the first step (choices 44, 118 and 137 of the code sessions).
        foreach (long lasting in Children.Keys.Concat(Women.Keys).Concat(Kept.Keys).Concat(Genes.Keys)
            .Concat(People.Table.Keys.Select(static id => id.Lasting).OfType<long>()).Distinct().Order().ToList())
        {
            if (deadBody(lasting)) NoteDead(lasting);
        }

        Log($"started: origin={Origin} children={Children.Count} women={Women.Count} genes={Genes.Count} people={People.Count} seen={Seen.Count}");   // 8
    }

    private void TellSuspended()
    {
        Log($"suspended: {Suspended}");
        Notices.Suspended(Suspended!);
    }

    // ---- cok-state restart (design/state.md 4.4) ------------------------------------------------------------------------------

    /// <summary>Noted in step 1 and carried out at the beginning of the next <see cref="Slow"/>, before the test of
    /// <see cref="Suspended"/>: it gives lasting ids, which the engine refuses in a pause that follows a save.</summary>
    public void NoteRestart() => _restartNoted = true;

    private void Restart(IReadOnlyList<long> residents, double gameHours, Func<long, bool> inWorld, Func<long, bool> deadBody)
    {
        // Afresh: the bytes that were kept go, and every resident counts as seen, because the originals' keys of a save played
        // with this mod are out of date. The number of the load stays.
        _retained = null;
        Suspended = null;
        // The quest stays as it stands (design/state.md 4.4): the content step has gone on with it, and from now on it is saved.
        // Choice: with it stay the bytes a newer build left at the end of its section, and the name table, which such bytes may
        // point into. 4.4 names the quest alone; while the section was kept as bytes, all of it stayed.
        StateTables old = Tables;
        Tables = new StateTables { Quest = old.Quest };
        Tables.Names.AddRange(old.Names);
        if (old.SectionTails.TryGetValue("quest", out byte[]? questTail)) Tables.SectionTails["quest"] = questTail;
        foreach (long lasting in residents) Seen.Add(lasting);
        (Clock.LastDay, Clock.LastHour, Clock.TestOffsetDays) = (null, null, 0);
        _deaths.Clear();
        _removed.Clear();

        // The notice that the mod is paused, if no step has posted it yet, would now be false.
        Notices.Withdraw(NoticeKind.Suspended);
        Touch();
        Clock.Set(gameHours);
        Start(inWorld, deadBody, import: false);
    }

    // ---- the serial step (design/00-core.md, "Order in the step"; design/state.md 4.5) ------------------------------------------

    /// <summary>Step 1, in the engine's <c>Inputs</c>: the moment of this step. Every rule of one step sees the same one.</summary>
    public void BeginStep(double gameHours)
    {
        if (!ReadyTold) return;

        Clock.Set(gameHours);
        TakeSettings();
    }

    /// <summary>
    /// Takes the newest settings: a reference copy, so a steady tick allocates nothing (design/interface.md 2.1). Step 1 does it,
    /// and <c>cok-set</c> right after it has typed a value, because the commands of a step come after its step 1.
    /// </summary>
    public void TakeSettings()
    {
        // A world that was never told ready takes nothing (decision V73 a 5): it keeps the snapshot of its making, which no rule reads.
        if (!ReadyTold) return;

        SettingsSnapshot newest = Host.Settings.Current;
        if (ReferenceEquals(newest, Settings)) return;

        Settings = newest;
        _settingsHash = newest.StableHash();

        // The panel is marked for a new drawing here when it exists (stage 2).
    }

    /// <summary>
    /// Takes the result of the last load of the race and family files: at <c>Ready</c>, and after a reload by the system that ran
    /// the command (design/registry.md 2.1, 2.8). A world that was never told ready takes nothing.
    /// Choice: the registry's content is in the state hash, as one number. design/state.md 2.3 does not name it; growth reads it in
    /// every rule, and design/00-core.md says "Everything that steers a rule".
    /// </summary>
    public void TakeRaces()
    {
        if (!ReadyTold || ReferenceEquals(Races, Host.Races)) return;

        Races = Host.Races;

        // One number for the registry's content, worked out when it is taken: every value of every race, the overrides and the
        // families. Not the count of loads, which can differ between two runs with the same files.
        var text = new System.Text.StringBuilder();
        foreach (GoldenItem item in RaceDump.Golden(Races)) text.Append(GoldenSets.Line("races", null, item)).Append('\n');
        foreach (RaceEntry race in Races.Order)
        {
            GrowthEntry growth = race.Growth;
            text.Append(race.Key).Append('|').Append(growth.StatCurve).Append('|').Append(growth.SwapOnMaturity).Append('|')
                .AppendJoin(',', growth.StatRevert.Order(StringComparer.Ordinal)).Append('|');
            if (growth.StatEnd is { } ends)
            {
                foreach ((string group, double end) in ends.OrderBy(entry => entry.Key, StringComparer.Ordinal)) text.Append(group).Append('=').Append(GoldenSets.Number(end)).Append(',');
            }

            text.Append('\n');
        }

        foreach ((string id, GrowthOverride pace) in Races.Overrides.OrderBy(entry => entry.Key, StringComparer.Ordinal))
            text.Append(id).Append('=').Append(pace.Full ? "full" : GoldenSets.Number(pace.Multiplier ?? 0)).Append('\n');
        foreach (FamilyEntry family in Races.Families)
        {
            text.Append(family.Label).Append('|').Append(family.Kind).Append('|').AppendJoin(',', family.Parents).Append('|').AppendJoin(',', family.Children)
                .Append('|').AppendJoin(',', family.ChildNames.Select(static name => name ?? "-")).Append('\n');
        }

        ulong content = Rng.StableHash(text.ToString());
        if (content != _racesHash) Importer.RacesTaken();
        _racesHash = content;
    }

    /// <summary>The number of the load has arrived.</summary>
    public void SetLoadNumber(ulong number) => Dice.SetLoadNumber(number);

    // ---- commands (design/tests.md 2.2) ----------------------------------------------------------------------------------------

    /// <summary>Step 1: one <c>cok-</c> command that is due. Also in a pause, and in a world that was never told ready, where only
    /// the commands that need no world act.</summary>
    public void Take(CokCommand command, ICommandWorld? engine) => Host.Commands.Take(command, this, engine);

    /// <summary>A command that changes the world waits here for its step of the next <see cref="Slow"/>.</summary>
    internal void Note(CommandStep step, CommandCall call) => (step == CommandStep.Step3b ? _notedStep3b : _notedStep4).Add(call);

    /// <summary>How many noted commands wait for their step.</summary>
    public int NotedCount => _notedStep3b.Count + _notedStep4.Count;

    private static void CarryOut(List<CommandCall> noted, ICommandWorld? engine)
    {
        if (noted.Count == 0) return;

        // Emptied first: a command that throws is not met again at every tick.
        CommandCall[] calls = [.. noted];
        noted.Clear();
        foreach (CommandCall call in calls) CommandTable.CarryOut(call, engine);
    }

    /// <summary>Whether any table of the mod has this character.</summary>
    public bool Knows(long lasting) => Children.ContainsKey(lasting) || Women.ContainsKey(lasting) || Genes.ContainsKey(lasting)
        || Kept.ContainsKey(lasting) || Families.ContainsKey(lasting) || Seen.Contains(lasting) || People.Find(lasting) is not null;

    /// <summary>The name a text shows for a character (<see cref="PeopleRegistry.NameOf(long)"/>): the one it has in the world now,
    /// else the family tree's; empty when neither has one.</summary>
    public string NameOf(long lasting) => People.NameOf(lasting);

    /// <summary>From the death observer, which may not change the world: only queued. A suspended world steps nobody, and a world
    /// that was never told ready queues nothing.</summary>
    public void QueueDeath(long lasting)
    {
        if (ReadyTold && Suspended is null) _deaths.Add(lasting);
    }

    /// <summary>From the removed observer: a body has left the world.</summary>
    /// <param name="dead">The engine's own word that the character was dead when it left.</param>
    public void QueueRemoved(long lasting, bool dead)
    {
        if (ReadyTold && Suspended is null) _removed.Add((lasting, dead));
    }

    /// <summary>Step 1 as the system runs it, in the engine's <c>Inputs</c>, also in a pause: the moment, then the commands that
    /// are due. In a world that was never told ready only the commands are answered.</summary>
    public void Inputs(double gameHours, IReadOnlyList<SimCommand> commands, ICommandWorld? engine)
    {
        Perf.BeginSpan();
        _hours = gameHours;
        if (ReadyTold) Run(StepPart.Inputs, static world => world.BeginStep(world._hours));

        // Each command has its own catch in the table, so the test throw of the part above does not lose them.
        for (int i = 0; i < commands.Count; i++)
        {
            if (commands[i] is CokCommand command) Take(command, engine);
            else if (commands[i] is CokLoadNumber load && ReadyTold) SetLoadNumber(load.Number);
        }

        Perf.Mark(StepPart.Inputs);
        Perf.EndSpan(tick: false);
    }

    /// <summary>Steps 2 to 7, in the engine's <c>SlowWorld</c> of the same tick.</summary>
    /// <param name="post">Posts one message for the player; serial phases only.</param>
    /// <param name="residents">The lasting ids of the resident characters of a player's faction. Asked only for a restart.</param>
    /// <param name="engine">What the noted commands ask of the engine's world; null only where no command was noted.</param>
    public void Slow(double gameHours, Action<string> post, Func<IReadOnlyList<long>> residents, Func<long, bool> inWorld,
        Func<long, bool> deadBody, ICommandWorld? engine = null)
    {
        if (!ReadyTold) return;

        Perf.BeginSpan();
        (_hours, _post, _engine, _profile) = (gameHours, post, engine, ProfilePart);

        if (_restartNoted)
        {
            _restartNoted = false;
            try
            {
                Restart(residents(), gameHours, inWorld, deadBody);
            }
            catch (Exception e)
            {
                Failed("restart", e);
            }
        }

        if (Suspended is null)
        {
            Run(StepPart.Import, static world => world.Importer.Step());    // 2: the characters not yet seen
            Run(StepPart.Tracking, static world =>                          // 3: deaths and removals, then the kept looks
            {
                world.Track();
                world.KeptLooks.Step();
            });
        }

        // 3b: content, in a suspended world too. Its noted commands first, in the order given; the hand-over's own step after them.
        Run(StepPart.Content, static world =>
        {
            CarryOut(world._notedStep3b, world._engine);
            world.HandOvers.Run();
        });

        if (Suspended is null)
        {
            // 4: the noted commands that change the world, then growth, Bloodlines and families when they are built.
            // Choice: the commands come first in step 4, so that the rules of the same step see what a command did; the texts say
            // "carried out in step 4" and not where in it. Each command has its own catch, so they stand outside the parts.
            CarryOut(_notedStep4, engine);
            Run(StepPart.Growth, static world => world.Growth.Step());
            Run(StepPart.Bloodlines, null);
            Run(StepPart.Families, null);
            Run(StepPart.Looks, static world => world.Looks.Step());        // 5
            Run(StepPart.Npc, null);                                        // 6
        }

        Run(StepPart.Feed, static world =>                                  // 7
        {
            world.PostNotices();
            world.FeedView();
            world.Beardless.Step();
        });

        // Suspended, nothing is stored: the bytes that were read stay as they are.
        if (Suspended is null) Clock.Store();
        (_post, _engine, _profile) = (null, null, null);
        Perf.EndSpan(tick: true);
    }

    /// <summary>Step 3. Deaths first, then the bodies that left, each in the order they were told. The queues are emptied before
    /// anything is handled and each entry has its own guard: a throw for one character skips that character, and is not met again
    /// at every tick.</summary>
    private void Track()
    {
        if (_deaths.Count > 0)
        {
            long[] deaths = [.. _deaths];
            _deaths.Clear();
            foreach (long lasting in deaths) Guard("a death", () => Die(lasting));
        }

        if (_removed.Count == 0) return;

        (long Lasting, bool Dead)[] removed = [.. _removed];
        _removed.Clear();
        foreach ((long lasting, bool dead) in removed)
        {
            Guard("a removal", () =>
            {
                // A body can leave dead without its death having been told to this mod (it died before the load, or the death
                // was told between a step and a save). The engine says so at the removal.
                if (dead && People.Find(lasting) is { Dead: false }) Die(lasting);

                // The Child of a dead child is kept as long as the body lies there: after a load the look needs it. Now it is gone.
                if (IsDead(lasting)) Forget(lasting);
            });
        }
    }

    /// <summary>A body that is dead already, of whose death the engine tells nothing: queued once, for step 3.</summary>
    internal void NoteDead(long lasting)
    {
        if (!IsDead(lasting) && !_deaths.Contains(lasting)) QueueDeath(lasting);
    }

    private void Die(long lasting)
    {
        People.MarkDead(PersonId.Of(lasting));
        Events.RaiseDied(lasting);
    }

    private bool IsDead(long lasting) => People.Find(lasting) is { Dead: true };

    /// <summary>The Child and the kept look of a dead character whose body is gone. Cycle, Genes, Families and the Person stay.</summary>
    private void Forget(long lasting)
    {
        Growth.Forget(lasting);
        if (Children.Remove(lasting) | Kept.Remove(lasting)) Touch();
    }

    /// <summary><c>cok-forget</c>: the character is one the mod has never seen. The import looks at it in the next step, and growth and
    /// the kept look ask for it anew. Its person stays, with its aliases.</summary>
    internal void ForgetForTest(CharacterId id, long lasting)
    {
        Seen.Remove(lasting);
        Forget(lasting);
        Women.Remove(lasting);
        Genes.Remove(lasting);
        Families.Remove(lasting);
        Looks.Forget(lasting);
        Touch();
        Importer.Queue(id);
        Growth.Queue(id);
        KeptLooks.Queue(id);
    }

    /// <summary>The view is replaced only when one of its members is, so a steady tick publishes the stored object.</summary>
    private void FeedView()
    {
        ChildVoices? voices = Voices.Step();
        if (!ReferenceEquals(voices, View?.Voices)) View = voices is null ? null : new CokView(voices);
    }

    private void PostNotices()
    {
        if (_post is not null) Notices.Post(_post);
    }

    // ---- the parts of a step: guarded, timed, and able to fail for a test ----------------------------------------------------------

    /// <summary><c>cok-throw &lt;part&gt;</c>: the next run of that part throws once (design/tests.md 3.2), which proves that one
    /// failing part does not stop the others.</summary>
    public void ThrowNext(StepPart part) => _throwNext.Add(part);

    /// <summary>
    /// One part of a step. A throw in it is logged and the step goes on with the next part; the time it took goes to its counter
    /// of <c>cok-perf</c>. A part that is not built yet has no body: it is here so that its place, its counter and its test throw
    /// exist. The bodies are static, so a steady tick allocates nothing.
    /// </summary>
    private void Run(StepPart part, Action<CokWorld>? body)
    {
        try
        {
            if (_throwNext.Count > 0 && _throwNext.Remove(part))
                throw new CokTestThrow("the test throw of cok-throw " + Perf.PartNames[(int)part]);

            body?.Invoke(this);
        }
        catch (Exception e)
        {
            Failed(Perf.PartNames[(int)part], e);
        }

        Perf.Mark(part);
        _profile?.Invoke(ProfileNames[(int)part]);
    }

    /// <summary>
    /// Runs a part of a step so that a throw never reaches the engine, which would switch the whole system off for this world.
    /// The error is logged once per part and kind.
    /// </summary>
    public void Guard(string part, Action body)
    {
        try
        {
            body();
        }
        catch (Exception e)
        {
            Failed(part, e);
        }
    }

    /// <summary>
    /// The line of a part that threw, once per part and kind of exception.
    /// Choice: <c>&lt;part&gt; failed: ...</c>, as the design's <c>import failed:</c> and <c>save failed:</c> are worded. The closing
    /// <c>reject-log</c> of every scenario (design/tests.md 2.6, rule 7) looks for <c>failed</c> or <c>error:</c> after
    /// <c>[cok]</c>; the first wording of this line, <c>error in &lt;part&gt;:</c>, matched neither.
    /// </summary>
    public void Failed(string part, Exception e)
    {
        // A test throw is said every time it is asked for; a real error once per part and type. One line: a second line of a
        // message would reach the log without the prefix.
        if (e is CokTestThrow || _logged.Add(part + "|" + e.GetType().Name))
            Log($"{part} failed: {e.GetType().Name}: {e.Message.ReplaceLineEndings(" ")}");
    }
}
