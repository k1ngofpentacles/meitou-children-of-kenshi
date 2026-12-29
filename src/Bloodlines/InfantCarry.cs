using System.Globalization;
using System.Numerics;
using Meitou.Data.Gameplay.Ai;
using Meitou.Simulation;
using Meitou.Simulation.Ai;
using Meitou.Simulation.Carrying;
using Meitou.Simulation.Combat;
using Meitou.Simulation.Factions;
using Meitou.Simulation.Locks;
using Meitou.Simulation.Movement;
using Meitou.Simulation.Perception;
using Meitou.Simulation.Player;
using Meitou.Simulation.Population;
using Facts = Meitou.Simulation.Bodies.CharacterFacts;

namespace MeitouChildrenOfKenshi;

/// <summary>
/// What the mod adds to the game's own carrying of an infant (design/childhood.md 4.12 e): the player's orders about it, seen before the game
/// carries them out, in a pause too (<see cref="Take"/>; V100); its mother, who always takes it up again by herself (V138); the jobs that would
/// take it out of her arm or carry her dead child to the furnace (<see cref="PassedOver"/>, asked on any thread); and a dead infant, which comes
/// off its carrier's arm. With them the test whether somebody is in danger (4.12 m 2), and beside them the longer way of a mother who has woken without
/// it (answer 281; InfantCarry.Fetch.cs) and what carrying costs (4.12 f; InfantCarry.Cost.cs); and an infant that leaves with a parent (e10) and
/// may come back with one (4.12 i; V202, point 5). It uses public members of the engine alone, but for the one hook of <see cref="OneArm"/>.
/// </summary>
public sealed partial class InfantCarry(CokWorld world)
{
    /// <summary>How long an infant lies after an order by hand has put it down, in hours of the game's clock, before its mother takes it up.</summary>
    internal const double Wait = 5.0 / 60;

    /// <summary>How far, in units, its mother goes for it by herself when she was awake all the time, and how near her dead child has to lie for the
    /// two jobs to be passed over.</summary>
    internal const float Reach = 40, DeadReach = 100;

    /// <summary>For how many ticks after a load no rule of the step acts: the game takes up to 20 to give a carrier back whom she carried.</summary>
    internal const int AfterLoad = 21;

    /// <summary>The game's own words when it refuses to dismiss the last one (<c>SquadManagement.Dismiss</c>), which it does not translate either.</summary>
    internal const string LastOne = "Cannot dismiss the only remaining character in the faction.";

    /// <summary>Since when an infant is left where it lies.</summary>
    /// <param name="ByHand">By an order by hand; false: its mother has just been sent for it by this class.</param>
    private readonly record struct Rest(double Hour, bool ByHand);

    // In memory only (V138); a load makes a new world. What steers a step is hashed.
    private readonly SortedDictionary<long, Rest> _left = [];
    private readonly SortedSet<long> _dead = [];
    private readonly SortedDictionary<long, int> _squads = [];
    private long _since;

    // Who has become the player's, told at the end of a tick, for the next step.
    private readonly Queue<CharacterId> _joined = [];

    // Of one call, kept so that a steady tick makes no lists.
    private readonly List<Child> _infants = [];
    private readonly HashSet<CharacterId> _leaving = [];

    // For the log alone: whom a stranger has lifted, and which infant's mother was told to be too far away.
    private readonly Dictionary<long, (string Who, string Goal, Vector3 From)> _strangers = [];
    private readonly HashSet<long> _far = [];
    private readonly HashSet<string> _told = [];
    private string? _passed;

    private World? _engine;

    /// <summary>Handed in by <c>CokSystem</c> at each call into the mod, as that of <see cref="Birth"/> is.</summary>
    internal void Bind(World engine) => _engine = engine;

    private World Engine => _engine ?? throw new InvalidOperationException("the engine's world is not there yet");

    /// <summary>At every start of a world and after <c>cok-state restart</c>.</summary>
    internal void Ready()
    {
        _left.Clear();
        _dead.Clear();
        _squads.Clear();
        _joined.Clear();
        _asleep.Clear();
        _missed.Clear();
        _noWay.Clear();
        _sent.Clear();
        _since = _engine?.Tick ?? 0;
    }

    // ---- the player's orders (e1, e6, e10, e10b) ---------------------------------------------------------------------------------------------

