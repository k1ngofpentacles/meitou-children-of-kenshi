using HarmonyLib;
using Meitou.Data.Fcs;
using Meitou.Simulation;
using Meitou.Simulation.Factions;
using Meitou.Simulation.Locks;
using Meitou.Simulation.Population;

namespace MeitouChildrenOfKenshi;

/// <summary>
/// Natsuko and Lana sit in cages when the player comes to the story's Old Wreckage (design/content.md 11.6, point 10). The engine puts the five
/// people of their squad into the cages that are free at that moment, Natsuko first and Lana last, and the base game's slaves of an earlier visit
/// are back in theirs by then, up to four in a house of five: Lana was left standing beside the cages. So the two are looked at once, right after
/// the engine has made and caged the squad, and never again: whoever has freed them finds them free.
/// Choice: a postfix on the engine's private method and not its notice of a new character (<c>ICharacterSpawnObserver</c>): that one is not given
/// for anybody who is made within a tick (docs/upstream/README.md, row 7), and it would come before the engine has filled the cages.
/// </summary>
internal sealed class StoryCages(CokWorld cok)
{
    /// <summary>The name <c>cok-hook-fail</c> knows it by (design/tests.md 3.8).</summary>
    internal const string HookName = "cages";

    // ---- the engine's private part ----

    private delegate bool PutIn(FixtureRegistry fixtures, World world, CharacterId prisoner, Fixture cage);

    // The engine's own way for people who are made as captives. The public Imprison is for a capture: it takes the captive out of the squad,
    // and Lana is handed over with Natsuko's. Of the run of the game, not of a world: null where one of the two methods is missing.
    private static PutIn? _putIn;

    /// <summary>Once, at the start of the game. Without the two methods everybody stays where the engine put them, and the log says so.</summary>
    internal static void Install(Harmony harmony, CokHost host)
    {
        try
        {
            PutIn putIn = AccessTools.Method(typeof(FixtureRegistry), "ImprisonAtSpawn", [typeof(World), typeof(CharacterId), typeof(Fixture)])?.CreateDelegate<PutIn>()
                ?? throw new MissingMethodException("FixtureRegistry.ImprisonAtSpawn");
            harmony.Patch(AccessTools.Method(typeof(PopulationSystem), "SpawnSlaveSquads") ?? throw new MissingMethodException("PopulationSystem.SpawnSlaveSquads"),
                postfix: new HarmonyMethod(typeof(StoryCages), nameof(AfterSlaves)));
            _putIn = putIn;
        }
        catch (Exception e)
        {
            QuestLog.NoCages(host, e.Message.ReplaceLineEndings(" "));
        }
    }

    /// <summary><c>cok-hook-fail cages</c>: missing until the game is closed.</summary>
    internal static void TreatAsMissing(CokHost host)
    {
        if (_putIn is null) return;

        _putIn = null;
        QuestLog.NoCages(host, "treated as missing by a test");
    }

    /// <param name="world">The parameters are the engine's, by name: its world, and the squad whose slaves were made.</param>
    private static void AfterSlaves(World world, Squad squad)
    {
        if (_putIn is null || squad.TemplateId != StorySquads.Mutilator || world.SystemOf<CokSystem>()?.Cok is not { ReadyTold: true, Suspended: null } cok) return;

        cok.Guard("the story's cages", () => cok.StoryCages.See(world, squad));
    }

    // ---- the rule ----

    private void See(World world, Squad owner)
    {
        CharacterId[] slaves = [.. world.Squads.All.Where(squad => squad.TemplateId == StorySquads.NatsukoAndSlaves).SelectMany(static squad => squad.Members)];
        foreach (string record in (string[])[StorySquads.Natsuko, StorySquads.Lana])
        {
            foreach (CharacterId id in slaves)
                if (world.Characters.Cold(id.Slot) is { } cold && cold.RecordId == record && cold.SlaveMaster == owner.Id) See(world, owner, id);
        }
    }

