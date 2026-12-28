using System.Globalization;

namespace MeitouChildrenOfKenshi;

/// <summary>
/// The golden sets <c>look-&lt;race&gt;-&lt;boy or girl&gt;</c> for <c>cok-golden</c> (design/tests.md 4.4; V196): what the running mod has drawn on
/// a child with inherited grown values, as <c>cok-look</c> and <c>cok-look-side</c> read it: from the character's own look record, side entry and layers,
/// never from the rule. The offline program writes the files with <see cref="Items"/> from what the rule gives, so both sides have the same keys.
/// </summary>
internal static class LookSets
{
    /// <summary>The model ages the patch was captured at.</summary>
    internal static readonly int[] Ages = [3, 6, 10, 14, 17];

    internal static readonly string[] Races = ["greenlander", "scorchlander", "shek"];

    internal static string Name(string race, bool female) => $"look-{race}-{(female ? "girl" : "boy")}";

    internal static void Add(CokHost host)
    {
        foreach (string race in Races)
            foreach (bool female in new[] { false, true })
                host.Golden.Add(Name(race, female), needsWorld: true, (call, who) => Live(call, who, race, female));
    }

    // Choice: the age is told by the look the child has, not by a word of the command, as in the growth sets: a child that did not
    // get to the age it was sent to gives an error or a key twice, and never the right keys with another age's values.
    private static IEnumerable<GoldenItem> Live(CommandCall call, IReadOnlyList<CommandTarget> who, string raceKey, bool female)
    {
        CommandTarget one = who.Count == 1 ? who[0] : throw new CommandError("this set is of one child: " + call.Spec?.Usage);
        RaceEntry race = call.World.Races.ByKey(raceKey) ?? throw new CommandError($"no race '{raceKey}' is registered");
        ILookWorld engine = call.World.LookEngine ?? throw new CommandError(CommandTable.NotReadyError);
        if (one.Lasting is not long lasting || !call.World.Children.TryGetValue(lasting, out Child? child)) throw new CommandError($"{one.Label} is no child the mod tracks");
        if (child.RaceKey != race.ChildRaceId || child.Female != female)
            throw new CommandError($"{one.Label} is a {(child.Female ? "girl" : "boy")} of race {child.RaceKey}, this set is of a {(female ? "girl" : "boy")} of {race.ChildRaceId}");

        LookBody body = engine.Look(one.Id) ?? throw new CommandError($"{one.Label} is not in the world");
        // With cok-baby-age the look is of that age, which no set is read at.
        double drawn = child.Model.BabyAge ?? child.Model.DrawnAge;
        int age = Array.Find(Ages, a => a == drawn);
        if (age == 0) throw new CommandError(string.Create(CultureInfo.InvariantCulture, $"{one.Label} is drawn at {drawn}, this set is read at {string.Join(", ", Ages)}"));

        return Items(child, age, race, body.Record?.Floats, body.Side, engine.LayersOf(body.Id));
    }

    /// <summary>
    /// The lines of one age. Left out by design/tests.md 4.4: a slider with neither target nor goal, and the layer <c>PubUp</c> after 16.
    /// Choice: the design names only the key <c>goal/&lt;name&gt;</c>. The others put the kind of value first, because a tolerance
    /// of a golden file goes by the start of the key; the goals come with the first age, once.
    /// </summary>
    internal static IEnumerable<GoldenItem> Items(Child child, int age, RaceEntry race, IReadOnlyDictionary<string, float>? drawn, LookSide? side,
        IReadOnlyList<(int Bulges, float Strength)> layers)
    {
        static GoldenItem Item(string key, double? value) => new(key, [value is double number ? GoldenSets.Number(number) : GoldenSets.None]);

        if (age == Ages[0])
            foreach ((string name, float goal) in child.Goal) yield return Item("goal/" + name, goal);

        // Rule 1 a target, rule 2 a goal, 0 the missing one of a pair whose other one has either.
        foreach (string name in ChildLook.ModelNames(child.Female, ChildLook.BoneNamed(race)))
            if (ChildLook.AnchorOf(child, name, race) is { Rule: <= 2 }) yield return Item($"slider/{age}/{name}", drawn is not null && drawn.TryGetValue(name, out float value) ? value : null);

        // A factor that is not there changes nothing: 100. The tie of a girl's breast bone is a share, and none is 0 (V187).
        foreach (string name in BoneFactors.Names.Append(BoneFactors.BreastTie))
            yield return Item($"factor/{age}/{name}", side is not null && side.Factors.TryGetValue(name, out float factor) ? factor : name == BoneFactors.BreastTie ? 0 : 100);
        yield return Item($"step/{age}/chest", side?.ChestStep ?? 0);
        yield return Item($"step/{age}/navel", side?.NavelStep ?? 0);

        for (int i = 0; i < LookLayers.Names.Count; i++)
        {
            if (LookLayers.Names[i] == "PubUp" && age > 16) continue;

            (int bulges, float strength) = i < layers.Count ? layers[i] : (0, 0f);
            yield return Item($"bulges/{age}/{LookLayers.Names[i]}", bulges);
            yield return Item($"strength/{age}/{LookLayers.Names[i]}", bulges > 0 ? strength : null);
        }
    }
}
