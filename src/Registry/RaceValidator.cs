using System.Globalization;

namespace MeitouChildrenOfKenshi;

/// <summary>A preset entry as its file wrote it, before the landing rule.</summary>
internal sealed record PresetDraft(PresetEntry Entry, bool ManualTo);

/// <summary>A submission that passed every check, before conflicts and landing.</summary>
internal sealed record Candidate(
    long Position, FileOrigin Origin, string Source, bool Builtin, double Seq,
    string Key, string AdultRaceId, string ChildRaceId, string? OffspringRace, string? TemplateId, string? SpawnKey,
    double? HeightFailsafe, string SliderPrefix, IReadOnlyList<string> CrossWith,
    IReadOnlyList<PresetDraft>? Preset, GrowthEntry Growth, IReadOnlyList<KeyValuePair<string, GrowthOverride>> Overrides);

/// <summary>
/// The checks of one race submission: their order, defaults and messages are those of spec/races.md 4.1 and 4.2, word for word,
/// with the additions of design/registry.md 4.1.
/// </summary>
internal static class RaceValidator
{
    private sealed class Rejection(string place, string message) : Exception($"rejected {place}: {message}");

    /// <summary>Null when a check failed; <paramref name="rejection"/> is then the line to log. <paramref name="say"/> takes the
    /// lines that do not reject.</summary>
    internal static Candidate? Validate(RawSubmission submission, Action<string> say, out string? rejection)
    {
        rejection = null;
        try
        {
            return new Reading(submission, say).Read();
        }
        catch (Rejection e)
        {
            rejection = e.Message;
            return null;
        }
    }

    private sealed class Reading(RawSubmission submission, Action<string> say)
    {
        private string _source = "";
        private string _place = "";

        internal Candidate Read()
        {
            if (submission.Value is not RawTable sub)
                throw new Rejection($"submission {submission.Position.ToString(CultureInfo.InvariantCulture)}", "not a table");

            _source = Raw.Text(sub.Get("source")) ?? $"unknown source #{submission.Position.ToString(CultureInfo.InvariantCulture)}";
            _place = $"'{_source}'";

            if (sub.Get("schema") is not 1.0)
                Fail($"unknown schema {Raw.Show(sub.Get("schema"))} (this core understands schema 1)");

            double seq = Raw.Number(sub.Get("seq")) ?? submission.Position;
            bool builtin = sub.Get("builtin") is true;

            RawTable race = sub.Get("race") as RawTable ?? Fail<RawTable>("`race` is not a table");
            string key = Required(race, "key");
            string adultRace = Required(race, "adultRaceID");
            string childRace = Required(race, "childRaceID");
            _place = $"'{_source}' (race '{key}')";

            string? offspring = null;
            if (race.Get("offspringRace") is { } wanted)
            {
                offspring = Raw.Text(wanted) ?? Fail<string>("`offspringRace` must be the key of another race (text)");
                if (offspring == key) Fail("`offspringRace` names the race itself: leave it out");
            }

            string? template = offspring is null || race.Get("templateID") is not null ? Required(race, "templateID") : null;
            string? spawnKey = offspring is null || race.Get("spawnKey") is not null ? Required(race, "spawnKey") : null;

            double? heightFailsafe = null;
            if (race.Get("heightFailsafe") is { } height)
                heightFailsafe = Raw.Number(height) ?? Fail<double>("`heightFailsafe` must be a number");

            string prefix = "";
            if (race.Get("sliderPrefix") is { } wantedPrefix)
                prefix = wantedPrefix as string ?? Fail<string>("`sliderPrefix` must be text");

            List<string> crossWith = CrossWith(race.Get("crossWith"));

            List<RawTable>? preset = null;
            List<PresetEntry>? presetEntries = null;
            if (offspring is null || race.Get("preset") is not null) (preset, presetEntries) = Preset(race.Get("preset"));

            RawTable ck = race.Get("ck") as RawTable ?? Fail<RawTable>("`ck` (the growth entry) is missing");
            if (ck.Get("growthDays") is not null && ck.Get("growthScale") is null)
                Fail("ck.growthDays no longer exists: use ck.growthScale (a multiplier of GrowthManager's global GROWTH_DAYS; "
                    + "1.0 = the global time)");

            double growthScale = Raw.Number(ck.Get("growthScale")) is double scale && scale > 0 ? scale
                : Fail<double>("ck.growthScale must be a number above 0 (1.0 = the global growth time)");
            string adultName = Raw.Text(ck.Get("adultRaceName")) ?? Fail<string>("ck.adultRaceName is missing");
            string ckAdultRace = Raw.Text(ck.Get("adultRaceID")) ?? Fail<string>("ck.adultRaceID is missing");
            if (ckAdultRace != adultRace)
                Fail($"ck.adultRaceID ('{ckAdultRace}') differs from adultRaceID ('{adultRace}')");

            (List<RawTable> sliderTables, List<GrowthSlider> sliders) = Sliders(ck.Get("sliders"));
            Dictionary<string, string> headMap = HeadMap(ck.Get("headMap"));

            if (ck.Get("statEnd") is { } statEndValue && statEndValue is not RawTable)
                Fail("ck.statEnd must be a table (or left out)");

            double? randomRange = null;
            if (ck.Get("randomRange") is { } range)
                randomRange = Raw.Number(range) ?? Fail<double>("ck.randomRange must be a number");

            var overrides = Overrides(ck.Get("npcOverrides"));

            // From here on nothing rejects: the fields the original does not check (design/registry.md 4.1).
            List<PresetDraft>? drafts = presetEntries?.Select((entry, i) => new PresetDraft(
                entry with { Curve = CurveOf(preset![i].Get("curve"), $"preset entry '{entry.Name}' curve") },
                Raw.Truthy(preset[i].Get("manualTo")))).ToList();

            ReadSliderExtras(sliders, sliderTables);
            Curve statCurve = CurveOf(ck.Get("statCurve"), "ck.statCurve");
            Dictionary<string, double>? statEnd = StatEnd(ck.Get("statEnd") as RawTable);
            HashSet<string> statRevert = StatRevert(ck.Get("statRevert"));
            bool swap = ck.Get("swapOnMaturity") is not false;

            var growth = new GrowthEntry(childRace, adultRace, growthScale, adultName, sliders, randomRange, headMap,
                statEnd, statCurve, statRevert, swap);

            return new Candidate(submission.Position, submission.Origin, _source, builtin, seq, key, adultRace, childRace,
                offspring, template, spawnKey, heightFailsafe, prefix, crossWith, drafts, growth, overrides);
        }