    private void See(World world, Squad owner, CharacterId id)
    {
        CharacterTable table = world.Characters;
        if (!table.TryResolveNext(id, out int slot) || table.Cold(slot) is not { InSomething: HeldState.None, SlaveState: 1, IsPlayer: false } cold) return;
        if (!cold.CarriedBy.IsNone || !cold.Carrying.IsNone) return;
        if (owner.HomeBuilding is not { } house) return;

        // Choice: a free cage first; then the one of an ordinary slave of her own squad, whom nobody has met yet; then the one of a slave of the
        // earlier visit. He steps out, still shackled, and obeys the squad of the house from now on, as whoever the engine puts into a cage there does:
        // his old masters went with the old town, and a slave out of his cage without a master is an escaped one 45 seconds later. Nobody is taken out
        // of the world. Other ways were to let all the old slaves go, or to leave Lana beside the cages.
        (Fixture Cage, List<CharacterId> In)[] cages =
            [.. world.Fixtures.OfBuilding(house.Key).Where(static f => f.Kind == FixtureKind.Cage).Select(cage => (cage, InIt(world, cage)))];
        (Fixture Cage, List<CharacterId> In)? place = First(static (_, _) => false) ?? First((_, other) => other.SquadId == cold.SquadId) ?? First(MadeAsSlave);
        if (place is not var (free, others) || _putIn is not { } putIn)
        {
            QuestLog.NoCage(cok, cold.RecordId);
            return;
        }

        foreach (CharacterId other in others)
        {
            world.Fixtures.LetOut(world, other);
            if (table.Cold(other.Slot) is { } left && left.SlaveMaster != owner.Id) FixtureRegistry.Enslave(world, left, owner.Faction, owner.Id);
        }

        if (putIn(world.Fixtures, world, id, free)) QuestLog.Caged(cok, cold.RecordId, others.Count);
        else QuestLog.NoCage(cok, cold.RecordId);

        // The first cage in which everybody may be asked to leave; an empty one asks nobody.
        (Fixture, List<CharacterId>)? First(Func<World, CharacterCold, bool> mayLeave)
        {
            foreach ((Fixture cage, List<CharacterId> inside) in cages)
            {
                // Somebody the engine counts there and this does not see (a player who is away from a server) keeps the cage.
                if (FixtureRegistry.HeldCount(table, cage) > inside.Count(one => FixtureRegistry.Holds(table, cage, one))) continue;
                if (inside.TrueForAll(one => table.Cold(one.Slot) is { } other && MayLeave(other) && mayLeave(world, other))) return (cage, inside);
            }

            return null;
        }
    }

    /// <summary>Who is in this cage by their own word. The cage's list is not asked: from a squad's return until the engine looks again it can name somebody who
    /// is gone (docs/upstream/README.md, row 6), and the cage passes for free.</summary>
    private static List<CharacterId> InIt(World world, Fixture cage)
    {
        CharacterTable table = world.Characters;
        var inside = new List<CharacterId>();
        for (int slot = 0; slot < table.HighWater; slot++)
        {
            // The number of now: IdOf gives that of the last tick.
            if (table.Next[slot].Alive && table.Cold(slot) is { IsImprisoned: true } cold && cold.InWhat == cage.Id) inside.Add(new CharacterId(slot, table.Next[slot].Generation));
        }

        return inside;
    }

    /// <summary>Never the player's people, the two themselves, or one the mod keeps.</summary>
    private bool MayLeave(CharacterCold other) =>
        other is { IsPlayer: false, SlaveState: 1, RecordId: not (StorySquads.Natsuko or StorySquads.Lana) }
        && (other.LastingId.IsNone || cok.Keep.Listed(Ids.Of(other.LastingId)) is null);

    /// <summary>Of a squad that the game's data makes as somebody's slaves, not one who was caught or sold later: whoever sits in a cage when the town is
    /// left gets a squad of his own, which keeps the template of the old one, and the engine's mark for made slaves is lost with that.</summary>
    private bool MadeAsSlave(World world, CharacterCold other) =>
        world.Squads.Find(other.SquadId)?.TemplateId is { } template
        && cok.Host.Data?.OfType(FcsRecordType.SquadTemplate).Any(owner => owner.GetReferences("slaves").Any(link => link.TargetStringId == template)) == true;
}
