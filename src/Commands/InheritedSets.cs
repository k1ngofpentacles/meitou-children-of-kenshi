namespace MeitouChildrenOfKenshi;

/// <summary>
/// The golden sets of what a child has from its parents (design/tests.md 4.4), as they were recorded from the originals for a couple of
/// each of three races: <c>inherit-body-&lt;race&gt;</c>, <c>inherit-colours-&lt;race&gt;</c> and <c>inherit-stats-&lt;race&gt;</c>, each asked for one
/// child, and <c>inherit-body-&lt;race&gt;-parents</c> for its father and mother. They only read.
/// Choice: a child's three sets are read from the child itself, its goals, its hair and skin and its bonuses, and not from <c>cok-mix</c> and
/// <c>cok-statsplit</c>, which roll for a child nobody has: so they prove the birth and not the rule alone. Whose value it is, which no
/// child keeps, is found by asking the parents its lineage names.
/// So are <c>face</c> and <c>face-scatter</c>, the goals of the face of a Greenlander couple's boy and girl by this mod's own rule, and the couples of
/// three more recordings: <c>face-parents</c>, <c>face-scatter-parents</c> and <c>hold-parents</c> (childhood unit 13).
/// </summary>
internal static class InheritedSets
{
    private static readonly string[] Races = ["greenlander", "scorchlander", "shek"];

    private static readonly string[] HairNumbers = ["Hair Colour", "Hair Saturation", "Hair Brightness"];

    internal static void Add(CokHost host)
    {
        foreach (string race in Races)
        {
            host.Golden.Add($"inherit-body-{race}-parents", needsWorld: true, (call, who) => Parents(call, who, race));
            host.Golden.Add($"inherit-body-{race}", needsWorld: true, (call, who) => Goals(Of(call, who, race)));
            host.Golden.Add($"inherit-colours-{race}", needsWorld: true, (call, who) => Colours(Of(call, who, race)));
            host.Golden.Add($"inherit-stats-{race}", needsWorld: true, (call, who) => Stats(Of(call, who, race)));
        }

        foreach (string set in new[] { "hold-parents", "face-parents", "face-scatter-parents" })
            host.Golden.Add(set, needsWorld: true, static (call, who) => Parents(call, who, "greenlander"));
        foreach (string set in new[] { "face", "face-scatter" }) host.Golden.Add(set, needsWorld: true, static (call, who) => Face(Of(call, who, "greenlander")));
    }

    // ---- the parents ---------------------------------------------------------------------------------------------------------------------

    /// <summary>Every number the inheritance can read of the two, as <c>cok-parent</c> reads it: the sliders of the children's preset, Kenshi's 18,
    /// the belly, the face sliders, hair, skin and the 33 stats.</summary>
    private static IEnumerable<GoldenItem> Parents(CommandCall call, IReadOnlyList<CommandTarget> who, string raceKey)
    {
        if (who.Count != 2) call.Fail("this set needs a father and a mother: " + call.Spec?.Usage);

        ParentValues father = Read(call, who[0]), mother = Read(call, who[1]);
        RaceEntry race = SliderMix.ChildRace(father, mother, call.World.Races);
        if (race.Key != raceKey) throw new CommandError($"children of these two are of the race '{race.Key}', this set is of '{raceKey}'");

        // The Shek's names of the face sliders were recorded only where one of the two has the number.
        IEnumerable<string> face = FaceModel.Axes.SelectMany(static axis => new[] { axis.Male, axis.Female }).OfType<string>();
        string[] sliders = [.. (race.Preset ?? []).Select(static entry => entry.Name).Concat(SliderMix.KenshiNumbers).Append(PregnancyShape.Stomach).Concat(face)
            .Concat(face.Select(static name => FaceRule.Bone + name).Where(name => father.Floats.ContainsKey(name) || mother.Floats.ContainsKey(name)))
            .Concat(HairNumbers).Distinct(StringComparer.Ordinal)];
        foreach ((string side, ParentValues parent) in new[] { ("father", father), ("mother", mother) })
        {
            foreach (string slider in sliders) yield return new GoldenItem($"{side}/{slider}", [Text(parent.Floats.TryGetValue(slider, out float value) ? value : null)]);
            foreach ((string axis, float? value) in Skin(parent.Skin)) yield return new GoldenItem($"{side}/{axis}", [Text(value)]);
            for (int i = 0; i < StatNames.Count; i++) yield return new GoldenItem($"{side}/{StatNames.All[i]}", [Text(float.IsNaN(parent.Stats[i]) ? null : parent.Stats[i])]);
        }
    }

    // ---- the child -----------------------------------------------------------------------------------------------------------------------

    /// <summary>A child and its two parents as they would be read now, which for a child just born is as they were read.</summary>
    private readonly record struct Family(CokWorld World, Child Child, RaceEntry Race, ParentValues Father, ParentValues Mother);

