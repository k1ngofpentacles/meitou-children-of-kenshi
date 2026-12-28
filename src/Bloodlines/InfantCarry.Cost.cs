using System.Globalization;
using Meitou.Data.Gameplay;
using Meitou.Data.Gameplay.Bodies;
using Meitou.Simulation;
using Meitou.Simulation.Bodies;
using Meitou.Simulation.Carrying;
using Meitou.Simulation.Combat;
using Meitou.Simulation.Player;

namespace MeitouChildrenOfKenshi;

/// <summary>
/// What carrying an infant costs (design/childhood.md 4.12 f; answer 204, "No crossbow, weaker skills"), on top of what the game's own carrying
/// takes. It holds for anyone who carries one: the ranged switch is kept off, the skills have the penalty of a missing arm
/// (<see cref="OneArm"/>), the infant weighs what a small child weighs in place of a grown body, and the State line says it.
/// </summary>
public sealed partial class InfantCarry
{
    /// <summary>What an infant weighs in kilograms at its birth, and how much more just before it joins (V78 f, first values).</summary>
    internal const double BornWeight = 4, WeightGain = 10;

    /// <summary>The mod's amount on a carrier's capacity; the keys are shared by every mod.</summary>
    internal const string LoadKey = "MeitouChildrenOfKenshi.infant";

    /// <summary>The word on the State line of whoever carries an infant, a text of the catalogue (design/interface.md 3.10).</summary>
    internal const string Carries = "Carrying an infant";

    /// <summary>
    /// That word as the game knows it: a status effect without amounts, which the game saves with the character.
    /// Choice: in the line's plain colour and without a description under it; the design gives the word alone.
    /// </summary>
    internal static readonly StatusEffect Status = new("MeitouChildrenOfKenshi.carrying-infant", Carries) { Tags = ["derived"] };

    private const string FirstCost = "cost of carrying";

    private readonly record struct Carrier(Child Infant, CharacterId Id, CharacterCold Cold);

    // Who has the word and the amount on the capacity since the last step. Null: not known yet, in a new world. After cok-state restart it is known.
    private CharacterId[]? _costs;

    private readonly List<Carrier> _carriers = [];
    private readonly List<MedicalState> _bodies = [];

    /// <summary>The weight of an infant, in a straight line over its carried days.</summary>
    internal static double Weight(double progress) => BornWeight + WeightGain * progress;

    /// <summary>
    /// The kilograms added to a carrier's capacity (V144, n5), so that the infant counts as <paramref name="weight"/> although the engine counts
    /// <paramref name="counted"/> for any body: the load as the engine has it is then the same share of the capacity as the load should be of the
    /// capacity without these kilograms, and by that share alone the engine slows and tires a carrier.
    /// </summary>
    internal static double Extra(double capacity, double load, double weight, double counted) => capacity * (counted - weight) / (load + weight);

    /// <summary>The last part of the step.</summary>
    private void Costs()
    {
        _carriers.Clear();
        _bodies.Clear();
        foreach (Child infant in _infants)
        {
            if (Cold(Engine.LastingIds.Find(Ids.To(infant.Lasting)), out _) is not { } body || IsDead(body) || Cold(body.CarriedBy, out _) is not { Stats: not null, Medical: { } medical } cold) continue;

            _carriers.Add(new Carrier(infant, body.CarriedBy, cold));
            _bodies.Add(medical);
        }

        // Before the load, which the penalty is a part of.
        OneArm.Set(_bodies);

        GiveBack();
        foreach (CharacterId id in _costs ?? Marked())
        {
            if (_carriers.Exists(carrier => carrier.Id == id) || Cold(id, out _) is not { Stats: { } stats }) continue;

            stats.CarryModifiers.Remove(LoadKey, CarryTerm.Kilograms);
            Status.Remove(Engine, id);
        }

        foreach (Carrier carrier in _carriers)
        {
            try
            {
                Burden(carrier);
            }
            catch (Exception e)
            {
                // One carrier's error skips that carrier for this step and nobody else.
                world.Failed("the cost of carrying an infant", e);
            }
        }

        // A steady step makes no array.
        bool same = _costs?.Length == _carriers.Count;
        for (int i = 0; same && i < _carriers.Count; i++) same = _costs![i] == _carriers[i].Id;
        if (!same) _costs = [.. _carriers.Select(static carrier => carrier.Id)];
    }

