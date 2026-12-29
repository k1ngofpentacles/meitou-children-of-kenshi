using System.Collections.Immutable;
using System.Globalization;
using Meitou.Simulation;
using Meitou.Simulation.Population;

namespace MeitouChildrenOfKenshi;

/// <summary>
/// What the Bloodline panel says of one character (design/interface.md 2.2), in the player's language. <c>Rows</c> are rows 1 to 10,
/// always ten; <c>ChildRows</c> is the whole list that pages through rows 11 to 14 (<see cref="PanelRows.Page"/>), and is empty only while
/// the mod is suspended. An empty text is an empty row. Two views are compared text by text: the arrays compare as references.
/// </summary>
public sealed record PanelView(CharacterId Who, ImmutableArray<string> Rows, ImmutableArray<string> ChildRows)
{
    /// <summary>
    /// What stands in place of one of these texts where it is wider than its row, in the order they are tried (design/interface.md 7): the
    /// world has no font, so it gives the forms, and the panel's drawing takes the first that fits (<see cref="PanelRows.Fit"/>). A line break in a
    /// form makes two lines of the list. They are made of the parts of their text, so two views with the same texts are the same view.
    /// </summary>
    internal ImmutableDictionary<string, ImmutableArray<string>> Shorter { get; init; } = ImmutableDictionary<string, ImmutableArray<string>>.Empty;
}

/// <summary>The fourteen rows as they are drawn at one place of the list, that place inside its limits, and whether the list has more
/// lines than the panel, which is when "Up" and "Down" are there.</summary>
internal sealed record PanelPage(ImmutableArray<string> Rows, int Scroll, bool Pages);

/// <summary>
/// The texts of the Bloodline panel (design/interface.md 3.3): a pure function from the world's state to <see cref="PanelView"/>. It draws
/// nothing at random, changes nothing and gives nobody a lasting id; asked in the serial phases, where the engine's current state is read.
/// The numbers are those the rules use: the window is <see cref="ConceptionMath.Window"/>'s, the days are the hold's and growth's own.
/// Each text is one whole message for the translator, with its spaces; the leading spaces of row 6 and those before a mark are added here.
/// </summary>
internal static class PanelRows
{
    /// <summary>The rows above the list, and those of the list that are seen at once.</summary>
    internal const int Fixed = 10, Lines = 4;

    // ---- the messages: every string constant of this class is one ------------------------------------------------------------------

    internal const string Paused = "Children of Kenshi is paused for this save.";
    internal const string Reason = "Reason: {1}";
    internal const string StartAfresh = "To start afresh, type cok-state restart in the console.";
    internal const string UpdateMod = "Update Children of Kenshi to use this save's family data.";
    internal const string TryOnceMore = "Load or start the game again to try once more.";

    // Shorter than the sentence of the notice, which has room for more: that one was cut at the panel's edge (3.3).
    internal const string IfThisStays = "If this stays, cok-state restart starts without the family data.";

    internal const string Name = "Name:  {1}";
    internal const string Race = "Race:  {1}";
    internal const string RaceUnknown = "Race:  N/A";
    internal const string Female = "Sex:  Female";
    internal const string Male = "Sex:  Male";
    // Who ages (design/aging.md 9): the whole years, and for who died of age the cause, one of the seven below.
    internal const string FemaleAged = "Sex:  Female   Age:  {1}";
    internal const string MaleAged = "Sex:  Male   Age:  {1}";
    internal const string FemaleDied = "Sex:  Female   Died at {1}: {2}";
    internal const string MaleDied = "Sex:  Male   Died at {1}: {2}";
    internal const string CauseAsleep = "in their sleep";
    internal const string CauseHeart = "heart failure";
    internal const string CauseStroke = "a stroke";
    internal const string CausePneumonia = "pneumonia";
    internal const string CauseFrailty = "frailty";
    internal const string CauseFall = "a fall";
    internal const string CauseClot = "a blood clot in the lung";
    internal const string Parents = "Father: {1}   Mother: {2}";
    internal const string ParentsUnknown = "Parents Unknown";
    internal const string Unknown = "Unknown";

    internal const string ClosedPregnant = "Fertility:  CLOSED (pregnant)";
    internal const string ClosedCooldown = "Fertility:  CLOSED (Cooldown: {1} days)";
    internal const string ClosedMaximum = "Fertility:  CLOSED (maximum children)";
    internal const string ClosedAge = "Fertility:  CLOSED (past childbearing age)";
    internal const string NotSeenYet = "Fertility:  N/A (not seen by Bloodlines yet)";
    internal const string OpenAlways = "Fertility:  OPEN (always)";
    internal const string Open = "Fertility:  OPEN (closes in {1} days)";
    internal const string Closed = "Fertility:  CLOSED (opens in {1} days)";
    internal const string FertilityNotTracked = "Fertility:  N/A (not tracked)";
    internal const string FertilityNone = "Fertility:  N/A";
    internal const string Window = "[window {1} of {2} days]";

