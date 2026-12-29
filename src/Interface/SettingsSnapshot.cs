using System.Collections.Immutable;
using System.Globalization;
using System.Reflection;
using Meitou.Modding;

namespace MeitouChildrenOfKenshi;

/// <summary>Number: a <c>double</c>. Whole: an <c>int</c>. Choice: one of the names of an enum.</summary>
public enum SettingKind { Number, Whole, Switch, Choice }

/// <summary>
/// One setting that has a value: a row of the table of design/interface.md 3.5.
/// </summary>
/// <param name="Property">The name in every design file, on the page and in the console.</param>
/// <param name="OriginalKey">The key in the originals' config files; null for a setting that those files do not have. One key is not the
/// originals': <c>infantStage</c> is the earlier patch's name for <see cref="SettingsSnapshot.CarriedInfant"/> (V137).</param>
/// <param name="Min">NaN, like Max and Step, for a switch and a choice.</param>
/// <param name="Default">The original's value, as an object of the property's own type.</param>
/// <param name="Stage">The stage whose code reads it, and with which its control comes to the page.</param>
/// <param name="OnPage">Whether <see cref="CokSettings"/> has it by now.</param>
/// <param name="AlwaysUsable">Whether <c>cok-set</c> takes it without <c>cok-test on</c>, because it stands for a function that the
/// originals document (V11).</param>
/// <param name="With">Takes a value of the property's own type, as <see cref="SettingsSnapshot.Convert"/> returns it.</param>
public sealed record SettingInfo(
    string Property, string? OriginalKey, SettingKind Kind, double Min, double Max, double Step, object Default, int Stage, bool OnPage,
    bool AlwaysUsable, Func<SettingsSnapshot, object> Get, Func<SettingsSnapshot, object, SettingsSnapshot> With);

/// <summary>The four lists as the originals ship them (design/interface.md 3.6; the texts are in spec/bloodlines-conception.md 7.1), and the lines
/// for a hungry infant (answer 202) and the hair styles of newborns (answer 285), which are the mod's own.</summary>
public static class ShippedLists
{
    /// <summary>The chance in the 1st, 2nd, 3rd ... hour a couple shares a bed; the last one repeats.</summary>
    public static ImmutableArray<double> HourlyChance { get; } =
    [
        0.01, 0.02, 0.03, 0.05, 0.07, 0.09, 0.11, 0.13,
        0.16, 0.19, 0.22, 0.26, 0.30, 0.35, 0.42, 0.50,
    ];

    public static ImmutableArray<string> FertilityLines { get; } =
    [
        "I'm in that time of the month again...",
        "Ah, it's that time again... that explains a lot of things.",
        "If it's going to happen, it will be now...",
        "These next few days will be odd...",
    ];

    public static ImmutableArray<string> ConceptionLines { get; } =
    [
        "Hmm... that was wonderful.",
        "I have a good feeling about this.",
        "Something just changed.",
        "Oh that was nice.",
        "I wonder if...",
        "I enjoyed this.",
    ];

    /// <summary>Said only after a conception forced from the console.</summary>
    public static ImmutableArray<string> ExplicitLines { get; } = ["I'm with child.", "I'm pregnant."];

    /// <summary>Said by whoever of the player's holds an infant that gets hungry (design/interface.md 3.11).</summary>
    public static ImmutableArray<string> HungryLines { get; } =
    [
        "The little one is getting hungry.",
        "This child needs to be fed.",
        "Hush now... I know, you're hungry.",
    ];

