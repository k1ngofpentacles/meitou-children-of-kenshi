using System.Numerics;
using Meitou.Data.Fcs;
using Meitou.Data.Gameplay;
using Meitou.Simulation;
using Meitou.Simulation.Ai;
using Meitou.Simulation.Bodies;
using Meitou.Simulation.Dialogue;
using Meitou.Simulation.Factions;
using Meitou.Simulation.Locks;
using Meitou.Simulation.Population;

namespace MeitouChildrenOfKenshi;

/// <summary>One living character of a record, as <c>cok-who</c> shows it.</summary>
/// <param name="Slave">The engine's slave state: 0 free, 1 slave, 2 escaped, 3 former slave.</param>
/// <param name="Missing">The names of the limbs that are stumps.</param>
/// <param name="Contract">The AI package its squad runs as a contract; null for none.</param>
/// <param name="Squad">The number of its squad; -1 for none.</param>
public sealed record ContentPerson(CharacterId Id, string Name, string? FactionId, string? SquadTemplate, bool Player, bool Leader, int Slave, bool Caged,
    bool Shackled, IReadOnlyList<string> Missing, string? Contract, Vector3 Position, string? Town, int Squad, bool Indoors);

/// <summary>One loaded squad made from a template of the original's, for <c>cok-census</c>.</summary>
/// <param name="Made">With how many it was made; 0 when the engine does not know it.</param>
public sealed record CensusSquad(int Id, string TemplateId, string TemplateName, int Made, IReadOnlyList<(string RecordId, string? RaceId)> Members, SquadBounds Bounds);

/// <summary>
/// What the content area asks of the engine's world: the quest's people by their record, its flags, and the few things a test
/// command does to them. <see cref="ContentWorld"/> answers from the world of <c>CokSystem</c>, the offline program from a list.
/// Asked only in the serial phases of the mod's system, where <c>Next</c> is the current state.
/// </summary>
public interface IContentWorld
{
    /// <summary>Whether the data has a character of this id.</summary>
    bool IsCharacter(string recordId);

    /// <summary>Whether the data has anything of this id.</summary>
    bool IsRecord(string recordId);

    /// <summary>Whether the data has a dialogue of this id.</summary>
    bool IsDialogue(string recordId);

    /// <summary>The living characters of a record in the loaded world, in the order of the engine's table.</summary>
    IReadOnlyList<ContentPerson> Living(string recordId);

    /// <summary>Where a character is; null when it is not in the world.</summary>
    Vector3? PlaceOf(CharacterId id);

    /// <summary>How many of an item the living characters of the player's carry, in their backpacks too.</summary>
    int Carried(string itemId);

    /// <summary>Whether a world state holds, as a dialogue line would be told now; null when the data has none of this id.</summary>
    bool? Holds(string worldStateId);

    /// <summary>Whether a faction counts as the player's ally, the test by which a world state reads a flag; null when there is no such faction.</summary>
    bool? Allied(string factionId);

    /// <summary>The town the level data places under this id, and the version it is now (null: its own record). Not placed: null.</summary>
    (bool Placed, string? Version) Town(string placedId);

    /// <summary>The loaded squads, without the player's, whose template this data file adds or changes.</summary>
    IReadOnlyList<CensusSquad> SquadsOf(string file);

    /// <summary>Makes a character of the player's the only one selected, at once.</summary>
    void Select(CharacterId id);

    // The rest returns the reason it could not, or null.

    /// <summary>Puts a character beside another, at once.</summary>
    string? PutBeside(CharacterId who, CharacterId target);

    /// <summary>Kills a character, at once.</summary>
    void Kill(CharacterId id);

    /// <summary>Ends a life that nobody took: as <see cref="Kill"/>, and the death is charged to nobody.</summary>
    void EndLife(CharacterId id);

    /// <summary>Orders a character of the player's to walk up to another and talk, for the next tick.</summary>
    void Talk(CharacterId talker, CharacterId target);

    /// <summary>Fires a dialogue event at a character with a partner, for the next tick; with a dialogue's id that one is begun, without the
    /// engine's choice among those the character has for the event.</summary>
    void Say(CharacterId speaker, CharacterId target, int dialogueEvent, string? dialogue = null);

    /// <summary>Orders that a character of the player's change places with the first of its squad, who leads it, for the next tick.</summary>
    string? Lead(CharacterId id);
}

/// <summary>The engine's side of <see cref="IContentWorld"/>.</summary>
/// <param name="current">The world of the call that is running; null before the first.</param>
internal sealed class ContentWorld(Func<World?> current, PopulationData? data) : IContentWorld
{
    /// <summary>How far beside the target <c>cok-tp</c> puts a character: 10 units is what the engine's own test teleport keeps between two.</summary>
    private const float Beside = 10;

