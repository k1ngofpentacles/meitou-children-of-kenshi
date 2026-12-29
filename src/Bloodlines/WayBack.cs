using System.Globalization;
using System.Numerics;
using Meitou.Data.Gameplay.Ai;
using Meitou.Data.World;
using Meitou.Simulation;
using Meitou.Simulation.Ai;
using Meitou.Simulation.Movement;
using Meitou.Simulation.Player;
using Meitou.Simulation.Population;
using Meitou.Simulation.Production;
using Facts = Meitou.Simulation.Bodies.CharacterFacts;

namespace MeitouChildrenOfKenshi;

/// <summary>
/// The way back to safety (design/childhood.md 4.12 p; answer 530): a child of the squad that ran from enemies (4.12 n) and has neither an order nor a
/// job goes to its mother when the danger is over, however far off she is, else to the nearest of the player's people, unless a friendly town is
/// closer (<see cref="SafeTowns"/>): there it goes into a house and stays. It is a goal of the mod's own, below the flight, so that a new danger
/// goes first. <see cref="InfantDanger"/> says who ran; the rest is here. Of all this the save holds one mark on the child (<see cref="ChildFlags.Returning"/>): after a load it waits until it has been quiet for a while and sets off anew.
/// </summary>
public sealed class WayBack(CokWorld world)
{
    /// <summary>The name of the way back for <c>cok-hook-fail</c>.</summary>
    internal const string HookName = "way-back";

    /// <summary>The goal's number, which is the row of its walk too.</summary>
    internal const TaskType Returning = (TaskType)Codes.ReturnGoal;

    /// <summary>What the goal is worth: above the game's search for food (0.5 at the most) and not above its self-defence, far below the flight.</summary>
    internal const float Wanted = 1;

    /// <summary>How near to somebody the child has arrived, in units: about 9 metres.</summary>
    internal const float Beside = 100;

    /// <summary>How far off the edge of a town may be, or somebody who is not its mother, in units: about 950 metres, three minutes' run for a child of 5
    /// (answer 536; to its mother it goes at any distance).</summary>
    internal const float Reach = 10000;

    /// <summary>How far from the last place where a danger broke its way off a new one counts as another danger, in units: about 280 metres. On a way of
    /// many minutes it would else wait longer and longer for dangers it has long left behind (first value).</summary>
    internal const float Elsewhere = 3000;

    /// <summary>From how far on the game plans a way roughly and along the roads, in units (<c>NavmeshWalkability.LongRouteReach</c>).</summary>
    private const float LongWay = 8000;

    /// <summary>For how many seconds of the game's time it keeps away from a town in which it has seen a danger. From afar nobody can see that, so it
    /// would else turn back to the town as soon as it had left it (first value).</summary>
    private const double Shuns = 300;

    /// <summary>In seconds of the game's time: how often it looks anew where to go, and gives the walk again when that has moved or
    /// the walk has ended short; after how long a short one is given again in any case; how much longer it waits after
    /// each time that a danger broke its way off; and after how long without getting anywhere it gives up.</summary>
    internal const double LookEvery = 2, WalkEvery = 10, DaresLater = 30, StuckAfter = 60;

    /// <summary>Where it goes: to somebody, into a house of a town, or to the middle of a town.</summary>
    private readonly record struct Haven(CharacterId Who, Vector2 Place, float Near, float Far, string Name, SafeTowns.Shelter? Shelter = null)
    {
        public bool IsTown => Who.IsNone;
    }

    /// <summary>One who is to go back.</summary>
    private sealed class Returner(CharacterId id, Child child)
    {
        public readonly CharacterId Id = id;
        public readonly Child Child = child;

        /// <summary>The tick at which the danger was over, how many seconds it waits from then on, and how many dangers broke the way off.</summary>
        public long Calm;
        public double Waits;
        public int Breaks;

        /// <summary>Where the last of them was.</summary>
        public Vector2 Broke;

