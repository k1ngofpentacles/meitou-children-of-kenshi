using Meitou.Simulation;
using Meitou.Simulation.Editing;
using Meitou.Simulation.Scripting;

namespace MeitouChildrenOfKenshi;

/// <summary>How a world got its state (design/state.md 4.2). Not saved; written in the start line.</summary>
public enum WorldOrigin
{
    NewGame,

    /// <summary>A save with this mod's entry.</summary>
    Loaded,

    /// <summary>A Kenshi save, or a Meitou save never played with the mod: the import fills the tables. Also a load that was suspended
    /// because the whole data file of the save is damaged: that is what the start line then says after <c>cok-state restart</c>.</summary>
    LoadedWithoutState,

    /// <summary>A world import whose state was taken over from the imported save.</summary>
    Recovered,

    WorldImportWithoutState,
}

/// <summary>Which setting governs a message (design/interface.md 3.8). <c>Suspended</c>, <c>Problem</c>, <c>Story</c> and
/// <c>OwnSquad</c> are always shown.</summary>
public enum NoticeKind
{
    DiedOfAge, Matured, Conceived, Miscarried, Stillbirth, BornGirl, BornBoy, Joined, OwnSquad, InfantDied, BirthWaits, Released, WindowOpened, Trying, Problem, Story, Suspended,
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

    /// <summary>The parents of a person were set (design/state.md 6.1), at a birth too. Raised by the people registry.
    /// Choice: the argument is the child's id in the family tree, because a person of an old save can have no lasting id; the design
    /// lists the event without arguments.</summary>
    public event Action<PersonId>? Linked;

    /// <summary>Who is with the player has changed: somebody joined or left the player's squads, came into the world as one of them, died
    /// or left the world. Raised in step 3, after the deaths and removals, once a step however many there were.
    /// Choice: a death counts as a change; the design lists the event and does not say what raises it.</summary>
    public event Action? SquadChanged;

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

    /// <summary>A woman's fertile window has opened (design/conception.md 3.1, step 9): her lasting id and the days it stays open. At
    /// most once in a cycle, and not for a window she was first seen in.</summary>
    public event Action<long, double>? WindowOpened;

    /// <summary>A couple has begun to share a bed in her window (design/conception.md 3.4.3): the lasting ids of the woman and the man.
    /// At most once in a cycle.</summary>
    public event Action<long, long>? TryingStarted;

    /// <summary>A woman has conceived (design/conception.md 3.5): her lasting id, the father, and whether <c>cok-conceive</c> did it.
    /// Choice: the father is a person's id, here and at the end, because that of an imported pregnancy can be known by a key alone.</summary>
    public event Action<long, PersonId, bool>? Conceived;

    /// <summary>A pregnancy has ended (design/conception.md 3.7): her lasting id, the father, null when none is on record, and how. Her
    /// <see cref="Cycle"/> has no pregnancy any more, and for a stillbirth its <see cref="Cycle.StillbornFor"/> says why. It can come out of
    /// <c>Ready</c>, for a mother who is dead. The last is the mark <c>outside</c>: she had left the player (design/conception.md 3.13).</summary>
    public event Action<long, PersonId?, PregnancyEnd, bool>? PregnancyEnded;

    /// <summary>A child was born (design/conception.md 3.8, step 16), right after the <see cref="PregnancyEnded"/> of its mother: the
    /// lasting ids of the child and the woman, the father, null when none is on record, and the mark <c>outside</c>: she had left the player, and
    /// the child leaves in the next tick.</summary>
    public event Action<long, long, PersonId?, bool>? Born;

    /// <summary>A child stands in a squad (design/00-core.md): a newborn at its birth when it is not carried, an infant at the end of its
    /// carried days. <see cref="Cycle.OwnSquad"/> of the mother is set before.</summary>
    public event Action<Child>? Joined;

    /// <summary>A due birth is held up (design/conception.md 3.8): the woman's lasting id and why. <see cref="Waiting.Faction"/>, the warning:
    /// from three days before she is due, once for each time the faction fills up. <see cref="Waiting.Place"/>, the engine refused to make
    /// the child: once for each pregnancy.</summary>
    public event Action<long, Waiting>? BirthHeldUp;

