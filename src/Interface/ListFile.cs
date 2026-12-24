using System.Collections.Immutable;
using System.Globalization;
using System.Text;

namespace MeitouChildrenOfKenshi;

/// <summary>
/// What one reading of a list file gave (design/interface.md 3.6). A list that is null had no heading, or was refused: the
/// shipped one counts. The log lines come without a prefix.
/// </summary>
/// <param name="Read">How many of the file's lists were taken.</param>
/// <param name="Refused">How many were refused whole.</param>
/// <param name="WithErrors">How many had errors: the refused ones, and the growth pace when a line of it was dropped.</param>
public sealed record ListReading(
    ImmutableArray<double>? HourlyChance, ImmutableArray<string>? FertilityLines, ImmutableArray<string>? ConceptionLines,
    ImmutableArray<string>? ExplicitLines, ImmutableDictionary<string, GrowthOverride> GrowthPace, ImmutableArray<string> Log,
    int Read, int Refused, int WithErrors)
{
    /// <summary>No file was read: every list is the shipped one.</summary>
    public static ListReading None { get; } = new(null, null, null, null, ImmutableDictionary<string, GrowthOverride>.Empty, [], 0, 0, 0);
}

/// <summary>
/// The list file <c>lists.txt</c> (design/interface.md 3.6; unit 2): its shipped text, and the reader, a pure function from a text
/// to lists and log lines. In stage 1 only the heading <c>[growth pace]</c> is in use; the four lists of the conception rules are
/// read and held for their stage.
/// </summary>
public static class ListFile
{
    public const string FileName = "lists.txt";

    /// <summary>What an entry of <c>[growth pace]</c> names as its source (<c>cok-races overrides</c>).</summary>
    public const string Source = "lists.txt";

    public const string HourlyHeading = "hourly chance", FertilityHeading = "fertile window lines", ConceptionHeading = "conception lines",
        ExplicitHeading = "test conception lines", PaceHeading = "growth pace";

    /// <summary>The headings of newborn hair styles begin so; they are read from stage 2 on (unit 11b).</summary>
    public const string HairHeadingStart = "newborn hair,";

    public const int MaxChances = 48, MaxLines = 50, MaxLineBytes = 200;

    /// <summary>The file as it is written when it is missing: the shipped lists under the comments of 3.6.</summary>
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

        // Eight numbers a line, as the design's text has them.
        ImmutableArray<double> chances = ShippedLists.HourlyChance;
        for (int i = 0; i < chances.Length; i += 8)
            text.AppendJoin(", ", chances.Skip(i).Take(8).Select(static chance => chance.ToString("0.00", CultureInfo.InvariantCulture))).Append('\n');

        foreach ((string heading, ImmutableArray<string> lines) in new[]
            {
                (FertilityHeading, ShippedLists.FertilityLines), (ConceptionHeading, ShippedLists.ConceptionLines), (ExplicitHeading, ShippedLists.ExplicitLines),
            })
        {
            text.Append('\n').Append('[').Append(heading).Append("]\n");
            foreach (string line in lines) text.Append(Escaped(line)).Append('\n');
        }

        text.Append("""

            # Hair styles of newborns, by sex and race: one style id a line, and each newborn gets one of them. A race without a heading gets the shipped list.
            # A heading with nothing under it: the game picks from all its styles. Example (take the "# " away and put in your own ids):
            # [newborn hair, boys, 1535099-ChildrenOfKenshi.mod]
            # <id of a hair style>
            # [newborn hair, girls, 1535099-ChildrenOfKenshi.mod]
            # <id of a hair style>

            """);
        return text.ToString();
    }

    /// <summary>A text that would be read as a comment, a heading or an escape gets a <c>\</c> in front.</summary>
    private static string Escaped(string line) => line.Length > 0 && line[0] is '#' or '[' or '\\' ? "\\" + line : line;

    private enum Part { None, Skip, Hourly, Fertility, Conception, Explicit, Pace }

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
        bool paceDropped = false, strayTold = false;
        Part part = Part.None;

        if (text.Length > 0 && text[0] == '\uFEFF') text = text[1..];
        string[] rows = text.Split(["\r\n", "\n", "\r"], StringSplitOptions.None);   // "any line ends" (3.6), the old Mac's CR alone too
        for (int n = 1; n <= rows.Length; n++)
        {
            string row = rows[n - 1].Trim();
            if (row.Length == 0 || row[0] == '#') continue;

            if (row[0] == '[')
            {
                // Choice: a line that begins with [ is a heading also when its ] is missing; the name is what follows the [.
                string name = (row[^1] == ']' ? row[1..^1] : row[1..]).Trim().ToLowerInvariant();
                Part named = name switch
                {
                    HourlyHeading => Part.Hourly,
                    FertilityHeading => Part.Fertility,
                    ConceptionHeading => Part.Conception,
                    ExplicitHeading => Part.Explicit,
                    PaceHeading => Part.Pace,
                    _ => Part.None,
                };

                if (named == Part.None)
                {
                    // Choice: a heading of newborn hair styles is passed over without a word until its unit reads it (11b); every
                    // other unknown heading is logged and ignored. The texts of these two lines are a choice too: 3.6 says "logged".
                    if (!name.StartsWith(HairHeadingStart, StringComparison.Ordinal)) log.Add($"lists: unknown heading [{name}] in line {n}; ignored");
                    part = Part.Skip;
                }
                else if (!seen.Add(name))
                {
                    log.Add($"lists: heading [{name}] appears a second time in line {n}; the first one counts");
                    part = Part.Skip;
                }
                else
                {
                    part = named;
                    if (named is Part.Fertility or Part.Conception or Part.Explicit) lines[named] = [];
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
                case Part.Fertility or Part.Conception or Part.Explicit:
                    // A \ with nothing behind it is an empty line, as a text of blanks is (3.6).
                    if (row.Length > 0) lines[part].Add(row);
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

        ImmutableArray<string>? Lines(string heading, Part which)
        {
            if (!lines.TryGetValue(which, out List<string>? texts)) return null;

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
            said = Lines(ExplicitHeading, Part.Explicit);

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
        return new ListReading(hourly, fertility, conception, said, pace.ToImmutable(), log.ToImmutable(), read, refused, refused + (paceDropped ? 1 : 0));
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