        /// <summary>Where to, since the last look; none: nobody and nothing is safe and within reach, so it waits.</summary>
        public Haven? To;
        public long Looked = long.MinValue / 2;

        /// <summary>The towns, by their middle, in which there was a danger to it, and when that was last seen.</summary>
        public readonly List<(Vector2 Middle, long Seen)> Shunned = [];

        /// <summary>The goal is wanted.</summary>
        public bool Wants;

        /// <summary>The place it was last sent to, and when.</summary>
        public Vector2 Walks;
        public long Leg;

        /// <summary>Where it last got on, and when.</summary>
        public Vector2 Mark;
        public long Marked;
    }

    // In slot order. Changed in the mod's step alone, while no thread of the game's asks.
    private readonly List<Returner> _back = [];

    private World? _engine;
    private bool _told, _loaded;

    /// <summary>Which towns are safe, and which house of them.</summary>
    internal SafeTowns Towns { get; } = new(world);

    internal void Bind(World engine, PopulationData? data)
    {
        _engine = engine;
        Towns.Bind(engine, data);
    }

    /// <summary>At every start of a world and after <c>cok-state restart</c>.</summary>
    internal void Ready()
    {
        _back.Clear();
        _loaded = true;
    }

    /// <summary>When a world is made: what acts on the goal in it.</summary>
    internal void Register(ChooserRegistry chooser)
    {
        if (world.Host.ReturnOff is null) InfantDanger.Tried(world.Host, HookName, () => chooser.Goal(Returning, new ReturnGoal(this)));
    }

    /// <summary>The engine's side of it. A type of its own, so that the class above loads without it.</summary>
    private sealed class ReturnGoal(WayBack back) : IModGoal
    {
        /// <summary>Asked on any thread.</summary>
        public float Desire(in ModGoalAsk ask) => back.Find(ask.Id) is { Wants: true } && back.Acts ? Wanted : 0;

        public bool Start(World engine, in ModGoalStart ask) => back.Start(engine, ask);

        /// <summary>Nothing is held for the walk: the next step sees that the goal has let it go.</summary>
        public void End(World engine, int slot, CharacterId id, TaskType type, ModGoalEnd why) { }
    }

    private bool Acts => world.ReadyTold && world.Suspended is null;

    // ---- the step ----------------------------------------------------------------------------------------------------------------------------

    /// <summary>From <see cref="InfantDanger"/>: this child ran, by itself or with somebody, and is not threatened any more.</summary>
    internal void Begin(World engine, CharacterId id)
    {
        if (!engine.Characters.TryResolveNext(id, out int slot) || engine.Characters.Cold(slot) is not { } cold || ChildOf(cold) is not { } child) return;

        child.Set(ChildFlags.Returning, true);
        if (Find(id) is not { } one)
        {
            int at = 0;
            while (at < _back.Count && _back[at].Id.Slot < id.Slot) at++;
            _back.Insert(at, one = new Returner(id, child));
        }

        (one.Calm, one.Waits, one.To, one.Looked) = (engine.Tick, one.Breaks * DaresLater, null, long.MinValue / 2);
    }

    /// <summary>The mark in the save: a child that runs now is to go back, and one that has an order is not.</summary>
    internal void Keep(CharacterCold cold, bool back) => ChildOf(cold)?.Set(ChildFlags.Returning, back);

    private Child? ChildOf(CharacterCold cold) => cold.LastingId.IsNone ? null : world.Children.GetValueOrDefault(Ids.Of(cold.LastingId));

    /// <summary>The first step after a load: whoever was to go back still is, once it has been quiet as long as after any danger. Nobody has looked round yet.</summary>
    private void Resume(World engine)
    {
        foreach (Child child in world.Children.Values)
        {
            if (!child.Has(ChildFlags.Returning)) continue;

            CharacterId id = engine.LastingIds.Find(Ids.To(child.Lasting));
            if (!id.IsNone) Begin(engine, id);
            if (Find(id) is { } one) one.Waits = InfantDanger.CalmAfter;
            else child.Set(ChildFlags.Returning, false);
        }
    }

