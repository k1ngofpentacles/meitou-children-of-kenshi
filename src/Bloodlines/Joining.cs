using System.Globalization;
using System.Numerics;
using Meitou.Data;
using Meitou.Data.Characters;
using Meitou.Data.Fcs;
using Meitou.Data.Gameplay;
using Meitou.Simulation;
using Meitou.Simulation.Ai;
using Meitou.Simulation.Bodies;
using Meitou.Simulation.Carrying;
using Meitou.Simulation.Factions;
using Meitou.Simulation.Items;
using Meitou.Simulation.Locks;
using Meitou.Simulation.Player;
using Meitou.Simulation.Population;

namespace MeitouChildrenOfKenshi;

/// <summary>
/// The joining (design/childhood.md 4.12 i): when its carried days are over an infant becomes a child of three in a squad, with its own
/// look, its clothes and its name, and its Early Childhood begins. All of it in one serial step, because a save between two steps would
/// hold a child in a squad nobody can select. The mark of the infant comes off first, before anything else is changed (V101); after it each numbered step
/// has its own guard, so that an error in one does not cost the child the others.
/// </summary>
internal sealed class Joining(CokWorld world)
{
    /// <summary>What the infant's commands answer for anybody else.</summary>
    internal const string NoInfant = "not an infant";

    // In memory only, by lasting id, and hashed: who is to join before its day, and whether the free screen is due for it; and the hour in which its
    // mark did not come off.
    private readonly SortedDictionary<long, bool> _due = [];
    private readonly SortedDictionary<long, long> _stuck = [];

    private World? _engine;

    /// <summary>The line of the first is out. Like <see cref="_firstTold"/> it is a matter of the log alone.</summary>
    private bool _lyingTold;

    /// <summary>The line of the first that stood beside its bed is out.</summary>
    private bool _besideTold;
    internal BesideBed Beside { get; } = new(world);

    // In memory only, by lasting id, and hashed: who woke in a bed, in which bed, where it lay, and in which tick.
    private readonly SortedDictionary<long, (string Bed, Vector3 Lay, long Tick)> _rising = [];
    private PopulationData? _data;
    private bool _firstTold;

    /// <summary>A character in the world, as this step finds it.</summary>
    private readonly record struct Someone(CharacterId Id, int Slot, CharacterCold Cold);

    /// <summary>Handed in by <c>CokSystem</c> at each call into the mod, as those of <see cref="Birth"/> are.</summary>
    internal void Bind(World engine, PopulationData? data) => (_engine, _data) = (engine, data);

    private World Engine => _engine ?? throw new InvalidOperationException("the engine's world is not there yet");

    private PopulationData Data => _data ?? throw new InvalidOperationException("the game's data is not there");

    /// <summary>The lying body of an infant takes the measures of the look it has now (<see cref="LyingBody"/>). Its look changes while it is carried, and the engine lays it down
    /// with those it had when it was taken up; so this is asked in every step, and does nothing when they are the same.</summary>
    internal void Measure(CharacterId id)
    {
        if (_engine is { } engine) LyingBody.TakeLook(engine, id);
    }

    /// <summary>The world became ready, or was started afresh.</summary>
    internal void Ready()
    {
        _due.Clear();
        _stuck.Clear();
        _rising.Clear();
    }

    internal void Forget(long lasting)
    {
        _rising.Remove(lasting);
        _due.Remove(lasting);
        _stuck.Remove(lasting);
    }

    // ---- when ------------------------------------------------------------------------------------------------------------------------------

    /// <summary>
    /// For every living infant in every step: joins when its days are over and nothing holds it back.
    /// </summary>
    /// <returns>Whether it has joined.</returns>
    internal bool Try(Child child)
    {
        bool asked = _due.TryGetValue(child.Lasting, out bool screen);
        if (!asked && world.Infant.Progress(child, world.Clock.Day) < 1) return false;
        if (_stuck.TryGetValue(child.Lasting, out long hour) && hour == Hour) return false;

        return WhyNot(child, out Someone infant) is null && Run(child, infant, nameDue: !asked || screen);
    }

    /// <summary>It joins now, whatever its age, and as soon as it can when something holds it back.</summary>
    internal bool Now(Child child, bool nameDue)
    {
        _due[child.Lasting] = nameDue;
        return Try(child);
    }

