namespace MeitouChildrenOfKenshi;

/// <summary>
/// The races and families of one load, with the lookups the other areas use (design/registry.md 6.1). Made whole before it is
/// published and never changed, so it may be read on another thread. Look a race up at each use and keep no entry beyond the step.
/// </summary>
public sealed class RaceRegistry
{
    private readonly Dictionary<string, RaceEntry> _byKey, _byChildRace, _byAdultRace, _byNewbornTemplate;

    public static readonly RaceRegistry Empty =
        new(0, [], [], new Dictionary<string, GrowthOverride>(StringComparer.Ordinal), 0, 0, 0, [], [], []);

    internal RaceRegistry(int generation, IReadOnlyList<RaceEntry> order, IReadOnlyList<FamilyEntry> families,
        IReadOnlyDictionary<string, GrowthOverride> overrides, int rejected, int warnings, int missing,
        IReadOnlyList<string> lines, IReadOnlyList<RegistryProblem> dataProblems, IReadOnlyList<RegistryProblem> fileProblems)
    {
        Generation = generation;
        Order = order;
        Families = families;
        Overrides = overrides;
        Rejected = rejected;
        Warnings = warnings;
        Missing = missing;
        Lines = lines;
        DataProblems = dataProblems;
        FileProblems = fileProblems;

        _byKey = order.ToDictionary(r => r.Key, StringComparer.Ordinal);
        _byChildRace = order.ToDictionary(r => r.ChildRaceId, StringComparer.Ordinal);
        _byAdultRace = order.ToDictionary(r => r.AdultRaceId, StringComparer.Ordinal);
        _byNewbornTemplate = order.Where(r => r.OffspringRace is null && r.TemplateId is not null)
            .ToDictionary(r => r.TemplateId!, StringComparer.Ordinal);

        SliderPrefixes = [.. order.Select(r => r.SliderPrefix).Prepend("").Distinct(StringComparer.Ordinal)];
        SliderPairs = new SliderPairs(SliderPrefixes);
    }

    /// <summary>0 for <see cref="Empty"/>, then 1, 2, ... for each load that succeeded.</summary>
    public int Generation { get; }

    public IReadOnlyList<RaceEntry> Order { get; }

    /// <summary>"" first, then each race's, without duplicates.</summary>
    public IReadOnlyList<string> SliderPrefixes { get; }

    /// <summary>The opposed sliders, plain and with every prefix of <see cref="SliderPrefixes"/> (design/childhood.md 4.4).</summary>
    public SliderPairs SliderPairs { get; }

    public IReadOnlyList<FamilyEntry> Families { get; }

    /// <summary>By character template id; the race files' only.</summary>
    public IReadOnlyDictionary<string, GrowthOverride> Overrides { get; }

    public int Rejected { get; }

    public int Warnings { get; }

    public int Missing { get; }

    /// <summary>The resolve's lines without their prefix.</summary>
    public IReadOnlyList<string> Lines { get; }

    public IReadOnlyList<RegistryProblem> DataProblems { get; }

    public IReadOnlyList<RegistryProblem> FileProblems { get; }

    public RaceEntry? ByKey(string key) => _byKey.GetValueOrDefault(key);

    public RaceEntry? ByChildRace(string childRaceId) => _byChildRace.GetValueOrDefault(childRaceId);

    public GrowthEntry? Growth(string childRaceId) => ByChildRace(childRaceId)?.Growth;

    /// <summary>Asked after the player's own list.</summary>
    public GrowthOverride? Override(string templateId) => Overrides.GetValueOrDefault(templateId);

    public RaceEntry? ByAdultRace(string adultRaceId) => _byAdultRace.GetValueOrDefault(adultRaceId);

    /// <summary>Spawning races only.</summary>
    public RaceEntry? ByNewbornTemplate(string templateId) => _byNewbornTemplate.GetValueOrDefault(templateId);

    /// <summary>The race whose children a mother of this race bears. Null: neither a mother nor a father of this race can have
    /// children.</summary>
    public RaceEntry? ChildrenOf(string adultRaceId)
    {
        RaceEntry? race = ByAdultRace(adultRaceId);
        if (race?.OffspringRace is not { } target) return race;

        return ByKey(target) is { OffspringRace: null } children ? children : null;
    }

    /// <summary>The same race, or either lists the other. The caller also needs <see cref="ChildrenOf"/> to answer for both.</summary>
    public bool MayPair(string adultA, string adultB) =>
        adultA == adultB
        || ByAdultRace(adultA)?.CrossWith.Contains(adultB) == true
        || ByAdultRace(adultB)?.CrossWith.Contains(adultA) == true;
}
