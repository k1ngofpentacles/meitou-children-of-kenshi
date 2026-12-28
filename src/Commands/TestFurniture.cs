using System.Globalization;
using System.Numerics;
using Meitou.Data.Fcs;
using Meitou.Data.Gameplay.Ai;
using Meitou.Data.World;
using Meitou.Simulation;
using Meitou.Simulation.Construction;
using Meitou.Simulation.Locks;
using Meitou.Simulation.Population;
using Meitou.Simulation.Production;

namespace MeitouChildrenOfKenshi;

/// <summary>
/// What the furniture commands ask of the engine's world. <see cref="FurnitureWorld"/> answers from the world of <c>CokSystem</c>,
/// the offline program from a list. Asked only in the serial phases of the mod's system. Each gives the line of its answer, or
/// throws a <see cref="CommandError"/> with the reason it could not.
/// </summary>
internal interface IFurnitureWorld
{
    /// <summary>Stands a finished building there.</summary>
    string Place(string record, float x, float z);

    /// <summary>Lays one or two characters into the first bed with room for them.</summary>
    string EnterBed(IReadOnlyList<CharacterId> who);

    /// <summary>Gives a character in a bed an order that gets it up, for the next tick.</summary>
    string LeaveBed(CharacterId who);

    /// <summary>What a click on the nearest bed with room does: whom the character carries is to be laid into it, else it is to lie down there itself;
    /// for the next tick.</summary>
    string ClickBed(CharacterId who);

    /// <summary>Stands a finished machine that two can work at once; without a record the first that fits.</summary>
    string StandMachine(float x, float z, string? record);

    /// <summary>Orders one or two characters to work the machine that was stood last, for the next tick.</summary>
    string WorkMachine(IReadOnlyList<CharacterId> who);

    /// <summary>Puts the machine that was stood last on a character's list of jobs, in the next tick.</summary>
    string JobAtMachine(CharacterId who);

    /// <summary>How many the engine lists at the machine that was stood last, and how many of them have arrived.</summary>
    string MachineUsers();

    /// <summary>Locks a character in the first free cage.</summary>
    /// <param name="foreign">Only a cage that no faction of a player's owns.</param>
    string Cage(CharacterId who, bool foreign);

    /// <summary>Shuts and locks the doors of the house a character stands in, or unlocks them.</summary>
    string Doors(CharacterId who, bool locked);

    /// <summary>How high above the ground the bones of a character are drawn, and where its hips.</summary>
    string Drawn(CharacterId who);

    /// <summary>The town buildings round a point, of one record or all: how many, then a line for each with its interior, its locks and what is in it.</summary>
    string Furnished(float x, float z, float radius, string? record);
}

/// <summary>
/// <c>cok-place</c>, <c>cok-bed</c>, <c>cok-machine</c>, <c>cok-cage</c> and <c>cok-doors</c> (design/tests.md 3.2): the furniture a scenario needs, made and
/// used through the engine's own calls, as the test commands of MeitouBloodlinesPatch do it. All are locked until <c>cok-test on</c>, and
/// all change the world, so they are carried out in step 4; but for the two that only look, <c>cok-drawn</c> and <c>cok-furnished</c>.
/// </summary>
internal static class TestFurniture
{
    /// <summary>design/tests.md 10: the answer when a part of the engine these commands rely on is missing.</summary>
    internal const string NotAvailable = "not available in this engine version";

