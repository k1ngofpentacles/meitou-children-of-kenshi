using System.Collections.Immutable;
using System.Diagnostics;
using System.Globalization;
using System.Text;
using Meitou.Content;
using Meitou.Lua;
using MoonSharp.Interpreter;

namespace MeitouChildrenOfKenshi;

/// <summary>One settings file of the originals.</summary>
/// <param name="Mod">The mod in whose folder it lies, as <c>mods.cfg</c> names it.</param>
/// <param name="Holds">Which settings of the table that have an original key are this file's.</param>
public sealed record ConfigFile(string Name, string Mod, Func<SettingInfo, bool> Holds)
{
    /// <summary>The lists of the file: the original's key, and the heading of <c>lists.txt</c> the list belongs under.</summary>
    public IReadOnlyList<(string Key, string Heading)> Lists { get; init; } = [];

    /// <summary>The settings of the file, in the order of the table of design/interface.md 3.5.</summary>
    public IEnumerable<SettingInfo> Settings => SettingsSnapshot.All.Where(info => info.OriginalKey is not null && Holds(info));
}

/// <summary>
/// The one-time import of the settings files a player has from the originals (design/interface.md 3.7; answer 80; V76 d; units 3 and
/// 11). The files are only read. With a settings page their values count at once, wait for the first frame and are then given to the
/// page, which keeps them; the file's name then goes into <c>imported.txt</c>, so that the next start leaves it alone. Without a page,
/// and with <c>cok-config-import</c>, they are entries of the overlay beside the typed values, and no mark is written. The lists of a
/// start go into the player's <c>lists.txt</c>; those of the command hold until that file is next read.
/// </summary>
public sealed class ConfigImport(SettingsStore store, ListFiles files, Action<string> log)
{
    public const string MarkFile = "imported.txt";

    /// <summary>The environment variable that names the folder of both files for a test.</summary>
    public const string FolderVariable = "MEITOU_COK_CONFIG_DIR";

    public const int MaxBytes = 256 * 1024;

    private const string StatTable = "statEnd", StatPrefix = StatTable + ".";

    /// <summary>The growth script's file: the growth time and the six values of <c>statEnd</c>.</summary>
    public static ConfigFile ChildrenOfKenshi { get; } = new("CK_Config.lua", "ChildrenOfKenshi", static info => IsGrowth(info.OriginalKey!));

    /// <summary>The Bloodlines file: every other key, and the four lists. <c>infantStage</c> is among the keys although the originals
    /// have none for the carried days: it is the name the earlier patch planned, for this file (V137).</summary>
    public static ConfigFile Bloodlines { get; } = new("BL_Config.lua", "ChildrenOfKenshi_Bloodlines", static info => !IsGrowth(info.OriginalKey!))
    {
        Lists =
        [
            ("conceptionHourlyChance", ListFile.HourlyHeading), ("fertilitySayLines", ListFile.FertilityHeading),
            ("conceptionSayLines", ListFile.ConceptionHeading), ("conceptionSayLinesExplicit", ListFile.ExplicitHeading),
        ],
    };

    /// <summary>The files that are imported. Every setting of a file named here must be on the page, which keeps its value.</summary>
    public static IReadOnlyList<ConfigFile> Files { get; } = [ChildrenOfKenshi, Bloodlines];

    private static bool IsGrowth(string key) => key == "growthDays" || key.StartsWith(StatPrefix, StringComparison.Ordinal);

    // What the first frame still has to do: give the imported values to the page, and mark these files. Null: nothing.
    private List<string>? _toMark;

    /// <summary>The player's own <c>imported.txt</c>; null where there is no data folder: then no import runs at the start.</summary>
    public string? MarkPath { get; set; }

    /// <summary>
    /// The import of a start of the game, in <c>Initialize</c> after the page and the lists. It never throws: the mod plays on with
    /// what it has.
    /// </summary>
    /// <param name="testFolder">The value of <see cref="FolderVariable"/>: both files are looked for there and nowhere else.</param>
    /// <param name="folderOf">The folder of a mod on the disk, enabled or not; null when there is none.</param>
    public void Start(string? testFolder, Func<string, string?> folderOf)
    {
        try
        {
            if (MarkPath is not { } mark) return;

            HashSet<string> done = Marked(mark);
            bool fromTest = !string.IsNullOrWhiteSpace(testFolder);
            if (fromTest) log($"config: {FolderVariable} names the folder {testFolder}");
            foreach (ConfigFile file in Files)
            {
                if (done.Contains(file.Name)) continue;

                bool finished = Take(file, fromTest ? testFolder : folderOf(file.Mod), log, atStart: true);
                if (!store.HasPage) continue;

                // Choice: a file that cannot be used waits for the first frame with its mark too, so that there is one place that marks.
                // A file whose lists could not be written gets no mark, but its values still go to the page.
                _toMark ??= [];
                if (finished) _toMark.Add(file.Name);
            }
        }
        catch (Exception e)
        {
            // Choice: also when imported.txt is there and cannot be read. An import then could undo what the player set back since.
            log($"config: the import failed: {e.GetType().Name}: {e.Message.ReplaceLineEndings(" ")}");
        }
    }

