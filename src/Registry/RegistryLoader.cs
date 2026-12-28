using System.Diagnostics;
using System.Globalization;
using System.Runtime.CompilerServices;
using Meitou.Content;
using Meitou.Data.Fcs;

namespace MeitouChildrenOfKenshi;

/// <summary>What the checks against the game's data ask of one record (design/registry.md 4.6): its type, and for a race whether
/// it has one sex only (<c>single gender</c>) and whether the game can carry its bodies (<c>carriable</c>).</summary>
public readonly record struct DataRecord(FcsRecordType Type, bool SingleGender, bool Carriable = true);

/// <summary>An enabled mod whose <c>scripts/init</c> is searched for race and family files.</summary>
public sealed record PluginMod(string Name, string Folder);

/// <summary>A file of another mod that the engine's Lua host would run. Place is its place among the evaluated files; when it was not
/// evaluated Place is null, and Why says it in the words that follow the file's name in the log.</summary>
internal sealed record PluginScript(string Mod, string File, int? Place, string? Why = null);

/// <summary>
/// Finds the race and family files, runs them, resolves what they registered, checks the result against the game's data and
/// publishes one <see cref="RaceRegistry"/> (design/registry.md 2.1 to 2.3, 2.8, 4.6, 9.2). One instance for the run of the game,
/// made in <c>Mod.Initialize</c> and held by the host object; the result depends on the enabled mods and their files, not on a
/// world, so every world reads the same object. Nothing of Lua stays alive after a load.
/// </summary>
public sealed class RegistryLoader
{
    /// <summary>The text both of the authors' template files have where a template id belongs (4.6).</summary>
    public const string TemplatePlaceholder = "<child template ID>";

    // 2.2, item 3: their data ships in this mod, or they are no plugins at all. Compared without regard to case, with this mod's own name.
    private static readonly string[] NeverPlugins = ["ChildrenOfKenshi", "ChildrenOfKenshi_Bloodlines", "MeitouBloodlinesPatch", "KenshiLua"];

    private static readonly string[] Registries = ["CKRaceRegistry", "CKStartFamilyRegistry"];

    private readonly string _ownName;
    private readonly string _ownFolder;
    private readonly Action<string> _log;
    private readonly Func<string, DataRecord?> _data;
    private readonly Func<IReadOnlyList<PluginMod>> _findMods;

    // The enabled mods and their folders as found at the first load; a reload uses them again (2.8).
    private IReadOnlyList<PluginMod>? _mods;
    private volatile RaceRegistry _current = RaceRegistry.Empty;
    private volatile IReadOnlyList<string> _onlyRegister = [];

    /// <param name="ownName">This mod's name in the enabled list (<c>context.Name</c>): the first part of a built-in file's name in the log.</param>
    /// <param name="ownFolder">This mod's folder, with <c>races/</c> and <c>families/</c>.</param>
    /// <param name="log">One log line, written with its own prefix (<c>[CKRace]</c>, <c>[CK-StartFamilies]</c>, <c>[cok]</c>).</param>
    /// <param name="data">A record of the loaded game data by its id; null when there is none.</param>
    /// <param name="findMods">The enabled mods on disk, in list order. Asked once, at the first load; the engine's answer is
    /// <see cref="EnabledMods"/>.</param>
    public RegistryLoader(string ownName, string ownFolder, Action<string> log, Func<string, DataRecord?> data,
        Func<IReadOnlyList<PluginMod>> findMods)
    {
        (_ownName, _ownFolder, _log, _data, _findMods) = (ownName, ownFolder, log, data, findMods);
    }

    /// <summary>The result of the last load that succeeded; <see cref="RaceRegistry.Empty"/> before the first. The object is never
    /// changed, so a reader that holds it is safe across a reload.</summary>
    public RaceRegistry Current => _current;

    /// <summary>The other mods whose scripts did nothing but register races and families at the last load that succeeded, in list order:
    /// the engine's Lua host need not run them (design/registry.md 8).</summary>
    public IReadOnlyList<string> OnlyRegister => _onlyRegister;

