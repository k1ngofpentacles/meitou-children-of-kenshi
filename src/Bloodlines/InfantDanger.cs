using System.Globalization;
using System.Numerics;
using Meitou.Data.Gameplay.Ai;
using Meitou.Data.Gameplay.Bodies;
using Meitou.Simulation;
using Meitou.Simulation.Ai;
using Meitou.Simulation.Movement;
using Meitou.Simulation.Perception;
using Meitou.Simulation.Player;
using Facts = Meitou.Simulation.Bodies.CharacterFacts;

namespace MeitouChildrenOfKenshi;

/// <summary>
/// In danger (design/childhood.md 4.12 m, points 1 to 7; answers 181, 190, 240, 245, 246): one of the player's who carries a living infant, and a
/// woman late in her pregnancy, leaves her work and runs while enemies are about, unless an order of the player's stands. Work and attack goals are
/// passed over by the game's desire filter (<see cref="PassedOver"/>, asked on any thread) and nothing is taken off any list. The run is a goal of
/// the mod's own: the game weighs it beside its own ones, starts it (<see cref="Start"/>) and ends it, and this class gives it one leg after the
/// other. The father of the child, when he is near, leaves his work too and follows her by a second goal of the mod's, which steps back while
/// somebody attacks one of the two, so that the game's own defence makes him fight. A child of the player's who walks runs by the first goal too,
/// while it is too young or too poor a fighter to stay (4.12 n; answer 451). It uses public members of the engine alone. Nothing is saved:
/// after a load the first look finds the enemies anew.
/// </summary>
public sealed class InfantDanger(CokWorld world)
{
    /// <summary>The name of the flight for <c>cok-hook-fail</c> (design/tests.md 3.8).</summary>
    internal const string HookName = "flight";

    /// <summary>The name of the father's guard for the same command.</summary>
    internal const string GuardHook = "guard";

    /// <summary>The goals' numbers, which are the rows of their walks too.</summary>
    internal const TaskType Flight = (TaskType)Codes.FlightGoal, Guarding = (TaskType)Codes.GuardGoal;

    /// <summary>In seconds of the game's time, 30 ticks each: how long she stays threatened after the last look at which she was in danger, and after
    /// how long a leg of the run is given anew though she is still on it.</summary>
    internal const double CalmAfter = 10, LegEvery = 2;

    /// <summary>How far one leg goes, in units.</summary>
    internal const float LegLength = 200;

    /// <summary>What the goal is worth to her, and his to him. The game's own fight goals reach 1 to 2.</summary>
    internal const float Wanted = 100;

    /// <summary>How near to her the father has to be to guard her, in units: about 17 metres.</summary>
    internal const float GuardNear = 180;

    /// <summary>4.12 n: under the first age a child always runs, from the second on it always stays. In between it stays with a fighting skill of
    /// <see cref="SkillPerYear"/> for each year that it is short of the second. In years of the child's own age (<see cref="ModelAge"/>).</summary>
    internal const double AlwaysRuns = 8, AlwaysStays = 16, SkillPerYear = 5;

    /// <summary>One who is threatened.</summary>
    private sealed class Runner(CharacterId id)
    {
        public readonly CharacterId Id = id;

        /// <summary>The tick at which she was last in danger, and the middle of those who put her there.</summary>
        public long Danger;
        public Vector3 From;

        /// <summary>No order by hand stands: her work and her attack goals are passed over.</summary>
        public bool Passes;

        /// <summary>And she can run: the goal is wanted.</summary>
        public bool Runs;

        /// <summary>Of a child: the carrier or the pregnant woman it runs with; none while it runs by itself.</summary>
        public CharacterId With;

        /// <summary>Whom this class last had it follow, until the game's memory of that is taken back.</summary>
        public CharacterId Follows;

        /// <summary>A child of 4.12 n that has run since the last order it had: it goes back when the danger is over (4.12 p).</summary>
        public bool Ran;

        /// <summary>The tick of her last leg, and which it is of this danger; the count is for <c>cok-danger</c> alone.</summary>
        public long Leg;
        public int Legs;
    }

    /// <summary>A father who is near somebody who is threatened, and has no order by hand: his work is passed over.</summary>
    private sealed class Guard(CharacterId id)
    {
        public readonly CharacterId Id = id;

        /// <summary>Whom he guards.</summary>
        public CharacterId Charge;

