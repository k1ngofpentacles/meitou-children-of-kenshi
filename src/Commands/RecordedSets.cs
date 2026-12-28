using Meitou.Simulation.Bodies;

namespace MeitouChildrenOfKenshi;

/// <summary>
/// The golden sets of the look's curve, of the family tree (<c>kin</c>) and of growth for <c>cok-golden</c> (design/tests.md 4.4; W-12): <c>curve</c>, and for each
/// race of the originals <c>growth-rolls-&lt;race&gt;-inputs</c>, <c>growth-rolls-&lt;race&gt;</c> and <c>growth-end-&lt;race&gt;</c>.
/// The three sets of the Bloodline panel (<c>panel-faithful</c>, <c>panel-meitou</c>, <c>panel-rows</c>) are its fourteen rows.
/// They only read. A set that asks about characters names each by its sex, <c>boy</c> or <c>girl</c>, as the recorded files do.
/// And the two of the pregnancy's shape, <c>preg</c> and <c>preg-parents</c>, each about one woman.
/// </summary>
internal static class RecordedSets
{
    /// <summary>The races the originals were recorded for: the keys of the four built-in race files.</summary>
    private static readonly string[] Races = ["greenlander", "scorchlander", "shek", "cannibal"];

    /// <summary>The shares of growth the capture stopped at, as its keys write them.</summary>
    private static readonly (double Share, string Name)[] Moments = [(0.25, "t0.25"), (0.5, "t0.5"), (0.75, "t0.75"), (0.9, "t0.9"), (0.99, "t0.99")];

    /// <summary>How near the last update has to lie to a moment to be taken for it. Wider than the values' own tolerance allows on
    /// purpose: a replay that is a little off is then told so by the values and not by missing keys.</summary>
    private const double MomentTolerance = 0.0005;

    internal static void Add(CokHost host)
    {
        // The curve is made from fixed tables alone, as cok-curve is.
        host.Golden.Add("curve", needsWorld: false, static (_, _) => Curve(shek: false));
        host.Golden.Add("curve-shek", needsWorld: false, static (_, _) => Curve(shek: true));
        host.Golden.Add("kin", needsWorld: true, Kin);
        foreach (string set in new[] { "panel-faithful", "panel-meitou", "panel-rows" }) host.Golden.Add(set, needsWorld: true, Panel);
        host.Golden.Add("preg", needsWorld: true, Preg);
        host.Golden.Add("preg-parents", needsWorld: true, PregParents);
        foreach (string race in Races)
        {
            host.Golden.Add($"growth-rolls-{race}-inputs", needsWorld: true, (call, who) => Each(call, who, race, Inputs));
            host.Golden.Add($"growth-rolls-{race}", needsWorld: true, (call, who) => Each(call, who, race, Rolls));
            host.Golden.Add($"growth-end-{race}", needsWorld: true, (call, who) => Each(call, who, race, End));
        }
    }

    /// <summary>Every modelled key of both sexes of a people at each year from 3 to 18, and 100 for a bone factor without a row.</summary>
    private static IEnumerable<GoldenItem> Curve(bool shek)
    {
        foreach (bool female in new[] { false, true })
        {
            IEnumerable<string> rows = GrowthCurve.ModelledKeys(female, shek);
            IEnumerable<string> bones = BoneFactors.Names.Select(name => BoneFactors.Prefix + name).Where(key => !GrowthCurve.IsModelled(female, shek, key));
            foreach (string key in rows.Concat(bones))
            {
                for (int age = (int)GrowthCurve.StartAge; age <= (int)GrowthCurve.AdultAge; age++)
                {
                    double value = GrowthCurve.IsModelled(female, shek, key)
                        ? GrowthCurve.Value(female, shek, key, age)
                        : BoneFactors.Drawn(female, shek, key[BoneFactors.Prefix.Length..], age);
                    yield return Item($"curve/{(female ? "F" : "M")}/{key}/{age}", value);
                }
            }
        }
    }

    /// <summary>One question of the family tree, 1 for related and 0 for not, as the original's test printed it; the label is the whole
    /// key (design/tests.md 3.2), so <c>cok-golden kin A B as siblings</c>.</summary>
    private static IEnumerable<GoldenItem> Kin(CommandCall call, IReadOnlyList<CommandTarget> who)
    {
        if (who.Count != 2) call.Fail("this set needs two characters: " + call.Spec?.Usage);
        if (who[0].Lasting is not long a || who[1].Lasting is not long b) throw new CommandError("both characters need a lasting id");

        // The original's depth, whatever the setting says: the recorded answers were made with it.
        bool related = call.World.People.Related(PersonId.Of(a), PersonId.Of(b), Kinship.MaxGenerations, out _, out _, out _);
        yield return new GoldenItem("", [related ? "1" : "0"]);
    }