    /// <summary>After <see cref="InfantDanger.Step"/>, which says who is threatened.</summary>
    internal void Step()
    {
        if (_engine is not { } engine) return;

        if (_loaded) Resume(engine);
        _loaded = false;
        for (int i = _back.Count - 1; i >= 0; i--)
        {
            Returner one = _back[i];
            try
            {
                if (Look(engine, one)) continue;
            }
            catch (Exception e)
            {
                // One child's error ends its way back and nobody else's.
                world.Failed("the way back", e);
            }

            _back.RemoveAt(i);
            one.Child.Set(ChildFlags.Returning, false);
            if (engine.Characters.TryResolveNext(one.Id, out int slot)) ModGoals.Done(engine, slot, Returning);
        }
    }

    /// <summary>
    /// One child's turn. False: its way back is over, because it is there, or has something to do, or cannot get on.
    /// Choice: the order Hold counts as an order to stay. A job is one that the switch lets run: the game does some, a medic's for one, with the switch off.
    /// </summary>
    private bool Look(World engine, Returner one)
    {
        if (!engine.Characters.TryResolveNext(one.Id, out int slot) || !engine.Characters.Next[slot].Alive || engine.Characters.Cold(slot) is not { IsPlayer: true } child) return false;
        if (!child.CarriedBy.IsNone || child.IsImprisoned || (child.Orders & CharacterOrders.Hold) != 0) return false;
        if (child.Jobs.Exists(job => PermaJobs.SwitchLets(engine, child, job.Type))) return false;

        // Getting up after a knock-out stands in the queue of the orders and is nobody's order.
        bool getsUp = InfantCarry.UnderOrder(engine, slot, child);
        if (getsUp && !InfantCarry.OnlyBodyActs(child)) return false;

        if (world.Danger.IsThreatened(one.Id))
        {
            // Choice: each danger on the way makes it wait longer before it sets off again, or a child between a camp of enemies and its mother would
            // run to and fro without an end.
            if (one.Wants)
            {
                Vector2 now = Flat(engine, slot);
                (one.Breaks, one.Broke) = (one.Breaks > 0 && Vector2.Distance(now, one.Broke) > Elsewhere ? 1 : one.Breaks + 1, now);
            }

            Rest(engine, slot, one);
            return true;
        }

        // One who has just learned to fight well enough runs no more while the enemies are still there: it is to be quiet for it too.
        if (InfantCarry.InDanger(engine, slot)) (one.Calm, one.Waits) = (engine.Tick, Math.Max(one.Waits, InfantDanger.CalmAfter));
        if (getsUp || !Facts.Conscious(child) || Since(engine, one.Calm) < one.Waits)
        {
            Rest(engine, slot, one);
            return true;
        }

        Vector3 at = engine.Characters.Next[slot].Position;
        Vector2 here = new(at.X, at.Z);
        if (Since(engine, one.Looked) >= LookEvery || (one.To is { IsTown: false } gone && !engine.Characters.TryResolveNext(gone.Who, out _)))
            (one.To, one.Looked) = (Choose(engine, one, child, here), engine.Tick);
        if (one.To is not { } to)
        {
            Rest(engine, slot, one);
            return true;
        }

        Vector2 there = to.IsTown ? to.Place : Flat(engine, to.Who.Slot);
        if (Vector2.Distance(here, there) <= to.Near && (to.Shelter is not { } inside || engine.Sight.BuildingOf(slot) == inside.House)) return false;

        // Only a time in which it could walk counts: while it eats or treats itself it is not stuck.
        bool holds = ModGoals.Holds(engine, slot, Returning);
        if (!one.Wants || !holds || Vector2.Distance(here, one.Mark) > Beside) (one.Mark, one.Marked) = (here, engine.Tick);
        else if (Since(engine, one.Marked) >= StuckAfter) return false;

        // Asked anew at once, or it would stand until its next look. Not asked, as the flight does, whether it is shut in behind a town's locked gate: whom it
        // goes to can be inside too, and a way that ends at the gate is given up like any other.
        bool wants = world.Host.ReturnOff is null && !Facts.CrouchingOrLying(child);
        if (wants && !one.Wants) DecisionSystem.Request(engine, slot);
        if (!wants) Rest(engine, slot, one);
        one.Wants = wants;
        if (wants && holds) Go(engine, slot, child, one, to);
        return true;
    }

