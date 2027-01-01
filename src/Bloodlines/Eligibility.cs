using Meitou.Data.Fcs;
using Meitou.Simulation;
using Meitou.Simulation.Bodies;
using Meitou.Simulation.Factions;
using Meitou.Simulation.Locks;
using Meitou.Simulation.Player;
using Meitou.Simulation.Population;
using EngineFacts = Meitou.Simulation.Bodies.CharacterFacts;

namespace MeitouChildrenOfKenshi;

/// <summary>
/// Who may conceive with whom (design/conception.md 3.4.2): the sixteen tests, room in the faction, status, health, and the kept
/// answer about relatedness (3.9). It changes nothing that is saved. Asked in a serial phase.
/// </summary>
public sealed class Eligibility(CokWorld world)
{
    /// <summary>The least share of its maximum that the flesh of head, chest and stomach must have.</summary>
    private const float Healthy = 0.85f;

    private World? _engine;
    private PopulationData? _data;

    /// <summary>
    /// Choice: the engine's world is handed in by <c>CokSystem</c> at each call into the mod, as the hand-over's is, and not at the
    /// making as design/conception.md 3.4.2 has it: the engine makes the system, and so this object, before there is a world. A question
    /// that needs the world and comes before it throws, which the guard of whoever asks logs.
    /// </summary>
    internal void Bind(World engine, PopulationData? data) => (_engine, _data) = (engine, data);

    private World Engine => _engine ?? throw new InvalidOperationException("the engine's world is not there yet");

    // The player's Advanced settings, else the game's constants.
    private BodyFactory Limits => (_data ?? throw new InvalidOperationException("the game's data is not there")).Bodies;

    /// <summary>The character as the engine has it now, for the commands, which know an id; null for one that is not in the world.</summary>
    internal CharacterCold? Find(CharacterId id) => !id.IsNone && Engine.Characters.TryResolveNext(id, out int slot) ? Engine.Characters.Cold(slot) : null;

    /// <summary>Where a character is now, for a command; null for one that is not in the world.</summary>
    internal System.Numerics.Vector3? PlaceOf(CharacterId id) =>
        !id.IsNone && Engine.Characters.TryResolveNext(id, out int slot) ? Engine.Characters.Next[slot].Position : null;

    /// <summary>
    /// The name of the squad a child of the player's stands in, and whether it is a captive there (design/childhood.md 4.12 i, "In strangers'
    /// hands"): a slave of now, or locked up where no faction of a player's is the owner. For the notice of its joining.
    /// </summary>
    internal (string Squad, bool Captive) Standing(long lasting)
    {
        if (Find(Engine.LastingIds.Find(Ids.To(lasting))) is not { } cold) return ("", false);

        // Choice: a place the game does not know any more is a stranger's.
        bool locked = cold.IsImprisoned && !(cold.InWhat is { } where && Engine.Fixtures.Find(where) is { } cage && Engine.Players.Of(cage.Owner) is not null);
        return (Engine.Squads.Find(cold.SquadId)?.Name ?? "", cold.SlaveState == 1 || locked);
    }

    /// <summary>Whether the game's data has the character her children are made from (design/conception.md 3.8, step 1). Without it a due
    /// child is not born and not lost either. The one test for the birth, <c>cok-cycle</c> and her panel row; nothing is stored for it.</summary>
    internal bool HasChildTemplate(CharacterCold her) =>
        her.Race is { } race && world.Races.ChildrenOf(race.StringId)?.TemplateId is { } template && _data?.Db.Find(template) is { Type: FcsRecordType.Character };

