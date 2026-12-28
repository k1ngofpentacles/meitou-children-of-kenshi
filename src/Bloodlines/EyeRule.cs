using Meitou.Data;
using Meitou.Data.Characters;
using Meitou.Data.Fcs;

namespace MeitouChildrenOfKenshi;

/// <summary>What a Greenlander's eye colour counts as when it is passed on, in the order of a row of the table.</summary>
public enum EyeClass : byte { Blue, Green, Brown }

/// <summary>
/// The inherited eye colour (design/childhood.md 4.5, row I8 of 3.3). A colour is a head: the rule chooses among the heads the child's
/// race lists for its sex. The heads, the table and the shares are the patch's (<c>FaceModel</c>); the player decided them (answers 24 and 25).
/// </summary>
public static class EyeRule
{
    /// <summary>The only race whose parents count with the colour of one of Kenshi's own heads (answer 152).
    /// Choice: by the race's id, so a parent of another mod's race who wears such a head stays unknown, as the three named races do.</summary>
    private const string Greenlander = "17-gamedata.quack";

    /// <summary>How often a Scorchlander child keeps the head the engine rolled.</summary>
    private const double KeptShare = 0.1;

    /// <summary>The colour of each head of the originals: the 22 of the children, and the "(Swap)" heads they are given as adults.</summary>
    internal static IReadOnlyDictionary<string, string> HeadColours { get; } = Colours();

    /// <summary>The colour of Kenshi's own heads of a Greenlander (V47). For parents only: a child's list is never reduced to them.</summary>
    internal static IReadOnlyDictionary<string, string> KenshiColours { get; } =
        FaceCurves.EyeLines.Where(static line => line is { New: false, Scorchlander: false }).ToDictionary(static line => line.Eye.Id, static line => line.Colour, StringComparer.Ordinal);

    private static Dictionary<string, string> Colours()
    {
        var colours = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (EyeLine line in FaceCurves.EyeLines) colours[line.ChildHead] = line.Colour;

        void Swap(int first, params string[] inOrder)
        {
            foreach (string colour in inOrder) colours[$"{first++}-ChildrenOfKenshi_Growth.mod"] = colour;
        }

        // Women, then men.
        Swap(16, "Blue", "Brown", "Green", "Grey", "Hazel", "L Brown", "L Green", "Yellow");
        Swap(24, "Blue", "Brown", "Green", "Grey", "Hazel", "L Brown", "L Green", "Yellow");
        Swap(33, "Silver", "Ruby", "Gold");
        Swap(36, "Silver", "Ruby", "Gold");
        return colours;
    }

    /// <summary>The colour of a child's head or of a "(Swap)" head; null for every other.</summary>
    public static string? ColourOf(string? head) => head is null ? null : HeadColours.GetValueOrDefault(head);

    /// <summary>The colour a parent passes on; null when it is not known.</summary>
    public static string? ColourOf(ParentValues? parent) =>
        ColourOf(parent?.Head) ?? (parent is { Head: { } head, RaceId: Greenlander } ? KenshiColours.GetValueOrDefault(head) : null);

    /// <summary>Null for a Scorchlander's colour, which has no class.</summary>
    public static EyeClass? ClassOf(string? colour) => colour switch
    {
        "Blue" or "Grey" => EyeClass.Blue,
        "Green" or "L Green" or "Hazel" or "Yellow" => EyeClass.Green,
        "L Brown" or "Brown" => EyeClass.Brown,
        _ => null,
    };

    private static bool IsScorchlanders(string? colour) => colour is "Silver" or "Ruby" or "Gold";

    /// <summary>The table: the weights of a child's class, Blue, Green, Brown, by those of its parents in either order. Not every row adds
    /// up to 100.</summary>
    public static IReadOnlyList<double> Row(EyeClass a, EyeClass b) => (a < b ? (a, b) : (b, a)) switch
    {
        (EyeClass.Blue, EyeClass.Blue) => [98, 1, 1],
        (EyeClass.Blue, EyeClass.Green) => [60, 28, 12],
        (EyeClass.Blue, EyeClass.Brown) => [33, 28, 39],
        (EyeClass.Green, EyeClass.Green) => [52, 28, 21],
        (EyeClass.Green, EyeClass.Brown) => [29, 26, 45],
        _ => [16, 21, 63],
    };

    /// <summary>The heads the game's own roll chooses from for a child of this race and sex, in list order; none when the race is not in
    /// the data.</summary>
    internal static IReadOnlyList<(string Head, double Weight)> Options(GameDatabase? data, string childRaceId, bool female)
    {
        if (data?.Find(childRaceId) is not { } race) return [];

        var look = new FcsRecord();
        look.Bools["sex female"] = female;
        return [.. CharacterGenerator.HeadOptions(data, race, look).Select(static h => (h.Item!.StringId, (double)h.Weight))];
    }