    /// <summary>It is to go back, and does not go now.</summary>
    private static void Rest(World engine, int slot, Returner one)
    {
        if (one.Wants) ModGoals.Done(engine, slot, Returning);
        one.Wants = false;
    }

    /// <summary>The game has chosen the goal for it.</summary>
    private bool Start(World engine, in ModGoalStart ask)
    {
        if (!Acts || Find(ask.Id) is not { Wants: true, To: { } to } one) return false;

        CharacterCold child = engine.Characters.Cold(ask.Slot)!;
        try
        {
            if (!Go(engine, ask.Slot, child, one, to, anew: true)) return false;
        }
        catch (Exception e)
        {
            // The game would drop the goal for this world, and nobody would go back any more.
            world.Failed("the start of a way back", e);
            return false;
        }

        if (!_told) world.Log($"first way back: {child.Name}, to {to.Name}");
        _told = true;
        return true;
    }

    /// <summary>
    /// One walk to where somebody stands, into a house or to the middle of a town, given again when that has moved. False: it did not start.
    /// The game leads a child over ground that is not loaded too: it plans a long way roughly, along the roads, and finer as the ground loads round the child.
    /// Such a walk is left alone until it ends or she has gone far from where she was: a walk given anew forgets the road it had taken, and a child
    /// whose walk was given every few seconds ran to and fro where it had stopped.
    /// Choice: not the game's own follow, by which a child of the flight stays beside its mother: with that the child would take over her sneaking from
    /// hundreds of metres off, lose its own, and stand on at a locked door that has long been opened.
    /// </summary>
    private static bool Go(World engine, int slot, CharacterCold child, Returner one, in Haven to, bool anew = false)
    {
        Vector3 at = engine.Characters.Next[slot].Position;
        Vector3 there = to.Shelter?.Place ?? (to.IsTown ? new Vector3(to.Place.X, at.Y, to.Place.Y) : engine.Characters.Next[to.Who.Slot].Position);
        Vector2 place = new(there.X, there.Z);
        float far = Vector2.Distance(new Vector2(at.X, at.Z), place);
        double since = Since(engine, one.Leg);
        bool roams = far > LongWay;

        // Whatever broke the last walk off (a danger, a meal, a talk) can leave no trace of its end: then nothing but the task says that it does not walk.
        bool stands = child.WalkEnd != WalkEnd.None || engine.Characters.Next[slot].Task != (byte)CharacterTask.GoTo;
        if (!anew && since < (stands || Vector2.Distance(one.Walks, place) > (roams ? far / 4 : Beside / 2) ? LookEvery : roams ? double.PositiveInfinity : WalkEvery)) return true;

        (one.Leg, one.Walks) = (engine.Tick, place);

        // Onto the floor nearest to her, for she can be upstairs or in a bed. The middle of a town can be a wall: some ground round it, by the draw, which for
        // somebody could lie too far off to be beside her; before the ground there is loaded nobody can tell.
        if (to is { IsTown: true, Shelter: null } && IsLoaded(engine, place))
        {
            return CharacterPlacement.WalkableNear(engine, place, Rng.Mix(Rng.Key(one.Id))) is { } spot
                && TaskStart.Walk(engine, slot, spot, SpeedMode.Free, Returning, TaskSource.Goal) == StartResult.Started;
        }

        return TaskStart.Walk(engine, slot, there, SpeedMode.Free, Returning, TaskSource.Goal) == StartResult.Started;
    }

    private static double Since(World engine, long tick) => (engine.Tick - tick) * (double)engine.TickSeconds;