    // Tonight's chance, and why there is none.
    internal const string TonightChance = "Tonight: {1}% with {2}";
    internal const string TonightInterrupted = "Tonight: {1}% with {2} (interrupted)";

    // The same two where the name does not fit.
    internal const string TonightChanceAlone = "Tonight: {1}%";
    internal const string TonightInterruptedAlone = "Tonight: {1}% (interrupted)";
    internal const string TonightNoPartner = "Tonight: no partner";
    internal const string TonightSwitchedOff = "Tonight: no, switched off in the settings";
    internal const string TonightKin = "Tonight: no, they are close kin";
    internal const string TonightRaces = "Tonight: no, their races cannot have children";
    internal const string TonightFactionFull = "Tonight: no, the faction is full";
    internal const string TonightSheSlave = "Tonight: no, she is a slave";
    internal const string TonightHeSlave = "Tonight: no, he is a slave";
    internal const string TonightSheChained = "Tonight: no, she is in chains";
    internal const string TonightHeChained = "Tonight: no, he is in chains";
    internal const string TonightSheKidnapped = "Tonight: no, she is being carried off";
    internal const string TonightHeKidnapped = "Tonight: no, he is being carried off";
    internal const string TonightSheDown = "Tonight: no, she is unconscious";
    internal const string TonightHeDown = "Tonight: no, he is unconscious";
    internal const string TonightSheHurt = "Tonight: no, she is hurt";
    internal const string TonightHeHurt = "Tonight: no, he is hurt";
    internal const string TonightNotPossible = "Tonight: no, they cannot conceive";

    internal const string EarlyChildhood = "Early Childhood: {1} days left";
    internal const string MaturesIn = "Matures in {1} days";
    internal const string MaturingNow = "Maturing now";
    internal const string StaysAChild = "Stays a child";

    internal const string NotPregnant = "Pregnancy:  not pregnant";
    internal const string DueIn = "Pregnancy:  pregnant, due in {1} days";
    internal const string DueWarned = "Pregnancy:  due in {1} days; lost if the faction stays full";
    internal const string DueNow = "Pregnancy:  pregnant, due now";
    internal const string DueWaitsForRoom = "Pregnancy:  pregnant, waiting for room in the faction";
    internal const string DueRefused = "Pregnancy:  pregnant, due; the game refuses the child";
    internal const string DueNoTemplate = "Pregnancy:  pregnant, due; her race has no child template";
    internal const string PregnancyNotTracked = "Pregnancy:  N/A (not tracked)";
    internal const string PregnancyNone = "Pregnancy:  N/A";

    internal const string ConceivedOn = "Conceived:  day {1}   Father:  {2}";
    internal const string ConceivedNone = "Conceived:  N/A";
    internal const string CooldownLeft = "Cooldown:  {1} days left";
    internal const string CooldownOver = "Cooldown:  none";
    internal const string CooldownNone = "Cooldown:  N/A";

    internal const string ChildrenOfMaximum = "Children:  {1} of {2}";
    internal const string Children = "Children:  {1}";
    internal const string Showing = "[showing {1}-{2} of {3}]";
    internal const string ChildAndFather = "-  {1}  (father: {2})";
    internal const string ChildAndMother = "-  {1}  (mother: {2})";
    internal const string Dead = "(dead)";
    internal const string DeadOfAge = "(died at {1}: {2})";
    internal const string FatherDied = "Father {1} died at {2}: {3}";
    internal const string MotherDied = "Mother {1} died at {2}: {3}";
    internal const string Away = "(away)";
    internal const string StillMissing = "-  {1}  (still missing)";
    internal const string NoneFound = "-  none found among your characters";

    // An infant, behind the line of any child: where it is, and on the panels of its mother and of whoever carries it the days until it joins, the
    // game's word for its hunger, and whether it frets. Each is one whole message, because a language may want another order.
    internal const string InArms = "(infant)  in {1}'s arms";
    internal const string InArmsDays = "(infant)  in {1}'s arms, joins in {2} days";
    internal const string InArmsHungry = "(infant)  in {1}'s arms, joins in {2} days, {3}";
    internal const string InArmsFrets = "(infant)  in {1}'s arms, joins in {2} days, fretting";
    internal const string InArmsHungryFrets = "(infant)  in {1}'s arms, joins in {2} days, {3}, fretting";
    internal const string Taken = "(infant)  taken";
    internal const string TakenDays = "(infant)  taken, joins in {1} days";
    internal const string TakenHungry = "(infant)  taken, joins in {1} days, {2}";
    internal const string TakenFrets = "(infant)  taken, joins in {1} days, fretting";
    internal const string TakenHungryFrets = "(infant)  taken, joins in {1} days, {2}, fretting";
    internal const string TakenLate = "(infant)  taken, joins when set down";
    internal const string TakenLateHungry = "(infant)  taken, joins when set down, {1}";
    internal const string TakenLateFrets = "(infant)  taken, joins when set down, fretting";
    internal const string TakenLateHungryFrets = "(infant)  taken, joins when set down, {1}, fretting";
    internal const string InBed = "(infant)  in a bed";
    internal const string InBedDays = "(infant)  in a bed, joins in {1} days";
    internal const string InBedHungry = "(infant)  in a bed, joins in {1} days, {2}";
    internal const string InBedFrets = "(infant)  in a bed, joins in {1} days, fretting";
    internal const string InBedHungryFrets = "(infant)  in a bed, joins in {1} days, {2}, fretting";
    internal const string OnGround = "(infant)  on the ground";
    internal const string OnGroundDays = "(infant)  on the ground, joins in {1} days";
    internal const string OnGroundHungry = "(infant)  on the ground, joins in {1} days, {2}";
    internal const string OnGroundFrets = "(infant)  on the ground, joins in {1} days, fretting";
    internal const string OnGroundHungryFrets = "(infant)  on the ground, joins in {1} days, {2}, fretting";

