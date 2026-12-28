using Meitou.Lua;
using MoonSharp.Interpreter;

namespace MeitouChildrenOfKenshi;

/// <summary>A race or family file as the loader found it. Chunk is its name in log lines; Folder is its mod's, for <c>io.open</c>.</summary>
internal sealed record RegistryFile(FileOrigin Origin, string Chunk, string Folder, string Code);

/// <summary>The two <c>submissions</c> tables after the last file, the file behind each position, and the files that failed. More has
/// one entry for each file, in the order they were given: null when it did nothing but register, otherwise what else it did, in the
/// words that follow its name in the log (design/registry.md 8).</summary>
internal sealed record LuaRunResult(
    Table Races, IReadOnlyDictionary<long, FileOrigin> RaceOrigins,
    Table Families, IReadOnlyDictionary<long, FileOrigin> FamilyOrigins,
    IReadOnlyList<RegistryProblem> Failures, IReadOnlyList<string?> More);

/// <summary>
/// Runs race and family files in one sandbox, one after another, and keeps the shared registry tables sound between them
/// (design/registry.md 2.4 to 2.6).
/// </summary>
internal sealed class LuaRunner
{
    private const int InstructionsPerFile = 600_000;

    /// <summary>The two globals a race or family file is there to fill: a read or a set of one is registering.</summary>
    private static readonly string[] Registries = ["CKRaceRegistry", "CKStartFamilyRegistry"];

    /// <summary>With one of these a read could pass the notes of the prelude unseen (design/registry.md 8, condition 5). The first three
    /// are noted names too, because their text need not stand in the file (V227, point 9); <c>_ENV</c> can only be written.</summary>
    private static readonly string[] PastTheNotes = ["rawget", "setmetatable", "getmetatable", "_ENV"];

    /// <summary>
    /// The first line makes <c>_G</c> and the plain globals one table. From Meitou 0.47 the sandbox keeps them apart: a plain global is
    /// not seen through <c>_G</c>, and the race files look for the registry there, so without the line no race registers. Before 0.47
    /// the two are the same table and the line changes nothing.
    /// </summary>
    internal const string PreludeStart = """
        _G = _ENV
        local races    = { count = 0, submissions = {} }
        local families = { count = 0, submissions = {} }
        local race_subs, family_subs = races.submissions, families.submissions
        CKRaceRegistry, CKStartFamilyRegistry = races, families
        local event = { used = false }
        local noted = {}
        local function note(what) noted[#noted + 1] = what end
        function registerHandler() event.used = true note("uses an event function") return 0 end
        function unregisterHandler() event.used = true note("uses an event function") return false end
        Events = { on = registerHandler, off = unregisterHandler }
        local more, more_kl = {}, {}

        """;

    /// <summary>
    /// The notes by which the loader sees that a file does more than register (design/registry.md 2.4 and 8; V227). The names that count
    /// as more are taken out of the tables a file sees (<see cref="OfferedNames.Withheld"/>): a read of one misses, is noted, and gets its
    /// value all the same. A set of a name that is not there is noted too, and the name then stands in the table, so the file reads its own
    /// names at no cost. <see cref="Round.TakeOut"/> does the rest after each file.
    /// Choice: walking through one of these tables with pairs or next is noted as well, because it reads names without missing one; it gets
    /// everything a read would get.
    /// </summary>
    internal const string PreludeEnd = """

        local raw_next, raw_set, set_meta, to_text = next, rawset, setmetatable, tostring
        more.rawget, more.rawset, more.setmetatable, more.getmetatable = rawget, rawset, setmetatable, getmetatable
        rawget, rawset, setmetatable, getmetatable = nil

        local watched = {}
        local function all_of(t)
          local all = {}
          for name, value in raw_next, t do all[name] = value end
          for name, value in raw_next, watched[t].offered do all[name] = value end
          note("goes through " .. watched[t].label)
          return all
        end
        function next(t, key)
          if watched[t] then t = all_of(t) end
          return raw_next(t, key)
        end
        local function watch(t, label, offered)
          local prefix = label == "_G" and "" or label .. "."
          watched[t] = { label = label, prefix = prefix, offered = offered }
          local function counts(name)
            return prefix ~= "" or name ~= "CKRaceRegistry" and name ~= "CKStartFamilyRegistry"
          end
          set_meta(t, {
            __index = function(_, name)
              if counts(name) then note("uses " .. prefix .. to_text(name)) end
              return offered[name]
            end,
            __newindex = function(_, name, value)
              if counts(name) then note("sets " .. prefix .. to_text(name)) end
              offered[name] = nil
              raw_set(t, name, value)
            end,
            __pairs = function() return raw_next, all_of(t) end
          })
        end
        watch(Events, "Events", {}) watch(KenshiLua, "KenshiLua", more_kl) watch(_G, "_G", more)

        return races, families, function()
          CKRaceRegistry, CKStartFamilyRegistry = races, families
          races.submissions, families.submissions = race_subs, family_subs
        end, event, noted, watched
        """;

