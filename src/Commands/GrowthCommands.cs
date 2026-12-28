using System.Globalization;
using Meitou.Data.Gameplay.Bodies;
using Meitou.Simulation;
using Meitou.Simulation.Bodies;

namespace MeitouChildrenOfKenshi;

/// <summary>
/// Growth's commands (design/growth.md 8; design/tests.md 3.4). <c>cok-growth</c> shows; <c>cok-tag</c>, <c>cok-untag</c>,
/// <c>cok-swap</c> and <c>cok-growth-days</c> stand for the originals' own console functions and are never locked; <c>cok-race</c>,
/// <c>cok-stat</c> and <c>cok-slave</c> are for tests. Those that change the world are noted and carried out in step 4.
/// </summary>
internal static class GrowthCommands
{
    private static readonly Func<IReadOnlyList<string>, CommandStep> InStep4 = static _ => CommandStep.Step4;

    internal static void Add(CommandTable table)
    {
        table.Add(new CommandSpec("cok-growth", "cok-growth <who>",
            "shows a child's growth: phase, race, progress, days, the stat multipliers, its body parts and each slider; for anyone else, why growth passes them over",
            CommandClass.R, Show));

        table.Add(new CommandSpec("cok-tag", "cok-tag <who> [<t0>]",
            "starts a child's growth now: by an estimate of its body, or at the share given (0 to 1); on a child in Early Childhood it ends that first",
            CommandClass.P, call => Carry(call, (growth, id) => growth.CommandTag(id, call.Count > 1 ? Share(call) : null)))
        {
            StepOf = InStep4,
            Check = static call =>
            {
                call.Word(0);
                if (call.Count > 1) Share(call);
            },
        });

        table.Add(new CommandSpec("cok-untag", "cok-untag <who>",
            "stops a child's growth: its stats and body parts go back, and it stays a child until cok-tag",
            CommandClass.P, call => Carry(call, static (growth, id) => growth.CommandUntag(id)))
        {
            StepOf = InStep4,
            Check = static call => call.Word(0),
        });

        table.Add(new CommandSpec("cok-swap", "cok-swap <who>",
            "makes a child an adult now: it finishes its growth and changes its race",
            CommandClass.P, call => Carry(call, static (growth, id) => growth.CommandSwap(id)))
        {
            StepOf = InStep4,
            Check = static call => call.Word(0),
        });

        table.Add(new CommandSpec("cok-growth-days", "cok-growth-days <who> <days|off>",
            "gives one child its own length of growth in days, for a test; off ends it. Its share of growth stays",
            CommandClass.P, Days));

        table.Add(new CommandSpec("cok-race", "cok-race <who> <race id>",
            "changes a character's race by the game's own command, one tick later",
            CommandClass.T, call => Carry(call, (growth, id) => growth.CommandRace(call, id, call.Word(1)), anyone: true))
        {
            StepOf = InStep4,
            Check = static call => call.Word(1),
        });

        table.Add(new CommandSpec("cok-stat", "cok-stat <who> <stat> [<value>]",
            "reads or writes one stat by the originals' name for it: " + string.Join(", ", StatNames.All),
            CommandClass.T, Stat));

        table.Add(new CommandSpec("cok-slave", "cok-slave <who> [<0..3> [owner <who>]]",
            "shows a character's slave state (0 free, 1 slave, 2 escaped, 3 former slave), sets it, or sets it with an owner",
            CommandClass.T, Slave));
    }

    private static double Share(CommandCall call)
    {
        double share = call.Number(1);
        return share is >= 0 and <= 1 ? share : throw new CommandError($"'{call.Word(1)}' is not between 0 and 1");
    }

    private static IGrowthWorld EngineOf(CommandCall call) => call.World.Growth.Engine ?? throw new CommandError(CommandTable.NotReadyError);

