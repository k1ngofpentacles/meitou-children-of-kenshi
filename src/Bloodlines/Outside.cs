using System.Globalization;
using Meitou.Data.Gameplay;
using Meitou.Simulation;
using Meitou.Simulation.Factions;
using Meitou.Simulation.Population;

namespace MeitouChildrenOfKenshi;

/// <summary>
/// The pregnancy of a woman who is not the player's any more (design/conception.md 3.13; V200 to V203 of
/// research/decisions-sitting-ap47-item24-2026-12-25.md; answers 208, 209 and 273). It goes on out there: the list <see cref="Away"/> with a
/// beat of its own, the look once a game day whether the game still keeps her, and the way of her child out of the player's faction. The birth
/// itself is <see cref="Birth.Try"/>, which knows her by <see cref="Cycle.Outside"/>: the child is made in a squad of the player's, as at home, and
/// leaves in the next tick by its own dismissal, so for that tick it is the player's. Who is kept from the engine's drop is <see cref="KeepOutside"/>'s.
/// </summary>
public sealed class Outside(CokWorld world)
{
    /// <summary>For how many ticks a child that came out of a save, or back into the loaded world, waits for its mother: ten seconds.
    /// Choice: the number. She stood beside it when the two went, but the game makes one stored squad a tick, and those of a part of the map that the
    /// loading screen did not wait for five seconds after that part is there; the texts say only that both have to be in the loaded world.</summary>
    internal const int MotherTicks = 300;

    /// <summary>A child on its way out.</summary>
    /// <param name="Squad">The squad it was made in, which stays behind empty.</param>
    /// <param name="Again">The tick from which its dismissal is given, or given again.</param>
    /// <param name="Asked">It has been given once.</param>
    /// <param name="Loaded">A load came between, or it was out of the loaded world: its mother can come in some ticks behind it.</param>
    /// <param name="Left">It has been seen out of the player's faction: when it is the player's again, somebody has asked it back.</param>
    private readonly record struct Way(int Squad, long Again, bool Asked, bool Loaded = false, bool Left = false);

    // Both rebuilt at a start: whoever has the saved mark. The ways out steer the next steps and are hashed; the list is in the saved bytes.
    private readonly List<Cycle> _away = [];
    private readonly SortedDictionary<long, Way> _born = [];

    // For the log alone.
    private readonly HashSet<long> _again = [];
    private bool _told;

    private World? _engine;
    private PopulationData? _data;

    /// <summary>Handed in by <c>CokSystem</c> at each call into the mod, as those of <see cref="Birth"/> are.</summary>
    internal void Bind(World engine, PopulationData? data) => (_engine, _data) = (engine, data);

    private World Engine => _engine ?? throw new InvalidOperationException("the engine's world is not there yet");

    /// <summary>The pregnant women who have left the player, in ascending order of lasting id.</summary>
    public IReadOnlyList<Cycle> Away => _away;

    /// <summary>The world became ready, or was started afresh. Behind <see cref="Conception.Ready"/>, which has ended the pregnancies of the dead.</summary>
    internal void Ready()
    {
        _away.Clear();
        _born.Clear();
        _again.Clear();
        _told = false;
        _away.AddRange(world.Women.Values.Where(static woman => woman is { Outside: true, Pregnancy: not null }).OrderBy(static woman => woman.Lasting));
        foreach (Child child in world.Children.Values)
        {
            if (child.Has(ChildFlags.Leaving)) _born[child.Lasting] = new Way(-1, _engine?.Tick ?? 0, Asked: false, Loaded: true);
        }

        Sweep();
    }

    // ---- who is out there (V200, points 1, 2 and 5) ------------------------------------------------------------------------------------------

    /// <summary>
    /// Every pregnant woman who is not on the list of the player's women and not the player's, at a start and on the slow sweep. The usual way is
    /// <see cref="Left"/>.
    /// Choice: so a save of an earlier version, in which such a pregnancy waited until she came back (V125), goes on by this rule from its first load.
    /// </summary>
    internal void Sweep()
    {
        if (_engine is null) return;

        foreach (Cycle woman in world.Women.Values)
        {
            if (woman is { Pregnancy: not null, Outside: false } && woman.Id.IsNone) Left(woman);
        }
    }