    /// <summary>
    /// The fourteen rows of the Bloodline panel for one character, the list at its first line, as a player reads them (design/tests.md 4.4):
    /// <c>cok-golden panel-rows Mu as closed more</c>.
    /// Choice: the texts themselves and not what is drawn, which is <c>cok-panel-text</c>'s; so a scenario can hold them without the panel, and
    /// in a suspended world too. The three sets differ in nothing but the recording.
    /// </summary>
    private static IEnumerable<GoldenItem> Panel(CommandCall call, IReadOnlyList<CommandTarget> who)
    {
        if (who.Count != 1) call.Fail("this set needs one character: " + call.Spec?.Usage);

        PanelView view = PanelRows.Build(call.World, who[0].Id) ?? throw new CommandError($"{who[0].Label} is not in the world");
        PanelPage page = PanelRows.Page(view, 0, call.Host.Tr);
        return page.Rows.Select(static (row, i) => new GoldenItem($"row{i + 1}", [PanelRows.Read(row)]));
    }

    // ---- the pregnancy's shape -----------------------------------------------------------------------------------------------------

    /// <summary>What is on her now; the label is the percent of the term, which the caller has set: <c>cok-golden preg Mu as 45 more</c>.</summary>
    private static IEnumerable<GoldenItem> Preg(CommandCall call, IReadOnlyList<CommandTarget> who)
    {
        (_, ILookWorld engine, LookBody body) = Woman(call, who);
        PregnancyDrawn drawn = PregnancyDrawn.Of(engine, body);
        yield return Item("stomach", drawn.Stomach);
        yield return Item("waist", drawn.Waist);
        yield return Item("posture", drawn.Posture);
        yield return Item("belly", drawn.Belly);
        yield return Item("breast", drawn.Breast);
        yield return Item("navel", drawn.Navel);
    }

    /// <summary>The mother's own four sliders. Choice: of her look record as it is, with the kept own values before it while a shape is on her;
    /// design/tests.md 4.4 has the set printed "as cok-parent reads them", which is from her kept look, a look taken before this test gives
    /// her the recorded numbers and never read by a pregnancy's shape.</summary>
    private static IEnumerable<GoldenItem> PregParents(CommandCall call, IReadOnlyList<CommandTarget> who)
    {
        (CommandTarget her, _, LookBody body) = Woman(call, who);
        Cycle? woman = her.Lasting is long lasting ? call.World.Women.GetValueOrDefault(lasting) : null;
        foreach (string slider in new[] { "Breast size", PregnancyShape.Posture, PregnancyShape.Stomach, PregnancyShape.Waist })
            yield return Item("mother/" + slider, Of(woman?.OwnShape, slider) ?? Of(body.Record?.Floats, slider));
    }

    private static (CommandTarget Who, ILookWorld Engine, LookBody Body) Woman(CommandCall call, IReadOnlyList<CommandTarget> who)
    {
        if (who.Count != 1) call.Fail("this set needs one woman: " + call.Spec?.Usage);

        ILookWorld engine = call.World.LookEngine ?? throw new CommandError(CommandTable.NotReadyError);
        return (who[0], engine, engine.Look(who[0].Id) ?? throw new CommandError($"{who[0].Label} is not in the world"));
    }

    // ---- growth ------------------------------------------------------------------------------------------------------------------

    private delegate IEnumerable<GoldenItem> OfOne(CokWorld world, CommandTarget who, GrowthBody body, RaceEntry race);

    private static IEnumerable<GoldenItem> Each(CommandCall call, IReadOnlyList<CommandTarget> who, string raceKey, OfOne items)
    {
        if (who.Count == 0) call.Fail("this set needs a character: " + call.Spec?.Usage);

        CokWorld world = call.World;
        RaceEntry race = world.Races.ByKey(raceKey) ?? throw new CommandError($"no race '{raceKey}' is registered");
        IGrowthWorld engine = world.Growth.Engine ?? throw new CommandError(CommandTable.NotReadyError);
        var all = new List<GoldenItem>();
        foreach (CommandTarget one in who)
        {
            GrowthBody body = (one.Id.IsNone ? null : engine.Body(one.Id)) ?? throw new CommandError($"{one.Label} is not in the world");
            all.AddRange(items(world, one, body, race));
        }

        return all;
    }

