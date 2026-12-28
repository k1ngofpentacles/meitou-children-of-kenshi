using System.Collections.Immutable;
using System.Globalization;
using System.Text;

namespace MeitouChildrenOfKenshi;

/// <summary>
/// What one reading of a list file gave (design/interface.md 3.6). A list that is null had no heading, or was refused: the
/// shipped one counts. The log lines come without a prefix.
/// </summary>
/// <param name="NewbornHair">The style ids for newborns by child race and sex, in file order; an entry with no id under it means the
/// game's own roll, and a race and sex without an entry has the shipped list (answer 116). Letter case of the race id is ignored.</param>
/// <param name="Read">How many of the file's lists were taken.</param>
/// <param name="Refused">How many were refused whole.</param>
/// <param name="WithErrors">How many had errors: the refused ones, and the growth pace when a line of it was dropped.</param>
public sealed record ListReading(
    ImmutableArray<double>? HourlyChance, ImmutableArray<string>? FertilityLines, ImmutableArray<string>? ConceptionLines,
    ImmutableArray<string>? ExplicitLines, ImmutableArray<string>? HungryLines, ImmutableDictionary<string, GrowthOverride> GrowthPace,
    ImmutableDictionary<(string ChildRace, bool Female), ImmutableArray<string>> NewbornHair, ImmutableArray<string> Log,
    int Read, int Refused, int WithErrors)
{
    /// <summary>No file was read: every list is the shipped one.</summary>
    public static ListReading None { get; } = new(null, null, null, null, null, ImmutableDictionary<string, GrowthOverride>.Empty,
        ImmutableDictionary<(string ChildRace, bool Female), ImmutableArray<string>>.Empty, [], 0, 0, 0);

    /// <summary>The list under one of the four headings that the originals' settings have too: numbers for the hourly chance, texts
    /// for the others. Null as the member is.</summary>
    public object? Of(string heading) => heading switch
    {
        ListFile.HourlyHeading => HourlyChance,
        ListFile.FertilityHeading => FertilityLines,
        ListFile.ConceptionHeading => ConceptionLines,
        ListFile.ExplicitHeading => ExplicitLines,
        _ => throw new ArgumentOutOfRangeException(nameof(heading), heading, null),
    };

    /// <summary>The same reading with another list under one of those headings, of the type <see cref="Of"/> gives.</summary>
    public ListReading With(string heading, object list) => heading switch
    {
        ListFile.HourlyHeading => this with { HourlyChance = (ImmutableArray<double>)list },
        ListFile.FertilityHeading => this with { FertilityLines = (ImmutableArray<string>)list },
        ListFile.ConceptionHeading => this with { ConceptionLines = (ImmutableArray<string>)list },
        ListFile.ExplicitHeading => this with { ExplicitLines = (ImmutableArray<string>)list },
        _ => throw new ArgumentOutOfRangeException(nameof(heading), heading, null),
    };
}

/// <summary>
/// A child race and a sex as the key of the newborn hair styles.
/// Choice: the letter case of the race id is ignored, as in every other part of a heading (3.6), so a heading typed in small letters
/// still finds its race; the ids under the heading keep theirs.
/// </summary>
internal sealed class HairKeys : IEqualityComparer<(string ChildRace, bool Female)>
{
    internal static readonly HairKeys Instance = new();

    public bool Equals((string ChildRace, bool Female) x, (string ChildRace, bool Female) y) =>
        x.Female == y.Female && StringComparer.OrdinalIgnoreCase.Equals(x.ChildRace, y.ChildRace);

    public int GetHashCode((string ChildRace, bool Female) key) =>
        HashCode.Combine(StringComparer.OrdinalIgnoreCase.GetHashCode(key.ChildRace), key.Female);
}

/// <summary>
/// The list file <c>lists.txt</c> (design/interface.md 3.6; unit 2): its shipped text, and the reader, a pure function from a text
/// to lists and log lines; and since unit 11 the writing of an imported list into a file's text, which is pure too.
/// </summary>
public static class ListFile
{
    public const string FileName = "lists.txt";

    /// <summary>What an entry of <c>[growth pace]</c> names as its source (<c>cok-races overrides</c>).</summary>
    public const string Source = "lists.txt";

    public const string HourlyHeading = "hourly chance", FertilityHeading = "fertile window lines", ConceptionHeading = "conception lines",
        ExplicitHeading = "test conception lines", HungryHeading = "hungry infant lines", PaceHeading = "growth pace";