    /// <summary>The five messages of one place: that alone, and with the days, for an infant that is hungry, that frets, or both.</summary>
    private sealed record PlaceTexts(string Alone, string Days, string Hungry, string Frets, string HungryFrets);

    private static readonly PlaceTexts
        ArmsTexts = new(InArms, InArmsDays, InArmsHungry, InArmsFrets, InArmsHungryFrets),
        TakenTexts = new(Taken, TakenDays, TakenHungry, TakenFrets, TakenHungryFrets),
        LateTexts = new(Taken, TakenLate, TakenLateHungry, TakenLateFrets, TakenLateHungryFrets),
        BedTexts = new(InBed, InBedDays, InBedHungry, InBedFrets, InBedHungryFrets),
        GroundTexts = new(OnGround, OnGroundDays, OnGroundHungry, OnGroundFrets, OnGroundHungryFrets);

    // ---- the view ------------------------------------------------------------------------------------------------------------------

    /// <summary>The panel of this character now; null when it is not in the world, so that whoever shows the panel keeps the last one. While
    /// the mod is suspended it is the reason and the way out, whoever is asked for.</summary>
    internal static PanelView? Build(CokWorld world, CharacterId who)
    {
        Func<string, object?[], string> tr = world.Host.Tr;
        if (world.Suspended is { } reason) return Suspended(tr, who, reason);
        if (world.Eligibility.Find(who) is not { } cold) return null;

        // Read, never given: a character without a lasting id is in none of the mod's tables.
        long? lasting = cold.LastingId.IsNone ? null : Ids.Of(cold.LastingId);
        Person? person = lasting is long id ? world.People.Find(id) : null;
        bool female = cold.Appearance?.Female == true;

        // The conception's word for her: an adult race is one whose women bear children (design/conception.md 3.4.2, test 1).
        Cycle? cycle = female && lasting is long hers && cold.Race is { } race && world.Races.ChildrenOf(race.StringId) is not null
            ? world.Women.GetValueOrDefault(hers)
            : null;

        var shorter = new Dictionary<string, ImmutableArray<string>>(StringComparer.Ordinal);
        ImmutableArray<string> children = ChildLines(world, cold, female, shorter, out int count);
        ImmutableArray<string>.Builder rows = ImmutableArray.CreateBuilder<string>(Fixed);
        rows.Add(tr(Name, [Shown(cold.Name)]));                                                                              // 1
        rows.Add(cold.Race is { } its && (its.Name.Length > 0 ? its.Name : its.StringId) is { Length: > 0 } raceName
            ? tr(Race, [Shown(raceName)])
            : tr(RaceUnknown, []));                                                                                          // 2
        rows.Add(SexRow(world, female, lasting));                                                                            // 3
        rows.Add(ParentsRow(world, person));                                                                                 // 4
        if (cycle is not null)
        {
            SettingsSnapshot settings = world.Settings;
            double now = world.Clock.Day;
            double? cooldown = cycle.CooldownEnd is double end && now < end ? end - now : null;
            rows.Add(FertilityRow(tr, cycle, settings, now, cooldown, world.Aging.ChildBearing(cycle.Lasting) <= 0));                                                      // 5
            string window = Inset(tr(Window, [Setting(settings.WindowDays), Setting(settings.CycleDays)]));
            string sixth = window;
            if (Tonight(world, cycle, now, cooldown) is { } tonight)
            {
                sixth += "   " + tonight.Text;
                shorter[sixth] = [window + "   " + tonight.Shorter];
            }

            rows.Add(sixth);                                                                                                 // 6
            rows.Add(PregnancyRow(world, cold, cycle, now));                                                                 // 7
            rows.Add(cycle.Pregnancy is { } pregnancy                                                                        // 8
                ? tr(ConceivedOn, [Tenth(pregnancy.ConceptionDay), FatherOf(world, pregnancy)])
                : tr(ConceivedNone, []));
            rows.Add(cooldown is double left ? tr(CooldownLeft, [Tenth(left)]) : tr(CooldownOver, []));                      // 9
            rows.Add(tr(ChildrenOfMaximum, [Whole(cycle.ChildCount), Whole(settings.MaxChildren)]));                         // 10
        }
        else
        {
            Child? child = lasting is long own ? world.Children.GetValueOrDefault(own) : null;
            rows.Add(tr(female ? FertilityNotTracked : FertilityNone, []));                                                  // 5
            rows.Add(MaturityRow(world, cold, child, person));                                                               // 6
            rows.Add(tr(female ? PregnancyNotTracked : PregnancyNone, []));                                                  // 7
            rows.Add(tr(ConceivedNone, []));                                                                                 // 8
            rows.Add(tr(CooldownNone, []));                                                                                  // 9
            rows.Add(tr(Children, [Whole(count)]));                                                                          // 10
        }

        return new PanelView(who, rows.MoveToImmutable(), children) { Shorter = shorter.ToImmutableDictionary(StringComparer.Ordinal) };
    }