    /// <summary>
    /// The first of the sixteen tests that fails for this pair, in the order of the design; <see cref="Block.None"/> when they may.
    /// <paramref name="cycle"/> is hers. His lasting id goes into the answer as <c>Man</c>; nobody is given one.
    /// </summary>
    public Verdict Couple(CharacterCold her, CharacterCold him, Cycle cycle, double now, bool ignoreWindow)
    {
        // Choice: his id stands in every answer, in an acceptance too; design/conception.md 2.4 says only "lasting id, 0 none".
        long man = Ids.Of(him.LastingId);
        Verdict Refuse(Block block, bool onFather = false, int part = -1) => new(block, onFather, part, man);

        if (!HasChildren(her)) return Refuse(Block.MotherRace);                                                          // 1
        if (!HasChildren(him)) return Refuse(Block.FatherRace, onFather: true);                                          // 2
        if (!world.Races.MayPair(her.Race!.StringId, him.Race!.StringId)) return Refuse(Block.Pair);                     // 3

        // Choice: where neither is a human it is said of her; the design does not say whose failure that is.
        if (her.Animal is not null || him.Animal is not null) return Refuse(Block.NotHuman, onFather: her.Animal is null);   // 4
        if (OtherModChild(her)) return Refuse(Block.OtherModChild);                                                       // 4b
        if (OtherModChild(him)) return Refuse(Block.OtherModChild, onFather: true);

        // Without a look record the tests of the sex pass, so that 8 and 8b give the reason.
        bool herLook = HasLook(her), hisLook = HasLook(him);
        if (hisLook && him.Appearance!.Female) return Refuse(Block.FatherSex, onFather: true);                           // 5
        if (herLook && !her.Appearance!.Female) return Refuse(Block.MotherSex);                                          // 6
        if (!SameFaction(her, him)) return Refuse(Block.Faction);                                                        // 7
        if (!herLook) return Refuse(Block.MotherLook);                                                                   // 8
        if (!hisLook) return Refuse(Block.FatherLook, onFather: true);                                                   // 8b

        if (OfCycle(cycle, now, ignoreWindow) is not Block.None and var kept) return Refuse(kept);                       // 9 to 12
        if (OtherModPregnant(her)) return Refuse(Block.Pregnant);                                                         // 9b
        if (RelatedCached(cycle, man)) return Refuse(Block.Related);                                                     // 13
        if (!Room(her)) return Refuse(Block.FactionFull);                                                                // 14

        if (Status(her) is not Block.None and var hers) return Refuse(hers);                                             // 15
        if (Status(him) is not Block.None and var his) return Refuse(his, onFather: true);
        if (Health(her, out int part) is not Block.None and var herHealth) return Refuse(herHealth, part: part);         // 16
        if (Health(him, out part) is not Block.None and var hisHealth) return Refuse(hisHealth, onFather: true, part);
        return Refuse(Block.None);
    }

    /// <summary>
    /// The tests that need no man, for the fertility line (design/conception.md 3.3): 1, 4, 6, 7, 8 to 12, 15 and 16, then 14, which
    /// counts the faction and so stands last. Of 7 only that she is a player character.
    /// </summary>
    public Block HerSide(CharacterCold cold, Cycle cycle, double now)
    {
        if (!HasChildren(cold)) return Block.MotherRace;
        if (cold.Animal is not null) return Block.NotHuman;
        if (OtherModChild(cold)) return Block.OtherModChild;

        bool look = HasLook(cold);
        if (look && !cold.Appearance!.Female) return Block.MotherSex;
        if (!cold.IsPlayer) return Block.Faction;
        if (!look) return Block.MotherLook;
        if (OfCycle(cycle, now, ignoreWindow: false) is not Block.None and var kept) return kept;
        if (OtherModPregnant(cold)) return Block.Pregnant;
        if (Status(cold) is not Block.None and var status) return status;
        if (Health(cold, out _) is not Block.None and var health) return health;
        return Room(cold) ? Block.None : Block.FactionFull;
    }

    /// <summary>
    /// Whether her faction has a free place for a child; it may be the last one. Only the faction's limit counts, never her squad or
    /// the number of squads (answers 113 and 196). The birth asks this too.
    /// The rule repeats a private one of the engine (<c>PopulationSystem.PlayerSquadFull</c>, "count >= cap" is full) without its part
    /// about the squad, and asks for one place also when hers is a squad another mod keeps out of the count, because the infant's
    /// own squad is counted.
    /// </summary>
    public bool Room(CharacterCold her)
    {
        PlayerFaction faction = Engine.Players.Of(her.Faction) ?? Engine.Players.Factions[0];
        return SquadManagement.CappedHeads(Engine, faction) + 1 <= SquadManagement.HeadCap(Engine, faction, Limits.MaxFactionSize);
    }

    /// <summary>
    /// Whether a mother in this squad gets a squad of her own when her child joins, because this one is full (answer 113;
    /// design/conception.md 3.8). Not where that cannot help: with a limit of one, or when another mod has made the squad
    /// independent. The design's "more than one member" follows from the limit of two or more.
    /// </summary>
    public bool OwnSquadNeeded(Squad? squad)
    {
        if (squad is not { Independent: false }) return false;

        int cap = SquadManagement.SquadSizeCap(Engine, Limits.MaxSquadSize);
        return cap >= 2 && squad.Members.Count >= cap;
    }

    /// <summary>
    /// Test 15 for one character. Only a slave of now is refused (answer 112), not one who escaped or was freed. Chained: wears a piece
    /// with a lock, locked or not (answer 136). A prisoner is not asked about, as in the original.
    /// </summary>
    public static Block Status(CharacterCold cold) =>
        cold.SlaveState == 1 ? Block.Slave
        : LockSystem.Chained(cold) ? Block.Chained
        : EngineFacts.Kidnapped(cold) ? Block.Kidnapped
        : EngineFacts.Down(cold) ? Block.Down
        : Block.None;

