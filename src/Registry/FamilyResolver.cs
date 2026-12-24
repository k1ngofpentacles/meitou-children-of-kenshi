using System.Globalization;

namespace MeitouChildrenOfKenshi;

internal sealed record ResolvedFamilies(
    IReadOnlyList<FamilyEntry> Families,
    IReadOnlyDictionary<string, FileOrigin> Origins,   // by label
    int Rejected,
    IReadOnlyList<string> Lines,
    IReadOnlyList<RegistryProblem> Problems);

/// <summary>
/// The family registrations (design/registry.md 5; form, order of checks and texts of spec/families-panel.md 4.1 and 7.2). A pure
/// function over plain values.
/// </summary>
internal static class FamilyResolver
{
    private sealed class Rejection(string reason) : Exception(reason);

    /// <summary><paramref name="note"/> takes each line without its <c>[CK-StartFamilies]</c> prefix.</summary>
    internal static ResolvedFamilies Resolve(IReadOnlyList<RawSubmission> submissions, Action<string> note)
    {
        var lines = new List<string>();
        var problems = new List<RegistryProblem>();
        var families = new List<FamilyEntry>();
        var origins = new Dictionary<string, FileOrigin>(StringComparer.Ordinal);
        var used = new HashSet<string>(StringComparer.Ordinal);
        int builtins = 0, plugins = 0;

        void Say(string line)
        {
            lines.Add(line);
            note(line);
        }

        // Built-ins first; each kind is counted from 1 by itself, so an author's numbers do not move with the built-ins.
        foreach (RawSubmission submission in submissions.OrderByDescending(s => s.Origin.Builtin).ThenBy(s => s.Position))
        {
            bool builtin = submission.Origin.Builtin;
            string where = builtin
                ? "built-in family #" + (++builtins).ToString(CultureInfo.InvariantCulture)
                : "plugin submission #" + (++plugins).ToString(CultureInfo.InvariantCulture);
            try
            {
                FamilyEntry family = Read(submission.Value, builtin, used);
                families.Add(family);
                origins[family.Label] = submission.Origin;
                used.UnionWith(family.Parents);
                used.UnionWith(family.Children);
            }
            catch (Rejection e)
            {
                string line = $"rejected {where} ({Name(submission.Value)}): {e.Message}";
                problems.Add(new RegistryProblem(submission.Origin, line, true));
                Say(line);
            }
        }

        Say($"{families.Count} {(families.Count == 1 ? "family" : "families")} registered ({builtins} built-in, "
            + $"{plugins} plugin submission(s), {problems.Count} rejected)");

        return new ResolvedFamilies(families, origins, problems.Count, lines, problems);
    }

    /// <summary>The first of parent, the first of parents and kind that is neither nil nor false.</summary>
    private static string Name(object? value)
    {
        if (value is not RawTable table) return "?";

        object? first = new[] { table.Get("parent"), (table.Get("parents") as RawTable)?.At(1), table.Get("kind") }
            .FirstOrDefault(Raw.Truthy);

        return Raw.Show(first);
    }

    private static FamilyEntry Read(object? value, bool builtin, HashSet<string> used)
    {
        if (value is not RawTable table) throw new Rejection("the submission is not a table");

        object? schema = table.Get("schema");
        if (schema is not null and not 1.0) throw new Rejection($"unsupported schema {Raw.Show(schema)}");

        FamilyKind kind;
        List<string> parents, children;
        var childNames = new List<string?>();

        switch (table.Get("kind"))
        {
            case "group":
                kind = FamilyKind.Group;
                string? parent = Raw.Text(table.Get("parent")), child = Raw.Text(table.Get("child"));
                if (parent is null || child is null)
                    throw new Rejection("a group needs 'parent' and 'child' template IDs (strings)");
                (parents, children) = ([parent], [child]);
                childNames.Add(null);
                break;

            case "named":
                kind = FamilyKind.Named;
                List<object> parentList = Raw.List(table.Get("parents")), childList = Raw.List(table.Get("children"));
                if (parentList.Count is < 1 or > 2)
                    throw new Rejection("a named family needs 1 to 2 parent template IDs in 'parents'");
                if (childList.Count is < 1 or > 4)
                    throw new Rejection("a named family needs 1 to 4 child template IDs in 'children'");
                parents = Ids(parentList, "parents");
                children = Ids(childList, "children");

                var names = table.Get("childNames") as RawTable;
                for (int i = 1; i <= children.Count; i++) childNames.Add(Raw.Text(names?.At(i)));
                break;

            case var other:
                throw new Rejection($"unknown kind '{Raw.Show(other)}' (use \"group\" or \"named\")");
        }

        var own = new HashSet<string>(StringComparer.Ordinal);
        foreach (string id in parents.Concat(children))
        {
            if (!own.Add(id)) throw new Rejection($"template listed twice in this family: {id}");
            if (used.Contains(id)) throw new Rejection($"template already used by another family: {id}");
        }

        string label = $"{(kind == FamilyKind.Group ? "group" : "named")}:{parents[0]}";
        return new FamilyEntry(label, kind, builtin, parents, children, childNames);
    }

    private static List<string> Ids(List<object> list, string field) =>
        [.. list.Select((id, i) => Raw.Text(id) ?? throw new Rejection($"{field}[{i + 1}] is not a template ID string"))];
}