        private void Fail(string message) => throw new Rejection(_place, message);

        private T Fail<T>(string message) => throw new Rejection(_place, message);

        private string Required(RawTable race, string field) =>
            Raw.Text(race.Get(field)) ?? Fail<string>($"missing or invalid `{field}` (needs a text value)");

        private List<string> CrossWith(object? value)
        {
            if (value is null) return [];
            if (value is not RawTable) Fail("`crossWith` must be a list of adult race IDs");

            return [.. Raw.List(value).Select((entry, i) =>
                Raw.Text(entry) ?? Fail<string>($"`crossWith` entry {i + 1} is not a text value"))];
        }

        private (List<RawTable>, List<PresetEntry>) Preset(object? value)
        {
            List<object> list = Raw.List(value);
            // Choice, here and for ck.sliders: empty means nothing at position 1. spec/races.md 4.1 says "when Lua's length operator
            // gives 0", which can differ only for a list with a gap at position 1.
            if (list.Count == 0) Fail("`preset` must be a non-empty list");

            var tables = new List<RawTable>();
            var entries = new List<PresetEntry>();
            for (int i = 0; i < list.Count; i++)
            {
                RawTable entry = list[i] as RawTable ?? Fail<RawTable>($"preset entry {i + 1} is not a table");
                string name = Raw.Text(entry.Get("name")) ?? Fail<string>($"preset entry {i + 1} has no `name`");
                double from = Raw.Number(entry.Get("from"))
                    ?? Fail<double>($"preset entry {i + 1} ('{name}') has no numeric `from`");

                double? to = null;
                if (entry.Get("to") is { } wanted)
                    to = Raw.Number(wanted) ?? Fail<double>($"preset entry '{name}': `to` must be a number");

                SliderSex sex = entry.Get("sex") switch
                {
                    null => SliderSex.Any,
                    "male" => SliderSex.Male,
                    "female" => SliderSex.Female,
                    _ => Fail<SliderSex>($"preset entry '{name}': `sex` must be \"male\" or \"female\" (or omitted)"),
                };

                tables.Add(entry);
                entries.Add(new PresetEntry(name, sex, from, to, Curve.Linear));
            }

            return (tables, entries);
        }

        private (List<RawTable>, List<GrowthSlider>) Sliders(object? value)
        {
            List<object> list = Raw.List(value);
            if (list.Count == 0) Fail("ck.sliders must be a non-empty list");

            var tables = new List<RawTable>();
            var sliders = new List<GrowthSlider>();
            for (int i = 0; i < list.Count; i++)
            {
                RawTable entry = list[i] as RawTable ?? Fail<RawTable>($"ck slider {i + 1} is not a table");
                string name = Raw.Text(entry.Get("name")) ?? Fail<string>($"ck slider {i + 1} has no `name`");

                string numbers = $"ck slider '{name}' needs numeric `from` and `to`";
                double from = Raw.Number(entry.Get("from")) ?? Fail<double>(numbers);
                double to = Raw.Number(entry.Get("to")) ?? Fail<double>(numbers);

                SliderSex sex = entry.Get("sex") switch
                {
                    null or "both" => SliderSex.Any,
                    "male" => SliderSex.Male,
                    "female" => SliderSex.Female,
                    _ => Fail<SliderSex>($"ck slider '{name}': `sex` must be male, female or both"),
                };

                tables.Add(entry);
                sliders.Add(new GrowthSlider(name, sex, from, to, Curve.Linear, null, null));
            }

            return (tables, sliders);
        }