    /// <summary>
    /// The view with every text in the first of its forms that fits its row, and in its last one where none does; the engine then cuts that at
    /// the row's edge, as it cuts a text that has no shorter form (3.3). A form of two lines goes by its first: the line below is the same in every
    /// form that has one, so its width says nothing about which of them to take.
    /// </summary>
    /// <param name="fits">Whether a text is no wider than a row, in the font and the size it is drawn in.</param>
    internal static PanelView Fit(PanelView view, Func<string, bool> fits)
    {
        if (view.Shorter.IsEmpty) return view;

        return new PanelView(view.Who, [.. view.Rows.Select(First)], [.. view.ChildRows.SelectMany(line => First(line).Split('\n'))]);

        string First(string text) => !view.Shorter.TryGetValue(text, out ImmutableArray<string> forms) || fits(text) ? text
            : forms.FirstOrDefault(form => fits(form.Split('\n')[0]), forms[^1]);
    }

    /// <summary>
    /// The fourteen rows with the list at this place, which is held to its limits: a list that has become shorter is shown from its last
    /// four lines. Row 10 gets the bracket that says which lines are seen.
    /// Choice: this stands beside the rows and not with the panel's drawing, because the bracket is a part of row 10 and the place in the
    /// list is the display's (3.4, "Up / Down"), which a view made in the serial step does not know. <paramref name="tr"/> is
    /// <c>CokHost.Tr</c>, which any thread may call.
    /// </summary>
    internal static PanelPage Page(PanelView view, int scroll, Func<string, object?[], string> tr)
    {
        int all = view.ChildRows.Length, at = Math.Clamp(scroll, 0, Math.Max(0, all - Lines));
        ImmutableArray<string>.Builder rows = ImmutableArray.CreateBuilder<string>(Fixed + Lines);
        rows.AddRange(view.Rows);
        if (all > Lines) rows[Fixed - 1] += "   " + tr(Showing, [Whole(at + 1), Whole(Math.Min(at + Lines, all)), Whole(all)]);
        for (int i = at; i < at + Lines; i++) rows.Add(i < all ? view.ChildRows[i] : "");
        return new PanelPage(rows.MoveToImmutable(), at, all > Lines);
    }

    /// <summary>A row as a player reads it, for a line of the log: the overlay shows <c>##</c> as one <c>#</c>.</summary>
    internal static string Read(string row) => row.Replace("##", "#", StringComparison.Ordinal);

    // ---- a suspended world ---------------------------------------------------------------------------------------------------------

    private static PanelView Suspended(Func<string, object?[], string> tr, CharacterId who, string reason)
    {
        var rows = new string[Fixed];
        Array.Fill(rows, "");
        rows[0] = tr(Paused, []);
        rows[1] = tr(Reason, [tr(reason, [])]);

        // The three ways out of the notice (Notices.SuspendedMessage). Data of a newer version is healthy: a fresh start would give it up,
        // so its row does not name the command.
        switch (reason)
        {
            case StateReader.Newer:
                rows[2] = tr(UpdateMod, []);
                break;
            case CokWorld.ReadyFailed:
                rows[2] = tr(TryOnceMore, []);
                rows[3] = tr(IfThisStays, []);
                break;
            default:
                rows[2] = tr(StartAfresh, []);
                break;
        }

        return new PanelView(who, [.. rows], []);
    }

    // ---- the age and the end -------------------------------------------------------------------------------------------------------

    /// <summary>The sex, with the age of who ages, and the age and the cause of who died of it, as long as the body is there.</summary>
    private static string SexRow(CokWorld world, bool female, long? lasting)
    {
        Func<string, object?[], string> tr = world.Host.Tr;
        if (lasting is not long id) return tr(female ? Female : Male, []);
        if (world.Aging.DeadOf(id) is { } dead) return tr(female ? FemaleDied : MaleDied, [Years(dead), tr(CauseText(dead.Cause), [])]);

        return world.Aging.Of(id) is { } person ? tr(female ? FemaleAged : MaleAged, [Years(person)]) : tr(female ? Female : Male, []);
    }

