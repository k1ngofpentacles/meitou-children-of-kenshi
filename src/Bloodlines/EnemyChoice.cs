using System.Numerics;
using Meitou.Data.Gameplay;
using Meitou.Data.Gameplay.Ai;
using Meitou.Simulation;
using Meitou.Simulation.Ai;
using Meitou.Simulation.Combat;
using Meitou.Simulation.Crime;
using Meitou.Simulation.Perception;
using Meitou.Simulation.Population;
using Facts = Meitou.Simulation.Bodies.CharacterFacts;

namespace MeitouChildrenOfKenshi;

/// <summary>What a race counts as for those who go by it: the RACE field <c>sounds</c>, which every child race shares with its grown one.</summary>
internal enum Folk : byte
{
    Human,
    Shek,
    Hiver,
    Other,
}

/// <summary>
/// Whom enemies go after when there are children (design/childhood.md 4.12 o; answer 460 and the four cards of 2026-12-28). A child of the squad that
/// runs (4.12 n) is an enemy's last choice, and one that runs with nobody beside it is let go; whoever runs with an infant in her arms is chosen a
/// little later than the fighters beside her. Some attackers make no difference, by Kenshi's lore. The step works out who runs, and the game's two
/// filters, asked on any thread, only look that up. Nothing is saved: it all follows from the flight.
/// </summary>
public sealed class EnemyChoice(CokWorld world)
{
    /// <summary>What a running child scores less: the game's own number for a cripple, so that whoever stands is chosen first.</summary>
    internal const float ChildLess = 10;

    /// <summary>What whoever runs with an infant scores less, and what a mother who can nurse does (first values).</summary>
    internal const float CarrierLess = 2, NurseLess = 4;

    /// <summary>A manned turret scores on a scale of its own, on which 0 refuses: the shares that are left there of a child, a carrier and a nurse.</summary>
    internal const float ChildShare = 0.1f, CarrierShare = 0.8f, NurseShare = 0.6f;

    /// <summary>What a child scores less whose fight would be refused: below everybody else the attacker sees, so that he does not pick it and stand idle.</summary>
    internal const float RefusedLess = 100000;

    /// <summary>For how many ticks the table of who runs holds: when an error keeps the step from running, enemies choose as the game has it again.</summary>
    private const long Holds = 2;

    /// <summary>How near somebody of the squad has to stand for a running child not to be alone: the reach of the game's own choice in a fight (first value).</summary>
    internal const float Beside = 400;

    /// <summary>How an attacker's faction takes a child who runs.</summary>
    internal enum Manner : byte
    {
        /// <summary>Its last choice, and let go when it is alone.</summary>
        Spares,

        /// <summary>Its last choice, but it is chased alone too: those who take people.</summary>
        Takes,

        /// <summary>No difference, whoever it is.</summary>
        Everybody,

        /// <summary>No difference for a human child.</summary>
        Humans,

        /// <summary>No difference for a Shek or a Hiver child.</summary>
        Impure,
    }

    private readonly record struct Quarry(bool Child, bool Alone, bool Nurse, Folk Folk);

    // Written by the step alone, while nobody asks.
    private readonly Dictionary<CharacterId, Quarry> _quarries = [];
    private readonly Dictionary<string, Folk> _folk = [];

    private World? _engine;
    private PopulationData? _data;
    private Manner[] _manners = [];
    private string? _later, _spared;
    private bool _laterTold, _sparedTold, _anyAlone;
    private long _asOf;

    internal void Bind(World engine, PopulationData? data)
    {
        (_engine, _data) = (engine, data);
        _manners = data is null ? [] : [.. Enumerable.Range(0, data.Factions.Count).Select(at => MannerOf(data.FactionRecord(at).Id))];
        _folk.Clear();
        _quarries.Clear();
    }

    internal void Ready()
    {
        (_later, _spared, _laterTold, _sparedTold) = (null, null, false, false);
        _quarries.Clear();
    }