    /// <summary>
    /// Names those mods among the scripts that this mod replaces. The engine's Lua host then leaves them out, and with no other script mod
    /// enabled it does not start, which spares every tick its copy of the world (design/registry.md 8; answer 107). The engine reads the
    /// list once, after every code mod's <c>Initialize</c>, so only a call from there is in time.
    /// </summary>
    /// <param name="replaced">The manifest's list. Its type does not promise that it can be changed: when it cannot, only speed is lost.</param>
    public static void LeaveOut(IReadOnlyList<string> replaced, IReadOnlyList<string> names, Action<string> log)
    {
        if (names.Count == 0) return;

        if (replaced is not List<string> list)
        {
            log("[cok] registry: the engine's list of replaced scripts cannot be changed; its Lua host runs");
            return;
        }

        list.AddRange(names.Except(list, StringComparer.Ordinal).ToList());
    }

    /// <summary>
    /// The enabled mods as the engine lists them (2.2, items 1 and 2): the names of the enabled list in its order, which follows
    /// the list file of a test run, each with its folder on disk; a name that is not on disk is left out, as the engine's Lua host
    /// leaves it out.
    /// </summary>
    public static IReadOnlyList<PluginMod> EnabledMods(Action<string> log)
    {
        if (GameInstall.Locate() is not { } install)
        {
            log("[CKRace] the Kenshi folder was not found; no plugins are read");
            return [];
        }

        try
        {
            var onDisk = new Dictionary<string, ModInfo>(StringComparer.Ordinal);
            foreach (ModInfo mod in ModList.Discover(install)) onDisk[mod.Name] = mod;

            return [.. ModList.ReadEnabled(install).Where(onDisk.ContainsKey).Select(name => new PluginMod(name, onDisk[name].Folder))];
        }
        catch (Exception e)
        {
            log($"[CKRace] the mod folders could not be listed: {OneLine(e.Message)}; no plugins are read");
            return [];
        }
    }

    /// <summary>
    /// One load: at the start of the game, and again for <c>cok-races-reload</c>. It never throws: on any failure the line
    /// <c>resolve FAILED</c> is written and <see cref="Current"/> stays what it was (2.1). True when a new result was published.
    /// </summary>
    /// <param name="testFolder">For tests (2.8, 9.1): each direct subfolder is treated as one more enabled mod of that name, after
    /// the real ones, in ordinal order. It is not remembered: a load without a folder is back to the real mods.</param>
    public bool Load(string? testFolder = null)
    {
        try
        {
            if (testFolder is not null && !Directory.Exists(testFolder))
            {
                _log($"[CKRace] test folder not found: {testFolder}");
                return false;
            }

            var watch = Stopwatch.StartNew();
            _log("[CKRace] core 0.3 loaded (schema 1)");

            var unreadable = new List<RegistryProblem>();
            var scripts = new List<PluginScript>();
            List<RegistryFile> files = Find(testFolder, unreadable, scripts);
            RaceRegistry now = Resolve(files, unreadable, _current.Generation + 1, out IReadOnlyList<string?> more);
            List<string> onlyRegister = Judge(scripts, more);
            _log(string.Create(CultureInfo.InvariantCulture,
                $"[cok] registry: {now.Order.Count} race(s), {now.Families.Count} {(now.Families.Count == 1 ? "family" : "families")}, "
                + $"{files.Count} file(s) read, {files.Count(f => !f.Origin.Builtin)} of other mods, {watch.ElapsedMilliseconds} ms"));

            // Published last: if the line above cannot be written, the result that is kept is the one the log says is kept.
            _current = now;
            _onlyRegister = onlyRegister;
            return true;
        }
        catch (Exception e)
        {
            // Also a member of the engine's Lua assembly that a release took away: it throws when Resolve is first compiled.
            try
            {
                _log($"[CKRace] resolve FAILED (the previous result is kept): {OneLine(e.Message)}");
            }
            catch (Exception)
            {
                // The log itself failed (a full disk). Nothing may leave Load: the engine would refuse the mod.
            }

            return false;
        }
    }