    /// <summary>The head a child is born with, or null: the head it has stays.</summary>
    /// <param name="heads">What <see cref="Options"/> gives for the child.</param>
    /// <param name="father">Null: not known. So for <paramref name="mother"/>.</param>
    public static string? Head(IReadOnlyList<(string Head, double Weight)> heads, ParentValues? father, ParentValues? mother, Dice dice, DrawKey key)
    {
        (string Head, string Colour, double Weight)[] options =
            [.. heads.Where(static h => HeadColours.ContainsKey(h.Head)).Select(static h => (h.Head, HeadColours[h.Head], h.Weight))];
        if (options.Length == 0) return null;   // a Shek, a Cannibal

        string? mothers = ColourOf(mother), fathers = ColourOf(father);
        double Draw(int n) => dice.Next(key, DrawKind.EyeColour, n);

        string? Scorchlanders()
        {
            if (Draw(4) < KeptShare) return null;

            string[] known = [.. new[] { mothers, fathers }.OfType<string>().Where(IsScorchlanders)];
            return known.Length == 0 ? null : known[(int)(Draw(5) * known.Length)];
        }

        string? Greenlanders()
        {
            EyeClass? ofMother = ClassOf(mothers), ofFather = ClassOf(fathers);
            if (ofMother is null && ofFather is null) return null;

            // A parent who is not known is anyone of the people the child's race is.
            EyeClass Anyone(int n)
            {
                double u = Draw(n);
                int at = Pick(options.Select(static o => o.Weight), u) ?? (int)(u * options.Length);
                return ClassOf(options[at].Colour)!.Value;
            }

            var own = (EyeClass)Pick(Row(ofMother ?? Anyone(0), ofFather ?? Anyone(1)), Draw(2))!.Value;
            string[] colours = [.. options.Select(static o => o.Colour).Distinct().Where(colour => ClassOf(colour) == own)];
            int? chosen = Pick(colours.Select(colour =>
            {
                double parents = (mothers == colour ? 1 : 0) + (fathers == colour ? 1 : 0);
                return colour == "Yellow" && parents == 0 ? 0 : 1 + parents;
            }), Draw(3));
            return chosen is int i ? colours[i] : null;
        }

        string? drawn = options.Any(static o => IsScorchlanders(o.Colour)) ? Scorchlanders() : Greenlanders();
        return drawn is null ? null : options.FirstOrDefault(o => o.Colour == drawn).Head;
    }

    /// <summary>The place at which the weights, added up in order, exceed the number times their sum; null when nothing has a weight.</summary>
    private static int? Pick(IEnumerable<double> weights, double u)
    {
        double[] all = [.. weights];
        double total = all.Sum(), sum = 0;
        for (int i = 0; i < all.Length; i++)
        {
            sum += all[i];
            if (sum > u * total) return i;
        }

        return null;
    }

    /// <summary>
    /// The number of the child's grown eye (<see cref="Child.GrownEye"/>; design/childhood.md 4.3, step 3; answer 153): that of its parent
    /// of its own sex, when the two have the same colour and the parent's eye is one of the three unusual ones for it; else 0. It makes no draw.
    /// </summary>
    /// <param name="head">The head the child has once the rule has run: the chosen one, or the one that stayed.</param>
    public static byte GrownEye(string? head, bool female, ParentValues? father, ParentValues? mother)
    {
        if ((female ? mother : father) is not { } parent || ColourOf(head) is not { } colour || ColourOf(parent) != colour) return 0;

        // A number that belongs to another colour or sex counts as the usual eye, 0 (design/faceskin.md 3.1).
        return FaceCurves.EyeLines.Any(line => line.GrownEye == parent.GrownEye && line.Female == female && line.Colour == colour) ? parent.GrownEye : (byte)0;
    }

    /// <summary>
    /// The part <c>eyes</c> of <c>cok-odds</c> (design/tests.md 3.2; V91). The outcome is the child's colour, or <c>rolled</c> where the rule
    /// leaves the head, the word of the line <c>inherit:</c>.
    /// Choice: boys and girls take turns, a boy first, as in the parts <c>mix</c> and <c>face</c>; and the number is that of the grown eye, 0 for a
    /// child whose head was left, because no part names one and nothing else shows the rule of the unusual eye before there are births.
    /// </summary>
    internal static Func<long, OddsDraw> Odds(ParentValues father, ParentValues mother, GameDatabase data, RaceEntry childRace, Dice dice)
    {
        if (father.Female || !mother.Female) throw new CommandError("the father comes first, then the mother");

        IReadOnlyList<(string, double)> boys = Options(data, childRace.ChildRaceId, false), girls = Options(data, childRace.ChildRaceId, true);
        return entity =>
        {
            bool female = entity % 2 != 0;
            string? head = Head(female ? girls : boys, father, mother, dice, new DrawKey(null, entity, 0));
            return new OddsDraw(GrownEye(head, female, father, mother), ColourOf(head) ?? "rolled");
        };
    }

    /// <summary>Its words: <c>&lt;father&gt; &lt;mother&gt; &lt;race&gt;</c>, the parents as they would be read now.
    /// Choice: the race is a key or the id of a child race, as in the part <c>targets</c>. It may be another than a child of these two would
    /// have: the words name it beside the parents, and so the lists of all races can be asked with one couple.</summary>
    internal static void AddOdds(OddsParts parts) =>
        parts.Add("eyes", "<father> <mother> <race>", static (call, dice) =>
        {
            (ParentValues father, ParentValues mother, string race) = SliderMix.OddsWords(call);
            RaceEntry child = call.World.Races.ByKey(race) ?? call.World.Races.ByChildRace(race) ?? throw new CommandError($"no race '{race}' (cok-races)");
            return Odds(father, mother, call.Host.Data ?? throw new CommandError("the game data is not known"), child, dice);
        });
}