    /// <summary>
    /// The commands of this tick, or of this paused frame, before any system of the game sees them; what is returned is what it carries out.
    /// Only a dismissal is ever left out, and only that of an infant that leaves with a parent is ever put in, before the parent's. A command that
    /// the game or a mod defers to a later tick does not come by here.
    /// </summary>
    internal IReadOnlyList<SimCommand> Take(IReadOnlyList<SimCommand> commands)
    {
        if (!world.ReadyTold || world.Suspended is not null) return commands;

        List<SimCommand>? changed = null;
        for (int i = 0; i < commands.Count; i++)
        {
            bool goesOn = GoesOn(commands[i], out SimCommand? first);
            if (!goesOn || first is not null) changed ??= [.. commands.Take(i)];
            if (first is not null) changed!.Add(first);
            if (goesOn) changed?.Add(commands[i]);
        }

        _leaving.Clear();
        return changed ?? commands;
    }

    /// <param name="first">What is to be carried out before it; null for nearly all.</param>
    private bool GoesOn(SimCommand command, out SimCommand? first)
    {
        first = null;
        try
        {
            switch (command)
            {
                case PutDownOrder put:
                    PutDown(put);
                    return true;
                case PickUpOrder pick:
                    HandOver(pick);
                    return true;
                case DismissCommand dismiss:
                    return Dismissed(dismiss, out first);
                default:
                    return true;
            }
        }
        catch (Exception e)
        {
            // An error of the mod's takes no order from the player.
            world.Failed("an order about an infant", e);
            return true;
        }
    }

    /// <summary>e1: the infant is put down, never refused; when the order came is noted for the wait of e4.</summary>
    private void PutDown(PutDownOrder put)
    {
        foreach (CharacterId id in Engine.Ordered(put, put.Carriers))
        {
            if (Cold(id, out _) is not { Carrying: { IsNone: false } held } carrier || InfantIn(held) is not { } infant) continue;

            _left[infant.Lasting] = new Rest(world.Clock.Hour, ByHand: true);
            First("put-down", $"{carrier.Name} puts {Label(infant)} down by order");
        }
    }

    /// <summary>
    /// e6: somebody is told to lift an infant that one of the player's holds. It is let go at once and lies on the ground until the lifter is there.
    /// Choice: only when one of those ordered can lift now, which the one who holds it cannot. Else the order can come to nothing, and the
    /// infant would lie there for it.
    /// </summary>
    private void HandOver(PickUpOrder pick)
    {
        if (InfantIn(pick.Target) is not { } infant || Cold(pick.Target, out _)!.CarriedBy is not { IsNone: false } holder || Cold(holder, out int at) is not { IsPlayer: true } carrier
            || Engine.SystemOf<CarrySystem>() is not { } carry)
            return;

        var lift = new OrderEntry(pick.Kidnap ? TaskType.KidnapOrder : TaskType.LiftPersonPlayerOrder, carry) { Target = pick.Target };
        if (!Engine.Ordered(pick, pick.Carriers).Any(id => Cold(id, out int slot) is not null && PlayerOrders.CanRun(Engine, slot, lift).CanRun)) return;

        if (LetGo(Engine, at)) First("infant let go", $"{Label(infant)} by {carrier.Name}, somebody else is to lift it");
    }

    /// <summary>
    /// e10 and e10b. False: the dismissal is refused, because nobody but infants would be left; the game's own count takes an infant for a person.
    /// </summary>
    /// <param name="first">The dismissal of an infant that leaves with its carrier, by the player who gave this one. It comes first, as V150 C has
    /// it.</param>
    private bool Dismissed(DismissCommand dismiss, out SimCommand? first)
    {
        first = null;
        if (Cold(dismiss.Character, out int slot) is not { IsPlayer: true } leaver) return true;

        // With nobody left at all the game itself says no.
        if (!OthersStay(dismiss.Character, leaver.Faction, out bool infants) && infants)
        {
            Engine.Post(dismiss, LastOne);
            First("dismissal not done", $"{leaver.Name}, nobody but an infant would be left");
            return false;
        }

        // The others of the same frame are still here when the next dismissal is looked at.
        _leaving.Add(dismiss.Character);
        if (PartFrom(slot, leaver) is { IsNone: false } infant) first = dismiss with { Character = infant };
        return true;
    }