    private static string Years(Aged person) => Whole((int)Math.Floor(person.Years));

    internal static string CauseText(NaturalCause cause) => cause switch
    {
        NaturalCause.HeartFailure => CauseHeart,
        NaturalCause.Stroke => CauseStroke,
        NaturalCause.Pneumonia => CausePneumonia,
        NaturalCause.Frailty => CauseFrailty,
        NaturalCause.Fall => CauseFall,
        NaturalCause.BloodClot => CauseClot,
        _ => CauseAsleep,
    };

    /// <summary>The line of a parent that died of age; null for every other. Its own panel goes with its body, so the cause stands on its children's.</summary>
    private static string? ParentDied(CokWorld world, PersonId? id, string message) =>
        id is { } parent && world.People.Resolve(parent).Lasting is long lasting && world.Aging.DeadOf(lasting) is { } dead
            ? world.Host.Tr(message, [Shown(world.NameOf(lasting)), Years(dead), world.Host.Tr(CauseText(dead.Cause), [])])
            : null;

    // ---- the parents ---------------------------------------------------------------------------------------------------------------

    private static string ParentsRow(CokWorld world, Person? person)
    {
        string? father = ParentName(world, person?.Father, person?.FatherText), mother = ParentName(world, person?.Mother, person?.MotherText);
        return father is null && mother is null
            ? world.Host.Tr(ParentsUnknown, [])
            : world.Host.Tr(Parents, [OrUnknown(world, father), OrUnknown(world, mother)]);
    }

    /// <summary>
    /// A parent's present name; the name an old save had, for one who was never found; null when the parent is missing.
    /// Choice: a parent on record of whom no name is known, as an ancestor out of an old save can be, is shown as a missing one:
    /// <c>Unknown</c>. The design names the empty name for row 1 alone, where it is shown as it is.
    /// </summary>
    private static string? ParentName(CokWorld world, PersonId? id, string? text)
    {
        string? name = id is not { } parent ? text : world.People.Find(parent) is { } person ? world.People.NameOf(person) : null;
        return string.IsNullOrEmpty(name) ? null : name;
    }

    private static string OrUnknown(CokWorld world, string? name) => name is null ? world.Host.Tr(Unknown, []) : Shown(name);

    /// <summary>The father of the child she carries: as he is called now, else as he was at the conception. The originals' word for a father
    /// without a name, <c>unknown</c>, which <see cref="ParentValues.Name"/> keeps, is none (design/conception.md 3.8, "the interface shows its
    /// own word").</summary>
    private static string FatherOf(CokWorld world, Pregnancy pregnancy) =>
        OrUnknown(world, ParentName(world, pregnancy.Father, null) ?? (pregnancy.FatherValues.Name is { Length: > 0 } then and not "unknown" ? then : null));

    // ---- a tracked woman -----------------------------------------------------------------------------------------------------------

    private static string FertilityRow(Func<string, object?[], string> tr, Cycle cycle, SettingsSnapshot settings, double now, double? cooldown, bool pastAge)
    {
        if (cycle.Pregnancy is not null) return tr(ClosedPregnant, []);
        if (cooldown is double left) return tr(ClosedCooldown, [Tenth(left)]);
        if (cycle.ChildCount >= settings.MaxChildren) return tr(ClosedMaximum, []);
        if (pastAge) return tr(ClosedAge, []);

        // Until the first beat after she was first seen, and as long as a pause lasts.
        if (cycle.Offset is not double offset) return tr(NotSeenYet, []);
        if (settings.WindowDays >= settings.CycleDays) return tr(OpenAlways, []);

        FertileWindow window = ConceptionMath.Window(now, offset, settings.CycleDays, settings.WindowDays);
        return tr(window.Open ? Open : Closed, [Tenth(window.DaysLeft)]);
    }