        /// <summary>Nobody attacks either of the two: his goal is wanted, and he stays with her.</summary>
        public bool Stays;
    }

    // Only those who are threatened, in slot order: on a quiet day the filter, which is asked for every goal of everybody, tests one count. It is
    // changed in the mod's step alone, while no thread of the game's asks. Nobody guards while nobody is threatened.
    private readonly List<Runner> _threatened = [];
    private readonly List<Guard> _guards = [];

    // Of one step, kept so that a steady tick makes no lists: who runs when enemies come, and which children do, none of whom is in both; for each of the first the infant in arms, or the father of the unborn
    // child; and which father is near whom.
    private readonly List<CharacterId> _now = [];
    private readonly List<CharacterId> _young = [];
    private readonly List<(CharacterId Of, Child? Infant, PersonId? Father)> _children = [];
    private readonly List<(CharacterId Id, CharacterId Charge, float Far)> _near = [];

    private readonly HashSet<string> _told = [];
    private string? _passed;
    private World? _engine;

    /// <summary>Handed in by <c>CokSystem</c> at each call into the mod, as that of <see cref="Birth"/> is.</summary>
    internal void Bind(World engine) => _engine = engine;

    /// <summary>At every start of a world and after <c>cok-state restart</c>.</summary>
    internal void Ready()
    {
        _threatened.Clear();
        _guards.Clear();
    }

    // ---- the goals are the mod's own (5 to 7) ------------------------------------------------------------------------------------------------

    /// <summary>From <c>Mod.Initialize</c>, for each of the two goals: its number is taken for this mod. When the game refuses it nobody runs, or no
    /// father follows, and the rest goes on.</summary>
    internal static void Claim(CokHost host, string hook, Action claim)
    {
        if (Tried(host, hook, claim)) Set(host, hook, null);
    }

    /// <summary>When a world is made: what acts on the goals in it. A throw that reached the game would take the desire filter with it.</summary>
    internal void Register(ChooserRegistry chooser)
    {
        if (world.Host.FlightOff is null) Tried(world.Host, HookName, () => chooser.Goal(Flight, new FlightGoal(this)));
        if (world.Host.GuardOff is null) Tried(world.Host, GuardHook, () => chooser.Goal(Guarding, new GuardGoal(this)));
    }

    internal static bool Tried(CokHost host, string hook, Action act)
    {
        try
        {
            act();
            return true;
        }
        catch (Exception e)
        {
            TurnOff(host, hook, $"{e.GetType().Name}: {e.Message.ReplaceLineEndings(" ")}");
            return false;
        }
    }

    /// <summary>One of the two goals is out of use, and one line says why.</summary>
    internal static void TurnOff(CokHost host, string hook, string reason)
    {
        Set(host, hook, reason);
        host.Log($"{hook} off: {reason}");
    }

    private static void Set(CokHost host, string hook, string? off)
    {
        if (hook == GuardHook) host.GuardOff = off;
        else if (hook == WayBack.HookName) host.ReturnOff = off;
        else host.FlightOff = off;
    }

    /// <summary>The engine's side of the flight. A type of its own, so that the class above loads without it.</summary>
    private sealed class FlightGoal(InfantDanger danger) : IModGoal
    {
        /// <summary>Asked on any thread.</summary>
        public float Desire(in ModGoalAsk ask) => danger.Find(ask.Id) is { Runs: true } && danger.Acts ? Wanted : 0;

        public bool Start(World engine, in ModGoalStart ask) => danger.Start(engine, ask);

        /// <summary>Nothing is held for the run: the next beat sees that the goal has let her go.</summary>
        public void End(World engine, int slot, CharacterId id, TaskType type, ModGoalEnd why) { }
    }

    /// <summary>The engine's side of the father's guard.</summary>
    private sealed class GuardGoal(InfantDanger danger) : IModGoal
    {
        /// <summary>Asked on any thread.</summary>
        public float Desire(in ModGoalAsk ask) => danger.GuardOf(ask.Id) is { Stays: true } && danger.Acts ? Wanted : 0;

        public bool Start(World engine, in ModGoalStart ask) => danger.StartGuard(engine, ask);

        /// <summary>As that of the flight.</summary>
        public void End(World engine, int slot, CharacterId id, TaskType type, ModGoalEnd why) { }
    }

    private bool Acts => world.ReadyTold && world.Suspended is null;