    /// <summary>
    /// Whoever is on this one's arm comes off it and stays off. The game has a body on the arm at 0.4 of its lift and plays the lift on to 0.95, the
    /// order gone from the queue a tick later. A body let go in between it takes up again in the next tick, a standing child of three too, so the
    /// rest of the lift ends here (infant-join-lift). It ends as done: ended as stopped it would empty the queue while its order is still the front,
    /// and the orders behind it are the player's.
    /// </summary>
    /// <returns>False: nobody was carried.</returns>
    internal static bool LetGo(World engine, int carrier)
    {
        if (engine.SystemOf<CarrySystem>()?.LetGo(engine, carrier) != true) return false;

        if (engine.Characters.Next[carrier].Task == (byte)CharacterTask.PickUp) TaskStart.End(engine, carrier, TaskEnd.Done);
        return true;
    }

    /// <summary>
    /// e10, right before somebody's own dismissal, that of the quest's hand-over too. An infant that goes along stays on the leaver's arm, and the
    /// caller has to have it dismissed first. Any other is let go and stays with the player, at the leaver's feet.
    /// Choice: also one that is known by its look alone, as every infant is while the mod is suspended and the quest goes on: nobody can say whose
    /// it is then.
    /// The game's own letting go is enough here: a dismissal stands the leaver still, and a lift under way ends with it.
    /// </summary>
    /// <returns>The infant that goes along, or none.</returns>
    internal CharacterId PartFrom(int slot, CharacterCold leaver)
    {
        CharacterId along = CharacterId.None;
        if (InfantIn(leaver.Carrying) is { } infant && !leaver.LastingId.IsNone && world.Leaving.TakesAlong(infant, Ids.Of(leaver.LastingId)))
        {
            along = leaver.Carrying;
            First("infant that leaves", $"{Label(infant)} with {leaver.Name}");
        }
        else if (IsInfant(leaver.Carrying) && Cold(leaver.Carrying, out _) is { } held && Engine.SystemOf<CarrySystem>()?.LetGo(Engine, slot) == true)
            First("infant stays", $"{world.Infant.Label(Ids.Of(held.LastingId))}, {leaver.Name} is dismissed");

        // Choice: the game leaves a dismissed one's orders standing. With the order to lift an infant among them the leaver would take it up a
        // moment later and walk off with it, so then the orders end.
        if (leaver.OrderQueue.Any(order => IsLift(order.Row) && IsInfant(order.Target))) PlayerOrders.Stop(Engine, slot, leaver);
        return along;
    }

    /// <summary>e10b: whether the player has anybody left without this one who is not an infant. One whose dismissal is on its way does not count.</summary>
    /// <param name="infants">Whether there is an infant; not all are looked at once somebody else is found.</param>
    internal bool OthersStay(CharacterId leaver, int faction, out bool infants)
    {
        CharacterTable table = Engine.Characters;
        infants = false;
        for (int slot = 0; slot < table.HighWater; slot++)
        {
            if (!table.Next[slot].Alive || table.Cold(slot) is not { IsPlayer: true } cold || cold.Faction != faction || IsDead(cold)) continue;

            var id = new CharacterId(slot, table.Next[slot].Generation);
            if (id == leaver || _leaving.Contains(id) || (!cold.LastingId.IsNone && world.HandOvers.OnItsWay(Ids.Of(cold.LastingId)))) continue;
            if (!IsInfant(id)) return true;

            infants = true;
        }

        return false;
    }

    /// <summary>Whether this person's dismissal stands earlier in the frame that is looked at.</summary>
    internal bool LeavesNow(PersonId who) => _leaving.Count > 0 && who.Lasting is long lasting && _leaving.Contains(Engine.LastingIds.Find(Ids.To(lasting)));

    // ---- the step (e4, e8) -------------------------------------------------------------------------------------------------------------------

