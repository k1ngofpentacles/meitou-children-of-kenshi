using System.Globalization;
using System.Numerics;
using Meitou.Data;
using Meitou.Data.Characters;
using Meitou.Data.Fcs;
using Meitou.Data.Gameplay.Ai;
using Meitou.Simulation;
using Meitou.Simulation.Bodies;
using Meitou.Simulation.Carrying;
using Meitou.Simulation.Dialogue;
using Meitou.Simulation.Factions;
using Meitou.Simulation.Locks;
using Meitou.Simulation.Movement;
using Meitou.Simulation.Player;
using Meitou.Simulation.Population;

namespace MeitouChildrenOfKenshi;

internal enum ArrivalResult { Made, NoGround, Refused }

/// <summary>What <see cref="Birth.Spawn"/> brought.</summary>
/// <param name="Id">The new character; it exists only in <c>Next</c> until the tick ends. None when there is none.</param>
/// <param name="At">Where the engine was asked to make it.</param>
/// <param name="Floor">Where it is to stand or lie: on the storey of the one it was made beside. Null when that has no floor there.</param>
/// <param name="Yaw">The way that one faces.</param>
/// <param name="Squad">The squad it was made in, or was to be made in.</param>
/// <param name="Infant">It is to be carried; false: it stands in the squad looking 3 at once.</param>
/// <param name="Full">Its mother's squad, when that is full and <paramref name="Squad"/> is the new one that she is to lead: <see cref="Birth.LeadOut"/>
/// has to follow. Null otherwise.</param>
internal readonly record struct Arrival(ArrivalResult Result, CharacterId Id, Vector2 At, Vector3? Floor, float Yaw, int Squad, bool Infant, Squad? Full = null);

/// <summary>
/// The birth (design/conception.md 3.8): the place, the spawn, what is kept of the mother and of the lineage, the child's look made
/// again from the pregnancy's number, and the mother's taking up of an infant; and the squad of her own that she gets when hers is full
/// (<see cref="LeadOut"/>), which the joining of an infant uses too. Called in a serial step, for a woman who is due. The pregnancy is
/// closed right after the spawn, before anything else that can fail, so that no error brings a second child; from there on each numbered
/// step has its own guard.
/// And what comes in its place when it cannot be: the warning that the faction has no room, from
/// three days before, and the stillbirth (answers 168, 196, 197 and 200; V79). A fault, of the game's data or of the engine, loses no child: the birth waits.
/// </summary>
public sealed class Birth(CokWorld world)
{
    /// <summary>From how many days before her due day a woman is warned of a full faction.</summary>
    internal const double WarnDays = 3;

    /// <summary>How many days the warning has to have stood before a child is lost for want of room.</summary>
    private const double Notice = 1;

    /// <summary>How far, in units, her own storey is searched for a free spot: the reach the engine has for the spot beside a bed
    /// (<c>FixtureRegistry.BedFloorReach</c>, private).</summary>
    private const float FloorReach = 40;

    /// <summary>How many points each ring of the search for ground has.</summary>
    private const int RingPoints = 16;

    /// <summary>What an infant is called until it joins (answer 241), a text of the mod's catalogue.</summary>
    internal const string Baby = "Baby";

    /// <summary>The name of the squad that a mother leads out of a full one.
    /// Choice: a text of the mod's catalogue, translated once like <see cref="Baby"/>, because the player reads it on the squad's tab. The
    /// design has the English words and does not say.</summary>
    internal const string Family = "{1}'s family";

    /// <summary>The distances of the search for ground, in units (answer 197).</summary>
    private static readonly float[] Rings = [4, 8, 16, 32, 64];

    private World? _engine;
    private PopulationData? _data;
    private bool _told, _refuseNext, _noGroundNext;

    /// <summary>Handed in by <c>CokSystem</c> at each call into the mod, as those of <see cref="Eligibility"/> are.</summary>
    internal void Bind(World engine, PopulationData? data) => (_engine, _data) = (engine, data);

    private World Engine => _engine ?? throw new InvalidOperationException("the engine's world is not there yet");

    private PopulationData Data => _data ?? throw new InvalidOperationException("the game's data is not there");

    /// <summary><c>cok-throw birth-spawn</c>: the next spawn of a newborn is refused, without an error.</summary>
    internal void RefuseNext() => _refuseNext = true;

    /// <summary><c>cok-throw birth-ground</c>: the next search for the place of a birth finds none.</summary>
    internal void NoGroundNext() => _noGroundNext = true;

    /// <summary>A test's refusal that waits changes what the next birth does, and is not in the save.</summary>
    internal void AddTo(ref StateHasher hasher)
    {
        hasher.Add(_refuseNext);
        hasher.Add(_noGroundNext);
    }

    // ---- the warning and the loss ------------------------------------------------------------------------------------------------------

    /// <summary>
    /// Whether the faction has room for the child she is soon to bear, asked at every beat of her last days and while she is overdue. She is
    /// warned once for each time it fills up; <see cref="Cycle.NoRoomSince"/> is the mark, which is saved, so a load does not warn again.
    /// </summary>
    internal void Watch(Cycle woman, CharacterCold her, double now)
    {
        // Without a child template no child is lost, so there is nothing to warn of.
        if (!world.Eligibility.HasChildTemplate(her)) return;

        if (world.Eligibility.Room(her))
        {
            if (woman.NoRoomSince is null) return;

            woman.NoRoomSince = null;
            if (woman.Waiting == Waiting.Faction) woman.Waiting = Waiting.None;
            world.Touch();
            return;
        }

        if (woman.NoRoomSince is not null) return;

        (woman.NoRoomSince, woman.Waiting) = (now, Waiting.Faction);
        world.Touch();
        world.Log($"birth held up: {her.Name} faction");
        world.Events.RaiseBirthHeldUp(woman.Lasting, Waiting.Faction);
    }