    /// <summary>The first part of every heading of newborn hair styles; <see cref="HairHeading"/> has the whole.</summary>
    private const string HairName = "newborn hair", Boys = "boys", Girls = "girls";

    public const int MaxChances = 48, MaxLines = 50, MaxLineBytes = 200;

    /// <summary>The heading of the hair styles for newborns of one child race and sex (answer 116).</summary>
    public static string HairHeading(string childRace, bool female) => $"{HairName}, {(female ? Girls : Boys)}, {childRace}";

    /// <summary>The file as it is written when it is missing: the shipped lists under the comments of 3.6. A race whose shipped hair
    /// styles are not empty gets a real heading below the example (3.6), one for boys and one for girls, with every style of the race.</summary>
    public static string ShippedText { get; } = BuildShipped();

    private static string BuildShipped()
    {
        var text = new StringBuilder();
        text.Append("""
            # Children of Kenshi for Meitou: lists. Lines starting with # are comments.
            # After a change press "Read lists.txt again" on the mod's settings page.
            # A heading of spoken lines with nothing under it means: nothing is said.
            # Remove a heading to get the shipped list back.

            # The growth pace of single characters: one line per character template, its id, then = and a number above 0, or full.
            # A line holds for every character made from that template.
            # The number multiplies the time the character takes to grow up. 0.5: twice as fast; 2: half as fast.
            # full keeps them children, if they have not started growing. This list goes before the race files of other mods.
            # Take a full line away, or misspell it, and those children start growing from where they stand.
            # In the console, cok-growth and the character's name shows the template id. Example (take the "# " away and put in your own ids):
            # [growth pace]
            # <template id> = 0.5
            # <template id> = full

            [hourly chance]
            # Chance to conceive in the 1st, 2nd, 3rd ... hour a couple shares a bed; the last one repeats. 1 to 48 numbers from 0 to 1.

            """);

        foreach (string row in Rows(ShippedLists.HourlyChance)) text.Append(row).Append('\n');
        foreach (string heading in new[] { FertilityHeading, ConceptionHeading, ExplicitHeading })
        {
            text.Append('\n').Append('[').Append(heading).Append("]\n");
            foreach (string row in Rows(Shipped(heading))) text.Append(row).Append('\n');
        }

        // Not one of the originals' four: an import has nothing for it.
        text.Append('\n').Append('[').Append(HungryHeading).Append("]\n# Said by whoever of yours holds an infant, when it gets hungry.\n");
        foreach (string row in Rows(ShippedLists.HungryLines)) text.Append(row).Append('\n');

        // Choice: the example names no race. With the id of one of the races below, the example's heading would be the first of two equal ones,
        // which is the one that counts, and the real list would be ignored.
        text.Append("""

            # Hair styles of newborns, by sex and race: one style id a line, and each newborn gets one of them. A race without a heading gets the shipped list.
            # Above each id stands the style's name in the character editor. An id with a # in front is switched off: take the # away to switch it on.
            # A heading with nothing under it, or with every id switched off: the game picks from all its styles.
            # For a child race that has no heading here (take the "# " away and put in your own ids):
            # [newborn hair, boys, <id of a child race>]
            # <id of a hair style>
            # [newborn hair, girls, <id of a child race>]
            # <id of a hair style>

            """);

        // Choice: the race's name stands under its heading, where [hourly chance] and [hungry infant lines] have their comments.
        foreach ((string race, string name) in ShippedLists.HairRaces)
        {
            foreach (bool female in new[] { false, true })
            {
                text.Append('\n').Append('[').Append(HairHeading(race, female)).Append("]\n# ").Append(name).Append('\n');

                // Every style of the race, so that a player finds the ids of the others here too (answer 286).
                // Choice: in the order of the race's own list, as the character editor goes through them, the picked and the others mixed.
                // Choice: no blank between the # and an id that is switched off, so that it does not look like the names, which have one.
                foreach (var style in ShippedLists.HairStyles)
                {
                    text.Append("# ").Append(style.Name).Append('\n').Append(ShippedLists.IsShipped(style, female) ? "" : "#").Append(style.Id).Append('\n');
                }
            }
        }

        // One kind of line end, whatever the source file was checked out with: an import that writes into the file keeps to its first.
        return text.ToString().ReplaceLineEndings("\n");
    }

    /// <summary>A text that would be read as a comment, a heading or an escape gets a <c>\</c> in front.</summary>
    private static string Escaped(string line) => line.Length > 0 && line[0] is '#' or '[' or '\\' ? "\\" + line : line;