    /// <summary>A place whose ground is further above or below than this is on another floor.</summary>
    private const float SameFloor = 5;

    public bool IsCharacter(string recordId) => data?.Db.Find(recordId) is { Type: FcsRecordType.Character or FcsRecordType.AnimalCharacter };

    public bool IsRecord(string recordId) => data?.Db.Find(recordId) is not null;

    public bool IsDialogue(string recordId) => data?.Db.Find(recordId) is { Type: FcsRecordType.Dialogue };

    private static bool Lives(CharacterCold cold) => cold.DiedTick < 0 && cold.Medical?.Dead != true;

    /// <summary>Everyone who lives in the loaded world, a character that is carried or in a cage included.</summary>
    private static IEnumerable<(int Slot, CharacterCold Cold)> Everyone(World world)
    {
        CharacterTable table = world.Characters;
        for (int slot = 0; slot < table.HighWater; slot++)
        {
            if (table.Next[slot].Alive && table.Cold(slot) is { } cold && Lives(cold)) yield return (slot, cold);
        }
    }

    public IReadOnlyList<ContentPerson> Living(string recordId)
    {
        if (current() is not { } world) return [];

        var found = new List<ContentPerson>();
        foreach ((int slot, CharacterCold cold) in Everyone(world))
        {
            if (cold.RecordId != recordId) continue;

            var id = new CharacterId(slot, world.Characters.Next[slot].Generation);
            Vector3 at = world.Characters.Next[slot].Position;
            Squad? squad = world.Squads.Find(cold.SquadId);
            int town = data?.TownAt(at) ?? -1;
            found.Add(new ContentPerson(id, cold.Name, data is not null && cold.Faction >= 0 ? data.FactionRecord(cold.Faction).Id : null, squad?.TemplateId,
                cold.IsPlayer, squad is not null && squad.Leader == id, cold.SlaveState, cold.IsImprisoned, LockSystem.WornShackles(cold) is not null,
                cold.Medical is { } medical ? [.. medical.Parts.Where(static part => part.Limb == LimbState.Stump).Select(Growth.PartName)] : [],
                squad?.Ai?.Contract?.Id, at, town >= 0 ? data!.Sites[town].Town.Name : null, squad?.Id ?? -1, world.Sight.BuildingOf(slot) is not null));
        }

        return found;
    }

    public Vector3? PlaceOf(CharacterId id) =>
        current() is { } world && !id.IsNone && world.Characters.TryResolveNext(id, out int slot) ? world.Characters.Next[slot].Position : null;

    public int Carried(string itemId) => current() is { } world
        ? Everyone(world).Where(static one => one.Cold.IsPlayer).Sum(one => one.Cold.Inventory?.All().Where(item => item.Record == itemId).Sum(static item => item.Quantity) ?? 0)
        : 0;

    public bool? Holds(string worldStateId) =>
        data?.Db.Find(worldStateId) is { Type: FcsRecordType.WorldEventState } && current()?.SystemOf<PopulationSystem>() is { } population
            ? population.States.IsTrue(worldStateId)
            : null;

    public bool? Allied(string factionId)
    {
        if (data is null || current() is not { } world || data.Relations.IndexOf(factionId) is not (>= 0 and var faction)) return null;

        return data.Relations.IsAlly(faction, data.PlayerFactionOf(world));
    }

    public (bool Placed, string? Version) Town(string placedId) =>
        data?.Sites.FirstOrDefault(site => site.Record.Id == placedId) is { } town ? (true, town.Replacement?.Id) : (false, null);

    public IReadOnlyList<CensusSquad> SquadsOf(string file)
    {
        if (current() is not { } world || data is null) return [];

        float multiplier = world.SystemOf<PopulationSystem>()?.Settings.SquadSizeMultiplier ?? 1;
        var found = new List<CensusSquad>();
        foreach (Squad squad in world.Squads.All)
        {
            // Choice: the player's squads are left out: whoever joins or leaves one is no fault of a spawn.
            if (squad.Dead || data.IsPlayerFaction(world, squad.Faction) || data.Db.Find(squad.TemplateId) is not { } record || !SquadFactory.IsTemplate(record)) continue;
            if (!string.Equals(record.DefinedBy, file, StringComparison.OrdinalIgnoreCase) && !record.ModifiedBy.Contains(file, StringComparer.OrdinalIgnoreCase)) continue;

            var members = new List<(string, string?)>();
            foreach (CharacterId id in squad.Members)
            {
                if (world.Characters.TryResolveNext(id, out int slot) && world.Characters.Cold(slot) is { } cold) members.Add((cold.RecordId, cold.Race?.StringId));
            }

            if (members.Count > 0)
                found.Add(new CensusSquad(squad.Id, squad.TemplateId, record.Name, squad.SpawnSize, members, SquadBounds.Of(data.Db, SquadTemplate.From(record), multiplier)));
        }

        found.Sort(static (a, b) => a.Id.CompareTo(b.Id));
        return found;
    }