    /// <summary><c>cok-join</c>. The reason it could not, or null.</summary>
    /// <param name="screen">Whether the free screen is due for the child afterwards: only when it is asked for, so that no scenario is stopped by it.</param>
    internal string? Command(CharacterId id, bool screen)
    {
        if (Of(id) is not { } who) return "not in the world";
        if (who.Cold.LastingId.IsNone || !world.Children.TryGetValue(Ids.Of(who.Cold.LastingId), out Child? child) || child.Phase != Phase.Infant) return NoInfant;
        if (WhyNot(child, out _) is { } reason) return reason;

        _stuck.Remove(child.Lasting);
        return Now(child, nameDue: screen) ? null : "its look was refused; it is tried again";
    }

    private long Hour => (long)Math.Floor(world.Clock.Hour);

    /// <summary>
    /// Why the joining has to wait; null when it need not. One that is not in the world waits until it is, and one of the player's that a
    /// stranger carries until it is set down (answer 203); nothing depends on who holds one that is not the player's (V109).
    /// Choice: one whose race file is away waits for it, as its days stand still then (V98): without the file it has no newborn values, no
    /// targets and no look to join with. The design does not name the case.
    /// </summary>
    private string? WhyNot(Child child, out Someone infant)
    {
        infant = default;
        if (_engine is null || _data is null || Of(Engine.LastingIds.Find(Ids.To(child.Lasting))) is not { } found) return "not in the world";

        infant = found;
        if (!Lives(found.Cold)) return "dead";
        if (world.Growth.RaceMissing(child)) return $"the file of its race is not there: {child.RaceKey}";
        return found.Cold.IsPlayer && Of(found.Cold.CarriedBy) is { Cold.IsPlayer: false } ? "a stranger carries it" : null;
    }

    // ---- the steps -------------------------------------------------------------------------------------------------------------------------

    private bool Run(Child child, Someone infant, bool nameDue)
    {
        (CharacterId id, _, CharacterCold cold) = infant;
        string? name = child.InfantName;
        if (!Unmark(child, infant, out bool own)) return false;

        CharacterId carrier = cold.CarriedBy;                                                                               // 1
        world.Guard("the letting go of an infant", () =>
        {
            if (Of(carrier) is { } bearer) InfantCarry.LetGo(Engine, bearer.Slot);
        });

        // 2. One that is not the player's comes into no squad of theirs (V109). 3: no limit is asked.
        if (cold.IsPlayer)
        {
            world.Guard("the squad of a joining", () => Settle(child, infant, carrier));

            // Where no other squad has taken it, or an error came in the way, its own becomes one that the player leads: it must not stay where
            // nobody can select it.
            world.Guard("the squad of a joining", () =>
            {
                if (Engine.Squads.Find(cold.SquadId) is { } still && IsInfants(still)) Lead(still, infant);
            });
        }

        world.Guard("the clothes of a joining", () => Dress(child.Lasting, cold));                                          // 4
        world.Guard("the name of a joining", () => Name(child, infant, name));
        world.Guard("what a joining child grows to", () => Complete(child, infant));
        if (nameDue) child.Set(ChildFlags.NameDue, true);

        // 5, 6. With a look that was rolled for it only now its colours are nobody's.
        NewbornLook look = world.Growth.Engine?.LookRecord(id) is { } record ? Childhood.LookOf(record) : new NewbornLook();
        world.Childhood.Join(new Newborn(child, own, own), look, world.Clock.Day);

        child.InfantName = null;
        Forget(child.Lasting);
        world.Touch();

        // Before it wakes: the engine blends the body that lay there into the one that gets up, by the measures that body was made with.
        world.Guard("the lying body of a joining", () =>
        {
            if (!LyingBody.TakeLook(Engine, infant.Id) || _lyingTold) return;

            _lyingTold = true;
            world.Log($"first lying body: {Label(child.Lasting)} lies by its own look's measures");
        });
        world.Guard("the waking of a joining", () => Wake(child, infant));                                                  // 7
        Tell(child, cold);                                                                                                  // 8
        world.Guard("the news of a joining", () => world.Events.RaiseJoined(child));
        return true;
    }

    // ---- the look (V101) ---------------------------------------------------------------------------------------------------------------------

