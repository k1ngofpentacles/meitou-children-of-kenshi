namespace MeitouChildrenOfKenshi;

/// <summary>
/// <c>cok-family</c> (design/childhood.md 6.1; design/tests.md 3.11): the start families as they stand in the player's squads. It stands for
/// the originals' <c>CKStartFamilies.Status()</c>, and with <c>clear</c> for their <c>ClearMarks()</c>, which is never locked.
/// </summary>
internal static class FamilyCommands
{
    internal static void Add(CommandTable table)
    {
        // Choice: clear acts at once, also in a pause: it changes only the mod's own marks, by the test of design/tests.md 2.2, rule 6, which
        // does not name it.
        table.Add(new CommandSpec("cok-family", "cok-family [clear]",
            "shows for each start family who of it is with you, whether it is linked, and which children a parent still misses; "
            + "clear forgets that, so that the families are linked again",
            CommandClass.R, Family)
        {
            ClassOf = static words => words.Count > 0 ? CommandClass.P : CommandClass.R,
        });
    }

    private static void Family(CommandCall call)
    {
        if (call.Count > 1 || call.WordOr(0) is not (null or "clear")) call.Fail("usage: " + call.Spec?.Usage);

        if (call.Count == 0)
        {
            foreach (string line in call.World.StartFamilies.Status()) call.Line(line);
            return;
        }

        // Choice: the words, after the original's reply; the design gives none.
        call.Line($"family: cleared the marks of {call.World.StartFamilies.Clear()} character(s); the families can be linked again");
    }
}
