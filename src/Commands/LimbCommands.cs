using System.Globalization;
using Meitou.Simulation;

namespace MeitouChildrenOfKenshi;

/// <summary>
/// <c>cok-limb</c> (design/tests.md 3.4), a test command: it shows one body part, or changes it through the engine's own means.
/// The forms that change the world are noted and carried out in step 4; the form that only shows acts at once.
/// </summary>
internal static class LimbCommands
{
    internal static void Add(CommandTable table)
    {
        table.Add(new CommandSpec("cok-limb", "cok-limb <who> <part|blood|shares> [wound <damage>|stump|prosthetic <item id>]",
            "shows one body part of a character (by its name in cok-growth, or its number there), its blood, or the share of health of every part and of the blood; "
            + "or changes the part by the game's own means: "
            + "a cut of that much damage, a cut-off limb, a prosthetic on a stump",
            CommandClass.T, Run)
        {
            // Choice: without an action the command only shows and acts at once, also in a pause. design/tests.md 3.4 has no command
            // that shows one part or the blood, and growth-limbs compares each part's share of health and the blood's.
            StepOf = static words => words.Count > 2 ? CommandStep.Step4 : CommandStep.AtOnce,
            Check = static call => Words(call),
        });
    }

    private static (string Act, double Damage, string? Item) Words(CommandCall call)
    {
        call.Word(1);
        if (call.Count <= 2) return ("", 0, null);

        switch (call.Word(2))
        {
            case "wound":
                double damage = call.Number(3);
                if (!(damage > 0)) throw new CommandError($"'{call.Word(3)}' is not a damage above 0");

                // Choice: the engine takes the damage as a float, so one that a float holds only as 0 or as infinity is refused; the
                // design names no limit. Infinity would stay in the body's flesh and blood, and in the save.
                if ((float)damage is 0 or float.PositiveInfinity) throw new CommandError($"'{call.Word(3)}' is too small or too large a damage");
                return ("wound", damage, null);
            case "stump":
                return ("stump", 0, null);
            case "prosthetic":
                return ("prosthetic", 0, call.Word(3));
            default:
                throw new CommandError("usage: " + call.Spec?.Usage);
        }
    }

    private static void Run(CommandCall call)
    {
        // Also somebody who is nobody of the player's, by a name only it has: npc-step wounds a child of the world.
        CommandTarget who = call.WhoOfAll(0);
        (string act, double damage, string? item) = Words(call);
        if (who.Id.IsNone) call.Fail($"{who.Label} is not in the world");

        Growth growth = call.World.Growth;
        IGrowthWorld engine = growth.Engine ?? throw new CommandError(CommandTable.NotReadyError);
        if (act.Length > 0)
        {
            if (growth.CommandLimb(call, who.Id, call.Word(1), act, damage, item) is { } reason) call.Fail(reason);
            return;
        }

        if (engine.Body(who.Id) is not { } body) throw new CommandError($"{who.Label} is not in the world");

        if (call.Word(1) == "blood")
        {
            // Choice: the line of the blood; the race change keeps its share (answer 101) and nothing else shows it.
            if (engine.Blood(who.Id) is not { } blood) throw new CommandError($"{who.Label} has no blood");

            call.Line(string.Create(CultureInfo.InvariantCulture, $"blood {body.Name} = {blood.Blood:F4} of {blood.Capacity:F4}"));
            return;
        }

        if (body.Parts is not { } parts) throw new CommandError($"{who.Label} has no body parts");

        if (call.Word(1) == "shares")
        {
            // Choice: one line a part with its flesh as a share of its maximum, and one for the blood. growth-limbs holds the
            // shares before the race change against those after it (design/growth.md 8.3), and a scenario compares answers.
            for (int i = 0; i < parts.Count; i++)
            {
                double max = parts[i].StoredMaxHp;
                string line = Growth.LimbLine(body, i);
                call.Line(string.Create(CultureInfo.InvariantCulture, $"share {Growth.PartName(parts[i])} = {(max > 0 ? parts[i].Flesh / max : 0):F4} {line[(line.LastIndexOf('=') + 1)..]}"));
            }

            if (engine.Blood(who.Id) is { Capacity: > 0 } all) call.Line(string.Create(CultureInfo.InvariantCulture, $"share blood = {all.Blood / all.Capacity:F4}"));
            return;
        }

        int index = Growth.PartNamed(parts, call.Word(1));
        if (index < 0) call.Fail($"no body part '{call.Word(1)}' (parts: {string.Join(", ", parts.Select(Growth.PartName))})");
        call.Line(Growth.LimbLine(body, index));
    }
}
