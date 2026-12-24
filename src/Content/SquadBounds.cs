using Meitou.Data;
using Meitou.Data.Fcs;
using Meitou.Data.Gameplay;
using Meitou.Simulation.Factions;

namespace MeitouChildrenOfKenshi;

/// <summary>
/// The fewest and most members a squad template allows, for each character record and for the whole squad: what <c>cok-census</c>
/// holds a loaded squad against (spec/content-engine.md 15). The counts are the engine's own (<c>SquadFactory</c>), so the squad
/// size setting is in them. A template's slaves, prisoners and housemates are squads of their own and are not in it.
/// </summary>
public sealed class SquadBounds
{
    private readonly Dictionary<string, (int Least, int Most)> _records = new(StringComparer.Ordinal);

    public IReadOnlyDictionary<string, (int Least, int Most)> Records => _records;

    public int Least { get; private set; }

    public int Most { get; private set; }

    /// <param name="multiplier">The setting "Squad size" as the population has it.</param>
    public static SquadBounds Of(GameDatabase db, SquadTemplate template, float multiplier)
    {
        var bounds = new SquadBounds();
        if (template.Leader is { } leader) bounds.Entry(db, leader.Id, 1, 1);

        foreach (IReadOnlyList<RecordLink> list in (IReadOnlyList<RecordLink>[])[template.Squad, template.Squad2, template.Animals, template.Animals2])
        {
            foreach (RecordLink entry in list)
            {
                bounds.Entry(db, entry.Id, SquadFactory.Most(entry.V0, 0, multiplier, template.DontMultiply),
                    SquadFactory.Most(entry.V0, entry.V1, multiplier, template.DontMultiply));
            }
        }

        // The random picks: each pick can be anyone of the list, so a record has only an upper bound and the number of picks counts
        // for the whole squad. One whose world state does not hold is passed over, so only a list with someone always allowed has a
        // lower bound.
        int fewest = template.NumRandomChars, most = Math.Max(template.NumRandomChars, template.NumRandomCharsMax);
        RecordLink[] pool = [.. template.ChooseFrom.Where(entry => SquadFactory.PickWeight(entry) > 0 && db.Find(entry.Id) is not null)];
        if (pool.Length == 0 || most <= 0) return bounds;

        foreach (string id in pool.Select(static entry => entry.Id).Distinct(StringComparer.Ordinal)) bounds.Allow(db, id, 0, most);
        bounds.Most += most;
        if (pool.Any(entry => db.Find(entry.Id)!.GetReferences("world state").Count == 0 && !UniqueCharacters.IsUnique(db.Find(entry.Id)))) bounds.Least += fewest;
        return bounds;
    }

    private void Entry(GameDatabase db, string id, int least, int most)
    {
        if (most <= 0 || db.Find(id) is null) return;

        // A unique stays out when it is in the world already or dead, so nobody has to be there.
        if (UniqueCharacters.IsUnique(db.Find(id))) least = 0;
        Allow(db, id, least, most);
        Least += least;
        Most += most;
    }

    private void Allow(GameDatabase db, string id, int least, int most)
    {
        Add(id, least, most);

        // The one the engine puts in a unique's place (the first "unique replacement spawn").
        if (UniqueCharacters.IsUnique(db.Find(id)) && db.Find(id)!.GetReferences("unique replacement spawn") is { Count: > 0 } instead)
            Add(instead[0].TargetStringId, 0, most);
    }

    private void Add(string id, int least, int most)
    {
        (int Least, int Most) now = _records.GetValueOrDefault(id);
        _records[id] = (now.Least + least, now.Most + most);
    }

    /// <summary>
    /// What is wrong with a squad of these members, one text for each fault; empty when it fits.
    /// Choice: "the template's member bounds" are read as a lower and an upper one for each record and for the whole squad, and a
    /// member whose record the template does not list is a fault too. A squad that lacks no more than it has lost since it was made
    /// is not short: the command is there for wrong spawns, and a death is none. The other way: the number of members alone.
    /// </summary>
    /// <param name="made">With how many the squad was made (<c>Squad.SpawnSize</c>); 0 when the engine does not know it.</param>
    public IEnumerable<string> Faults(IReadOnlyList<string> members, int made)
    {
        int lost = Math.Max(0, made - members.Count);
        foreach (string id in _records.Keys.Union(members, StringComparer.Ordinal).Order(StringComparer.Ordinal))
        {
            int count = members.Count(member => member == id);
            if (!_records.TryGetValue(id, out (int Least, int Most) range)) yield return $"{id} n={count} not in the template";
            else if (count > range.Most || range.Least - count > lost) yield return $"{id} n={count} bounds={range.Least}-{range.Most}";
        }

        if (members.Count > Most || Least - members.Count > lost) yield return $"all n={members.Count} bounds={Least}-{Most}";
    }
}