    private readonly Action<string> _log;
    private readonly List<RegistryProblem> _failures = [];

    /// <summary>The lines the file being run wrote itself, through <c>print</c> or <c>KenshiLua.log</c>.</summary>
    private readonly List<string> _written = [];

    /// <summary>True while a file that has run before is run again: nothing is logged then.</summary>
    private bool _replaying;

    /// <summary>The folder <c>io.open</c> may read now.</summary>
    private string? _folder;

    private LuaRunner(Action<string> log) => _log = log;

    /// <summary>
    /// A file that does not end leaves its sandbox unusable: it is left out, and the files before it run again in a new one.
    /// Each round leaves out one more file, so this ends.
    /// </summary>
    internal static LuaRunResult Run(IReadOnlyList<RegistryFile> files, Action<string> log)
    {
        var runner = new LuaRunner(log);
        var excluded = new HashSet<int>();
        var more = new string?[files.Count];
        int reached = -1;

        while (true)
        {
            var round = new Round(runner);
            bool stopped = false;

            for (int i = 0; i < files.Count && !stopped; i++)
            {
                if (excluded.Contains(i)) continue;

                runner._replaying = i <= reached;
                reached = Math.Max(reached, i);

                if (round.Evaluate(files[i], out more[i]) is string why)
                {
                    runner.Stopped(files[i], why);
                    more[i] = "was stopped";
                    excluded.Add(i);
                    stopped = true;
                }
            }

            if (!stopped) return round.Result(more);
        }
    }

    /// <summary>Choice: logged and listed in a replay too, although design/registry.md 2.6 says nothing is logged during one. A file
    /// that stops only there is left out just the same, and would otherwise vanish without a word.</summary>
    private void Stopped(RegistryFile file, string why)
    {
        string text = $"{file.Chunk} was stopped: {why}; nothing it registered is used";
        _log("[CKRace] " + text);
        _failures.Add(new RegistryProblem(file.Origin, text, true));
    }

    /// <summary>Why a file did not end (design/registry.md 2.6). From Meitou 0.47 a full stack is a fault of the sandbox too and no
    /// longer an exception; LastError then has the text the exception had, so the line in the log is the same on both.</summary>
    internal static string StopReason(string? faultReason, string? lastError) => faultReason == "budget"
        ? $"it ran longer than allowed ({InstructionsPerFile} instructions)"
        : lastError ?? "the shared registry could not be read back";

    private void Say(string text)
    {
        if (!_replaying) _log(text);
    }

    private void FileWrote(string text)
    {
        _written.Add(text);
        Say(text);
    }

    /// <summary>One sandbox with the prelude in it, and what the files run in it have registered.</summary>
    private sealed class Round
    {
        private readonly LuaRunner _runner;
        private readonly LuaSandbox _sandbox;
        private readonly Table _races, _families, _raceSubs, _familySubs, _event;
        private readonly DynValue _restore;
        private readonly SortedDictionary<long, FileOrigin> _raceOrigins = [], _familyOrigins = [];

        // The notes of the prelude and how many of them are read, the tables it watches, and the table of string functions, which all mods
        // of the engine's Lua host share, as it was after the last file.
        private readonly Table _noted, _globals, _strings;
        private readonly List<Watched> _watched;
        private Dictionary<DynValue, DynValue> _stringsWere;
        private int _notesRead;