    internal void RaiseBorn(long child, long woman, PersonId? father, bool outside = false) => Born?.Invoke(child, woman, father, outside);

    internal void RaiseJoined(Child child) => Joined?.Invoke(child);

    internal void RaiseBirthHeldUp(long woman, Waiting reason) => BirthHeldUp?.Invoke(woman, reason);

    internal void RaiseConceived(long woman, PersonId father, bool byCommand) => Conceived?.Invoke(woman, father, byCommand);

    internal void RaisePregnancyEnded(long woman, PersonId? father, PregnancyEnd end, bool outside = false) => PregnancyEnded?.Invoke(woman, father, end, outside);

    internal void RaiseWindowOpened(long woman, double days) => WindowOpened?.Invoke(woman, days);

    internal void RaiseTryingStarted(long woman, long man) => TryingStarted?.Invoke(woman, man);

    internal void RaiseHandedOver(long who, string factionId) => HandedOver?.Invoke(who, factionId);

    internal void RaiseYearPassed(long lasting, int years) => YearPassed?.Invoke(lasting, years);

    internal void RaiseReleased(Child child) => Released?.Invoke(child);

    internal void RaiseDied(long lasting) => Died?.Invoke(lasting);

    internal void RaiseTagged(Child child) => Tagged?.Invoke(child);

    internal void RaiseHeld(Child child) => Held?.Invoke(child);

    internal void RaiseMaturing(Child child) => Maturing?.Invoke(child);

    internal void RaiseMatured(Child child) => Matured?.Invoke(child);

    internal void RaiseLinked(PersonId child) => Linked?.Invoke(child);

    internal void RaiseSquadChanged() => SquadChanged?.Invoke();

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

    // The player's characters while their names are looked at; empty of meaning between two steps, so not in the hash.
    private readonly List<CharacterId> _named = [];
    private bool _squadChanged;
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
        Infant = new Infant(this);
        Carry = new InfantCarry(this);
        Danger = new InfantDanger(this);
        Back = new WayBack(this);
        Enemies = new EnemyChoice(this);
        Leaving = new Leaving(this);
        Inheritance = new Inheritance(this);
        StartFamilies = new StartFamilies(this);
        Hold = new Hold(this);
        Follow = new Follow(this);
        Eligibility = new Eligibility(this);
        Conception = new Conception(this);
        Birth = new Birth(this);
        Outside = new Outside(this);
        Hunger = new InfantHunger(this);
        HungryLine = new HungryInfantLine(this);
        Looks = new LookQueue(this);
        Stride = new Stride(this);
        Body = new ChildBody(this);
        Aging = new Aging(this);
        Notices = new Notices(this);
        KeptLooks = new KeptLooks(this);
        Importer = new Importer(this);
        HandOvers = new HandOverStep(this);
        StoryCages = new StoryCages(this);
        Keep = new KeepOutside(this);
        Voices = new VoiceFeed(this);
        Panel = new PanelFeed(this);
        Edits = new ChildEdits(this);
        FreeScreen = new FreeScreen(this);
        Beardless = new ChildrenFeed(this);
        NpcChildren = new NpcChildren(this);

        // The turn of a met child ends when the queue is done with its look (design/npc.md 4.5).
        Looks.Done += NpcChildren.LookDone;

        // Before the family tree looks at who came of age: a stranger may get another name here (design/npc.md 4.6).
        Events.Matured += NpcChildren.CameOfAge;

        // A met child that dies waits for nothing any more, a former one goes by its steps once its Early Childhood is over, and an infant that turned
        // three in nobody's squad of the player's is a former child from then on (design/npc.md 4.7).
        Events.Died += NpcChildren.Died;
        Events.Released += NpcChildren.Released;
        Events.Joined += NpcChildren.TurnedThree;