    /// <summary>A noted command's turn: the character has to be in the world; the rule's reason becomes the error line.</summary>
    /// <param name="anyone">Also somebody of the world, by a name only one living character has.</param>
    private static void Carry(CommandCall call, Func<Growth, CharacterId, string?> act, bool anyone = false)
    {
        CommandTarget who = anyone ? call.WhoOfAll(0) : call.Who(0);
        if (who.Id.IsNone) call.Fail($"{who.Label} is not in the world");
        call.RefuseInfant(who);
        if (act(call.World.Growth, who.Id) is { } reason) call.Fail(reason);
    }

    private static string N(double value) => value.ToString("F4", CultureInfo.InvariantCulture);

    private static string N(double? value) => value is double number ? N(number) : "-";

    private static string Row(GrowthRow row) => row switch
    {
        GrowthRow.R1 => "R1 gone, dead or no humanoid",
        GrowthRow.R2 => "R2 not the player's",
        GrowthRow.R2b => "R2b a newborn that Bloodlines has not offered yet",
        GrowthRow.R2c => "R2c " + Growth.JoinedError,
        GrowthRow.R3 => "R3 its faction is in creation",
        GrowthRow.R4b => "R4b grown: it has genes",
        GrowthRow.R5 => "R5 its race has no entry",
        GrowthRow.R6 => "R6 the override full",
        GrowthRow.R7 => "R7 no slider could be read",
        GrowthRow.R8 => "R8 it would be found grown",
        GrowthRow.R9 => "R9 it would be tagged",
        _ => row.ToString(),
    };

    /// <summary><c>cok-growth</c>. It only reads: no lasting id is given, and nothing is considered.</summary>
    private static void Show(CommandCall call)
    {
        CommandTarget who = call.Who(0);
        CokWorld world = call.World;
        Growth growth = world.Growth;
        GrowthBody? body = who.Id.IsNone ? null : EngineOf(call).Body(who.Id);
        Child? child = who.Lasting is long lasting ? world.Children.GetValueOrDefault(lasting) : null;
        string name = body?.Name ?? who.Name;

        if (child is null)
        {
            // Choice: the form "<slider> look=<value or ->" of the slider lines; design/tests.md 3.4 says "one line per slider with
            // the value of its look record or -".
            call.Line($"growth '{name}' none: {(body is null ? "not in the world" : Row(growth.WouldEndAt(who.Id)))}");
            if (body is { } seen && world.Races.ByChildRace(seen.RaceId) is { } raceOfBody)
            {
                foreach (GrowthSlider slider in raceOfBody.Growth.Sliders)
                {
                    if (!GrowthMath.Applies(slider, seen.Female)) continue;

                    call.Line($"{slider.Name} look={(seen.Look is { } look && look.TryGetValue(slider.Name, out float value) ? N(value) : "-")}");
                }
            }

            return;
        }

        (double Left, double Total)? left = growth.DaysLeft(child);
        string roll = child.RollKind is DrawKind kind
            ? $"{kind},#{unchecked((ulong)child.RollEntity)},{child.RollIndex}"
            : $"none,-,{child.RollIndex}";

        // The fields of design/tests.md 3.4 in their order; then what design/growth.md 8 adds (the template id for lists.txt, the
        // ticks row R2c still holds it back) and, a choice, the mark that keeps a child and its flags, which scenarios assert on.
        // Choice: whether its head is shaven too, for shaved-child; no command of design/tests.md 3 shows it.
        call.Line($"growth '{name}' phase={child.Phase} race={child.RaceKey} t={N(growth.Progress(child))} days-left={N(left?.Left)} days={N(child.DaysInForce)} "
            + $"last={N(child.LastGrowthDay)} next={(growth.NextDue(child) is double due && double.IsFinite(due) ? N(due) : "-")} "
            + $"strength={N(child.Stats.GetValueOrDefault("strength", 1f))} dexterity={N(child.Stats.GetValueOrDefault("dexterity", 1f))} "
            + $"limb={N(child.Stats.GetValueOrDefault(StatRamp.Limbs, 1f))} roll={roll} template={child.TemplateId} "
            + $"held-back={(who.Id.IsNone ? 0 : growth.JoinTicksLeft(who.Id))} grown-by={child.GrownBy} flags={child.Flags} "
            + $"own-days={N(child.GrowthDaysOverride)} born={N(child.GrowthBornDay)} "
            + $"shaven={(body is null ? "-" : EngineOf(call).Shaven(who.Id) ? "yes" : "no")} swap={(growth.SwapUnderWay(child.Lasting) ? "under-way" : "no")}");

        if (body?.Parts is { } parts)
        {
            foreach (HealthPart part in parts)
            {
                string partName = Growth.PartName(part);
                string state = part.Limb == LimbState.Stump ? " stump" : body.Value.Robotic(part) ? " robotic" : "";
                call.Line($"part {partName} base={N(part.BaseHp)} max={N(part.StoredMaxHp)} flesh={N(part.Flesh)}{state}");
            }
        }

        if (world.Races.ByChildRace(child.RaceKey) is not { } entry) return;

        foreach (GrowthSlider slider in entry.Growth.Sliders)
        {
            if (!GrowthMath.Applies(slider, child.Female)) continue;

            call.Line($"{slider.Name} start={Of(child.Start, slider.Name)} target={Of(child.Target, slider.Name)} goal={Of(child.Goal, slider.Name)} "
                + $"rule={Of(child.Rule, slider.Name)}");
        }

        static string Of(Dictionary<string, float> values, string key) => values.TryGetValue(key, out float value) ? N(value) : "-";
    }