    /// <summary>Everybody who has the word from a save: the carriers, and somebody whom the mod did not see let go, because it was not there.</summary>
    private CharacterId[] Marked()
    {
        var marked = new List<CharacterId>();
        CharacterTable table = Engine.Characters;
        for (int slot = 0; slot < table.HighWater; slot++)
        {
            if (table.Next[slot].Alive && table.Cold(slot)?.Stats is { } stats && Status.On(stats) is not null) marked.Add(new CharacterId(slot, table.Next[slot].Generation));
        }

        return [.. marked];
    }

    /// <summary>
    /// Whoever does not carry the infant any more gets the ranged switch back, on, because the mod notes only a switch it has turned off. The note is
    /// the infant's and is saved, so this goes by all children: one that has joined has given her up too.
    /// </summary>
    private void GiveBack()
    {
        foreach (Child child in world.Children.Values)
        {
            if (child.RangedOffFor is not long her || StillCarries(child, her)) continue;

            if (Cold(Engine.LastingIds.Find(Ids.To(her)), out _) is { } cold) cold.Orders = Orders.After(cold.Orders, CharacterOrders.Ranged, on: true);
            child.RangedOffFor = null;
            world.Touch();
        }
    }

    // Not a lambda in the loop above: one that holds the child is made for every child of the world at every step, and a steady step makes nothing
    // (design/tests.md 7.1; npc-cost counts it).
    private bool StillCarries(Child infant, long her)
    {
        foreach (Carrier carrier in _carriers)
        {
            if (carrier.Infant == infant && Ids.Of(carrier.Cold.LastingId) == her) return true;
        }

        return false;
    }

    /// <summary>
    /// Choice: a switch that was off and that the player puts on while she carries is turned off again like any other, and is on afterwards, as the
    /// player has set it last. The design has "as it was".
    /// </summary>
    private void Burden(in Carrier carrier)
    {
        (Child infant, CharacterId id, CharacterCold cold) = carrier;

        // The switch is the player's alone; anybody else always shoots.
        if (cold.IsPlayer && Orders.Has(cold, CharacterOrders.Ranged))
        {
            cold.Orders = Orders.After(cold.Orders, CharacterOrders.Ranged, on: false);
            if (infant.RangedOffFor is null)
            {
                infant.RangedOffFor = Ids.Of(Engine.LastingIds.GetOrGive(id));
                world.Touch();
            }
        }

        if (Status.On(cold.Stats!) is null) Status.Apply(Engine, id, double.PositiveInfinity);

        double counted = Counted, weight = Weight(world.Infant.Progress(infant, world.Clock.Day)), load = Load(cold);
        CarryModifiers modifiers = cold.Stats!.CarryModifiers;
        modifiers.Remove(LoadKey, CarryTerm.Kilograms);
        double extra = CapacityHidden(id, cold) ? counted - weight : Extra(Capacity(cold), load, weight, counted);
        modifiers.Set(LoadKey, CarryTerm.Kilograms, (float)extra);

        // The words are made once and not at every step.
        if (!_told.Contains(FirstCost)) First(FirstCost, string.Create(CultureInfo.InvariantCulture, $"{cold.Name} with {Label(infant)}, {weight:0.##} kg for the game's {counted:0.##}, capacity +{extra:0.##}"));
    }

    private GameConstants Constants => Engine.SystemOf<CarrySystem>()!.Constants;

    /// <summary>What the engine counts for any carried body.</summary>
    private double Counted => Constants.CarryPersonWeight;

    /// <summary>What she has with her, as the engine's body step weighs it (<c>PlayerRoster.WeightOf</c>, internal): her things, with the one the
    /// player has just lifted out of them with the mouse.</summary>
    private double Load(CharacterCold cold)
    {
        if (cold.Inventory is not { } inventory) return 0;

        bool alive = cold.Medical is not { Dead: true };
        double load = inventory.ContentWeight(skipDeath: alive);
        foreach (PlayerSeat seat in Engine.Players.Seats) load += inventory.HeldWeight(seat.Held, skipDeath: alive);
        return load;
    }