    internal static void Add(CommandTable table)
    {
        Noted(table, "cok-place", "<record> <x> <z>", "stands a finished building there, by its record's id or name, for a test", static call =>
        {
            // A building's name can have blanks in it: all but the last two words are the record.
            if (call.Count < 3) Usage(call);
            return (TestCommands.Single(call, call.Count - 2), TestCommands.Single(call, call.Count - 1));
        }, static (engine, call, at) => engine.Place(string.Join(' ', call.Arguments.Take(call.Count - 2)), at.Item1, at.Item2));

        // Choice: a word of this command for the click on a bed (carrier-bed), which the simulator cannot give and nothing else orders for somebody who
        // carries.
        Noted(table, "cok-bed", "<who> [<who>] | cok-bed out <who> | cok-bed click <who>",
            "lays one or two characters into the first bed with room for them; out: has one get up; click: gives the order of a click on the nearest bed with room, "
            + "which lays whom the character carries into it, or the character itself; for a test", static call =>
            {
                bool leave = call.Word(0) == "out", click = call.Word(0) == "click";
                return (Leave: leave, Click: click, Who: Named(call, leave || click ? 1 : 0, leave || click ? 1 : 2));
            }, static (engine, _, asked) => asked.Leave ? engine.LeaveBed(asked.Who[0]) : asked.Click ? engine.ClickBed(asked.Who[0]) : engine.EnterBed(asked.Who));

        Noted(table, "cok-machine", "stand <x> <z> [<record>] | cok-machine work [<who> [<who>]] | cok-machine job <who>",
            "stands a finished machine that two can work at once, or orders one or two characters to work it; work alone: how many are there; job: puts it on a character's list of jobs; for a test", static call =>
            {
                switch (call.Word(0))
                {
                    case "stand":
                        return (At: (TestCommands.Single(call, 1), TestCommands.Single(call, 2)), Who: (IReadOnlyList<CharacterId>?)null, Job: false);
                    case "work":
                        return (At: default, Who: call.Count > 1 ? Named(call, 1, 2) : [], Job: false);
                    // Choice: a word of this command, for a list job that is passed over in danger (4.12 m 4): no command gave a job at a machine.
                    case "job":
                        return (At: default, Who: Named(call, 1, 1), Job: true);
                    default:
                        Usage(call);
                        return default;
                }
            }, static (engine, call, asked) => asked.Job ? engine.JobAtMachine(asked.Who![0])
                : asked.Who is null ? engine.StandMachine(asked.At.Item1, asked.At.Item2, call.Count > 3 ? call.Rest(3) : null)
                : asked.Who.Count > 0 ? engine.WorkMachine(asked.Who)
                : engine.MachineUsers(),
            // Choice: "work" without a name only shows who is at the machine, as the patch's bl-operate does, and acts at once; the
            // catalogue has no form that shows it, and a scenario has to wait until both have arrived.
            static words => words is ["work"] ? CommandStep.AtOnce : CommandStep.Step4);

        Noted(table, "cok-cage", "<who> [foreign]", "locks a character in the first free cage; foreign: only in one that is not the player's; for a test", static call =>
        {
            if (call.Count > 2 || (call.Count == 2 && call.Word(1) != "foreign")) Usage(call);
            return Named(call, 0, 1, words: 1)[0];
        }, static (engine, call, who) => engine.Cage(who, call.Count > 1));

        // Choice: a command of the mod's own, which the catalogue does not have: whether the people of a house lock it at night hangs on who is in it,
        // and a mother who finds no way to her infant (infant-fetch) needs a door that is locked when the test says so.
        Noted(table, "cok-doors", "<who> lock|unlock", "locks the doors of the house a character stands in, whoever's they are, or unlocks them; for a test", static call =>
        {
            if (call.Count != 2 || call.Word(1) is not ("lock" or "unlock")) Usage(call);
            return Named(call, 0, 1, words: 1)[0];
        }, static (engine, call, who) => engine.Doors(who, call.Word(1) == "lock"));

        // Choice: a command of the mod's own, at once and changing nothing: that a child lay half in the ground on the day it joins was seen on pictures
        // alone, and no number the engine gives tells it.
        Noted(table, "cok-drawn", "<who>", "says how high above the ground a character's root, head, feet and hands are drawn, how far its body is lowered, at which pace it moves its limbs and which is that of its look, and over which point its hips are; for a test",
            static call => Named(call, 0, 1)[0], static (engine, call, who) => $"drawn {call.Who(0).Name}: {engine.Drawn(who)}", static _ => CommandStep.AtOnce);

        // Choice: a command of the mod's own, at once and changing nothing: which interior a house of a town got, whether its doors are locked and whether
        // its containers are filled (design/content.md 3.2, W3, S5, L2, L3, N6) is said by no command that the simulator has.
        Noted(table, "cok-furnished", "<x> <z> <radius> [<record>]",
            "shows the buildings of a town within that distance of a point, all or those of one record, by its id: the interior each has, its doors, cages, beds and containers, how many of them are locked and at which level, and what is in them; for a test",
            static call =>
            {
                if (call.Count is not (3 or 4)) Usage(call);
                return (X: TestCommands.Single(call, 0), Z: TestCommands.Single(call, 1), Radius: TestCommands.Single(call, 2));
            }, static (engine, call, at) => engine.Furnished(at.X, at.Z, at.Radius, call.Count > 3 ? call.Word(3) : null), static _ => CommandStep.AtOnce);
    }

