using Meitou.Simulation;

namespace MeitouChildrenOfKenshi;

/// <summary>
/// The two births without a pregnancy (design/childhood.md 6.1; design/conception.md 3.8). <c>cok-newborn</c> is the originals' console function
/// <c>SpawnNewborn</c>, so it is never locked (V108): a child looking 3 stands beside its mother or the selected character, and its Early
/// Childhood begins. <c>cok-infant</c> is for tests: a woman has an infant at once and takes it up. Both change the world and are carried out in
/// step 4.
/// </summary>
internal static class BirthCommands
{
    // DU-28 (OPEN.md) is open: whether one parent alone can be given, for example with "-" for the other. Until it is decided both or
    // none are asked for, as the original did; Birth.WithoutPregnancy takes each by itself.
    private const string BothOrNone = "give both parents, the father first, or none";

    internal static void Add(CommandTable table)
    {
        table.Add(new CommandSpec("cok-newborn", "cok-newborn <race key> [<father> <mother>] [boy|girl]",
            "makes a child of 3 without a pregnancy, beside its mother or else beside the selected character; with parents it inherits from them; "
            + "race keys as cok-races shows them",
            CommandClass.P, Newborn)
        {
            StepOf = static _ => CommandStep.Step4,
            Check = static call => Asked(call),
        });

        table.Add(new CommandSpec("cok-infant", "cok-infant <woman> [<father>]",
            "gives a woman an infant without a pregnancy, whatever the setting for carried babies says; she takes it up when she can; it inherits from her, "
            + "and from the father where one is given; for a test",
            CommandClass.T, Infant)
        {
            StepOf = static _ => CommandStep.Step4,
            Check = static call => Expected(call),
        });
    }

    private static void Newborn(CommandCall call)
    {
        // Every command given takes a number, also one that comes to nothing.
        int number = call.Host.Dice.NextCommandNumber();
        (RaceEntry race, CommandTarget? father, CommandTarget? mother, CommandTarget beside, bool? girl) = Asked(call);
        if (call.World.Birth.WithoutPregnancy(beside.Id, race, father?.Id ?? CharacterId.None, mother?.Id ?? CharacterId.None, girl, number) is { } reason) call.Fail(reason);
    }

    /// <summary>Its draws have the row and the counter of <c>cok-newborn</c> (V73 b), so a command that comes to nothing takes a number too.</summary>
    private static void Infant(CommandCall call)
    {
        int number = call.Host.Dice.NextCommandNumber();
        (RaceEntry race, CommandTarget? father, CommandTarget mother) = Expected(call);
        if (call.World.Birth.WithoutPregnancy(mother.Id, race, father?.Id ?? CharacterId.None, mother.Id, girl: null, number, carried: true) is { } reason) call.Fail(reason);
    }

    /// <summary>The words of <c>cok-infant</c>: of two parents the tests of <see cref="Asked"/>, of a woman alone those that are left.
    /// Choice: the texts of the two refusals; the design names none.</summary>
    private static (RaceEntry Race, CommandTarget? Father, CommandTarget Mother) Expected(CommandCall call)
    {
        if (call.Count is < 1 or > 2) call.Fail("usage: " + call.Spec?.Usage);
        RaceRegistry races = call.World.Races;
        CommandTarget mother = call.Who(0);
        ParentValues hers = Read(call, mother);
        if (call.Count == 2)
        {
            CommandTarget father = call.Who(1);
            return (SliderMix.ChildRace(Read(call, father), hers, races), father, mother);
        }

        if (!hers.Female) call.Fail($"{mother.Name} is no woman");
        return (races.ChildrenOf(hers.RaceId) ?? throw new CommandError($"a woman of the race {hers.RaceId} has no children"), null, mother);
    }

    /// <summary>The words, and the tests that need no birth: a race with children of its own, and two parents who may have a child
    /// together. Made when the command is given, and again when it is carried out. A race that is not that of these two's children is no
    /// refusal: the child is there and inherits nothing, with the line <c>inherit skipped:</c> (design/childhood.md 4.3).
    /// Choice: the race key is the one <c>cok-races</c> shows, letter for letter, and a race whose women bear another race's children is refused
    /// with the name of that one. The original took its spawn keys in small letters, and found no template for the Cannibal.</summary>
    private static (RaceEntry Race, CommandTarget? Father, CommandTarget? Mother, CommandTarget Beside, bool? Girl) Asked(CommandCall call)
    {
        RaceRegistry races = call.World.Races;
        string key = call.Word(0);
        if (races.ByKey(key) is not { } race)
            throw new CommandError($"no race '{key}' (cok-races)");
        if (race.OffspringRace is { } other) throw new CommandError($"the race '{key}' has no children of its own: its women bear those of the race '{other}'");

        bool? girl = call.Word(call.Count - 1) switch { "boy" => false, "girl" => true, _ => null };
        int parents = call.Count - 1 - (girl is null ? 0 : 1);
        if (parents == 1) call.Fail(BothOrNone);
        if (parents is not (0 or 2)) call.Fail("usage: " + call.Spec?.Usage);
        if (parents == 0)
        {
            if (call.Engine is not { Selected: [var first, ..] } engine || engine.Find(first) is not { } selected)
                throw new CommandError("select the character the child is to stand beside, or give its parents");
            return (race, null, null, selected, girl);
        }

        if (call.Word(1) == "-" || call.Word(2) == "-") call.Fail(BothOrNone);
        CommandTarget father = call.Who(1), mother = call.Who(2);
        SliderMix.ChildRace(Read(call, father), Read(call, mother), races);   // throws its reason when they can have no child
        return (race, father, mother, mother, girl);
    }

    private static ParentValues Read(CommandCall call, CommandTarget who) =>
        call.Engine?.Parent(who.Id) ?? throw new CommandError($"{who.Name} has no look to read, or is not in the world");
}