    // ---- where to ----------------------------------------------------------------------------------------------------------------------------

    /// <summary>
    /// The mother, however far off, else the nearest of the player's people; and a friendly town in their place when its edge is closer, unless they are in
    /// that town themselves. Asked again all the way along, so that a town it comes past takes the mother's place (answer 536); once it is in the town
    /// nothing outside is closer, so it goes on into the house and does not set off again. None: it waits where it is.
    /// Choice: while the one it would go to is in danger it waits for her, unless there is such a town; to somebody else, who may be half a day's walk
    /// away, it goes only when she cannot be gone to at all.
    /// </summary>
    private Haven? Choose(World engine, Returner back, CharacterCold child, Vector2 here)
    {
        Haven? person = Mother(engine, child, here) ?? Nearest(engine, back.Id, child, here);
        SafeTowns.Town? closest = null;
        foreach (SafeTowns.Town one in Towns.Within(child, here, Math.Min(Reach, person?.Far ?? Reach)))
        {
            // Choice: in a town already it goes on into the house, whoever walks through the middle: an enemy it notices is the flight's.
            if (one.Far > 0 && KeepsAway(engine, back, one)) continue;
            if (closest is not { } best || one.Far < best.Far) closest = one;
        }

        if (closest is not { } safe || (person is { } near && (safe.Far >= near.Far || Vector2.Distance(near.Place, safe.Middle) <= safe.Radius)))
            return person is not { } who || world.Danger.IsThreatened(who.Who) || InfantCarry.InDanger(engine, who.Who.Slot) ? null : person;

        return safe.Site is { } site && Towns.ShelterIn(site, child, here, back.To?.Shelter?.House) is { } house
            ? new Haven(CharacterId.None, new Vector2(house.Place.X, house.Place.Z), Beside, safe.Far, $"{safe.Name} ({house.Name})", house)
            : new Haven(CharacterId.None, safe.Middle, Math.Max(Beside, safe.Radius / 2), safe.Far, safe.Name);
    }

    /// <summary>Whether there is a danger in this town now, or was one a short while ago.</summary>
    private static bool KeepsAway(World engine, Returner back, in SafeTowns.Town town)
    {
        (Vector2 middle, bool disturbed) = (town.Middle, town.Disturbed);
        back.Shunned.RemoveAll(one => Since(engine, one.Seen) >= Shuns || (disturbed && one.Middle == middle));
        if (disturbed) back.Shunned.Add((middle, engine.Tick));
        return back.Shunned.Exists(one => one.Middle == middle);
    }

    /// <summary>Choice: neither the mother nor anybody else is gone to in a town the child is not safe in itself (answer 537), a Shek child to a mother in
    /// Blister Hill for example: it goes to others or into a friendly town, else it waits; and to her as soon as she has come out.</summary>
    private Haven? Mother(World engine, CharacterCold child, Vector2 here)
    {
        if (child.LastingId.IsNone || world.People.Find(Ids.Of(child.LastingId))?.Mother is not { } mother || world.People.Resolve(mother).Lasting is not { } lasting) return null;

        CharacterId id = engine.LastingIds.Find(Ids.To(lasting));
        return !id.IsNone && CanTakeIn(engine, id, child.Faction) && !Towns.Bars(child, here, Flat(engine, id.Slot)) ? HavenOf(engine, id, here) : null;
    }

    /// <summary>Choice: children who run from enemies themselves are nobody to go to, and neither are animals and infants; so two children who ran together do
    /// not stay in the wild because they have each other.</summary>
    private Haven? Nearest(World engine, CharacterId self, CharacterCold child, Vector2 here)
    {
        CharacterTable table = engine.Characters;
        Haven? nearest = null;
        for (int slot = 0; slot < table.HighWater; slot++)
        {
            if (table.Cold(slot) is not { IsPlayer: true, Fighter: not { IsAnimal: true } } cold || slot == self.Slot) continue;
            if (Vector2.Distance(here, Flat(engine, slot)) is var far && (far > Reach || (nearest is { } best && far >= best.Far))) continue;
            if (world.Danger.RunsWhenYoung(cold) || !CanTakeIn(engine, table.IdOf(slot), child.Faction) || Towns.Bars(child, here, Flat(engine, slot))) continue;
            nearest = HavenOf(engine, table.IdOf(slot), here);
        }

        return nearest;
    }