    // ---- the step ----------------------------------------------------------------------------------------------------------------------------

    /// <summary>After <see cref="InfantCarry.Step"/>, which can take an infant off an arm.</summary>
    internal void Step()
    {
        if (_engine is not { } engine) return;

        if (_passed is { } passed) First("work left", passed);
        Gather(engine);
        for (int i = _threatened.Count - 1; i >= 0; i--)
        {
            if (!IsRunner(_threatened[i].Id)) Calm(engine, _threatened[i]);
        }

        // The children after the others, because a child near one of those shares her danger and runs with her.
        LookAt(engine, _now, young: false);
        LookAt(engine, _young, young: true);
        Fathers(engine);
    }

    private bool IsRunner(CharacterId id) => _now.Contains(id) || _young.Contains(id);

    private void LookAt(World engine, List<CharacterId> all, bool young)
    {
        foreach (CharacterId id in all)
        {
            try
            {
                Look(engine, id, young);
            }
            catch (Exception e)
            {
                // One character's error skips that character for this step and nobody else.
                world.Failed("the flight", e);
            }
        }
    }

    /// <summary>
    /// Point 1: who runs when enemies come. Whoever of the player's carries a living infant of the player's, and a pregnant woman from the share
    /// <c>SlowStart</c> of her term on, whether or not the slowdown is switched on (V149). In slot order, because a dictionary has none. With each the
    /// child it is for, by which point 6 finds the father.
    /// </summary>
    private void Gather(World engine)
    {
        _now.Clear();
        _young.Clear();
        _children.Clear();
        foreach (Child child in world.Children.Values)
        {
            if (child.Phase == Phase.Infant) Add(engine, world.Carry.HolderOf(child), child, null);
        }

        double now = world.Clock.Day, from = world.Settings.SlowStart;
        foreach (Cycle woman in world.Conception.Active)
        {
            if (woman.Pregnancy is { } pregnancy && ConceptionMath.Progress(pregnancy, now) >= from) Add(engine, woman.Id, null, pregnancy.Father);
        }

        // 4.12 n, after the others: a child that carries an infant runs as whoever carries one, at any age.
        foreach (Child child in world.Children.Values)
        {
            if (child.Phase == Phase.Infant || child.Model.Age >= AlwaysStays) continue;

            CharacterId id = engine.LastingIds.Find(Ids.To(child.Lasting));
            if (id.IsNone || !engine.Characters.TryResolveNext(id, out int slot) || engine.Characters.Cold(slot) is not { IsPlayer: true } cold) continue;
            if (!StaysToFight(child.Model.Age, FightingSkill(cold)) && !_now.Contains(id)) _young.Add(id);
        }

        if (_now.Count > 1) _now.Sort(static (a, b) => a.Slot.CompareTo(b.Slot));
        if (_young.Count > 1) _young.Sort(static (a, b) => a.Slot.CompareTo(b.Slot));
    }

    /// <summary>4.12 n, point 1: whether a child of this age and fighting skill stays when enemies come.</summary>
    internal static bool StaysToFight(double age, double skill) => age >= AlwaysRuns && skill >= SkillNeeded(age);

    /// <summary>The fighting skill from which on a child of this age stays. Under <see cref="AlwaysRuns"/> none is enough.</summary>
    internal static double SkillNeeded(double age) => Math.Max(0, SkillPerYear * (AlwaysStays - age));

    /// <summary>4.12 n, point 2: the mean of the better attack and the better defence, as trained: neither a wound nor hunger nor gear changes it, so that
    /// nobody changes sides in the middle of a fight.</summary>
    private static double FightingSkill(CharacterCold cold)
    {
        if (cold.Stats is not { } stats) return 0;

        float attack = Math.Max(stats.Stored(StatsEnumerated.MeleeAttack), Math.Max(stats.Stored(StatsEnumerated.MartialArts), stats.Stored(StatsEnumerated.Crossbows)));
        float defence = Math.Max(stats.Stored(StatsEnumerated.MeleeDefence), stats.Stored(StatsEnumerated.Dodge));
        return (attack + defence) / 2.0;
    }

    private void Add(World engine, CharacterId id, Child? infant, PersonId? father)
    {
        if (id.IsNone || !engine.Characters.TryResolveNext(id, out int slot) || engine.Characters.Cold(slot) is not { IsPlayer: true }) return;

        if (!_now.Contains(id)) _now.Add(id);
        _children.Add((id, infant, father));
    }

