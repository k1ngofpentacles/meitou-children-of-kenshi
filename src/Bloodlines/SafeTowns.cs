using System.Numerics;
using Meitou.Data;
using Meitou.Data.Gameplay;
using Meitou.Data.Gameplay.Ai;
using Meitou.Data.World;
using Meitou.Simulation;
using Meitou.Simulation.Bodies;
using Meitou.Simulation.Construction;
using Meitou.Simulation.Crime;
using Meitou.Simulation.Locks;
using Meitou.Simulation.Population;
using Meitou.Simulation.Production;
using Facts = Meitou.Simulation.Bodies.CharacterFacts;

namespace MeitouChildrenOfKenshi;

/// <summary>
/// Which towns a child of the squad is safe in, and which house of such a town it goes into (design/childhood.md 4.12 p, points 3 and 4; answers 530,
/// 536 and 537). A town is friendly when its faction is no enemy; the exceptions are what the game's own lines and goals say of such a child, whatever
/// the standing. Everything is read from the game's data at each look, so that a town that has changed hands is judged by who holds it now.
/// </summary>
internal sealed class SafeTowns(CokWorld world)
{
    private const string HolyNation = "1083-gamedata.base", UnitedCities = "defaultEmpireFactionSID", ShinobiThieves = "14491-rebirth.mod", HeroesLeague = "42264-gamedata.base", Greenlander = "17-gamedata.quack";

    /// <summary>Peoples who are nobody's enemy by the numbers and have a talk by which they attack a stranger they see: the Berserkers ("Now you'll bleed for
    /// Kral!"), the Band of Bones ("Those who enter do not leave, outsider"), the Preacher's cult ("bleed the filthy outlander") and the Swamp Ninjas.</summary>
    private static readonly string[] Ambushers = ["42257-rebirth.mod", "56595-Dialogue.mod", "97072-Dialogue.mod", "51638-rebirth.mod"];

    /// <summary>Below this the game's people call somebody starving (dialogue condition 71).</summary>
    private const float Starving = 1.7f;

    /// <summary>A town the child can go to: its middle, how far its edge is, its site (none: an outpost of the player's own), and whether somebody who is a
    /// danger to it is on his feet there now. Before a town is loaded nobody is in it, so that is known only from near by.</summary>
    internal readonly record struct Town(Vector2 Middle, float Radius, float Far, string Name, TownSite? Site, bool Disturbed);

    /// <summary>A house it can go into and stay in: a place inside, and whose it is.</summary>
    internal readonly record struct Shelter(string House, Vector3 Place, string Name);

    // What is read from the records once: whether a squad keeps a house that never shuts, and whether a town's own people take or attack strangers.
    private readonly Dictionary<string, bool> _openAlways = [];
    private readonly Dictionary<TownData, People> _people = new(ReferenceEqualityComparer.Instance);

    /// <summary>Who lives in a town: whether its own people take or attack strangers, and the other factions there.</summary>
    private sealed record People(bool Takes, int[] Others);

    private World? _engine;
    private PopulationData? _data;
    private AiDatabase? _goals;

    internal void Bind(World engine, PopulationData? data)
    {
        (_engine, _data, _goals) = (engine, data, data is null ? null : new AiDatabase(data.Db));
        _openAlways.Clear();
        _people.Clear();
    }

    // ---- towns -------------------------------------------------------------------------------------------------------------------------------

    /// <summary>The towns within <paramref name="reach"/> of <paramref name="here"/>, by their edge, in which this child is safe but for who is there just now.</summary>
    internal IEnumerable<Town> Within(CharacterCold child, Vector2 here, float reach)
    {
        if (_engine is not { } engine) yield break;

        foreach (PlayerTown town in engine.Buildings.Towns)
        {
            Vector2 middle = new(town.Position.X, town.Position.Z);
            float far = Math.Max(0, Vector2.Distance(here, middle) - town.Radius);
            if (far <= reach && town.Owner == child.Faction && !town.Twin && !engine.Buildings.IsTownHibernated(town.Number))
                yield return new Town(middle, town.Radius, far, town.Name, null, Disturbs(engine, child, middle, town.Radius / 2) is not null);
        }

        if (_data is not { } data) yield break;
        foreach (TownSite site in data.Sites)
        {
            Vector2 middle = new(site.Position.X, site.Position.Z);
            float far = Math.Max(0, Vector2.Distance(here, middle) - site.Town.Radius);
            if (far <= reach && WhyNot(site, child) is null)
                yield return new Town(middle, site.Town.Radius, far, site.Town.Name, site, Disturbs(engine, child, middle, site.Town.Radius / 2) is not null);
        }
    }

