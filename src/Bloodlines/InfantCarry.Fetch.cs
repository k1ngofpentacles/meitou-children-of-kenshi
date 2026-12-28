using System.Globalization;
using System.Numerics;
using Meitou.Data.Gameplay.Ai;
using Meitou.Simulation;
using Meitou.Simulation.Ai;
using Meitou.Simulation.Carrying;
using Meitou.Simulation.Locks;
using Meitou.Simulation.Movement;
using Meitou.Simulation.Player;
using Facts = Meitou.Simulation.Bodies.CharacterFacts;

namespace MeitouChildrenOfKenshi;

/// <summary>
/// The way of a mother who has woken without her infant (design/childhood.md 4.12 e4; answer 281, "She fetches it"): she goes for it from farther off
/// than one who was awake all the time, as a shopkeeper lays a baby into the street while she sleeps in his bed. With it the end of a lift that comes
/// to nothing. The game's own order to lift has none: without a way the lifter stands and asks for one again every 2 seconds, for good, and does no
/// other work meanwhile; at a lock she would pick it; and she would take the infant out of whoever's arms or bed it is in by then.
/// </summary>
public sealed partial class InfantCarry
{
    /// <summary>
    /// How far, in units, a mother goes for an infant she has woken without.
    /// Choice: the radius the game gives a town of the largest kind, about 250 metres, in a straight line like the 40; the answer has no number. What
    /// lies farther off is another place, and she would cross open country for it by herself.
    /// </summary>
    internal const float Afar = 2500;

    /// <summary>
    /// After how many lifts in a row without a way she lets it be, until she sleeps again or somebody has had it in his arms.
    /// Choice: the wait of 5 minutes doubles from one to the next, so that the last comes about 21 hours after the first: a house that is locked
    /// for the night is open by then, and she loses little of her work by it.
    /// </summary>
    internal const int Tries = 9;

    /// <summary>A lift that this class has given and that still stands in her queue.</summary>
    /// <param name="Afar">She goes farther than <see cref="Reach"/> for it.</param>
    private readonly record struct Sent(CharacterId Mother, OrderEntry Lift, bool Afar);

    // By the infant. In memory only, like the wait. Choice: so after a load a mother who had woken without it and had not gone yet goes 40 units again,
    // until she wakes the next time. One who was on her way goes on, because the game saves her order.
    private readonly SortedSet<long> _asleep = [];
    private readonly SortedSet<long> _missed = [];
    private readonly SortedDictionary<long, int> _noWay = [];
    private readonly SortedDictionary<long, Sent> _sent = [];

    /// <summary>
    /// Whether its mother wakes without it: she gets up from a bed or comes round, and it is in somebody's arms, or farther from her than the 40 units.
    /// Choice: both count, the bed and the knock-out, and nobody asks how it came to lie there, because the answer says "when she wakes without her
    /// baby". It counts until one of the player's has it in his arms, she herself included: what comes after that is a loss of its own.
    /// </summary>
    private void Wakes(Child infant, CharacterCold body, int at)
    {
        if (Cold(body.CarriedBy, out _) is { IsPlayer: true } carrier)
        {
            Forget(infant.Lasting);
            if (carrier.SecondList.Count > 0 && carrier.LiftTime < 0) HasIt(carrier, infant);
            return;
        }

        if (MotherOf(infant) is not { } hers || Cold(Engine.LastingIds.Find(Ids.To(hers)), out int slot) is not { IsPlayer: true } her) return;

        if (her.InSomething == HeldState.Bed || !Facts.Standing(her))
        {
            _asleep.Add(infant.Lasting);
            _noWay.Remove(infant.Lasting);
        }
        else if (_asleep.Remove(infant.Lasting) && !(body.CarriedBy.IsNone && Far(slot, at) <= Reach)) _missed.Add(infant.Lasting);
    }

    /// <summary>
    /// A load on the way to an infant leaves the lift in the game's list of loaded orders, and it stays there when it is done, until the player gives
    /// another: she would count as under an order for as long, and not run from enemies, and she would take the infant back from whoever lifts it next.
    /// Choice: so that lift is taken off the list once she has the infant, the player's own too, because the game does not say whose it was.
    /// </summary>
    private void HasIt(CharacterCold carrier, Child infant)
    {
        CharacterId id = Engine.LastingIds.Find(Ids.To(infant.Lasting));
        carrier.SecondList.RemoveAll(order => IsLift(order.Row) && order.Target == id);
    }

    private void Forget(long lasting)
    {
        _asleep.Remove(lasting);
        _missed.Remove(lasting);
    }

    private float Far(int slot, int other) => Vector3.Distance(Engine.Characters.Next[slot].Position, Engine.Characters.Next[other].Position);

    /// <summary>How long it lies after a lift that came to nothing, in hours of the game's clock.</summary>
    private double WaitOf(long lasting) => Wait * (1 << Math.Max(_noWay.GetValueOrDefault(lasting) - 1, 0));