        // And whoever the game keeps no more is looked for once a day, behind the keep marks (V210, point 6; design/npc.md 4.7).
        Keep.OnPass("the look for those who are gone for good", NpcChildren.PruneDaily);
        Keep.OnPass("the look for infants that are gone for good", Infant.LookForGone);
        Keep.OnPass("the look for women who left and are gone for good", Outside.LookForGone);
        Keep.OnPass("the look for those who left and grow old", Aging.SeekLater);

        // The follow's final write comes before the genes are written and before the adult look (design/growth.md 3.7, step 2).
        Events.Maturing += Follow.Finish;

        // The import leaves the length of a hold open: the hold's next step reckons it (design/childhood.md 4.2).
        Events.Held += _ => Hold.ReckonNext();

        // A new link can make anybody related (design/conception.md 3.9).
        Events.Linked += _ => Eligibility.ForgetKin();

        // The start families look at who is there (design/childhood.md 4.8).
        Events.SquadChanged += StartFamilies.LookAgain;

        // A dead woman conceives no more, a pregnancy ends with her (design/conception.md 3.7), and a grown daughter starts her cycle (4.2).
        Events.Died += Conception.Died;

        // A dead infant comes off its carrier's arm (design/childhood.md 4.12 e8).
        Events.Died += Carry.Died;
        Events.Matured += child =>
        {
            if (Growth.Engine?.Find(child.Lasting) is { } id) Conception.Queue(id);
        };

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

    /// <summary>The beginning of a childhood, at a birth or for a newborn that nobody reported (design/childhood.md 4.2, 4.3).</summary>
    public Childhood Childhood { get; }

    /// <summary>The carried days of a child born here, before its Early Childhood (design/childhood.md 4.12).</summary>
    public Infant Infant { get; }

    /// <summary>The rules about who holds an infant (design/childhood.md 4.12 e).</summary>
    public InfantCarry Carry { get; }

    /// <summary>The flight of whoever carries an infant or is late in a pregnancy (design/childhood.md 4.12 m).</summary>
    public InfantDanger Danger { get; }

    /// <summary>A child's way back to safety after a danger (design/childhood.md 4.12 p).</summary>
    public WayBack Back { get; }

    /// <summary>Whom enemies go after when children and those with an infant run (design/childhood.md 4.12 o).</summary>
    public EnemyChoice Enemies { get; }

    /// <summary>Whether an infant goes along with a parent who leaves the player (design/childhood.md 4.12 e10).</summary>
    public Leaving Leaving { get; }

    /// <summary>What a child has from its parents (design/childhood.md 4.4 to 4.6, 4.9).</summary>
    public Inheritance Inheritance { get; }

    /// <summary>The families of the game's starts and of other mods, linked when they are together (design/childhood.md 4.8).</summary>
    public StartFamilies StartFamilies { get; }

    /// <summary>Early Childhood (design/childhood.md 4.2).</summary>
    public Hold Hold { get; }

    /// <summary>The follow of the static sliders while a child grows (design/childhood.md 4.7).</summary>
    public Follow Follow { get; }

    /// <summary>Who may conceive with whom (design/conception.md 3.4.2), with the kept answer about relatedness (3.9).</summary>
    public Eligibility Eligibility { get; }

    /// <summary>The women of the player's, their fertile windows, and the hours a couple shares (design/conception.md 3.1).</summary>
    public Conception Conception { get; }

    /// <summary>The birth (design/conception.md 3.8).</summary>
    public Birth Birth { get; }

    /// <summary>The pregnancy of a woman who has left the player, and her child's way out (design/conception.md 3.13).</summary>
    public Outside Outside { get; }

    /// <summary>The hunger and the rest of a carried infant, and who feeds it (design/childhood.md 4.12 g).</summary>
    public InfantHunger Hunger { get; }

    /// <summary>What whoever holds an infant says when it gets hungry (design/interface.md 3.11).</summary>
    public HungryInfantLine HungryLine { get; }

    /// <summary>The look service (design/look.md 3.1): requests, the queue, the writes outside it.</summary>
    internal LookQueue Looks { get; }

    /// <summary>A small child walks and runs only as fast as its legs carry it (design/look.md 3.12).</summary>
    internal Stride Stride { get; }