    /// <summary>
    /// The attackers who make a difference of their own, by faction record. The eaters and flayers have the game's goal to kidnap and cage; the
    /// machines spare nobody; the Holy Nation goes after an impure race to take it; the slavers take people (docs/children-exceptions-lore.md).
    /// </summary>
    internal static Manner MannerOf(string faction) => faction switch
    {
        // Cannibals, Fogmen, Fishmen (the Gurglers), Southern Hive.
        "518-gamedata.base" or "18893-rebirth.mod" or "96359-rebirth.mod" or "56777-Dialogue.mod" => Manner.Everybody,
        // Skeleton Legion, Old Machines, Thrall Masters, Broken Ones.
        "57737-rebirth.mod" or "42085-rebirth.mod" or "97613-rebirth.mod" or "64918-rebirth.mod" => Manner.Everybody,
        // Skin Bandits, Skeleton Bandits.
        "63028-Dialogue.mod" or "62792-rebirth.mod" => Manner.Humans,
        // The Holy Nation.
        "1083-gamedata.base" => Manner.Impure,
        // Slave Traders, Manhunters, Slave Hunters, Reavers.
        "1084-gamedata.base" or "54587-rebirth.mod" or "55101-rebirth.mod" or "62805-rebirth.mod" => Manner.Takes,
        _ => Manner.Spares,
    };

    /// <summary>Whether attackers of this manner go after somebody of that race as after anyone.</summary>
    internal static bool MakesNoDifference(Manner manner, Folk folk) => manner switch
    {
        Manner.Everybody => true,
        Manner.Humans => folk == Folk.Human,
        Manner.Impure => folk is Folk.Shek or Folk.Hiver,
        _ => false,
    };

    /// <summary>Whether this faction is none of those who hunt, take or flay somebody of that race: a child can be safe among its people (4.12 p).</summary>
    internal bool Spares(int faction, string? race) => MannerOf(faction) != Manner.Takes && !Hunts(faction, race);

    /// <summary>Whether this faction goes after somebody of that race as after anyone, so that its people are a danger to a child wherever they are.</summary>
    internal bool Hunts(int faction, string? race) => MakesNoDifference(MannerOf(faction), FolkOf(race));

    private Manner MannerOf(int faction) => (uint)faction < (uint)_manners.Length ? _manners[faction] : Manner.Spares;

    // ---- the step ----------------------------------------------------------------------------------------------------------------------------

    /// <summary>After <see cref="InfantDanger.Step"/>, which says who runs.</summary>
    internal void Step()
    {
        if (_engine is not { } engine) return;

        Tell("enemy passes over a child", _later, ref _laterTold);
        Tell("enemy lets a child run", _spared, ref _sparedTold);
        _quarries.Clear();
        (_asOf, _anyAlone) = (engine.Tick, false);
        foreach ((CharacterId id, bool young) in world.Danger.Running())
        {
            if (!engine.Characters.TryResolveNext(id, out int slot) || engine.Characters.Cold(slot) is not { } cold) continue;

            // Choice: of who runs with an infant the infant's race counts for the exceptions, because it is the infant they would be after.
            if (young) _quarries[id] = new Quarry(true, false, false, FolkOf(cold.Race?.StringId));
            else if (engine.Characters.TryResolveNext(cold.Carrying, out int infant) && world.Carry.InfantOf(id) is not null)
                _quarries[id] = new Quarry(false, false, world.Hunger.CanNurse(id), FolkOf(engine.Characters.Cold(infant)?.Race?.StringId));
        }

        // A second pass, because whether a child is alone depends on who else is one that runs.
        foreach ((CharacterId id, bool young) in world.Danger.Running())
        {
            if (!young || !_quarries.TryGetValue(id, out Quarry child) || !IsAlone(engine, id)) continue;

            _quarries[id] = child with { Alone = true };
            _anyAlone = true;
        }
    }

    /// <summary>
    /// Whether nobody else of the squad stands within <see cref="Beside"/> of this child. Choice: another child that runs is nobody to turn to, and
    /// neither is an animal, nor one who is down, in a cage or in a bed; who runs with an infant counts, because she is chased alone too.
    /// </summary>
    private bool IsAlone(World engine, CharacterId child)
    {
        CharacterTable table = engine.Characters;
        Vector3 at = table.Next[child.Slot].Position;
        int own = table.Cold(child.Slot)!.Faction;
        for (int slot = 0; slot < table.HighWater; slot++)
        {
            if (slot == child.Slot || table.Cold(slot) is not { IsPlayer: true } cold || cold.Faction != own || cold.Fighter is { IsAnimal: true } || Facts.TargetDown(cold)) continue;
            if (!table.Next[slot].Alive || Vector3.DistanceSquared(table.Next[slot].Position, at) > Beside * Beside) continue;
            if (!_quarries.TryGetValue(table.IdOf(slot), out Quarry other) || !other.Child) return false;
        }

        return true;
    }