    /// <summary>The frame callback's part: the first frame gives the imported values to the page and marks the files. The engine
    /// keeps a setting only through an event it subscribes to after every mod has started, so <c>Initialize</c> is too early.</summary>
    public void OnFrame()
    {
        if (_toMark is not { } names) return;

        // Taken off first: a throw below is told once and not in every frame. The values stay in force, and the next start tries again.
        _toMark = null;
        // Choice: the line of a value that is left alone; the design gives the rule and no words.
        foreach (string property in store.KeepImported())
            log($"config: {SettingsSnapshot.Find(property)?.OriginalKey ?? property} left alone: changed on the settings page");

        if (MarkPath is not { } mark || names.Count == 0) return;

        HashSet<string> done = Marked(mark);
        Directory.CreateDirectory(Path.GetDirectoryName(mark)!);
        File.WriteAllLines(mark, done.Union(names));
    }

    /// <summary><c>cok-config-import &lt;folder&gt;</c>: the files of that folder into the overlay, no mark and no saved value.</summary>
    public void ReadFolder(string folder, Action<string> say)
    {
        foreach (ConfigFile file in Files) Take(file, folder, say, atStart: false);
    }

    private static HashSet<string> Marked(string path) =>
        File.Exists(path) ? File.ReadAllLines(path).Select(static line => line.Trim()).Where(static line => line.Length > 0).ToHashSet(StringComparer.Ordinal) : [];