    /// <summary>
    /// Takes the mark of an infant off its look, which is its own since its birth (V230 C 2). One whose record was lost (<see cref="Infant.Lost"/>) gets the look the
    /// engine's generator gives for the template instead, and inherits nothing (V96): its own values cannot be told from those drawn for its age.
    /// Choice: when the mark cannot be taken off it stays an infant, because none may wake with it, and is tried again in the next hour; V230 F leaves it open.
    /// </summary>
    /// <param name="own">The look is the child's own; false: rolled now.</param>
    /// <returns>False: nothing has changed, and the joining waits.</returns>
    private bool Unmark(Child child, Someone infant, out bool own)
    {
        CharacterId id = infant.Id;
        own = !Infant.Lost(child);
        string? why = null;
        if (!own)
        {
            // Choice: by a fixed draw, so that a reload before the joining gives the same look; the design says "rolled anew".
            FcsRecord? rolled = null;
            world.Guard("the new look of a joining", () => rolled = world.Birth.RollLook(infant.Cold, child.TemplateId, child.RaceKey, child.Female, Fixed(child)));
            why = "the game's data has no template for it";
            if (rolled is { } made && Write(id, record => LookWriter.Fill(record, made), out why)) return true;

            world.Log($"joining with the look it has: {Label(child.Lasting)}: {why}");
        }

        if (!world.Infant.HasKey(id) || Write(id, static record => record.Floats.Remove(Bundle.Key), out why)) return true;

        _stuck[child.Lasting] = Hour;
        world.Log($"joining waits: {Label(child.Lasting)}: {why}; tried again in an hour");
        return false;
    }

    private DrawKey Fixed(Child child) => world.Dice.FixedKey(child.Lasting, 0);

    /// <summary>A look that throws while it is built counts as refused.</summary>
    private bool Write(CharacterId id, Action<FcsRecord> edit, out string? refused)
    {
        try
        {
            return world.Infant.Write(id, edit, out refused);
        }
        catch (Exception e)
        {
            refused = $"{e.GetType().Name}: {e.Message.ReplaceLineEndings(" ")}";
            return false;
        }
    }

    /// <summary>
    /// What an infant whose record was made anew has not got yet, from the look it has now (V96): the rule values, a founder's skin state and
    /// the targets, by a key without a pregnancy's number. Whatever is there stays.
    /// </summary>
    private void Complete(Child child, Someone infant)
    {
        if (world.Growth.Engine is not { } engine || engine.Body(infant.Id) is not { } body) return;

        if (child.Rule.Count == 0 && body.Look is { } look)
        {
            foreach ((string name, float value) in look)
            {
                if (!LegacyKeys.IsLegacy(name)) child.Rule[name] = value;
            }
        }

        world.Growth.RollSkin(engine, child, body);
        if (child.Target.Count > 0) return;

        child.RollKind = null;
        world.Growth.PlanTargets(child, new DrawKey(null, child.Lasting, child.RollIndex));
    }

    // ---- the squad ---------------------------------------------------------------------------------------------------------------------------

    /// <summary>
    /// The squad the child stands in from now on. Its mother's, when she is alive and the player's; is that full, a new one that she leads
    /// (answer 113), or, where that cannot be, hers all the same, one over its size (V102, V121). Without her that of whoever of the player's
    /// carries it, else the first led one with a free place; else it stays in its own. The emptied squad of the infant goes.
    /// Choice: the carrier's squad takes it whatever its size, like the mother's; the design asks for a free place only of the first led one.
    /// </summary>
    private void Settle(Child child, Someone infant, CharacterId carrier)
    {
        World engine = Engine;
        Squad? own = engine.Squads.Find(infant.Cold.SquadId);
        long? motherId = world.People.Find(child.Lasting)?.Mother is { } person ? world.People.Resolve(person).Lasting : null;
        Someone? mother = motherId is { } known && Of(engine.LastingIds.Find(Ids.To(known))) is { } her && IsMine(her.Cold) ? her : null;
        bool split = false;
        if (mother is { } she && engine.Squads.Find(she.Cold.SquadId) is { } hers)
        {
            if (world.Eligibility.OwnSquadNeeded(hers) && world.Birth.FamilySquad(she.Cold, hers, engine.Characters.Next[she.Slot].Position) is { } family)
                split = world.Birth.LeadOut(she.Id, infant.Id, hers, family);
            else Enter(infant, hers);
        }
        else if (Of(carrier) is { } bearer && IsMine(bearer.Cold) && engine.Squads.Find(bearer.Cold.SquadId) is { } his) Enter(infant, his);
        else if (WithPlace(infant.Cold) is { } free) Enter(infant, free);

        // The notice of the joining reads it (design/conception.md 3.8).
        if (motherId is { } woman && world.Women.TryGetValue(woman, out Cycle? cycle)) cycle.OwnSquad = split;
        world.Touch();

        if (own is { Members.Count: 0 } && IsInfants(own)) engine.Squads.Remove(own.Id);
    }