    /// <summary>What a race counts as, by the game's own number of its voices.</summary>
    internal Folk FolkOf(string? race)
    {
        if (race is null) return Folk.Other;
        if (_folk.TryGetValue(race, out Folk known)) return known;

        return _folk[race] = _data?.Db.Find(race)?.GetInt("sounds", 3) switch { 0 => Folk.Human, 1 => Folk.Shek, 2 => Folk.Hiver, _ => Folk.Other };
    }

    /// <summary>Whose face the grown of a race have, for the looks of the old: the game's own number of the people's voices tells, as for <see cref="FolkOf"/>.
    /// Choice: Hivers and peoples of other mods keep their faces; the shapes and the furrows were made on the heads of humans and Shek.</summary>
    internal OldFace FaceOf(string race) => _data is null ? OldFace.Human : FolkOf(race) switch { Folk.Human => OldFace.Human, Folk.Shek => OldFace.Shek, _ => OldFace.None };

    private void Tell(string what, string? text, ref bool told)
    {
        if (told || text is null) return;

        told = true;
        world.Log($"first {what}: {text}");
    }

    // ---- the game's questions, on any thread --------------------------------------------------------------------------------------------------

    /// <summary>The score of somebody an attacker weighs up.</summary>
    internal float Score(World engine, in TargetScoreAsk ask)
    {
        if (!Weighs(engine, ask.Chooser, ask.Target, out Quarry quarry, out Manner manner)) return ask.Score;

        bool turret = ask.Kind == TargetChoiceKind.Turret;
        if (quarry.Child && _later is null) Interlocked.CompareExchange(ref _later, NamesOf(engine, ask.Chooser, ask.Target), null);
        return turret ? ask.Score * (quarry.Child ? ChildShare : quarry.Nurse ? NurseShare : CarrierShare)
            : ask.Score - (quarry.Alone && manner != Manner.Takes ? RefusedLess : quarry.Child ? ChildLess : quarry.Nurse ? NurseLess : CarrierLess);
    }

    /// <summary>
    /// Whether an attacker may take on somebody: not a child that runs alone, unless he is one who takes people or makes no difference.
    /// Choice: an arrest goes on whoever makes it, because it takes the child and is not a fight to the end; refused, the guard would stand there.
    /// </summary>
    internal bool Allows(World engine, in EngageAsk ask)
    {
        if (!Weighs(engine, ask.Attacker, ask.Target, out Quarry quarry, out Manner manner) || !quarry.Alone || manner == Manner.Takes || Arrests(engine, ask.Attacker, ask.Target)) return true;

        if (_spared is null) Interlocked.CompareExchange(ref _spared, NamesOf(engine, ask.Attacker, ask.Target), null);
        return false;
    }

    /// <summary>
    /// Whether the game passes over an attack on sight: every enemy this one knows of is a child he would let run. The game's finder for such a goal
    /// asks about the score and not about the fight, so he would keep the goal, stand there and walk after the child.
    /// </summary>
    internal bool PassedOver(World engine, in GoalDesireAsk ask)
    {
        if (!_anyAlone || ask.Kind != GoalDesireKind.Goal || !OnSight(ask.Type)) return false;
        if (engine.Characters.Cold(ask.Character.Slot) is not { IsPlayer: false } || Facts.Senses(engine, ask.Character.Slot) is not { } senses) return false;

        bool spared = false;
        SenseTag foes = ask.Type == TaskType.AttackEnemiesAndNeutrals ? SenseTag.Enemy | SenseTag.Neutral : SenseTag.Enemy;
        IReadOnlyList<SenseEntry> entries = senses.Entries;
        for (int i = 0; i < entries.Count; i++)
        {
            SenseEntry entry = entries[i];
            if ((entry.Tags & foes) == 0 || (entry.Tags & (SenseTag.Ko | SenseTag.Imprisoned)) != 0) continue;
            if (!Weighs(engine, ask.Character, new CharacterId(entry.Target, entry.Generation), out Quarry quarry, out Manner manner) || !quarry.Alone || manner == Manner.Takes)
                return false;

            spared = true;
        }

        return spared;
    }

    /// <summary>Whether he is arresting this one, by an order or by a goal of his own.</summary>
    private static bool Arrests(World engine, CharacterId guard, CharacterId target)
    {
        if (engine.Characters.Cold(guard.Slot)?.Ai?.Goal?.Task.Type == TaskType.ArrestTarget) return true;
        if (engine.SystemOf<ArrestSystem>() is not { } system) return false;

        IReadOnlyList<Arrest> arrests = system.Arrests;
        for (int i = 0; i < arrests.Count; i++)
        {
            if (arrests[i].Guard == guard && arrests[i].Target == target) return true;
        }

        return false;
    }

