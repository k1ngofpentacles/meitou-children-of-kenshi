namespace MeitouChildrenOfKenshi;

// The types consumers of the registry receive (design/registry.md 6.1). All are immutable; lists keep file order, because the order
// of random draws depends on it.

/// <summary>Any: absent or "both".</summary>
public enum SliderSex { Any, Male, Female }

public enum Curve { Linear, Smoothstep, EaseOutQuad }

/// <summary>To is null when the file gives no end value and the landing rule set none. It is NOT the test for "growth moves this
/// slider": use <see cref="RaceEntry.Grows"/>.</summary>
public sealed record PresetEntry(string Name, SliderSex Sex, double From, double? To, Curve Curve);

/// <summary>RandomRange null: the race's applies. Group null: the slider rolls alone.</summary>
public sealed record GrowthSlider(string Name, SliderSex Sex, double From, double To, Curve Curve, double? RandomRange, string? Group);

public sealed record GrowthEntry(
    string ChildRaceId, string AdultRaceId,          // the race's own, repeated for growth
    double GrowthScale,                              // ck.growthScale
    string AdultRaceName,
    IReadOnlyList<GrowthSlider> Sliders,
    double? RandomRange,                             // null: no spread
    IReadOnlyDictionary<string, string> HeadMap,     // child head id -> adult head id; empty when absent
    IReadOnlyDictionary<string, double>? StatEnd,    // null: the player's settings; empty: no ramp
    Curve StatCurve,
    IReadOnlySet<string> StatRevert,                 // empty when absent
    bool SwapOnMaturity);

public sealed record LandingCounts(int Derived, int Equal, int Manual, int Warnings);

public sealed record RaceEntry(
    string Key, string Source, bool Builtin, double Seq,
    string AdultRaceId, string ChildRaceId,
    string? OffspringRace,                           // key of the race whose children the mothers bear
    string? TemplateId, string? SpawnKey,            // null for a race with OffspringRace, even if its file gave them
    double? HeightFailsafe,                          // null: Bloodlines' default
    string SliderPrefix,
    IReadOnlyList<string> CrossWith,
    IReadOnlyList<PresetEntry>? Preset,              // after the landing rule; null for a race with OffspringRace
    GrowthEntry Growth,
    LandingCounts Landing)
{
    /// <summary>Whether growth has a slider of this name that applies to this sex.</summary>
    public bool Grows(string slider, bool female) =>
        Growth.Sliders.Any(s => s.Name == slider && (s.Sex == SliderSex.Any || s.Sex == (female ? SliderSex.Female : SliderSex.Male)));
}

/// <summary>Exactly one of Multiplier, Full.</summary>
public sealed record GrowthOverride(double? Multiplier, bool Full, string Source);

public enum FamilyKind { Group, Named }

public sealed record FamilyEntry(string Label, FamilyKind Kind, bool Builtin,
    IReadOnlyList<string> Parents, IReadOnlyList<string> Children, IReadOnlyList<string?> ChildNames);

/// <summary>The file a submission came from. Builtin is about the file (this mod's own folder), not the submission's field.</summary>
public sealed record FileOrigin(string Mod, string File, bool Builtin);

/// <summary>Text: the log line without its prefix. Stops: the miss stops something; always true for a file problem.
/// FromStage2: what it stops is births or the days of an infant, so the notice passes over it while <c>Mod.Stage</c> is 1 (a bad
/// offspringRace, a needed template that is missing, V111; a child race the game cannot carry, V78 l). The entry is made in every
/// stage.</summary>
public sealed record RegistryProblem(FileOrigin Origin, string Text, bool Stops, bool FromStage2 = false);