    /// <summary>
    /// Points 2 to 5 for one of them. A child (4.12 n) that stands near a carrier or a pregnant woman who runs is in danger as long as she is.
    /// Choice: every tick, where the text says "at a beat" and names none. The game looks around for her every 15 ticks, so this costs little, and an
    /// order by hand counts from the tick on in which it is given.
    /// </summary>
    private void Look(World engine, CharacterId id, bool young)
    {
        int slot = id.Slot;
        CharacterCold her = engine.Characters.Cold(slot)!;
        Runner? runner = Find(id), lead = young ? LeadOf(engine, slot) : null;
        bool danger = InDanger(engine, slot, out Vector3 from, out _);
        if (danger || lead is not null)
        {
            if (runner is null) _threatened.Insert(PlaceOf(slot), runner = new Runner(id));
            // Her danger is no later than this tick, so a child calms down no later than she does by it.
            if (danger) (runner.Danger, runner.From) = (engine.Tick, from);
            else if (lead!.Danger >= runner.Danger) (runner.Danger, runner.From) = (lead.Danger, lead.From);
        }
        else if (runner is null) return;
        else if (Since(engine, runner.Danger) >= CalmAfter)
        {
            Calm(engine, runner);
            return;
        }

        // 3: an order by hand stands, one that is blocked too. 4: asked anew at once, or a walk that a job has begun would go on.
        bool passes = !InfantCarry.UnderOrder(engine, slot, her);
        if (passes && !runner.Passes) DecisionSystem.Request(engine, slot);
        runner.Passes = passes;
        bool ran = young && runner.Ran && (passes || InfantCarry.OnlyBodyActs(her));

        // 5: not behind a town's locked gate, and not while she crouches or lies.
        runner.Runs = passes && world.Host.FlightOff is null && !Facts.CrouchingOrLying(her) && !SelfPreservation.Walled(engine, slot);
        runner.With = runner.Runs && lead is not null ? lead.Id : CharacterId.None;
        if (ModGoals.Holds(engine, slot, Flight)) Run(engine, slot, her, runner);
        ran |= young && runner.Runs && ModGoals.Holds(engine, slot, Flight);
        if (ran != runner.Ran) world.Back.Keep(her, ran);
        runner.Ran = ran;

        // Last, because the game's memory of a follow is taken back only once the follow itself does not run any more.
        if (runner.Follows.IsNone || runner.Follows == runner.With || her.Running is { Task: CharacterTask.Follow }) return;
        Unfollow(engine, slot, runner.Follows);
        runner.Follows = CharacterId.None;
    }

    /// <summary>The goal holds her: it ends, or she gets what is next of the run.</summary>
    private static void Run(World engine, int slot, CharacterCold her, Runner runner)
    {
        bool follows = her.Running is { Task: CharacterTask.Follow };
        if (!runner.Runs) ModGoals.Done(engine, slot, Flight);
        else if (!runner.With.IsNone)
        {
            if (!follows || runner.With != runner.Follows) RunWith(engine, slot, runner);
        }
        else if (follows || her.WalkEnd != WalkEnd.None || Since(engine, runner.Leg) >= LegEvery) Leg(engine, slot, runner);
    }

    /// <summary>She is not threatened any more, or is nobody who runs: her work and her fights are hers again, and a run ends where she is.</summary>
    private void Calm(World engine, Runner runner)
    {
        _threatened.Remove(runner);
        if (engine.Characters.TryResolveNext(runner.Id, out int slot)) LetGo(engine, slot, Flight, runner.Follows);
        if (runner.Ran) world.Back.Begin(engine, runner.Id);
    }

    private static bool RunWith(World engine, int slot, Runner runner)
    {
        if (!Follow(engine, slot, Flight, runner.With)) return false;

        runner.Follows = runner.With;
        return true;
    }

    /// <summary>4.12 n, point 4: the nearest carrier or pregnant woman who runs, within <see cref="GuardNear"/> of a child; the first of equals in slot order.</summary>
    private Runner? LeadOf(World engine, int slot)
    {
        Runner? nearest = null;
        float least = GuardNear;
        foreach (Runner runner in _threatened)
        {
            if (!runner.Runs || !_now.Contains(runner.Id)) continue;

            float far = Vector3.Distance(engine.Characters.Next[slot].Position, engine.Characters.Next[runner.Id.Slot].Position);
            if (far > least || (nearest is not null && far == least)) continue;
            (nearest, least) = (runner, far);
        }

        return nearest;
    }

