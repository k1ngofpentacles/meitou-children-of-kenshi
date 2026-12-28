namespace MeitouChildrenOfKenshi;

/// <summary>
/// The golden sets of Early Childhood and of the follow for <c>cok-golden</c> (design/tests.md 4.4; childhood unit 13): <c>hold</c> and
/// <c>follow</c>, as they were recorded from the originals for a Greenlander boy and girl with parents and a boy without. Both are asked
/// for one child at each recorded moment, with <c>more</c>, and the label is the child's: <c>cok-golden hold Tam as boy more</c>. They only
/// read.
/// Choice: which moment it is, is told by where the child stands and not by a word of the command, as in the sets of growth: a replay
/// that stands at none of them is told so.
/// </summary>
internal static class HoldSets
{
    /// <summary>The shares of Early Childhood the recording stopped at, as its keys write them; the last is 34.5 of 35 days.</summary>
    private static readonly (double Share, string Name)[] Points =
        [(0, "p0"), (0.2, "p0.2"), (0.4, "p0.4"), (0.6, "p0.6"), (0.8, "p0.8"), (34.5 / 35, "p0.986")];

    /// <summary>The days after the release at which the recording read the follow, <c>f1</c> to <c>f5</c>.</summary>
    private static readonly double[] Days = [14, 28, 42, 56, 60];

    /// <summary>How near a child has to stand to a moment to be taken for it, wider than the values' own tolerance on purpose: a replay
    /// that is a little off is then told so by the values.</summary>
    private const double Near = 0.005;

    internal static void Add(CokHost host)
    {
        host.Golden.Add("hold", needsWorld: true, Hold);
        host.Golden.Add("follow", needsWorld: true, Follow);
    }

    /// <summary>While it is held, the newborn sliders, the share and what is left of its seven stats. Just after its release the same as
    /// <c>p1</c>, where there is no multiplier any more, and what growth began with.</summary>
    private static IEnumerable<GoldenItem> Hold(CommandCall call, IReadOnlyList<CommandTarget> who)
    {
        (CokWorld world, Child child, RaceEntry race) = Of(call, who);
        if (child.Phase == Phase.Held)
        {
            double share = world.Hold.Progress(child, world.Clock.Day);
            string name = Points.FirstOrDefault(point => Math.Abs(point.Share - share) <= Near).Name
                ?? throw new CommandError($"{who[0].Name} stands at p={share:0.0000}, which is none of the recorded moments");
            return [.. Sliders(child, race, name), Item(name + "/p", share), Item(name + "/StatMult", child.HoldStatMult)];
        }

        if (child is not { Phase: Phase.Growing, HoldBornDay: double born, ReleaseDay: double released, GrowthBornDay: double grows })
            throw new CommandError($"{who[0].Name} is neither held nor released from a hold");

        double end = GrowthMath.Clamp01((released - born) / child.HoldDaysInForce);
        return
        [
            .. Sliders(child, race, "p1"), Item("p1/p", end), Item("p1/StatMult", child.HoldStatMult), Item("release/GrowthBirthDay", grows - released),
            .. race.Growth.Sliders.Where(slider => GrowthMath.Applies(slider, child.Female)).SelectMany(slider => new[]
            {
                Item("release/GrowthStart/" + slider.Name, ValueOf(child.Start, slider.Name)),
                Item("release/GrowthTarget/" + slider.Name, ValueOf(child.Target, slider.Name)),
            }),
        ];
    }

    /// <summary>On the day of the release the share of growth the follow began at, which a child without goals does not have; at each of the
    /// five moments every newborn slider, the days and the share of growth.</summary>
    private static IEnumerable<GoldenItem> Follow(CommandCall call, IReadOnlyList<CommandTarget> who)
    {
        (CokWorld world, Child child, RaceEntry race) = Of(call, who);
        if (child is not { Phase: Phase.Growing, ReleaseDay: double released }) throw new CommandError($"{who[0].Name} is not growing after a release");

        double days = world.Clock.Day - released;
        if (Math.Abs(days) <= Near) return child.FollowStartProgress is { } f0 ? [Item("f0", f0)] : [];

        int at = Array.FindIndex(Days, day => Math.Abs(day - days) <= Near);
        if (at < 0) throw new CommandError($"{who[0].Name} was released {days:0.0000} days ago, which is none of the recorded moments");

        string name = $"f{at + 1}";
        return [.. Sliders(child, race, name), Item(name + "/days", days), Item(name + "/t", world.Growth.Progress(child))];
    }

    private static (CokWorld World, Child Child, RaceEntry Race) Of(CommandCall call, IReadOnlyList<CommandTarget> who)
    {
        if (who.Count != 1) call.Fail("this set needs one child: " + call.Spec?.Usage);

        CokWorld world = call.World;
        if (who[0].Lasting is not long lasting || !world.Children.TryGetValue(lasting, out Child? child)) throw new CommandError($"{who[0].Label} is no child of the mod's");
        return (world, child, world.Races.ByChildRace(child.RaceKey) ?? throw new CommandError($"no race file has an entry for the race {child.RaceKey}"));
    }

    private static IEnumerable<GoldenItem> Sliders(Child child, RaceEntry race, string moment) =>
        (race.Preset ?? []).Where(entry => PresetRule.Applies(entry, child.Female)).Select(entry => Item($"{moment}/{entry.Name}", ValueOf(child.Rule, entry.Name)));

    private static double? ValueOf(Dictionary<string, float> values, string name) => values.TryGetValue(name, out float value) ? value : null;

    private static GoldenItem Item(string key, double? value) => new(key, [value is double number ? GoldenSets.Number(number) : GoldenSets.None]);
}