    /// <summary>
    /// The child is lost, because the faction has no room or there is no ground. Nothing is made. She bleeds as at a birth and has to wait
    /// as long before she can conceive again, but no child is counted (answer 200).
    /// Choice: the log line is the closing's, so it stands before her blood is taken; design/conception.md 3.8 names it once more after it.
    /// </summary>
    private void Stillbirth(Cycle woman, CharacterCold her, Waiting cause, double now)
    {
        // Before the closing, whose log line names it; the news has no argument for it, so whoever hears of it reads it here (V110).
        woman.StillbornFor = cause;
        Pregnancy? pregnancy = world.Conception.Close(woman, PregnancyEnd.Stillbirth);
        woman.CooldownEnd = now + world.Settings.HoldDays;
        world.Guard("the mother at a stillbirth", () => Cost(her));
        world.Guard("the news of a stillbirth", () => world.Events.RaisePregnancyEnded(woman.Lasting, pregnancy?.Father, PregnancyEnd.Stillbirth));
    }

    // ---- the birth of a pregnancy ------------------------------------------------------------------------------------------------------

    /// <summary>
    /// One try for a woman who is due, right after <see cref="Watch"/>; at the next beat she is asked again as long as she is pregnant. It
    /// does not matter where she is and how she is: she may be asleep, carried, out cold, a slave or fighting. The numbers are those of the
    /// design's steps.
    /// For a woman who has left the player too, at every beat on which she is in the loaded world (design/conception.md 3.13): then no room is
    /// asked, it costs her nothing, the day of the birth is her due day whenever the child is made, and the child leaves in the next tick.
    /// Choice: without ground, or when the engine refuses, that birth is tried again at the next beat, with one line in the log; nothing is lost and
    /// nobody is told. 3.13 says only that ground is asked; V200, point 5 has her pregnant still "on a day on which the birth out there failed for want of ground".
    /// </summary>
    internal void Try(Cycle woman, int slot, CharacterCold her, double now)
    {
        if (woman.Pregnancy is not { } pregnancy || her.Race is not { } hers || world.Races.ChildrenOf(hers.StringId) is not { } race) return;

        if (race.TemplateId is not { } template || !world.Eligibility.HasChildTemplate(her))                                 // 1
        {
            // Choice: the words; the design has the line without them. cok-cycle names the reason too.
            if (!woman.BirthWarned) world.Log($"birth not possible: {her.Name}, the game's data has no child template {race.TemplateId ?? "for her race"}");
            woman.BirthWarned = true;
            return;
        }

        bool outside = woman.Outside;
        double day = outside ? pregnancy.DueDay : now;

        // 2: room, as Watch has just found it. A birth that finds the faction full waits until she has been warned for a day, and is lost then.
        if (!outside && woman.NoRoomSince is { } since)
        {
            if (now - since >= Notice) Stillbirth(woman, her, Waiting.Faction, now);
            return;
        }

        if (pregnancy.ChildSeed is not { } seed)
        {
            // It cannot happen: the first step that handles an imported pregnancy draws the number. By that step's own key.
            pregnancy.ChildSeed = seed = world.Dice.Bits(woman.Lasting, DrawKind.ChildSeed, (long)Math.Floor(world.Clock.Hour));
            world.Touch();
            world.Log($"child's number drawn at the birth: {her.Name}");
        }

        var facts = new BirthFacts(CharacterId.None, 0, seed, woman.Lasting, pregnancy.ConceptionDay, null, null, race.ChildRaceId, template, false, day, null);
        bool girl = world.Dice.Next(facts.Key, DrawKind.Sex) < GirlChance(Data.Db.Find(template)!);                          // 4

        // The switch is read here, in the try that brings the child, and by nothing else (V137).
        bool carried = world.Settings.CarriedInfant;
        if (outside && carried && Carriable(race))
        {
            // Its days in arms can be over before it could be made: then it walks, in an Early Childhood that began on their last day (V201, point 6).
            double end = day + world.Childhood.InfantDays(new Child(0) { RaceKey = race.ChildRaceId, TemplateId = template, Female = girl });
            if (now >= end) (carried, facts) = (false, facts with { HoldDay = end });
        }

        Arrival child = Spawn(slot, race, girl, carried, hers: true, alone: outside);                                                    // 3, 5, 6
        if (child.Result == ArrivalResult.NoGround && !outside)
        {
            Stillbirth(woman, her, Waiting.Place, now);
            return;
        }

        if (child.Result != ArrivalResult.Made)
        {
            if (!woman.BirthWarned)
                world.Log(child.Result == ArrivalResult.NoGround
                    ? string.Create(CultureInfo.InvariantCulture, $"birth outside waits: {her.Name}, there is no ground to stand on within {Rings[^1]:0} units")
                    : string.Create(CultureInfo.InvariantCulture, $"birth refused: {her.Name}, template {template}, squad {child.Squad}, at {child.At.X:0.##} {child.At.Y:0.##}"));
            woman.BirthWarned = true;
            if (!outside) HoldUp(woman);
            return;
        }

        if (!_told)
        {
            _told = true;
            world.Log($"first birth: {her.Name}");
        }

        // 7: neither parent is read live (answer 127). She is only for an imported pregnancy of a mother who had no look when she was
        // to be read, and before the pregnancy is closed, while her own shape is still on record.
        ParentValues? mother = pregnancy.MotherValues;
        if (mother is null) world.Guard("the mother's values at a birth", () => mother = ParentValues.Read(world, her));

        // 8. The closing raises the revision for all three.
        world.Conception.Close(woman, PregnancyEnd.Birth);
        woman.CooldownEnd = day + world.Settings.HoldDays;
        woman.ChildCount++;

        // 8b. Only for a newborn that joins at its birth: an infant is in no squad of hers before its joining, which does the same then.
        CharacterId herId = Engine.Characters.IdOf(slot);
        if (!child.Infant && !outside) woman.OwnSquad = child.Full is { } full && Engine.Squads.Find(child.Squad) is { } family && LeadOut(herId, child.Id, full, family);

        if (!outside) world.Guard("the mother at a birth", () => Cost(her));                                                 // 9
        facts = Welcome(child, herId, pregnancy.Father, PersonId.Of(woman.Lasting), facts with { Mother = mother, Father = pregnancy.FatherValues, Female = girl });   // 10 to 15b

        // 16. A child that walks from its birth is to get the free screen for its hair and name (V143 B); an infant gets the mark when it joins.
        // Without a Child its beginning has failed, and the net takes it in the next step.
        // One born outside gets it too (answer 284): the screen opens once it is asked back. In the tick or two before it leaves it cannot, because
        // the screen asks for a squad that the player leads (V201, point 2).
        Child? walks = child.Infant ? null : world.Children.GetValueOrDefault(facts.ChildLasting);
        if (walks is not null)
        {
            walks.Set(ChildFlags.NameDue, true);
            world.Touch();
        }

        world.Guard("the line of a birth", () => world.Log(Line(child, facts, her.Name, FatherOf(pregnancy))
            + (outside ? string.Create(CultureInfo.InvariantCulture, $", outside, {now - day:0.##} days after her day{(facts.HoldDay is null ? "" : ", too old to be carried")}") : "")));
        world.Guard("the news of a birth", () => world.Events.RaisePregnancyEnded(woman.Lasting, pregnancy.Father, PregnancyEnd.Birth, outside));
        world.Guard("the news of a birth", () => world.Events.RaiseBorn(facts.ChildLasting, woman.Lasting, pregnancy.Father, outside));
        if (outside && facts.ChildLasting != 0) world.Outside.SendOut(facts.ChildLasting, child.Squad);
        if (walks is not null && !outside) world.Guard("the news of a birth", () => world.Events.RaiseJoined(walks));
    }

