using System.Globalization;
using Meitou.Simulation;
using Meitou.Simulation.Bodies;

namespace MeitouChildrenOfKenshi;

/// <summary>
/// Conception's commands (design/conception.md 7.1; design/tests.md 3.10). Those that stand for console functions of the original:
/// <c>cok-cycle</c>, <c>cok-couple</c>, <c>cok-conceive</c>, <c>cok-cancel</c>, <c>cok-lineage</c> and <c>cok-set-parents</c>. Those for
/// tests, which set what is kept of a woman: <c>cok-pregnancy-at</c>, <c>cok-window</c>, <c>cok-cycle-set</c>, <c>cok-session</c> and
/// <c>cok-line-again</c>, and <c>cok-part</c>, which hurts a body part. <c>cok-awake</c> shows how a birth left mother and child. And the golden sets <c>reasons</c>, <c>pregnancy</c> and <c>birth</c>. <c>cok-conceive</c> and
/// <c>cok-cancel</c> wait for step 4 of the next tick; all others act at once, also in a pause.
/// </summary>
internal static class ConceptionCommands
{
    /// <summary>The words for head, chest and stomach, by the part's place (<see cref="Eligibility.Ratio"/>).</summary>
    private static readonly string[] Parts = ["head", "chest", "stomach"];

    /// <summary>What stands for a value that cannot be read, or that she does not have.</summary>
    private const string None = "-";

    internal static void Add(CokHost host)
    {
        CommandTable table = host.Commands;
        table.Add(new CommandSpec("cok-cycle", "cok-cycle <who>",
            "shows a woman's fertility cycle, pregnancy, shared hours and wait after a birth, her health, and what keeps her from conceiving now",
            CommandClass.P, Cycle));

        table.Add(new CommandSpec("cok-couple", "cok-couple <woman> <man> [nowindow]",
            "says whether these two could conceive now, or the first reason why not; with nowindow her fertile days do not matter",
            CommandClass.R, Couple));

        table.Add(new CommandSpec("cok-conceive", "cok-conceive <woman> [<man>] [nowindow]",
            "a woman conceives now, by this man or by the first of yours who may; no bed is needed; with nowindow her fertile days do not matter",
            CommandClass.P, Conceive) { StepOf = static _ => CommandStep.Step4, Check = static call => Pair(call) });

        table.Add(new CommandSpec("cok-cancel", "cok-cancel <woman>", "ends a woman's pregnancy without a child, a count or a wait",
            CommandClass.P, Cancel) { StepOf = static _ => CommandStep.Step4, Check = static call => Pregnant(call) });

        table.Add(new CommandSpec("cok-lineage", "cok-lineage <who>", "shows a character's parents and ancestors on record",
            CommandClass.P, Lineage));

        table.Add(new CommandSpec("cok-set-parents", "cok-set-parents <child> <father> <mother>",
            "puts a character's parents on record; the child inherits nothing by it, and the mother's children are not counted anew",
            CommandClass.P, SetParents));

        table.Add(new CommandSpec("cok-pregnancy-at", "cok-pregnancy-at <woman> <fraction>",
            "moves a pregnancy so that this share of it has passed (1: she is due now), for a test",
            CommandClass.T, PregnancyAt));

        table.Add(new CommandSpec("cok-window", "cok-window <woman> <days>",
            "moves a woman's cycle so that her fertile days begin in so many days (0: now, below 0: so long ago), for a test",
            CommandClass.T, Window));

        table.Add(new CommandSpec("cok-cycle-set", "cok-cycle-set <woman> cooldown <days> | cok-cycle-set <woman> count <n>",
            "sets how many days from now a woman cannot conceive, or how many children she has had, for a test",
            CommandClass.T, CycleSet));

        table.Add(new CommandSpec("cok-session", "cok-session <woman> back <hours> | cok-session <woman> drawn <n>",
            "changes the hours a couple has shared: as if the clock had been set back, or so many hours drawn; for a test",
            CommandClass.T, SharedHours));

        table.Add(new CommandSpec("cok-line-again", "cok-line-again <woman>", "lets a woman say the line of her fertile days once more, for a test",
            CommandClass.T, LineAgain));

        table.Add(new CommandSpec("cok-part", "cok-part <who> <head|chest|stomach> <fraction>",
            "sets the health of one body part to a share of its maximum (0 to 1), for a test",
            CommandClass.T, Part));

        table.Add(new CommandSpec("cok-awake", "cok-awake <who>", "says whether a character is knocked out and for how long, whom it carries, who carries it, how thick a carrier's upper arm is against a size of 1, and where it is",
            CommandClass.R, Awake));

        host.Golden.Add("reasons", needsWorld: true, Reasons);
        host.Golden.Add("pregnancy", needsWorld: true, PregnancySet);
        host.Golden.Add("birth", needsWorld: true, Birth.Golden);
    }

