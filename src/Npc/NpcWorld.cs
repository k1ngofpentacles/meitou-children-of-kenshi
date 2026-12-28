using System.Numerics;
using Meitou.Simulation;
using Meitou.Simulation.Factions;
using Meitou.Simulation.Items;
using Meitou.Simulation.Population;

namespace MeitouChildrenOfKenshi;

/// <summary>What the naming of somebody who grew up has to know of its character record (design/npc.md 4.6).</summary>
/// <param name="Name">The record's name in the game's language.</param>
/// <param name="BaseName">The one it has in the data files.</param>
/// <param name="Named">Its people get a personal name when they are made.</param>
/// <param name="Races">The ids of the races it lists, whatever their weight.</param>
internal sealed record TemplateFacts(string Name, string BaseName, bool Named, IReadOnlyList<string> Races);

/// <summary>What the rules for children of the world ask of the engine beside what growth asks (<see cref="IGrowthWorld"/>): the four
/// facts the meeting needs, where the player looks from, the name of one that came of age, and who is gone for good. Asked in the serial step.</summary>
internal interface INpcWorld
{
    /// <summary>Whether a job that runs once in this many ticks runs in this one.</summary>
    bool Beat(int every, int phase);

    /// <summary>Where a character stands on the ground plane (x and z), as of the last tick; null when it is not in the world.</summary>
    Vector2? Place(CharacterId id);

    /// <summary>Where the player's camera is, on the ground plane; null without one (a headless world, a server).</summary>
    Vector2? View { get; }

    /// <summary>Whether the character record is one of a unique character.</summary>
    bool IsUnique(string templateId);

    /// <summary>The template of the squad a character is in; null for one in none.</summary>
    string? SquadTemplate(CharacterId id);

    /// <summary>The character record's facts for a name; null when the game's data has no such record.</summary>
    TemplateFacts? Template(string templateId);

    /// <summary>A name from the game's own list for the sex; null when there is none.</summary>
    string? RandomName(bool female, ulong roll);

    /// <summary>Gives a character this name, for good.</summary>
    void Rename(CharacterId id, string name);

    /// <summary>What a character wears, for <c>cok-npc worn</c>: the place and the item's record, in the order of the places.</summary>
    IReadOnlyList<(string Place, string Item)> Worn(CharacterId id);

    /// <summary>The lasting ids of everybody the game still keeps, dead or alive, in the world or stored out of it; null without a world. A walk through all of them.</summary>
    IReadOnlySet<long>? KeptIds();
}

/// <summary>The engine's side of <see cref="INpcWorld"/>.</summary>
/// <param name="current">The world of the call that is running; null before the first.</param>
internal sealed class NpcWorld(Func<World?> current, PopulationData? data) : INpcWorld
{
    public bool Beat(int every, int phase) => current()?.Beat(every, phase) == true;

    public Vector2? Place(CharacterId id)
    {
        if (current() is not { } world || id.IsNone || !world.Characters.TryResolveNext(id, out int slot)) return null;

        // One that came into the world in this very tick has no last tick: it is asked again at the next test.
        ref readonly CharacterHot last = ref world.Characters.Previous[slot];
        return last.Alive && last.Generation == id.Generation ? new Vector2(last.Position.X, last.Position.Z) : null;
    }

    public Vector2? View => current()?.ViewPosition is { } eye ? new Vector2(eye.X, eye.Z) : null;

    public bool IsUnique(string templateId) => UniqueCharacters.IsUnique(data?.Db.Find(templateId));

    public string? SquadTemplate(CharacterId id) =>
        current() is { } world && Cold(id) is { } cold
            ? world.Squads.Find(cold.SquadId)?.TemplateId
            : null;

    public TemplateFacts? Template(string templateId) => data?.Db.Find(templateId) is { } record
        ? new TemplateFacts(record.Name, record.BaseName, record.GetBool("named"), [.. record.GetReferences("race").Select(static race => race.TargetStringId)])
        : null;

    public string? RandomName(bool female, ulong roll) => data?.Appearances?.RandomName(female, roll);

    public void Rename(CharacterId id, string name)
    {
        if (Cold(id) is { } cold) cold.Name = name;
    }

    public IReadOnlyList<(string Place, string Item)> Worn(CharacterId id) => Cold(id)?.Inventory is { } inventory
        ? [.. inventory.Items.Where(static item => InventoryCommands.IsEquipmentSection(item.Section)).Select(static item => (item.Section, item.Record))
            .OrderBy(static worn => worn.Section, StringComparer.Ordinal).ThenBy(static worn => worn.Record, StringComparer.Ordinal)]
        : [];

    public IReadOnlySet<long>? KeptIds() => current()?.LastingIds.KeptIds().Select(Ids.Of).ToHashSet();

    private CharacterCold? Cold(CharacterId id) =>
        current() is { } world && !id.IsNone && world.Characters.TryResolveNext(id, out int slot) ? world.Characters.Cold(slot) : null;
}
