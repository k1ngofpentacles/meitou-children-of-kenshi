namespace MeitouChildrenOfKenshi;

/// <summary>One item of a golden set: its key in the set and its values (design/tests.md 2.5). An empty key means that the label of
/// the command is the whole key, as for a set with one value per question (<c>kin</c>, <c>reasons</c>).</summary>
public readonly record struct GoldenItem(string Key, IReadOnlyList<string> Values);

/// <summary>What makes the items of a set: the command, and the characters its words named.</summary>
public delegate IEnumerable<GoldenItem> GoldenProducer(CommandCall call, IReadOnlyList<CommandTarget> who);

/// <summary>
/// The sets <c>cok-golden</c> can print, and the lines it keeps between calls (design/tests.md 3.2: "kept for this session of the
/// game"). Each set is added by the unit that owns its values; this class is only the writer. One object for the run, held by
/// <see cref="CokHost"/>.
/// </summary>
public sealed class GoldenSets
{
    private readonly Dictionary<string, (GoldenProducer Produce, bool NeedsWorld)> _sets = new(StringComparer.Ordinal);
    private readonly Dictionary<string, List<string>> _kept = new(StringComparer.Ordinal);

    public IEnumerable<string> Names => _sets.Keys.Order(StringComparer.Ordinal);

    /// <param name="needsWorld">False for a set made from fixed tables alone: it is printed in a world that was never told ready too.</param>
    public void Add(string set, bool needsWorld, GoldenProducer produce) => _sets.Add(set, (produce, needsWorld));

    public bool Has(string set) => _sets.ContainsKey(set);

    public bool NeedsWorld(string set) => !_sets.TryGetValue(set, out var entry) || entry.NeedsWorld;

    /// <summary>A number as the golden lines write it: the registry's <c>Show</c>, 14 significant digits, as Lua's <c>%.14g</c>.</summary>
    public static string Number(double value) => Raw.Show(value);

    /// <summary>A missing value.</summary>
    public const string None = "-";

    /// <summary>The line of one item: <c>COKG|set|key|value|value...</c>.</summary>
    public static string Line(string set, string? label, GoldenItem item)
    {
        string key = label is null ? item.Key : item.Key.Length == 0 ? label : label + "/" + item.Key;
        return $"COKG|{set}|{key}|{string.Join('|', item.Values)}";
    }

    /// <summary><c>cok-golden &lt;set&gt; [&lt;who&gt; ...] [as &lt;label&gt;] [more]</c> and <c>cok-golden &lt;set&gt; forget</c>.</summary>
    public void Run(CommandCall call)
    {
        string set = call.Word(0);
        if (!_sets.TryGetValue(set, out var entry)) call.Fail($"no golden set '{set}' (sets: {string.Join(", ", Names)})");

        if (call.Count == 2 && call.Word(1) == "forget")
        {
            _kept.Remove(set);

            // Choice: the answer's text; design/tests.md 3.2 gives none for forget.
            call.Line($"golden {set}: forgotten");
            return;
        }

        // The words after the set: characters, then "as <label>", then "more".
        int end = call.Count;
        bool more = end > 1 && call.Word(end - 1) == "more";
        if (more) end--;
        string? label = null;
        if (end > 2 && call.Word(end - 2) == "as")
        {
            label = call.Word(end - 1);
            end -= 2;
        }

        var who = new List<CommandTarget>();
        for (int i = 1; i < end; i++) who.Add(call.WhoOfAll(i));

        List<string> lines = [.. entry.Produce(call, who).Select(item => Line(set, label, item))];
        if (more)
        {
            if (!_kept.TryGetValue(set, out List<string>? kept)) _kept[set] = kept = [];
            kept.AddRange(lines);
            call.Line($"golden {set}: {kept.Count} lines kept");
            return;
        }

        // Every kept line of the set, then this call's, then the count line; the kept ones are forgotten.
        if (_kept.Remove(set, out List<string>? before)) lines.InsertRange(0, before);
        foreach (string line in lines) call.Line(line);
        call.Line($"COKG|{set}|count|{lines.Count}");
    }

    internal void AddCommand(CommandTable table) =>
        table.Add(new CommandSpec("cok-golden", "cok-golden <set> [<who> ...] [as <label>] [more] | cok-golden <set> forget",
            "the recorded values of a set as COKG lines, for a comparison with a golden file; more keeps them for the next call",
            CommandClass.R, Run)
        {
            NeedsWorld = words => words.Count == 0 || NeedsWorld(words[0]),
        });
}