    // ---- cok-couple and the set reasons ------------------------------------------------------------------------------------------------

    private static void Couple(CommandCall call)
    {
        call.Word(1);
        if (call.Count > 3 || call.WordOr(2) is not (null or "nowindow")) call.Fail("usage: " + call.Spec?.Usage);

        // Somebody who is not the player's can be named too: the test that refuses him for it is one of the sixteen.
        CommandTarget her = call.WhoOfAll(0), him = call.WhoOfAll(1);
        call.Line(CoupleLine(her.Name, him.Name, Ask(call, her, him, ignoreWindow: call.Count > 2)));
    }

    /// <summary>The answer line of design/conception.md 7.2, which <c>cok-conceive</c> writes for each man it refuses.</summary>
    internal static string CoupleLine(string woman, string man, Verdict verdict) =>
        $"couple: {Plain(woman)} and {Plain(man)}: {verdict.Block}, on {Whose(verdict)}, part {(verdict.Part < 0 ? None : Parts[verdict.Part])}";

    /// <summary>The sixteen tests for two characters. It changes nothing that is saved, and gives nobody a lasting id or a
    /// <see cref="MeitouChildrenOfKenshi.Cycle"/>.</summary>
    private static Verdict Ask(CommandCall call, CommandTarget her, CommandTarget him, bool ignoreWindow)
    {
        Eligibility rule = call.World.Eligibility;
        CharacterCold woman = InWorld(rule, her), man = InWorld(rule, him);
        Cycle cycle = CycleOf(call.World, her);

        // The command asks the family tree itself and not the answer the step has kept (design/conception.md 3.9).
        cycle.KinMan = 0;
        return rule.Couple(woman, man, cycle, call.World.Clock.Day, ignoreWindow);
    }

    /// <summary>One refusal as the number of the test that gave it, 0 for a couple that may, as the original's tests were recorded; the
    /// label is the whole key (design/tests.md 3.2), so <c>cok-golden reasons A B as t01</c>. The window counts, as it did there.</summary>
    private static IEnumerable<GoldenItem> Reasons(CommandCall call, IReadOnlyList<CommandTarget> who)
    {
        if (who.Count != 2) call.Fail("this set needs a woman and a man: " + call.Spec?.Usage);
        yield return new GoldenItem("", [TestNumber(Ask(call, who[0], who[1], ignoreWindow: false).Block).ToString(CultureInfo.InvariantCulture)]);
    }

    /// <summary>The number of the test in design/conception.md 3.4.2 that gives this reason; 8b, which the original does not have, is 8.</summary>
    internal static int TestNumber(Block block) => block switch
    {
        Block.None => 0,
        Block.MotherRace => 1,
        Block.FatherRace => 2,
        Block.Pair => 3,
        Block.NotHuman => 4,
        Block.FatherSex => 5,
        Block.MotherSex => 6,
        Block.Faction => 7,
        Block.MotherLook or Block.FatherLook => 8,
        Block.Pregnant => 9,
        Block.Cooldown => 10,
        Block.MaxChildren => 11,
        Block.Window => 12,
        Block.Related => 13,
        Block.FactionFull => 14,
        Block.Slave or Block.Chained or Block.Kidnapped or Block.Down => 15,
        Block.Hurt or Block.HealthUnreadable => 16,
        // Not one of the original's tests.
        Block.PastAge => 17,
        Block.OtherModChild => 18,
        _ => throw new ArgumentOutOfRangeException(nameof(block), block, null),
    };