    private static double Since(World engine, long tick) => (engine.Tick - tick) * (double)engine.TickSeconds;

    // ---- the run (5) -------------------------------------------------------------------------------------------------------------------------

    /// <summary>The game has chosen the goal for her. False: she gets no first leg, and the game asks again a little later.</summary>
    private bool Start(World engine, in ModGoalStart ask)
    {
        if (!Acts || Find(ask.Id) is not { Runs: true } runner) return false;

        try
        {
            if (!(runner.With.IsNone ? Leg(engine, ask.Slot, runner) : RunWith(engine, ask.Slot, runner))) return false;
        }
        catch (Exception e)
        {
            // The game would drop the goal for this world, and nobody would run any more.
            world.Failed("the start of a flight", e);
            return false;
        }

        // Choice: a line of its own for the first child, or a family whose mother runs first would never show it.
        if (_young.Contains(ask.Id)) First("child's flight", $"{engine.Characters.Cold(ask.Slot)!.Name}, {(runner.With.IsNone ? "alone" : "with " + engine.Characters.Cold(runner.With.Slot)!.Name)}");
        else First("flight", $"{engine.Characters.Cold(ask.Slot)!.Name}, {(world.Carry.InfantOf(ask.Id) is { } infant ? "who carries " + world.Infant.Label(infant.Lasting) : "who is pregnant")}");
        return true;
    }

    /// <summary>One leg: straight away from the middle of those who put her in danger. At its end she stands until the next one is given.</summary>
    private static bool Leg(World engine, int slot, Runner runner)
    {
        (runner.Leg, runner.Legs) = (engine.Tick, runner.Legs + 1);
        Vector3 at = engine.Characters.Next[slot].Position;
        Vector2 here = new(at.X, at.Z), away = here - new Vector2(runner.From.X, runner.From.Z);

        // Choice: when the middle is where she stands, one way is as good as another; the text does not name the case.
        away = away.LengthSquared() > 1e-4f ? Vector2.Normalize(away) : Vector2.UnitX;
        return CharacterPlacement.WalkableNear(engine, here + (away * LegLength), Rng.Mix(Rng.Key(runner.Id) ^ (ulong)engine.Tick)) is { } to
            && TaskStart.Walk(engine, slot, to, SpeedMode.Free, Flight, TaskSource.Goal) == StartResult.Started;
    }

    // ---- the father (6) ----------------------------------------------------------------------------------------------------------------------

    /// <summary>
    /// Point 6, after the looks above, which say who is threatened: each father who can guard one of them guards the nearest. Whoever cannot any more
    /// has his work back.
    /// </summary>
    private void Fathers(World engine)
    {
        if (_threatened.Count == 0 && _guards.Count == 0) return;

        _near.Clear();
        foreach ((CharacterId of, Child? infant, PersonId? unborn) in _children)
        {
            if (Find(of) is null || (infant is null ? unborn : world.People.Find(infant.Lasting)?.Father) is not { } father) continue;
            if (!CanGuard(engine, of, father, out CharacterId id, out float far)) continue;

            int known = NearOf(id);
            if (known < 0) _near.Add((id, of, far));
            else if (far < _near[known].Far || (far == _near[known].Far && of.Slot < _near[known].Charge.Slot)) _near[known] = (id, of, far);
        }

        for (int i = _guards.Count - 1; i >= 0; i--)
        {
            Guard guard = _guards[i];
            if (NearOf(guard.Id) >= 0) continue;

            _guards.RemoveAt(i);
            if (engine.Characters.TryResolveNext(guard.Id, out int slot)) LetGo(engine, slot, Guarding, guard.Charge);
        }

        // In slot order, because a dictionary has none.
        if (_near.Count > 1) _near.Sort(static (a, b) => a.Id.Slot.CompareTo(b.Id.Slot));
        foreach ((CharacterId id, CharacterId charge, _) in _near)
        {
            try
            {
                Watch(engine, id, charge);
            }
            catch (Exception e)
            {
                world.Failed("the father's guard", e);
            }
        }
    }

    private int NearOf(CharacterId father)
    {
        for (int i = 0; i < _near.Count; i++)
        {
            if (_near[i].Id == father) return i;
        }

        return -1;
    }