    /// <summary>A command whose words are read when it is noted, so that a wrong one is its error at once, and again when it is carried
    /// out: a character can be gone by then.</summary>
    private static void Noted<T>(CommandTable table, string verb, string words, string help, Func<CommandCall, T> read,
        Func<IFurnitureWorld, CommandCall, T, string> act, Func<IReadOnlyList<string>, CommandStep>? step = null) =>
        table.Add(new CommandSpec(verb, $"{verb} {words}", help, CommandClass.T, call =>
        {
            T asked = read(call);
            IFurnitureWorld engine = call.World.FurnitureEngine ?? throw new CommandError(CommandTable.NotReadyError);
            try
            {
                call.Line(act(engine, call, asked));
            }
            catch (Exception e) when (e is MissingMemberException or TypeLoadException)
            {
                // The engine's member is looked up when the method that uses it runs for the first time, which is inside this call.
                throw new CommandError(NotAvailable);
            }
        })
        {
            StepOf = step ?? (static _ => CommandStep.Step4),
            Check = call => read(call),
        });

    private static void Usage(CommandCall call) => call.Fail("usage: " + call.Spec?.Usage);

    /// <summary>The characters named from a word on: at least one, at most <paramref name="most"/>, each in the world and none twice.</summary>
    /// <param name="words">How many words are characters; by default all from <paramref name="from"/> on.</param>
    private static IReadOnlyList<CharacterId> Named(CommandCall call, int from, int most, int? words = null)
    {
        int count = words ?? Math.Max(call.Count - from, 1);
        if (count > most) Usage(call);

        var ids = new List<CharacterId>();
        for (int i = from; i < from + count; i++)
        {
            CommandTarget who = call.Who(i);
            if (who.Id.IsNone) call.Fail($"{who.Label} is not in the world");
            if (ids.Contains(who.Id)) call.Fail($"{who.Name} is named twice");
            ids.Add(who.Id);
        }

        return ids;
    }
}

/// <summary>The engine's side of <see cref="IFurnitureWorld"/>.</summary>
/// <param name="current">The world of the call that is running; null before the first.</param>
internal sealed class FurnitureWorld(Func<World?> current, PopulationData? data) : IFurnitureWorld
{
    // The site cok-machine stood last in this world. For tests alone, so it is neither saved nor hashed: no rule reads it.
    private string? _machine;

    private World World => current() ?? throw new CommandError(CommandTable.NotReadyError);

    public string Drawn(CharacterId who) => DrawnPlace.Line(World, who);

    private static T System<T>(World world) where T : class => world.SystemOf<T>() ?? throw new CommandError(TestFurniture.NotAvailable);

    public string Place(string record, float x, float z)
    {
        World world = World;
        var construction = System<ConstructionSystem>(world);
        if (construction.Data(record) is null && data?.Db.OfType(FcsRecordType.Building)
                .FirstOrDefault(r => string.Equals(r.BaseName, record, StringComparison.OrdinalIgnoreCase)) is { } named)
            record = named.StringId;
        if (construction.Data(record) is null) throw new CommandError($"'{record}' is no building record");

        // Choice: the line has the record's id, also when the name was given: a name can have blanks in it.
        BuildSite site = Stand(world, construction, record, x, z);
        return string.Create(CultureInfo.InvariantCulture, $"placed {record} {site.Id} at {site.Position.X:F1} {site.Position.Y:F1} {site.Position.Z:F1}");
    }