    /// <summary>The first of the player's led squads that is not full, in the order of the tabs.</summary>
    private Squad? WithPlace(CharacterCold cold)
    {
        int cap = SquadManagement.SquadSizeCap(Engine, Data.Bodies.MaxSquadSize);
        PlayerFaction faction = Engine.Players.Of(cold.Faction) ?? Engine.Players.Factions[0];
        return SquadManagement.LedSquads(Engine, faction).Find(squad => squad.Members.Count < cap);
    }

    /// <summary>The last member of a squad; the only one of an empty one leads it, which the engine notes by the role in the same tick.</summary>
    private void Enter(Someone infant, Squad squad)
    {
        world.Birth.Put(infant.Id, infant.Cold, squad);
        infant.Cold.Role = (int)(squad.Members.Count == 1 ? SquadRole.Leader : SquadRole.Squad1);
    }

    /// <summary>Whether this is a squad the birth has made for an infant.</summary>
    private bool IsInfants(Squad squad) => squad.Independent && squad.AutonomyOwner == world.Host.ModId;

    /// <summary>
    /// The infant's own squad becomes one that the player leads. The steps are those of the engine's switch (<c>SquadAutonomy.Switch</c>),
    /// which is private and whose command would act a tick later.
    /// </summary>
    private static void Lead(Squad squad, Someone infant)
    {
        if (squad.Ai is { } board) (squad.StayTown, squad.StaySince) = (board.InTown, board.InTownSince);
        (squad.Autonomous, squad.Independent, squad.AutonomyOwner, squad.Ai, squad.SavedAi) = (false, false, null, null, null);
        infant.Cold.Ai = null;
        squad.Leader = infant.Id;
        infant.Cold.Role = (int)SquadRole.Leader;
    }

    // ---- the clothes and the name --------------------------------------------------------------------------------------------------------------