    /// <summary>
    /// Whether he guards her now: one of the player's in this world, conscious, without an order by hand, near her, and none who runs himself, as he
    /// does with an infant in his arms. A dead one is not conscious.
    /// </summary>
    private bool CanGuard(World engine, CharacterId of, PersonId father, out CharacterId id, out float far)
    {
        (id, far) = (CharacterId.None, 0);
        if (world.People.Resolve(father).Lasting is not { } lasting) return false;

        id = engine.LastingIds.Find(Ids.To(lasting));
        if (id.IsNone || !engine.Characters.TryResolveNext(id, out int slot) || engine.Characters.Cold(slot) is not { IsPlayer: true } him) return false;
        if (IsRunner(id) || !Facts.Conscious(him) || InfantCarry.UnderOrder(engine, slot, him)) return false;

        far = Vector3.Distance(engine.Characters.Next[slot].Position, engine.Characters.Next[of.Slot].Position);
        return far <= GuardNear;
    }

    /// <summary>
    /// One father who guards. While somebody attacks her or him his goal steps back: the defence that belongs to following acts under a follow job or
    /// order alone, and what the game's own defence is worth to him is far below any goal of the mod's (V150 B).
    /// Seen on the simulator: the game's defence takes her attacker on only within 150 units of her (<c>RetaliationSystem.ProtectReach</c>). While one
    /// comes after her from farther off he neither follows nor fights, by the text's own words; the point is back with a decision sitting.
    /// </summary>
    private void Watch(World engine, CharacterId id, CharacterId charge)
    {
        int slot = id.Slot;
        bool stays = world.Host.GuardOff is null && InfantCarry.AttackerOf(engine, charge.Slot) < 0 && InfantCarry.AttackerOf(engine, slot) < 0;
        Guard? guard = GuardOf(id);

        // Asked anew at once: his work, or the fight that is over, would go on until his next look.
        if (guard is null || guard.Stays != stays) DecisionSystem.Request(engine, slot);
        if (guard is null) _guards.Add(guard = new Guard(id) { Charge = charge });   // hashed in the order of coming, which is the same on every run
        bool another = guard.Charge != charge;
        (guard.Charge, guard.Stays) = (charge, stays);
        if (!ModGoals.Holds(engine, slot, Guarding)) return;

        if (!stays) LetGo(engine, slot, Guarding, guard.Charge);
        else if (another) Follow(engine, slot, Guarding, guard.Charge);
    }

    /// <summary>The game has chosen the goal for him.</summary>
    private bool StartGuard(World engine, in ModGoalStart ask)
    {
        if (!Acts || GuardOf(ask.Id) is not { Stays: true } guard) return false;

        try
        {
            if (!Follow(engine, ask.Slot, Guarding, guard.Charge)) return false;
        }
        catch (Exception e)
        {
            // As at the start of a flight.
            world.Failed("the start of a father's guard", e);
            return false;
        }

        First("guard", $"{engine.Characters.Cold(ask.Slot)!.Name}, who stays with {engine.Characters.Cold(guard.Charge.Slot)!.Name}");
        return true;
    }

    /// <summary>The game's own follow, which keeps him 20 to 40 units from her or at his place in the formation, as fast as she goes. For a father under
    /// his goal, for a child under that of the flight.</summary>
    private static bool Follow(World engine, int slot, TaskType goal, CharacterId whom) =>
        TaskStart.Start(engine, slot, new TaskRequest(CharacterTask.Follow, goal, TaskSource.Goal) { Target = whom }) == StartResult.Started;

    /// <summary>He follows her no more. The game keeps whom somebody followed until another follow or an order, so that is taken back with it.</summary>
    private static void LetGo(World engine, int slot, TaskType goal, CharacterId whom)
    {
        ModGoals.Done(engine, slot, goal);
        Unfollow(engine, slot, whom);
    }

    private static void Unfollow(World engine, int slot, CharacterId whom)
    {
        if (!whom.IsNone && engine.Characters.Cold(slot) is { } him && him.FollowOrder == whom && him.Running is not { Task: CharacterTask.Follow }) him.FollowOrder = CharacterId.None;
    }

    // ---- in danger (2) -----------------------------------------------------------------------------------------------------------------------