    /// <summary>The hair styles of the child races below, in the order of the races' own list and of the numbers on the player's sheets: the id,
    /// the name of its record, which is what the character editor shows, and whether a newborn boy and a newborn girl may have it, the
    /// player's picks (answers 285, 305, 309, 315 and 317; V229 B and H): no bald, shaved or mohawk style, and only those that
    /// <c>ChildHair</c> allows the sex. A new list file names them all (answer 286).</summary>
    public static ImmutableArray<(string Id, string Name, bool Boys, bool Girls)> HairStyles { get; } =
    [
        ("2172-gamedata.base", "Bald", false, false),   // 1
        ("2620-clothes_v2.mod", "Haircut01-hawk", false, false),   // 2
        ("2621-clothes_v2.mod", "Haircut02-flat", true, false),   // 3
        ("2622-clothes_v2.mod", "Haircut03-specialbrew", true, false),   // 4
        ("2623-clothes_v2.mod", "Haircut05-70sAnime", true, false),   // 5
        ("2624-clothes_v2.mod", "Haircut06- ponydreds", false, false),   // 6
        ("2625-clothes_v2.mod", "Haircut07-millet", true, false),   // 7
        ("2626-clothes_v2.mod", "Haircut09-merc", true, false),   // 8
        ("2627-clothes_v2.mod", "Haircut10-oldman", true, false),   // 9
        ("2628-clothes_v2.mod", "Haircut08-hobo", true, false),   // 10
        ("2629-clothes_v2.mod", "Haircut04-foxshort", true, false),   // 11
        ("2643-clothes_v2.mod", "Haircut11-slimy", false, false),   // 12
        ("2644-clothes_v2.mod", "Haircut16-anime1", false, true),   // 13
        ("2645-clothes_v2.mod", "Haircut17-longandcrappy", false, true),   // 14
        ("2652-clothes_v2.mod", "Haircut15- roughpony2", false, true),   // 15
        ("2653-clothes_v2.mod", "Haircut14-rough pony", false, true),   // 16
        ("2654-clothes_v2.mod", "Haircut13-sidepony (male mesh broken)", false, true),   // 17
        ("2655-clothes_v2.mod", "Haircut12-anime3", true, false),   // 18
        ("2651-clothes_v2.mod", "Haircut23-short", true, false),   // 19
        ("2646-clothes_v2.mod", "Haircut18", true, false),   // 20
        ("2647-clothes_v2.mod", "Haircut19-elfish", true, false),   // 21
        ("2648-clothes_v2.mod", "Haircut20-mop", false, true),   // 22
        ("2649-clothes_v2.mod", "Haircut21-pony", false, true),   // 23
        ("2650-clothes_v2.mod", "Haircut22- dreds", false, false),   // 24
        ("5391-hair_fix_otto.mod", "Shave", false, false),   // 25
        ("5394-hair_fix_otto.mod", "Tribal Shave", false, false),   // 26
        ("5393-hair_fix_otto.mod", "Cool Shave", false, false),   // 27
        ("59435-Ark Haircuts.mod", "ark_haircut01a", false, false),   // 28
        ("59451-Ark Haircuts.mod", "ark_haircut01b", false, false),   // 29
        ("59436-Ark Haircuts.mod", "ark_haircut02a", false, false),   // 30
        ("59452-Ark Haircuts.mod", "ark_haircut02b", false, false),   // 31
        ("59437-Ark Haircuts.mod", "ark_haircut03", false, true),   // 32
        ("59439-Ark Haircuts.mod", "ark_haircut05", false, true),   // 33
        ("59440-Ark Haircuts.mod", "ark_haircut06a", false, false),   // 34
        ("59453-Ark Haircuts.mod", "ark_haircut06b", false, false),   // 35
        ("59441-Ark Haircuts.mod", "ark_haircut07", false, false),   // 36
        ("59442-Ark Haircuts.mod", "ark_haircut08", false, false),   // 37
        ("59443-Ark Haircuts.mod", "ark_haircut09", false, true),   // 38
        ("65830-rebirth.mod", "ark_haircut10", false, true),   // 39
        ("65829-rebirth.mod", "ark_haircut10b", false, true),   // 40
    ];

    /// <summary>Whether a style is in the shipped list of one sex.</summary>
    public static bool IsShipped((string Id, string Name, bool Boys, bool Girls) style, bool female) => female ? style.Girls : style.Boys;

    /// <summary>The child races with a shipped list of hair styles, and the names that stand in a new list file.
    /// Choice: none for the Shek child. Its race has one style, Bald, so the game's own roll gives the same.</summary>
    public static ImmutableArray<(string Id, string Name)> HairRaces { get; } =
        [("1535099-ChildrenOfKenshi.mod", "Greenlander Child"), ("1535459-ChildrenOfKenshi.mod", "Scorchlander Child")];

    /// <summary>The shipped hair styles by child race and sex: the same two lists for each of <see cref="HairRaces"/>.</summary>
    public static ImmutableDictionary<(string ChildRace, bool Female), ImmutableArray<string>> NewbornHair { get; } = HairRaces
        .SelectMany(static race => new[] { (race.Id, Female: false), (race.Id, Female: true) })
        .ToImmutableDictionary(static key => key, static key => HairStyles.Where(style => IsShipped(style, key.Female)).Select(static style => style.Id).ToImmutableArray(), HairKeys.Instance);

    /// <summary>All fifteen spoken lines, which are in the mod's catalogues: a line of the player's own is in none.</summary>
    public static ImmutableArray<string> Lines { get; } = [.. FertilityLines, .. ConceptionLines, .. ExplicitLines, .. HungryLines];
}

