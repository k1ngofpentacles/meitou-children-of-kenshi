namespace MeitouChildrenOfKenshi;

/// <summary>
/// The landing rule (spec/races.md 4.4, design/registry.md 4.4): the value where the newborn preset leaves a slider must be the value
/// growth expects a young child to start at, so each preset entry's <c>to</c> is set to the matching growth slider's <c>from</c>.
/// </summary>
internal static class Landing
{
    /// <summary>A new list of entries; the drafts are not changed. A warning is counted, a note is not.</summary>
    internal static (List<PresetEntry> Entries, LandingCounts Counts) Apply(
        string key, IReadOnlyList<PresetDraft> drafts, IReadOnlyList<GrowthSlider> sliders, Action<string> say)
    {
        int derived = 0, equal = 0, manual = 0, warnings = 0;
        var covered = new bool[sliders.Count];
        var entries = new List<PresetEntry>(drafts.Count);

        void Warn(string text)
        {
            warnings++;
            say($"race '{key}' landing: {text}");
        }

        foreach ((PresetEntry draft, bool manualTo) in drafts)
        {
            PresetEntry entry = draft;
            string label = Label(entry.Name, entry.Sex);
            (GrowthSlider? match, int[] matched, bool ambiguous) = Match(entry, sliders);
            foreach (int i in matched) covered[i] = true;

            if (manualTo)
            {
                manual++;
                if (match is not null && entry.To is double own && own != match.From)
                    say($"race '{key}' landing: {label} keeps its manual `to` {Raw.Show(own)} (CK `from` is {Raw.Show(match.From)})");
            }
            else if (match is not null)
            {
                if (entry.To == match.From) equal++;
                else
                {
                    entry = entry with { To = match.From };
                    derived++;
                }

                if (entry.Sex == SliderSex.Any && match.Sex != SliderSex.Any && matched.Length == 1)
                {
                    string has = match.Sex == SliderSex.Male ? "male" : "female";
                    string lacks = match.Sex == SliderSex.Male ? "female" : "male";
                    say($"race '{key}' note: {label} takes its landing value from CK's {has} slider; CK does not move it for {lacks} children");
                }
            }
            else if (ambiguous)
            {
                for (int i = 0; i < sliders.Count; i++)
                {
                    if (sliders[i].Name == entry.Name) covered[i] = true;
                }

                if (entry.To is not null)
                    Warn($"{label}: CK has separate male and female sliders with different `from` values; split the preset entry per sex or set manualTo");
            }
            else if (entry.To is not null)
            {
                Warn($"{label} has `to` but CK does not manage this slider (kept as written)");
            }

            if (entry.To is null && sliders.Any(s => s.Name == entry.Name
                    && (s.Sex == entry.Sex || s.Sex == SliderSex.Any || entry.Sex == SliderSex.Any)))
            {
                say($"race '{key}' note: {label} has no landing value although CK moves this slider");
            }

            entries.Add(entry);
        }

        for (int i = 0; i < sliders.Count; i++)
        {
            if (covered[i]) continue;

            string sex = sliders[i].Sex switch { SliderSex.Male => " (male)", SliderSex.Female => " (female)", _ => "" };
            Warn($"CK manages '{sliders[i].Name}'{sex} but the preset has no entry for it (the newborn starts at CK's `from`)");
        }

        return (entries, new LandingCounts(derived, equal, manual, warnings));
    }

    private static string Label(string name, SliderSex sex) => sex switch
    {
        SliderSex.Male => $"'{name}' (male)",
        SliderSex.Female => $"'{name}' (female)",
        _ => $"'{name}'",
    };

    /// <summary>
    /// The growth slider an entry lands on, among those of its name: the first for both sexes, the first male one, the first female
    /// one. <c>Matched</c> are the positions it covers. Ambiguous: a both-sexes entry over a male and a female slider that differ.
    /// </summary>
    private static (GrowthSlider? Match, int[] Matched, bool Ambiguous) Match(PresetEntry entry, IReadOnlyList<GrowthSlider> sliders)
    {
        int First(SliderSex sex)
        {
            for (int i = 0; i < sliders.Count; i++)
            {
                if (sliders[i].Name == entry.Name && sliders[i].Sex == sex) return i;
            }

            return -1;
        }

        int both = First(SliderSex.Any), male = First(SliderSex.Male), female = First(SliderSex.Female);

        int chosen;
        if (entry.Sex == SliderSex.Male) chosen = male >= 0 ? male : both;
        else if (entry.Sex == SliderSex.Female) chosen = female >= 0 ? female : both;
        else if (both >= 0) chosen = both;
        else if (male >= 0 && female >= 0)
        {
            return sliders[male].From == sliders[female].From ? (sliders[male], [male, female], false) : (null, [], true);
        }
        else chosen = male >= 0 ? male : female;

        return chosen >= 0 ? (sliders[chosen], [chosen], false) : (null, [], false);
    }
}