    /// <summary>What she can carry, with the penalty of the arm and with what other mods have put on her <see cref="CarryModifiers"/>.</summary>
    private double Capacity(CharacterCold cold)
    {
        CharacterStats stats = cold.Stats!;
        float own = Encumbrance.Capacity(Constants, stats.Strength, cold.Medical!.StatMultiplier(StatsEnumerated.Strength));
        return Math.Max(own * (1 + stats.CarryModifiers.Scale) + stats.CarryModifiers.Kilograms, 0);
    }

    /// <summary>
    /// Whether another mod changes her capacity through the engine's table of modifiers: what comes of it is internal to the engine, so she gets
    /// the plain difference of the two weights, as V144, n5 has it for a capacity that cannot be read.
    /// Choice: for her alone, and only then; working the table out here would be a copy of the engine's own code.
    /// </summary>
    private bool CapacityHidden(CharacterId id, CharacterCold cold)
    {
        static bool Changes(ModifierSet set) => set.All.Any(static modifier => modifier.Target == ModifierTarget.Of(BodyNumber.Carry));

        ModifierTable table = Engine.Modifiers;
        return table.Active && cold.Race is { } race && (Changes(table.ForCharacter(id)) || Changes(table.ForRace(race.StringId)) || (race.GroupId.Length > 0 && Changes(table.ForRaceGroup(race.GroupId))));
    }

    /// <summary>
    /// The line of <c>cok-carrier</c>: the ranged switch, the words on the State line, the load without a carried body, the capacity as the game has
    /// it and how much of it is the mod's, the share of the full speed that the load leaves, and the skills as the fight reads them.
    /// </summary>
    internal int? PaceOf(CharacterId id) => Cold(id, out _)?.RunSpeed;

    internal string? Describe(CharacterId id)
    {
        if (Cold(id, out int slot) is not { Stats: { } stats, Medical: { } medical } cold) return null;

        double extra = stats.CarryModifiers.All.Where(static modifier => modifier.Key == LoadKey).Sum(static modifier => modifier.Amount);
        string words = string.Join(", ", StatusEffects.Shown(stats, Engine.TickSeconds).Select(static view => view.Effect.Name));
        float Skill(StatsEnumerated stat) => StatGetter.Get(cold, stat, unmodified: false);
        return string.Create(CultureInfo.InvariantCulture, $"carrier {cold.Name}: ranged={(Orders.Has(cold, CharacterOrders.Ranged) ? "on" : "off")} state={(words.Length > 0 ? words : "-")} ")
            + string.Create(CultureInfo.InvariantCulture, $"load={Load(cold):0.####} capacity={Capacity(cold):0.####} extra={extra:0.####} factor={cold.Fighter?.EncumbranceFactor ?? 1:0.####} ")
            + string.Create(CultureInfo.InvariantCulture, $"strength={Skill(StatsEnumerated.Strength):0.####} dexterity={Skill(StatsEnumerated.Dexterity):0.####} ")
            + string.Create(CultureInfo.InvariantCulture, $"attack={CombatSystem.AttackSkill(Engine, slot) ?? 0:0.####} block={CombatSystem.MeleeDefence(Engine, slot) ?? 0:0.####} ")
            + $"arms={(medical.ArmWorks(left: true) ? "left" : "-")},{(medical.ArmWorks(left: false) ? "right" : "-")} weapon={cold.Fighter?.Weapon?.Data.StringId ?? "-"}";
    }

    /// <summary>The rows of the self-check <c>infant</c> about the load (design/tests.md 4.2): the weights, and the kilograms for a capacity of 60.</summary>
    internal static IEnumerable<string> Check()
    {
        (string What, double Got, double Expected)[] rows =
        [
            ("the load at the birth", Weight(0), 4), ("in the middle", Weight(0.5), 9), ("just before 3", Weight(1), 14),
            ("the kilograms at the birth, with a load of 20", Extra(60, 20, Weight(0), 30), 65), ("just before 3, with a load of 80", Extra(60, 80, Weight(1), 30), 10.2128),
            ("the share at the birth", (20 + 30) / (60 + Extra(60, 20, Weight(0), 30)), (20 + 4) / 60.0), ("the share just before 3", (80 + 30) / (60 + Extra(60, 80, Weight(1), 30)), (80 + 14) / 60.0),
        ];
        foreach ((string what, double got, double expected) in rows)
        {
            if (Math.Abs(got - expected) > 0.0005) yield return string.Create(CultureInfo.InvariantCulture, $"{what}: {got}, not {expected}");
        }
    }
}