/// <summary>
/// Every setting and list as the rules see them (design/interface.md 2.1). Immutable: a change makes a new one, which the serial step
/// takes over whole, so that no rule ever sees half of a change. Every setting is here from stage 1 on, whether the page has it or not
/// (_consistency.md 11.1 item 8). A new one holds the originals' defaults.
/// </summary>
public sealed record SettingsSnapshot
{
    // Growth
    public double GrowthDays { get; init; } = 70;
    public double StatLimbs { get; init; } = 1.4286;
    public double StatAthletics { get; init; } = 1.09;
    public double StatSwimming { get; init; } = 1.09;
    public double StatStrength { get; init; } = 1.09;
    public double StatDexterity { get; init; } = 0.91;
    public double StatPerception { get; init; } = 0.91;
    public double FaceStrength { get; init; } = 1;

    /// <summary>Whether a child's health, blood and strongest strength go by the size of its body (answer 499; design/growth.md 3.11).</summary>
    public bool BodyBySize { get; init; } = true;

    /// <summary>Whether the player's grown people get older and die of age (answers 500 and 503; design/aging.md).</summary>
    public bool Aging { get; init; }

    /// <summary>The age of death with whole limbs, in years.</summary>
    public double DeathAge { get; init; } = 90;

    public bool FamilyFeatures { get; init; } = true;

    // Early Childhood
    public double HoldDays { get; init; } = 35;

    /// <summary>Whether a newborn is carried and fed before it joins its squad (V137; answer 238). For the birth alone, which reads it
    /// once: an infant that is there runs its days to the end whatever this says.</summary>
    public bool CarriedInfant { get; init; } = true;

    public double NewbornStatNerf { get; init; } = 0.5;
    public Curve NewbornStatCurve { get; init; } = Curve.Linear;
    public double FaceScatter { get; init; } = 0.4;

    // Fertility
    public bool ShowFertility { get; init; } = true;
    public bool AutomaticPregnancy { get; init; } = true;
    public double CycleDays { get; init; } = 20;
    public double WindowDays { get; init; } = 4;
    public int MaxChildren { get; init; } = 4;
    public int KinGenerations { get; init; } = 4;
    public double MiscarriageThreshold { get; init; } = 0.35;

    // Pregnancy
    public bool SlowEnabled { get; init; } = true;
    public double SlowStart { get; init; } = 2.0 / 3;
    public double SlowMin { get; init; } = 0.3;
    public double SlowRecovery { get; init; } = 6;

    // Birth
    public bool BirthEffects { get; init; } = true;
    public double BirthBlood { get; init; } = 0.35;
    public double MotherKnockoutSeconds { get; init; }
    public double NewbornKnockoutSeconds { get; init; } = 120;

    public bool BloodlineButton { get; init; } = true;

    // Notices
    public bool EventNotices { get; init; } = true;
    public bool NoticeMatured { get; init; } = true;
    public bool NoticeConceived { get; init; } = true;
    public bool NoticeMiscarried { get; init; } = true;
    public bool NoticeBorn { get; init; } = true;
    public bool NoticeBirthWaits { get; init; } = true;
    public bool NoticeJoined { get; init; } = true;
    public bool NoticeInfantDied { get; init; } = true;
    public bool NoticeReleased { get; init; } = true;

    // Voices
    public bool SilentChildHits { get; init; } = true;
    public int SilentUntilAge { get; init; } = 13;

    // Those who left (answer 275)
    public bool ProtectThoseWhoLeft { get; init; } = true;

    // Other children (design/npc.md 4.8)
    public bool NpcChildren { get; init; } = true;

    public ImmutableArray<double> HourlyChance { get; init; } = ShippedLists.HourlyChance;
    public ImmutableArray<string> FertilityLines { get; init; } = ShippedLists.FertilityLines;
    public ImmutableArray<string> ConceptionLines { get; init; } = ShippedLists.ConceptionLines;
    public ImmutableArray<string> ExplicitLines { get; init; } = ShippedLists.ExplicitLines;
    public ImmutableArray<string> HungryLines { get; init; } = ShippedLists.HungryLines;

    // Choice: whether a list is the shipped one is compared and not stored (design/interface.md 2.1, "bool flags"), so a flag cannot
    // disagree with its list; and lists.txt as the mod writes it holds the shipped texts, which must count as shipped after a reading.
    public bool HourlyChanceShipped => HourlyChance.AsSpan().SequenceEqual(ShippedLists.HourlyChance.AsSpan());
    public bool FertilityLinesShipped => FertilityLines.AsSpan().SequenceEqual(ShippedLists.FertilityLines.AsSpan());
    public bool ConceptionLinesShipped => ConceptionLines.AsSpan().SequenceEqual(ShippedLists.ConceptionLines.AsSpan());
    public bool ExplicitLinesShipped => ExplicitLines.AsSpan().SequenceEqual(ShippedLists.ExplicitLines.AsSpan());
    public bool HungryLinesShipped => HungryLines.AsSpan().SequenceEqual(ShippedLists.HungryLines.AsSpan());