        private Dictionary<string, string> HeadMap(object? value)
        {
            var map = new Dictionary<string, string>(StringComparer.Ordinal);
            if (value is null) return map;

            RawTable table = value as RawTable ?? Fail<RawTable>("ck.headMap must be a table");
            foreach ((object key, object? head) in table.Pairs)
            {
                if (Raw.Text(key) is not { } child || Raw.Text(head) is not { } adult)
                {
                    Fail("ck.headMap holds a non-text entry");
                    break;
                }
                map[child] = adult;
            }

            return map;
        }

        /// <summary>A bad entry is dropped with a line and the race stays accepted.</summary>
        private List<KeyValuePair<string, GrowthOverride>> Overrides(object? value)
        {
            var overrides = new List<KeyValuePair<string, GrowthOverride>>();
            if (value is null) return overrides;

            RawTable table = value as RawTable ?? Fail<RawTable>("ck.npcOverrides must be a table (or left out)");
            foreach ((object key, object? entry) in table.Pairs)
            {
                string? why = null;
                if (Raw.Text(key) is not { } id) why = "the key is not a text value";
                else if (entry is not RawTable fields) why = "the value is not a table";
                else if (fields.Get("growthTimeMultiplier") is "full")
                    overrides.Add(new(id, new GrowthOverride(null, true, _source)));
                else if (Raw.Number(fields.Get("growthTimeMultiplier")) is double multiplier && multiplier > 0)
                    overrides.Add(new(id, new GrowthOverride(multiplier, false, _source)));
                else why = "growthTimeMultiplier must be a number above 0 or \"full\"";

                if (why is not null) say($"{_place}: ck.npcOverrides entry '{Raw.Show(key)}' dropped: {why}");
            }

            return overrides;
        }

        private void Dropped(string field, string why) => say($"{_place}: {field} dropped: {why}");

        private Curve CurveOf(object? value, string field)
        {
            switch (value)
            {
                case null or "linear": return Curve.Linear;
                case "smoothstep": return Curve.Smoothstep;
                case "easeOutQuad": return Curve.EaseOutQuad;
                default:
                    say($"{_place}: {field} '{Raw.Show(value)}' is not a known curve: linear is used");
                    return Curve.Linear;
            }
        }

        private void ReadSliderExtras(List<GrowthSlider> sliders, List<RawTable> tables)
        {
            // Choice: the "dropped" lines come entry by entry (curve, randomRange, group); no design line gives an order.
            var shared = new List<RawTable>();
            for (int i = 0; i < sliders.Count; i++)
            {
                string name = sliders[i].Name;
                Curve curve = CurveOf(tables[i].Get("curve"), $"ck slider '{name}' curve");

                double? range = null;
                if (tables[i].Get("randomRange") is { } wanted)
                {
                    range = Raw.Number(wanted);
                    if (range is null) Dropped($"ck slider '{name}' randomRange", "it must be a number");
                }

                string? group = Group(tables[i].Get("group"), name, shared);
                sliders[i] = sliders[i] with { Curve = curve, RandomRange = range, Group = group };
            }
        }

        /// <summary>The original uses a group only as a shared key, so any value serves; nil and false are none.</summary>
        private string? Group(object? value, string slider, List<RawTable> shared)
        {
            switch (value)
            {
                case null or false: return null;
                case string text: return text;
                case double or true: return Raw.Show(value);
                case RawTable table:
                    if (!shared.Contains(table)) shared.Add(table);
                    return "table#" + (shared.IndexOf(table) + 1).ToString(CultureInfo.InvariantCulture);
                default:
                    Dropped($"ck slider '{slider}' group", "it must be text");
                    return null;
            }
        }

        private Dictionary<string, double>? StatEnd(RawTable? table)
        {
            if (table is null) return null;

            var ends = new Dictionary<string, double>(StringComparer.Ordinal);
            foreach ((object key, object? value) in table.Pairs)
            {
                string field = $"ck.statEnd '{Raw.Show(key)}'";
                if (Raw.Text(key) is not { } group)
                {
                    Dropped(field, "the key is not a text value");
                    continue;
                }

                // A text that reads as a number is taken, because Lua's arithmetic takes it.
                double? end = Raw.Number(value);
                if (value is string text && double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out double parsed)
                    && double.IsFinite(parsed))
                {
                    end = parsed;
                }

                if (end is not double number)
                {
                    Dropped(field, "it must be a number");
                    continue;
                }

                if (number <= 0) say($"{_place}: {field} is {Raw.Show(number)}; it should be above 0");
                ends[group] = number;
            }

            return ends;
        }

        private HashSet<string> StatRevert(object? value)
        {
            var revert = new HashSet<string>(StringComparer.Ordinal);
            if (value is null or false) return revert;
            if (value is not RawTable)
            {
                Dropped("ck.statRevert", "it must be a list");
                return revert;
            }

            List<object> list = Raw.List(value);
            for (int i = 0; i < list.Count; i++)
            {
                if (Raw.Text(list[i]) is { } group) revert.Add(group);
                else Dropped($"ck.statRevert entry {i + 1}", "it must be text");
            }

            return revert;
        }
    }
}