    /// <summary>
    /// One value of a pregnancy's course at this moment. The label is the whole key, as for the set <c>reasons</c>, so
    /// <c>cok-golden pregnancy Mu as factor/5-6 more</c>.
    /// Choice: the word before the stroke says which value: <c>term</c> in days, <c>factor</c>, her slow factor, or <c>cap</c>, the speed
    /// cap the engine has for her as a factor, or none. design/tests.md 4.4 has the keys, and that the set is read at several moments, and
    /// not how one of them is asked for.
    /// </summary>
    private static IEnumerable<GoldenItem> PregnancySet(CommandCall call, IReadOnlyList<CommandTarget> who)
    {
        int end = call.Word(call.Count - 1) == "more" ? call.Count - 1 : call.Count;
        string kind = end > 2 && call.Word(end - 2) == "as" ? call.Word(end - 1).Split('/')[0] : "";
        if (who.Count != 1 || kind is not ("term" or "factor" or "cap"))
            call.Fail("this set needs a woman and a label, term, factor/<moment> or cap/<moment>: " + call.Spec?.Usage);

        Cycle cycle = CycleOf(call.World, who[0]);
        double? value = kind switch
        {
            "term" => cycle.Pregnancy is { } pregnancy ? pregnancy.DueDay - pregnancy.ConceptionDay : null,
            "factor" => cycle.SlowNow,
            _ => call.World.Conception.CapFactor(who[0].Id),
        };
        yield return new GoldenItem("", [value is { } number ? GoldenSets.Number(number) : GoldenSets.None]);
    }

    // ---- cok-cycle ---------------------------------------------------------------------------------------------------------------------

    /// <summary>
    /// The fields of design/tests.md 3.10 in their order, then what design/conception.md 7.1 names beside them. It only reads: a woman the
    /// mod keeps nothing for is shown as one without a cycle.
    /// Choice: a man or a child gets the same line, with nothing kept in it, where the original wrote that there is nothing to show; the
    /// line still has his health and what blocks him. A pregnant woman who has left the player has <c>outside=yes</c> behind it (3.13).
    /// Choice: every day in the line is counted from now (<c>days</c> until the window closes or opens, <c>cooldown</c>, <c>due</c>,
    /// which is below 0 when she is overdue), as the original's readout did; <c>cok-state dump</c> has the days as they are saved.
    /// </summary>
    private static void Cycle(CommandCall call)
    {
        Words(call, 1);
        CycleLine(call, Woman(call));
    }