    /// <summary>The player's own list of single characters, by template id (design/interface.md 2.1 and 3.6): growth asks it before
    /// the race files. Empty as shipped; the list file's unit fills it from the heading <c>[growth pace]</c>.</summary>
    public ImmutableDictionary<string, GrowthOverride> GrowthPace { get; init; } = ImmutableDictionary<string, GrowthOverride>.Empty;

    /// <summary>The newborn hair styles by child race and sex (answers 116 and 285): the shipped lists, and those of the list file in their place.
    /// An entry with no id means the game's own roll, and so does a race and sex without an entry.</summary>
    public ImmutableDictionary<(string ChildRace, bool Female), ImmutableArray<string>> NewbornHair { get; init; } = ShippedLists.NewbornHair;

    /// <summary>Whether the list in force for this child race and sex is the shipped one; compared, as those above.</summary>
    public bool NewbornHairShipped(string childRace, bool female) =>
        NewbornHair.TryGetValue((childRace, female), out ImmutableArray<string> now) && ShippedLists.NewbornHair.TryGetValue((childRace, female), out ImmutableArray<string> shipped)
        && now.AsSpan().SequenceEqual(shipped.AsSpan());

    /// <summary>
    /// The six growth values under the names of the stat groups, in the shape of <see cref="RaceEntry"/>'s own table, which goes before
    /// it. Made anew at every reading: a pass over many children reads it once.
    /// </summary>
    public IReadOnlyDictionary<string, double> StatEnd => new Dictionary<string, double>(StringComparer.Ordinal)
    {
        ["limbs"] = StatLimbs,
        ["athletics"] = StatAthletics,
        ["swimming"] = StatSwimming,
        ["strength"] = StatStrength,
        ["dexterity"] = StatDexterity,
        ["perception"] = StatPerception,
    };

    /// <summary>
    /// One number for everything in the snapshot that steers a rule, the same in every run of the game: for the state hash. Worked
    /// out when a world takes the snapshot, not in a tick.
    /// </summary>
    public ulong StableHash()
    {
        var text = new System.Text.StringBuilder();
        foreach (SettingInfo info in All)
        {
            object value = info.Get(this);
            text.Append(info.Property).Append('=')
                .Append(value is double number ? number.ToString("R", CultureInfo.InvariantCulture) : System.Convert.ToString(value, CultureInfo.InvariantCulture))
                .Append(';');
        }

        // Each list begins with its length and each text ends with a line end, which no text of a list file can hold: two different
        // snapshots never give the same text by a line that moved from one list into the next.
        text.Append(HourlyChance.Length).Append(':');
        foreach (double chance in HourlyChance) text.Append(chance.ToString("R", CultureInfo.InvariantCulture)).Append(',');
        foreach (ImmutableArray<string> lines in new[] { FertilityLines, ConceptionLines, ExplicitLines, HungryLines })
        {
            text.Append('|').Append(lines.Length).Append(':');
            foreach (string line in lines) text.Append(line).Append('\n');
        }

        text.Append('|').Append(GrowthPace.Count).Append(':');
        foreach ((string template, GrowthOverride pace) in GrowthPace.OrderBy(entry => entry.Key, StringComparer.Ordinal))
            text.Append(template).Append('=').Append(pace.Full ? "full" : pace.Multiplier?.ToString("R", CultureInfo.InvariantCulture)).Append('\n');

        text.Append('|').Append(NewbornHair.Count).Append(':');
        foreach (((string race, bool female), ImmutableArray<string> styles) in NewbornHair.OrderBy(entry => entry.Key.ChildRace, StringComparer.Ordinal).ThenBy(entry => entry.Key.Female))
        {
            text.Append(race).Append(female ? "/f=" : "/m=").Append(styles.Length).Append(':');
            foreach (string style in styles) text.Append(style).Append('\n');
        }

        return Meitou.Simulation.Rng.StableHash(text.ToString());
    }

    /// <summary>Every setting at the original's default, and the shipped lists. It stands above <see cref="All"/>, which reads it.</summary>
    public static SettingsSnapshot Default { get; } = new();