    /// <summary>The shipped list of one of the four headings that <see cref="ListReading.Of"/> knows, in its type.</summary>
    public static object Shipped(string heading) => heading switch
    {
        HourlyHeading => ShippedLists.HourlyChance,
        FertilityHeading => ShippedLists.FertilityLines,
        ConceptionHeading => ShippedLists.ConceptionLines,
        ExplicitHeading => ShippedLists.ExplicitLines,
        _ => throw new ArgumentOutOfRangeException(nameof(heading), heading, null),
    };

    /// <summary>Whether two lists hold the same entries; numbers within the 1e-9 of the import's "equal to the default".</summary>
    public static bool Same(object a, object b) => (a, b) switch
    {
        (ImmutableArray<double> x, ImmutableArray<double> y) => x.Length == y.Length && x.Zip(y).All(static pair => Math.Abs(pair.First - pair.Second) <= 1e-9),
        (ImmutableArray<string> x, ImmutableArray<string> y) => x.AsSpan().SequenceEqual(y.AsSpan()),
        _ => false,
    };

    /// <summary>A list's entries as rows of the file: eight numbers a row, as the design's text has them, or one text a row.</summary>
    private static IEnumerable<string> Rows(object list)
    {
        if (list is ImmutableArray<string> lines) return lines.Select(Escaped);

        return ((ImmutableArray<double>)list).Chunk(8).Select(static eight => string.Join(", ", eight.Select(Number)));

        // Two places as the shipped numbers have them, or as many as the number needs to be read back as itself.
        static string Number(double value)
        {
            string two = value.ToString("0.00", CultureInfo.InvariantCulture);
            return double.Parse(two, CultureInfo.InvariantCulture) == value ? two : value.ToString("R", CultureInfo.InvariantCulture);
        }
    }

    /// <summary>
    /// Whether a file's text still has the shipped list under one of the four headings, or no such heading, which means the same.
    /// Choice: a list that was refused for an error is the player's own, although the shipped one is in force: an import would
    /// otherwise write over what the player only has to correct.
    /// </summary>
    public static bool StillShipped(string text, string heading) =>
        Parse(text).Of(heading) is { } list ? Same(list, Shipped(heading)) : HeadingAt(Split(text), heading) < 0;

    /// <summary>
    /// The text with this list under that heading in place of the entries that stand there. Comments, empty lines and every other
    /// list stay as they are, and a heading that is missing is added at the end. The whole text gets the line ends its first line has.
    /// </summary>
    public static string Put(string text, string heading, object list)
    {
        string end = text.IndexOfAny(['\r', '\n']) is var first and >= 0 && text[first] == '\r' ? text.AsSpan(first).StartsWith("\r\n") ? "\r\n" : "\r" : "\n";
        List<string> rows = [.. Split(text)];
        int at = HeadingAt(rows, heading);
        if (at < 0)
        {
            while (rows.Count > 0 && rows[^1].Trim().Length == 0) rows.RemoveAt(rows.Count - 1);
            if (rows.Count > 0) rows.Add("");
            rows.AddRange([$"[{heading}]", .. Rows(list), ""]);
            return string.Join(end, rows);
        }

        int next = rows.FindIndex(at + 1, static row => HeadingOf(row.Trim()) is not null);
        int place = -1;
        for (int i = (next < 0 ? rows.Count : next) - 1; i > at; i--)
        {
            if (rows[i].Trim() is not { Length: > 0 } entry || entry[0] == '#') continue;

            rows.RemoveAt(i);
            place = i;
        }

        rows.InsertRange(place < 0 ? at + 1 : place, Rows(list));
        return string.Join(end, rows);
    }

    private static string[] Split(string text) => text.Split(["\r\n", "\n", "\r"], StringSplitOptions.None);   // "any line ends" (3.6), the old Mac's CR alone too

    /// <summary>The row of the first heading of that name, the one that counts; -1 when there is none.</summary>
    private static int HeadingAt(IReadOnlyList<string> rows, string heading) =>
        Enumerable.Range(0, rows.Count).FirstOrDefault(i => HeadingOf(rows[i].Trim()) == heading, -1);

    /// <summary>The name a trimmed row gives as a heading, in small letters; null for a row that is none.
    /// Choice: a line that begins with [ is a heading also when its ] is missing; the name is what follows the [.</summary>
    private static string? HeadingOf(string row) => HeadingText(row)?.ToLowerInvariant();