    /// <summary>The health, the blood and the ceiling of strength that a child's size gives it (design/growth.md 3.11).</summary>
    internal ChildBody Body { get; }

    /// <summary>The grown get older and die of age, when the player has switched it on (design/aging.md).</summary>
    internal Aging Aging { get; }

    /// <summary>The messages of this step for the game's message line (design/interface.md 3.8).</summary>
    internal Notices Notices { get; }

    /// <summary>The taking of the kept looks of <see cref="Kept"/> (design/state.md 4.5).</summary>
    internal KeptLooks KeptLooks { get; }

    /// <summary>The import of what the originals' scripts kept in the look records (design/state.md 5).</summary>
    public Importer Importer { get; }

    /// <summary>The transfer of those in <see cref="Quest"/> (design/content.md 4.4), part of step 3b.</summary>
    internal HandOverStep HandOvers { get; }

    /// <summary>Natsuko and Lana in their cages (design/content.md 11.6, point 10). No part of a step: it follows the engine's own caging.</summary>
    internal StoryCages StoryCages { get; }

    /// <summary>What keeps the mod's own people out there from being lost while nobody is near, and the daily pass (V210, V211).</summary>
    internal KeepOutside Keep { get; }

    /// <summary>Which children are old enough to cry out when hit (design/interface.md 3.9).</summary>
    public VoiceFeed Voices { get; }

    /// <summary>Whom the Bloodline panel shows, and its texts (design/interface.md 4).</summary>
    public PanelFeed Panel { get; }

    /// <summary>What a confirm of the character editor may not change on a growing child, put back (design/interface.md 3.12 A 6).</summary>
    internal ChildEdits Edits { get; }

    /// <summary>For whom the free screen of a child that has joined is to open (design/interface.md 3.12 B).</summary>
    internal FreeScreen FreeScreen { get; }

    /// <summary>Which characters are children, for the Christmas wardrobe (answer 211).</summary>
    internal ChildrenFeed Beardless { get; }

    /// <summary>The children of the world the player has met (design/npc.md): step 6.</summary>
    public NpcChildren NpcChildren { get; }

    /// <summary>What the system publishes with each snapshot (design/interface.md 4), as step 7 or a <see cref="PanelShow"/> left it. While
    /// the panel is closed it is null before the first step and while the mod is suspended.</summary>
    public CokView? View { get; private set; }

    /// <summary>What the look area asks of the engine's world (design/look.md 3.4); null without a game.</summary>
    internal ILookWorld? LookEngine { get; set; }

    /// <summary>What the recovery after a world import (design/state.md 4.3), and the look at the data file of a load (4.2, step 2),
    /// ask of the engine's world; null without a game.</summary>
    internal IImportWorld? ImportEngine { get; set; }

    /// <summary>What the content area asks of the engine's world (design/content.md 11.1); null without a game.</summary>
    internal IContentWorld? ContentEngine { get; set; }

    /// <summary>What the furniture commands ask of the engine's world (design/tests.md 3.2); null without a game.</summary>
    internal IFurnitureWorld? FurnitureEngine { get; set; }

    /// <summary>What the rules of a carried infant ask of the engine's world (design/childhood.md 4.12); null without a game.</summary>
    internal IInfantWorld? InfantEngine { get; set; }

    /// <summary>What the hunger of a carried infant asks of the engine's world (design/childhood.md 4.12 g); null without a game.</summary>
    internal IHungerWorld? HungerEngine { get; set; }

    /// <summary>What the free screen asks of the engine's world (design/interface.md 3.12 B); null without a game.</summary>
    internal IScreenWorld? ScreenEngine { get; set; }

    /// <summary>What <c>cok-squad</c> asks of the engine's world; null without a game.</summary>
    internal ISquadWorld? SquadEngine { get; set; }

    /// <summary>What the meeting of a child of the world asks of the engine's world (design/npc.md 4.1, 4.2); null without a game.</summary>
    internal INpcWorld? NpcEngine { get; set; }

    public Dictionary<long, Child> Children => Tables.Children;