    /// <summary>After the knock-outs of <see cref="Infant"/>.</summary>
    internal void Step()
    {
        if (_engine is null) return;

        _infants.Clear();
        foreach (Child child in world.Children.Values)
        {
            if (child.Phase == Phase.Infant) _infants.Add(child);
        }

        // Where each living one belongs: when the mod hears of a death, the game has moved the body already. One that has left the player leaves
        // its squad behind empty, and the game keeps such a squad.
        foreach (Child infant in _infants)
        {
            CharacterId id = Engine.LastingIds.Find(Ids.To(infant.Lasting));
            if (InfantIn(id) is not null) _squads[infant.Lasting] = Cold(id, out _)!.SquadId;
            else if (Cold(id, out _) is { IsPlayer: false }) RemoveOwn(infant.Lasting);
        }

        // The tick is counted up at its end, so the first one this lets through is the 22nd.
        if (Engine.Tick - _since < AfterLoad) return;

        if (_passed is { } passed) First("job passed over", passed);
        if (_dead.Count > 0) TakeOff();
        while (_joined.TryDequeue(out CharacterId parent)) world.Guard("an infant that comes back with its parent", () => BringBack(parent));

        if (_sent.Count > 0) Watch();

        // The younger first. Two of one birthday by their ids, because a dictionary has no fixed order.
        if (_infants.Count > 1) _infants.Sort(static (a, b) => (b.InfantDay ?? 0).CompareTo(a.InfantDay ?? 0) is not 0 and var order ? order : b.Lasting.CompareTo(a.Lasting));
        foreach (Child infant in _infants)
        {
            try
            {
                Lies(infant);
            }
            catch (Exception e)
            {
                // One infant's error skips that infant for this step and nobody else.
                world.Failed("the taking up of an infant", e);
            }
        }

        // Choice: in the first 21 ticks after a load not either, though the text says that of e and g alone: nobody carries then, and her switch would
        // go on and off again.
        Costs();
    }

    /// <summary>
    /// e4: an infant that lies on the ground is taken up by its mother, whoever laid it down or lost it, when all of the rule holds. Nobody else does
    /// it unasked. Of two she takes the first one asked about, because from then on she has an order.
    /// Choice: only an infant that is the player's; the text says it of the mother alone.
    /// </summary>
    private void Lies(Child infant)
    {
        CharacterId id = Engine.LastingIds.Find(Ids.To(infant.Lasting));
        if (InfantIn(id) is null || Cold(id, out int at) is not { } body) return;

        Wakes(infant, body, at);
        bool waits = _left.TryGetValue(infant.Lasting, out Rest rest);
        if (Cold(body.CarriedBy, out _) is { } carrier)
        {
            _far.Remove(infant.Lasting);
            _noWay.Remove(infant.Lasting);

            // The wait begins when it is let go. Choice: an order to put down can stand behind others for hours, and the text has both "when it came"
            // and "since an order by hand last put this infant down".
            if (waits && !rest.ByHand) _left.Remove(infant.Lasting);
            else if (waits && carrier.OrderQueue.Any(static order => order.Row == TaskType.PutDownObject)) _left[infant.Lasting] = rest with { Hour = world.Clock.Hour };
            return;
        }

        if (body.InSomething != HeldState.None) return;
        if (waits)
        {
            // Below 0 after a test has moved the clock back.
            if (world.Clock.Hour - rest.Hour is >= 0 and var lain && lain < WaitOf(infant.Lasting)) return;
            _left.Remove(infant.Lasting);
        }

        if (MotherOf(infant) is not { } hers) return;

        CharacterId mother = Engine.LastingIds.Find(Ids.To(hers));
        if (Cold(mother, out int slot) is not { IsPlayer: true } her || UnderOrder(Engine, slot, her)) return;

        // Handed over in the next tick, she would keep the order and walk off with an infant that stays.
        if (world.HandOvers.OnItsWay(hers)) return;

        if (_noWay.GetValueOrDefault(infant.Lasting) >= Tries) return;

        float far = Far(slot, at), reach = _missed.Contains(infant.Lasting) ? Afar : Reach;
        if (far > reach && _far.Contains(infant.Lasting)) return;
        if (!Birth.CanLift(Engine, slot, her, id) || InDanger(Engine, slot)) return;

        if (far > reach)
        {
            // Once for each time it lies there: she could, and does not. Choice: this line; V213 asks what she does.
            _far.Add(infant.Lasting);
            world.Log(string.Create(CultureInfo.InvariantCulture, $"infant out of reach: {Label(infant)} lies {far:0} units from {her.Name}, who goes {reach:0} for it"));
            return;
        }

        if (IsWanted(id) || !world.Birth.TakeUp(mother, id)) return;

        // Choice: a lift that comes to nothing (no way to it) is tried again after the same wait, or she would never get to her work.
        _left[infant.Lasting] = new Rest(world.Clock.Hour, ByHand: false);
        if (LiftIn(her, id) is { } lift) _sent[infant.Lasting] = new Sent(mother, lift, far > Reach);
        string way = string.Create(CultureInfo.InvariantCulture, $"{her.Name} goes for {Label(infant)}, {far:0} units away");
        if (far > Reach) First("fetch", way + ", without which she woke");
        else First("take-up", way);
    }