    private static void CycleLine(CommandCall call, CommandTarget who)
    {
        CokWorld world = call.World;
        SettingsSnapshot settings = world.Settings;
        Eligibility rule = world.Eligibility;
        CharacterCold? her = rule.Find(who.Id);
        Cycle cycle = CycleOf(world, who);
        double now = world.Clock.Day, hour = world.Clock.Hour;

        // Choice: no window is shown before her offset is rolled; for the tests it is closed.
        FertileWindow? window = cycle.Offset is double offset ? ConceptionMath.Window(now, offset, settings.CycleDays, settings.WindowDays) : null;
        double? phase = window is { } at ? (at.Open ? settings.WindowDays : settings.CycleDays) - at.DaysLeft : null;
        double? cooldown = cycle.CooldownEnd is double end && now < end ? end - now : null;
        Pregnancy? pregnancy = cycle.Pregnancy;
        Session? session = cycle.Session;

        // As the panel counts them (design/interface.md 3.3.1): a pause does not count.
        double? hours = session is null ? null : (session.PausedAt ?? hour) - session.StartHour;

        MedicalState? medical = her?.Medical;
        float?[] vital = [Eligibility.Ratio(medical, 0), Eligibility.Ratio(medical, 1), Eligibility.Ratio(medical, 2)];
        float[] all = [.. Enumerable.Range(0, medical?.Parts.Count ?? 0).Select(i => Eligibility.Ratio(medical, i)).OfType<float>()];
        string health = None;
        if (her is not null) health = Of(Eligibility.Health(her, out int part)) + (part < 0 ? "" : ":" + Parts[part]);

        // Choice: the words of the three fields the line of design/tests.md 3.10 lacks: how many days the warning of a full faction has
        // stood, the hours already drawn, and the fault that keeps a due child from being born.
        bool noTemplate = pregnancy is not null && now >= pregnancy.DueDay && her is not null && !rule.HasChildTemplate(her);
        call.Line($"cycle '{Plain(her?.Name ?? who.Name)}' race={her?.Race?.StringId ?? None} offset={N(cycle.Offset)} phase={N(phase)} "
            + $"window={(window is { } seen ? seen.Open ? "open" : "closed" : None)} days={N(window?.DaysLeft)} cooldown={N(cooldown)} count={Whole(cycle.ChildCount)} "
            + $"pregnant={(pregnancy is null ? "no" : "yes")} due={N(pregnancy?.DueDay - now)} progress={N(pregnancy is null ? null : ConceptionMath.Progress(pregnancy, now))} "
            + $"father={Father(world, pregnancy)} hours={N(hours)} paused={N(hour - session?.PausedAt)} "
            + $"factor={N(cycle.SlowNow)} cap={(float.IsNaN(cycle.CapSet) ? None : N(cycle.CapSet))} waiting={(cycle.Waiting == Waiting.None ? "none" : cycle.Waiting)} "
            + $"refusal={Refusal(cycle.Refusal)} gate={N(vital.Contains(null) ? null : vital.Min())} lowest={N(all.Length > 0 ? all.Min() : null)} "
            + $"mean={N(all.Length > 0 ? all.Average() : null)} chest={N(vital[1])} stomach={N(vital[2])} "
            + $"status={(her is null ? None : Of(Eligibility.Status(her)))} health={health} "
            + $"no-room={N(now - cycle.NoRoomSince)} drawn={(session is null ? None : Whole(session.Rolled))} fault={(noTemplate ? "no-child-template" : "none")}{(cycle.Outside ? " outside=yes" : "")}");
    }

    /// <summary>His name as it is now, else the one frozen at the conception.</summary>
    private static string Father(CokWorld world, Pregnancy? pregnancy)
    {
        if (pregnancy is null) return None;

        string name = pregnancy.Father is { } id && world.People.Find(id) is { } person ? world.People.NameOf(person) : pregnancy.FatherValues.Name;
        return string.IsNullOrEmpty(name) ? None : $"'{Plain(name)}'";
    }

    /// <summary>Choice: <c>&lt;Block&gt;:&lt;woman|man&gt;[:&lt;part&gt;]</c>, after the form the design gives for <c>health</c>.</summary>
    private static string Refusal(Verdict verdict) => verdict.Block == Block.None
        ? "none"
        : $"{verdict.Block}:{Whose(verdict)}{(verdict.Part < 0 ? "" : ":" + Parts[verdict.Part])}";

    // ---- cok-conceive and cok-cancel ---------------------------------------------------------------------------------------------------

    /// <summary>The words of <c>cok-conceive</c>. Read when it is given, and again when it is carried out.</summary>
    private static (CommandTarget Her, CommandTarget? Him, bool IgnoreWindow) Pair(CommandCall call)
    {
        bool ignore = call.Count > 1 && call.Word(call.Count - 1) == "nowindow";
        int people = call.Count - (ignore ? 1 : 0);
        if (people is < 1 or > 2) call.Fail("usage: " + call.Spec?.Usage);
        return (call.Who(0), people > 1 ? call.Who(1) : null, ignore);
    }