    private static BuildSite Stand(World world, ConstructionSystem construction, string record, float x, float z)
    {
        // Choice: the height is the ground's at that point. The patch took that of the player's first character, who can stand far off.
        var at = new Vector3(x, world.Walkability.GroundHeight(x, z), z);
        return construction.PlaceSites(world, [new PlannedBuilding(record, at, Quaternion.Identity)], complete: true)[0]
            ?? throw new CommandError(string.Create(CultureInfo.InvariantCulture, $"the game allows no {record} at {x:F1} {z:F1} (too close to a town?)"));
    }

    public string EnterBed(IReadOnlyList<CharacterId> who)
    {
        World world = World;
        // Asked of all before the first lies down, so that a refusal leaves nobody in a bed.
        foreach (CharacterId id in who) Free(world, id);

        // Choice: a bed without room for all of them is passed over. The patch took the first bed made for that many, taken or not.
        Fixture[] beds = [.. world.Fixtures.All.Where(static f => f.Kind == FixtureKind.Bed)];
        Fixture bed = beds.FirstOrDefault(f => f.Capacity - FixtureRegistry.HeldCount(world.Characters, f) >= who.Count)
            ?? throw new CommandError($"no bed has room for {who.Count} ({beds.Length} beds)");
        for (int i = 0; i < who.Count; i++)
        {
            if (world.Fixtures.EnterBed(world, who[i], bed)) continue;

            for (int j = 0; j < i; j++) world.Fixtures.LeaveBed(world, who[j]);
            throw new CommandError($"the game did not lay {NameOf(world, who[i])} into {bed.Id}");
        }

        // The player's own order on it, as a right click gives: a healthy character put to bed without one gets straight up.
        world.Defer(new UseBedOrder([.. who], bed.Id) { Tick = world.Tick + 1 });
        return $"bed {bed.Id}: {Names(world, who)}";
    }

    public string LeaveBed(CharacterId who)
    {
        World world = World;
        (CharacterCold cold, int slot) = Of(world, who);
        if (cold.InSomething != HeldState.Bed) throw new CommandError($"{cold.Name} is in no bed");
        if (cold.Medical is { Incapacitated: true }) throw new CommandError($"{cold.Name} is knocked out and stays in bed");

        // Choice: "the player's order to get up" is a move order to where the character lies. The game has no order of that name: a
        // sleeper gets up when any other order takes the place of its sleep (BedSystem.GetUp).
        world.Defer(new MoveOrder([who], world.Characters.Next[slot].Position) { Tick = world.Tick + 1 });
        return $"bed out {cold.InWhat}: {cold.Name}";
    }

    public string ClickBed(CharacterId who)
    {
        World world = World;
        (CharacterCold cold, int slot) = Of(world, who);
        Vector3 at = world.Characters.Next[slot].Position;
        Fixture bed = world.Fixtures.All.Where(f => f.Kind == FixtureKind.Bed && f.Capacity > FixtureRegistry.HeldCount(world.Characters, f))
            .MinBy(f => Vector3.DistanceSquared(f.Position, at)) ?? throw new CommandError("no bed has room for 1");

        // The two orders of the interface's own click (FurnitureUse.BedRelease).
        world.Defer(cold.Carrying.IsNone ? new UseBedOrder([who], bed.Id) { Tick = world.Tick + 1 } : new PutInBedOrder([who], bed.Id) { Tick = world.Tick + 1 });
        return $"bed click {bed.Id}: {cold.Name}";
    }

