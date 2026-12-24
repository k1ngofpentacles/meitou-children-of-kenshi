using System.Security.Cryptography;
using Meitou.Localisation;
using Meitou.Simulation;

namespace MeitouChildrenOfKenshi;

/// <summary>
/// The number of the load, handed in from outside the tick as one command (decision V73 a 1): the engine's contract is that outside
/// input goes through its queue. It is no paused command: it arrives with the world's first tick, and in the pause before that
/// tick the number is 0, so a command that acts at once there draws with 0 (V73 a 3).
/// </summary>
public sealed record CokLoadNumber(ulong Number) : SimCommand;

/// <summary>
/// The mod's one object for the run of the game, made in <c>Mod.Initialize</c> and shared by every world (design/00-core.md,
/// "Statics": no static holds anything of a world). It holds what outlives a world: the fixed number of <c>cok-dice load</c> and the
/// command counter, the test lock, a throw asked for the next <c>Ready</c>. It reaches the engine through three delegates, so that
/// the world object can be run without a game.
/// </summary>
public sealed class CokHost(string modId, string version, RngPurpose purpose, Action<string> log, Func<long> tick, Action<SimCommand> enqueue)
{
    public string ModId { get; } = modId;

    public string Version { get; } = version;

    public RngPurpose Purpose { get; } = purpose;

    public DiceHost Dice { get; } = new();

    /// <summary>The commands of the mod (design/tests.md 2.2): one table for the run, filled in <c>Mod.Initialize</c>.</summary>
    public CommandTable Commands { get; } = new();

    /// <summary><c>cok-trace &lt;area&gt; on</c>: the areas whose per-event lines are written (growth, dice, import, npc).
    /// Choice: the switches belong to the run of the game, like the lock of the test commands, so that a trace of the import can
    /// be on before the load it is to show. No text says whether they end with the world.</summary>
    public HashSet<string> Trace { get; } = new(StringComparer.Ordinal);

    /// <summary><c>cok-hook-fail &lt;name&gt;</c>: the guarded internals that are treated as missing for this run (design/tests.md
    /// 3.8). A hook asks this before it acts.</summary>
    public HashSet<string> HooksOff { get; } = new(StringComparer.Ordinal);

    /// <summary>The sets of <c>cok-golden</c> and the lines it keeps for this run of the game.</summary>
    public GoldenSets Golden { get; } = new();

    /// <summary>The settings page, the values typed with <c>cok-set</c> and the snapshot the rules read (design/interface.md 2.1).
    /// Until <c>Mod.Initialize</c> has given the page to the engine it holds the defaults.</summary>
    public SettingsStore Settings { get; } = new(text => log("[cok] " + text));

    /// <summary>The loader of the race and family files (design/registry.md 2.1), set in <c>Mod.Initialize</c>; null without a
    /// game, where a test sets its own or none.</summary>
    public RegistryLoader? Registry { get; set; }

    /// <summary>The list file's host side (design/interface.md 3.6). Made on first use, so that the store exists.</summary>
    public ListFiles Lists => field ??= new ListFiles(Settings, Log) { Tr = (text, args) => Tr(text, args) };

    /// <summary>The import of the originals' settings file (design/interface.md 3.7). Made on first use, as the lists are.</summary>
    public ConfigImport Config => field ??= new ConfigImport(Settings, Log);

    /// <summary>The hooks that keep young children silent when hit (design/interface.md 3.9); put in by <c>Mod.Initialize</c>.</summary>
    public ChildVoice Voice => field ??= new ChildVoice(this);

    /// <summary>The hook that leaves the Christmas beard off children (answer 211); put in by <c>Mod.Initialize</c>.</summary>
    public ChristmasDress Christmas => field ??= new ChristmasDress(this);

    /// <summary>The races and families of the last load that succeeded; empty before the first, and without a loader.</summary>
    public RaceRegistry Races => Registry?.Current ?? RaceRegistry.Empty;

    /// <summary>A message in the game's language, its placeholders filled: <c>ModContext.Tr</c>. English without a game.</summary>
    public Func<string, object?[], string> Tr { get; set; } = Loc.Format;

    /// <summary>The stage of the build (<c>Mod.Stage</c>), for the faults that count only from stage 2 on (V111).</summary>
    public int Stage { get; set; } = 1;

    /// <summary>The running Meitou version when it is newer than the tested one (<c>Mod.UntestedEngine</c>); null otherwise.</summary>
    public string? UntestedEngine { get; set; }

    /// <summary>The notices of the start of the game, about files and about the version, have had their one chance: they come once
    /// per process and not once per world (design/interface.md 3.8, "No repeats").</summary>
    public bool StartNoticesTold { get; set; }

    /// <summary>The kinds whose line <c>first notice:</c> has been written.</summary>
    public HashSet<NoticeKind> NoticeKindsTold { get; } = [];

    /// <summary>The merged game data of this run, for <c>cok-data</c>; set in <c>Mod.Initialize</c>, null without a game.</summary>
    public Meitou.Data.GameDatabase? Data { get; set; }

    /// <summary>What the guard found of the original mods (design/data.md 7), for <c>cok-data</c>; set in <c>Mod.Initialize</c>.</summary>
    internal CoexistenceGuard? Guard { get; set; }

    /// <summary><c>cok-look-side &lt;who&gt; mark</c>: the count of shapes with bone factors at that moment. Of the run, as the
    /// count is.</summary>
    public long ShapesMark { get; set; }

    /// <summary>The folder of the Kenshi install, for the race files the engine reads from it (the editor's limits); empty when
    /// it was not found.</summary>
    public string InstallRoot { get; set; } = "";

    /// <summary><c>cok-test on</c>: the test commands act. It lives with the run of the game, not with the world, and is off at
    /// every start (answer 95).</summary>
    public bool TestOn { get; set; }

    /// <summary><c>cok-throw ready</c>: the next <c>Ready</c> throws once. Kept here because that <c>Ready</c> belongs to a new world.</summary>
    public bool ThrowReady { get; set; }

    /// <summary>Where the 64 bits of a load's number come from.
    /// Choice: the system's random generator. V73 a 1 says "made outside the tick" and not from what.</summary>
    public Func<ulong> NewLoadNumber { get; set; } = () => BitConverter.ToUInt64(RandomNumberGenerator.GetBytes(8));

    /// <summary>The running world's tick, for a command.</summary>
    public long Tick => tick();

    public void Enqueue(SimCommand command) => enqueue(command);

    /// <summary>One log line with the prefix <c>[cok]</c>.</summary>
    public void Log(string text) => log("[cok] " + text);

    /// <summary>A line that keeps its own prefix: the registry's <c>[CKRace]</c> and <c>[CK-StartFamilies]</c>.</summary>
    public void LogPlain(string text) => log(text);
}