    /// <summary>
    /// The conception by name. Neither a bed nor the switches for families and pregnancies are asked about, as in the original. Every man
    /// who may not gets the line of <c>cok-couple</c>, and whoever is refused is changed in nothing (design/conception.md 3.11, 22 and 23).
    /// Choice: a couple that is refused is an answer and no error; no man at all to try is an error, with the original's words.
    /// </summary>
    private static void Conceive(CommandCall call)
    {
        (CommandTarget her, CommandTarget? him, bool ignoreWindow) = Pair(call);

        // Every command given takes a number, also one that comes to nothing.
        int number = call.Host.Dice.NextCommandNumber();
        IReadOnlyList<CommandTarget> men = him is { } named ? [named] : Men(call, her);
        if (men.Count == 0) call.Fail("no man found among the player's characters");

        foreach (CommandTarget man in men)
        {
            Verdict verdict = Ask(call, her, man, ignoreWindow);
            if (verdict.Block == Block.None)
            {
                call.World.Conception.ConceiveByCommand(her.Id, man.Id, number);
                return;
            }

            call.Line(CoupleLine(her.Name, man.Name, verdict));
        }
    }

    /// <summary>The player's men in the order of the engine's table.
    /// Choice: the original's own measure, human and not female, so a boy is tried too and refused for his race; not the woman's own
    /// place in the table, when a man was given as the woman.</summary>
    private static List<CommandTarget> Men(CommandCall call, CommandTarget her)
    {
        IGrowthWorld engine = call.World.Growth.Engine ?? throw new CommandError(CommandTable.NotReadyError);
        var ids = new List<CharacterId>();
        engine.PlayerCharacters(ids);
        return [.. ids.Where(id => id != her.Id && engine.Body(id) is { Humanoid: true, Female: false }).Select(id => call.Engine!.Find(id)).OfType<CommandTarget>()];
    }

    /// <summary>The woman and what is kept of her, for a command that needs her pregnant.</summary>
    private static (CommandTarget Who, Cycle Cycle, Pregnancy Pregnancy) Pregnant(CommandCall call, int words = 1)
    {
        Words(call, words);
        CommandTarget who = Woman(call);
        if (who.Lasting is long lasting && call.World.Women.GetValueOrDefault(lasting) is { Pregnancy: { } pregnancy } cycle) return (who, cycle, pregnancy);

        throw new CommandError($"{Plain(who.Name)} is not pregnant");
    }

    private static void Cancel(CommandCall call) => call.World.Conception.EndPregnancy(Pregnant(call).Cycle, PregnancyEnd.Cancelled);

    // ---- what is kept of a woman, set for a test ----------------------------------------------------------------------------------------

    /// <summary>The woman and her <see cref="Cycle"/>; the error where the mod keeps none.</summary>
    private static (CommandTarget Who, Cycle Cycle) Kept(CommandCall call, int words)
    {
        Words(call, words);
        CommandTarget who = call.Who(0);
        return who.Lasting is long lasting && call.World.Women.TryGetValue(lasting, out Cycle? cycle)
            ? (who, cycle)
            : throw new CommandError($"nothing is kept of {Plain(who.Name)} as a woman");
    }

    /// <summary>The saved bytes have changed; the answer is her line of <c>cok-cycle</c> as it is now.</summary>
    private static void Changed(CommandCall call, CommandTarget who)
    {
        call.World.Touch();
        CycleLine(call, who);
    }

    private static void PregnancyAt(CommandCall call)
    {
        (CommandTarget who, _, Pregnancy pregnancy) = Pregnant(call, words: 2);

        // Choice: above 1 she is overdue by that much of the term.
        double fraction = call.Number(1), term = pregnancy.DueDay - pregnancy.ConceptionDay;
        if (fraction < 0) call.Fail($"'{call.Word(1)}' is below 0");

        // From the due day back, so that at 1 she is due at this very moment and not a rounding error later.
        pregnancy.DueDay = call.World.Clock.Day + (1 - fraction) * term;
        pregnancy.ConceptionDay = pregnancy.DueDay - term;

        // Choice: her shape is that of the new day in the next step, and not only when the hour turns; design/conception.md 7.1 has the two days alone.
        call.World.Looks.HourAgain();
        Changed(call, who);
    }