    /// <summary>She has come off the list of the player's women. Nothing for one without a pregnancy, a dead one, or one who is the player's still.</summary>
    internal void Left(Cycle woman)
    {
        if (woman.Pregnancy is not { } pregnancy || woman.Outside || world.People.Find(woman.Lasting) is { Dead: true } || world.People.WithPlayer(PersonId.Of(woman.Lasting))) return;

        // A body whose death has not been told yet: that ends it.
        if (_engine is { } engine && Cold(engine.LastingIds.Find(Ids.To(woman.Lasting)), out _) is { } her && IsDead(her)) return;

        woman.Outside = true;

        // No slowdown out there, so nothing to recover from after the birth either. And no warning: Conception.Off has taken it from whoever was on the
        // list, not from one who left right before a save.
        woman.SlowNow = 1;
        woman.NoRoomSince = null;
        if (woman.Waiting == Waiting.Faction) woman.Waiting = Waiting.None;
        int at = 0;
        while (at < _away.Count && _away[at].Lasting < woman.Lasting) at++;
        _away.Insert(at, woman);
        world.Touch();
        world.Log(string.Create(CultureInfo.InvariantCulture, $"pregnant outside: {Label(woman.Lasting)}, due in {pregnancy.DueDay - world.Clock.Day:0.##} days"));
    }

    /// <summary>She is the player's again, or her pregnancy is over: the rules of home hold for her.</summary>
    internal void Over(Cycle woman)
    {
        if (!woman.Outside) return;

        woman.Outside = false;
        _away.Remove(woman);
        world.Touch();
    }

    /// <summary><c>cok-forget</c>: her <see cref="Cycle"/> is thrown away.</summary>
    internal void Forget(long lasting) => _away.RemoveAll(woman => woman.Lasting == lasting);

    /// <summary>
    /// After every load and once a game day, on the daily pass of <see cref="KeepOutside.OnPass"/> (V200, point 4; V210, point 6): a woman the game
    /// keeps no more, neither in the world nor stored, is gone for good, whatever took her. Her pregnancy ends, and a child that was due and could
    /// not be made is not born. The family tree is told in the next step, by the way of every death.
    /// </summary>
    internal void LookForGone()
    {
        // The game's answer is a walk through everything it keeps, so it is asked only when there is somebody to ask for.
        if (_away.Count == 0 || world.NpcEngine?.KeptIds() is not { } kept) return;

        foreach (Cycle woman in _away.ToArray())
        {
            if (kept.Contains(woman.Lasting)) continue;

            world.Guard("the end of a pregnancy", () => world.Conception.EndPregnancy(woman, PregnancyEnd.MotherGone));
            world.QueueDeath(woman.Lasting);
        }
    }

    // ---- the step ------------------------------------------------------------------------------------------------------------------------------

    /// <summary>Behind the step of the player's women: their beat for those out there, and in every tick the children that are on their way.</summary>
    internal void Step()
    {
        if (_engine is not { } engine) return;

        foreach (long child in _born.Count > 0 ? _born.Keys.ToArray() : []) TryGo(engine, child);

        if (_away.Count > 0 && engine.Beat(Conception.BeatTicks, Conception.BeatPhase)) Beat(engine);
    }

    private void Beat(World engine)
    {
        double now = world.Clock.Day;

        // A pregnancy that ends takes her from the list.
        for (int i = 0; i < _away.Count;)
        {
            Cycle woman = _away[i];
            try
            {
                Turn(engine, woman, now);
            }
            catch (Exception e)
            {
                world.Failed("the pregnancy of a woman outside", e);
            }

            if (i < _away.Count && ReferenceEquals(_away[i], woman)) i++;
        }
    }

    /// <summary>
    /// One woman's turn, while she is in the loaded world: the miscarriage, then the birth. While her zone is unloaded she stands still, and
    /// nothing can be made there. Nobody asks for room for her child, and nobody is warned.
    /// </summary>
    private void Turn(World engine, Cycle woman, double now)
    {
        CharacterId id = engine.LastingIds.Find(Ids.To(woman.Lasting));
        if (Here(id, out int slot) is not { IsPlayer: false, Race: { } race } her || world.Races.ChildrenOf(race.StringId) is null || CokSystem.RecordOf(her) is null) return;

        if (!_told)
        {
            _told = true;
            world.Log($"first pregnancy step outside: {her.Name}");
        }

        if (world.Conception.Miscarries(her)) world.Conception.EndPregnancy(woman, PregnancyEnd.Miscarriage);
        else if (now >= woman.Pregnancy!.DueDay) world.Birth.Try(woman, slot, her, now);
    }

    // ---- the child's way out (V201, points 2, 6 and 7) -------------------------------------------------------------------------------------------

    /// <summary>
    /// A child was born out there, in a squad of the player's made for it alone: it leaves by its own dismissal, the game's own, which is given in
    /// this step and carried out before the next. Its mother's never brings it along, because it is not on her arm yet.
    /// </summary>
    internal void SendOut(long lasting, int squad)
    {
        // Choice: one whose beginning failed stays the player's until the next beat, because the net that begins it once more looks at the player's
        // alone (Childhood.Track); no text names the case. The flag it gets as soon as that net has given it a record, in the next step.
        bool begun = world.Children.ContainsKey(lasting);
        _born[lasting] = new Way(squad, Engine.Tick + (begun ? 0 : Conception.BeatTicks), Asked: false);
        if (begun) TryGo(Engine, lasting);
    }