    public string StandMachine(float x, float z, string? record)
    {
        World world = World;
        var construction = System<ConstructionSystem>(world);
        var production = System<ProductionSystem>(world);

        // Worked by hand, by two or more, without anything put in: the first such record by its id. The patch put mines before anything
        // else; every fitting record of the game is one.
        var fits = new List<(string Id, string Name, int Operators)>();
        foreach (var r in data?.Db.OfType(FcsRecordType.Building).OrderBy(static r => r.StringId, StringComparer.Ordinal) ?? Enumerable.Empty<Meitou.Data.GameRecord>())
        {
            if (production.Data(r.StringId) is not { Operable: true, IsAutomatic: false, IsSeat: false, MaxOperators: >= 2, Inputs.Count: 0, Farm: null, IsResearch: false } machine
                || construction.Data(r.StringId) is null)
                continue;

            fits.Add((r.StringId, r.BaseName, machine.MaxOperators));
        }

        var chosen = fits.FirstOrDefault(f => record is null || string.Equals(f.Id, record, StringComparison.OrdinalIgnoreCase)
            || string.Equals(f.Name, record, StringComparison.OrdinalIgnoreCase));
        if (chosen.Id is null)
        {
            throw new CommandError($"{(record is null ? "the data has no" : $"'{record}' is no")} machine that two work by hand with nothing put in "
                + $"(there are {fits.Count}: {string.Join(", ", fits.Take(12).Select(static f => $"{f.Id} '{f.Name}'"))})");
        }

        BuildSite site = Stand(world, construction, chosen.Id, x, z);
        _machine = site.Id;

        // Choice: this line; the catalogue gives none for cok-machine.
        return string.Create(CultureInfo.InvariantCulture,
            $"machine {chosen.Id} {site.Id} operators={chosen.Operators} at {site.Position.X:F1} {site.Position.Y:F1} {site.Position.Z:F1}");
    }

    private string Machine => _machine ?? throw new CommandError("no machine stands (cok-machine stand)");

    public string WorkMachine(IReadOnlyList<CharacterId> who)
    {
        World world = World;
        string machine = Machine;
        foreach (CharacterId id in who) Free(world, id);

        world.Defer(new OperateOrder([.. who], machine) { Tick = world.Tick + 1 });
        return $"machine {machine}: {Names(world, who)}";
    }

    public string JobAtMachine(CharacterId who)
    {
        World world = World;
        string machine = Machine;
        world.Defer(new AddJob([who], TaskType.OperateMachinery, machine) { Tick = world.Tick + 1 });
        return $"machine {machine}: a job of {NameOf(world, who)}";
    }

    public string MachineUsers()
    {
        World world = World;
        string machine = Machine;
        var users = new List<FurnitureUser>();
        System<ProductionSystem>(world).FurnitureUsers(world, machine, users);
        return string.Create(CultureInfo.InvariantCulture, $"machine {machine}: users={users.Count} arrived={users.Count(static u => u.Arrived)}");
    }