    /// <summary>Choice: the marks of what was told and said in a cycle stay, so a window opened by this is told only when its cycle's
    /// number is another than the last one told; the design names the offset alone.</summary>
    private static void Window(CommandCall call)
    {
        (CommandTarget who, Cycle cycle) = Kept(call, 2);
        cycle.Offset = OffsetFor(call.World.Clock.Day, call.Number(1), call.World.Settings.CycleDays);
        Changed(call, who);
    }

    /// <summary>The offset, 0 or more and below the cycle, by which the window opens in so many days. A ten-thousandth of a second is
    /// added, so that a window that opens now is open now, whatever the sum is rounded to.</summary>
    internal static double OffsetFor(double now, double days, double cycle)
    {
        double wanted = 1e-9 - days - now, offset = wanted - Math.Floor(wanted / cycle) * cycle;
        return offset >= 0 && offset < cycle ? offset : 0;
    }

    private static void CycleSet(CommandCall call)
    {
        (CommandTarget who, Cycle cycle) = Kept(call, 3);
        switch (call.Word(1))
        {
            case "cooldown":
                // Choice: counted from now, as cok-cycle shows it; 0 or less is a cooldown that is over.
                cycle.CooldownEnd = call.World.Clock.Day + call.Number(2);
                break;
            case "count":
                cycle.ChildCount = Counted(call, 2);
                break;
            default:
                call.Fail("usage: " + call.Spec?.Usage);
                break;
        }

        Changed(call, who);
    }

    private static void SharedHours(CommandCall call)
    {
        (CommandTarget who, Cycle cycle) = Kept(call, 3);
        if (cycle.Session is not { } session) throw new CommandError($"{Plain(who.Name)} shares no hours with anybody now");

        switch (call.Word(1))
        {
            case "back":
                // What the rule sees after the clock was set back: everything it remembers lies so much later than the clock.
                double hours = call.Number(2);
                session.StartHour += hours;
                session.LastHour += hours;
                session.PausedAt += hours;
                break;
            case "drawn":
                session.Rolled = Counted(call, 2);
                session.StartHour = call.World.Clock.Hour - session.Rolled;
                break;
            default:
                call.Fail("usage: " + call.Spec?.Usage);
                break;
        }

        Changed(call, who);
    }

    private static void LineAgain(CommandCall call)
    {
        (CommandTarget who, Cycle cycle) = Kept(call, 1);
        cycle.AnnouncedCycle = null;
        Changed(call, who);
    }

    // ---- cok-lineage and cok-set-parents -----------------------------------------------------------------------------------------------

    /// <summary>
    /// Who somebody's parents and ancestors are, for four generations, which is how far the originals keep them; the setting for how
    /// close is too close is <c>cok-related</c>'s.
    /// Choice: the line. The design refers to the original's, <c>&lt;name&gt; | id= | father= | mother= | ancestors: &lt;depth:name&gt;, ...</c>; this has
    /// its parts and its words in the form of the mod's other lines. Somebody known only by a key of an old save stands with the key.
    /// </summary>
    private static void Lineage(CommandCall call)
    {
        Words(call, 1);
        CommandTarget who = call.Who(0);
        PeopleRegistry people = call.World.People;
        PersonId? id = who.Lasting is long lasting ? PersonId.Of(lasting) : null;
        Person? person = id is { } known ? people.Find(known) : null;
        string line = $"lineage '{Plain(who.Name)}' id={(id is { } self ? self.Text : None)} father={Parent(people, person?.Father, person?.FatherText)} "
            + $"mother={Parent(people, person?.Mother, person?.MotherText)} ancestors=";

        // The character itself is one of its own set, at 0; alone in it, it is a founder.
        var above = id is { } start ? people.Ancestors(start, Kinship.MaxGenerations) : [];
        call.Line(line + (above.Count <= 1
            ? "none recorded (counts as a founder)"
            : string.Join(", ", above.Select(entry => (Depth: entry.Value, Name: NameOf(people, entry.Key))).OrderBy(static entry => entry.Depth)
                .ThenBy(static entry => entry.Name, StringComparer.Ordinal).Select(static entry => $"{entry.Depth}:{entry.Name}"))));
    }