    private void TryGo(World engine, long lasting)
    {
        try
        {
            Go(lasting);
        }
        catch (Exception e)
        {
            world.Failed("a child born outside", e);

            // While it is the player's it keeps its flag and is tried again at the next beat, or it would stay the player's for good, in a squad nobody
            // can select. Once it has left it is not tried again: it is where it is, and one broken record must not fail in every tick.
            if (Cold(engine.LastingIds.Find(Ids.To(lasting)), out _) is { IsPlayer: true }) _born[lasting] = _born[lasting] with { Again = engine.Tick + Conception.BeatTicks };
            else Done(lasting);
        }
    }

    private void Go(long lasting)
    {
        World engine = Engine;
        Way way = _born[lasting];
        CharacterId id = engine.LastingIds.Find(Ids.To(lasting));
        CharacterCold? there = Cold(id, out _);
        if (there is null && world.Children.ContainsKey(lasting))
        {
            // It has left and is out of the loaded world, as everybody out there is right after a load: what is still to come waits until it is back,
            // however long. For one that is gone for good the daily looks end the wait: they tell of it as dead, and with that its record goes.
            _born[lasting] = way with { Again = engine.Tick, Loaded = true };
            return;
        }

        if (there is not { } cold || IsDead(cold) || (cold.IsPlayer && way.Left))
        {
            Done(lasting);
            return;
        }

        if (cold.IsPlayer)
        {
            Mark(lasting);
            if (engine.Tick >= way.Again) Dismiss(lasting, id, cold, way.Asked);
            return;
        }

        if (!way.Left) _born[lasting] = way = way with { Left = true };

        // The squad it was made in, which the game leaves standing.
        if (engine.Squads.Find(way.Squad) is { Members.Count: 0 } empty && empty.AutonomyOwner == world.Host.ModId) engine.Squads.Remove(empty.Id);

        // One that walks is a former child when its leaving has been told, a step later, or when it is loaded, if a load came between (npc.md 4.5, line 3).
        Child? child = world.Children.GetValueOrDefault(lasting);
        bool walks = child is { Phase: not Phase.Infant };
        if (walks && child!.Npc is null && engine.Tick < way.Again + Conception.BeatTicks) return;

        if (walks) CatchUp(id, child!);
        if (way.Loaded && engine.Tick < way.Again + MotherTicks && MotherToCome(lasting)) return;

        world.Guard("a child born outside with its mother", () => ToMother(lasting, id, cold, walks));
        Done(lasting);
    }

    /// <summary>The saved flag, from its birth on, so that a save made while it is still the player's does not lose the order by which it leaves (V223).</summary>
    private void Mark(long lasting)
    {
        if (world.Children.GetValueOrDefault(lasting) is not { } child || child.Has(ChildFlags.Leaving)) return;

        child.Set(ChildFlags.Leaving, true);
        world.Touch();
    }

    /// <summary>Its own dismissal; when the game has refused it, once more at the next beat (V201, point 2).</summary>
    private void Dismiss(long lasting, CharacterId id, CharacterCold cold, bool asked)
    {
        World engine = Engine;

        // Choice: not given while the player has nobody else, because the game refuses it then, with a message on the screen each time.
        bool last = !world.Carry.OthersStay(id, cold.Faction, out bool infants) && !infants;
        _born[lasting] = _born[lasting] with { Squad = cold.SquadId, Again = engine.Tick + Conception.BeatTicks, Asked = asked || !last };
        if ((asked || last) && _again.Add(lasting))
            world.Log($"child born outside not gone yet: {Label(lasting)}, {(last ? "the player has nobody else" : "its dismissal was refused")}; tried again at each beat");
        if (!last) engine.Defer(new DismissCommand(id) { Tick = engine.Tick + 1 });
    }

    /// <summary>
    /// A child whose Early Childhood was over before it could be made is released now, and its growth began on the day that was; its next turn as a
    /// child of the world brings it to its age, through its maturity too (V201, point 6).
    /// Choice: "as old as the clock says" (V201, point 1) goes before design/npc.md 4.7, by which a child that was away when its hold ended grows from the
    /// day it is loaded: this one was away for its mother's sake alone.
    /// </summary>
    private void CatchUp(CharacterId id, Child child)
    {
        double now = world.Clock.Day;
        if (child is not { Phase: Phase.Held, HoldBornDay: { } began }) return;

        double over = now - began - child.HoldDaysInForce;
        if (!(over > 0)) return;

        world.Hold.Step(child, now);
        if (child.Phase == Phase.Held) return;

        // The model enters growth at the share it was released with, as at any release, and not at the one it has by now.
        if (world.Growth.Progress(child) is double t) ModelAge.Growing(child.Model, ModelAge.R(world.Hold.Length(child), world.Growth.EffectiveDays(child)), t);
        (child.ReleaseDay, child.GrowthBornDay) = (child.ReleaseDay - over, child.GrowthBornDay - over);
        world.Touch();
        world.NpcChildren.CaughtUp(id, child);
    }