        /// <summary>A table whose reads and sets the prelude notes. Own is what it has held since the prelude; whatever else a file can
        /// read through it stands in Offered.</summary>
        private sealed record Watched(Table Names, string Prefix, Table Offered, Dictionary<DynValue, DynValue> Own);

        internal Round(LuaRunner runner)
        {
            _runner = runner;
            _sandbox = new LuaSandbox("cok-registry", new LuaLimits { InstructionsPerCall = InstructionsPerFile }, seed: 1,
                print: runner.FileWrote, log: _ => { });

            var host = new PreludeHost(runner.FileWrote, () => runner._folder);
            foreach (OfferedName name in OfferedNames.All) name.Install?.Invoke(_sandbox, host);

            string names = string.Join("\n", OfferedNames.All.Select(n => n.Lua).OfType<string>());
            DynValue made = _sandbox.Load("cok-prelude", PreludeStart + names + "\n" + OfferedNames.Withheld + PreludeEnd);

            if (_sandbox.Faulted || _sandbox.LastError is not null || made.Type != DataType.Tuple || made.Tuple.Length < 6)
                throw new InvalidOperationException("the registry prelude failed: " + (_sandbox.LastError ?? "no tables returned"));

            _races = made.Tuple[0].Table;
            _families = made.Tuple[1].Table;
            _restore = made.Tuple[2];
            _event = made.Tuple[3].Table;
            _raceSubs = _races.Get("submissions").Table;
            _familySubs = _families.Get("submissions").Table;

            _noted = made.Tuple[4].Table;
            _watched = [.. made.Tuple[5].Table.Pairs.Select(p => new Watched(p.Key.Table, p.Value.Table.Get("prefix").String,
                p.Value.Table.Get("offered").Table, Held(p.Key.Table)))];
            _globals = _watched.Single(w => w.Prefix.Length == 0).Names;
            _strings = _globals.Get("string").Table;
            _stringsWere = Held(_strings);
        }

        internal LuaRunResult Result(IReadOnlyList<string?> more) =>
            new(_raceSubs, _raceOrigins, _familySubs, _familyOrigins, _runner._failures, more);

        /// <summary>Null when the file ran to its end, with or without a Lua error; otherwise why it did not end.</summary>
        /// <param name="more">Null when the file did nothing but register; otherwise what else it did.</param>
        internal string? Evaluate(RegistryFile file, out string? more)
        {
            more = null;
            _runner._written.Clear();
            try
            {
                return Run(file, ref more);
            }
            finally
            {
                // The file's own pcall caught an error and the file logged it: a problem of the file on every way out of it, also
                // when it registered something and also when it was stopped afterwards (design/registry.md 6.1; decision V76 c).
                // The text is the file's own line without its prefix (V77).
                if (OwnError() is { } own && !_runner._replaying)
                    _runner._failures.Add(new RegistryProblem(file.Origin, WithoutPrefix(own), true));
            }
        }

        private string? OwnError() =>
            _runner._written.Find(line => line.Contains("FAILED while registering", StringComparison.Ordinal));

        private string? Run(RegistryFile file, ref string? more)
        {
            _runner._folder = file.Folder;
            _event.Set("used", DynValue.False);

            string? error, noted;
            int races, families;
            try
            {
                _sandbox.Load(file.Chunk, file.Code);
                if (_sandbox.Faulted) return Fault();

                error = _sandbox.LastError;
                noted = Noted();
                if (Settle(file) is string why) return why;

                races = Note(_raceSubs, _raceOrigins, file.Origin);
                families = Note(_familySubs, _familyOrigins, file.Origin);
            }
            catch (Exception e)
            {
                // Not a Lua error and not the budget: MoonSharp's own stack running full, for one (before Meitou 0.47; see StopReason).
                return e.Message;
            }

            Report(file, error, races, families);
            more = More(file.Code, error is not null || OwnError() is not null, races + families > 0, noted);
            return null;
        }

        private string Fault() => StopReason(_sandbox.FaultReason, _sandbox.LastError);