    /// <summary>A parent by name; the name an old save had of one who was never found; else nobody.</summary>
    private static string Parent(PeopleRegistry people, PersonId? id, string? text) =>
        id is { } parent ? $"'{NameOf(people, parent)}'" : text is { Length: > 0 } ? $"'{Plain(text)}'" : None;

    private static string NameOf(PeopleRegistry people, PersonId id)
    {
        string name = people.Find(id) is { } person ? people.NameOf(person) : id.Lasting is long lasting ? people.NameOf(lasting) : "";
        return name.Length > 0 ? Plain(name) : id.Text;
    }

    /// <summary>
    /// The record alone: the mother's children are not counted, no cooldown starts and the child inherits nothing (design/conception.md
    /// 5.3). Both parents are named, as in the original. The refusals are the registry's.
    /// Choice: it acts at once, because it changes only the mod's own records; design/tests.md 2.2 does not name it among the noted ones.
    /// </summary>
    private static void SetParents(CommandCall call)
    {
        Words(call, 3);
        if (call.World.Suspended is not null) call.Fail(CommandTable.PausedError);

        CommandTarget child = call.Who(0), father = call.Who(1), mother = call.Who(2);
        PeopleRegistry people = call.World.People;
        PersonId id = OnRecord(people, child);
        if (people.Link(id, OnRecord(people, father), OnRecord(people, mother), count: false).Refusal is { } refusal) call.Fail(refusal);

        call.Line($"lineage set on {Plain(child.Name)}: father {Plain(father.Name)}, mother {Plain(mother.Name)}, "
            + $"{Whole(people.Ancestors(id, Kinship.MaxGenerations).Count - 1)} ancestor entries");
    }

    /// <summary>The person of somebody in the world, made or refreshed; somebody who is away is taken as recorded.</summary>
    private static PersonId OnRecord(PeopleRegistry people, CommandTarget who) =>
        who.Id.IsNone ? PersonId.Of(who.Lasting ?? 0) : people.Touch(who.Id).Id;

    // ---- cok-part ----------------------------------------------------------------------------------------------------------------------

    private static void Part(CommandCall call)
    {
        if (call.Count > 3) call.Fail("usage: " + call.Spec?.Usage);

        int index = Array.IndexOf(Parts, call.Word(1));
        if (index < 0) call.Fail("usage: " + call.Spec?.Usage);

        // Choice: 0 to 1, the range the tests read; the engine's flesh can fall below 0, which this command does not set.
        double fraction = call.Number(2);
        if (fraction is < 0 or > 1) call.Fail($"'{call.Word(2)}' is not between 0 and 1");

        CommandTarget who = Woman(call);
        MedicalState? medical = InWorld(call.World.Eligibility, who).Medical;
        if (Eligibility.Ratio(medical, index) is null) call.Fail($"the {Parts[index]} of {who.Label} cannot be read");

        HealthPart part = medical!.Parts[index];
        part.Flesh = Flesh(part.MaxHp, (float)fraction);
        call.Line($"part {Plain(who.Name)} {Parts[index]} {N(part.Flesh)} of {N(part.MaxHp)}");
    }

    /// <summary>The least flesh that is not below this share of the maximum when it is divided again: the product alone can come out a hair
    /// too small, and a part set to 0.85 would then be refused as less.</summary>
    internal static float Flesh(float max, float fraction)
    {
        float flesh = max * fraction;
        while (flesh / max < fraction) flesh = MathF.BitIncrement(flesh);
        return flesh;
    }

    // ---- cok-awake ---------------------------------------------------------------------------------------------------------------------