    public Dictionary<long, Cycle> Women => Tables.Women;

    public Dictionary<long, Genes> Genes => Tables.Genes;

    public Dictionary<long, KeptLook> Kept => Tables.Kept;

    public SortedSet<long> Seen => Tables.Seen;

    public Dictionary<long, FamilyMarks> Families => Tables.Families;

    /// <summary>The strangers that came of age, with the day (design/npc.md 2.1).</summary>
    public Dictionary<long, double> NpcGrown => Tables.NpcGrown;

    /// <summary>The day the ageing of children of the world was switched off; null while it is on (design/npc.md 4.8).</summary>
    public double? PausedDay
    {
        get => Tables.PausedDay;
        set => Tables.PausedDay = value;
    }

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
    public string? Suspended
    {
        get;
        private set
        {
            if (field == value) return;

            // The panel says why the mod rests, and says what it always does once it goes on.
            field = value;
            Panel.Mark();
        }
    }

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
    /// in both cases, before anything else can fail. For the engine's <c>Read</c>, and where the mod looked at the data file itself: a world
    /// import, and a load for which the engine did not call <c>Read</c>.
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
        hasher.Add(_squadChanged);

        // Choice: the settings in force are hashed. They steer every rule and are not in the save; design/state.md 2.3 does not
        // name them.
        hasher.Add(_settingsHash);
        hasher.Add(_racesHash);

        // The noted commands steer the next step: how many wait, and which.
        AddNoted(ref hasher, _notedStep3b);
        AddNoted(ref hasher, _notedStep4);

        // cok-height-limit: it decides when a hold ends, and is not in the save.
        hasher.Add(Host.HeightLimit is not null);
        hasher.Add(Host.HeightLimit ?? 0);

        // Content's part: what decides whether a dismiss command or a notice is sent. While the mod is suspended the saved fields
        // of the quest too, because step 3b goes on with them and the bytes hashed above are then the ones that were read.
        Quest.AddTo(ref hasher, saved: suspended);

        // Growth's part: the queue of characters to consider, the ticks of joining, the race changes under way.
        Growth.AddTo(ref hasher);

        // Childhood's part: the newborns that were there at a load, those already tested, and those with a second offer.
        Childhood.AddTo(ref hasher);

        // The infants whose bundle could not be put on.
        Infant.AddTo(ref hasher);

        // How long each infant is left where it was laid down, the dead ones that are still to come off an arm, who bears the cost of carrying, and who has
        // become the player's.
        Carry.AddTo(ref hasher);

        // Who is threatened, since when and from where, and when each was given the last leg of the run.
        Danger.AddTo(ref hasher);

        // Which children are to go back to safety, where to, and since when.
        Back.AddTo(ref hasher);

        // The start families' part: whether they look in the next step, and since when each group has stayed the same.
        StartFamilies.AddTo(ref hasher);

        // The characters whose kept look is still to be taken.
        KeptLooks.AddTo(ref hasher);

        // Conception's part: the women on its list, who waits to be looked at, and when each couple was last looked at.
        Conception.AddTo(ref hasher);

        // A test's refusal of the next birth.
        Birth.AddTo(ref hasher);

        // The children born out there that are still on their way out of the player's faction.
        Outside.AddTo(ref hasher);

        // The infants' hunger: where each was at the last beat, whom the mod keeps fed, and the rates the body step is given.
        Hunger.AddTo(ref hasher);

        // The hungry infants of whom it has been told.
        HungryLine.AddTo(ref hasher);

        // The looks a confirm of the open character editor is measured by.
        Edits.AddTo(ref hasher);

        // The characters the import has not looked at yet, and whether what draws of its completion still waits for a step.
        Importer.AddTo(ref hasher);

        // The lists of the children of the world, and the unsaved day each of the met ones waits for (design/npc.md 2.1).
        NpcChildren.AddTo(ref hasher);

        // The day of the last daily pass, and whether the protection was on in the last step.
        Keep.AddTo(ref hasher);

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

