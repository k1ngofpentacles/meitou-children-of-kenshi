namespace MeitouChildrenOfKenshi;

/// <summary>What resolving the race submissions gives. Origins: the file of each published race, by key.</summary>
internal sealed record ResolvedRaces(
    IReadOnlyList<RaceEntry> Order,
    IReadOnlyDictionary<string, GrowthOverride> Overrides,
    IReadOnlyDictionary<string, FileOrigin> Origins,
    int Rejected, int Warnings, int Missing,
    IReadOnlyList<string> Lines,
    IReadOnlyList<RegistryProblem> Problems);

/// <summary>
/// Validation, conflicts, landing, offspring races and per-character overrides (design/registry.md 4, spec/races.md 4.3 to 4.6).
/// A pure function over plain values: no engine type, so it can be checked without the game.
/// </summary>
internal static class RaceResolver
{
    private static readonly string[] BuiltinKeys = ["greenlander", "scorchlander", "shek", "cannibal"];

    /// <summary><paramref name="note"/> takes each line without its <c>[CKRace]</c> prefix.</summary>
    internal static ResolvedRaces Resolve(IReadOnlyList<RawSubmission> races, Action<string> note) => new Resolution(note).Run(races);

    /// <summary>A plugin above a built-in, then the higher seq, then the earlier position. Positive: <paramref name="a"/> is higher.</summary>
    private static int Priority(Candidate a, Candidate b)
    {
        int order = KindAndSeq(a, b);
        return order != 0 ? order : b.Position.CompareTo(a.Position);
    }

    private static int KindAndSeq(Candidate a, Candidate b)
    {
        int kind = b.Builtin.CompareTo(a.Builtin);
        return kind != 0 ? kind : a.Seq.CompareTo(b.Seq);
    }

    private static string Describe(Candidate c) => $"'{c.Source}' ({(c.Builtin ? "built-in" : "external")})";

    /// <summary>The ID a race shares with an accepted one.</summary>
    private sealed record Clash(Candidate Other, string Kind, string Id)
    {
        public string Text => $"{Kind} {(Kind == "spawnKey" ? $"'{Id}'" : Id)} (already used by race '{Other.Key}')";
    }

    private sealed class Resolution(Action<string> note)
    {
        private readonly List<string> _lines = [];
        private readonly List<RegistryProblem> _problems = [];
        private int _rejected, _warnings, _missing;

        internal ResolvedRaces Run(IReadOnlyList<RawSubmission> submissions)
        {
            List<Candidate> valid = Validate(submissions);
            (List<Candidate> holders, Dictionary<string, List<Candidate>> reserves) = OneHolderPerKey(valid);
            var lost = new Dictionary<string, Clash>(StringComparer.Ordinal);
            List<Candidate> accepted = NoSharedIds(holders, reserves, lost);

            List<Candidate> ordered = [.. accepted.OrderByDescending(c => c.Builtin).ThenBy(c => c.Seq).ThenBy(c => c.Position)];
            List<(RaceEntry Entry, Candidate From)> published = LandAll(ordered);

            BuiltinsPresent(published, lost);
            OffspringLines(published, lost);
            Dictionary<string, GrowthOverride> overrides = MergeOverrides(published);

            Say($"resolved {published.Count} race(s) from {submissions.Count} submission(s): {_rejected} rejected, "
                + $"{_warnings} landing warning(s)");

            return new ResolvedRaces(
                [.. published.Select(p => p.Entry)],
                overrides,
                published.ToDictionary(p => p.Entry.Key, p => p.From.Origin, StringComparer.Ordinal),
                _rejected, _warnings, _missing, _lines, _problems);
        }

        private void Say(string line)
        {
            _lines.Add(line);
            note(line);
        }

        private void Reject(FileOrigin origin, string line)
        {
            _rejected++;
            _problems.Add(new RegistryProblem(origin, line, true));
            Say(line);
        }

        private List<Candidate> Validate(IReadOnlyList<RawSubmission> submissions)
        {
            var valid = new List<Candidate>();
            foreach (RawSubmission submission in submissions)
            {
                if (RaceValidator.Validate(submission, Say, out string? rejection) is { } candidate) valid.Add(candidate);
                else Reject(submission.Origin, rejection!);
            }

            return valid;
        }