    /// <summary>The chance of a girl, 0 to 1, by the template (<c>CharacterGenerator.ChooseGender</c>).</summary>
    private static double GirlChance(GameRecord template) => template.GetInt("female chance", 50) / 100.0;

    /// <summary>The engine refused the spawn although there is ground: a fault, and no stillbirth. She stays pregnant and is told once.</summary>
    private void HoldUp(Cycle woman)
    {
        if (woman is { Waiting: Waiting.Place, NoticedWaiting: true }) return;

        bool news = !woman.NoticedWaiting;
        (woman.Waiting, woman.NoticedWaiting) = (Waiting.Place, true);
        world.Touch();
        if (news) world.Events.RaiseBirthHeldUp(woman.Lasting, Waiting.Place);
    }

    /// <summary>9, after a stillbirth too: her blood, which is only ever lowered, and her knock-out.</summary>
    private void Cost(CharacterCold her)
    {
        SettingsSnapshot settings = world.Settings;
        if (!settings.BirthEffects || her is not { Medical: { } medical, Race: { } race }) return;

        float capacity = MedicalState.BloodCapacity(race, her.Stats?.Strength ?? 50, medical.HasStatsObject, medical.ScaleK, medical.ScaleZ);
        float target = capacity * (float)settings.BirthBlood;
        if (settings.BirthBlood is > 0 and < 1 && medical.Blood > target) medical.Blood = target;
        if (settings.MotherKnockoutSeconds > 0) medical.KnockOut((float)settings.MotherKnockoutSeconds);
    }

    /// <summary>His name as it is now, else the one frozen at the conception.</summary>
    private string FatherOf(Pregnancy pregnancy) =>
        pregnancy.Father is { } id && world.People.Find(id) is { } person ? world.People.NameOf(person) : pregnancy.FatherValues.Name;

    private string Line(Arrival child, BirthFacts facts, string mother, string father)
    {
        bool there = Engine.Characters.TryResolveNext(facts.Child, out int slot);
        Vector3 at = there ? Engine.Characters.Next[slot].Position : default;
        int squad = there ? Engine.Characters.Cold(slot)?.SquadId ?? child.Squad : child.Squad;   // where it stands now: a failed split puts it into the old one
        return string.Create(CultureInfo.InvariantCulture, $"born: {world.NameOf(facts.ChildLasting)} #{unchecked((ulong)facts.ChildLasting)} {(facts.Female ? "girl" : "boy")} ")
            + string.Create(CultureInfo.InvariantCulture, $"race {facts.ChildRaceId} from {facts.TemplateId} to {mother} and {father}, squad {squad}, ")
            + string.Create(CultureInfo.InvariantCulture, $"at {at.X:0.##} {at.Y:0.##} {at.Z:0.##}, floor {(child.Floor is null ? "no" : "yes")}");
    }

    // ---- a birth without a pregnancy (cok-newborn, cok-infant; design/conception.md 3.8, design/childhood.md 6.1) ---------------------------