    private static OrderEntry? LiftIn(CharacterCold cold, CharacterId infant) => cold.OrderQueue.FirstOrDefault(order => IsLift(order.Row) && order.Target == infant);

    /// <summary>
    /// Whether she has an order by hand; one that is blocked counts too.
    /// Choice: also the orders of a loaded save, which the engine keeps in a second list, until they are done; the text names the queue. A pure read.
    /// </summary>
    internal static bool HasOrder(World engine, int slot, CharacterCold cold)
    {
        if (PlayerOrders.Holds(engine, slot)) return true;

        for (int i = 0; i < cold.SecondList.Count; i++)
        {
            if (!IsDone(engine, slot, cold.SecondList[i])) return true;
        }

        return false;
    }

    /// <summary>
    /// The same from the mod's step, before it does something of its own with her: what is done of a loaded save's orders leaves her second list, as it
    /// would have left the queue. The engine keeps it there until the next order is given: she would stand beside her baby, or beside an enemy with it
    /// on her arm, for an order carried out long ago. Asking alone is not enough: a walk is done only while she stands at its end, so with her first
    /// step away from the enemy it would be an order again and call her back (seen on the simulator, 2026-12-26).
    /// </summary>
    internal static bool UnderOrder(World engine, int slot, CharacterCold cold)
    {
        for (int i = cold.SecondList.Count - 1; i >= 0; i--)
        {
            if (IsDone(engine, slot, cold.SecondList[i])) cold.SecondList.RemoveAt(i);
        }

        return HasOrder(engine, slot, cold);
    }

    /// <summary>Whether all that <see cref="HasOrder"/> finds are the engine's own acts on the body, a getting up or a stumble, which it keeps in the queue of
    /// the orders: nobody's orders.</summary>
    internal static bool OnlyBodyActs(CharacterCold cold) => cold.SecondList.Count == 0 && cold.OrderQueue.Count > 0 && cold.OrderQueue.All(static order => Birth.IsBodyAct(order.Row));

    /// <summary>Whether an order of a loaded save is done, by the question the engine's own chooser asks of it (<c>DecisionSystem.LookSecond</c>).</summary>
    private static bool IsDone(World engine, int slot, OrderEntry order) =>
        order.Spent || (!(order.Started && PlayerOrders.Runs(engine, slot, order)) && ListTests.OrderDone(engine, slot, order, running: false));

    /// <summary>Whether one of the player's has an order to lift this infant (V100). It stays where it is as long as that order stands.</summary>
    /// <param name="but">The slot of one who is not asked; -1: everybody is.</param>
    private bool IsWanted(CharacterId infant, int but = -1)
    {
        CharacterTable table = Engine.Characters;
        for (int slot = 0; slot < table.HighWater; slot++)
        {
            if (slot == but || !table.Next[slot].Alive || table.Cold(slot) is not { IsPlayer: true } cold) continue;
            if (cold.OrderQueue.Any(order => IsLift(order.Row) && order.Target == infant) || cold.SecondList.Any(order => IsLift(order.Row) && order.Target == infant)) return true;
        }

        return false;
    }

    private static bool IsLift(TaskType row) => row is TaskType.LiftPersonPlayerOrder or TaskType.KidnapOrder;

    /// <summary>From the event of a death.</summary>
    internal void Died(long lasting)
    {
        if (!world.Children.TryGetValue(lasting, out Child? child) || child.Phase != Phase.Infant) return;

        _dead.Add(lasting);
        _left.Remove(lasting);
        Forget(lasting);
    }

    /// <summary>
    /// e8 and k: a dead infant comes off its carrier's arm, once: whoever lifts it afterwards has been told to. Its squad, which the game leaves
    /// behind empty when it moves the body to the squad of the dead, is taken away.
    /// </summary>
    private void TakeOff()
    {
        foreach (long lasting in _dead.ToArray())
        {
            CharacterId id = Engine.LastingIds.Find(Ids.To(lasting));
            if (Cold(id, out _) is { } body && Cold(body.CarriedBy, out int slot) is { } carrier && LetGo(Engine, slot))
                First("dead infant let go", $"{world.NameOf(lasting)} by {carrier.Name}");

            _dead.Remove(lasting);
            RemoveOwn(lasting);
        }
    }