    /// <summary>
    /// Row 6 after the bracket (3.3.1): the chance of a child tonight, or why there is none; null where row 5 already says that she cannot
    /// conceive now, and with <c>ShowFertility</c> off, which hides it and changes no rule (answer 109). The chance is that of the hours
    /// still to come, eight at the most and fewer when the window closes sooner (answer 120), by the table the hourly draws go by.
    /// Beside it the shorter text for a row that is too narrow: from the chance the name goes, from a reason the word for tonight (7).
    /// </summary>
    private static (string Text, string Shorter)? Tonight(CokWorld world, Cycle cycle, double now, double? cooldown)
    {
        SettingsSnapshot settings = world.Settings;
        if (!settings.ShowFertility || cycle.Pregnancy is not null || cooldown is not null || cycle.ChildCount >= settings.MaxChildren || world.Aging.ChildBearing(cycle.Lasting) <= 0 || cycle.Offset is not double offset)
            return null;

        FertileWindow window = ConceptionMath.Window(now, offset, settings.CycleDays, settings.WindowDays);
        if (!window.Open) return null;

        Func<string, object?[], string> tr = world.Host.Tr;

        // Before the refusal and the session: with the setting off the next beat drops both (Conception.Turn, 11) and draws nothing before it, so until then,
        // which in a pause is for as long as it lasts, a chance or a fault of his would be untrue. cok-conceive makes a pregnancy at once and never a session.
        // Choice: this place in the order, and the words: they name the settings and not the row of the page, whose label is too long for this one.
        // The table of design/interface.md 3.3.1 does not have the case.
        if (!settings.AutomaticPregnancy) return Reason(tr(TonightSwitchedOff, []));
        if (cycle.Refusal.Block != Block.None) return Reason(tr(Refused(cycle.Refusal), []));
        if (cycle.Session is not { } session) return Reason(tr(TonightNoPartner, []));

        double elapsed = (session.PausedAt ?? world.Clock.Hour) - session.StartHour;
        double left = settings.WindowDays >= settings.CycleDays ? double.PositiveInfinity : window.DaysLeft * 24;
        double chance = ConceptionMath.ChanceOver(settings.HourlyChance, session.Rolled, ConceptionMath.NightDraws(elapsed, left, session.Rolled), world.Aging.ChildBearing(cycle.Lasting));
        string percent = Whole((int)Math.Floor(chance * 100 + 0.5)), father = OrUnknown(world, ParentName(world, session.Father, null));
        return session.PausedAt is null
            ? (tr(TonightChance, [percent, father]), tr(TonightChanceAlone, [percent]))
            : (tr(TonightInterrupted, [percent, father]), tr(TonightInterruptedAlone, [percent]));

        // "Tonight: " in every language is all up to the colon (cok-offline, TranslationChecks); a text without one stays whole.
        static (string, string) Reason(string text) => (text, text[(text.IndexOf(':') + 1)..].TrimStart());
    }

    /// <summary>Why the man in her bed cannot be the father. What the table of 3.3.1 does not name ends the check before a man is looked for,
    /// or does not come up between people in one bed.</summary>
    private static string Refused(Verdict verdict) => (verdict.Block, verdict.OnFather) switch
    {
        (Block.Related, _) => TonightKin,
        (Block.Pair, _) => TonightRaces,
        (Block.FactionFull, _) => TonightFactionFull,
        (Block.Slave, false) => TonightSheSlave,
        (Block.Slave, true) => TonightHeSlave,
        (Block.Chained, false) => TonightSheChained,
        (Block.Chained, true) => TonightHeChained,
        (Block.Kidnapped, false) => TonightSheKidnapped,
        (Block.Kidnapped, true) => TonightHeKidnapped,
        (Block.Down, false) => TonightSheDown,
        (Block.Down, true) => TonightHeDown,
        (Block.Hurt, false) => TonightSheHurt,
        (Block.Hurt, true) => TonightHeHurt,
        _ => TonightNotPossible,
    };

    /// <summary>
    /// Row 7. After a pregnancy has ended, with a birth, a miscarriage or a stillbirth, she is not pregnant, and nothing here tells them apart.
    /// Before the due moment the warning of a full faction (answer 196); from it on never a number, and what keeps the child from being born.
    /// Choice: where her race has no child template and something else is noted too, the template is named: the birth asks for it first
    /// (design/conception.md 3.8, step 1) and then for no room, so nothing else holds the child up. The table of 3.3 gives no order of the two faults.
    /// </summary>
    private static string PregnancyRow(CokWorld world, CharacterCold her, Cycle cycle, double now)
    {
        Func<string, object?[], string> tr = world.Host.Tr;
        if (cycle.Pregnancy is not { } pregnancy) return tr(NotPregnant, []);
        if (now < pregnancy.DueDay) return tr(cycle.NoRoomSince is null ? DueIn : DueWarned, [Tenth(pregnancy.DueDay - now)]);
        if (!world.Eligibility.HasChildTemplate(her)) return tr(DueNoTemplate, []);

        return tr(cycle.Waiting switch
        {
            Waiting.Faction => DueWaitsForRoom,
            Waiting.Place => DueRefused,
            _ => DueNow,
        }, []);
    }

    // ---- a child -------------------------------------------------------------------------------------------------------------------

