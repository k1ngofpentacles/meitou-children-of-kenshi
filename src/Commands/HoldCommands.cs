using System.Globalization;

namespace MeitouChildrenOfKenshi;

/// <summary>
/// The commands of Early Childhood (design/childhood.md 6.1; design/tests.md 3.8 and 3.11). <c>cok-hold</c>, <c>cok-release</c>,
/// <c>cok-hold-days</c> and <c>cok-height-limit</c> stand for the originals' own console functions and are never locked;
/// <c>cok-hold-age</c> is for tests; <c>cok-child</c> shows. The first two change the world and are carried out in step 4.
/// </summary>
internal static class HoldCommands
{
    internal static void Add(CommandTable table)
    {
        table.Add(new CommandSpec("cok-hold", "cok-hold <who>",
            // Choice: the words. Growth.Stop takes both ramps back, the body parts' health included (design/childhood.md 6.1).
            "stops a child's growth for the length of Early Childhood; its adult body is rolled anew, its looks are left alone, "
            + "and what growth has changed of its stats and health is taken back until the hold ends",
            CommandClass.P, static call => Carry(call, static (hold, id) => hold.CommandHold(id)))
        {
            StepOf = static _ => CommandStep.Step4,
            Check = static call => call.Word(0),
        });

        table.Add(new CommandSpec("cok-release", "cok-release <who>",
            "ends a child's Early Childhood now, where it stands; it grows from there",
            CommandClass.P, static call => Carry(call, static (hold, id) => hold.CommandRelease(id)))
        {
            StepOf = static _ => CommandStep.Step4,
            Check = static call => call.Word(0),
        });

        table.Add(new CommandSpec("cok-hold-days", "cok-hold-days <who> <days|off>",
            "gives one child its own length of Early Childhood in days, for a test; off ends it. Its share of it stays",
            CommandClass.P, Days));

        table.Add(new CommandSpec("cok-height-limit", "cok-height-limit <n|off>",
            "the Height at which a child of any race leaves Early Childhood before its time, until the game is closed; off gives each race its own limit back",
            CommandClass.P, HeightLimit)
        {
            NeedsWorld = static _ => false,
        });

        table.Add(new CommandSpec("cok-hold-age", "cok-hold-age <who> <days>",
            "makes a child in Early Childhood that many days older; its body and stats follow at the next game hour",
            CommandClass.T, Age));

        table.Add(new CommandSpec("cok-child", "cok-child <who> [<filter>]",
            "shows a child's phase, its shares of Early Childhood and of growth, and each slider: its value now, at birth, at the release, "
            + "what it inherited and what it grows to; with a filter only the sliders whose name holds that text; of an infant its age in years, who carries it and where it is",
            CommandClass.R, Show));
    }

    /// <summary>A noted command's turn: the character has to be in the world; the rule's reason becomes the error line.</summary>
    private static void Carry(CommandCall call, Func<Hold, Meitou.Simulation.CharacterId, string?> act)
    {
        CommandTarget who = call.Who(0);
        if (who.Id.IsNone) call.Fail($"{who.Label} is not in the world");
        if (act(call.World.Hold, who.Id) is { } reason) call.Fail(reason);
    }

    private static Child? ChildOf(CommandCall call, CommandTarget who) =>
        who.Lasting is long lasting ? call.World.Children.GetValueOrDefault(lasting) : null;

    /// <summary><c>cok-hold-days</c>. Choice: its answer line, after that of <c>cok-growth-days</c>; the design names none.</summary>
    private static void Days(CommandCall call)
    {
        CommandTarget who = call.Who(0);
        string word = call.Word(1);
        double? days = word == "off" ? null : call.Number(1) is > 0 and var number ? number : throw new CommandError($"'{word}' is not a number of days above 0, or off");
        if (call.World.Hold.CommandDays(ChildOf(call, who), days) is { } reason) call.Fail(reason);
        call.Line($"hold-days {who.Name} = {(days is double set ? N(set) : "off")}");
    }