    /// <summary>
    /// Makes a child that stands in the squad looking 3 at once, or an infant, as the caller asks and whatever the setting for carried babies
    /// says. Neither a count, a wait after a birth, blood nor the news of a birth comes of it, and where it cannot be, nothing is lost and
    /// nobody is changed. Both parents are read here, once: there is no conception at which they could have been.
    /// </summary>
    /// <param name="beside">Beside whom it is made: its mother, where one is given.</param>
    /// <param name="father">None: not known. So for <paramref name="mother"/>. Whether the two may have a child the caller has asked.</param>
    /// <param name="girl">Null: drawn, by the chance of the child template.</param>
    /// <param name="number">The command's number (<see cref="DiceHost.NextCommandNumber"/>).</param>
    /// <param name="carried">An infant, which its mother takes up when she can. Of a race whose bodies the game cannot carry there is none:
    /// its child stands in the squad at once all the same.</param>
    /// <returns>Why there is no child; null when it is there.</returns>
    internal string? WithoutPregnancy(CharacterId beside, RaceEntry race, CharacterId father, CharacterId mother, bool? girl, int number, bool carried = false)
    {
        World engine = Engine;

        // Choice: neither beside a dead mother, for whom no birth comes (design/conception.md 3.7), nor while the character screen of a new
        // game is open, where she may still be made another. The design names no such test for the command.
        if (world.Growth.Engine?.Body(beside) is not { Dead: false, Player: true, InCreation: false } || Cold(beside) is not { } near)
            return "a child is made beside a living character of yours only";
        if (race.TemplateId is not { } template || Data.Db.Find(template) is not { Type: FcsRecordType.Character } record)
            return $"the game's data has no child template {race.TemplateId ?? "for this race"}";
        if (!world.Eligibility.Room(near)) return "the faction is full";

        // The key of its draws is its own id, which it does not have before the spawn: its number and its sex are drawn by the id of
        // the one it stands beside (design/state.md 7.2).
        long lasting = Ids.Of(engine.LastingIds.GetOrGive(beside)), hour = (long)Math.Floor(world.Clock.Hour);
        ulong seed = world.Dice.Bits(lasting, DrawKind.ChildSeed, hour, number);
        bool female = girl ?? world.Dice.DrawChild(seed, lasting, DrawKind.Sex, hour) < GirlChance(record);

        // Before the spawn, so that no error in it leaves a child behind that nobody reported.
        ParentValues? Read(CharacterId parent)
        {
            if (Cold(parent) is not { } cold) return null;

            engine.LastingIds.GetOrGive(parent);   // the values name a parent by it
            return ParentValues.Read(world, cold);
        }

        ParentValues? his = Read(father), hers = Read(mother);
        Arrival child = Spawn(beside.Slot, race, female, carried, hers: hers is not null);
        if (child.Result == ArrivalResult.NoGround) return "there is no ground to stand on within 64 units";
        if (child.Result == ArrivalResult.Refused) return "the game refused to make the child";

        world.Guard("the parents of a newborn", () =>
        {
            if (his is not null) world.People.Touch(father);
            if (hers is not null) world.People.Touch(mother);
        });
        double now = world.Clock.Day;
        var facts = new BirthFacts(CharacterId.None, 0, seed, 0, now, hers, his, race.ChildRaceId, template, female, now, null);
        if (hers?.Who?.Lasting is long her)
        {
            // Who tells of the joining reads it there.
            if (!world.Women.TryGetValue(her, out Cycle? woman)) world.Women[her] = woman = new Cycle(her);
            if (!child.Infant) woman.OwnSquad = child.Full is { } full && engine.Squads.Find(child.Squad) is { } family && LeadOut(mother, child.Id, full, family);   // 8b
            world.Touch();
        }

        facts = Welcome(child, mother, his?.Who, hers?.Who, facts);

        // Choice: "unknown" for a parent who is not given, the word of the line "inherit:"; the design has the line for a birth with two parents.
        world.Guard("the line of a birth", () => world.Log(Line(child, facts, hers?.Name ?? "unknown", his?.Name ?? "unknown")));

        // Choice: told for a child without a mother too, because it has joined a squad all the same; the design says it of one with a mother.
        // An infant has joined none: its joining is told on its day.
        // The mark for the free screen (NameDue) is set by a birth alone.
        if (!child.Infant && world.Children.TryGetValue(facts.ChildLasting, out Child? joined)) world.Guard("the news of a joining", () => world.Events.RaiseJoined(joined));
        return null;
    }

    // ---- the place and the spawn (steps 3, 5 and 6) --------------------------------------------------------------------------------------