    /// <summary>Reads one file and takes over what it changes. True when the file is done with, read or unusable; false when it was
    /// not there, or its lists could not be written, so that a later start tries again.</summary>
    internal bool Take(ConfigFile file, string? folder, Action<string> say, bool atStart)
    {
        string? path = folder is null ? null : Path.Combine(folder, file.Name);
        if (path is null || !File.Exists(path))
        {
            say($"config: {file.Name} not found");
            return false;
        }

        say($"config: {path}");
        string text;
        try
        {
            using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            if (stream.Length > MaxBytes) return Unusable($"it is larger than {MaxBytes / 1024} KB");

            using var reader = new StreamReader(stream);
            text = reader.ReadToEnd();
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            // Choice: a file that is there and cannot be opened now is not done with, as one that is not found.
            say($"config: {file.Name} could not be opened: {e.Message.ReplaceLineEndings(" ")}");
            return false;
        }

        if (Evaluate(file.Name, text, out string fault) is not { } table) return Unusable(fault);

        var values = new List<(SettingInfo Info, object Value)>();
        var known = new HashSet<string>(StringComparer.Ordinal);
        int atDefault = 0, refused = 0, alreadySet = 0;
        Table? stats = null;
        foreach (SettingInfo info in file.Settings)
        {
            string key = info.OriginalKey!;
            DynValue? value;
            if (key.StartsWith(StatPrefix, StringComparison.Ordinal))
            {
                if (known.Add(StatTable)) stats = Stats();
                value = stats?.RawGet(key[StatPrefix.Length..]);
            }
            else
            {
                value = table.RawGet(key);
            }

            known.Add(key);
            if (value is null || value.IsNil()) continue;

            if (Read(info, value, out string why) is not { } given)
            {
                Refuse(key, why);
                continue;
            }

            // A value that was typed or imported counts now: the later one replaces it, whatever the default and the page say (V76 d).
            if (!store.Has(info.Property))
            {
                if (IsDefault(info, given))
                {
                    atDefault++;
                    continue;
                }

                if (!store.PageAtDefault(info.Property))
                {
                    alreadySet++;
                    continue;
                }
            }

            object taken = SettingsSnapshot.Convert(info, given);
            values.Add((info, taken));
            bool moved = given is double from && Math.Abs(from - System.Convert.ToDouble(taken, CultureInfo.InvariantCulture)) > Same;
            say($"config: {key} = {Show(given)}{(moved ? " set to " + Show(taken) : "")}");
        }

        var lists = new Dictionary<string, object>(StringComparer.Ordinal);
        foreach ((string key, string heading) in file.Lists)
        {
            known.Add(key);
            DynValue? value = table.RawGet(key);
            if (value is null || value.IsNil()) continue;

            if (ReadList(heading, value, out string why) is not { } list)
            {
                Refuse(key, why);
                continue;
            }

            // Choice: the command, whose lists replace what is in force, takes the shipped list over another one; it is the rule that
            // V76 d gives for a value that was typed or imported before. A start compares with the player's own file further down.
            if (ListFile.Same(list, ListFile.Shipped(heading)) && (atStart || store.Lists.Of(heading) is not { } now || ListFile.Same(now, list))) atDefault++;
            else lists.Add(heading, list);
        }

        bool written = true;
        if (lists.Count > 0)
        {
            if (atStart)
            {
                // Choice: a lists.txt that cannot be written: the lists hold for this run all the same, and the next start tries again.
                IReadOnlySet<string>? own = files.Import(lists, say);
                written = own is not null;
                foreach (string heading in own ?? ImmutableHashSet<string>.Empty)
                {
                    lists.Remove(heading);
                    alreadySet++;
                }
            }

            // Choice: the line of a list gives its length and not its entries, which can be fifty lines.
            foreach ((string key, string heading) in file.Lists)
            {
                if (lists.TryGetValue(heading, out object? list)) say($"config: {key} = {(list is ImmutableArray<double> chances ? $"{chances.Length} numbers" : $"{((ImmutableArray<string>)list).Length} lines")}");
            }

            if (lists.Count > 0) store.SetLists(lists.Aggregate(store.Lists, static (reading, entry) => reading.With(entry.Key, entry.Value)));
        }

        // Choice: the line of an unknown key; a name inside statEnd is written as the keys of the table are, statEnd.<name>.
        foreach (string key in Unknown(table, "", known).Concat(stats is null ? [] : Unknown(stats, StatPrefix, known)))
            say($"config: unknown key '{key}' ignored");

        if (atStart && store.HasPage) store.LayImported(values);
        else foreach ((SettingInfo info, object value) in values) store.Lay(info, value);

        say($"config: {file.Name} done, {values.Count + lists.Count} taken, {atDefault} at default, {refused} refused, {alreadySet} already set");
        return written;

        // Choice: the words of this line.
        bool Unusable(string reason)
        {
            say($"config: {file.Name} cannot be used: {reason}");
            return true;
        }

        Table? Stats()
        {
            DynValue? value = table.RawGet(StatTable);
            if (value is null || value.IsNil()) return null;
            if (value.Type == DataType.Table) return value.Table;

            Refuse(StatTable, "must be a table");
            return null;
        }

        void Refuse(string key, string why)
        {
            refused++;
            say($"config: {key} ignored: {why}");
        }
    }

    /// <summary>Runs the file in a sandbox of its own, which has no file, system or debug library and an instruction budget. Null
    /// with the reason when it fails or gives no table.</summary>
    private static Table? Evaluate(string name, string text, out string fault)
    {
        // What the file prints is dropped: the originals gave it no print at all.
        var sandbox = new LuaSandbox(name, new LuaLimits(), 0, static _ => { }, static _ => { });
        DynValue result = sandbox.Load(name, text).ToScalar();
        fault = sandbox.LastError?.ReplaceLineEndings(" ") ?? (result.Type == DataType.Table ? "" : $"it returned {result.Type.ToLuaTypeString()} and not a table");
        return fault.Length == 0 ? result.Table : null;
    }

    // "Equal to the default (within 1e-9)" (3.7, step 6), and the same for "changes the number".
    private const double Same = 1e-9;

    private static bool IsDefault(SettingInfo info, object given) =>
        given is double number ? Math.Abs(number - System.Convert.ToDouble(info.Default, CultureInfo.InvariantCulture)) <= Same : Equals(given, info.Default);