    /// <summary>Every setting that has a value, in the order of the table of design/interface.md 3.5.</summary>
    public static IReadOnlyList<SettingInfo> All { get; } =
    [
        Number(nameof(GrowthDays), "growthDays", 0.01, 3650, 0.01, 1, s => s.GrowthDays, (s, v) => s with { GrowthDays = v }, onPage: true),
        Number(nameof(StatLimbs), "statEnd.limbs", 0.01, 5, 0.01, 1, s => s.StatLimbs, (s, v) => s with { StatLimbs = v }, onPage: true),
        // Choice: 3.5 writes "statEnd.*" for these five; the names after the point are those of 2.1.
        Number(nameof(StatAthletics), "statEnd.athletics", 0.01, 5, 0.01, 1, s => s.StatAthletics, (s, v) => s with { StatAthletics = v }, onPage: true),
        Number(nameof(StatSwimming), "statEnd.swimming", 0.01, 5, 0.01, 1, s => s.StatSwimming, (s, v) => s with { StatSwimming = v }, onPage: true),
        Number(nameof(StatStrength), "statEnd.strength", 0.01, 5, 0.01, 1, s => s.StatStrength, (s, v) => s with { StatStrength = v }, onPage: true),
        Number(nameof(StatDexterity), "statEnd.dexterity", 0.01, 5, 0.01, 1, s => s.StatDexterity, (s, v) => s with { StatDexterity = v }, onPage: true),
        Number(nameof(StatPerception), "statEnd.perception", 0.01, 5, 0.01, 1, s => s.StatPerception, (s, v) => s with { StatPerception = v }, onPage: true),
        Number(nameof(FaceStrength), null, 0, 1.5, 0.05, 1, s => s.FaceStrength, (s, v) => s with { FaceStrength = v }, onPage: true),
        Switch(nameof(BodyBySize), null, 1, s => s.BodyBySize, (s, v) => s with { BodyBySize = v }, onPage: true),
        Switch(nameof(Aging), null, 1, s => s.Aging, (s, v) => s with { Aging = v }, onPage: true),
        Number(nameof(DeathAge), null, 70, 120, 1, 1, s => s.DeathAge, (s, v) => s with { DeathAge = v }, onPage: true),

        Switch(nameof(FamilyFeatures), null, 2, s => s.FamilyFeatures, (s, v) => s with { FamilyFeatures = v }, onPage: true),

        Number(nameof(HoldDays), "holdDays", 0.01, 3650, 0.01, 2, s => s.HoldDays, (s, v) => s with { HoldDays = v }, alwaysUsable: true, onPage: true),
        Switch(nameof(CarriedInfant), "infantStage", 2, s => s.CarriedInfant, (s, v) => s with { CarriedInfant = v }, onPage: true),
        Number(nameof(NewbornStatNerf), "newbornStatNerf", 0.01, 1, 0.01, 2, s => s.NewbornStatNerf, (s, v) => s with { NewbornStatNerf = v }, onPage: true),
        Info(nameof(NewbornStatCurve), "newbornStatNerfCurve", SettingKind.Choice, double.NaN, double.NaN, double.NaN, 2,
            s => s.NewbornStatCurve, (s, v) => s with { NewbornStatCurve = (Curve)v }, onPage: true),
        Number(nameof(FaceScatter), null, 0, 1.5, 0.05, 2, s => s.FaceScatter, (s, v) => s with { FaceScatter = v }, onPage: true),

        Switch(nameof(ShowFertility), null, 2, s => s.ShowFertility, (s, v) => s with { ShowFertility = v }, onPage: true),
        Switch(nameof(AutomaticPregnancy), "automaticPregnancy", 2, s => s.AutomaticPregnancy, (s, v) => s with { AutomaticPregnancy = v }, onPage: true),
        Number(nameof(CycleDays), "fertilityCycleDays", 0.01, 365, 0.01, 2, s => s.CycleDays, (s, v) => s with { CycleDays = v }, onPage: true),
        Number(nameof(WindowDays), "fertilityWindowDays", 0.01, 365, 0.01, 2, s => s.WindowDays, (s, v) => s with { WindowDays = v }, onPage: true),
        // Choice: no original key for these two. 3.5 names constants of the script (maxChildrenPerMother, relatednessGenerations) in that
        // column; no config file holds them, and as keys the import would take them from a file whose own mod ignores them.
        Whole(nameof(MaxChildren), null, 1, 12, 1, 2, s => s.MaxChildren, (s, v) => s with { MaxChildren = v }, onPage: true),
        Whole(nameof(KinGenerations), null, 1, 4, 1, 2, s => s.KinGenerations, (s, v) => s with { KinGenerations = v }, onPage: true),
        Number(nameof(MiscarriageThreshold), "miscarriageThreshold", 0, 1, 0.01, 2,
            s => s.MiscarriageThreshold, (s, v) => s with { MiscarriageThreshold = v }, onPage: true),

        Switch(nameof(SlowEnabled), "slowEnabled", 2, s => s.SlowEnabled, (s, v) => s with { SlowEnabled = v }, onPage: true),
        Number(nameof(SlowStart), "slowStartFraction", 0, 0.99, 0.01, 2, s => s.SlowStart, (s, v) => s with { SlowStart = v }, onPage: true),
        Number(nameof(SlowMin), "slowMinFactor", 0.1, 1, 0.01, 2, s => s.SlowMin, (s, v) => s with { SlowMin = v }, onPage: true),
        Number(nameof(SlowRecovery), "slowRecoveryHours", 0.01, 720, 0.01, 2, s => s.SlowRecovery, (s, v) => s with { SlowRecovery = v }, onPage: true),

        Switch(nameof(BirthEffects), "birthEffectsEnabled", 2, s => s.BirthEffects, (s, v) => s with { BirthEffects = v }, onPage: true),
        Number(nameof(BirthBlood), "birthBloodFraction", 0.1, 1, 0.01, 2, s => s.BirthBlood, (s, v) => s with { BirthBlood = v }, alwaysUsable: true, onPage: true),
        Number(nameof(MotherKnockoutSeconds), "birthMotherKnockoutSeconds", 0, 100000, 1, 2,
            s => s.MotherKnockoutSeconds, (s, v) => s with { MotherKnockoutSeconds = v }, alwaysUsable: true, onPage: true),
        Number(nameof(NewbornKnockoutSeconds), "birthNewbornKnockoutSeconds", 0, 100000, 1, 2,
            s => s.NewbornKnockoutSeconds, (s, v) => s with { NewbornKnockoutSeconds = v }, alwaysUsable: true, onPage: true),

        Switch(nameof(BloodlineButton), "bloodlineTab", 2, s => s.BloodlineButton, (s, v) => s with { BloodlineButton = v }, onPage: true),

        Switch(nameof(EventNotices), null, 1, s => s.EventNotices, (s, v) => s with { EventNotices = v }, onPage: true),
        Switch(nameof(NoticeMatured), null, 1, s => s.NoticeMatured, (s, v) => s with { NoticeMatured = v }, onPage: true),
        Switch(nameof(NoticeConceived), null, 2, s => s.NoticeConceived, (s, v) => s with { NoticeConceived = v }, onPage: true),
        Switch(nameof(NoticeMiscarried), null, 2, s => s.NoticeMiscarried, (s, v) => s with { NoticeMiscarried = v }, onPage: true),
        Switch(nameof(NoticeBorn), null, 2, s => s.NoticeBorn, (s, v) => s with { NoticeBorn = v }, onPage: true),
        Switch(nameof(NoticeBirthWaits), null, 2, s => s.NoticeBirthWaits, (s, v) => s with { NoticeBirthWaits = v }, onPage: true),
        Switch(nameof(NoticeJoined), null, 2, s => s.NoticeJoined, (s, v) => s with { NoticeJoined = v }, onPage: true),
        Switch(nameof(NoticeInfantDied), null, 2, s => s.NoticeInfantDied, (s, v) => s with { NoticeInfantDied = v }, onPage: true),
        Switch(nameof(NoticeReleased), null, 2, s => s.NoticeReleased, (s, v) => s with { NoticeReleased = v }, onPage: true),

        Switch(nameof(SilentChildHits), null, 1, s => s.SilentChildHits, (s, v) => s with { SilentChildHits = v }, onPage: true),
        Whole(nameof(SilentUntilAge), null, 3, 18, 1, 1, s => s.SilentUntilAge, (s, v) => s with { SilentUntilAge = v }, onPage: true),

        Switch(nameof(ProtectThoseWhoLeft), null, 1, s => s.ProtectThoseWhoLeft, (s, v) => s with { ProtectThoseWhoLeft = v }, onPage: true),

        Switch(nameof(NpcChildren), null, 3, s => s.NpcChildren, (s, v) => s with { NpcChildren = v }, onPage: true),
    ];

