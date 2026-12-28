using System.Globalization;

namespace MeitouChildrenOfKenshi;

/// <summary>
/// The two commands of the carried infant that its joining needs for a test (design/childhood.md 6.1; design/tests.md 3.11):
/// <c>cok-infant-age</c>, which acts at once, and <c>cok-join</c>, which is carried out in step 4.
/// </summary>
internal static class JoiningCommands
{
    internal static void Add(CommandTable table)
    {
        table.Add(new CommandSpec("cok-infant-age", "cok-infant-age <who> <days>",
            "makes a carried infant that many days older; when its days are over it joins your squad in the next tick, for a test",
            CommandClass.T, Age));

        table.Add(new CommandSpec("cok-join", "cok-join <who> [screen]",
            "ends the carried days of an infant now: it stands in its mother's squad, looking 3, and its Early Childhood begins; with 'screen' the free screen "
            + "for its hair and its name opens afterwards, as it does in play; for a test",
            CommandClass.T, Join)
        {
            StepOf = static _ => CommandStep.Step4,
            Check = static call =>
            {
                call.Word(0);
                if (call.Count > 2 || (call.Count == 2 && call.Word(1) != "screen")) call.Fail("usage: " + call.Spec?.Usage);
            },
        });
    }

    private static void Age(CommandCall call)
    {
        CommandTarget who = call.Who(0);
        double days = call.Number(1);
        Child? child = who.Lasting is long lasting ? call.World.Children.GetValueOrDefault(lasting) : null;
        if (call.World.Infant.CommandAge(child, days) is { } reason) call.Fail(reason);
        call.Line($"infant-age {who.Name} = {days.ToString("F4", CultureInfo.InvariantCulture)}");
    }

    private static void Join(CommandCall call)
    {
        CommandTarget who = call.Who(0);
        if (call.World.Infant.Joining.Command(who.Id, screen: call.Count == 2) is { } reason) call.Fail(reason);
    }
}