    /// <summary>
    /// The template's starting kit, which was taken off at the birth (V144, n7). Its seed is made from the lasting id, so that a reload before
    /// the joining gives the same clothes.
    /// Choice: with the template's own list of things to carry, as at a spawn; the Greenlanders' newborn has none (infant-join). And a section
    /// that is taken keeps what it has: after a save made without the mod the infant may have been dressed by the player.
    /// </summary>
    private void Dress(long lasting, CharacterCold cold)
    {
        PopulationData data = Data;
        if (cold.Inventory is not { } inventory || cold.Appearance?.Loadout is not { } body || data.Db.Find(cold.RecordId) is not { } template) return;

        ulong seed = KitSeed(lasting);
        Loadout gear = CharacterGenerator.RollGear(data.Db, template, body, world.Birth.FactionOf(cold), Dice.EngineSeed(seed), SquadTemplate.CrossbowLevelsOf(null));
        HashSet<string> taken = [.. inventory.Items.Select(static item => item.Section)];
        foreach (ItemInstance item in data.Items.Build(template, gear, seed, unchecked((ulong)lasting)).Items)
        {
            if (item.Section == "main") inventory.Add(item);
            else if (!taken.Contains(item.Section)) inventory.Items.Add(item);
        }

        CharacterRefresh.Refresh(data, cold, CharacterRefreshKind.Equipment);

        // Choice: a line of its own, because no command shows what a character wears.
        world.Log($"clothes: {Label(lasting)} {(inventory.Items.Count > 0 ? string.Join(", ", inventory.Items.Select(static item => $"{item.Section} \"{item.Name}\"")) : "none")}");
    }

    internal static ulong KitSeed(long lasting) => Rng.StableHash(string.Create(CultureInfo.InvariantCulture, $"{unchecked((ulong)lasting)} kit"));

    /// <summary>The name the birth has drawn, or, where that is lost, the one the engine gives its template: no child walks as Baby (V143 A).
    /// The family tree follows, and with it whoever listens for a new name.</summary>
    private void Name(Child child, Someone infant, string? kept)
    {
        infant.Cold.Name = kept ?? world.Birth.DrawName(child.TemplateId, child.Female, Fixed(child)) ?? Data.Db.Find(child.TemplateId)?.Name ?? infant.Cold.Name;
        world.People.Touch(infant.Id);
    }

    /// <summary>Awake at once, and up when it lay in a bed: the engine has whoever is laid into one sleep there, and one of the player's who has
    /// slept enough lies on until an order comes. Without that task the engine's bed step gets it up in the next tick (<c>BedSystem.GetUp</c>), and
    /// <see cref="Rise"/> stands it beside the bed then. Not at once: the engine sees a tick later that somebody has woken, and has one who is in no bed
    /// by then get up from the ground (<c>CharacterFacts.PlaysGetUp</c>). In a cage it stays.</summary>
    private void Wake(Child child, Someone infant)
    {
        if (infant.Cold.Medical?.WakeUp() != true || infant.Cold.InSomething != HeldState.Bed) return;

        TaskStart.Stand(Engine.Characters, infant.Slot);
        if (infant.Cold.InWhat is { } bed) _rising[child.Lasting] = (bed, Engine.Characters.Next[infant.Slot].Position, Engine.Tick);
    }

    /// <summary>
    /// The tick after: who has woken in a bed stands beside it. One that was told to join by a command has woken earlier in this very step, and waits.
    /// Choice: in memory only. In a save that was written in the one tick between, the child gets up as the engine has everybody get up.
    /// </summary>
    internal void Rise()
    {
        if (_rising.Count == 0) return;

        foreach ((long lasting, (string bed, Vector3 lay, long tick)) in _rising.ToArray())
        {
            if (tick >= Engine.Tick) continue;

            _rising.Remove(lasting);
            world.Guard("the place beside the bed of a joining", () =>
            {
                if (Of(Engine.LastingIds.Find(Ids.To(lasting))) is not { } child || Beside.Stand(Engine, Data, child.Id, bed, lay) is not { } name || _besideTold) return;

                _besideTold = true;
                world.Log($"first out of a bed: {Label(lasting)} stands beside its {name}");
            });
        }
    }

    // ----------------------------------------------------------------------------------------------------------------------------------------------

    private void Tell(Child child, CharacterCold cold)
    {
        string days = (world.Clock.Day - (child.InfantDay ?? world.Clock.Day)).ToString("0.##", CultureInfo.InvariantCulture);
        world.Log($"joined: {Label(child.Lasting)} squad={Engine.Squads.Find(cold.SquadId)?.Name ?? "-"} after {days} days");
        if (_firstTold) return;

        _firstTold = true;
        world.Log($"first joining: {world.NameOf(child.Lasting)}");
    }

    private Someone? Of(CharacterId id) =>
        !id.IsNone && Engine.Characters.TryResolveNext(id, out int slot) && Engine.Characters.Cold(slot) is { } cold ? new Someone(id, slot, cold) : null;

    private static bool Lives(CharacterCold cold) => cold.DiedTick < 0 && cold.Medical?.Dead != true;

    /// <summary>"One of the player's" (4.12 e).</summary>
    private static bool IsMine(CharacterCold cold) => cold.IsPlayer && Lives(cold);

    /// <summary>What steers the next step here and is not in the save.</summary>
    internal void AddTo(ref StateHasher hasher)
    {
        hasher.Add(_due.Count);
        foreach ((long lasting, bool screen) in _due)
        {
            hasher.Add(lasting);
            hasher.Add(screen);
        }

        hasher.Add(_stuck.Count);
        foreach ((long lasting, long hour) in _stuck)
        {
            hasher.Add(lasting);
            hasher.Add(hour);
        }

        hasher.Add(_rising.Count);
        foreach ((long lasting, (_, Vector3 lay, long tick)) in _rising)
        {
            hasher.Add(lasting);
            hasher.Add(tick);
            hasher.Add(lay.X);
            hasher.Add(lay.Z);
        }
    }

    private string Label(long lasting) => $"{world.NameOf(lasting)} #{unchecked((ulong)lasting)}";
}