    public string Cage(CharacterId who, bool foreign)
    {
        World world = World;
        Free(world, who);
        Fixture[] cages = [.. world.Fixtures.All.Where(f => f.Kind == FixtureKind.Cage && !(foreign && world.Players.Of(f.Owner) is not null))];
        Fixture cage = cages.FirstOrDefault(f => FixtureRegistry.IsFree(world.Characters, f))
            ?? throw new CommandError($"no free cage{(foreign ? " that is not the player's" : "")} ({cages.Length} cages)");
        if (!world.Fixtures.Imprison(world, who, cage)) throw new CommandError($"the game did not put {NameOf(world, who)} into {cage.Id}");

        // Choice: the line, after that of cok-bed; the catalogue gives none for cok-cage.
        return $"cage {cage.Id}: {NameOf(world, who)}";
    }

    public string Doors(CharacterId who, bool locked)
    {
        World world = World;
        (CharacterCold cold, int slot) = Of(world, who);
        string house = world.Sight.BuildingOf(slot) ?? throw new CommandError($"{cold.Name} stands in no house");
        Fixture[] doors = [.. world.Fixtures.OfBuilding(house).Where(static f => f is { Kind: FixtureKind.Door, Lock: not null })];
        if (doors.Length == 0) throw new CommandError($"{house} has no door with a lock");

        foreach (Fixture door in doors)
        {
            // An open one is locked when it has swung shut, as the people of a house do it.
            door.WantsLock = locked;
            FixtureRegistry.CloseDoor(door);
            if (!locked || door.Motion == DoorMotion.Closed) world.Fixtures.SetLocked(door, locked);
        }

        return $"doors {house}: {doors.Length} {(locked ? "locked" : "unlocked")}, {cold.Name} is in";
    }

    public string Furnished(float x, float z, float radius, string? record)
    {
        World world = World;
        TownBuilding[] found = [.. (data ?? throw new CommandError(TestFurniture.NotAvailable)).Sites.SelectMany(static town => town.Buildings)
            .Where(b => (record is null || b.BuildingId == record) && Vector2.Distance(new Vector2(b.Position.X, b.Position.Z), new Vector2(x, z)) <= radius)
            .OrderBy(static b => b.Key, StringComparer.Ordinal)];
        return string.Join('\n', found.Select(b => FurnishedLine(world, b)).Prepend($"furnished {record ?? "all"} n={found.Length}"));
    }

    /// <summary>One building as it stands: the interior its town gave it, and its fixtures, which are the world's and not the record's.</summary>
    private static string FurnishedLine(World world, TownBuilding building)
    {
        IReadOnlyList<Fixture> all = world.Fixtures.OfBuilding(building.Key);
        Fixture[] cages = Of(FixtureKind.Cage), containers = Of(FixtureKind.Container);
        return string.Create(CultureInfo.InvariantCulture, $"furnished {building.Key} {building.BuildingId} at={building.Position.X:F0},{building.Position.Z:F0} interior='{building.InteriorLayout}' ")
            + $"{Locks("doors", Of(FixtureKind.Door))} {Locks("cages", cages)} cages-taken={cages.Count(f => FixtureRegistry.HeldCount(world.Characters, f) > 0)} "
            + $"beds={Of(FixtureKind.Bed).Length} {Locks("containers", containers)} containers-filled={containers.Count(static f => f.Contents is { Items.Count: > 0 })}";

        Fixture[] Of(FixtureKind kind) => [.. all.Where(f => f.Kind == kind)];
    }

    /// <summary><c>doors=2 doors-locked=2 doors-level=35-48</c>: how many, how many of them are locked now, and the lowest and the highest level of
    /// those that have a lock; "-" when none has.</summary>
    private static string Locks(string name, Fixture[] fixtures)
    {
        int[] levels = [.. fixtures.Where(static f => f.Lock is not null).Select(static f => f.Lock!.Level).Order()];
        string level = levels.Length == 0 ? "-" : levels[0] == levels[^1] ? $"{levels[0]}" : $"{levels[0]}-{levels[^1]}";
        return $"{name}={fixtures.Length} {name}-locked={fixtures.Count(static f => f.Lock is { EffectivelyLocked: true })} {name}-level={level}";
    }

    private static (CharacterCold Cold, int Slot) Of(World world, CharacterId id) =>
        world.Characters.TryResolveNext(id, out int slot) && world.Characters.Cold(slot) is { } cold ? (cold, slot) : throw new CommandError("the character is not in the world");

    /// <summary>The engine refuses a held, a carried and a carrying character without a word; the reason is said here. A dead one it would take.</summary>
    private static void Free(World world, CharacterId id)
    {
        CharacterCold cold = Of(world, id).Cold;
        string? reason = cold.DiedTick >= 0 || cold.Medical?.Dead == true ? "is dead"
            : cold.InSomething != HeldState.None ? $"is in {cold.InWhat} already"
            : !cold.CarriedBy.IsNone ? "is carried"
            : !cold.Carrying.IsNone ? "carries somebody"
            : null;
        if (reason is not null) throw new CommandError($"{cold.Name} {reason}");
    }

    private static string NameOf(World world, CharacterId id) => Of(world, id).Cold.Name;

    private static string Names(World world, IReadOnlyList<CharacterId> who) => string.Join(", ", who.Select(id => NameOf(world, id)));
}
