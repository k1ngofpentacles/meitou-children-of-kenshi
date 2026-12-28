namespace MeitouChildrenOfKenshi;

/// <summary>How a goal came about, as <c>cok-mix</c> and the golden sets <c>inherit-body-*</c> name it (in lower case).</summary>
public enum GoalSource : byte
{
    /// <summary>Drawn between the two parents.</summary>
    Mix,

    /// <summary>On the list of sliders that are never mixed: the value of the parent of the child's sex.</summary>
    Keep,

    /// <summary>The other parent has no such value: the value of the parent of the child's sex.</summary>
    Base,

    /// <summary>Written over the others by the face rule (<see cref="FaceRule"/>).</summary>
    Face,
}

/// <summary>
/// The opposed sliders (design/childhood.md 3.3, I5): two names that are one axis, first minus second. Each pair stands in the table
/// once for every prefix it was made with. The registry makes one when it is resolved (<see cref="RaceRegistry.SliderPairs"/>).
/// </summary>
public sealed class SliderPairs
{
    /// <summary>Without a prefix, first member before the second.</summary>
    private static readonly (string First, string Second)[] Plain =
    [
        ("tiltup_brow", "tiltdown_brow"), ("tiltup_eyes", "tiltdown_eyes"), ("tiltup_nose", "tiltdown_nose"), ("overbite", "underbite"),
        ("high_brow", "low_brow"), ("high_brows", "low_brows"), ("wide_cheekbones", "narrow_cheekbones"), ("up_chin", "down_chin"),
        ("wide_jaw", "narrow_jaw"), ("horns_thin", "horns_thick"), ("outward_chin", "inward_chin"),
    ];

    private readonly Dictionary<string, (string First, string Second)> _byMember = new(StringComparer.Ordinal);

    /// <param name="prefixes">"" for the plain names has to be among them.</param>
    public SliderPairs(IEnumerable<string> prefixes)
    {
        foreach (string prefix in prefixes)
        {
            foreach ((string first, string second) in Plain)
            {
                (string First, string Second) pair = (prefix + first, prefix + second);
                _byMember[pair.First] = pair;
                _byMember[pair.Second] = pair;
            }
        }
    }

    /// <summary>The pair a slider belongs to; null for a slider that stands alone.</summary>
    public (string First, string Second)? Of(string slider) => _byMember.TryGetValue(slider, out var pair) ? pair : null;
}

/// <summary>
/// The body goals of a child with two known parents (design/childhood.md 4.4, rows I2 to I6 of 3.3). It reads the parents' values and
/// changes nothing. Whether the two may have a child, and of which race it is, the caller has asked before.
/// </summary>
public static class SliderMix
{
    /// <summary>Kenshi gives every character these 18, at 100 unless rolled or set, whatever its race's limits say; Meitou's spawn roll
    /// leaves some out. <c>ParentValues.Read</c> puts 100 where a parent has none (design/childhood.md 2.2).</summary>
    public static IReadOnlyList<string> KenshiNumbers { get; } =
    [
        "Jaw", "Brow", "Brow height", "Cheekbone", "Chin", "Chin protrusion", "Chin width", "Eye height", "Eye shape", "Eye spacing", "Lips",
        "Mouth width", "Nose depth", "Nose tip", "Nose width", "Breast height", "Breast size", "Breast spacing",
    ];

    /// <summary>The belly of a pregnancy: a parent's is never passed on.</summary>
    private const string Belly = "Stomach";

    private static readonly HashSet<string> NeverMixed =
        new(["Chest", "Waist", "Hips", "Breast size", "Breast height", "Breast spacing"], StringComparer.Ordinal);

    /// <summary>The sliders a child of this race and sex can inherit: those of its preset, in file order, each once.</summary>
    public static IReadOnlyList<string> Names(RaceEntry childRace, bool female)
    {
        SliderSex own = female ? SliderSex.Female : SliderSex.Male;
        return [.. (childRace.Preset ?? []).Where(entry => (entry.Sex == SliderSex.Any || entry.Sex == own) && entry.Name != Belly)
            .Select(entry => entry.Name).Distinct(StringComparer.Ordinal)];
    }

    /// <summary>The goals as the game draws them: one draw of kind <see cref="DrawKind.SliderMix"/> with the child's key for each slider
    /// or pair that is mixed.</summary>
    /// <param name="sources">Filled with where each goal comes from, when given.</param>
    public static Dictionary<string, float> Goals(ParentValues father, ParentValues mother, RaceRegistry races, RaceEntry childRace, bool female,
        Dice dice, DrawKey key, IDictionary<string, GoalSource>? sources = null) =>
        Goals(father, mother, childRace, female, races.SliderPairs, name => dice.Next(key, DrawKind.SliderMix, Dice.NameHash(name)), sources);