    /// <summary>The setting of that name, or of that key of the originals' config files; null when there is none.
    /// Choice: letter case counts, as it does in the originals' files (design/interface.md 6.1 only says that both names are taken).</summary>
    public static SettingInfo? Find(string nameOrOriginalKey) =>
        All.FirstOrDefault(i => i.Property == nameOrOriginalKey || i.OriginalKey == nameOrOriginalKey);

    /// <summary>The defaults with the values of the page laid over them.</summary>
    public static SettingsSnapshot From(CokSettings page) => Default with
    {
        GrowthDays = page.GrowthDays,
        StatLimbs = page.StatLimbs,
        StatAthletics = page.StatAthletics,
        StatSwimming = page.StatSwimming,
        StatStrength = page.StatStrength,
        StatDexterity = page.StatDexterity,
        StatPerception = page.StatPerception,
        FaceStrength = page.FaceStrength,
        BodyBySize = page.BodyBySize,
        Aging = page.Aging,
        DeathAge = page.DeathAge,
        FamilyFeatures = page.FamilyFeatures,
        HoldDays = page.HoldDays,
        CarriedInfant = page.CarriedInfant,
        NewbornStatNerf = page.NewbornStatNerf,
        NewbornStatCurve = page.NewbornStatCurve,
        FaceScatter = page.FaceScatter,
        ShowFertility = page.ShowFertility,
        AutomaticPregnancy = page.AutomaticPregnancy,
        CycleDays = page.CycleDays,
        WindowDays = page.WindowDays,
        MaxChildren = page.MaxChildren,
        KinGenerations = page.KinGenerations,
        MiscarriageThreshold = page.MiscarriageThreshold,
        SlowEnabled = page.SlowEnabled,
        SlowStart = page.SlowStart,
        SlowMin = page.SlowMin,
        SlowRecovery = page.SlowRecovery,
        BirthEffects = page.BirthEffects,
        BirthBlood = page.BirthBlood,
        MotherKnockoutSeconds = page.MotherKnockoutSeconds,
        NewbornKnockoutSeconds = page.NewbornKnockoutSeconds,
        BloodlineButton = page.BloodlineButton,
        EventNotices = page.EventNotices,
        NoticeMatured = page.NoticeMatured,
        NoticeConceived = page.NoticeConceived,
        NoticeMiscarried = page.NoticeMiscarried,
        NoticeBorn = page.NoticeBorn,
        NoticeBirthWaits = page.NoticeBirthWaits,
        NoticeJoined = page.NoticeJoined,
        NoticeInfantDied = page.NoticeInfantDied,
        NoticeReleased = page.NoticeReleased,
        SilentChildHits = page.SilentChildHits,
        SilentUntilAge = page.SilentUntilAge,
        ProtectThoseWhoLeft = page.ProtectThoseWhoLeft,
        NpcChildren = page.NpcChildren,
    };