    /// <summary>Whether a place lies in a town this child is not safe in, while the child itself is outside of it: then it does not go there to anybody either
    /// (answer 537: a Shek child does not go to a town of the Holy Nation).</summary>
    internal bool Bars(CharacterCold child, Vector2 here, Vector2 place)
    {
        if (_data is not { } data) return false;

        foreach (TownSite site in data.Sites)
        {
            float radius = site.Town.Radius;
            if (Vector2.Distance(Middle(site), place) > radius || !IsSettled(site) || Vector2.Distance(Middle(site), here) <= radius) continue;
            if (data.FactionOfSite(site.Index) >= 0 && WhyNot(site, child) is not null) return true;
        }

        return false;
    }

    /// <summary>Why this child is not safe in a town, whoever is there just now, in a word or two for <c>cok-haven</c>; null: it is.</summary>
    internal string? WhyNot(TownSite site, CharacterCold child)
    {
        if (_engine is not { } engine || _data is not { } data) return "no world";
        if (!IsSettled(site)) return "no town";
        if (data.FactionOfSite(site.Index) is not (>= 0 and var owner)) return "nobody's";
        if (owner == child.Faction) return null;

        // Hideouts and strongholds: the game's people call whoever comes in there an intruder.
        if (!site.Town.IsPublic) return "closed to strangers";
        if (WhyNot(engine, data, owner, child) is { } why) return why;

        People people = PeopleOf(data, site);
        if (people.Takes) return "its people take or attack strangers";
        return people.Others.FirstOrDefault(other => Attacks(data, other, child) || data.Relations.IsHostile(child.Faction, other), -1) is >= 0 and var gang
            ? data.FactionRecord(gang).Name + " live there" : null;
    }

    /// <summary>
    /// Why this child is not safe among the people of a faction. Each row is a line or a goal of the game's own; the design has them with their records.
    /// Choice: "friendly" is read as "not an enemy", because hardly any faction starts above 0 (answer 537).
    /// </summary>
    private string? WhyNot(World engine, PopulationData data, int owner, CharacterCold child)
    {
        if (owner == child.Faction) return null;
        if (data.Relations.IsHostile(child.Faction, owner) || data.Relations.IsHostile(owner, child.Faction)) return "enemy";
        if (!world.Enemies.Spares(owner, child.Race?.StringId) || Attacks(data, owner, child)) return "its people";

        // A slave who has got away is tagged again by whoever is not against slavery; whoever is wanted is arrested where the price stands.
        FactionData faction = data.FactionRecord(owner);
        if (child.SlaveState != 0 && !faction.AntiSlavery) return "a slave who got away";
        if (engine.SystemOf<CrimeSystem>()?.IsWantedBy(child, owner) == true) return "wanted";

        // "The Skeletons walk among us!": they attack whoever has a robot limb. "The sacred lands cannot have wild women running loose without husbandly
        // guidance"; and a child on its way back walks alone.
        if (faction.Id == HolyNation && child.Medical?.Parts.Any(static part => part.Limb == LimbState.Replaced) == true) return "robot limb";
        if (faction.Id == HolyNation && child.Appearance?.Female == true) return "a girl alone";

        // "You know poverty is illegal in United City land, correct?": the guards arrest the starving; a Hiver is as thin to them as any Hiver.
        return faction.Id == UnitedCities && child.Medical is { Hunger: < Starving } && world.Enemies.FolkOf(child.Race?.StringId) is Folk.Human or Folk.Shek ? "starving" : null;
    }

    /// <summary>Whether the people of a faction attack this child on sight, whatever the standing. The United Heroes League goes after everybody but
    /// Greenlanders ("This is OUR land"); its gangs live in most cities of the United Cities and sit in the bars there by day.</summary>
    private bool Attacks(PopulationData data, int faction, CharacterCold child) => world.Enemies.Hunts(faction, child.Race?.StringId) || data.FactionRecord(faction).Id switch
    {
        HeroesLeague => GrownRace(child) != Greenlander,
        var id => Ambushers.Contains(id),
    };

    private string? GrownRace(CharacterCold child) => child.Race is { } race ? world.Races.ByChildRace(race.StringId)?.AdultRaceId ?? race.StringId : null;

