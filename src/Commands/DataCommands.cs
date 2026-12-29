using System.Globalization;
using Meitou.Data;
using Meitou.Data.Fcs;

namespace MeitouChildrenOfKenshi;

/// <summary>
/// <c>cok-data</c> (design/data.md 10.3): what the loaded game data holds of this mod, and whether the fixes of 4.2 still stand in
/// it after every other mod has been merged. It reads and changes nothing. The data belongs to the run of the game and not to a
/// world, so it needs no ready world.
/// </summary>
internal static class DataCommands
{
    private const string OwnFile = "MeitouChildrenOfKenshi.mod";
    private const string Cok = "-ChildrenOfKenshi.mod", Bl = "-ChildrenOfKenshi_Bloodlines.mod", Own = "-" + OwnFile;
    private const string MadeBlueprint = ".TECH.1";

    /// <summary>The twelve actions of F9.</summary>
    private static readonly string[] HandOvers =
    [
        "5008191", "5008204", "5008205", "5008206", "5008215", "5008216", "5008217", "5008218", "5008219", "5008220", "5008221", "5008222",
    ];

    /// <summary>Greenlander, Scorchlander and Shek: the races F13 adds.</summary>
    private static readonly string[] AdultRaces = ["17-gamedata.quack", "18019-gamedata.base", "5276-chareditor.mod"];

    /// <summary>
    /// The fixes in the order of 4.2, each with the test of 10.3. A record that is not there does not hold its fix. F8 was deleted
    /// and F14 withdrawn (4.2a); neither label is used again.
    /// </summary>
    private static readonly (string Id, Func<GameDatabase, bool> Holds)[] Fixes =
    [
        // The case is ignored as the engine and the build tool's own check ignore it: such a path reaches the original's folder too.
        ("F1", static db => !db.Records.Values.Any(static r => r.Filenames.Values.Any(
            static path => path.Replace('\\', '/').Contains("mods/ChildrenOfKenshi/", StringComparison.OrdinalIgnoreCase)))),
        ("F2", static db => db.Find("1536052" + Cok) is { } lana && lana.GetPath("body").EndsWith("/Lana.bod2", StringComparison.Ordinal)),
        ("F3", static db => db.Find("1535814" + Cok) is { } parent && parent.GetPath("body").Length == 0),
        ("F4", static db => NoKenshiLua(db, "1535815" + Cok)),
        ("F5", static db => NoKenshiLua(db, "10-ChildrenOfKenshi_Growth.mod")),
        ("F6", static db => Lists(db, "5008742" + Cok, "lines", "1" + Own) && !Lists(db, "5008742" + Cok, "lines", "5008731" + Cok)
            && Lists(db, "1" + Own, "lines", "2" + Own) && db.Find("2" + Own)?.GetString("text0") == "Ok.... Dad...?"),
        ("F7", static db => Lists(db, "2211-gamedata.base", "races exclude", "1000" + Cok) && Lists(db, "2211-gamedata.base", "races exclude", "39000" + Cok)),
        ("F9", static db => HandOvers.All(id => Action(db, id + Cok) == 417002)),
        ("F10", static db => Lists(db, "5008103" + Cok, "effects", "3" + Own) && Lists(db, "5008163" + Cok, "effects", "3" + Own) && Action(db, "3" + Own) == 417001),
        ("F11", static db => Dropped(db, "5008185", "5008296") && Dropped(db, "5008114", "5008297") && Dropped(db, "5008299", "5008300")),
        ("F12", static db => HeardByAllies(db, "5008314", "5008166") && HeardByAllies(db, "5008313", "5008170")),
        ("F13", static db => AdultRaces.All(race => Lists(db, "17" + Bl, "my subrace", race))),
        ("F15", static db => OwnGoal(db, "6" + Own, Codes.FlightGoal) && OwnGoal(db, "7" + Own, Codes.GuardGoal)),
        ("F16", static db => OwnGoal(db, "8" + Own, Codes.ReturnGoal)),
    ];

    internal static void Add(CommandTable table) =>
        table.Add(new CommandSpec("cok-data", "cok-data [<record id>]",
            "counts the mod's records in the loaded game data, names the data fixes that do not hold and says whether the original mods are there; with a record's id: its name, the files that define and change it, its file names and its description",
            CommandClass.R, Run)
        {
            NeedsWorld = static _ => false,
        });

    /// <summary>The ids of the fixes that do not hold in this data, in the order of 4.2.</summary>
    internal static IReadOnlyList<string> Broken(GameDatabase data) => [.. Fixes.Where(fix => !fix.Holds(data)).Select(static fix => fix.Id)];

