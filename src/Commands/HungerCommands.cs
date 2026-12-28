using System.Globalization;

namespace MeitouChildrenOfKenshi;

/// <summary>
/// The test commands of an infant's hunger: <c>cok-hunger</c> (design/tests.md 3.2; decision V91) and <c>cok-infant-rest</c>
/// (design/childhood.md 6.1; V139). Both act at once (design/tests.md 2.2, rule 6), because each changes one stored number.
/// Choice: <c>cok-infant-rest</c> is written here and not with tests unit I11, because this is the first unit that needs it
/// (design/tests.md 8, row 11a).
/// </summary>
internal static class HungerCommands
{
    internal static void Add(CommandTable table)
    {
        table.Add(new CommandSpec("cok-hunger", "cok-hunger <who> [<level>]",
            "shows how full a character is (3 is full, below 1 it starves), how fast it gets hungry, and the level something keeps it at; or sets how full it is",
            CommandClass.T, Hunger));

        table.Add(new CommandSpec("cok-infant-rest", "cok-infant-rest <who> [<hours>]",
            "shows the rest a carried infant has in hand, in game hours from 0 to 1, or sets it; at 0 it frets",
            CommandClass.T, Rest));
    }

    private static void Hunger(CommandCall call)
    {
        if (call.Count is < 1 or > 2) call.Fail("usage: " + call.Spec?.Usage);

        // Of anybody: an infant that left with its parent is kept fed.
        CommandTarget who = call.WhoOfAll(0);
        IHungerWorld engine = call.World.HungerEngine ?? throw new CommandError(CommandTable.NotReadyError);
        if (engine.Facts(who.Id) is null) call.Fail($"{who.Label} is not in the world");
        if (call.Count == 2)
        {
            double level = call.Number(1);
            if (level is < 0 or > InfantHunger.Full) call.Fail($"'{call.Word(1)}' is not between 0 and 3");

            // Choice: what is in the stomach goes too, or the level that was set would rise by it.
            engine.EmptyStomach(who.Id);
            engine.SetLevel(who.Id, level);
        }

        HungerFacts facts = engine.Facts(who.Id)!.Value;
        call.Line($"hunger {who.Name} = {N(facts.Level)} rate={N(facts.Rate)} fed-to={N(facts.FedTo)}");
    }

    private static void Rest(CommandCall call)
    {
        if (call.Count is < 1 or > 2) call.Fail("usage: " + call.Spec?.Usage);
        CommandTarget who = call.Who(0);
        if (who.Lasting is not long lasting || !call.World.Children.TryGetValue(lasting, out Child? child) || child.Phase != Phase.Infant) throw new CommandError($"{who.Label} is no infant");
        if (call.Count == 2)
        {
            double hours = call.Number(1);
            if (hours is < 0 or > Childhood.RestNeed) call.Fail($"'{call.Word(1)}' is not between 0 and 1");
            child.InfantRest = hours;
            call.World.Touch();
        }

        call.Line($"infant-rest {who.Name} = {N(child.InfantRest)}");
    }

    private static string N(double? value) => value is double number ? number.ToString("F4", CultureInfo.InvariantCulture) : "-";
}