    /// <summary>
    /// Row 6 of somebody who is not tracked: how long the child is a child; empty for everybody else, for a dead child and for an infant,
    /// whose days stand on the panels of its mother and its carrier.
    /// </summary>
    private static string MaturityRow(CokWorld world, CharacterCold cold, Child? child, Person? person)
    {
        if (child is null || person is { Dead: true }) return "";

        switch (child.Phase)
        {
            case Phase.Held:
                // A held child always has its first day; one whose hold begins in the next step has all its days before it.
                double now = world.Clock.Day;
                return Left(EarlyChildhood, world.Hold.Length(child) - (now - (child.HoldBornDay ?? now)));

            case Phase.Growing:
                return world.Growth.DaysLeft(child) is not { } days ? "" : days.Left > 0 ? Left(MaturesIn, days.Left) : Inset(world.Host.Tr(MaturingNow, []));

            case Phase.Grown:
                bool full = world.Growth.OverrideOf(child.TemplateId) is { Full: true };
                string? text = child.GrownBy switch
                {
                    GrownBy.KenshiMark => StaysAChild,

                    // Once its mark is gone the child grows on: with the next look at it, it has days again.
                    GrownBy.Mark => full ? StaysAChild : null,

                    // The race change is under way or has failed, and is tried again; not where the race's file or the player's list keeps the
                    // child as it is.
                    _ => !full && cold.Race?.StringId == child.RaceKey && Growth.ChangesRace(world.Races.ByChildRace(child.RaceKey)) ? MaturingNow : null,
                };
                return text is null ? "" : Inset(world.Host.Tr(text, []));

            default:
                return "";
        }

        string Left(string message, double days) => Inset(world.Host.Tr(message, [Tenth(Math.Max(0.1, days))]));
    }

    // ---- the list ------------------------------------------------------------------------------------------------------------------

    /// <summary>
    /// The lines of rows 11 and on: every child on record (answer 119), those with the player first, then the away, then the dead, each group
    /// by present name; after them the children of a start family that are still missing, in the order given. An infant that is with the player
    /// has what is told of it behind its line (3.3.2). Before all of them stands the infant of somebody else that this character carries.
    /// </summary>
    /// <param name="shorter">Gets the shorter forms of the lines of infants.</param>
    /// <param name="count">The children, without the missing ones and without an infant that is not theirs: the number of row 10 for everybody but a
    /// tracked woman.</param>
    private static ImmutableArray<string> ChildLines(CokWorld world, CharacterCold cold, bool female, Dictionary<string, ImmutableArray<string>> shorter, out int count)
    {
        count = 0;
        Func<string, object?[], string> tr = world.Host.Tr;
        ImmutableArray<string>.Builder lines = ImmutableArray.CreateBuilder<string>();
        if (Fostered(world, cold) is { } foster)
        {
            Person? infant = world.People.Find(foster.Lasting);
            string name = Shown(world.NameOf(foster.Lasting));
            lines.Add(InfantLine(name, tr(ChildAndMother, [name, OrUnknown(world, ParentName(world, infant?.Mother, infant?.MotherText))]), InfantText(world, foster, whole: true), shorter));
        }

        // By id and not as a person: a parent whose children are all still missing need not be in the family tree yet.
        if (ParentIn(cold) is { } who)
        {
            long? held = InfantMark.CarriedBy(world, cold)?.Lasting;
            var children = world.People.ChildrenOf(who)
                .Select(child => (Child: child, Name: world.People.NameOf(child), Mark: child.Dead ? Dead : world.People.WithPlayer(child.Id) ? null : Away))
                .OrderBy(static entry => entry.Mark switch { null => 0, Away => 1, _ => 2 })
                .ThenBy(static entry => entry.Name, StringComparer.Ordinal).ThenBy(static entry => entry.Child.Id);
            foreach ((Person child, string name, string? mark) in children)
            {
                // The other parent, as the originals' panel goes by the sex of the one it shows.
                string? other = female ? ParentName(world, child.Father, child.FatherText) : ParentName(world, child.Mother, child.MotherText);
                string line = tr(female ? ChildAndFather : ChildAndMother, [Shown(name), OrUnknown(world, other)]);
                if (mark is Dead && child.Id.Lasting is long gone && world.Aging.DeadOf(gone) is { } old) line += "  " + tr(DeadOfAge, [Years(old), tr(CauseText(old.Cause), [])]);
                else if (mark is not null) line += "  " + tr(mark, []);
                else if (InfantOf(world, child) is { } infant)
                {
                    bool mother = child.Mother is { } hers && world.People.Resolve(hers) == world.People.Resolve(who);
                    line = InfantLine(Shown(name), line, InfantText(world, infant, whole: mother || infant.Lasting == held), shorter);
                }

                lines.Add(line);
                count++;
            }

            foreach (string name in world.StartFamilies.StillMissing(who))
            {
                // The word for a child without a name is the mod's and is translated; a name out of a family's file is shown as it stands.
                lines.Add(tr(StillMissing, [Shown(name == StartFamilies.NoName ? tr(name, []) : name)]));
            }
        }

        // Choice: the text for "no line at all" is a line of the list, so that an empty list is that of a suspended world, whose rows 11 to 14
        // are empty.
        if (lines.Count == 0) lines.Add(tr(NoneFound, []));

        // Below the children, the parents that died of age.
        if (ParentIn(cold) is { } self && world.People.Find(self) is { } person)
        {
            if (ParentDied(world, person.Father, FatherDied) is { } father) lines.Add(father);
            if (ParentDied(world, person.Mother, MotherDied) is { } mother) lines.Add(mother);
        }

        return lines.ToImmutable();
    }