    /// <summary>The child before its tagging: the sliders as its look record has them, the stats, the limbs' maxima, the head.</summary>
    private static IEnumerable<GoldenItem> Inputs(CokWorld world, CommandTarget who, GrowthBody body, RaceEntry race)
    {
        NeedRace(who, body, race.ChildRaceId);

        // Choice: refused once growth or the hold has the child, unless cok-untag stopped it and took the ramps back: the stats and the
        // limbs then carry a multiplier, and the look record may hold drawn values. A spawned child is tagged in its first step.
        if (who.Lasting is long lasting && world.Children.TryGetValue(lasting, out Child? child) && !child.Has(ChildFlags.GrowthOff))
            throw new CommandError($"{who.Label} is tagged already: this set is read before the tagging, or after cok-untag");

        string sex = Sex(body.Female);
        foreach (string slider in Sliders(race, body.Female)) yield return Item($"{sex}/{slider}", Of(body.Look, slider));
        foreach (GoldenItem item in Body(sex, body)) yield return item;
    }

    /// <summary>
    /// A growing child, as its last update left it. Choice: which keys are printed is told by where that update stood, and not by a
    /// word of the command, because a label stands in front of the whole key and the moment stands behind the sex: at one of the
    /// five moments the sliders of that moment, anywhere else the birth day, the starts and the targets. So the set is asked for once
    /// after the tagging and once at each moment, with <c>more</c>. No recorded child was tagged at one of the moments.
    /// </summary>
    private static IEnumerable<GoldenItem> Rolls(CokWorld world, CommandTarget who, GrowthBody body, RaceEntry race)
    {
        NeedRace(who, body, race.ChildRaceId);
        if (who.Lasting is not long lasting || !world.Children.TryGetValue(lasting, out Child? child)
            || child is not { Phase: Phase.Growing, GrowthBornDay: double born, LastGrowthDay: double last })
            throw new CommandError($"{who.Label} is not growing");

        string sex = Sex(child.Female);
        double share = GrowthMath.Progress(last, born, child.DaysInForce);
        string? moment = Moments.FirstOrDefault(m => Math.Abs(m.Share - share) <= MomentTolerance).Name;
        if (moment is not null)
        {
            foreach (string slider in Sliders(race, child.Female)) yield return Item($"{sex}/{moment}/{slider}", Of(child.Rule, slider));
            yield break;
        }

        // The day of the last update is the day of the tagging, whose own update it was, however many ticks have passed since.
        yield return Item($"{sex}/birthday", born - last);
        foreach (string slider in Sliders(race, child.Female))
        {
            yield return Item($"{sex}/start/{slider}", Of(child.Start, slider));
            yield return Item($"{sex}/target/{slider}", Of(child.Target, slider));
        }
    }

    /// <summary>The same character grown: its race and head, its genes' sliders (the look record holds drawn values, answer 87), the
    /// stats and the limbs' maxima.</summary>
    private static IEnumerable<GoldenItem> End(CokWorld world, CommandTarget who, GrowthBody body, RaceEntry race)
    {
        NeedRace(who, body, race.AdultRaceId);
        if (who.Lasting is not long lasting || !world.Genes.TryGetValue(lasting, out Genes? genes)) throw new CommandError($"{who.Label} has no genes: it did not grow up here");

        string sex = Sex(body.Female);
        yield return new GoldenItem($"{sex}/race", [body.RaceId]);
        foreach (string slider in Sliders(race, body.Female)) yield return Item($"{sex}/{slider}", Of(genes.Targets, slider));
        foreach (GoldenItem item in Body(sex, body)) yield return item;
    }

    /// <summary>What the sets before and after growth share: the head, the 33 stats, and the parts' maxima under their numbers from 1.</summary>
    private static IEnumerable<GoldenItem> Body(string sex, GrowthBody body)
    {
        yield return new GoldenItem($"{sex}/head", [body.Head ?? GoldenSets.None]);
        for (int i = 0; i < StatNames.Count; i++) yield return Item($"{sex}/stat/{StatNames.All[i]}", body.Stats?.Stored(StatNames.Engine[i]));

        IReadOnlyList<HealthPart> parts = body.Parts ?? [];
        for (int i = 0; i < parts.Count; i++) yield return Item($"{sex}/limb/{i + 1}", parts[i].StoredMaxHp);
    }

    /// <summary>A set is of one race. Asked about another, or before the race change, it would print keys that look right.</summary>
    private static void NeedRace(CommandTarget who, GrowthBody body, string raceId)
    {
        if (body.RaceId != raceId) throw new CommandError($"{who.Label} is of race {body.RaceId}, this set is of {raceId}");
    }

    private static IEnumerable<string> Sliders(RaceEntry race, bool female) =>
        race.Growth.Sliders.Where(slider => GrowthMath.Applies(slider, female)).Select(slider => slider.Name);

    private static string Sex(bool female) => female ? "girl" : "boy";

    private static double? Of(IReadOnlyDictionary<string, float>? values, string name) =>
        values is not null && values.TryGetValue(name, out float value) ? value : null;

    private static GoldenItem Item(string key, double? value) => new(key, [value is double number ? GoldenSets.Number(number) : GoldenSets.None]);
}
