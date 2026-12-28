namespace MeitouChildrenOfKenshi;

/// <summary>
/// Who is related to whom (design/state.md 6.4; answer 115). In play: relatives have no child together. The original keeps a copy of
/// a child's ancestors, made when its parents are set, and asks whether two copies share a name; here the living table is walked, so
/// parents who are set later count for the children already born. A pure walk over what it is handed: it changes nothing.
/// </summary>
public static class Kinship
{
    /// <summary>The original's own depth, and the largest the setting allows: "above 4 nothing is recorded for imported people".</summary>
    public const int MaxGenerations = 4;

    /// <summary>
    /// The person itself at 0 and everyone up to <paramref name="depth"/> steps above, each at the smallest depth it is reached at:
    /// through <c>Father</c> and <c>Mother</c>, and through <c>Known</c>, the ancestors read from an old save, which stand at depths
    /// of their own. Every id is replaced by its alias first. Somebody without a person is a founder: only itself.
    /// </summary>
    public static Dictionary<PersonId, int> Ancestors(PersonId id, int depth, Func<PersonId, PersonId> resolve, Func<PersonId, Person?> find)
    {
        var found = new Dictionary<PersonId, int>();
        int last = Math.Max(depth, 0);

        // A level for each depth and not one queue: an entry of Known can lie several steps up, so a queue would take somebody at a
        // depth that a chain of parents undercuts later.
        var levels = new List<PersonId>[last + 1];
        for (int i = 0; i <= last; i++) levels[i] = [];
        levels[0].Add(resolve(id));
        for (int at = 0; at <= last; at++)
        {
            foreach (PersonId here in levels[at])
            {
                if (!found.TryAdd(here, at) || at == last || find(here) is not { } person) continue;

                if (person.Father is PersonId father) levels[at + 1].Add(resolve(father));
                if (person.Mother is PersonId mother) levels[at + 1].Add(resolve(mother));
                foreach ((PersonId known, int above) in person.Known ?? [])
                {
                    // Below 1 is no ancestor; the import keeps 1 to 4 only (6.2).
                    if (above >= 1 && above <= last - at) levels[at + above].Add(resolve(known));
                }
            }
        }

        return found;
    }

    /// <summary>Whether two people share anyone within the generations (1 to 4). Shared is the one with the smallest sum of depths,
    /// then the smallest id text; the original's choice was arbitrary.</summary>
    public static bool Related(Dictionary<PersonId, int> a, Dictionary<PersonId, int> b, out PersonId shared, out int depthA, out int depthB)
    {
        (shared, depthA, depthB) = (default, 0, 0);
        bool any = false;
        foreach ((PersonId id, int above) in a)
        {
            if (!b.TryGetValue(id, out int other)) continue;

            int byDepth = (above + other).CompareTo(depthA + depthB);
            if (any && (byDepth > 0 || (byDepth == 0 && id.CompareTo(shared) >= 0))) continue;

            (any, shared, depthA, depthB) = (true, id, above, other);
        }

        return any;
    }

    // ---- the self-check ----------------------------------------------------------------------------------------------------------

    /// <summary>The tree the original's answers were recorded on (child, father, mother; the recorded set <c>kin</c>).</summary>
    internal static readonly (string Child, string Father, string Mother)[] Tree =
    [
        ("A", "F", "M"), ("B", "F", "M"), ("H", "F", "M2"), ("C", "A", "W1"), ("D", "M3", "B"), ("E", "C", "W2"), ("G", "D", "W3"),
        ("P1", "X", "WP"), ("P2", "P1", "WP"), ("P3", "P2", "WP"), ("P4", "P3", "WP"), ("P5", "P4", "WP"),
        ("Q1", "X", "WQ"), ("Q2", "Q1", "WQ"), ("Q3", "Q2", "WQ"), ("Q4", "Q3", "WQ"),
    ];

    /// <summary>The nine recorded questions with the original's answers (tests/golden/kin.txt).</summary>
    internal static readonly (string Name, string A, string B, bool Related)[] Recorded =
    [
        ("parent-child", "F", "A", true), ("siblings", "A", "B", true), ("half-siblings", "A", "H", true), ("aunt-nephew", "B", "C", true),
        ("first-cousins", "C", "D", true), ("second-cousins", "E", "G", true), ("common-ancestor-depth-4-4", "P4", "Q4", true),
        ("common-ancestor-depth-4-5", "P5", "Q4", false), ("two-founders", "M3", "W2", false),
    ];

    /// <summary>The self-check <c>kin</c> (design/tests.md 4.2): the recorded cases on a table of people made here; what failed.</summary>
    public static IReadOnlyList<string> Check()
    {
        var people = new Dictionary<PersonId, Person>();
        Person Of(string name)
        {
            PersonId id = PersonId.Foreign(name);
            if (!people.TryGetValue(id, out Person? person)) people[id] = person = new Person(id) { Name = name };
            return person;
        }

        foreach ((string child, string father, string mother) in Tree) (Of(child).Father, Of(child).Mother) = (Of(father).Id, Of(mother).Id);

        var failed = new List<string>();
        foreach ((string name, string a, string b, bool related) in Recorded)
        {
            if (Related(Walk(a), Walk(b), out _, out _, out _) != related) failed.Add($"{name} is {(related ? "not related" : "related")}");
        }

        return failed;

        Dictionary<PersonId, int> Walk(string name) => Ancestors(PersonId.Foreign(name), MaxGenerations, static id => id, people.GetValueOrDefault);
    }
}