        /// <summary>A newcomer takes a key only if its kind and seq are strictly above the holder's. A loser is kept in reserve,
        /// unless it is an older copy of the winner.</summary>
        private (List<Candidate>, Dictionary<string, List<Candidate>>) OneHolderPerKey(List<Candidate> valid)
        {
            var keys = new List<string>();
            var holders = new Dictionary<string, Candidate>(StringComparer.Ordinal);
            var reserves = new Dictionary<string, List<Candidate>>(StringComparer.Ordinal);

            foreach (Candidate newcomer in valid)
            {
                if (!holders.TryGetValue(newcomer.Key, out Candidate? holder))
                {
                    keys.Add(newcomer.Key);
                    holders[newcomer.Key] = newcomer;
                    reserves[newcomer.Key] = [];
                    continue;
                }

                bool takes = KindAndSeq(newcomer, holder) > 0;
                (Candidate winner, Candidate loser) = takes ? (newcomer, holder) : (holder, newcomer);
                holders[newcomer.Key] = winner;

                if (winner.Source == loser.Source && winner.Builtin == loser.Builtin)
                {
                    Say($"race '{newcomer.Key}': re-registered by {Describe(winner)} (the earlier copy is replaced)");
                    continue;
                }

                string how = winner.Builtin == loser.Builtin ? "last registered wins" : "an external entry beats a built-in one";
                Say($"race '{newcomer.Key}': {Describe(winner)} replaces {Describe(loser)} ({how})");
                reserves[newcomer.Key].Add(loser);
            }

            return ([.. keys.Select(k => holders[k])], reserves);
        }

        /// <summary>From the highest priority down. A rejected holder gives its place to the best reserve of its key.</summary>
        private List<Candidate> NoSharedIds(List<Candidate> holders, Dictionary<string, List<Candidate>> reserves,
            Dictionary<string, Clash> lostBuiltins)
        {
            var waiting = new List<Candidate>(holders);
            var accepted = new List<Candidate>();

            while (waiting.Count > 0)
            {
                Candidate next = waiting.Aggregate((best, c) => Priority(c, best) > 0 ? c : best);
                waiting.Remove(next);

                if (FindClash(next, accepted) is not { } clash)
                {
                    accepted.Add(next);
                    continue;
                }

                Reject(next.Origin, $"rejected {Describe(next)} race '{next.Key}': it reuses {clash.Text}");
                if (next.Builtin) lostBuiltins.TryAdd(next.Key, clash);

                List<Candidate> spare = reserves[next.Key];
                if (spare.Count == 0) continue;

                Candidate fallback = spare.Aggregate((best, c) => Priority(c, best) > 0 ? c : best);
                spare.Remove(fallback);
                Say($"race '{next.Key}': falling back to {Describe(fallback)}");
                waiting.Add(fallback);
            }

            return accepted;
        }

        private static Clash? FindClash(Candidate c, List<Candidate> accepted)
        {
            if (accepted.Find(a => a.AdultRaceId == c.AdultRaceId) is { } adult) return new(adult, "adult race", c.AdultRaceId);
            if (accepted.Find(a => a.ChildRaceId == c.ChildRaceId) is { } child) return new(child, "child race", c.ChildRaceId);
            if (c.TemplateId is { } template && accepted.Find(a => a.TemplateId == template) is { } owner)
                return new(owner, "template", template);
            if (c.SpawnKey is { } key && accepted.Find(a => a.SpawnKey == key) is { } user) return new(user, "spawnKey", key);

            return null;
        }

        /// <summary>A race and its landing run in one try, so no half-made race is published.</summary>
        private List<(RaceEntry, Candidate)> LandAll(List<Candidate> ordered)
        {
            var published = new List<(RaceEntry, Candidate)>();
            foreach (Candidate c in ordered)
            {
                try
                {
                    published.Add((Land(c), c));
                }
                catch (Exception e)
                {
                    Reject(c.Origin, $"rejected {Describe(c)} race '{c.Key}': landing rule crashed: {e.Message}");
                }
            }

            return published;
        }

        private RaceEntry Land(Candidate c)
        {
            List<PresetEntry>? preset = null;
            var counts = new LandingCounts(0, 0, 0, 0);
            if (c.Preset is { } drafts) (preset, counts) = Landing.Apply(c.Key, drafts, c.Growth.Sliders, Say);

            bool offspring = c.OffspringRace is not null;
            var entry = new RaceEntry(c.Key, c.Source, c.Builtin, c.Seq, c.AdultRaceId, c.ChildRaceId, c.OffspringRace,
                offspring ? null : c.TemplateId, offspring ? null : c.SpawnKey, c.HeightFailsafe, c.SliderPrefix, c.CrossWith,
                offspring ? null : preset, c.Growth, counts);

            _warnings += counts.Warnings;
            Say($"race '{c.Key}' = {Describe(c)} | adult {c.AdultRaceId} -> child {c.ChildRaceId} | "
                + $"preset {preset?.Count ?? 0} entries, ck {c.Growth.Sliders.Count} sliders | landing: {counts.Derived} derived, "
                + $"{counts.Equal} equal, {counts.Manual} manual, {counts.Warnings} warning(s)"
                + (offspring ? $" | offspring race: {c.OffspringRace}" : ""));

            return entry;
        }