    private static Haven HavenOf(World engine, CharacterId id, Vector2 here)
    {
        Vector2 place = Flat(engine, id.Slot);
        return new Haven(id, place, Beside, Vector2.Distance(here, place), engine.Characters.Cold(id.Slot)!.Name);
    }

    /// <summary>
    /// Whether a child can go to this one: one of its own squads' people, conscious and free. Asleep in a bed is as good. Choice: a mother who has left the player's squads is not one to go to, because she lives among other people now.
    /// </summary>
    private bool CanTakeIn(World engine, CharacterId id, int faction) =>
        engine.Characters.TryResolveNext(id, out int slot) && engine.Characters.Next[slot].Alive && engine.Characters.Cold(slot) is { IsPlayer: true, IsImprisoned: false } cold
        && cold.Faction == faction && Facts.Conscious(cold);

    private static bool IsLoaded(World engine, Vector2 at) => engine.ActiveZones is not { } active || active.Contains(WorldLayout.ZoneOf(at.X, at.Y));

    private static Vector2 Flat(World engine, int slot)
    {
        Vector3 at = engine.Characters.Next[slot].Position;
        return new Vector2(at.X, at.Z);
    }

    // -------------------------------------------------------------------------------------------------------------------------------------------

    private Returner? Find(CharacterId id)
    {
        foreach (Returner one in _back)
        {
            if (one.Id == id) return one;
        }

        return null;
    }

    /// <summary>Of <c>cok-danger</c>: <c>-</c> for a child that is not to go back; else where to, how far that is, and whether it is on its way.</summary>
    internal string Tell(World engine, CharacterId id)
    {
        if (Find(id) is not { } one) return "back=-";
        if (one.To is not { } to || !engine.Characters.TryResolveNext(id, out int slot)) return "back=waits";

        float far = Vector2.Distance(Flat(engine, slot), !to.IsTown && engine.Characters.TryResolveNext(to.Who, out int who) ? Flat(engine, who) : to.Place);
        return string.Create(CultureInfo.InvariantCulture, $"back={(to.IsTown ? "town" : "person")}:{to.Name}:{far:0} goes={(ModGoals.Holds(engine, slot, Returning) ? "yes" : "no")}");
    }

    /// <summary>What steers the next step here and is not in the save (design/state.md 2.3).</summary>
    internal void AddTo(ref StateHasher hasher)
    {
        hasher.Add(world.Host.ReturnOff is null);
        hasher.Add(_loaded);
        hasher.Add(_back.Count);
        foreach (Returner one in _back)
        {
            hasher.Add(one.Id);
            hasher.Add(one.Calm);
            hasher.Add(one.Waits);
            hasher.Add(one.Breaks);
            hasher.Add(one.Broke.X);
            hasher.Add(one.Broke.Y);
            foreach ((Vector2 middle, long seen) in one.Shunned)
            {
                hasher.Add(middle.X);
                hasher.Add(middle.Y);
                hasher.Add(seen);
            }

            hasher.Add(one.To?.Who ?? CharacterId.None);
            hasher.Add(one.To?.Place.X ?? 0);
            hasher.Add(one.To?.Place.Y ?? 0);
            hasher.Add(one.To?.Near ?? 0);
            hasher.Add(one.Looked);
            hasher.Add(one.Wants);
            hasher.Add(one.Walks.X);
            hasher.Add(one.Walks.Y);
            hasher.Add(one.Leg);
            hasher.Add(one.Mark.X);
            hasher.Add(one.Mark.Y);
            hasher.Add(one.Marked);
        }
    }
}