    /// <summary>
    /// Makes the child beside the character in <paramref name="slot"/>: an infant alone in a squad of its own, which the player does not
    /// lead, a newborn that joins at once in that character's squad, or, when that one is its mother and her squad is full, in a new one
    /// that <see cref="LeadOut"/> makes hers. The faction's limit is not tested here: the caller has asked for room.
    /// </summary>
    /// <param name="carried">Whether an infant is wanted. A child of a race whose bodies the game cannot carry joins at once all the same.</param>
    /// <param name="hers">Whether that character is the child's mother. A full squad of anybody else takes the child, one over its size.</param>
    /// <param name="alone">In a squad of its own as an infant is, also one that walks: beside a mother who is not the player's.</param>
    internal Arrival Spawn(int slot, RaceEntry race, bool female, bool carried, bool hers, bool alone = false)
    {
        World engine = Engine;
        CharacterCold beside = engine.Characters.Cold(slot)!;
        Vector3 from = engine.Characters.Next[slot].Position;
        float yaw = engine.Characters.Next[slot].Yaw;
        bool infant = carried && Carriable(race);
        bool none = _noGroundNext;
        _noGroundNext = false;
        if (none || Ground(engine.Walkability, from, out Vector3? floor) is not { } at) return new Arrival(ArrivalResult.NoGround, CharacterId.None, default, null, yaw, -1, infant);

        int squad = beside.SquadId;
        Squad? own = null, full = null;
        if (infant || alone)
        {
            own = InfantSquad(beside.Faction, from);
            squad = own.Id;
        }
        else if (hers && engine.Squads.Find(squad) is { } mothers && world.Eligibility.OwnSquadNeeded(mothers) && FamilySquad(beside, mothers, from) is { } family)
            (own, full, squad) = (family, mothers, family.Id);

        CharacterId id = CharacterId.None;
        bool refuse = _refuseNext;
        _refuseNext = false;
        try
        {
            if (!refuse && race.TemplateId is { } template && engine.SystemOf<PopulationSystem>() is { } population)
                id = population.SpawnIntoPlayerSquad(engine, squad, template, at, new SpawnOptions(0.5f, IgnoreCaps: true) { Female = female });
        }
        catch (Exception e)
        {
            world.Failed("the spawn of a newborn", e);
        }

        if (id.IsNone && own is not null) engine.Squads.Remove(own.Id);
        return new Arrival(id.IsNone ? ArrivalResult.Refused : ArrivalResult.Made, id, at, floor, yaw, squad, infant, full);
    }

    /// <summary>Whether the game can carry the bodies of this race's children; one of another race has no days in arms.</summary>
    private bool Carriable(RaceEntry race) => Data.Db.Find(race.ChildRaceId)?.GetBool("carriable") == true;

    /// <summary>
    /// A squad for an infant alone, which the player does not lead, with nobody in it yet (step 5). An infant that comes back with its parent gets
    /// one too (design/childhood.md 4.12 i).
    /// </summary>
    internal Squad InfantSquad(int faction, Vector3 at)
    {
        PlayerFaction whose = Engine.Players.Of(faction) ?? Engine.Players.Factions[0];
        Squad own = SquadManagement.NewSquad(Engine, whose, Data.Db, at, NameOf(whose));

        // Set here and not by the engine's commands, which act a tick later. Independent holds only with Autonomous; with the owner's
        // name a load without this mod gives the squad back to the player. It is counted: an infant takes a place in the faction (answer 196).
        (own.Autonomous, own.Independent, own.AutonomyOwner) = (true, true, world.Host.ModId);
        return own;
    }

    /// <summary>The engine's name for a player's faction (<c>SquadManagement.FactionName</c>, internal).</summary>
    private string NameOf(PlayerFaction faction) =>
        faction.Index < Data.Factions.Count && Data.FactionRecord(faction.Index).Name is { Length: > 0 } name ? name : "Nameless";

    /// <summary>
    /// Where the engine is asked to make the child; null when there is no walkable point within 64 units. The spawn takes a point of the
    /// map alone and stands the child on the ground there, so <paramref name="floor"/> says where on her own storey it belongs.
    /// </summary>
    internal static Vector2? Ground(IWalkability walk, Vector3 from, out Vector3? floor)
    {
        floor = IWalkability.ScanFloor(walk, from.X, from.Z, from.Y, MovementSystem.FloorSlack, FloorReach);
        if (floor is { } spot && walk.IsWalkable(spot.X, spot.Z)) return new Vector2(spot.X, spot.Z);
        if (walk.IsWalkable(from.X, from.Z)) return new Vector2(from.X, from.Z);

        foreach (float ring in Rings)
        {
            for (int i = 0; i < RingPoints; i++)
            {
                float angle = i * MathF.Tau / RingPoints, x = from.X + ring * MathF.Cos(angle), z = from.Z + ring * MathF.Sin(angle);
                if (walk.IsWalkable(x, z)) return new Vector2(x, z);
            }
        }

        return null;
    }

    // ---- the mother's own squad (answer 113) ---------------------------------------------------------------------------------------------

    /// <summary>
    /// A new squad for a mother whose squad is full, with nobody in it yet: an ordinary led one of her faction where she stands, called
    /// after her. The number of squads is not asked, so it may go one above its limit, as when the game recruits into a full squad.
    /// </summary>
    /// <returns>Null when the engine refuses it; her child then goes into the full squad, one over its size (V102).</returns>
    internal Squad? FamilySquad(CharacterCold mother, Squad full, Vector3 at)
    {
        World engine = Engine;
        Squad? made = null;
        try
        {
            PlayerFaction faction = engine.Players.Of(full.Faction) ?? engine.Players.Factions[0];
            made = SquadManagement.NewSquad(engine, faction, Data.Db, at, NameOf(faction));
            string name = world.Host.Tr(Family, [mother.Name]);
            made.Name = name.Length > SquadManagement.NameLength ? name[..SquadManagement.NameLength] : name;   // cut as the engine cuts a typed one
            return made;
        }
        catch (Exception e)
        {
            if (made is not null) engine.Squads.Remove(made.Id);
            Stays(mother.Name, full, e);
            return null;
        }
    }