    /// <summary>
    /// The value that the page would hold after it was given this one: a number limited to the range and moved to the nearest step, a
    /// choice by its name. The same arithmetic as the engine's <c>ModSetting.Convert</c>, in the same order, because its rounding decides
    /// which of two steps a number between them takes; for that reason too the default 1.4286 comes back as 1.43.
    /// As there, a text that is no number and a name that is no choice throw, and a caller refuses a number that is not finite before it
    /// asks.
    /// </summary>
    public static object Convert(SettingInfo info, object value)
    {
        if (info.Kind == SettingKind.Switch) return (bool)value;
        if (info.Kind == SettingKind.Choice)
        {
            Type type = info.Default.GetType();
            string name = value as string ?? value.ToString() ?? "";
            if (!Enum.GetNames(type).Contains(name)) throw new ArgumentException($"Setting '{info.Property}': '{name}' is not one of its options.");

            return Enum.Parse(type, name);
        }

        double v = Math.Clamp(System.Convert.ToDouble(value, CultureInfo.InvariantCulture), info.Min, info.Max);
        v = Math.Clamp(info.Min + Math.Round((v - info.Min) / info.Step) * info.Step, info.Min, info.Max);
        if (info.Kind == SettingKind.Whole) return (int)Math.Round(v); // Not one ?: with the next line: that would make it a double.
        return Math.Round(v, 10);
    }