        private void BuiltinsPresent(List<(RaceEntry Entry, Candidate)> published, Dictionary<string, Clash> lost)
        {
            foreach (string key in BuiltinKeys)
            {
                if (published.Exists(p => p.Entry.Key == key)) continue;

                if (lost.TryGetValue(key, out Clash? clash))
                {
                    string id = clash.Id;
                    Say($"built-in race '{key}' is not in use: race '{clash.Other.Key}' ('{clash.Other.Source}') "
                        + $"took its {clash.Kind} {id}");
                    continue;
                }

                string file = $"CKRace_{char.ToUpperInvariant(key[0])}{key[1..]}.lua";
                Say($"MISSING built-in race '{key}': {file} did not register a valid entry. Look earlier in the log for a Lua error "
                    + "naming that file, or a 'rejected' line above; if there is none, the file is missing from this mod's races "
                    + "folder. Children of this race will not be handled until it is fixed.");
                _missing++;
            }
        }

        /// <summary>
        /// The original's three lines. A target that is not there, or a chain, is also a problem of a file (design/registry.md 4.3,
        /// step 6; decision V76 c): of the file of the race that names the target, with two exceptions for a race of this mod's own
        /// files whose target an add-on took. When the add-on replaced the target under a new key, so that it is gone (the clash of
        /// step 2), the problem is the add-on's file's; when the add-on registered under the target's key and gave that race an
        /// offspringRace of its own, it is the file of that race. <c>Rejected</c> is not counted up.
        /// </summary>
        private void OffspringLines(List<(RaceEntry Entry, Candidate From)> published, Dictionary<string, Clash> lost)
        {
            foreach ((RaceEntry race, Candidate from) in published)
            {
                if (race.OffspringRace is not { } wanted) continue;

                (RaceEntry? target, Candidate? targetFrom) = published.Find(p => p.Entry.Key == wanted);
                if (target is null)
                {
                    FileOrigin file = from.Origin.Builtin && lost.TryGetValue(wanted, out Clash? clash) && !clash.Other.Origin.Builtin
                        ? clash.Other.Origin
                        : from.Origin;
                    BadOffspring(file, $"race '{race.Key}': offspringRace '{wanted}' is not a resolved race; mothers of this race "
                        + "cannot conceive until it is available");
                }
                else if (target.OffspringRace is not null)
                {
                    FileOrigin file = from.Origin.Builtin && !targetFrom.Origin.Builtin ? targetFrom.Origin : from.Origin;
                    BadOffspring(file, $"race '{race.Key}': offspringRace '{wanted}' itself has an offspringRace (chains are not "
                        + "allowed); mothers of this race cannot conceive");
                }
                else
                {
                    Say($"race '{race.Key}': mothers bear children of race '{wanted}' (child race {target.ChildRaceId})");
                }
            }
        }

        private void BadOffspring(FileOrigin file, string line)
        {
            _problems.Add(new RegistryProblem(file, line, true, FromStage2: true));
            Say(line);
        }

        /// <summary>From the lowest priority to the highest, so that the higher one overwrites.</summary>
        private Dictionary<string, GrowthOverride> MergeOverrides(List<(RaceEntry Entry, Candidate From)> published)
        {
            var merged = new Dictionary<string, GrowthOverride>(StringComparer.Ordinal);
            try
            {
                int races = 0, clashes = 0;
                var lowestFirst = new List<(RaceEntry Entry, Candidate From)>(published);
                lowestFirst.Sort((a, b) => Priority(a.From, b.From));

                foreach ((RaceEntry race, Candidate from) in lowestFirst)
                {
                    if (from.Overrides.Count > 0) races++;
                    foreach ((string id, GrowthOverride entry) in from.Overrides)
                    {
                        if (merged.TryGetValue(id, out GrowthOverride? earlier))
                        {
                            clashes++;
                            Say($"npcOverrides '{id}': set by {earlier.Source} and {race.Source}; the entry of race '{race.Key}' "
                                + "wins (higher priority)");
                        }
                        merged[id] = entry;
                    }
                }

                if (merged.Count > 0)
                    Say($"npcOverrides: {merged.Count} {(merged.Count == 1 ? "entry" : "entries")} from {races} race(s), "
                        + $"{clashes} clash(es)");
            }
            catch (Exception e)
            {
                merged.Clear();
                Say($"npcOverrides: merging crashed (no plugin overrides this resolve): {e.Message}");
            }

            return merged;
        }
    }
}