    /// <summary>
    /// The originals' own check of a value (the column "Range" of 3.5): a number as it stands in the file, a switch, or a name of
    /// <see cref="Curve"/>. Null with the reason, in the words of Bloodlines, when it is not valid.
    /// </summary>
    internal static object? Read(SettingInfo info, DynValue value, out string why)
    {
        why = "";
        switch (info.Kind)
        {
            case SettingKind.Switch:
                if (value.Type == DataType.Boolean) return value.Boolean;
                // The one flag among the switches: the original also takes 0 and 1.
                bool flag = info.Property == nameof(SettingsSnapshot.BloodlineButton);
                if (flag && value.Type == DataType.Number && value.Number is 0 or 1) return value.Number == 1;

                why = flag ? "must be 1 or 0" : "must be true or false";
                return null;
            case SettingKind.Choice:
                Curve? curve = value.Type != DataType.String ? null : value.String switch
                {
                    "linear" => Curve.Linear,
                    "smoothstep" => Curve.Smoothstep,
                    "easeOutQuad" => Curve.EaseOutQuad,
                    _ => null,
                };
                why = curve is null ? "must be one of: linear, smoothstep, easeOutQuad" : "";
                return curve;
            default:
                double number = value.Type == DataType.Number ? value.Number : double.NaN;

                // Two ends of the sliders are moved in, because a slider has no open end: where the original says "above 0" it starts
                // at 0.01, and where it says "below 1" it ends at 0.99.
                bool above = info.Min == 0.01, below = info.Max == 0.99;
                why = double.IsNaN(number) ? "must be a number"
                    : above && number <= 0 ? "must be above 0"
                    : !above && number < info.Min ? $"must be at least {Show(info.Min)}"
                    : below && number >= 1 ? "must be below 1"
                    : !below && number > info.Max ? $"must be at most {Show(info.Max)}"
                    : "";
                return why.Length == 0 ? number : null;
        }
    }

    /// <summary>
    /// The originals' own check of a list, in the words of Bloodlines: 1 to 48 numbers from 0 to 1, or 0 to 50 texts. One bad entry
    /// refuses the whole list. Null with the reason when it is not valid.
    /// </summary>
    internal static object? ReadList(string heading, DynValue value, out string why)
    {
        bool numbers = heading == ListFile.HourlyHeading;
        (int least, int most) = numbers ? (1, ListFile.MaxChances) : (0, ListFile.MaxLines);
        why = "";
        if (value.Type != DataType.Table)
        {
            why = numbers ? "must be a list of numbers in { }" : "must be a list of text lines in { }, each line in double quotes";
            return null;
        }

        Table table = value.Table;
        int count = table.Length;
        if (count < least || count > most || table.Pairs.Count(static pair => !pair.Value.IsNil()) != count)
        {
            why = $"must be a list of {least} to {most} {(numbers ? "numbers" : "text lines")}";
            return null;
        }

        DynValue[] entries = [.. Enumerable.Range(1, count).Select(table.RawGet)];
        for (int i = 0; why.Length == 0 && i < count; i++)
        {
            DynValue entry = entries[i];
            if (numbers)
            {
                if (entry.Type != DataType.Number || !(entry.Number is >= 0 and <= 1)) why = $"entry {i + 1} must be a number from 0 to 1";
            }
            else if (entry.Type != DataType.String || string.IsNullOrWhiteSpace(entry.String)) why = $"line {i + 1} must be some text in double quotes";
            else if (Encoding.UTF8.GetByteCount(entry.String) > ListFile.MaxLineBytes) why = $"line {i + 1} is too long (at most {ListFile.MaxLineBytes} characters)";
            else if (entry.String.Any(char.IsControl)) why = $"line {i + 1} must not contain a line break or control character";
        }

        if (why.Length > 0) return null;
        if (numbers) return entries.Select(static entry => entry.Number).ToImmutableArray();

        // Choice: without the blanks at its ends, as lists.txt, where the line is kept, is read.
        return entries.Select(static entry => entry.String.Trim()).ToImmutableArray();
    }

    private static IEnumerable<string> Unknown(Table table, string prefix, HashSet<string> known)
    {
        foreach (TablePair pair in table.Pairs)
        {
            string key = prefix + (pair.Key.Type == DataType.String ? pair.Key.String : pair.Key.ToPrintString());
            if (pair.Key.Type != DataType.String || !known.Contains(key)) yield return key.ReplaceLineEndings(" ");
        }
    }

    private static string Show(object value) => value switch
    {
        double number => number.ToString("R", CultureInfo.InvariantCulture),
        bool on => on ? "true" : "false",
        _ => System.Convert.ToString(value, CultureInfo.InvariantCulture) ?? "",
    };

    /// <summary>Where the mods lie on the disk, as <see cref="Start"/> asks for them: listed at the first question and once, because
    /// it reads every folder of the Workshop. The line tells how long it took (design/interface.md 7 asks for it).</summary>
    public static Func<string, string?> OnDisk(Action<string> log)
    {
        List<ModInfo>? mods = null;
        return name =>
        {
            if (mods is null)
            {
                var watch = Stopwatch.StartNew();
                mods = GameInstall.Locate() is { } install ? ModList.Discover(install, null) : [];
                log($"config: {mods.Count} mods on the disk, listed in {watch.ElapsedMilliseconds} ms");
            }

            return mods.Find(mod => mod.Name == name)?.Folder;
        };
    }
}