    /// <summary>The squad that was made for an infant alone, once it is out of it.</summary>
    private void RemoveOwn(long lasting)
    {
        if (_squads.Remove(lasting, out int own) && Engine.Squads.Find(own) is { Members.Count: 0 } empty && empty.AutonomyOwner == world.Host.ModId) Engine.Squads.Remove(own);
    }

    // ---- out there, and back (4.12 i) -----------------------------------------------------------------------------------------------------------

    /// <summary>The infant on somebody's arm that is not the player's and is this one's own child by the family tree; none otherwise.</summary>
    internal CharacterId OwnOutside(CharacterCold parent)
    {
        if (parent.LastingId.IsNone || Cold(parent.Carrying, out _) is not { IsPlayer: false, LastingId.IsNone: false } held || IsDead(held)) return CharacterId.None;

        long infant = Ids.Of(held.LastingId);
        if (!world.Children.TryGetValue(infant, out Child? child) || child.Phase != Phase.Infant || world.People.Find(infant) is not { } person) return CharacterId.None;

        PersonId who = PersonId.Of(Ids.Of(parent.LastingId));
        bool own = (person.Mother is { } mother && world.People.Resolve(mother) == who) || (person.Father is { } father && world.People.Resolve(father) == who);
        return own ? parent.Carrying : CharacterId.None;
    }

    /// <summary>From the engine's notice that somebody is the player's now, which may not change the world. Soon after a load it waits for the first
    /// step that acts, in which carriers have their bodies back.</summary>
    internal void NoteJoined(CharacterId id)
    {
        if (world.ReadyTold && world.Suspended is null && !id.IsNone) _joined.Enqueue(id);
    }

    /// <summary>
    /// V202, point 5 (answer 273): a parent who becomes the player's, in whatever way, while carrying its infant brings it along, when the faction
    /// has one free place more. It stands alone in a squad of its own again, as at its birth; its record and its clock run on. Without a place, or
    /// when somebody else carries it or nobody, it stays as it is.
    /// </summary>
    private void BringBack(CharacterId id)
    {
        if (Cold(id, out int slot) is not { IsPlayer: true } parent || OwnOutside(parent) is not { IsNone: false } infant || Cold(infant, out _) is not { } body) return;

        string label = world.Infant.Label(Ids.Of(body.LastingId));
        if (!world.Eligibility.Room(parent))
        {
            // Choice: this line; the text gives none, and nobody is told on screen that a place was missing.
            world.Log($"infant not back: {label} with {parent.Name}, the faction is full");
            return;
        }

        int left = body.SquadId;
        Squad own = world.Birth.InfantSquad(parent.Faction, Engine.Characters.Next[slot].Position);
        if (Engine.SystemOf<PopulationSystem>()?.JoinPlayerSquad(Engine, infant, own.Id) != true)
        {
            Engine.Squads.Remove(own.Id);
            world.Log($"infant not back: {label} with {parent.Name}, the game refused it");
            return;
        }

        // The game gives a recruit the role of a plain member; alone in its squad it leads, as at its birth.
        body.Role = (int)SquadRole.Leader;
        HandOverStep.ClearAway(Engine, left);
        world.Touch();
        world.Log($"infant back: {label} with {parent.Name}");
    }

    // ---- the jobs that are passed over (e7, e8) -----------------------------------------------------------------------------------------------

    /// <summary>
    /// Whether a job of somebody's list is passed over. For a mother who carries her own infant the second half of the Rescue job, which would lay
    /// it in a bed; for the mother of a dead one the Rescue and the Corpse disposal job, as long as it lies near her. Everybody else's go on.
    /// Asked on any thread, so it reads the last tick's places and changes nothing but the note for the log.
    /// </summary>
    internal bool PassedOver(World engine, in GoalDesireAsk ask)
    {
        if (ask.Kind != GoalDesireKind.Job || ask.Type is not (TaskType.FindBedAndPutIn or TaskType.FindAndRescueIfTheresBeds or TaskType.DeadGuysGoInThePot or TaskType.FindADeadGuy)
            || !world.ReadyTold || world.Suspended is not null || engine.Characters.Cold(ask.Character.Slot) is not { LastingId.IsNone: false } asker)
            return false;

        long hers = Ids.Of(asker.LastingId);
        bool passed = ask.Type == TaskType.FindBedAndPutIn ? CarriesOwn(engine, asker, hers) : HasDeadNear(engine, ask.Character.Slot, hers);
        if (passed && _passed is null) Interlocked.CompareExchange(ref _passed, $"{asker.Name} {ask.Type}", null);
        return passed;
    }