    /// <summary>
    /// Which mods did nothing but register (design/registry.md 8): those of which every script did nothing else. One line names them all; every
    /// other mod with scripts gets a line of its own, which tells the first script that did more. A reload says it again, although the engine
    /// has read its list by then (2.8).
    /// Choice: the lines stand before the registry's last line, so that one stays the last (9.2).
    /// </summary>
    private List<string> Judge(List<PluginScript> scripts, IReadOnlyList<string?> more)
    {
        List<string> only = [], left = [];
        foreach (IGrouping<string, PluginScript> mod in scripts.GroupBy(s => s.Mod, StringComparer.Ordinal))
        {
            var first = mod.Select(s => (s.File, Why: s.Place is int place ? more[place] : s.Why)).FirstOrDefault(s => s.Why is not null);
            if (first.Why is null) only.Add(mod.Key);
            else left.Add($"[cok] registry: {mod.Key} is left to the engine's Lua host: {first.File} {OneLine(first.Why)}");
        }

        if (only.Count > 0) _log($"[cok] registry: the engine's Lua host is not needed for: {string.Join(", ", only)}");
        foreach (string line in left) _log(line);

        return only;
    }

    // ---- which files are evaluated (2.2, 2.3) -----------------------------------------------------------------------------------

    private List<RegistryFile> Find(string? testFolder, List<RegistryProblem> unreadable, List<PluginScript> scripts)
    {
        var files = new List<RegistryFile>();

        // Built-in files, always first: the races, then the families. Their order decides seq and the order of the result.
        foreach (string folder in (string[])["races", "families"])
        {
            string directory = Path.Combine(_ownFolder, folder);
            if (!Directory.Exists(directory)) continue;

            foreach (string path in LuaFiles(directory))
            {
                string name = Path.GetFileName(path);
                Take(new FileOrigin(_ownName, name, true), $"{_ownName}/{folder}/{name}", _ownFolder, path, files, unreadable, anyText: true);
            }
        }

        _mods ??= _findMods();
        IEnumerable<PluginMod> mods = _mods;
        if (testFolder is not null)
        {
            mods = mods.Concat(Directory.GetDirectories(testFolder).Order(StringComparer.Ordinal)
                .Select(folder => new PluginMod(Path.GetFileName(folder), folder)));
        }

        foreach (PluginMod mod in mods)
        {
            if (mod.Name.Equals(_ownName, StringComparison.OrdinalIgnoreCase)
                || NeverPlugins.Contains(mod.Name, StringComparer.OrdinalIgnoreCase)) continue;

            string[] paths;
            try
            {
                // A mod folder, an init folder or a file that is a link is skipped: the file set of the engine's Lua host.
                string init = Path.Combine(mod.Folder, "scripts", "init");
                if (!Directory.Exists(mod.Folder) || IsLink(mod.Folder) || !Directory.Exists(init) || IsLink(init)) continue;

                paths = [.. LuaFiles(init).Where(path => !IsLink(path))];
            }
            catch (Exception e)
            {
                _log($"[CKRace] {mod.Name}/scripts/init could not be listed: {OneLine(e.Message)}");
                scripts.Add(new PluginScript(mod.Name, "scripts/init", null, "could not be listed"));
                continue;
            }

            foreach (string path in paths)
            {
                string name = Path.GetFileName(path);
                string? why = Take(new FileOrigin(mod.Name, name, false), $"{mod.Name}/scripts/init/{name}", mod.Folder, path, files, unreadable, anyText: false);
                scripts.Add(new PluginScript(mod.Name, name, why is null ? files.Count - 1 : null, why));
            }
        }

        return files;
    }