    /// <summary>The same name with the capitals it is written with: a heading of hair styles holds a record's id.</summary>
    private static string? HeadingText(string row) =>
        row.Length > 0 && row[0] == '[' ? (row.Length > 1 && row[^1] == ']' ? row[1..^1] : row[1..]).Trim() : null;

    /// <summary>The child race and sex a heading of newborn hair styles names; null for every other heading.
    /// Choice: blanks around its commas do not matter, and everything behind the second comma is the id, a further comma too. One
    /// without boys or girls or without an id is an unknown heading: logged and ignored.</summary>
    private static (string ChildRace, bool Female)? HairOf(string heading)
    {
        string[] parts = heading.Split(',', 3, StringSplitOptions.TrimEntries);
        if (parts.Length < 3 || parts[2].Length == 0 || !parts[0].Equals(HairName, StringComparison.OrdinalIgnoreCase)) return null;
        if (parts[1].Equals(Boys, StringComparison.OrdinalIgnoreCase)) return (parts[2], false);
        return parts[1].Equals(Girls, StringComparison.OrdinalIgnoreCase) ? (parts[2], true) : null;
    }

    private enum Part { None, Skip, Hourly, Fertility, Conception, Explicit, Hungry, Pace, Hair }

    /// <summary>
    /// Reads a list file's text. Each line is trimmed; empty lines and lines starting with <c>#</c> are skipped; a line
    /// <c>[name]</c>, capitals ignored, starts a list; a text that must begin with <c>#</c>, <c>[</c> or <c>\</c> has a <c>\</c>
    /// in front, which is removed.
    /// </summary>
    /// <param name="isTemplate">Whether an id names a character template of the loaded data; null: not asked.</param>
    public static ListReading Parse(string text, Func<string, bool>? isTemplate = null)
    {
        var log = ImmutableArray.CreateBuilder<string>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        var chances = new List<double>();
        string? chanceFault = null;
        var lines = new Dictionary<Part, List<string>>();
        var pace = ImmutableDictionary.CreateBuilder<string, GrowthOverride>(StringComparer.Ordinal);
        var hair = new Dictionary<(string ChildRace, bool Female), List<string>>(HairKeys.Instance);
        List<string> styles = [];
        bool paceDropped = false, strayTold = false;
        Part part = Part.None;

        if (text.Length > 0 && text[0] == '\uFEFF') text = text[1..];
        string[] rows = Split(text);
        for (int n = 1; n <= rows.Length; n++)
        {
            string row = rows[n - 1].Trim();
            if (row.Length == 0 || row[0] == '#') continue;

            if (HeadingOf(row) is { } name)
            {
                Part named = name switch
                {
                    HourlyHeading => Part.Hourly,
                    FertilityHeading => Part.Fertility,
                    ConceptionHeading => Part.Conception,
                    ExplicitHeading => Part.Explicit,
                    HungryHeading => Part.Hungry,
                    PaceHeading => Part.Pace,
                    _ => Part.None,
                };
                (string ChildRace, bool Female)? hairOf = named == Part.None ? HairOf(HeadingText(row)!) : null;
                if (hairOf is not null) named = Part.Hair;

                if (named == Part.None)
                {
                    // Choice: the texts of these two lines; 3.6 says "logged".
                    log.Add($"lists: unknown heading [{name}] in line {n}; ignored");
                    part = Part.Skip;
                }
                else if (hairOf is { } key ? !hair.TryAdd(key, styles = []) : !seen.Add(name))
                {
                    log.Add($"lists: heading [{name}] appears a second time in line {n}; the first one counts");
                    part = Part.Skip;
                }
                else
                {
                    part = named;
                    if (named is Part.Fertility or Part.Conception or Part.Explicit or Part.Hungry) lines[named] = [];
                }

                continue;
            }

            if (row[0] == '\\') row = row[1..];
            switch (part)
            {
                case Part.None:
                    // Choice: a text above the first heading belongs to no list; said once.
                    if (!strayTold) log.Add($"lists: line {n} stands under no heading; ignored");
                    strayTold = true;
                    break;
                case Part.Hourly:
                    foreach (string word in row.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries))
                    {
                        if (double.TryParse(word, NumberStyles.Float, CultureInfo.InvariantCulture, out double chance) && chance is >= 0 and <= 1) chances.Add(chance);
                        else chanceFault ??= $"'{word}' in line {n} is not a number from 0 to 1";
                    }

                    break;
                case Part.Fertility or Part.Conception or Part.Explicit or Part.Hungry:
                    // A \ with nothing behind it is an empty line, as a text of blanks is (3.6).
                    if (row.Length > 0) lines[part].Add(row);
                    break;
                case Part.Hair:
                    if (row.Length > 0) styles.Add(row);
                    break;
                case Part.Pace:
                    if (PaceLine(row) is var (id, entry, fault) && fault is null) pace[id] = entry!;
                    else
                    {
                        log.Add($"lists: growth pace: line {n} dropped: {fault}");
                        paceDropped = true;
                    }

                    break;
            }
        }