    private static Family Of(CommandCall call, IReadOnlyList<CommandTarget> who, string raceKey)
    {
        if (who.Count != 1) call.Fail("this set needs one child: " + call.Spec?.Usage);

        CokWorld world = call.World;
        if (who[0].Lasting is not long lasting || !world.Children.TryGetValue(lasting, out Child? child)) throw new CommandError($"{who[0].Label} is no child of the mod's");
        if (world.Races.ByChildRace(child.RaceKey) is not { } race || race.Key != raceKey) throw new CommandError($"{who[0].Label} is of race {child.RaceKey}, this set is of '{raceKey}'");

        ParentValues Parent(PersonId? id, string side) =>
            id?.Lasting is long parent && call.Engine?.FindLasting(parent) is { } found ? Read(call, found) : throw new CommandError($"the {side} of {who[0].Name} is not in the world");
        Person? person = world.People.Find(lasting);
        return new Family(world, child, race, Parent(person?.Father, "father"), Parent(person?.Mother, "mother"));
    }

    /// <summary>The goals the body rule gave; those of the face are the port's own and stand in sets of their own.</summary>
    private static IEnumerable<GoldenItem> Goals(Family family)
    {
        foreach ((string name, GoalSource source) in Sources(family))
        {
            if (source != GoalSource.Face) yield return new GoldenItem(name, [Goal(family.Child, name), source.ToString().ToLowerInvariant()]);
        }
    }

    /// <summary>The goals the face rule gave.</summary>
    private static IEnumerable<GoldenItem> Face(Family family) =>
        Sources(family).Where(static goal => goal.Value == GoalSource.Face).Select(goal => new GoldenItem(goal.Key, [Goal(family.Child, goal.Key)]));

    private static string Goal(Child child, string name) => Text(child.Goal.TryGetValue(name, out float goal) ? goal : null);

    private static Dictionary<string, GoalSource> Sources(Family family)
    {
        (CokWorld world, Child child, RaceEntry race, ParentValues father, ParentValues mother) = family;

        // What a goal comes from hangs on the parents alone and not on a number drawn, so the rules are asked once more, with dice of their own.
        var sources = new Dictionary<string, GoalSource>(StringComparer.Ordinal);
        Dice dice = world.Dice.Apart();
        var key = new DrawKey(null, child.Lasting, 0);
        Dictionary<string, float> again = SliderMix.Goals(father, mother, world.Races, race, child.Female, dice, key, sources);
        FaceRule.Apply(again, father, mother, race, child.Female, world.Host.EditorLimits, 0, dice, key, sources);
        return sources;
    }

    private static IEnumerable<GoldenItem> Colours(Family family)
    {
        float?[] hair = family.Child.Hair is var (colour, saturation, brightness) ? [colour, saturation, brightness] : [null, null, null];
        for (int i = 0; i < HairNumbers.Length; i++)
        {
            string name = HairNumbers[i];
            yield return new GoldenItem(name, [Text(hair[i]), Whose(hair[i], family.Father.Floats.GetValueOrDefault(name, float.NaN), family.Mother.Floats.GetValueOrDefault(name, float.NaN), "father", "mother")]);
        }

        (string Axis, float? Value)[] his = [.. Skin(family.Father.Skin)], hers = [.. Skin(family.Mother.Skin)], own = [.. Skin(family.Child.Skin)];
        for (int i = 0; i < own.Length; i++) yield return new GoldenItem(own[i].Axis, [Text(own[i].Value), Whose(own[i].Value, his[i].Value ?? float.NaN, hers[i].Value ?? float.NaN, "father", "mother")]);
    }

    private static IEnumerable<GoldenItem> Stats(Family family)
    {
        for (int i = 0; i < StatNames.Count; i++)
        {
            float? bonus = family.Child.StatBonus.TryGetValue(StatNames.All[i], out float value) ? value : null;
            yield return new GoldenItem(StatNames.All[i], [Text(bonus), Whose(bonus, family.Father.Stats[i] / 10, family.Mother.Stats[i] / 10, "F", "M")]);
        }
    }

    /// <summary>The parent whose value this is; <c>-</c> when it is nobody's, or could be either's.</summary>
    private static string Whose(float? value, float his, float hers, string father, string mother)
    {
        const float Same = 1e-4f;
        bool ofHim = value is { } a && Math.Abs(a - his) <= Same, ofHer = value is { } b && Math.Abs(b - hers) <= Same;
        return ofHim == ofHer ? GoldenSets.None : ofHim ? father : mother;
    }

    private static IEnumerable<(string Axis, float? Value)> Skin(System.Numerics.Vector3? skin) =>
        [("Skin Tone/x", skin?.X), ("Skin Tone/y", skin?.Y), ("Skin Tone/z", skin?.Z)];

    private static ParentValues Read(CommandCall call, CommandTarget who) =>
        call.Engine?.Parent(who.Id) ?? throw new CommandError($"{who.Name} has no look to read, or is not in the world");

    private static string Text(float? value) => value is { } number ? GoldenSets.Number(number) : GoldenSets.None;
}
