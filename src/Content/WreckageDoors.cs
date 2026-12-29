using System.Reflection;
using HarmonyLib;
using Meitou.Data.Gameplay;
using Meitou.Data.World;
using Meitou.Simulation;
using Meitou.Simulation.Locks;
using Meitou.Simulation.Population;

namespace MeitouChildrenOfKenshi;

/// <summary>
/// The three houses of Old Wreckage are locked when their people are made, in the town before the search and in the story's (answer 71;
/// design/content.md 3.2, row W3). The records of the two squads whose houses they are ask for it (<c>initial door state</c> 2), but in Meitou the
/// first squad that has a house as its home sets its doors, and that is never theirs: it is their housemate, or the slaves of another house, for
/// whom the engine picks the nearest one with a bed, and both ask for closed. In Kenshi a house's own squad is the last to set them
/// (docs/upstream/home-door-state.md). So each house gets the state of its own squad's record right after the engine has set the town's houses up,
/// before the first of its squads is made: in play they are made a few a tick, and those of one tick already take homes. The engine sets a house's
/// doors once, and asks nobody after that; doors out of a save stay as they were saved.
/// </summary>
internal static class WreckageDoors
{
    /// <summary>The name <c>cok-hook-fail</c> knows it by (design/tests.md 3.8).</summary>
    internal const string HookName = "doors";

    // The houses of a town that is being made, each with the record of its own squad. The type that holds them is private to the engine. Of the run
    // of the game, not of a world: null where it or the method is missing.
    private static MethodInfo? _homes;

    /// <summary>Once, at the start of the game. Without the two members the doors are as the engine leaves them, and the log says so.</summary>
    internal static void Install(Harmony harmony, CokHost host)
    {
        try
        {
            MethodInfo setUp = AccessTools.Method(typeof(PopulationSystem), "SpawnPreamble") ?? throw new MissingMethodException("PopulationSystem.SpawnPreamble");
            MethodInfo homes = setUp.GetParameters().FirstOrDefault(static p => p.Name == "town")?.ParameterType.GetProperty("Homes")?.GetMethod
                ?? throw new MissingMethodException("BuiltTown.Homes");
            if (!typeof(IEnumerable<(TownBuilding, SquadTemplate)>).IsAssignableFrom(homes.ReturnType)) throw new MissingMethodException("BuiltTown.Homes as a list of houses");

            harmony.Patch(setUp, postfix: new HarmonyMethod(typeof(WreckageDoors), nameof(AfterSetUp)));
            _homes = homes;
        }
        catch (Exception e)
        {
            QuestLog.NoDoors(host, e.Message.ReplaceLineEndings(" "));
        }
    }

    /// <summary><c>cok-hook-fail doors</c>: missing until the game is closed.</summary>
    internal static void TreatAsMissing(CokHost host)
    {
        if (_homes is null) return;

        _homes = null;
        QuestLog.NoDoors(host, "treated as missing by a test");
    }

    /// <param name="world">The parameters are the engine's, by name: its world, and the town that is being made.</param>
    private static void AfterSetUp(World world, object town)
    {
        if (_homes is not { } homes || world.SystemOf<CokSystem>()?.Cok is not { ReadyTold: true, Suspended: null } cok) return;

        cok.Guard("the doors of Old Wreckage", () =>
        {
            foreach ((TownBuilding house, SquadTemplate own) in (IEnumerable<(TownBuilding, SquadTemplate)>)homes.Invoke(town, null)!)
                if (own.Id is StorySquads.Mouths or StorySquads.Mutilator) Set(cok, world.Fixtures, house.Key, own.InitialDoorState);
        });
    }

    private static void Set(CokWorld cok, FixtureRegistry fixtures, string house, int state)
    {
        fixtures.ApplyInitialDoorState(house, state);
        Fixture[] doors = [.. fixtures.OfBuilding(house).Where(static f => f.Kind == FixtureKind.Door)];
        QuestLog.DoorsLocked(cok, house, doors.Count(static door => door.Lock is { EffectivelyLocked: true }), doors.Length);
    }
}