        // Its people can have the numbers of those of the world before.
        Host.Cradle.Rest();
        Host.Stoop.Set([]);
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
                WorldStartKind.Load => OfLoad(gameHours),
                WorldStartKind.NewGame => WorldOrigin.NewGame,
                _ when fromSave => OfLoad(gameHours),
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

            // Last, when the tables stand: the keep mark, before the engine's first step of the population (V210, point 2).
            Guard("keeping those who left", Keep.Ready);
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

    /// <summary>Step 2 for a load: whether there was family data in the save. The engine's silence alone does not say so.</summary>
    private WorldOrigin OfLoad(double gameHours)
    {
        if (!_readCalled) LookAtDataFile(gameHours);
        return _readCalled ? WorldOrigin.Loaded : WorldOrigin.LoadedWithoutState;
    }

    /// <summary>
    /// The test of the data file (design/state.md 4.2, step 2; decision V145). A file the engine cannot read as a container it passes over
    /// with a line in its own log, without calling <see cref="Read"/>. Taken for a save never played with the mod, the player's family
    /// data would be written over by the next save. So the mod looks at the file itself: no file, an empty one, and a whole one without
    /// data are such a save; an entry that is still whole is read as at any load; anything else suspends, with the file's bytes kept.
    /// </summary>
    private void LookAtDataFile(double gameHours)
    {
        if (ImportEngine?.SaveFolder is not { Length: > 0 } folder) return;

        string path = ModContainer.PathIn(folder, Host.ModId);
        if (!File.Exists(path)) return;

        byte[] file;
        try
        {
            file = File.ReadAllBytes(path);
        }
        catch (Exception e)
        {
            // There, and it cannot be opened: no bytes to keep, so one zero byte is kept, and the save made with it suspends again.
            SuspendDamaged([0], $"{e.GetType().Name}: {e.Message}");
            return;
        }

        if (file.Length == 0) return;

        ContainerRead read = ModContainer.Read(file, CokSystem.Name);
        if (read.Entry is { Length: > 0 } entry)
        {
            Log("state taken from a data file the game did not read");
            Read(entry);
            Rescued = Suspended is null;

            // The saved part of the clock came with it, after step 1.
            Clock.Set(gameHours);
        }
        else if (read.Fault is { } fault)
        {
            SuspendDamaged(file, fault);
        }
    }

    private void SuspendDamaged(byte[] kept, string fault) =>
        TakeState(kept, new StateReadResult(null, StateReader.Damaged, "data file: " + fault, []));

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
        Conception.Ready();
        Outside.Ready();
        Hunger.Ready();
        NpcChildren.Ready(restart: !import);

        // 5b: the infants whose record is lost, known by their look record. Before the import, which would take one for a newborn without
        // the originals' keys; at every Ready, because a world import can come without the mod's data too (V99).
        Infant.Ready();
        Carry.Ready();
        Danger.Ready();
        Back.Ready();
        Enemies.Ready();
        HungryLine.Ready();

        // 6: the import, after growth has begun anew, because it tells growth of each child it makes. 7: its completion, but for what
        // draws, which waits for the first step.
        Importer.Ready(import);

        // After a restart too everybody who is there may have lost its data.
        Childhood.Ready(loaded: !import || Origin != WorldOrigin.NewGame);
        StartFamilies.Afresh();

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

        Log($"started: origin={Origin} children={NpcChildren.OwnCount} women={Women.Count} genes={Genes.Count} people={People.Count} seen={Seen.Count}");   // 8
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

    /// <summary>Whether the player has begun afresh in this world (<see cref="RejectedFile"/>).</summary>
    internal bool Restarted { get; private set; }

    /// <summary>Whether this world's data was taken from a file the engine could not read (<see cref="LookAtDataFile"/>, <see cref="RejectedFile"/>).</summary>
    internal bool Rescued { get; private set; }