    /// <summary>
    /// Whether the town's own people have the goal to kidnap, to take slaves, or to attack whom they do not know (a camp of slaves that is called a village,
    /// the Holy Mines, is one of them); and who else lives there. That slavers do does not count: they have a shop in most cities of the United Cities and
    /// let free people be.
    /// </summary>
    private People PeopleOf(PopulationData data, TownSite site)
    {
        if (_people.TryGetValue(site.Town, out People? known)) return known;

        bool takes = false;
        HashSet<int> others = [];
        foreach (string squad in site.Town.Residents.Concat(site.Town.BarSquads).Select(static link => link.Id))
        {
            if (data.Db.Find(squad) is not { } record) continue;
            if (OwnerOf(record) is { } own && own != site.Town.Faction) others.Add(data.FactionIndex(own));
            else takes |= GoalsOf(record).Any(static goal => goal is TaskType.FinalKidnapperCageJob or TaskType.FindAndKidnap or TaskType.CaptureNewSlaves or TaskType.AttackEnemiesAndNeutrals);
        }

        return _people[site.Town] = new People(takes, [.. others.Where(static other => other >= 0).Order()]);
    }

    /// <summary>
    /// Who is on his feet in the inner half of a town and a danger to this child: an enemy of the player's, or one who goes after a child of its people
    /// whatever the standing (4.12 o, point 3), a patrol of the Holy Nation's for a Shek child for example. Choice: slavers are not looked at here.
    /// </summary>
    private string? Disturbs(World engine, CharacterCold child, Vector2 middle, float radius)
    {
        if (_data is not { } data) return null;

        CharacterTable table = engine.Characters;
        for (int slot = 0; slot < table.HighWater; slot++)
        {
            if (table.Cold(slot) is not { IsPlayer: false } cold || !table.Next[slot].Alive) continue;
            if (!data.Relations.IsHostile(child.Faction, cold.Faction) && !Attacks(data, cold.Faction, child)) continue;

            Vector3 at = table.Next[slot].Position;
            if (Vector2.Distance(new Vector2(at.X, at.Z), middle) <= radius && !Facts.TargetDown(cold)) return "danger there: " + cold.Name;
        }

        return null;
    }

    /// <summary>Not a ruin, a camp of slaves, a prison or a nest.</summary>
    private static bool IsSettled(TownSite site) => site.Town.Type is TownType.Town or TownType.Village or TownType.Outpost or TownType.Military;

    private static Vector2 Middle(TownSite site) => new(site.Position.X, site.Position.Z);

    // ---- houses ------------------------------------------------------------------------------------------------------------------------------

    /// <summary>
    /// The house of a town the child goes into: the nearest shop or bar that never shuts, or the tower of the Shinobi Thieves when the player has joined
    /// them (answer 536). None: the town has no such house, and it stays in the middle of the town.
    /// Choice: not a shop that shuts at night. Its people lock up from midnight to six, and whoever stands inside then is a trespasser to them. Bars are
    /// open day and night, and so are the towers.
    /// </summary>
    /// <param name="keep">The house it is on its way to already: that one, as long as it will do, or two houses would take turns on a way round walls.</param>
    internal Shelter? ShelterIn(TownSite site, CharacterCold child, Vector2 here, string? keep = null)
    {
        if (_engine is not { } engine || _data is not { } data) return null;

        Shelter? nearest = null;
        float best = float.PositiveInfinity;
        int thieves = data.FactionIndex(ShinobiThieves), owner = data.FactionOfSite(site.Index);
        LockSystem? locks = engine.SystemOf<LockSystem>();
        foreach (TownBuilding house in site.Buildings)
        {
            if (!house.HasInterior || house.IsWall || house.InsideOf is not null) continue;

            float far = house.Key == keep ? -1 : Vector2.Distance(here, new Vector2(house.Position.X, house.Position.Z));
            if (far >= best) continue;

            // Whose home it is, not who moved in last: the guards of a bar can come after its people.
            if (engine.Fixtures.HomeTemplate(data, site.Index, house) is not { Length: > 0 } squad || data.Db.Find(squad) is not { } record) continue;

            int people = OwnerOf(record) is { } own ? data.FactionIndex(own) : owner;
            bool tower = people >= 0 && people == thieves;
            if (tower ? !data.ThievesGuildMember(child.Faction) || Shuts(record) : !StaysOpen(record)) continue;
            if (people < 0 || WhyNot(engine, data, people, child) is not null) continue;
            if (engine.Fixtures.IsDestroyed(house) || engine.Fixtures.AllDoorsLocked(house.Key) || locks?.IsHouseLocked(engine, house.Key) == true) continue;

            // Where guests stand; a house without such a place has nothing to stand at.
            if (house.Of(HomeSpotKind.General).Select(static spot => (Vector3?)spot.Position).FirstOrDefault() is not { } place) continue;
            (nearest, best) = (new Shelter(house.Key, place, record.Name), far);
        }

        return nearest;
    }