    /// <summary>
    /// <see cref="InfantCarry.InDanger"/>, with the middle of those who put her in danger and how many they are.
    /// Choice: when she sees and hears none of them, it is the place of who attacks her; the text speaks of "the entries" alone.
    /// Choice: nobody of her own faction counts among the entries either. The game tags whoever fights her as an enemy, a sparring partner too, and
    /// the text leaves out her own people for the attack alone.
    /// </summary>
    internal static bool InDanger(World engine, int slot, out Vector3 middle, out int count)
    {
        (middle, count) = (Vector3.Zero, 0);
        int? own = engine.Characters.Cold(slot)?.Faction;
        if (Facts.Senses(engine, slot) is { } senses)
        {
            // By index: it runs in every tick, and a loop over the interface would make an object each time.
            IReadOnlyList<SenseEntry> entries = senses.Entries;
            for (int i = 0; i < entries.Count; i++)
            {
                SenseEntry entry = entries[i];
                if (!InfantCarry.IsThreat(entry) || engine.Characters.Cold(entry.Target)?.Faction == own) continue;

                middle += entry.Place;
                count++;
            }
        }

        if (count > 1) middle /= count;
        if (count == 0 && InfantCarry.AttackerOf(engine, slot) is >= 0 and var attacker) (middle, count) = (engine.Characters.Next[attacker].Position, 1);
        return count > 0;
    }

    // ---- what is passed over (4) -------------------------------------------------------------------------------------------------------------

    /// <summary>
    /// Whether the game passes over a job or a goal of somebody who is threatened: every job of the list, and the goals 15 Protect allies and 16 of
    /// Hold. Never an order, which would leave her queue for good, and never goal 32 Self preservation. Of a father who guards the jobs alone, because
    /// he is to fight. Asked on any thread.
    /// Choice: his job 16 Attacking enemies goes on. Point 4 names it among the attack goals, and point 6 leaves him those.
    /// </summary>
    internal bool PassedOver(World engine, in GoalDesireAsk ask)
    {
        if (_threatened.Count == 0) return false;

        bool job = ask.Kind == GoalDesireKind.Job;
        if ((!job && !(ask.Kind == GoalDesireKind.Goal && ask.Type is TaskType.ProtectAllies or TaskType.AttackEnemies)) || !Acts) return false;
        if (Find(ask.Character) is not { Passes: true } && !(job && ask.Type != TaskType.AttackEnemies && GuardOf(ask.Character) is not null)) return false;

        if (ask.Desire > 0 && _passed is null) Interlocked.CompareExchange(ref _passed, $"{engine.Characters.Cold(ask.Character.Slot)?.Name} {ask.Type}", null);
        return true;
    }

    // -------------------------------------------------------------------------------------------------------------------------------------------

    /// <summary>Whether somebody runs from enemies now, or would if no order stood.</summary>
    internal bool IsThreatened(CharacterId id) => Find(id) is not null;

    /// <summary>Who wants to run from enemies now, and whether it is one of the children of 4.12 n.</summary>
    internal IEnumerable<(CharacterId Id, bool Young)> Running()
    {
        foreach (Runner runner in _threatened)
        {
            if (runner.Runs) yield return (runner.Id, _young.Contains(runner.Id));
        }
    }

    /// <summary>Whether this is a child of the squad's that runs when enemies come (4.12 n, point 1), or an infant.</summary>
    internal bool RunsWhenYoung(CharacterCold cold) =>
        !cold.LastingId.IsNone && world.Children.GetValueOrDefault(Ids.Of(cold.LastingId)) is { } child
        && (child.Phase == Phase.Infant || (child.Model.Age < AlwaysStays && !StaysToFight(child.Model.Age, FightingSkill(cold))));

    private Runner? Find(CharacterId id)
    {
        foreach (Runner runner in _threatened)
        {
            if (runner.Id == id) return runner;
        }

        return null;
    }

    private Guard? GuardOf(CharacterId id)
    {
        foreach (Guard guard in _guards)
        {
            if (guard.Id == id) return guard;
        }

        return null;
    }

    private int PlaceOf(int slot)
    {
        int at = 0;
        while (at < _threatened.Count && _threatened[at].Id.Slot < slot) at++;
        return at;
    }

