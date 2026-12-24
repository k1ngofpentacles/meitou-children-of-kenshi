using Meitou.Lua;
using MoonSharp.Interpreter;

namespace MeitouChildrenOfKenshi;

/// <summary>A race or family file as the loader found it. Chunk is its name in log lines; Folder is its mod's, for <c>io.open</c>.</summary>
internal sealed record RegistryFile(FileOrigin Origin, string Chunk, string Folder, string Code);

/// <summary>The two <c>submissions</c> tables after the last file, the file behind each position, and the files that failed.</summary>
internal sealed record LuaRunResult(
    Table Races, IReadOnlyDictionary<long, FileOrigin> RaceOrigins,
    Table Families, IReadOnlyDictionary<long, FileOrigin> FamilyOrigins,
    IReadOnlyList<RegistryProblem> Failures);

/// <summary>
/// Runs race and family files in one sandbox, one after another, and keeps the shared registry tables sound between them
/// (design/registry.md 2.4 to 2.6).
/// </summary>
internal sealed class LuaRunner
{
    private const int InstructionsPerFile = 600_000;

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
        function registerHandler() event.used = true return 0 end
        function unregisterHandler() event.used = true return false end
        Events = { on = registerHandler, off = unregisterHandler }

        """;

    internal const string PreludeEnd = """

        return races, families, function()
          CKRaceRegistry, CKStartFamilyRegistry = races, families
          races.submissions, families.submissions = race_subs, family_subs
        end, event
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

                if (round.Evaluate(files[i]) is string why)
                {
                    runner.Stopped(files[i], why);
                    excluded.Add(i);
                    stopped = true;
                }
            }

            if (!stopped) return round.Result();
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

        internal Round(LuaRunner runner)
        {
            _runner = runner;
            _sandbox = new LuaSandbox("cok-registry", new LuaLimits { InstructionsPerCall = InstructionsPerFile }, seed: 1,
                print: runner.FileWrote, log: _ => { });

            var host = new PreludeHost(runner.FileWrote, () => runner._folder);
            foreach (OfferedName name in OfferedNames.All) name.Install?.Invoke(_sandbox, host);

            string names = string.Join("\n", OfferedNames.All.Select(n => n.Lua).OfType<string>());
            DynValue made = _sandbox.Load("cok-prelude", PreludeStart + names + PreludeEnd);

            if (_sandbox.Faulted || _sandbox.LastError is not null || made.Type != DataType.Tuple || made.Tuple.Length < 4)
                throw new InvalidOperationException("the registry prelude failed: " + (_sandbox.LastError ?? "no tables returned"));

            _races = made.Tuple[0].Table;
            _families = made.Tuple[1].Table;
            _restore = made.Tuple[2];
            _event = made.Tuple[3].Table;
            _raceSubs = _races.Get("submissions").Table;
            _familySubs = _families.Get("submissions").Table;
        }

        internal LuaRunResult Result() =>
            new(_raceSubs, _raceOrigins, _familySubs, _familyOrigins, _runner._failures);

        /// <summary>Null when the file ran to its end, with or without a Lua error; otherwise why it did not end.</summary>
        internal string? Evaluate(RegistryFile file)
        {
            _runner._written.Clear();
            try
            {
                return Run(file);
            }
            finally
            {
                // The file's own pcall caught an error and the file logged it: a problem of the file on every way out of it, also
                // when it registered something and also when it was stopped afterwards (design/registry.md 6.1; decision V76 c).
                // The text is the file's own line without its prefix (V77).
                string? own = _runner._written.Find(line => line.Contains("FAILED while registering", StringComparison.Ordinal));
                if (own is not null && !_runner._replaying)
                    _runner._failures.Add(new RegistryProblem(file.Origin, WithoutPrefix(own), true));
            }
        }

        private string? Run(RegistryFile file)
        {
            _runner._folder = file.Folder;
            _event.Set("used", DynValue.False);

            string? error;
            int races, families;
            try
            {
                _sandbox.Load(file.Chunk, file.Code);
                if (_sandbox.Faulted) return Fault();

                error = _sandbox.LastError;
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
            return null;
        }

        private string Fault() => StopReason(_sandbox.FaultReason, _sandbox.LastError);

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
