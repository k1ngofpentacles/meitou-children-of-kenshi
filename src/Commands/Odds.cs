using System.Globalization;

namespace MeitouChildrenOfKenshi;

/// <summary>One draw of a part of <c>cok-odds</c>: its number, and the name of its outcome where the draw decides between some.</summary>
public readonly record struct OddsDraw(double Value, string? Outcome = null);

/// <summary>
/// A part of <c>cok-odds</c>: reads its own words, the call's from <see cref="OddsParts.FirstWord"/> on, and gives what draws once for an
/// entity. It draws from the dice it is handed and from no others, and changes nothing of the world.
/// </summary>
public delegate Func<long, OddsDraw> OddsPart(CommandCall call, Dice dice);

/// <summary>
/// The frame of <c>cok-odds</c> (design/tests.md 3.2, decision V91): runs a draw many times and writes how the numbers are spread. Each
/// part is added by the unit that owns its draw. One object for the run of the game, held by <see cref="CokHost"/>.
/// </summary>
public sealed class OddsParts
{
    /// <summary>The first entity drawn for. No character has a lasting id this low by chance, and none is looked up.</summary>
    public const long FirstEntity = 900;

    /// <summary>Where the words of a part begin.
    /// Choice: <c>cok-odds &lt;what&gt; &lt;n&gt;</c> and then the part's words, after the usage in the catalogue; its list of the parts writes their
    /// words right behind the name.</summary>
    public const int FirstWord = 2;

    /// <summary>Choice: the most draws of one command. The game stands still while they are made.</summary>
    public const long Most = 1_000_000;

    private readonly Dictionary<string, (string Words, OddsPart Part)> _parts = new(StringComparer.Ordinal);

    /// <param name="words">The words of the part as its usage shows them; empty for none.</param>
    public void Add(string what, string words, OddsPart part) => _parts.Add(what, (words, part));

    public void Run(CommandCall call)
    {
        string what = call.Word(0);
        if (!_parts.TryGetValue(what, out var entry))
            throw new CommandError($"no odds of '{what}' (there are: {string.Join(", ", _parts.OrderBy(static p => p.Key, StringComparer.Ordinal).Select(static p => $"{p.Key} {p.Value.Words}".TrimEnd()))})");

        long n = call.Whole(1);
        if (n is < 1 or > Most) call.Fail($"'{call.Word(1)}' is not a number of draws from 1 to {Most}");

        // Dice of its own with the world's seed and number of the load: a list of cok-dice would be used up, and it is hashed how far.
        // Choice: so the lists of cok-dice do not count here. The text says "without changing anything", and of a list that it replaces
        // every draw of its kind.
        Func<long, OddsDraw> draw = entry.Part(call, call.World.Dice.Apart());
        double mean = 0, squares = 0, min = double.PositiveInfinity, max = double.NegativeInfinity;
        var outcomes = new SortedDictionary<string, long>(StringComparer.Ordinal);
        for (long i = 0; i < n; i++)
        {
            (double value, string? outcome) = draw(FirstEntity + i);

            // Welford's sums: the plain sum of squares loses the spread of numbers that lie close together.
            double off = value - mean;
            mean += off / (i + 1);
            squares += off * (value - mean);
            min = Math.Min(min, value);
            max = Math.Max(max, value);
            if (outcome is not null) outcomes[outcome] = outcomes.GetValueOrDefault(outcome) + 1;
        }

        // Choice: four decimals, and sd is that of the draws themselves (divided by n, so 0 for one draw).
        call.Line(string.Create(CultureInfo.InvariantCulture, $"odds {what} n={n} mean={mean:F4} min={min:F4} max={max:F4} sd={Math.Sqrt(squares / n):F4}"));

        // Choice: one line for each outcome that came up, in the order of their names; the design says "a count for each outcome".
        foreach ((string outcome, long count) in outcomes) call.Line(string.Create(CultureInfo.InvariantCulture, $"outcome {outcome} = {count}"));
    }

    internal void AddCommand(CommandTable table)
    {
        table.Add(new CommandSpec("cok-odds", "cok-odds <what> <n> ...",
            "makes a draw of the mod's n times without changing anything, and shows the mean, the limits, the spread and how often each outcome came",
            CommandClass.R, Run));

        // Choice: this part is here and not with a later unit. V91 gives each part to the unit that owns its draw, and the unit that owns
        // this one was built before the frame was.
        Add("targets", "<race> <slider>", static (call, dice) => call.World.Growth.OddsOfTarget(call.Word(FirstWord), call.Rest(FirstWord + 1), dice));
    }
}