    /// <summary><c>cok-danger</c>: what holds for a character now.</summary>
    internal string Tell(CharacterId id)
    {
        World engine = _engine ?? throw new CommandError(CommandTable.NotReadyError);
        if (!engine.Characters.TryResolveNext(id, out int slot) || engine.Characters.Cold(slot) is not { } her) throw new CommandError("not in the world");

        Gather(engine);
        InDanger(engine, slot, out Vector3 middle, out int enemies);
        Runner? runner = Find(id);
        Guard? guard = GuardOf(id);
        Vector3 at = engine.Characters.Next[slot].Position, speed = engine.Characters.Next[slot].Velocity;
        static string YesNo(bool value) => value ? "yes" : "no";
        return string.Create(CultureInfo.InvariantCulture, $"runner={YesNo(IsRunner(id))} enemies={enemies} away={(enemies > 0 ? Vector3.Distance(at, middle) : 0):0.#} quarry={world.Enemies.Tell(id)} threatened={YesNo(runner is not null)} "
            + $"order={YesNo(InfantCarry.HasOrder(engine, slot, her))} passes={YesNo(runner?.Passes == true || guard is not null)} wants={YesNo(runner?.Runs == true)} flees={YesNo(ModGoals.Holds(engine, slot, Flight))} legs={runner?.Legs ?? 0} "
            + $"{Young(engine, id, her, runner)}task={her.Running?.Row.ToString() ?? "-"} attacked-by={(InfantCarry.AttackerOf(engine, slot) is >= 0 and var by ? engine.Characters.Cold(by)!.Name : "-")} fights={YesNo(her.InCombat)} "
            + $"guards={(guard is not null && engine.Characters.TryResolveNext(guard.Charge, out int of) ? engine.Characters.Cold(of)!.Name : "-")} stays={YesNo(guard?.Stays == true)} follows={YesNo(ModGoals.Holds(engine, slot, Guarding))} "
            + $"near={(guard is not null ? Vector3.Distance(at, engine.Characters.Next[guard.Charge.Slot].Position) : 0):0.#} speed={new Vector2(speed.X, speed.Z).Length():0.#}");
    }

    /// <summary>Of <c>cok-danger</c>, for a child of the squad that walks: its age and fighting skill, the skill it needs to stay, with whom it runs, and whom the
    /// game has it follow; and its way back to safety.</summary>
    private string Young(World engine, CharacterId id, CharacterCold cold, Runner? runner)
    {
        if (cold.LastingId.IsNone || world.Children.GetValueOrDefault(Ids.Of(cold.LastingId)) is not { Phase: not Phase.Infant } child) return "";

        double age = child.Model.Age;
        string needs = age < AlwaysRuns ? "-" : SkillNeeded(age).ToString("0.##", CultureInfo.InvariantCulture);
        string with = runner is { With.IsNone: false } && engine.Characters.TryResolveNext(runner.With, out int lead) ? engine.Characters.Cold(lead)!.Name : "-";
        string follow = !cold.FollowOrder.IsNone && engine.Characters.TryResolveNext(cold.FollowOrder, out int whom) ? engine.Characters.Cold(whom)!.Name : "-";
        return string.Create(CultureInfo.InvariantCulture, $"{world.Back.Tell(engine, id)} age={age:0.##} skill={FightingSkill(cold):0.##} needs={needs} with={with} follow={follow} ");
    }

    /// <summary>One line in each world, the first time a rule acts. Choice: the words after the colon; the design names <c>first flight</c> and <c>first guard</c> alone.</summary>
    private void First(string what, string text)
    {
        if (_told.Add(what)) world.Log($"first {what}: {text}");
    }

    /// <summary>What steers the next step here and is not in the save (design/state.md 2.3).</summary>
    internal void AddTo(ref StateHasher hasher)
    {
        hasher.Add(world.Host.FlightOff is null);
        hasher.Add(_threatened.Count);
        foreach (Runner runner in _threatened)
        {
            hasher.Add(runner.Id);
            hasher.Add(runner.Danger);
            hasher.Add(runner.From);
            hasher.Add(runner.Passes);
            hasher.Add(runner.Runs);
            hasher.Add(runner.With);
            hasher.Add(runner.Follows);
            hasher.Add(runner.Leg);
            hasher.Add(runner.Ran);
        }

        hasher.Add(world.Host.GuardOff is null);
        hasher.Add(_guards.Count);
        foreach (Guard guard in _guards)
        {
            hasher.Add(guard.Id);
            hasher.Add(guard.Charge);
            hasher.Add(guard.Stays);
        }
    }
}