    /// <summary>
    /// Where its mother is of another faction it goes over to hers, and one that walks into her squad when both are in the loaded world; an infant
    /// has a squad of its own beside hers, as one that left on her arm has.
    /// Choice: into the squad of a mother of another faction only where that squad has no lines of its own to say, an infant too; else into a
    /// squad of its own in her faction. V201, point 2 has it go "into her squad" and point 7 makes that exception for a child that walks: there
    /// the child would lose the line by which it is asked back (V202, point 2; answer 273), and an infant walks one day where it lay.
    /// </summary>
    private void ToMother(long lasting, CharacterId id, CharacterCold cold, bool walks)
    {
        World engine = Engine;
        if (MotherOf(lasting) is not long hers || engine.SystemOf<PopulationSystem>() is not { } population) return;
        if (Here(engine.LastingIds.Find(Ids.To(hers)), out _) is not { IsPlayer: false } her || Here(id, out _) is null || engine.Squads.Find(her.SquadId) is not { } squad) return;

        bool open = !HasLines(squad);
        if (cold.Faction != her.Faction) HandOverStep.Follow(engine, population, id, her.Faction, open ? squad.Id : -1);
        if (walks && open && cold.Faction == her.Faction && cold.SquadId != squad.Id) HandOverStep.IntoSquad(engine, population, id, cold, squad);
        world.Log($"left at its birth: {Label(lasting)} {(cold.SquadId == squad.Id ? "in the squad of" : "beside")} {her.Name}, squad {cold.SquadId}, faction {_data?.FactionRecord(cold.Faction).Id ?? "-"}");
    }

    private long? MotherOf(long lasting) => world.People.Find(lasting)?.Mother is { } person ? world.People.Resolve(person).Lasting : null;

    /// <summary>Whether its mother lives and is not in the loaded world.</summary>
    private bool MotherToCome(long lasting) =>
        MotherOf(lasting) is long hers && world.People.Find(hers) is not { Dead: true } && Engine.LastingIds.Find(Ids.To(hers)).IsNone;

    /// <summary>Whether a squad's template gives its members lines, which stand before their own (<c>DialogueDatabase.SetFor</c>).</summary>
    private bool HasLines(Squad squad) =>
        _data?.Db.Find(squad.TemplateId) is { } template && (template.GetReferences("dialog squad").Count > 0 || template.GetReferences("dialog leader").Count > 0);

    private void Done(long lasting)
    {
        _born.Remove(lasting);
        _again.Remove(lasting);
        if (world.Children.GetValueOrDefault(lasting) is not { } child || !child.Has(ChildFlags.Leaving)) return;

        child.Set(ChildFlags.Leaving, false);
        world.Touch();
    }

    // ------------------------------------------------------------------------------------------------------------------------------------------

    /// <summary>Somebody who lives in the loaded world: in the table and not frozen there, because before the first load whoever is left behind stays
    /// in it (E2 of the decisions).</summary>
    private CharacterCold? Here(CharacterId id, out int slot) =>
        Cold(id, out slot) is { } cold && !IsDead(cold) && Engine.Characters.Next[slot].Alive && !Engine.Characters.Previous[slot].Dormant ? cold : null;

    private CharacterCold? Cold(CharacterId id, out int slot)
    {
        slot = -1;
        return !id.IsNone && Engine.Characters.TryResolveNext(id, out slot) ? Engine.Characters.Cold(slot) : null;
    }

    private static bool IsDead(CharacterCold cold) => cold.DiedTick >= 0 || cold.Medical?.Dead == true;

    private string Label(long lasting) => $"{world.NameOf(lasting)} #{unchecked((ulong)lasting)}";

    /// <summary>What steers the next step and is not in the save.</summary>
    internal void AddTo(ref StateHasher hasher)
    {
        hasher.Add(_born.Count);
        foreach ((long lasting, Way way) in _born)
        {
            hasher.Add(lasting);
            hasher.Add(way.Squad);
            hasher.Add(way.Again);
            hasher.Add(way.Asked);
            hasher.Add(way.Loaded);
            hasher.Add(way.Left);
        }
    }
}