    private static void Age(CommandCall call)
    {
        CommandTarget who = call.Who(0);
        double days = call.Number(1);
        if (call.World.Hold.CommandAge(ChildOf(call, who), days) is { } reason) call.Fail(reason);
        call.Line($"hold-age {who.Name} = {N(days)}");
    }

    private static void HeightLimit(CommandCall call)
    {
        double? limit = call.Word(0) == "off" ? null : call.Number(0);
        call.Host.HeightLimit = limit;
        call.Line($"height limit = {(limit is double set ? set.ToString("0.####", CultureInfo.InvariantCulture) : "off")}");
    }

    private static string N(double value) => value.ToString("F4", CultureInfo.InvariantCulture);

    private static string N(double? value) => value is double number ? N(number) : "-";

    /// <summary><c>cok-child</c>. It only reads.</summary>
    private static void Show(CommandCall call)
    {
        CommandTarget who = call.Who(0);
        CokWorld world = call.World;
        if (ChildOf(call, who) is not { } child) throw new CommandError($"{who.Label} is no child of the mod's");

        double? p = child.Phase switch
        {
            Phase.Held => world.Hold.Progress(child, world.Clock.Day),
            Phase.Infant => world.Infant.Progress(child, world.Clock.Day),
            _ => null,
        };
        call.Line($"child '{who.Name}' phase={child.Phase} p={N(p)} t={N(world.Growth.Progress(child))} f0={N(child.FollowStartProgress)} "
            + $"mult={N(child.HoldStatMult ?? 1.0)} flags={child.Flags}");
        if (child.Phase == Phase.Infant)
        {
            // In place of the sliders, which stand still. Where it is, is what the panel says of it.
            // Choice: "-" for the place of one that is not in the world; the design has the four words.
            InfantMark mark = InfantMark.Of(world, child);
            string carrier = mark.Carrier.IsNone ? "-" : call.Engine?.Find(mark.Carrier)?.Name ?? "-";
            call.Line($"infant '{who.Name}' p={N(p)} age={N(world.Infant.Age(child, world.Clock.Day))} carrier={carrier} place={(who.Id.IsNone ? "-" : mark.Place.ToString().ToLowerInvariant())}");
            return;
        }

        RaceEntry? race = world.Races.ByChildRace(child.RaceKey);
        PresetEntry[] preset = [.. (race?.Preset ?? []).Where(entry => PresetRule.Applies(entry, child.Female))];

        // Choice: the sliders of the newborn values and of growth in the order of the race file, then whatever else has a goal, a target
        // or a start of the follow. The rest of Rule is a copy of the look's numbers that no rule here moves; a filter does not show it.
        IEnumerable<string> names = preset.Select(static entry => entry.Name)
            .Concat((race?.Growth.Sliders ?? []).Where(slider => GrowthMath.Applies(slider, child.Female)).Select(static slider => slider.Name))
            .Concat(child.Goal.Keys.Concat(child.Target.Keys).Concat(child.FollowFrom.Keys).Order(StringComparer.Ordinal)).Distinct();
        string filter = call.Count > 1 ? call.Rest(1) : "";
        foreach (string name in names)
        {
            // As the originals' DumpFdata: the text anywhere in the name, ignoring case.
            if (!name.Contains(filter, StringComparison.OrdinalIgnoreCase)) continue;

            PresetEntry? entry = preset.FirstOrDefault(e => e.Name == name);
            double? goal = child.Goal.TryGetValue(name, out float aim) ? aim : null;
            call.Line($"{name} rule={Of(child.Rule, name)} from={N(entry?.From)} landing={N(entry is null ? null : PresetRule.Landing(entry, goal))} goal={N(goal)} "
                + $"target={Of(child.Target, name)} follow-from={Of(child.FollowFrom, name)}");
        }

        static string Of(Dictionary<string, float> values, string key) => values.TryGetValue(key, out float value) ? N(value) : "-";
    }
}