    /// <param name="draw">Gives the number in [0, 1) for a slider, or for a pair by its first member. Asked only where a value is mixed, in
    /// the order of the names, so that a test's list of numbers is used up as the original used its own.</param>
    /// <param name="sources">Filled with where each goal comes from, when given.</param>
    public static Dictionary<string, float> Goals(ParentValues father, ParentValues mother, RaceEntry childRace, bool female, SliderPairs pairs,
        Func<string, double> draw, IDictionary<string, GoalSource>? sources = null)
    {
        Dictionary<string, float> own = (female ? mother : father).Floats, other = (female ? father : mother).Floats;
        IReadOnlyList<string> names = Names(childRace, female);
        var listed = new HashSet<string>(names, StringComparer.Ordinal);
        var goals = new Dictionary<string, float>(StringComparer.Ordinal);

        void Set(string name, double value, GoalSource source)
        {
            goals[name] = (float)value;
            if (sources is not null) sources[name] = source;
        }

        foreach (string name in names)
        {
            if (goals.ContainsKey(name)) continue;   // the second member of a pair

            if (pairs.Of(name) is var (first, second) && listed.Contains(first) && listed.Contains(second)
                && own.TryGetValue(first, out float ownFirst) && own.TryGetValue(second, out float ownSecond))
            {
                bool never = NeverMixed.Contains(first) || NeverMixed.Contains(second);
                if (!never && other.TryGetValue(first, out float otherFirst) && other.TryGetValue(second, out float otherSecond))
                {
                    double axis = Between((double)ownFirst - ownSecond, (double)otherFirst - otherSecond, draw(first));
                    Set(first, Math.Max(axis, 0), GoalSource.Mix);
                    Set(second, Math.Max(-axis, 0), GoalSource.Mix);
                }
                else
                {
                    GoalSource source = never ? GoalSource.Keep : GoalSource.Base;
                    Set(first, ownFirst, source);
                    Set(second, ownSecond, source);
                }

                continue;
            }

            if (!own.TryGetValue(name, out float mine)) continue;   // what the parent of the child's sex lacks is not inherited

            if (NeverMixed.Contains(name)) Set(name, mine, GoalSource.Keep);
            else if (!other.TryGetValue(name, out float theirs)) Set(name, mine, GoalSource.Base);
            else Set(name, Between(mine, theirs, draw(name)), GoalSource.Mix);
        }

        return goals;
    }

    private static double Between(double own, double other, double u) => own + (other - own) * u;

    /// <summary>
    /// The part <c>mix</c> of <c>cok-odds</c> (design/tests.md 3.2; V91): the goal that a child of the two gets for one slider, drawn by the
    /// rule itself. The outcomes are the sources, <c>mix</c>, <c>keep</c> and <c>base</c>.
    /// Choice: the words name no sex, and the base parent hangs on it, so boys and girls take turns, a boy first; where only one of the
    /// two can have the goal, every child is of that sex.
    /// </summary>
    internal static Func<long, OddsDraw> Odds(ParentValues father, ParentValues mother, RaceRegistry races, string slider, Dice dice)
    {
        RaceEntry race = ChildRace(father, mother, races);

        // Only the slider and the other half of its pair: each draw hangs on the slider's own name, so the rest changes nothing.
        (string First, string Second) pair = races.SliderPairs.Of(slider) ?? (slider, slider);
        RaceEntry child = race with { Preset = [.. (race.Preset ?? []).Where(entry => entry.Name == slider || entry.Name == pair.First || entry.Name == pair.Second)] };
        bool[] sexes = [.. new[] { false, true }.Where(female => Goals(father, mother, child, female, races.SliderPairs, static _ => 0).ContainsKey(slider))];
        if (sexes.Length == 0) throw new CommandError($"no child of the two inherits a slider '{slider}'");

        return entity =>
        {
            var sources = new Dictionary<string, GoalSource>(StringComparer.Ordinal);
            Dictionary<string, float> goals =
                Goals(father, mother, races, child, sexes[entity % sexes.Length], dice, new DrawKey(null, entity, 0), sources);
            return new OddsDraw(goals[slider], sources[slider].ToString().ToLowerInvariant());
        };
    }

    /// <summary>Its words: <c>&lt;father&gt; &lt;mother&gt; &lt;slider&gt;</c>, the parents as they would be read now.</summary>
    internal static void AddOdds(OddsParts parts) =>
        parts.Add("mix", "<father> <mother> <slider>", static (call, dice) =>
        {
            (ParentValues father, ParentValues mother, string slider) = OddsWords(call);
            return Odds(father, mother, call.World.Races, slider, dice);
        });

    /// <summary>The race of a child of the two, for a command; its error when they can have none.</summary>
    internal static RaceEntry ChildRace(ParentValues father, ParentValues mother, RaceRegistry races)
    {
        if (father.Female || !mother.Female) throw new CommandError("the father comes first, then the mother");
        if (!races.MayPair(father.RaceId, mother.RaceId) || races.ChildrenOf(father.RaceId) is null || races.ChildrenOf(mother.RaceId) is not { } race)
            throw new CommandError($"these races cannot have children together ({father.RaceId}, {mother.RaceId})");
        return race;
    }

    /// <summary>The words <c>&lt;father&gt; &lt;mother&gt; &lt;slider&gt;</c> of a part of <c>cok-odds</c>; a slider may have blanks in its name.</summary>
    internal static (ParentValues Father, ParentValues Mother, string Slider) OddsWords(CommandCall call)
    {
        ParentValues father = Parent(call, OddsParts.FirstWord), mother = Parent(call, OddsParts.FirstWord + 1);
        call.Word(OddsParts.FirstWord + 2);   // the usage, when it is missing
        return (father, mother, call.Rest(OddsParts.FirstWord + 2));
    }

    private static ParentValues Parent(CommandCall call, int word)
    {
        CommandTarget who = call.Who(word);
        return call.Engine?.Parent(who.Id) ?? throw new CommandError($"{who.Name} has no look to read, or is not in the world");
    }
}
