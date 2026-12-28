using System.Numerics;
using Meitou.Data.Gameplay.Bodies;
using Meitou.Simulation;
using Meitou.Simulation.Bodies;
using Meitou.Simulation.Items;
using Meitou.Simulation.Locks;
using Meitou.Simulation.Weather;

namespace MeitouChildrenOfKenshi;

/// <summary>What the feeding of an infant asks of one character.</summary>
/// <param name="Player">One of a player's faction.</param>
/// <param name="Level">The engine's hunger level: 3 is full, below 1 is starving, at 0 it dies.</param>
/// <param name="RaceRate">The hunger rate of its race.</param>
/// <param name="CarriedBy">None when nobody carries it.</param>
/// <param name="Place">Whether it lies in a bed or is locked in.</param>
/// <param name="At">Where it is; for one that is carried, the place of its carrier.</param>
/// <param name="AcidRain">Whether acid rain is burning it: not under a roof, nor in clothes that keep all of it off.</param>
/// <param name="Stomach">What is left in its stomach: above 0 the game calls one below level 2 malnourished and not hungry.</param>
internal readonly record struct HungerBody(bool Dead, bool Player, double Level, double RaceRate, CharacterId CarriedBy, HeldState Place, Vector3 At, bool AcidRain, double Stomach);

/// <summary>What <c>cok-hunger</c> shows of a character.</summary>
/// <param name="Rate">What the game takes the hunger with now, every filter included, as its own panel reads it. The engine works it out for
/// the player's characters alone; null for others.</param>
internal readonly record struct HungerFacts(double Level, double? Rate, double? FedTo);

/// <summary>What the hunger of an infant asks of the engine's world (design/childhood.md 4.12 g). Asked only in the serial phases.</summary>
internal interface IHungerWorld
{
    long Tick { get; }

    /// <summary>Whether a job that runs once in this many ticks runs in this one.</summary>
    bool Beat(int every, int phase);

    /// <summary>Null for one that is not in the world or has no body.</summary>
    HungerBody? Body(CharacterId id);

    HungerFacts? Facts(CharacterId id);

    bool InFight(CharacterId id);

    /// <summary>Sets the hunger level; the stomach stays as it is.</summary>
    void SetLevel(CharacterId id, double level);

    /// <summary>Empties the stomach: while anything is in it, the level rises.</summary>
    void EmptyStomach(CharacterId id);

    /// <summary>The level the engine keeps the character at without food; null: the game's own rule.</summary>
    void FeedTo(CharacterId id, double? level);

    /// <summary>
    /// Takes up to so many charges from one item of that record which the character has with it, inventory before backpack; an item with
    /// nothing left is gone. Null when it has none, else what was taken and what is left in the item.
    /// </summary>
    (double Taken, double Left)? Bite(CharacterId id, string record, double charges);
}

internal sealed class HungerWorld(Func<World?> current) : IHungerWorld
{
    public long Tick => current()?.Tick ?? 0;

    public bool Beat(int every, int phase) => current()?.Beat(every, phase) == true;

    public HungerBody? Body(CharacterId id) =>
        Cold(id) is { Medical: { } medical, Race: { } race } cold
            ? new HungerBody(cold.DiedTick >= 0 || medical.Dead, cold.IsPlayer, medical.Hunger, race.HungerRate, cold.CarriedBy, cold.InSomething,
                current()!.Characters.Next[id.Slot].Position, cold.WeatherNotice == WeatherNotice.AcidRain, medical.Fed)
            : null;

    public HungerFacts? Facts(CharacterId id) =>
        Cold(id) is { Medical: { } medical } cold ? new HungerFacts(medical.Hunger, cold.IsPlayer ? cold.Extended.HungerRate : null, cold.FedTo) : null;

    public bool InFight(CharacterId id) => Cold(id)?.InCombat == true;

    public void SetLevel(CharacterId id, double level)
    {
        if (Cold(id)?.Medical is { } medical) medical.Hunger = (float)level;
    }

    public void EmptyStomach(CharacterId id)
    {
        if (Cold(id)?.Medical is { } medical) medical.Fed = 0;
    }

    public void FeedTo(CharacterId id, double? level)
    {
        if (Cold(id) is { } cold) cold.FedTo = (float?)level;
    }

    public (double Taken, double Left)? Bite(CharacterId id, string record, double charges)
    {
        if (Cold(id)?.Inventory is not { } own) return null;

        Inventory from = own;
        ItemInstance? item = Opened(own.Items, record);
        if (item is null && own.Backpack?.Contents is { } bag) (from, item) = (bag, Opened(bag.Items, record));
        if (item is null) return null;

        // As the game's own bite: with more than one in the stack the next one is a full one.
        float taken = MathF.Min(item.Charges, (float)charges);
        item.Charges -= taken;
        float left = item.Charges;
        if (left > 0) return (taken, left);

        bool more = item.Quantity > 1;
        from.RemoveOne(item);
        if (more) item.Charges = item.MaxCharges;
        return (taken, 0);
    }

    /// <summary>The one with the least left, as the game bites an opened item before a full one; the first of equal ones.</summary>
    private static ItemInstance? Opened(List<ItemInstance> items, string record)
    {
        ItemInstance? best = null;
        foreach (ItemInstance item in items)
        {
            // A death item is one the game shows only on its owner's body.
            if (item.Record == record && item is { Quantity: > 0, Charges: > 0, Death: false } && !(item.Charges >= best?.Charges)) best = item;
        }

        return best;
    }

    private CharacterCold? Cold(CharacterId id) =>
        current() is { } world && !id.IsNone && world.Characters.TryResolveNext(id, out int slot) ? world.Characters.Cold(slot) : null;
}
