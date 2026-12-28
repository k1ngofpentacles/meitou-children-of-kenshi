using System.Numerics;
using Meitou.Data.Gameplay.Ai;
using Meitou.Simulation;
using Meitou.Simulation.Carrying;
using Meitou.Simulation.Player;
using Meitou.Simulation.Production;

namespace MeitouChildrenOfKenshi;

/// <summary>
/// <c>cok-carry</c>: the player's hand for a test of the carried infant (design/childhood.md 4.12 e). It queues the game's own commands as the keys,
/// the menu and the job buttons do, so the mod's order taker sees them first; in a pause the next paused frame takes them, which on the
/// simulator is the one of the next command.
/// Choice: a command of the mod's own beside the game's <c>carry</c> and <c>putdown</c>, which design/tests.md 5.9a names: the simulator has
/// neither, and no command at all gives the two jobs.
/// And <c>cok-carrier</c>, what carrying costs somebody (4.12 f).
/// Choice: a command of the mod's own, with the ranged switch as a word of <c>cok-carry</c>, for the same reason.
/// </summary>
internal static class CarryCommands
{
    internal static void Add(CommandTable table)
    {
        table.Add(new CommandSpec("cok-carry",
            "cok-carry <who> <whom> [<who else>] [queued] | cok-carry down <who> [queued] | cok-carry stop <who> | cok-carry go <who> <x> <z> [queued] | cok-carry job <who> rescue|corpses | cok-carry ranged <who> on|off | cok-carry pace <who> walk|run|free",
            "gives the game's own order to pick somebody up (to the nearer of two), to put down who is carried, to stop or to go somewhere, a job of the job list, the ranged switch, or the pace of its moves, as the player's hand does; for a test",
            CommandClass.T, Carry));

        table.Add(new CommandSpec("cok-carrier", "cok-carrier <who>",
            "shows what carrying costs a character: its ranged switch, the words on its State line, its load and capacity, and its strength, dexterity, attack and block as a fight reads them; for a test",
            CommandClass.T, Carrier));
    }

    /// <summary>In the order of the engine's <c>SpeedMode</c>.</summary>
    private static readonly string[] Paces = ["walk", "run", "free"];

    private static void Carry(CommandCall call)
    {
        // The mark counts from the third word on, so that somebody can have that name.
        bool queued = call.Count > 2 && call.Word(call.Count - 1) == "queued";
        int words = call.Count - (queued ? 1 : 0);
        long tick = call.Host.Tick;
        SimCommand order;
        switch (call.Word(0), words)
        {
            case ("down", 2):
                order = new PutDownOrder([Here(call, 1)]) { Queued = queued, Tick = tick };
                break;
            case ("stop", 2) when !queued:
                order = new StopCommand([Here(call, 1)]) { Tick = tick };
                break;
            // Choice: the move is here too, for the player's order that stands against the flight (4.12 m 3): the simulator has no move order.
            case ("go", 4):
                CharacterId goes = Here(call, 1);
                order = new MoveOrder([goes], new Vector3(TestCommands.Single(call, 2), call.World.ContentEngine?.PlaceOf(goes)?.Y ?? 0, TestCommands.Single(call, 3))) { Queued = queued, Tick = tick };
                break;
            case ("job", 3) when !queued && call.Word(2) == "rescue":
                order = new RescueJobCommand([Here(call, 1)]) { Tick = tick };
                break;
            case ("job", 3) when !queued && call.Word(2) == "corpses":
                order = new AddOrderJob([Here(call, 1)], TaskType.DeadGuysGoInThePot, CharacterId.None) { Tick = tick };
                break;
            case ("ranged", 3) when !queued && call.Word(2) is "on" or "off":
                order = new OrdersCommand([Here(call, 1)], CharacterOrders.Ranged, call.Word(2) == "on") { Tick = tick };
                break;
            // Choice: the pace, for pictures of a carrier who walks: the engine's order steps from the pace the character has.
            case ("pace", 3) when !queued && Array.IndexOf(Paces, call.Word(2)) is >= 0 and int pace:
                CharacterId paced = Here(call, 1);
                order = new RunSpeedCommand([paced], pace - (call.World.Carry.PaceOf(paced) ?? pace)) { Tick = tick };
                break;
            case (not ("down" or "stop" or "go" or "job" or "ranged" or "pace"), 2 or 3):
                order = new PickUpOrder(words == 3 ? [Here(call, 0), Here(call, 2)] : [Here(call, 0)], Here(call, 1)) { Queued = queued, Tick = tick };
                break;
            default:
                throw new CommandError("usage: " + call.Spec?.Usage);
        }

        call.Host.Enqueue(order);
        call.Line($"carry {string.Join(' ', call.Arguments)}: ordered");
    }

    private static void Carrier(CommandCall call)
    {
        if (call.Count != 1) call.Fail("usage: " + call.Spec?.Usage);
        CommandTarget who = call.Who(0);
        call.Line(call.World.Carry.Describe(who.Id) ?? throw new CommandError($"{who.Label} is not in the world"));
    }

    private static CharacterId Here(CommandCall call, int index) =>
        call.Who(index) is var who && !who.Id.IsNone ? who.Id : throw new CommandError($"{who.Label} is not in the world");
}