    /// <summary>
    /// Every lift this class has given, until it is over.
    /// Choice: one without a way ends here, within the 40 units too: the wait of a lift that comes to nothing was meant for it, and never began.
    /// Choice: one from farther off also ends as soon as what it was given under no longer holds, because her way takes a while: an enemy is near, the
    /// infant is in somebody's arms, a bed or a cage, or has joined, or somebody else is told to lift it. She is asked anew after the wait.
    /// </summary>
    private void Watch()
    {
        foreach ((long lasting, Sent sent) in _sent.ToArray())
        {
            try
            {
                Watch(lasting, sent);
            }
            catch (Exception e)
            {
                _sent.Remove(lasting);
                world.Failed("the way to an infant", e);
            }
        }
    }

    private void Watch(long lasting, in Sent sent)
    {
        CharacterId id = Engine.LastingIds.Find(Ids.To(lasting));
        if (Cold(sent.Mother, out int slot) is not { } her || her.Carrying == id)
        {
            _sent.Remove(lasting);
            return;
        }

        if (!her.OrderQueue.Contains(sent.Lift))
        {
            // Gone without the infant: another order of the player's has taken its place, she fights or is down, or the game has stopped her at a lock.
            // There it leaves her standing as if the order still ran, and she would take up no work of her own.
            bool stopped = !UnderOrder(Engine, slot, her) && Facts.Standing(her) && !her.InCombat && !InDanger(Engine, slot);
            bool atLock = stopped && her.WalkEnd == WalkEnd.Failed;
            if (atLock && her.Running is { Source: TaskSource.Order } last && IsLift(last.Row)) TaskStart.End(Engine, slot, TaskEnd.Done);

            // A short way waits from when she was sent, as ever.
            if (sent.Afar || atLock) Ends(lasting, her, stopped);
            else _sent.Remove(lasting);
            return;
        }

        // Behind a stumble, or with her hands on the infant already.
        if (!PlayerOrders.Runs(Engine, slot, sent.Lift) || her.LiftTime >= 0) return;

        bool noWay = FindsNoWay(slot, her);
        string? why = noWay || !sent.Afar ? null : NoLonger(id, slot);
        if (!noWay && why is null) return;

        // Her own order alone: what the player has queued behind it is next.
        TaskStart.End(Engine, slot, TaskEnd.Done);
        if (why is not null) First("fetch broken off, " + why, $"{her.Name} for {world.Infant.Label(lasting)}");
        Ends(lasting, her, noWay);
    }

    /// <summary>A lift is over and she has not got it: the wait begins now.</summary>
    private void Ends(long lasting, CharacterCold her, bool noWay)
    {
        _sent.Remove(lasting);
        _left[lasting] = new Rest(world.Clock.Hour, ByHand: false);
        if (!noWay) return;

        int times = _noWay[lasting] = _noWay.GetValueOrDefault(lasting) + 1;
        First("lift without a way", $"{her.Name} to {world.Infant.Label(lasting)}");
        if (times == Tries) world.Log($"infant given up: {her.Name} has found no way to {world.Infant.Label(lasting)} {times} times");
    }

    /// <summary>Why she does not go on, in the words of the log; null: she does.</summary>
    private string? NoLonger(CharacterId infant, int slot)
    {
        if (InfantIn(infant) is null) return "it is no infant of ours any more";
        if (Cold(infant, out _) is not { CarriedBy.IsNone: true, InSomething: HeldState.None }) return "it does not lie there any more";
        if (InDanger(Engine, slot)) return "an enemy is near";
        return IsWanted(infant, but: slot) ? "somebody else is told to lift it" : null;
    }

    /// <summary>
    /// Whether the game has found no way to the body for the lift that runs, as it asks for the lifts of its own goals (<c>CarrySystem.LiftWalkFails</c>,
    /// internal) and not for an order: none at all, or one that ends out of reach of the body.
    /// Choice: a lock that is not the player's counts as no way. For an order the game has her pick, cut or bash it, and the player has given none.
    /// </summary>
    private bool FindsNoWay(int slot, CharacterCold her)
    {
        if (her.Bashing is { } door && Engine.Fixtures.Find(door)?.Building is { } house && Engine.Fixtures.DoorOwner(house) != her.Faction && !Engine.Fixtures.OwnsBuilding(house, her.Faction))
            return true;

        ref readonly CharacterHot now = ref Engine.Characters.Next[slot];
        if (her.PathFailed) return true;
        if ((now.Flags & (ushort)MoveFlags.HasPath) == 0 || her.PathExact >= her.Path.Length) return false;

        Vector3 end = her.PathExact > 0 ? her.Path[her.PathExact - 1] : now.Position;
        return Vector2.Distance(new Vector2(end.X, end.Z), now.Goal) > Reach;
    }

    /// <summary>What of the way steers the next step and is not in the save. The order itself is in her queue, which the game adds.</summary>
    private void AddWay(ref StateHasher hasher)
    {
        hasher.Add(_asleep.Count);
        foreach (long lasting in _asleep) hasher.Add(lasting);
        hasher.Add(_missed.Count);
        foreach (long lasting in _missed) hasher.Add(lasting);
        hasher.Add(_noWay.Count);
        foreach ((long lasting, int times) in _noWay)
        {
            hasher.Add(lasting);
            hasher.Add(times);
        }

        hasher.Add(_sent.Count);
        foreach ((long lasting, Sent sent) in _sent)
        {
            hasher.Add(lasting);
            hasher.Add(sent.Mother);
            hasher.Add(sent.Afar);
        }
    }
}