    /// <summary>
    /// Whether the rule has a say between the two: the target runs, and the attacker is a person, not of the player's, whose faction makes a
    /// difference. An animal goes after anyone (answer 460).
    /// </summary>
    private bool Weighs(World engine, CharacterId attacker, CharacterId target, out Quarry quarry, out Manner manner)
    {
        (quarry, manner) = (default, Manner.Spares);
        if (_quarries.Count == 0 || engine.Tick - _asOf > Holds || !_quarries.TryGetValue(target, out quarry)) return false;
        if (engine.Characters.Cold(attacker.Slot) is not { IsPlayer: false } cold || cold.Fighter is { IsAnimal: true }) return false;

        if ((uint)cold.Faction < (uint)_manners.Length) manner = _manners[cold.Faction];
        return !MakesNoDifference(manner, quarry.Folk);
    }

    private static string NamesOf(World engine, CharacterId attacker, CharacterId target) =>
        $"{engine.Characters.Cold(attacker.Slot)?.Name} {engine.Characters.Cold(target.Slot)?.Name}";

    /// <summary><c>cok-weigh</c>: the two answers above for this pair, a score of 100 being asked for a fight and one of 1 for a turret.</summary>
    internal string Weigh(CharacterId attacker, CharacterId target)
    {
        World engine = _engine ?? throw new CommandError(CommandTable.NotReadyError);
        float score = Score(engine, new TargetScoreAsk(engine.Tick, attacker, target, TargetChoiceKind.Fight, default, 100));
        float turret = Score(engine, new TargetScoreAsk(engine.Tick, attacker, target, TargetChoiceKind.Turret, default, 1));
        bool allows = Allows(engine, new EngageAsk(engine.Tick, attacker, target, EngageKind.Start, false, false));
        int faction = engine.Characters.Cold(attacker.Slot)?.Faction ?? -1;
        string manner = (uint)faction < (uint)_manners.Length ? _manners[faction].ToString() : "-";
        return string.Create(System.Globalization.CultureInfo.InvariantCulture,
            $"manner={manner} quarry={Tell(target)} folk={(_quarries.TryGetValue(target, out Quarry quarry) ? quarry.Folk.ToString() : "-")} less={100 - score:0.##} turret={turret:0.##} fights={(allows ? "yes" : "no")}");
    }

    /// <summary>
    /// <c>cok-hunters</c>: how many outside the squads know of this one now and hold a goal to attack on sight, how near the nearest of them is, and
    /// how many know of it at all. One whose fight is refused and who keeps the goal stands there or walks after it; the attacker count shows neither.
    /// </summary>
    internal string Hunters(CharacterId whom)
    {
        World engine = _engine ?? throw new CommandError(CommandTable.NotReadyError);
        CharacterTable table = engine.Characters;
        Vector3 at = table.Next[whom.Slot].Position;
        (int hunt, int know, float near) = (0, 0, float.PositiveInfinity);
        for (int slot = 0; slot < table.HighWater; slot++)
        {
            if (table.Cold(slot) is not { IsPlayer: false } cold || Facts.TargetDown(cold) || Facts.Senses(engine, slot) is not { } senses) continue;
            if (!senses.Entries.Any(entry => entry.Now && entry.Target == whom.Slot && (entry.Tags & SenseTag.Enemy) != 0)) continue;

            know++;
            if (cold.Ai?.Goal?.Task.Type is not { } goal || !OnSight(goal)) continue;

            hunt++;
            near = Math.Min(near, Vector3.Distance(table.Next[slot].Position, at));
        }

        return string.Create(System.Globalization.CultureInfo.InvariantCulture, $"hunt={hunt} nearest={(hunt > 0 ? near : 0):0} know={know}");
    }

    /// <summary>The goals by which people attack whom they see: attack enemies, enemies and neutrals, and territorial aggression.</summary>
    private static bool OnSight(TaskType goal) =>
        goal is TaskType.AttackEnemies or TaskType.AttackEnemiesAndNeutrals or TaskType.TerritorialAggressionButDontLeaveHome;

    /// <summary>Of <c>cok-danger</c>: what an attacker finds in this one.</summary>
    internal string Tell(CharacterId id) =>
        !_quarries.TryGetValue(id, out Quarry quarry) ? "-" : quarry.Child ? quarry.Alone ? "child-alone" : "child" : quarry.Nurse ? "nurse" : "carrier";
}
