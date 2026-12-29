using System.Numerics;
using Meitou.Simulation;
using Meitou.Simulation.Combat;

namespace MeitouChildrenOfKenshi;

/// <summary>
/// <c>cok-danger</c>, what the rules of design/childhood.md 4.12 m hold for a character now, and <c>cok-attack</c>, an enemy who attacks.
/// Choice: two commands of their own; design/tests.md 5.9a reads the run by the game's <c>c observe</c> and names no way to an attack, and the
/// simulator has neither. A bandit that a scenario puts there stands and does nothing.
/// </summary>
internal static class DangerCommands
{
    internal static void Add(CommandTable table)
    {
        table.Add(new CommandSpec("cok-danger", "cok-danger <who>",
            "says whether a character is one who runs from enemies (it carries an infant, or is late in a pregnancy), how many enemies are about and how far away, what it does about them, and whom a father guards",
            CommandClass.R, static call =>
            {
                if (call.Count != 1) call.Fail("usage: " + call.Spec?.Usage);
                CommandTarget who = Here(call.WhoOfAll(0));
                call.Line($"danger {who.Name.ReplaceLineEndings(" ")}: {call.World.Danger.Tell(who.Id)}");
            }));

        table.Add(new CommandSpec("cok-attack", "cok-attack <who|record> <whom|record>",
            "begins a fight of the game's own: a character, or the nearest living one of a record outside your squads, attacks somebody; for a test",
            CommandClass.T, Attack));

        table.Add(new CommandSpec("cok-knock", "cok-knock <who> <seconds>", "knocks a character out for that long, by the game's own means; for a test", CommandClass.T, static call =>
            {
                if (call.Count != 2) call.Fail("usage: " + call.Spec?.Usage);
                CommandTarget who = Here(call.WhoOfAll(0));
                call.World.InfantEngine!.KnockOut(who.Id, (float)call.Number(1));
                call.Line($"knock {who.Name.ReplaceLineEndings(" ")}: out");
            })
        {
            StepOf = static _ => CommandStep.Step4,
        });

        table.Add(new CommandSpec("cok-haven", "cok-haven <child> [<town>]",
            "says whether a child is safe in a town on its way back to safety, why not, and the house it would go into; without a town, all of them", CommandClass.R, static call =>
            {
                if (call.Count < 1) call.Fail("usage: " + call.Spec?.Usage);
                CommandTarget who = Here(call.WhoOfAll(0));
                string child = who.Name.ReplaceLineEndings(" ");
                if (call.Count > 1) call.Line($"haven {child}: {call.World.Back.Towns.Tell(who.Id, call.Rest(1))}");
                else foreach (string line in call.World.Back.Towns.TellAll(who.Id)) call.Line($"haven {child}: {line}");
            }));

        table.Add(new CommandSpec("cok-standing", "cok-standing <child> rank|wanted <faction id> <n>",
            "sets your rank with a faction, or a price on a child's head with it (0: none); for a test", CommandClass.T, static call =>
            {
                if (call.Count != 4 || call.Word(1) is not ("rank" or "wanted")) call.Fail("usage: " + call.Spec?.Usage);
                CommandTarget who = Here(call.WhoOfAll(0));
                call.Line($"standing {who.Name.ReplaceLineEndings(" ")}: {call.World.Back.Towns.Stand(who.Id, call.Word(1), call.Word(2), (int)call.Number(3))}");
            })
        {
            StepOf = static _ => CommandStep.Step4,
        });

        table.Add(new CommandSpec("cok-hunters", "cok-hunters <whom>",
            "says how many outside your squads know of a character as an enemy and mean to attack on sight, and how near the nearest of those is", CommandClass.R, static call =>
            {
                if (call.Count != 1) call.Fail("usage: " + call.Spec?.Usage);
                CommandTarget whom = Here(call.WhoOfAll(0));
                call.Line($"hunters {whom.Name.ReplaceLineEndings(" ")}: {call.World.Enemies.Hunters(whom.Id)}");
            }));

        table.Add(new CommandSpec("cok-weigh", "cok-weigh <who|record> <whom>",
            "says how a character outside your squads, or the nearest living one of a record, weighs up somebody who runs from enemies: how much later it chooses him, and whether it would fight him at all",
            CommandClass.R, static call =>
            {
                if (call.Count != 2) call.Fail("usage: " + call.Spec?.Usage);
                CommandTarget whom = Here(call.WhoOfAll(1));
                CharacterId who = IsRecord(call, 0) ? Nearest(call, 0, whom.Id) : Here(call.WhoOfAll(0)).Id;
                call.Line($"weigh {call.Arguments[0]} {whom.Name.ReplaceLineEndings(" ")}: {call.World.Enemies.Weigh(who, whom.Id)}");
            }));
    }

    private static void Attack(CommandCall call)
    {
        if (call.Count != 2) call.Fail("usage: " + call.Spec?.Usage);
        // Whoever is named by a name first: the nearest of a record is the one nearest to the other.
        bool byRecord = IsRecord(call, 0);
        CharacterId named = byRecord ? Here(call.WhoOfAll(1)).Id : Here(call.WhoOfAll(0)).Id;
        CharacterId other = IsRecord(call, byRecord ? 0 : 1) ? Nearest(call, byRecord ? 0 : 1, named) : Here(call.WhoOfAll(1)).Id;
        (CharacterId who, CharacterId whom) = byRecord ? (other, named) : (named, other);

        // As a fight the attacker has chosen by itself: one that the player has picked would stand in the attacker's orders.
        call.Host.Enqueue(new AttackOrder([who], whom) { Tick = call.Host.Tick });
        call.Line($"attack {string.Join(' ', call.Arguments)}: ordered");
    }

    private static bool IsRecord(CommandCall call, int word) => call.World.ContentEngine?.IsCharacter(call.Word(word)) == true;

    private static CharacterId Nearest(CommandCall call, int word, CharacterId to)
    {
        IContentWorld content = call.World.ContentEngine!;
        Vector3 at = content.PlaceOf(to)!.Value;
        return content.Living(call.Word(word)).Where(one => !one.Player && one.Id != to).MinBy(one => Vector3.DistanceSquared(one.Position, at))?.Id
            ?? throw new CommandError($"no living character of record {call.Word(word)} outside your squads");
    }

    private static CommandTarget Here(CommandTarget who) => who.Id.IsNone ? throw new CommandError($"{who.Label} is not in the world") : who;
}
