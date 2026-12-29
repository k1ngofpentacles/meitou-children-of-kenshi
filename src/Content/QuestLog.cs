namespace MeitouChildrenOfKenshi;

/// <summary>
/// The log lines of the quest (design/content.md 11.2): the scenarios assert on them, so their words stand in this one place. The
/// three at the top come from the engine's observers, which <see cref="CokSystem"/> answers; whether there is a line is decided
/// here, from plain values, so that it is checked without a game. The others are written by the hand-over and by its two effect
/// handlers (content unit 6) and by the notice about a leader (unit 8), which call them.
/// All of them are written in a suspended world too, because the hand-over goes on there (design/content.md 2.1).
/// </summary>
public static class QuestLog
{
    private const string Cok = "-ChildrenOfKenshi.mod";

    /// <summary>The town Old Wreckage, by the record the level data places, and the version it becomes once the search is on.</summary>
    public const string Wreckage = "1536033" + Cok, WreckageStory = "5007997" + Cok;

    /// <summary>The relation from which a world state reads a flag as set: the engine's ally threshold, at which an ally test passes.</summary>
    public const float SetFrom = Meitou.Data.Gameplay.FactionRelations.AllyThreshold;

    /// <summary>The seven flag factions (spec/content-engine.md 1).</summary>
    public static IReadOnlySet<string> Flags { get; } = new HashSet<string>(StringComparer.Ordinal)
    {
        "5007981" + Cok,    // Search for Natsuko
        "5007930" + Cok,    // Natsuko Found
        "5008117" + Cok,    // Anti-Slavers want to recruit parent
        "5008141" + Cok,    // Flotsam want to recruit parent
        "5008135" + Cok,    // Natsuko Delivered
        "5008136" + Cok,    // Parent Delivered
        "5008197" + Cok,    // Lana Delivered
    };

    /// <summary>The characters of the quest: the records of spec/content-engine.md 2.1.</summary>
    public static IReadOnlySet<string> People { get; } = new HashSet<string>(StringComparer.Ordinal)
    {
        "1535814" + Cok,            // the Parent
        "5008032" + Cok,            // the caretaker
        "1536043" + Cok,            // Former Slave, Spring
        "19100" + Cok,              // Former Slave, Flotsam Village
        "1536047" + Cok,            // Hashish Dealer
        "1536069" + Cok,            // Curious Kid
        "1536034" + Cok,            // Slaver Rookie
        "1535986" + Cok,            // Retired Slaver
        "5008073" + Cok,            // Anti-Slaver Recruiter
        "5008144" + Cok,            // Flotsam Ninjas Recruiter
        "1536032-Mutilator.mod",    // the Mutilator: the one record with another suffix
        "1535122" + Cok,            // Natsuko
        "1536052" + Cok,            // Lana
    };

    // ---- the engine's observers ----

    /// <summary>Whether a changed relation can be a flag being set, before anyone looks up which faction it is: every blow and every
    /// bandage changes a relation.</summary>
    public static bool Rises(float before, float after) => before < SetFrom && after >= SetFrom;

    /// <summary>A faction's view of a player's faction changed.
    /// Choice: the name is the one of the data files, not the shown one, so that a line a scenario looks for is the same in every
    /// language of the game. The design says "faction name" only.</summary>
    public static void RelationChanged(CokWorld world, string factionId, string factionName, float before, float after)
    {
        if (Rises(before, after) && Flags.Contains(factionId)) world.Log($"flag {factionName} set");
    }

    /// <summary>A character joined a player's faction: said for the people of the quest and for any child race.</summary>
    public static void Joined(CokWorld world, string recordId, string? raceId)
    {
        if (People.Contains(recordId) || (raceId is not null && world.Races.ByChildRace(raceId) is not null)) world.Log($"joined {recordId}");
    }

    /// <summary>A town changed version.
    /// Choice: a version that is neither of the original's two (another mod's override) is named by its id. The design knows only
    /// <c>base</c> and <c>story</c>, and either word would be untrue for it.</summary>
    /// <param name="placed">The record of the town as the level data places it, whatever version it is now.</param>
    /// <param name="to">The version it is now; null for its own record.</param>
    public static void TownSwitched(CokWorld world, string placed, string? to)
    {
        if (placed != Wreckage) return;

        world.Log("wreckage now " + WreckageVersion(to));
    }

    /// <summary>The word for a version of Old Wreckage, here and in <c>cok-quest</c>.</summary>
    public static string WreckageVersion(string? version) => version switch
    {
        null or Wreckage => "base",
        WreckageStory => "story",
        _ => version,
    };

    // ---- the effect handlers 417001 and 417002 (design/content.md 4.2) ----

    public static void TakeIn(CokWorld world, string recordId) => world.Log($"take-in by {recordId}");

    /// <summary>Written at each such call (decision V117).</summary>
    public static void EffectIgnored(CokWorld world, int code) => world.Log($"quest effect {code} ignored: the world is not ready");

    /// <summary>For every request that is added while the mod is suspended: a save would lose it (design/content.md 2.1).</summary>
    public static void NotSaved(CokWorld world, string recordId) => world.Log($"hand-over {recordId} not saved while suspended");

    // ---- the transfer (design/content.md 4.4, 4.5, 4.7, 4.8) ----

    /// <summary>A transfer is finished. The first of a world has the core's "first" line before it.
    /// Choice: that line comes with the first finished transfer and names the record; the design gives "first hand-over: ..." and
    /// neither the moment nor the rest.</summary>
    public static void HandedOver(CokWorld world, string recordId, string factionId)
    {
        if (world.Quest.First("hand-over")) world.Log($"first hand-over: {recordId}");
        world.Log($"handed over {recordId} to {factionId}");
    }

    public static void Dropped(CokWorld world, string recordId, string reason) => world.Log($"hand-over dropped {recordId}: {reason}");

    public static void Refused(CokWorld world, string recordId, string reason) => world.Log($"hand-over refused {recordId}: {reason}");

    public static void Waits(CokWorld world, string recordId, string reason) => world.Log($"hand-over waits {recordId}: {reason}");

    public static void NotFound(CokWorld world, string recordId, string town) => world.Log($"handed-over {recordId} not found at {town}");

    public static void Hint(CokWorld world, string recordId) => world.Log($"hand-over hint {recordId}: leads the squad");

    // ---- the cages of the story's town ----

    /// <summary>Natsuko or Lana was made without a cage and has one now.</summary>
    /// <param name="left">How many ordinary slaves stepped out for her.</param>
    public static void Caged(CokWorld world, string recordId, int left) => world.Log($"story cage {recordId}: {(left == 0 ? "a free one" : "the place of an ordinary slave")}");

    public static void NoCage(CokWorld world, string recordId) => world.Log($"story cage {recordId}: none that somebody may leave");

    /// <summary>Takes the host, as <see cref="NoRejoin"/> does.</summary>
    public static void NoCages(CokHost host, string why) => host.Log($"story cages: {why}; Lana may stand beside the cages");

    public static void DoorsLocked(CokWorld world, string house, int locked, int doors) => world.Log($"wreckage doors {house}: {locked} of {doors} locked");

    /// <summary>Takes the host, as <see cref="NoRejoin"/> does.</summary>
    public static void NoDoors(CokHost host, string why) => host.Log($"wreckage doors: {why}; the houses of Old Wreckage may stand open");

    /// <summary>Takes the host, because it is written at the start of the game, before there is a world.</summary>
    public static void NoRejoin(CokHost host) => host.Log("hand-over: no Rejoin, saved squads get a squad beside them");
}
