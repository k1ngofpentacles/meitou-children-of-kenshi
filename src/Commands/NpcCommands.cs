using System.Globalization;
using Meitou.Data;
using Meitou.Data.Characters;

namespace MeitouChildrenOfKenshi;

/// <summary>
/// <c>cok-npc</c> (design/npc.md 6.1; design/tests.md 3.12) and the parts <c>npc-t0</c> and <c>npc-pace</c> of <c>cok-odds</c>. <c>list</c>, <c>worn</c> and <c>near</c> show and are never
/// locked; <c>meet</c>, <c>t</c> and <c>prune</c> are for tests. <c>meet</c> is noted and carried out in step 4, <c>t</c> and <c>prune</c>, which change only what is the
/// mod's own, act at once.
/// </summary>
internal static class NpcCommands
{
    private const string Usage = "cok-npc list|worn|near <distance>|meet <who>|t <who> <share>|prune";

    internal static void Add(CokHost host)
    {
        host.Commands.Add(new CommandSpec("cok-npc", Usage,
            "the children of the world your characters have met: a list of them, what those who are here wear, who near your characters may be met and why not, or, for a test, a meeting whatever the distance, a share of growth, and the look for those who are gone for good",
            CommandClass.R, Run)
        {
            ClassOf = static words => words.Count > 0 && words[0] is "meet" or "t" or "prune" ? CommandClass.T : CommandClass.R,
            StepOf = static words => words.Count > 0 && words[0] == "meet" ? CommandStep.Step4 : CommandStep.AtOnce,
            Check = static call => call.Word(1),
        });

        host.Odds.Add("npc-t0", "<race> [girl|boy]", Odds);

        // Choice: the number shown is the pace, 0.75 to 1.25, and not the draw it comes from; the design names the part alone.
        host.Odds.Add("npc-pace", "", static (_, dice) => entity => new OddsDraw(NpcChildren.PaceOf(dice.Draw(entity, DrawKind.NpcPace, 0))));
    }

    private static void Run(CommandCall call)
    {
        NpcChildren npcs = call.World.NpcChildren;
        switch (call.Word(0))
        {
            case "list" when call.Count == 1:
                foreach (string line in npcs.List()) call.Line(line);
                break;

            // Choice: a word of its own, not in the design's table: npc-mature-kit asks that nothing worn is lost, and no command showed what is worn.
            case "worn" when call.Count == 1:
                foreach (string line in npcs.Worn()) call.Line(line);
                break;

            case "near" when call.Count == 2:
                double distance = call.Number(1);
                if (distance <= 0) call.Fail($"'{call.Word(1)}' is not a distance above 0");

                // Choice: with nobody there one line says so, so that the answer is never empty.
                string[] near = [.. npcs.Near(distance)];
                if (near.Length == 0) call.Line("npc-test: nobody");
                foreach (string line in near) call.Line(line);
                break;

            case "meet":
                // Choice: a name nobody of the player's has is looked for among all living characters, as cok-recruit does: a scenario
                // cannot know the id of a character it has spawned.
                CommandTarget who = call.WhoOfAll(1);
                if (npcs.CommandMeet(who.Id) is { } reason) call.Fail($"{who.Label}: {reason}");
                break;

            case "t" when call.Count == 3:
                CommandTarget child = call.WhoOfAll(1);
                double share = call.Number(2);
                if (!(share >= 0 && share <= 1)) call.Fail($"'{call.Word(2)}' is not a share of growth, 0 to 1");
                if (npcs.SetShare(child.Lasting, share) is { } why) call.Fail($"{child.Label}: {why}");

                // Choice: one line with the share it stands at now; design/tests.md 3.12 gives "the event lines", and none is written before the step.
                call.Line(string.Create(CultureInfo.InvariantCulture, $"npc t {child.Label} t={share:F3}"));
                break;

            // Choice: it says so too when it took nobody out; the daily look writes its line only when it did.
            case "prune" when call.Count == 1:
                call.Line($"npc pruned {npcs.Prune()}");
                break;

            default:
                call.Fail("usage: " + Usage);
                break;
        }
    }

    /// <summary>
    /// The share of growth the meeting finds for a child of this race that the game has just rolled: the look by the engine's own generator, the
    /// estimate by growth's. The outcome is the sex.
    /// Choice: a sex behind the race, because the table of design/npc.md 4.3 has a row for each. Choice: the draw is the seed of the engine's
    /// generator, of the kind that is a seed for it elsewhere (<see cref="DrawKind.NewbornLook"/>); the meeting itself draws nothing for its estimate.
    /// </summary>
    private static Func<long, OddsDraw> Odds(CommandCall call, Dice dice)
    {
        CokWorld world = call.World;
        string race = call.Word(OddsParts.FirstWord);
        bool? girl = call.WordOr(OddsParts.FirstWord + 1) switch { null => null, "girl" => true, "boy" => false, _ => throw new CommandError("usage: cok-odds npc-t0 <n> <race> [girl|boy]") };
        if ((world.Races.ByKey(race) ?? world.Races.ByChildRace(race)) is not { } entry) throw new CommandError($"no race '{race}' (cok-races)");
        if (world.Host.Data is not { } data || data.Find(entry.ChildRaceId) is not { } record) throw new CommandError($"the game's data has no race {entry.ChildRaceId}");

        return entity =>
        {
            Loadout rolled = CharacterGenerator.Generate(data, world.Host.InstallRoot, record, Dice.EngineSeed(dice.Bits(entity, DrawKind.NewbornLook, 0)), girl);
            double t0 = Growth.Estimate(entry.Growth, rolled.Appearance.Record.Floats, rolled.Female)
                ?? throw new CommandError($"no slider of '{race}' could be read");
            return new OddsDraw(t0, rolled.Female ? "girl" : "boy");
        };
    }
}