    /// <summary>
    /// Leads a mother and her child out of her full squad into <paramref name="family"/>, which <see cref="FamilySquad"/> has made: she comes
    /// first and leads, the child is a plain member. The steps are those of the engine's own split (<c>DialogueSystem.Separate</c>) and of
    /// its rule that the first member leads (<c>SquadManagement.Relead</c>), both internal. Nothing else of her is touched: what she does,
    /// her orders, jobs, place, bed and knock-out go on. Of the old squad's marks the new one takes none.
    /// </summary>
    /// <param name="child">In <paramref name="family"/> already when it was made there; else, an infant, it is taken out of its own squad,
    /// which stays behind empty and is the caller's to remove.</param>
    /// <returns>False after an error: then both are in the old squad, one over its size, and the new one is gone.</returns>
    internal bool LeadOut(CharacterId mother, CharacterId child, Squad old, Squad family)
    {
        World engine = Engine;
        CharacterId[] members = [.. old.Members];
        CharacterId leader = old.Leader;
        var before = new List<(CharacterCold Cold, int Role)>();
        void Give(CharacterCold cold, SquadRole role)
        {
            before.Add((cold, cold.Role));
            cold.Role = (int)role;
        }

        try
        {
            engine.SystemOf<DialogueSystem>()?.Memory.Copy(old.Id, family.Id);                                               // 1

            CharacterCold her = Cold(mother) ?? throw new InvalidOperationException("the mother is not in the world");       // 2
            old.Members.Remove(mother);
            if (old.Leader == mother)
            {
                old.Leader = old.Members.Count > 0 ? old.Members[0] : CharacterId.None;
                if (Cold(old.Leader) is { } next) Give(next, SquadRole.Leader);
            }

            family.Members.Insert(0, mother);                                                                                // 3
            her.SquadId = family.Id;
            family.Leader = mother;
            Give(her, SquadRole.Leader);

            CharacterCold its = Cold(child) ?? throw new InvalidOperationException("the child is not in the world");
            Put(child, its, family);
            its.Role = (int)SquadRole.Squad1;
            world.Log($"own squad: {her.Name} leads squad {family.Id} \"{family.Name}\", squad {old.Id} was full");
            return true;
        }
        catch (Exception e)
        {
            old.Members.Clear();
            old.Members.AddRange(members);
            old.Leader = leader;
            for (int i = before.Count - 1; i >= 0; i--) before[i].Cold.Role = before[i].Role;
            CharacterCold? her = Cold(mother);
            if (her is not null) her.SquadId = old.Id;
            if (Cold(child) is { } its)
            {
                Put(child, its, old);
                its.Role = (int)SquadRole.Squad1;
            }

            engine.Squads.Remove(family.Id);
            Stays(her?.Name, old, e);
            return false;
        }
    }

    /// <summary>Makes a character the last member of a squad, out of the one it is in, which may be the same.</summary>
    internal void Put(CharacterId id, CharacterCold cold, Squad squad)
    {
        if (Engine.Squads.Find(cold.SquadId) is { } last)
        {
            last.Members.Remove(id);
            if (last.Leader == id) last.Leader = CharacterId.None;   // the engine finds another where there is one
        }

        cold.SquadId = squad.Id;
        squad.Members.Add(id);
    }

    private CharacterCold? Cold(CharacterId id) => !id.IsNone && Engine.Characters.TryResolveNext(id, out int slot) ? Engine.Characters.Cold(slot) : null;

    /// <summary>Choice: said only when a split that was due has failed, not of a full squad that cannot be split (design/conception.md 7.2 has
    /// the line with a reason and names no case).</summary>
    private void Stays(string? mother, Squad old, Exception e) =>
        world.Log($"own squad: {mother ?? "-"} stays in squad {old.Id} ({e.GetType().Name}: {e.Message.ReplaceLineEndings(" ")})");

    // ---- the child is there (steps 10 to 15b) --------------------------------------------------------------------------------------------

    /// <summary>
    /// Everything of the new child itself: its place, its look and name, the lineage, its childhood, and the mother's taking up of an
    /// infant.
    /// </summary>
    /// <param name="mother">Who takes an infant up; none for nobody.</param>
    /// <param name="facts">What the birth knows; what is read back from the character is filled in here, and <c>KeptName</c>. A
    /// <see cref="BirthFacts.DrawLasting"/> of 0 stands for the child's own id, which a birth without a pregnancy draws by.</param>
    /// <returns>The facts, filled in.</returns>
    internal BirthFacts Welcome(Arrival child, CharacterId mother, PersonId? fatherId, PersonId? motherId, BirthFacts facts)
    {
        World engine = Engine;
        if (!engine.Characters.TryResolveNext(child.Id, out int slot) || engine.Characters.Cold(slot) is not { } cold) return facts;

        world.Guard("the place of a newborn", () =>                                                                          // 10
        {
            if (child.Floor is { } floor) engine.Characters.Place(slot, floor, child.Yaw);
        });

        // 11: another mod may have changed what was asked for.
        long lasting = Ids.Of(engine.LastingIds.GetOrGive(child.Id));
        facts = facts with
        {
            Child = child.Id, ChildLasting = lasting, DrawLasting = facts.DrawLasting == 0 ? lasting : facts.DrawLasting,
            ChildRaceId = cold.Race?.StringId ?? facts.ChildRaceId, Female = cold.Appearance?.Female ?? facts.Female,
        };
        BirthFacts known = facts;
        world.Guard("the look of a newborn", () => MakeAgain(cold, known));                                                  // 11b
        world.Guard("the name of a newborn", () =>
        {
            if (DrawName(known.TemplateId, known.Female, known.Key) is { } drawn) cold.Name = drawn;
        });
        if (child.Infant)                                                                                                    // 11c
        {
            facts = known = facts with { KeptName = cold.Name };
            world.Guard("the name of an infant", () => cold.Name = world.Host.Tr(Baby, []));
        }

        world.Seen.Add(lasting);                                                                                             // 12
        world.Touch();
        world.Guard("the lineage of a newborn", () => Record(known, fatherId, motherId));

        if (world.Races.ByNewbornTemplate(facts.TemplateId) is null)                                                         // 13
        {
            // Choice: the words; and what follows in Try, the line and the news, comes all the same, because the pregnancy has ended.
            world.Log($"no childhood begun: {cold.Name}, {facts.TemplateId} is no newborn template");
            return facts;
        }

        if (child.Infant)
        {
            world.Guard("the clothes of an infant", () => Undress(cold));                                                    // 13b
            world.Guard("the beginning of an infant", () => world.Childhood.BeginInfant(known));                             // 14, 15
        }
        else
        {
            world.Guard("the childhood of a newborn", () => world.Childhood.Begin(known));
            if (world.Settings is { BirthEffects: true, NewbornKnockoutSeconds: > 0 and var seconds }) cold.Medical?.KnockOut((float)seconds);   // 15
        }

        if (child.Infant && !mother.IsNone) world.Guard("the taking up of an infant", () => TakeUp(mother, known.Child));    // 15b
        return facts;
    }