    /// <summary>What the engine's own select command does for one character. That command would be taken by the next tick's inputs, and
    /// <c>cok-select</c> acts at once, in a pause too (design/tests.md 2.2, rule 6).</summary>
    public void Select(CharacterId id)
    {
        if (current() is not { } world || !world.Characters.TryResolveNext(id, out int slot) || world.Characters.Cold(slot) is not { } cold) return;

        world.Player.Inspected = CharacterId.None;
        world.Player.Selection.Clear();
        world.Player.Selection.Add(id);
        if (world.Squads.Find(cold.SquadId) is { } squad) world.Player.Squad = squad.Id;
    }

    public string? PutBeside(CharacterId who, CharacterId target)
    {
        if (current() is not { } world || !world.Characters.TryResolveNext(who, out int slot) || world.Characters.Cold(slot) is not { } cold
            || PlaceOf(target) is not { } at)
            return "the character is not in the world";
        if (!cold.CarriedBy.IsNone) return "the selected character is carried";
        if (cold.InSomething != HeldState.None) return "the selected character is in a bed or a cage";

        // The calls of the engine's own test teleport, made here so that it has happened when this step ends.
        TaskStart.Stand(world.Characters, slot);
        world.Characters.Next[slot].Position = SpotBeside(world.Walkability, at);
        world.Characters.Next[slot].Velocity = Vector3.Zero;
        return null;
    }

    /// <summary>
    /// The first of eight places round a point that can be stood on, on the same floor.
    /// Choice: "beside" is 10 units away, looked for round the target, because the engine's own way (always to one side) can put a
    /// character into a wall indoors, where the recruiters are. With no such place it is the target's own.
    /// </summary>
    internal static Vector3 SpotBeside(IWalkability ground, Vector3 at)
    {
        for (int i = 0; i < 8; i++)
        {
            (float sin, float cos) = MathF.SinCos(i * MathF.PI / 4);
            float x = at.X + Beside * cos, z = at.Z + Beside * sin;
            if (ground.TryStand(x, z, at.Y, out float y) && MathF.Abs(y - at.Y) <= SameFloor) return new Vector3(x, y, z);
        }

        return at;
    }

    /// <summary>The calls of the engine's own test command for it: the death is then found and told as any other.</summary>
    public void Kill(CharacterId id)
    {
        if (current() is not { } world || !world.Characters.TryResolveNext(id, out int slot) || world.Characters.Cold(slot)?.Medical is not { } medical) return;

        medical.Kill();
        TaskStart.Stand(world.Characters, slot);
        world.Characters.Next[slot].Velocity = Vector3.Zero;
    }

    /// <summary>The engine charges a death without a striker to whoever last beat the dead one down, however long ago (<c>CombatSystem.Died</c>), with its faction's anger.</summary>
    public void EndLife(CharacterId id)
    {
        if (current() is { } world && world.Characters.TryResolveNext(id, out int slot) && world.Characters.Cold(slot) is { } cold) cold.DefeatedBy = CharacterId.None;
        Kill(id);
    }

    public void Talk(CharacterId talker, CharacterId target)
    {
        if (current() is { } world) world.Defer(new TalkOrder(talker, target) { Tick = world.Tick + 1 });
    }

    public void Say(CharacterId speaker, CharacterId target, int dialogueEvent, string? dialogue = null)
    {
        if (current() is { } world) world.Defer(new DialogueEvent(speaker, target, dialogueEvent, dialogue) { Tick = world.Tick + 1 });
    }

    public string? Lead(CharacterId id)
    {
        if (current() is not { } world || !world.Characters.TryResolveNext(id, out int slot) || world.Characters.Cold(slot) is not { } cold)
            return "the character is not in the world";
        if (world.Squads.Find(cold.SquadId) is not { } squad) return "the character is in no squad";

        // What a portrait dropped with Shift held on the squad's first place sends.
        world.Defer(new MoveToSquadCommand(id, squad.Id, 0, Swap: true) { Tick = world.Tick + 1 });
        return null;
    }
}