    private void Restart(IReadOnlyList<long> residents, double gameHours, Func<long, bool> inWorld, Func<long, bool> deadBody)
    {
        // Afresh: the bytes that were kept go, and every resident counts as seen, because the originals' keys of a save played
        // with this mod are out of date. The number of the load stays.
        _retained = null;
        Suspended = null;
        Restarted = true;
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

        // 7b, which a suspended Ready never came to: until now nobody's head was looked at and no child of the world was listed for its look.
        // After Start, as in Ready: the race registry must stand, or a child of the world is not known as one.
        // Choice: with a catch of its own. Everything else is done by now, and a throw must not have the log say that the restart failed.
        Guard("the looks after a restart", Looks.Ready);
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

        Panel.Mark();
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
        if (content != _racesHash)
        {
            Importer.RacesTaken();
            StartFamilies.LookAgain();
        }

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

    /// <summary>
    /// Whether a character is a child now, and the age in years it is shown at (<see cref="ChildrenApi"/>, for other mods; it only reads).
    /// A character with an entry is a child until its phase is <see cref="Phase.Grown"/>: one that is grown and still in a child race is no
    /// child. Its age is the carried infant's (0 to 3) or the one its look is drawn at (3 to 18).
    /// <para>Choice: a character without an entry is a child when its race is a child race of the registry, with no age. That is a child of the
    /// world the player has not met; no design line says what another mod is told about it. The other way, "only who has an entry", would
    /// tell a mod that captures or pairs people that such a child is an adult.</para>
    /// </summary>
    public (bool Child, double? AgeYears) ChildAnswer(long? lasting, string? raceId)
    {
        if (lasting is long id && Children.TryGetValue(id, out Child? child))
            return child.Phase == Phase.Grown ? default : (true, child.Phase == Phase.Infant ? Infant.Age(child, Clock.Day) : child.Model.Age);

        return (raceId is { Length: > 0 } && Races.ByChildRace(raceId) is not null, null);
    }

    /// <summary>Whether any table of the mod has this character.</summary>
    public bool Knows(long lasting) => Children.ContainsKey(lasting) || Women.ContainsKey(lasting) || Genes.ContainsKey(lasting)
        || Kept.ContainsKey(lasting) || Families.ContainsKey(lasting) || NpcGrown.ContainsKey(lasting) || Seen.Contains(lasting)
        || Tables.Aged.ContainsKey(lasting)
        || People.Find(lasting) is not null;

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
        if (!ReadyTold || Suspended is not null) return;

        _removed.Add((lasting, dead));
        NpcChildren.QueueGone(lasting, dead);
    }