    /// <summary><c>cok-growth-days</c>. Choice: its answer line; section 8 names only what it does.</summary>
    private static void Days(CommandCall call)
    {
        CommandTarget who = call.Who(0);
        string word = call.Word(1);
        double? days = word == "off" ? null : call.Number(1) is > 0 and var number ? number : throw new CommandError($"'{word}' is not a number of days above 0, or off");
        if (who.Lasting is not long lasting || !call.World.Children.TryGetValue(lasting, out Child? child))
            throw new CommandError($"{who.Label} is no child of the mod's");

        call.World.Growth.SetDaysOverride(child, days);

        // The carried days hang on the length of growth (V97). For every other child this does nothing.
        call.World.Infant.Reckon(child);
        call.Line($"growth-days {who.Name} = {(days is double set ? N(set) : "off")}");
    }

    private static void Stat(CommandCall call)
    {
        // Choice: also somebody of the world by a name only one living character has, as cok-npc meet takes it.
        CommandTarget who = call.WhoOfAll(0);
        string stat = call.Word(1);
        int index = StatNames.IndexOf(stat);
        if (index < 0) call.Fail($"no stat '{stat}' (stats: {string.Join(", ", StatNames.All)})");
        if (who.Id.IsNone || EngineOf(call).Body(who.Id) is not { Stats: { } stats }) throw new CommandError($"{who.Label} has no stats");

        StatsEnumerated engine = StatNames.Engine[index];
        if (call.Count > 2) stats[engine] = (float)call.Number(2);
        call.Line($"stat {who.Name} {stat} = {N(stats.Stored(engine))}");
    }

    private static void Slave(CommandCall call)
    {
        CommandTarget who = call.Who(0);
        if (who.Id.IsNone) call.Fail($"{who.Label} is not in the world");

        IGrowthWorld engine = EngineOf(call);
        if (call.Count > 1)
        {
            long state = call.Whole(1);
            if (state is < 0 or > 3) call.Fail($"'{call.Word(1)}' is not a slave state (0 to 3)");

            CharacterId owner = CharacterId.None;
            if (call.Count > 2)
            {
                if (call.Word(2) != "owner" || state == 0) call.Fail("usage: " + call.Spec?.Usage);

                CommandTarget master = call.Who(3);
                if (master.Id.IsNone || master.Id == who.Id) call.Fail($"{master.Label} cannot be the owner");

                owner = master.Id;
            }

            if (!engine.SetSlave(who.Id, (int)state, owner)) call.Fail($"{who.Label} is not in the world");
        }

        if (engine.Slave(who.Id) is not { } slave) throw new CommandError($"{who.Label} is not in the world");

        call.Line($"slave {who.Name} = {slave.State} owner={slave.Owner ?? "none"} since={(slave.Since is double since ? N(since) : "none")}");
    }
}