    /// <summary>A shop or a bar whose people never lock up.</summary>
    private bool StaysOpen(GameRecord squad)
    {
        if (_openAlways.TryGetValue(squad.StringId, out bool known)) return known;

        return _openAlways[squad.StringId] = GoalsOf(squad).Contains(TaskType.StandAtShopkeeperNode) && !Shuts(squad);
    }

    private bool Shuts(GameRecord squad) => GoalsOf(squad).Any(static goal => goal is TaskType.LockAllMyDoors or TaskType.LockAllMyDoorsFromOutside or TaskType.GoHomeAndGoToBedSecure);

    private IEnumerable<TaskType> GoalsOf(GameRecord squad) =>
        squad.GetReferences("AI packages").Select(link => _goals?.Package(link.TargetStringId)).OfType<AiPackage>().SelectMany(static package => package.Roles).SelectMany(static role => role)
            .Select(static goal => goal.Task.Type);

    private static string? OwnerOf(GameRecord squad) => squad.GetReferences("faction") is [var own, ..] ? own.TargetStringId : null;

    // -------------------------------------------------------------------------------------------------------------------------------------------

    /// <summary><c>cok-standing</c>, for a test: the player's rank with the Shinobi Thieves, or a price on a child's head with a faction.</summary>
    internal string Stand(CharacterId id, string what, string with, int amount)
    {
        if (_engine is not { } engine || _data is not { } data || engine.Characters.Cold(id.Slot) is not { } child) throw new CommandError(CommandTable.NotReadyError);
        if (what == "rank")
        {
            data.Relations.SetRankOf(child.Faction, data.FactionIndex(with), amount);
            return $"rank {data.Relations.RankOf(child.Faction, data.FactionIndex(with))} with {data.FactionRecord(data.FactionIndex(with)).Name}";
        }

        CrimeSystem crimes = engine.SystemOf<CrimeSystem>() ?? throw new CommandError(CommandTable.NotReadyError);
        if (amount > 0) crimes.AssignBounty(engine, id, data.FactionIndex(with), amount);
        else crimes.ClearBounty(engine, id, data.FactionIndex(with));
        return $"wanted {crimes.BountyOf(child, data.FactionIndex(with))} by {data.FactionRecord(data.FactionIndex(with)).Name}";
    }

    /// <summary><c>cok-haven</c>: whether a child is safe in a town, why not, and the house it would go into.</summary>
    internal string Tell(CharacterId id, string name)
    {
        if (_engine is not { } engine || _data is not { } data || engine.Characters.Cold(id.Slot) is not { } child) throw new CommandError(CommandTable.NotReadyError);
        TownSite site = data.Sites.FirstOrDefault(one => IsSettled(one) && one.Town.Name.Equals(name, StringComparison.OrdinalIgnoreCase)) ?? throw new CommandError($"no town of the name {name}");
        string? why = WhyNot(site, child) ?? Disturbs(engine, child, Middle(site), site.Town.Radius / 2);
        return $"{site.Town.Name} safe={(why is null ? "yes" : "no")} why={why ?? "-"} house={ShelterIn(site, child, Middle(site))?.Name ?? "-"}";
    }

    /// <summary>All settled towns by their answer for this child, for a look over the whole world.</summary>
    internal IEnumerable<string> TellAll(CharacterId id)
    {
        if (_engine is not { } engine || _data is not { } data || engine.Characters.Cold(id.Slot) is not { } child) throw new CommandError(CommandTable.NotReadyError);
        foreach (TownSite site in data.Sites.Where(IsSettled))
            yield return $"{site.Town.Name} [{data.FactionRecord(data.FactionOfSite(site.Index)).Name}] safe={(WhyNot(site, child) is { } why ? "no why=" + why : "yes")} house={ShelterIn(site, child, Middle(site))?.Name ?? "-"}";
    }
}