    /// <summary>
    /// Choice: built with the birth, whose scenarios need it first; design/tests.md 3.2 gives it to childhood and names no unit.
    /// Choice: down is knocked out, crawling not among it; and behind the line of the design who holds whom, how thick its upper arm is under a carried child, and where it is, which no other
    /// command tells. And of anybody, by a name that one of all has: an infant that left with its parent is nobody's of the player's.
    /// </summary>
    private static void Awake(CommandCall call)
    {
        Words(call, 1);
        CommandTarget who = call.WhoOfAll(0);
        CharacterCold cold = InWorld(call.World.Eligibility, who);
        double seconds = cold.Medical is { Unconscious: true } medical ? medical.KoTimer : 0;
        string Held(CharacterId id) => call.World.Eligibility.Find(id) is { } other ? Plain(other.Name) : None;
        call.Line($"awake {Plain(who.Name)}: down={(cold.Medical is { Incapacitated: true } ? "yes" : "no")} knocked-out-ticks={Whole((int)Math.Ceiling(seconds * 30))} "
            + $"carries={Held(cold.Carrying)} carried-by={Held(cold.CarriedBy)} "
            + (cold.Carrying.IsNone || call.World.InfantEngine is not { } engine ? "" : string.Create(CultureInfo.InvariantCulture, $"upper-arm={engine.BuildOf(who.Id).UpperArm:0.000} "))
            + (call.World.Eligibility.PlaceOf(who.Id) is { } at ? string.Create(CultureInfo.InvariantCulture, $"at={at.X:0.##} {at.Y:0.##} {at.Z:0.##}") : "at=" + None));
    }

    // ---- shared ------------------------------------------------------------------------------------------------------------------------

    /// <summary>The error with the usage for a line with more or fewer words.</summary>
    private static void Words(CommandCall call, int count)
    {
        if (call.Count != count) call.Fail("usage: " + call.Spec?.Usage);
    }

    /// <summary>A number of children or hours.</summary>
    private static int Counted(CommandCall call, int index) =>
        call.Whole(index) is >= 0 and <= 1000 and var count ? (int)count : throw new CommandError($"'{call.Word(index)}' is not between 0 and 1000");

    private static CharacterCold InWorld(Eligibility rule, CommandTarget who) => rule.Find(who.Id) ?? throw new CommandError($"{who.Label} is not in the world");

    /// <summary>The first word as everywhere, one of the player's; and by her name also a woman the mod keeps something of who has left them, whose
    /// pregnancy goes on (design/conception.md 3.13), in the loaded world or out of it.
    /// Choice: her name alone of all strangers' is taken; design/tests.md 2.3 has names for the player's characters only.</summary>
    private static CommandTarget Woman(CommandCall call)
    {
        try
        {
            return call.Who(0);
        }
        catch (CommandError) when (WhoLeft(call) is not null)
        {
            return WhoLeft(call)!.Value;
        }
    }

    private static CommandTarget? WhoLeft(CommandCall call)
    {
        PeopleRegistry people = call.World.People;
        string name = call.Word(0);
        long[] found = [.. call.World.Women.Keys.Where(lasting => people.NameOf(lasting) == name && !people.WithPlayer(PersonId.Of(lasting)))];
        return found is [var one] ? call.Engine?.FindLasting(one) ?? new CommandTarget(CharacterId.None, one, name) : null;
    }

    /// <summary>What is kept of her; for one of whom nothing is kept, an empty object that is put nowhere.
    /// Choice: a character without a lasting id asks the family tree with an id nobody has, so that it is a founder there, as in
    /// <c>cok-related</c>: 0 would be the id of a man without one too, and the two would be one person.</summary>
    private static Cycle CycleOf(CokWorld world, CommandTarget who) =>
        who.Lasting is not long lasting ? new Cycle(-1) : world.Women.GetValueOrDefault(lasting) ?? new Cycle(lasting);

    private static string Whose(Verdict verdict) => verdict.OnFather ? "man" : "woman";

    private static string Of(Block block) => block == Block.None ? "none" : block.ToString();

    private static string N(double? value) => value is double number ? number.ToString("F4", CultureInfo.InvariantCulture) : None;

    private static string Whole(int value) => value.ToString(CultureInfo.InvariantCulture);

    private static string Plain(string name) => name.ReplaceLineEndings(" ");
}
