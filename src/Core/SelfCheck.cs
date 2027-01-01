namespace MeitouChildrenOfKenshi;

/// <summary>
/// The self-checks (design/tests.md 4.2): values that need no game and no recording, checked by the code that ships. Each check is
/// a static method beside the code it tests that returns what failed; empty means correct. They replace unit tests, which would
/// need a download. <c>cok-self-check</c> runs them; a unit that brings a check adds it to <see cref="All"/>.
/// </summary>
public static class SelfCheck
{
    /// <summary>In the order of the table of design/tests.md 4.2, as far as the code exists.
    /// Choice: the name <c>stats</c> for the check of the 33 stat names; the table has no row for it.
    /// Choice: <c>container</c> stands beside <c>dice</c>, the other check of the state area, and not where the table has it.</summary>
    public static IReadOnlyList<(string Name, Func<IEnumerable<string>> Run)> All { get; } =
    [
        ("dice", Dice.Check),
        ("container", ModContainer.Check),
        ("curves", GrowthMath.CheckCurves),
        ("growth", GrowthMath.CheckGrowth),
        ("curve", GrowthCurve.SelfCheck),
        ("bones", BoneFactors.SelfCheck),
        ("age", ModelAge.SelfCheck),
        ("layers", LookLayers.SelfCheck),
        ("skin", FaceCurves.SelfCheck),
        ("stats", StatNames.Check),
        ("lists", SettingsSnapshot.Check),
        ("term", ConceptionMath.Check),
        ("hold", PresetRule.Check),
        ("split", StatSplit.Check),
        ("infant", static () => InfantHunger.Check().Concat(InfantCarry.Check())),
        ("kin", Kinship.Check),
        ("npc", NpcChildren.Check),
        ("rtw", Repopulate.Check),
    ];

    /// <summary>The checks that show their tables too (design/faceskin.md 6), by the name of the check and of its golden set.
    /// Choice: only when the check is asked for by its name, so that the run of all checks stays one line each.</summary>
    private static readonly Dictionary<string, Func<IEnumerable<GoldenItem>>> Tables = new(StringComparer.Ordinal)
    {
        ["skin"] = FaceCurves.Table,
    };

    /// <summary>The lines of <c>cok-self-check [name]</c>: one per check, then the count; before a check asked for by its name, the
    /// tables it has. Null when no check has that name.</summary>
    public static IReadOnlyList<string>? Lines(string? name)
    {
        var lines = new List<string>();
        int ok = 0, bad = 0;
        foreach ((string check, Func<IEnumerable<string>> run) in All)
        {
            if (name is not null && name != check) continue;

            string[] failed;
            try
            {
                if (name is not null && Tables.TryGetValue(check, out Func<IEnumerable<GoldenItem>>? table))
                    lines.AddRange(table().Select(item => $"{check} {item.Key}: {string.Join(' ', item.Values)}"));
                failed = [.. run()];
            }
            catch (Exception e)
            {
                // A check that throws is a check that failed, not a command that failed: the others still run.
                failed = [$"{e.GetType().Name}: {e.Message}"];
            }

            if (failed.Length == 0) ok++;
            else bad++;
            lines.Add(failed.Length == 0 ? $"self-check {check}: ok" : $"self-check {check}: BAD {string.Join("; ", failed)}");
        }

        if (ok + bad == 0) return null;

        lines.Add($"self-check: {ok} ok, {bad} bad");
        return lines;
    }

    internal static void AddCommand(CommandTable table) =>
        table.Add(new CommandSpec("cok-self-check", "cok-self-check [<name>]",
            "runs the mod's checks of its own arithmetic and tables, or the one named: " + string.Join(", ", All.Select(c => c.Name)),
            CommandClass.R, call =>
            {
                IReadOnlyList<string> lines = Lines(call.WordOr(0)) ?? throw new CommandError($"no self-check '{call.Word(0)}'");
                foreach (string line in lines) call.Line(line);
            })
        {
            // Fixed tables only.
            NeedsWorld = static _ => false,
        });
}
