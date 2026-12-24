namespace MeitouChildrenOfKenshi;

/// <summary>
/// Every value of every published race as the lines of the golden set <c>races</c> (design/registry.md 9.3): the same items the
/// capture from the originals printed, so the two can be compared line by line. <c>cok-golden races</c> prints them, and
/// <c>cok-races dump</c> will, with two more kinds of line for plugin tests.
/// </summary>
internal static class RaceDump
{
    private const string None = GoldenSets.None;

    internal static IEnumerable<GoldenItem> Golden(RaceRegistry registry)
    {
        foreach (RaceEntry race in registry.Order)
        {
            // R: the slider prefix is printed as it stands, so an empty one is an empty field and not "-" (9.3, "The empty sliderPrefix").
            yield return new GoldenItem($"R/{race.Key}",
            [
                race.AdultRaceId, race.ChildRaceId, race.TemplateId ?? None, race.SpawnKey ?? None, race.OffspringRace ?? None,
                Number(race.HeightFailsafe), race.SliderPrefix, Number(race.Growth.GrowthScale), race.Growth.AdultRaceName,
                Number(race.Growth.RandomRange),
            ]);

            int position = 0;
            foreach (PresetEntry preset in race.Preset ?? [])
            {
                yield return new GoldenItem($"P/{race.Key}/{++position}",
                    [preset.Name, Sex(preset.Sex), Number(preset.From), Number(preset.To), CurveName(preset.Curve)]);
            }

            position = 0;
            foreach (GrowthSlider slider in race.Growth.Sliders)
            {
                yield return new GoldenItem($"C/{race.Key}/{++position}",
                [
                    slider.Name, Sex(slider.Sex), Number(slider.From), Number(slider.To), CurveName(slider.Curve),
                    Number(slider.RandomRange), slider.Group ?? None,
                ]);
            }

            foreach ((string child, string adult) in race.Growth.HeadMap) yield return new GoldenItem($"H/{race.Key}/{child}", [adult]);

            // A: the child race of the children a woman of this adult race bears; no line when she can bear none.
            if (registry.ChildrenOf(race.AdultRaceId) is { } children) yield return new GoldenItem($"A/{race.AdultRaceId}", [children.ChildRaceId]);

            foreach (string other in race.CrossWith) yield return new GoldenItem($"X/{race.AdultRaceId}/{other}", ["1"]);
        }
    }

    private static string Number(double? value) => value is double number ? GoldenSets.Number(number) : None;

    private static string Sex(SliderSex sex) => sex switch { SliderSex.Male => "male", SliderSex.Female => "female", _ => None };

    internal static string CurveName(Curve curve) => curve switch
    {
        Curve.Smoothstep => "smoothstep",
        Curve.EaseOutQuad => "easeOutQuad",
        _ => "linear",
    };
}