    private static void Run(CommandCall call)
    {
        GameDatabase data = call.Host.Data ?? throw new CommandError("the game data is not known");
        if (call.Count > 0)
        {
            Show(call, data, call.Rest(0));
            return;
        }

        int added = 0, changed = 0;
        foreach (GameRecord record in data.Records.Values)
        {
            if (record.DefinedBy == OwnFile)
            {
                if (!IsMadeBlueprint(data, record)) added++;
            }
            else if (record.ModifiedBy.Contains(OwnFile))
            {
                changed++;
            }
        }

        IReadOnlyList<string> broken = Broken(data);
        call.Line(string.Create(CultureInfo.InvariantCulture,
            $"data: records={added + changed} new={added} changed={changed} fixes={(broken.Count == 0 ? "ok" : string.Join(',', broken))} originals={Originals(call.Host.Guard)}"));
    }

    /// <summary>
    /// A blueprint the engine made for a piece of gear after the merge (<c>GameDatabase.AddGearBlueprints</c>): it gets the gear's file
    /// as its own, though no file holds it.
    /// Choice: such records are not counted, so that the numbers are those of the data file and of <c>mt data</c> (1,503, 1,313 and
    /// 190 in 3.6 and 10.5). By the wording of 10.3 alone, every record of that <c>DefinedBy</c>, there would be 1,316 new ones.
    /// </summary>
    private static bool IsMadeBlueprint(GameDatabase data, GameRecord record) =>
        record.Type == FcsRecordType.Research && record.GetBool("blueprint only") && record.StringId.EndsWith(MadeBlueprint, StringComparison.Ordinal)
        && data.Find(record.StringId[..^MadeBlueprint.Length]) is { Type: FcsRecordType.Armour or FcsRecordType.Container or FcsRecordType.Crossbow };

    /// <summary>One record as the merge left it.</summary>
    private static void Show(CommandCall call, GameDatabase data, string id)
    {
        if (data.Find(id) is not { } record)
        {
            call.Line($"data {id}: not found");
            return;
        }

        // Choice: the files that change a record are joined by commas, in load order, and "-" stands for none; the design gives only "changed=<files>".
        call.Line($"data {id}: name={record.Name} defined={record.DefinedBy} changed={(record.ModifiedBy.Count == 0 ? GoldenSets.None : string.Join(',', record.ModifiedBy))}");
        foreach ((string field, string value) in record.Filenames.OrderBy(static entry => entry.Key, StringComparer.Ordinal)) call.Line($"data {id}: {field}={value}");

        // Choice: a line break inside a description is shown as \n, because the design asks for one line a field.
        if (record.GetString("description") is { Length: > 0 } text) call.Line($"data {id}: description={text.ReplaceLineEndings("\\n")}");
    }

    /// <summary>Choice: when the installed mods could not be read (the guard's "not enabled") the word is <c>none</c>; the design has
    /// only these three, and the <c>loaded:</c> line tells the two cases apart.</summary>
    private static string Originals(CoexistenceGuard? guard) =>
        guard is { EnabledOriginals.Count: > 0 } ? "enabled" : guard is { IdleOriginals.Count: > 0 } ? "idle" : "none";

    private static bool NoKenshiLua(GameDatabase db, string id) =>
        db.Find(id) is { } record && !record.GetString("description").Contains("KenshiLua", StringComparison.Ordinal);

    private static ReferenceValues? Entry(GameDatabase db, string id, string list, string target)
    {
        foreach (GameReference reference in db.Find(id)?.GetReferences(list) ?? [])
        {
            if (reference.TargetStringId == target) return reference.Values;
        }

        return null;
    }

    private static bool Lists(GameDatabase db, string id, string list, string target) => Entry(db, id, list, target) is not null;

    private static int? Action(GameDatabase db, string id) => db.Find(id)?.GetInt("action name");

    private static bool Dropped(GameDatabase db, string line, string effect) => db.Find(line + Cok) is not null && !Lists(db, line + Cok, "effects", effect + Cok);

    private static bool HeardByAllies(GameDatabase db, string package, string dialogue) =>
        Entry(db, package + Cok, "dialogs", dialogue + Cok) == new ReferenceValues(3, 67, 0);

    /// <summary>One of the three goals of the mod's own (F15 and F16): the player's faction lists it with the weight 1 (the second number, in
    /// hundredths), and its record has our number and stands in class 3.</summary>
    private static bool OwnGoal(GameDatabase db, string id, int number) =>
        Entry(db, "204-gamedata.base", "AI Goals", id) == new ReferenceValues(0, 100, 0)
        && db.Find(id) is { } task && task.GetInt("enum") == number && task.GetInt("classification") == 3;
}