    private bool CarriesOwn(World engine, CharacterCold asker, long hers) =>
        !asker.Carrying.IsNone && engine.Characters.Cold(asker.Carrying.Slot) is { LastingId.IsNone: false } held
        && world.Children.TryGetValue(Ids.Of(held.LastingId), out Child? child) && child.Phase == Phase.Infant && MotherOf(child) == hers;

    private bool HasDeadNear(World engine, int slot, long hers)
    {
        foreach (Child child in world.Children.Values)
        {
            if (child.Phase != Phase.Infant || MotherOf(child) != hers) continue;

            CharacterId id = engine.LastingIds.Find(Ids.To(child.Lasting));
            if (!id.IsNone && engine.Characters.Cold(id.Slot) is { CarriedBy.IsNone: true } body && IsDead(body)
                && Vector3.Distance(engine.Characters.Previous[slot].Position, engine.Characters.Previous[id.Slot].Position) <= DeadReach)
                return true;
        }

        return false;
    }

    // ---- in danger (m 2) ----------------------------------------------------------------------------------------------------------------------

    /// <summary>
    /// Whether a character is in danger at this moment: it sees or hears an enemy who is neither down nor in a cage, or somebody attacks it who is
    /// not of its own faction. An enemy it only remembers does not count.
    /// </summary>
    internal static bool InDanger(World engine, int slot) => InfantDanger.InDanger(engine, slot, out _, out _);

    /// <summary>The slot of who attacks this character and is not of its own faction; -1: nobody.</summary>
    internal static int AttackerOf(World engine, int slot) =>
        engine.SystemOf<CombatSystem>() is { } combat && combat.AttackerCount(engine, slot) > 0
            && combat.BestAttackerOf(engine, slot, slot) is >= 0 and var by && engine.Characters.Cold(by)?.Faction != engine.Characters.Cold(slot)?.Faction
            ? by
            : -1;

    internal static bool IsThreat(in SenseEntry entry) => entry.Now && (entry.Tags & (SenseTag.Enemy | SenseTag.Ko | SenseTag.Imprisoned)) == SenseTag.Enemy;

    // ---- a stranger who lifts an infant (V213) ------------------------------------------------------------------------------------------------

    /// <summary>
    /// From the engine's notice of a lift and of a letting go, which changes nothing: when a stranger has carried an infant of the player's off, one
    /// line says who, under which goal, and from where to where.
    /// Choice: and one line for the first infant out there that somebody lays down, with the goal: nothing depends on who holds it (4.12 i), but it is
    /// not known yet when a parent does it.
    /// </summary>
    internal void Changed(in CarryChange change)
    {
        if (!world.ReadyTold || world.Suspended is not null || Cold(change.Carried, out int slot) is not { LastingId.IsNone: false } body
            || !world.Children.TryGetValue(Ids.Of(body.LastingId), out Child? infant) || infant.Phase != Phase.Infant)
            return;

        Vector3 at = Engine.Characters.Next[slot].Position;
        if (!change.PickedUp)
        {
            // Not for one that has turned three, or that left its carrier's arm because its zone is left.
            if (!body.IsPlayer && Cold(change.Carrier, out _) is { IsPlayer: false } laid) First("infant laid down outside", $"{Label(infant)} by {laid.Name} under {GoalOf(laid)}");
            if (!_strangers.Remove(infant.Lasting, out var lifted)) return;

            string goal = Cold(change.Carrier, out _) is { } last && GoalOf(last) is var now && now != lifted.Goal ? $"{lifted.Goal}, then {now}" : lifted.Goal;
            world.Log($"infant carried off: {Label(infant)} by {lifted.Who} under {goal}, from {Place(lifted.From)} to {Place(at)}, "
                + string.Create(CultureInfo.InvariantCulture, $"{Vector3.Distance(lifted.From, at):0} units"));
        }
        else if (body.IsPlayer && Cold(change.Carrier, out _) is { IsPlayer: false } who) _strangers[infant.Lasting] = ($"{who.Name} ({who.RecordId})", GoalOf(who), at);
    }