    /// <summary>Test 16 for one character: head, chest, stomach. <paramref name="part"/> is the first that fails, -1 when none does.</summary>
    public static Block Health(CharacterCold cold, out int part)
    {
        for (part = 0; part < 3; part++)
        {
            if (Ratio(cold.Medical, part) is not { } ratio) return Block.HealthUnreadable;
            if (ratio < Healthy) return Block.Hurt;
        }

        part = -1;
        return Block.None;
    }

    /// <summary>How much of its maximum the flesh of a body part has, 0 to 1; null when it cannot be read. 0 is the head, 1 the chest, 2 the
    /// stomach: the engine sorts the parts so.</summary>
    public static float? Ratio(MedicalState? medical, int i) =>
        medical is not null && i < medical.Parts.Count && medical.Parts[i] is { MaxHp: > 0 } part ? Math.Clamp(part.Flesh / part.MaxHp, 0, 1) : null;

    /// <summary>Test 4b, not one of the original's: Repopulate The Wasteland keeps this character as a child (<see cref="Repopulate"/>). Its
    /// children have the grown races, so test 1 and 2 do not see them.</summary>
    private bool OtherModChild(CharacterCold cold) => Repopulate.IsChild(Engine, Engine.LastingIds.Find(cold.LastingId));

    /// <summary>Test 9b, not one of the original's: Repopulate The Wasteland has her pregnant, so she carries no second child of this mod's.</summary>
    private bool OtherModPregnant(CharacterCold cold) => Repopulate.IsPregnant(Engine, Engine.LastingIds.Find(cold.LastingId));

    private bool HasChildren(CharacterCold cold) => cold.Race is { } race && world.Races.ChildrenOf(race.StringId) is not null;

    /// <summary>The look record <see cref="ParentValues.Read"/> needs.</summary>
    private static bool HasLook(CharacterCold cold) => CokSystem.RecordOf(cold) is not null;

    /// <summary>Test 7: both are played, and by one and the same of the human factions.</summary>
    private bool SameFaction(CharacterCold her, CharacterCold him) =>
        her.IsPlayer && him.IsPlayer && Engine.Players.Of(her.Faction) is { } hers && ReferenceEquals(hers, Engine.Players.Of(him.Faction));

    /// <summary>Tests 9 to 12, on what is kept of her.</summary>
    private Block OfCycle(Cycle cycle, double now, bool ignoreWindow)
    {
        SettingsSnapshot settings = world.Settings;
        if (cycle.Pregnancy is not null) return Block.Pregnant;
        if (cycle.CooldownEnd is { } end && now < end) return Block.Cooldown;
        if (cycle.ChildCount >= settings.MaxChildren) return Block.MaxChildren;
        if (world.Aging.ChildBearing(cycle.Lasting) <= 0) return Block.PastAge;
        if (ignoreWindow) return Block.None;

        return cycle.Offset is { } offset && ConceptionMath.Window(now, offset, settings.CycleDays, settings.WindowDays).Open ? Block.None : Block.Window;
    }

    /// <summary>
    /// Whether this woman and the man with this lasting id are too closely related, by the rule of the family tree
    /// (<see cref="PeopleRegistry.Related"/>) and the setting. That call builds two tables, and the step asks at every beat, so the
    /// answer is kept on her <see cref="Cycle"/> until the man, the hour or the setting is another, or a link was made
    /// (<see cref="ForgetKin"/>). The kept answer is not saved, so this raises no revision.
    /// </summary>
    public bool RelatedCached(Cycle cycle, long man)
    {
        long hour = (long)Math.Floor(world.Clock.Hour);
        int generations = world.Settings.KinGenerations;

        // Choice: 0 in KinMan means "no answer kept", and the engine's "no lasting id" is 0 too, so a man without one is asked about anew
        // each time; else he would be given what was kept of somebody else before the last link. The design does not name the case.
        if (man != 0 && cycle.KinMan == man && cycle.KinHour == hour && cycle.KinDepth == generations) return cycle.KinRelated;

        bool related = world.People.Related(PersonId.Of(cycle.Lasting), PersonId.Of(man), generations, out _, out _, out _);
        (cycle.KinMan, cycle.KinHour, cycle.KinDepth, cycle.KinRelated) = (man, hour, generations, related);
        return related;
    }

    /// <summary>Drops every kept answer: a link can make two people related who are neither its child nor its parents, so no
    /// <see cref="Cycle"/> is spared.</summary>
    internal void ForgetKin()
    {
        foreach (Cycle cycle in world.Women.Values) cycle.KinMan = 0;
    }
}