    /// <summary>From the observers: somebody joined, left, was loaded, died or left the world as one of the player's. The event
    /// <c>SquadChanged</c> tells it in the next step 3.</summary>
    public void QueueSquad()
    {
        if (ReadyTold && Suspended is null) _squadChanged = true;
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
            else if (commands[i] is PanelShow show && ReadyTold)
            {
                // Published at once: in a pause no step 7 follows.
                Panel.Show(show.Who);
                PutView();
            }

            // The engine's own commands of its character editor, which the player system has carried out by now, in a pause too.
            else if (commands[i] is InPlayEditorOpened or EditCharacter or CokEditorClosed or FreeScreenOpened && ReadyTold && Suspended is null)
            {
                SimCommand edit = commands[i];
                Guard("the limited editor", () => Edits.Take(edit));
                if (edit is FreeScreenOpened screen)
                {
                    // Published at once, as the panel is: in a pause no step 7 follows.
                    Guard("the free screen", () => FreeScreen.Opened(screen.Character));
                    PutView();
                }
            }

            // Choice: these mark the panel beside the events the design lists. The engine tells nobody of a rename, and a command of the mod can
            // set a number a row shows without an event; so the rows tell of both with the next step 7.
            if (commands[i] is CokCommand or EditCharacter or ScriptRename) Panel.Mark();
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
            Run(StepPart.Tracking, static world =>                          // 3: deaths and removals, new names, the kept looks, the list of women, those out there
            {
                world.Track();
                world.SweepNames();
                world.NpcChildren.Track();
                world.TellSquad();
                world.KeptLooks.Step();
                world.Conception.Track();
                world.Childhood.Track();
                world.Keep.Step();
            });
        }
        else
        {
            // The one rule that goes on in a suspended world (design/state.md 4.4): an infant never wakes as a bundle.
            Run(StepPart.Bloodlines, static world => world.Infant.KeepOut());

            // The bundle is drawn all the same, on the carrier's shoulder and with her arm as the game has them (design/look.md 3.11).
            Host.Cradle.Rest();
            Host.Stoop.Set([]);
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
            Run(StepPart.Bloodlines, static world =>
            {
                world.Infant.KeepOut();
                world.Infant.Step();
                world.Carry.Step();
                world.Danger.Step();
                world.Back.Step();
                world.Enemies.Step();
                world.Conception.Step();
                world.Outside.Step();
                world.Hold.Step();
                world.Follow.Step();
                world.Hunger.Step();
                world.HungryLine.Step();
            });
            Run(StepPart.Families, static world => world.StartFamilies.Step());
            Run(StepPart.Looks, static world =>                             // 5
            {
                // First, so that a look that fails does not drop an infant to its carrier's shoulder. The engine has written its own hang before
                // this mod's step (design/look.md 3.11).
                world.Host.Cradle.Step(world.InfantEngine, world.Infant.Bundled, world.Infant.Drawn);
                world.Looks.Step();

                // After the looks: a new one puts the engine's own swing of the legs back.
                world.Stride.Step();
                world.Aging.Step();
                world.Body.Step();
            });
            Run(StepPart.Npc, static world => world.NpcChildren.Step());    // 6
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
                Conception.Leave(lasting, "left the world");

                // The Child of a dead child is kept as long as the body lies there: after a load the look needs it. Now it is gone.
                if (IsDead(lasting)) Forget(lasting);
            });
        }
    }

    /// <summary>
    /// The engine tells nobody of a rename (design/state.md 6.5), so the name of every character of the player's in the world is held against its person's, in
    /// the ticks of growth's slow sweep; whoever is dead or gone later is named by the last one seen. One the import has not met yet has no person, and gets it there.
    /// </summary>
    private void SweepNames()
    {
        if (Growth.Engine is not { } engine || engine.Tick % Growth.SweepTicks != 0) return;

        _named.Clear();
        engine.PlayerCharacters(_named);
        foreach (CharacterId id in _named)
        {
            if (engine.Body(id) is not { Lasting: long lasting } body || People.Find(lasting) is not { } person || person.Name == body.Name) continue;

            try
            {
                People.Touch(id);
            }
            catch (Exception e)
            {
                // Whoever hears of it can throw: the others are looked at all the same.
                Failed("a new name", e);
            }
        }
    }

    private void TellSquad()
    {
        if (!_squadChanged) return;

        _squadChanged = false;
        Events.RaiseSquadChanged();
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
        Conception.Forget(lasting);
        Childhood.Forget(lasting);
        Women.Remove(lasting);
        Genes.Remove(lasting);
        Families.Remove(lasting);

        // Choice: a forgotten character is a new one for its start family too; the design's list of when it looks does not name the command.
        StartFamilies.LookAgain();
        NpcGrown.Remove(lasting);
        Tables.Aged.Remove(lasting);
        Looks.Forget(lasting);
        Touch();
        Importer.Queue(id);
        Growth.Queue(id);
        KeptLooks.Queue(id);
        Conception.Queue(id);
        NpcChildren.Forget(id, lasting);
    }

    private void FeedView()
    {
        Voices.Step();
        FreeScreen.Step();
        Panel.Step();
        PutView();
    }

    /// <summary>The view is replaced only when one of its members is, so a steady tick publishes the stored object.</summary>
    private void PutView()
    {
        (PanelView? panel, ChildVoices? voices, CharacterId? due) = (Panel.View, Voices.Now, FreeScreen.Due);
        if (panel is null && voices is null && due is null)
        {
            View = null;
            return;
        }

        voices ??= ChildVoices.Rest;
        if (!ReferenceEquals(panel, View?.Panel) || !ReferenceEquals(voices, View?.Voices) || due != View?.ScreenDue) View = new CokView(panel, voices, due);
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
