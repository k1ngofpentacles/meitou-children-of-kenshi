using System.Globalization;

namespace MeitouChildrenOfKenshi;

/// <summary>
/// The registry's commands (design/registry.md 9.1): <c>cok-races</c> with its four forms, <c>cok-races-reload</c>,
/// <c>cok-families</c>, and the golden set <c>races</c>. Their lines keep the originals' prefixes <c>[CKRace]</c> and
/// <c>[CK-StartFamilies]</c>, because the guides tell authors of add-ons to look for them. All ship and are always usable, except
/// a reload with a folder, which only serves tests. They read the registry of the last load, which belongs to the run of the game
/// and not to a world.
/// </summary>
internal static class RaceCommands
{
    private const string Tag = "[CKRace]";
    private const string FamilyTag = "[CK-StartFamilies]";
    private static readonly Func<IReadOnlyList<string>, bool> NoWorld = static _ => false;

    internal static void Add(CokHost host)
    {
        // The races of the last load belong to the run of the game, not to a world, so the set needs none (decision V73 a 5).
        host.Golden.Add("races", needsWorld: false, (call, _) => RaceDump.Golden(call.Host.Races));

        CommandTable table = host.Commands;
        table.Add(new CommandSpec("cok-races", "cok-races [overrides|log|dump]",
            "lists the races the mod knows, with the file each came from; overrides: the growth pace set for single characters; log: the lines of the last load again; dump: every value of every race",
            CommandClass.R, Races)
        {
            NeedsWorld = NoWorld,
        });

        table.Add(new CommandSpec("cok-races-reload", "cok-races-reload [<folder>]",
            "reads the race and family files again, for authors of add-ons; with a folder (a test): each of its subfolders counts as one more enabled mod",
            CommandClass.P, Reload)
        {
            ClassOf = static words => words.Count > 0 ? CommandClass.T : CommandClass.P,
            NeedsWorld = NoWorld,
        });

        table.Add(new CommandSpec("cok-families", "cok-families",
            "lists the start families the mod knows: label, parents, children, and the names given to children",
            CommandClass.R, Families)
        {
            NeedsWorld = NoWorld,
        });
    }

    private static void Races(CommandCall call)
    {
        RaceRegistry registry = call.Host.Races;
        switch (call.WordOr(0))
        {
            case null:
                // The text of CKRaceCore.Races(), in its exact layout (spec/races.md 6): the key padded to 14, the kind to 9.
                call.Line(Tag, $"core 0.3 | {registry.Order.Count} race(s), {registry.Rejected} rejected submission(s)");
                foreach (RaceEntry race in registry.Order)
                {
                    call.Line(Tag, $"  {race.Key,-14} {(race.Builtin ? "built-in" : "external"),-9} {race.Source} | {race.AdultRaceId} -> {race.ChildRaceId} | "
                        + $"prefix '{race.SliderPrefix}'{(race.OffspringRace is { } bears ? $" | bears '{bears}' children" : "")}");
                }

                break;

            case "overrides":
                // The player's own list first, because it is asked first (R33); then the race files', sorted by id.
                foreach ((string id, GrowthOverride pace) in call.World.Settings.GrowthPace.OrderBy(entry => entry.Key, StringComparer.Ordinal))
                    call.Line(Tag, $"  npcOverride {id,-34} growthTimeMultiplier={Value(pace)}  from lists.txt");

                foreach ((string id, GrowthOverride pace) in registry.Overrides.OrderBy(entry => entry.Key, StringComparer.Ordinal))
                    call.Line(Tag, $"  npcOverride {id,-34} growthTimeMultiplier={Value(pace)}  from {pace.Source}");

                int count = registry.Overrides.Count;
                call.Line(Tag, $"{count} plugin npcOverride {(count == 1 ? "entry" : "entries")} (the list in lists.txt is checked first)");
                break;

            case "log":
                foreach (string line in registry.Lines) call.Line(Tag, line);
                break;

            case "dump":
                // The golden lines without their count, then the two kinds of line that only plugin tests need (9.3).
                foreach (GoldenItem item in RaceDump.Golden(registry)) call.Line(GoldenSets.Line("races", null, item));
                foreach (RaceEntry race in registry.Order)
                {
                    GrowthEntry growth = race.Growth;
                    if (growth.StatEnd is { Count: 0 }) call.Line($"S|{race.Key}|none");
                    foreach ((string group, double end) in (growth.StatEnd ?? new Dictionary<string, double>()).OrderBy(entry => entry.Key, StringComparer.Ordinal))
                        call.Line($"S|{race.Key}|{group}|{GoldenSets.Number(end)}");

                    string revert = growth.StatRevert.Count == 0 ? GoldenSets.None : string.Join(',', growth.StatRevert.Order(StringComparer.Ordinal));
                    call.Line($"V|{race.Key}|{RaceDump.CurveName(growth.StatCurve)}|{(growth.SwapOnMaturity ? "true" : "false")}|{revert}");
                }

                break;

            default:
                call.Fail("usage: " + call.Spec?.Usage);
                break;
        }
    }

    private static string Value(GrowthOverride pace) =>
        pace.Full ? "full" : GoldenSets.Number(pace.Multiplier ?? 0);

    /// <summary>
    /// <c>cok-races-reload</c> (2.8): the files are listed and read again, in the inputs part of the step, which stalls for that
    /// time. On success the registry and this world's races are the new object; on a failure both stay. A folder given to an earlier
    /// reload is not remembered.
    /// Choice: the answer lines; 9.1 names only what the command does. The loader writes its own lines as at the start.
    /// </summary>
    private static void Reload(CommandCall call)
    {
        RegistryLoader loader = call.Host.Registry ?? throw new CommandError("the registry has no loader");
        string? folder = call.Count > 0 ? call.Rest(0) : null;

        // The loader says "test folder not found" itself and reloads nothing; that is no load that failed.
        if (folder is not null && !Directory.Exists(folder))
        {
            loader.Load(folder);
            call.Fail("test folder not found");
        }

        if (!loader.Load(folder)) call.Fail("the load failed; the races and families of the last good load are kept");

        call.World.TakeRaces();
        RaceRegistry now = loader.Current;
        call.Line(string.Create(CultureInfo.InvariantCulture,
            $"races-reload: {now.Order.Count} race(s), {now.Families.Count} {(now.Families.Count == 1 ? "family" : "families")}, load {now.Generation}"));
    }

    /// <summary><c>cok-families</c>: one line for each accepted family. Choice: the form of the line; 9.1 says "label, templates,
    /// child names".</summary>
    private static void Families(CommandCall call)
    {
        IReadOnlyList<FamilyEntry> families = call.Host.Races.Families;
        foreach (FamilyEntry family in families)
        {
            call.Line(FamilyTag, $"family '{family.Label}' {(family.Kind == FamilyKind.Named ? "named" : "group")} {(family.Builtin ? "built-in" : "external")} "
                + $"parents={List(family.Parents)} children={List(family.Children)} names={List(family.ChildNames.Select(name => name ?? GoldenSets.None))}");
        }

        call.Line(FamilyTag, $"{families.Count} {(families.Count == 1 ? "family" : "families")}");

        static string List(IEnumerable<string> values) => string.Join(',', values) is { Length: > 0 } text ? text : GoldenSets.None;
    }
}