    private static PersonId? ParentIn(CharacterCold cold) => cold.LastingId.IsNone ? null : PersonId.Of(Ids.Of(cold.LastingId));

    // ---- an infant (3.3.2) -----------------------------------------------------------------------------------------------------------

    /// <summary>The record of a living child that is an infant now.</summary>
    private static Child? InfantOf(CokWorld world, Person child) =>
        child is { Dead: false, Id.Lasting: long lasting } && world.Children.TryGetValue(lasting, out Child? record) && record.Phase == Phase.Infant ? record : null;

    /// <summary>The infant this character carries and is no parent of.</summary>
    private static Child? Fostered(CokWorld world, CharacterCold cold) =>
        InfantMark.CarriedBy(world, cold) is { } held && !(ParentIn(cold) is { } who && world.People.ChildrenOf(who).Any(child => child.Id.Lasting == held.Lasting)) ? held : null;

    /// <summary>Every infant whose line, with what is told of it, stands on the panel of this character: for the feed, which compares their marks.</summary>
    internal static IEnumerable<Child> Infants(CokWorld world, CharacterCold cold)
    {
        if (Fostered(world, cold) is { } held) yield return held;
        if (ParentIn(cold) is not { } who) yield break;

        foreach (Person child in world.People.ChildrenOf(who))
        {
            if (InfantOf(world, child) is { } infant && world.People.WithPlayer(child.Id)) yield return infant;
        }
    }

    /// <summary>
    /// The whole line of an infant that is with the player. Where it is too wide "the other parent's bracket goes first; if it is still too long, the
    /// part from the place on goes into a line of its own below" (7). The bracket is then back on the first line, where that has room for it (the
    /// player, 2026-12-26, by 13:06: "Yes, show it (Recommended)").
    /// Choice: the line below begins three spaces in, about under the name. By the font's widths that leaves room for the longest text with a carrier's
    /// name of ten letters, and the eight spaces of row 6 for one of eight. A longer name is cut again: the design has no further step.
    /// </summary>
    /// <param name="line">The line of any child, with the other parent.</param>
    /// <param name="told">What is told of the infant: its mark, two spaces, and from there on the place, in every language (cok-offline,
    /// TranslationChecks).</param>
    private static string InfantLine(string name, string line, string told, Dictionary<string, ImmutableArray<string>> shorter)
    {
        string whole = line + "  " + told, alone = "-  " + name + "  ";
        int place = told.IndexOf("  ", StringComparison.Ordinal);
        if (place < 0) shorter[whole] = [alone + told];
        else
        {
            string first = told[..place] + "\n   " + told[(place + 2)..];
            shorter[whole] = [alone + told, line + "  " + first, alone + first];
        }

        return whole;
    }

    /// <summary>What stands behind the line of an infant that is with the player.</summary>
    /// <param name="whole">On the panel of its mother and of its carrier; on another parent's the place alone.</param>
    private static string InfantText(CokWorld world, Child infant, bool whole)
    {
        Func<string, object?[], string> tr = world.Host.Tr;
        InfantMark mark = InfantMark.Of(world, infant);
        PlaceTexts texts = mark.Place switch
        {
            InfantPlace.Arms => ArmsTexts,
            InfantPlace.Taken => mark.Late ? LateTexts : TakenTexts,
            InfantPlace.Bed => BedTexts,
            _ => GroundTexts,
        };

        // In the order of the placeholders, which count what a message has.
        var values = new List<object?>(3);
        if (mark.Place == InfantPlace.Arms) values.Add(Shown(world.Eligibility.Find(mark.Carrier)?.Name ?? ""));
        if (!whole) return tr(texts.Alone, [.. values]);

        if (!mark.Late) values.Add(Tenth(Math.Max(0.1, InfantMark.DaysLeft(world, infant))));
        if (mark.Hunger is { } word) values.Add(tr(word, []));
        return tr((mark.Hunger is not null, mark.Frets) switch
        {
            (false, false) => texts.Days,
            (true, false) => texts.Hungry,
            (false, true) => texts.Frets,
            _ => texts.HungryFrets,
        }, [.. values]);
    }

    // ---- words and numbers -----------------------------------------------------------------------------------------------------------

    /// <summary>In an overlay's text <c>#RRGGBB</c> is a colour and <c>##</c> is one <c>#</c>: without this a character named <c>#FF0000</c> would have
    /// no name. Choice: the name of a race and of a missing child, which come out of other mods' files, are treated the same.</summary>
    private static string Shown(string name) => name.Replace("#", "##", StringComparison.Ordinal);

    private static string Inset(string text) => "        " + text;

    /// <summary>C's <c>%.1f</c>.</summary>
    private static string Tenth(double value) => value.ToString("F1", CultureInfo.InvariantCulture);

    /// <summary>C's <c>%g</c>.</summary>
    private static string Setting(double value) => value.ToString("G6", CultureInfo.InvariantCulture);

    private static string Whole(int value) => value.ToString(CultureInfo.InvariantCulture);
}