    /// <summary>
    /// The engine rolls a look from the place in its table that the character gets, which differs after a load. So the look is rolled again
    /// from the pregnancy's number, for the race and the sex the child has, and put in the place of the engine's (answer 134).
    /// </summary>
    private void MakeAgain(CharacterCold cold, BirthFacts facts)
    {
        if (RollLook(cold, facts.TemplateId, facts.ChildRaceId, facts.Female, facts.Key) is not { } made) return;

        if (LookWriter.Apply(Data, cold, record => LookWriter.Fill(record, made), LookSide.Empty, out string? refused) is null)
            world.Log($"look of a newborn not made again: {cold.Name}, {refused}");
    }

    /// <summary>The look record the engine's generator gives for a child template, in this race and sex, by the draw of this key; null when the
    /// game's data has no such template. For the birth, and for a joining without a kept look.</summary>
    internal FcsRecord? RollLook(CharacterCold cold, string templateId, string raceId, bool female, DrawKey key)
    {
        PopulationData data = Data;
        if (data.Db.Find(templateId) is not { } template) return null;

        return CharacterGenerator.Generate(data.Db, world.Host.InstallRoot, template, Dice.EngineSeed(world.Dice.NextBits(key, DrawKind.NewbornLook)),
            female, FactionOf(cold), [new GameReference(raceId, new ReferenceValues(1, 0, 0))]).Appearance.Record;
    }

    /// <summary>The record of a character's faction, by which the engine picks hair styles and the colours of clothes.</summary>
    internal GameRecord? FactionOf(CharacterCold cold) =>
        (uint)cold.Faction < (uint)Data.Factions.Count ? Data.Db.Find(Data.FactionRecord(cold.Faction).Id) : null;

    /// <summary>The name a template marked <c>named</c> gives by the draw of this key; null for any other, whose characters are called as the
    /// record is.</summary>
    internal string? DrawName(string templateId, bool female, DrawKey key) =>
        Data.Db.Find(templateId)?.GetBool("named") == true
        && Data.Appearances?.RandomName(female, world.Dice.NextBits(key, DrawKind.NewbornLook, 1)) is { Length: > 0 } drawn ? drawn : null;

    private void Record(BirthFacts facts, PersonId? father, PersonId? mother)
    {
        Person person = world.People.Touch(facts.Child);
        if (mother is { } her)
        {
            world.People.Born(person.Id, father, her, facts.BornDay);
            return;
        }

        // Only by command: a child whose mother is not given.
        if (father is not null && world.People.Link(person.Id, father, null, count: false).Refusal is { } refusal) world.Log($"lineage of {person.Id.Text} not kept: {refusal}");
        person.BornDay = facts.BornDay;
        world.Touch();
    }

    /// <summary>
    /// What the engine gave the infant to wear and to hold goes: it has no inventory in use (patch answer 10), and <see cref="CokSystem"/>
    /// keeps it shut as long as the look record has the bundle key. The inventory itself stays, because without one a character gets no new
    /// look and cannot be fed. The look that is written next no longer has the clothes on.
    /// Choice: what the engine works out from worn things is made again too, by its own call for a mod, or the shirt would go on protecting.
    /// </summary>
    private void Undress(CharacterCold cold)
    {
        if (cold.Inventory is not { Items.Count: > 0 } inventory) return;

        inventory.Items.Clear();
        CharacterRefresh.Refresh(Data, cold, CharacterRefreshKind.Equipment);
    }

    // ---- the mother takes the infant up (step 15b) -----------------------------------------------------------------------------------------