    private static string GoalOf(CharacterCold cold) =>
        cold.Ai?.Goal?.Task.Type is { } goal ? $"goal {(int)goal} {goal}" : cold.Running is { } task ? $"{task.Source.ToString().ToLowerInvariant()} {(int)task.Row} {task.Row}" : "no goal";

    private static string Place(Vector3 at) => string.Create(CultureInfo.InvariantCulture, $"{at.X:0.#} {at.Y:0.#} {at.Z:0.#}");

    // ----------------------------------------------------------------------------------------------------------------------------------------

    /// <summary>The lasting id of whoever carries the infant now; null when nobody does.</summary>
    internal long? CarrierOf(Child infant) =>
        Cold(Engine.LastingIds.Find(Ids.To(infant.Lasting)), out _) is { } body && Cold(body.CarriedBy, out _) is { LastingId.IsNone: false } carrier ? Ids.Of(carrier.LastingId) : null;

    /// <summary>Who carries this living infant of the player's, a stranger too; none when nobody does.</summary>
    internal CharacterId HolderOf(Child infant) =>
        Engine.LastingIds.Find(Ids.To(infant.Lasting)) is var id && InfantIn(id) is not null ? Cold(id, out _)!.CarriedBy : CharacterId.None;

    /// <summary>The living infant of the player's that this character carries; null for none.</summary>
    internal Child? InfantOf(CharacterId carrier) => Cold(carrier, out _) is { } cold ? InfantIn(cold.Carrying) : null;

    /// <summary>The record of a living infant of the player's; null for anybody else.</summary>
    private Child? InfantIn(CharacterId id) =>
        Cold(id, out _) is { IsPlayer: true, LastingId.IsNone: false } cold && !IsDead(cold) && world.Children.TryGetValue(Ids.Of(cold.LastingId), out Child? child) && child.Phase == Phase.Infant
            ? child
            : null;

    /// <summary>Whether this is a living infant of the player's. One without a record, after a failed beginning or while the mod is suspended, is
    /// known by its look.</summary>
    private bool IsInfant(CharacterId id) =>
        InfantIn(id) is not null || (Cold(id, out _) is { IsPlayer: true } cold && !IsDead(cold) && Bundle.IsOn(CokSystem.RecordOf(cold)));

    private long? MotherOf(Child infant) => world.People.Find(infant.Lasting)?.Mother is { } mother ? world.People.Resolve(mother).Lasting : null;

    private CharacterCold? Cold(CharacterId id, out int slot)
    {
        slot = -1;
        return !id.IsNone && Engine.Characters.TryResolveNext(id, out slot) ? Engine.Characters.Cold(slot) : null;
    }

    private static bool IsDead(CharacterCold cold) => cold.DiedTick >= 0 || cold.Medical?.Dead == true;

    private string Label(Child infant) => world.Infant.Label(infant.Lasting);

    /// <summary>One line in each world, the first time a rule acts. Choice: the words of all of them; the design gives none.</summary>
    private void First(string what, string text)
    {
        if (_told.Add(what)) world.Log($"first {what}: {text}");
    }

    /// <summary>What steers the next step here and is not in the save.</summary>
    internal void AddTo(ref StateHasher hasher)
    {
        hasher.Add(_since);
        hasher.Add(_left.Count);
        foreach ((long lasting, Rest rest) in _left)
        {
            hasher.Add(lasting);
            hasher.Add(BitConverter.DoubleToInt64Bits(rest.Hour));
            hasher.Add(rest.ByHand);
        }

        hasher.Add(_dead.Count);
        foreach (long lasting in _dead) hasher.Add(lasting);
        hasher.Add(_squads.Count);
        foreach ((long lasting, int squad) in _squads)
        {
            hasher.Add(lasting);
            hasher.Add(squad);
        }

        hasher.Add(_joined.Count);
        foreach (CharacterId id in _joined) hasher.Add(id);
        hasher.Add(_costs?.Length ?? -1);
        foreach (CharacterId id in _costs ?? []) hasher.Add(id);
        AddWay(ref hasher);
    }
}