    /// <summary>The files <c>*.lua</c> directly in a folder, by file name without regard to case: the call the engine's Lua host makes
    /// (<c>KenshiLuaHost.FindInitScripts</c>), so the same files are found.</summary>
    private static IEnumerable<string> LuaFiles(string directory) =>
        Directory.GetFiles(directory, "*.lua")
            .OrderBy(Path.GetFileName, StringComparer.OrdinalIgnoreCase);

    private static bool IsLink(string path) => (File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0;

    /// <summary>Reads one file. A plugin's is evaluated only if its text names a registry table: the file name plays no part. Null when it
    /// will be evaluated, otherwise why not.</summary>
    private string? Take(FileOrigin origin, string chunk, string modFolder, string path, List<RegistryFile> files,
        List<RegistryProblem> unreadable, bool anyText)
    {
        string text;
        try
        {
            text = File.ReadAllText(path);
        }
        catch (Exception e)
        {
            string line = $"{chunk} could not be read: {OneLine(e.Message)}";
            _log("[CKRace] " + line);
            unreadable.Add(new RegistryProblem(origin, line, true));
            return "could not be read";
        }

        if (!anyText && !Registries.Any(name => text.Contains(name, StringComparison.Ordinal))) return "names no registry";

        files.Add(new RegistryFile(origin, chunk, modFolder, text));
        return null;
    }

    // ---- run, read back, resolve, check (2.5 to 2.7, 4, 5, 4.6) -----------------------------------------------------------------

    /// <summary>Everything that touches the engine's Lua assembly stands behind this call and is never inlined into
    /// <see cref="Load"/>: a member that a release took away then throws here, inside the <c>try</c> of the load (section 8).</summary>
    [MethodImpl(MethodImplOptions.NoInlining)]
    private RaceRegistry Resolve(List<RegistryFile> files, List<RegistryProblem> unreadable, int generation, out IReadOnlyList<string?> more)
    {
        LuaRunResult run = LuaRunner.Run(files, _log);
        more = run.More;
        var dataProblems = new List<RegistryProblem>();

        // In this order (design/registry.md 4): the races with their check against the data, which is step 9 of the resolve, then
        // the families with theirs. The log shows the lines in that order.
        ResolvedRaces races = RaceResolver.Resolve(LuaReader.Read(run.Races, run.RaceOrigins), text => _log("[CKRace] " + text));
        var lines = new List<string>(races.Lines);
        CheckRaces(races, lines, dataProblems);

        ResolvedFamilies families = FamilyResolver.Resolve(LuaReader.Read(run.Families, run.FamilyOrigins),
            text => _log("[CK-StartFamilies] " + text));
        CheckFamilies(families, dataProblems);

        return new RaceRegistry(generation, races.Order, families.Families, races.Overrides, races.Rejected, races.Warnings,
            races.Missing, lines, dataProblems, [.. unreadable, .. run.Failures, .. races.Problems, .. families.Problems]);
    }

    private bool Is(string id, FcsRecordType type) => _data(id) is { } record && record.Type == type;

    /// <summary>
    /// 4.6: every id of a published race is looked up in the loaded data. A miss is a log line and an entry of the data problems;
    /// the race stays published. <c>Stops</c> says whether the miss stops something, which is what counts for the notice (V76 c).
    /// </summary>
    private void CheckRaces(ResolvedRaces races, List<string> lines, List<RegistryProblem> problems)
    {
        foreach (RaceEntry race in races.Order)
        {
            FileOrigin origin = races.Origins[race.Key];

            void Fault(string what, bool? stops, bool births = false)
            {
                string line = $"race '{race.Key}' check: {what}";
                lines.Add(line);
                _log("[CKRace] " + line);
                if (stops is bool counts) problems.Add(new RegistryProblem(origin, line, counts, FromStage2: counts && births));
            }

            // Choice: the field as the file writes it, the type in small letters ("is not a race record").
            void Miss(string field, string id, string type, bool? stops, bool births = false) =>
                Fault($"{field} '{id}' is not a {type} record in the loaded data", stops, births);

            // Nobody of a race that is not there exists, so a missing adult race stops something only for a race that swaps.
            if (!Is(race.AdultRaceId, FcsRecordType.Race)) Miss("adultRaceID", race.AdultRaceId, "race", race.Growth.SwapOnMaturity);
            if (!Is(race.ChildRaceId, FcsRecordType.Race)) Miss("childRaceID", race.ChildRaceId, "race", true);
            else if (_data(race.ChildRaceId) is { Carriable: false })
            {
                // Such a race has no infants, and that is told like a missing newborn template (V78 l; design/childhood.md 4.12 l).
                // Choice: the words of the line; and it counts for the notice only when children of this race can be born, by the rule
                // for the template, because in a race that only grows nothing is lost.
                Fault($"childRaceID '{race.ChildRaceId}' is not carriable in the loaded data: a newborn of this race is never a carried infant, "
                    + "it joins at its birth", ChildrenAreBorn(race, races.Order), births: true);
            }

            // Logged and no problem: a file may name a race of a mod the player does not have.
            foreach (string other in race.CrossWith)
            {
                if (!Is(other, FcsRecordType.Race)) Miss("crossWith", other, "race", null);
            }

            if (race.TemplateId is { } template && !Is(template, FcsRecordType.Character))
                Miss("templateID", template, "character", ChildrenAreBorn(race, races.Order), births: true);

            foreach ((string child, string adult) in race.Growth.HeadMap)
            {
                // Choice: both sides are named headMap; the id tells which side.
                if (!Is(child, FcsRecordType.Head)) Miss("headMap", child, "head", false);
                if (!Is(adult, FcsRecordType.Head)) Miss("headMap", adult, "head", false);
            }
        }
    }

    /// <summary>
    /// Whether births bring children of this race, so that a missing newborn template stops them ("When a template is needed", 4.6):
    /// (i) the race bears children of its own race: its adult race record is there, has both sexes, and the race names no
    /// offspringRace; or (ii) another race whose own adult race record is there and has both sexes names it by a valid offspringRace.
    /// Under (i) alone the placeholder of the authors' template files does not count: such a file can be a growth-only race of one
    /// sex whose author set no mark.
    /// </summary>
    private bool ChildrenAreBorn(RaceEntry race, IReadOnlyList<RaceEntry> all)
    {
        // A race with an offspringRace has no template here: its mothers bear another race's children.
        if (race.TemplateId is not { } template) return false;

        bool named = all.Any(other => other.OffspringRace == race.Key && BothSexes(other.AdultRaceId));
        bool own = BothSexes(race.AdultRaceId);

        return named || (own && template != TemplatePlaceholder);
    }

    private bool BothSexes(string adultRaceId) => _data(adultRaceId) is { Type: FcsRecordType.Race, SingleGender: false };

    /// <summary>4.6 for the families: a template that is no character. It stops something when the family has no parent or no
    /// child left; with some members missing it is a log line only.
    /// Choice: one entry for each missing template, and each entry of a family carries that family's <c>Stops</c>.</summary>
    private void CheckFamilies(ResolvedFamilies families, List<RegistryProblem> problems)
    {
        foreach (FamilyEntry family in families.Families)
        {
            List<string> parents = [.. family.Parents.Where(id => !Is(id, FcsRecordType.Character))];
            List<string> children = [.. family.Children.Where(id => !Is(id, FcsRecordType.Character))];
            bool stops = parents.Count == family.Parents.Count || children.Count == family.Children.Count;

            foreach (string id in parents.Concat(children))
            {
                string line = $"{family.Label}: check: template '{id}' is not a character in the loaded data";
                _log("[CK-StartFamilies] " + line);
                problems.Add(new RegistryProblem(families.Origins[family.Label], line, stops));
            }
        }
    }

    private static string OneLine(string text) => text.ReplaceLineEndings(" ");
}