        /// <summary>
        /// The five conditions of design/registry.md 8 for one file, in their order: null when it did nothing but register.
        /// Choice: an error that the file's own pcall caught and the file logged counts as an error, also when it had registered something.
        /// Choice: the words; only the first thing found is told.
        /// </summary>
        private static string? More(string code, bool failed, bool registered, string? noted)
        {
            if (failed) return "has an error";
            if (!registered) return "registered nothing";
            if (noted is not null) return noted;

            return PastTheNotes.FirstOrDefault(word => code.Contains(word, StringComparison.Ordinal)) is { } found
                ? $"contains the text {found}"
                : null;
        }

        /// <summary>What the file did beside registering, null for nothing: the notes the prelude made while it ran, and what it left in
        /// the tables. Every step is done for every file, because each also keeps the file's doings from counting for the next one.</summary>
        private string? Noted()
        {
            List<string> found = [];
            while (_notesRead < _noted.Length) found.Add(_noted.Get(++_notesRead).String);
            foreach (Watched table in _watched) found.AddRange(TakeOut(table));

            Dictionary<DynValue, DynValue> strings = Held(_strings);
            bool same = strings.Count == _stringsWere.Count
                && strings.All(p => _stringsWere.TryGetValue(p.Key, out DynValue? was) && was.Equals(p.Value));
            _stringsWere = strings;
            if (!same) found.Add("changes the table string");
            if (RegistryHoldsFunction()) found.Add("ends with a function in a registry");

            return found.FirstOrDefault();
        }

        /// <summary>
        /// Takes what the file set out of a watched table and gives a note for each name. From then on a read of the name misses the table,
        /// so it is noted for whichever file reads it, and still gets the value (V227, point 8).
        /// Choice: a name that was there before the file, a library's or the prelude's, is only found here, by what it holds in the end: the
        /// table is asked at no cost while the file runs, and a name that the file has put back leaves nothing for another mod.
        /// </summary>
        private static List<string> TakeOut(Watched table)
        {
            List<string> notes = [];
            foreach (DynValue name in table.Names.Pairs.Select(p => p.Key).Union(table.Own.Keys).ToList())
            {
                DynValue now = table.Names.RawGet(name) ?? DynValue.Nil;
                bool registry = table.Prefix.Length == 0 && name.Type == DataType.String && Registries.Contains(name.String);
                if (registry || now.Equals(table.Own.GetValueOrDefault(name, DynValue.Nil))) continue;

                notes.Add($"sets {table.Prefix}{name.ToPrintString()}");
                table.Offered.Set(name, now);
                table.Names.Set(name, DynValue.Nil);
                table.Own.Remove(name);
            }

            return notes;
        }

        private static Dictionary<DynValue, DynValue> Held(Table table) =>
            table.Pairs.Where(p => p.Value.IsNotNil()).ToDictionary(p => p.Key, p => p.Value);

        /// <summary>
        /// Whether a function can be reached from the registries, or from what the file put in their place.
        /// Choice: that counts as more. The registries are globals that every mod sees, so another mod can call the function, as it can
        /// call one that stands under a global name of its own (V227, point 7). It counts for the files after that one too: they lose
        /// nothing by it, because the mod that left the function keeps the engine's Lua host running anyway.
        /// </summary>
        private bool RegistryHoldsFunction()
        {
            var walked = new HashSet<Table>(ReferenceEqualityComparer.Instance);
            var open = new Stack<DynValue>([DynValue.NewTable(_races), DynValue.NewTable(_families), .. Registries.Select(_globals.Get)]);

            while (open.TryPop(out DynValue? value))
            {
                if (value.Type is DataType.Function or DataType.ClrFunction or DataType.Thread) return true;
                if (value.Type != DataType.Table || !walked.Add(value.Table)) continue;

                foreach (TablePair pair in value.Table.Pairs)
                {
                    open.Push(pair.Key);
                    open.Push(pair.Value);
                }
            }

            return false;
        }