        int read = 0, refused = 0;
        ImmutableArray<double>? hourly = null;
        if (seen.Contains(HourlyHeading))
        {
            // An empty heading is an error for this list: 1 to 48 numbers.
            chanceFault ??= chances.Count is < 1 or > MaxChances ? $"{chances.Count} numbers, 1 to {MaxChances} are allowed" : null;
            if (chanceFault is null) (hourly, read) = ([.. chances], read + 1);
            else Refuse(HourlyHeading, chanceFault);
        }

        ImmutableArray<string>? Lines(string heading, Part which) => lines.TryGetValue(which, out List<string>? texts) ? Texts(heading, texts) : null;

        // The limits of the spoken lines are those of the hair styles too (3.6).
        ImmutableArray<string>? Texts(string heading, List<string> texts)
        {
            string? fault = texts.Count > MaxLines ? $"{texts.Count} lines, at most {MaxLines} are allowed"
                : texts.Find(static t => Encoding.UTF8.GetByteCount(t) > MaxLineBytes) is { } longLine ? $"a line of more than {MaxLineBytes} bytes ('{longLine[..20]}...')"
                : texts.Exists(static t => t.Any(char.IsControl)) ? "a line with a control character"
                : null;
            if (fault is null)
            {
                read++;
                return [.. texts];
            }

            Refuse(heading, fault);
            return null;
        }

        // Choice: the text of the line of a refused list; 3.6 says "that list is the shipped one and the log says why".
        void Refuse(string heading, string why)
        {
            refused++;
            log.Add($"lists: {heading} refused: {why}; the shipped list is used");
        }

        ImmutableArray<string>? fertility = Lines(FertilityHeading, Part.Fertility), conception = Lines(ConceptionHeading, Part.Conception),
            said = Lines(ExplicitHeading, Part.Explicit), hungry = Lines(HungryHeading, Part.Hungry);

        // An empty heading stays as an empty list, "the game's own roll"; a refused one is left out, so that the shipped list counts.
        var newborns = ImmutableDictionary.CreateBuilder<(string ChildRace, bool Female), ImmutableArray<string>>(HairKeys.Instance);
        foreach (((string race, bool female) which, List<string> ids) in hair)
        {
            if (Texts(HairHeading(which.race, which.female), ids) is { } taken) newborns[which] = taken;
        }

        if (seen.Contains(PaceHeading)) read++;
        if (isTemplate is not null)
        {
            // Kept, and no error: the template may belong to a mod that is not enabled now. Said once for each id.
            foreach (string id in pace.Keys.Order(StringComparer.Ordinal))
            {
                if (!isTemplate(id)) log.Add($"lists: growth pace: '{id}' names no character template");
            }
        }

        log.Add($"lists: {read} read, {refused} refused");
        return new ListReading(hourly, fertility, conception, said, hungry, pace.ToImmutable(), newborns.ToImmutable(), log.ToImmutable(), read, refused, refused + (paceDropped ? 1 : 0));
    }

    /// <summary>One line of <c>[growth pace]</c>: <c>&lt;template id&gt; = &lt;number above 0, or full&gt;</c>, split at the last
    /// <c>=</c>; <c>full</c> whatever its capitals.</summary>
    private static (string Id, GrowthOverride? Entry, string? Fault) PaceLine(string row)
    {
        int at = row.LastIndexOf('=');
        if (at < 0) return ("", null, "no \"=\" in the line");

        string id = row[..at].Trim(), value = row[(at + 1)..].Trim();
        if (id.Length == 0) return ("", null, "no template id before \"=\"");
        if (value.Equals("full", StringComparison.OrdinalIgnoreCase)) return (id, new GrowthOverride(null, true, Source), null);
        if (double.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out double pace) && pace > 0 && double.IsFinite(pace))
            return (id, new GrowthOverride(pace, false, Source), null);

        return (id, null, "the pace must be a number above 0 or \"full\"");
    }
}