    /// <summary>
    /// She lifts it by the game's own order when she can do so now, also in a fight. Otherwise it stays where it lies, and nothing is left
    /// in her queue: a lift that waits there would run later from any distance. Her other orders follow behind the lift, but for those
    /// she cannot carry out with an infant in her arm.
    /// </summary>
    /// <returns>Whether she was given the lift.</returns>
    internal bool TakeUp(CharacterId mother, CharacterId infant)
    {
        World engine = Engine;
        if (!engine.Characters.TryResolveNext(mother, out int slot) || engine.Characters.Cold(slot) is not { } her || !CanLift(engine, slot, her, infant)) return false;

        var behind = new List<OrderEntry>();
        var ended = new List<string>();
        foreach (OrderEntry order in her.OrderQueue)
        {
            if (IsBodyAct(order.Row)) continue;

            if (NeedsHerArms(order)) ended.Add(order.Row == TaskType.None ? "Rescue" : order.Row.ToString());
            else
            {
                behind.Add(new OrderEntry(order.Row, order.Owner)
                {
                    Target = order.Target, Site = order.Site, Point = order.Point, TaskPoint = order.TaskPoint, Facing = order.Facing, Detail = order.Detail, Reach = order.Reach,
                });
            }
        }

        // Choice: the queue is emptied here and the lift given as a queued one, which starts at once in an empty queue. Given as a new one it
        // would also empty the engine's second list, in which the orders of a loaded save stand, and they are her orders too.
        her.OrderQueue.Clear();
        engine.GiveOrder(mother, TaskType.LiftPersonPlayerOrder, infant, queued: true);
        foreach (OrderEntry order in behind) PlayerOrders.Give(engine, slot, order, queued: true);
        if (ended.Count > 0) world.Log($"orders ended: {her.Name} {string.Join(", ", ended)}");
        return true;
    }

    /// <summary>Whether somebody can lift an infant now, without getting up for it.</summary>
    internal static bool CanLift(World engine, int slot, CharacterCold who, CharacterId infant)
    {
        // The engine would have a sleeper get up for it, and does not ask whether a lifter sits in a cage. World.CanOrder always says no
        // inside a step, so the queue's own test is asked; it knows whether she is out cold, crawls, carries or is carried, and her arm.
        return who.InSomething == HeldState.None && engine.SystemOf<CarrySystem>() is { } carry
            && PlayerOrders.CanRun(engine, slot, new OrderEntry(TaskType.LiftPersonPlayerOrder, carry) { Target = infant }).CanRun;
    }

    /// <summary>The engine's own acts on a body, which it keeps in the same queue: a stumble or a getting up. They are nobody's orders, and
    /// copied without the engine's mark, which is internal, they would be orders like others.
    /// Choice: they go without a line; V144 does not name them.</summary>
    internal static bool IsBodyAct(TaskType row) => row is TaskType.GetUp or TaskType.ForceGetUp or TaskType.Aoeu or TaskType.StumbleTaskForced or TaskType.GetOutOfBed;

    /// <summary>
    /// An order to a bed, to a turret, or to pick somebody up (V144, n1).
    /// Choice: with the last go the orders about the one who was to be picked up (put down, into a cage, into a furnace): given to a woman who
    /// holds her infant, they would be carried out on it. V144 names the first three only. The rescue button's order has no row of its own.
    /// </summary>
    internal static bool NeedsHerArms(OrderEntry order) => order.Row is TaskType.UseBed or TaskType.PutSomeoneInBed or TaskType.UseTurret
        or TaskType.LiftPersonPlayerOrder or TaskType.KidnapOrder or TaskType.LiftPersonSnatchingAllowed or TaskType.LiftPersonSnatchingAllowedInTownOnly
        or TaskType.PutDownObject or TaskType.PutInCage or TaskType.FeedCorpseIntoMachine
        || (order.Row == TaskType.None && order.Owner is CarrySystem);

    // ---- cok-odds sex and the golden set (V91; design/tests.md 4.4) ----------------------------------------------------------------------------

    /// <summary>Boy or girl, by the chance of a child template. Choice: the value of a draw is the number itself.</summary>
    internal static void AddOdds(OddsParts parts) => parts.Add("sex", "<template>", static (call, dice) =>
    {
        string id = call.Word(OddsParts.FirstWord);
        if (call.Host.Data?.Find(id) is not { Type: FcsRecordType.Character } template) throw new CommandError($"the game's data has no character template '{id}'");

        double chance = GirlChance(template);
        return entity =>
        {
            double roll = dice.Draw(entity, DrawKind.Sex, 0);
            return new OddsDraw(roll, roll < chance ? "girl" : "boy");
        };
    });

    /// <summary>
    /// What a birth cost and brought, as it was recorded: her blood as a share of what she can have, the births counted, the days from the
    /// birth to the end of her wait, and the child's template and race. For the mother and the child, right after the birth.
    /// </summary>
    internal static IEnumerable<GoldenItem> Golden(CommandCall call, IReadOnlyList<CommandTarget> who)
    {
        if (who.Count != 2) call.Fail("this set needs a mother and her child: " + call.Spec?.Usage);

        CokWorld world = call.World;
        IGrowthWorld engine = world.Growth.Engine ?? throw new CommandError(CommandTable.NotReadyError);
        if (who[0].Lasting is not long hers || !world.Women.TryGetValue(hers, out Cycle? woman) || engine.Blood(who[0].Id) is not { } blood)
            throw new CommandError($"nothing is kept of {who[0].Name} as a woman");
        if (who[1].Lasting is not long lasting || world.People.Find(lasting)?.BornDay is not double born || engine.Body(who[1].Id) is not { } body)
            throw new CommandError($"no birth of {who[1].Name} is on record");

        return
        [
            new GoldenItem("blood-share", [GoldenSets.Number(blood.Blood / blood.Capacity)]),
            new GoldenItem("child-count", [GoldenSets.Number(woman.ChildCount)]),
            new GoldenItem("cooldown-days", [woman.CooldownEnd is double end ? GoldenSets.Number(end - born) : GoldenSets.None]),
            new GoldenItem("race", [body.RaceId]),
            new GoldenItem("template", [body.TemplateId]),
        ];
    }
}