        /// <summary>Makes the registry tables sound again after a file, so that one file cannot harm the next.</summary>
        private string? Settle(RegistryFile file)
        {
            DynValue globals = _sandbox.Eval("return CKRaceRegistry, CKStartFamilyRegistry");
            if (_sandbox.Faulted || _sandbox.LastError is not null) return Fault();

            DynValue[] values = globals.Type == DataType.Tuple ? globals.Tuple : [globals];
            bool replaced = Adopt(values[0], _races, _raceSubs, renumber: true);
            if (values.Length > 1) replaced |= Adopt(values[1], _families, _familySubs, renumber: false);
            if (replaced)
                _runner.Say($"[CKRace] {file.Chunk} replaced the shared registry; its entries were added to the shared one");

            _sandbox.Call(_restore);
            if (_sandbox.Faulted || _sandbox.LastError is not null) return Fault();

            SetCount(_races, _raceSubs);
            SetCount(_families, _familySubs);
            return null;
        }

        /// <summary>Appends the entries of a table that a file put in the place of the shared one. True when it had done so.</summary>
        private static bool Adopt(DynValue global, Table own, Table ownSubs, bool renumber)
        {
            if (global.Type != DataType.Table) return false;

            DynValue submissions = global.Table.Get("submissions");
            bool otherList = submissions.Type == DataType.Table && !ReferenceEquals(submissions.Table, ownSubs);
            if (ReferenceEquals(global.Table, own) && !otherList) return false;

            if (otherList)
            {
                var held = new HashSet<Table>(ownSubs.Pairs.Where(p => p.Value.Type == DataType.Table).Select(p => p.Value.Table),
                    ReferenceEqualityComparer.Instance);
                long position = Positions(ownSubs).LastOrDefault();

                foreach (long key in Positions(submissions.Table))
                {
                    DynValue entry = submissions.Table.Get((double)key);
                    if (entry.Type == DataType.Table && !held.Add(entry.Table)) continue;

                    position++;
                    ownSubs.Set((double)position, entry);
                    if (renumber && entry.Type == DataType.Table) entry.Table.Set("seq", DynValue.NewNumber(position));
                }
            }

            return true;
        }

        /// <summary>The positive whole-number keys that hold a value, ascending.</summary>
        private static List<long> Positions(Table table)
        {
            List<long> positions = [.. table.Pairs
                .Where(p => p.Key.Type == DataType.Number && p.Value.IsNotNil()
                    && p.Key.Number >= 1 && p.Key.Number <= 1e15 && Math.Floor(p.Key.Number) == p.Key.Number)
                .Select(p => (long)p.Key.Number)];
            positions.Sort();
            return positions;
        }

        private static void SetCount(Table registry, Table submissions) =>
            registry.Set("count", DynValue.NewNumber(Positions(submissions).LastOrDefault()));

        /// <summary>Gives the new positions this file as their origin and returns how many there are.</summary>
        private static int Note(Table submissions, SortedDictionary<long, FileOrigin> origins, FileOrigin origin)
        {
            List<long> positions = Positions(submissions);
            foreach (long gone in origins.Keys.Except(positions).ToList()) origins.Remove(gone);

            int added = 0;
            foreach (long position in positions)
            {
                if (origins.TryAdd(position, origin)) added++;
            }

            return added;
        }

        private void Report(RegistryFile file, string? error, int races, int families)
        {
            if (error is not null) Problem(file, $"{file.Chunk} FAILED: {error}", "[CKRace] ");


            if (races == 0 && families == 0 && error is null)
            {
                string waits = _event.Get("used").CastToBool()
                    ? "; it waits for a game event, and races registered from an event are not read"
                    : "";
                _runner.Say($"[CKRace] {file.Chunk} names a registry but registered nothing{waits}");
                return;
            }

            _runner.Say($"[CKRace] read {file.Chunk}: {races} race(s), {families} family submission(s)");
        }

        private void Problem(RegistryFile file, string text, string prefix)
        {
            _runner.Say(prefix + text);
            if (!_runner._replaying) _runner._failures.Add(new RegistryProblem(file.Origin, text, true));
        }

        private static string WithoutPrefix(string line)
        {
            foreach (string prefix in (string[])["[CKRace] ", "[CK-StartFamilies] "])
            {
                if (line.StartsWith(prefix, StringComparison.Ordinal)) return line[prefix.Length..];
            }

            return line;
        }
    }
}