    /// <summary>
    /// The table held against itself and against the page. Empty when correct: every default lies in its range, no name or key leads to
    /// two settings, and <see cref="CokSettings"/> has just the settings marked OnPage, with the same type, range, step and default.
    /// </summary>
    public static IEnumerable<string> Check()
    {
        var bad = new List<string>();
        var names = new HashSet<string>(StringComparer.Ordinal);
        foreach (SettingInfo info in All)
        {
            if (!names.Add(info.Property)) bad.Add($"{info.Property}: the name is used twice");
            if (info.OriginalKey is { } key && !names.Add(key)) bad.Add($"{info.Property}: the key {key} is used twice");
            if (info.Kind is not (SettingKind.Number or SettingKind.Whole)) continue;

            double value = System.Convert.ToDouble(info.Default, CultureInfo.InvariantCulture);
            if (!(info.Min < info.Max && info.Step > 0)) bad.Add($"{info.Property}: no usable range");
            if (!(value >= info.Min && value <= info.Max)) bad.Add($"{info.Property}: the default {value} is outside its range");
        }

        var page = new CokSettings();
        var shown = new HashSet<string>(StringComparer.Ordinal);
        foreach (PropertyInfo property in typeof(CokSettings).GetProperties(BindingFlags.Instance | BindingFlags.Public))
        {
            // A button has no value and so no row in the table.
            if (property.GetCustomAttribute<SettingAttribute>() is not { } about || property.PropertyType == typeof(Action)) continue;

            shown.Add(property.Name);
            if (All.FirstOrDefault(i => i.Property == property.Name) is not { OnPage: true } info)
            {
                bad.Add($"{property.Name}: on the page, but not in the table as such");
                continue;
            }

            // Equals also compares the types, and takes NaN as equal to NaN: a switch has no range on either side.
            if (!Equals(property.GetValue(page), info.Default)) bad.Add($"{property.Name}: the page's default is {property.GetValue(page)}, the table's {info.Default}");
            if (!about.Min.Equals(info.Min) || !about.Max.Equals(info.Max)) bad.Add($"{property.Name}: the page's range is {about.Min} to {about.Max}");
            if (!double.IsNaN(info.Step) && about.Step != info.Step) bad.Add($"{property.Name}: the page's step is {about.Step}");
        }

        foreach (SettingInfo info in All)
        {
            if (info.OnPage && !shown.Contains(info.Property)) bad.Add($"{info.Property}: missing on the page");
        }

        // The shipped lists against the limits a list file has to meet (design/interface.md 3.6): 1 to 48 chances from 0 to 1;
        // 0 to 50 lines, each at most 200 bytes of UTF-8 and without control characters. That the shipped text of lists.txt
        // parses to these lists is checked with the list file's reader, which is the next unit.
        if (ShippedLists.HourlyChance.Length is < 1 or > 48) bad.Add($"hourly chance: {ShippedLists.HourlyChance.Length} numbers, 1 to 48 are allowed");
        if (ShippedLists.HourlyChance.Any(chance => !(chance >= 0 && chance <= 1))) bad.Add("hourly chance: a number outside 0 to 1");
        foreach ((string heading, ImmutableArray<string> lines) in new[]
            {
                ("fertile window lines", ShippedLists.FertilityLines), ("conception lines", ShippedLists.ConceptionLines),
                ("test conception lines", ShippedLists.ExplicitLines), ("hungry infant lines", ShippedLists.HungryLines),
            }.Concat(ShippedLists.NewbornHair.Select(static list => (ListFile.HairHeading(list.Key.ChildRace, list.Key.Female), list.Value))))
        {
            if (lines.Length > 50) bad.Add($"{heading}: {lines.Length} lines, at most 50 are allowed");
            foreach (string line in lines)
            {
                if (System.Text.Encoding.UTF8.GetByteCount(line) > 200 || line.Any(char.IsControl)) bad.Add($"{heading}: '{line}' is too long or has a control character");
            }
        }

        return bad;
    }

    private static SettingInfo Number(string property, string? key, double min, double max, double step, int stage,
        Func<SettingsSnapshot, double> get, Func<SettingsSnapshot, double, SettingsSnapshot> with, bool onPage = false, bool alwaysUsable = false) =>
        Info(property, key, SettingKind.Number, min, max, step, stage, s => get(s), (s, v) => with(s, (double)v), onPage, alwaysUsable);

    private static SettingInfo Whole(string property, string? key, double min, double max, double step, int stage,
        Func<SettingsSnapshot, int> get, Func<SettingsSnapshot, int, SettingsSnapshot> with, bool onPage = false) =>
        Info(property, key, SettingKind.Whole, min, max, step, stage, s => get(s), (s, v) => with(s, (int)v), onPage);

    private static SettingInfo Switch(string property, string? key, int stage,
        Func<SettingsSnapshot, bool> get, Func<SettingsSnapshot, bool, SettingsSnapshot> with, bool onPage = false) =>
        Info(property, key, SettingKind.Switch, double.NaN, double.NaN, double.NaN, stage, s => get(s), (s, v) => with(s, (bool)v), onPage);

    private static SettingInfo Info(string property, string? key, SettingKind kind, double min, double max, double step, int stage,
        Func<SettingsSnapshot, object> get, Func<SettingsSnapshot, object, SettingsSnapshot> with, bool onPage = false, bool alwaysUsable = false) =>
        new(property, key, kind, min, max, step, get(Default), stage, onPage, alwaysUsable, get, with);
}
