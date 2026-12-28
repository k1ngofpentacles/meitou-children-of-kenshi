using System.Numerics;
using HarmonyLib;
using Meitou.Data;
using Meitou.Data.Fcs;
using Meitou.Data.World;
using Meitou.Modding;
using Meitou.Simulation;
using Meitou.Simulation.Locks;
using Meitou.Simulation.Production;

namespace MeitouChildrenOfKenshi;

/// <summary>
/// The Couple Bed: the two in it lie side by side, whichever side they come from. The bed has two places, and the engine lays whoever comes into a bed at
/// the nearest one, also when somebody lies there already (<c>FixtureRegistry.LieSpot</c>), so two from the same side lay in each other. A bed that a mod
/// registers gives each sleeper a free place instead, which is kept until the sleeper gets up. The inner of the two is in the mattress, and the engine
/// leaves whoever gets up where he lay, so one of the two stood in the bed: he is put on the floor beside it (<see cref="BesideBed.Up"/>).
/// </summary>
internal static class CoupleBed
{
    /// <summary>The record of the bed, under the id it has in Children of Kenshi - Bloodlines.</summary>
    internal const string Record = "21-ChildrenOfKenshi_Bloodlines.mod";

    /// <summary>
    /// Choice: no rule for either place, so the first sleeper has the nearest one, as before, and the second the other. Only this bed: another mod's bed
    /// for two is that mod's to register. The engine plays the clip of two who sleep in step; that comes with it and has no switch, and the game's own
    /// clip hardly moves.
    /// </summary>
    internal static void Register(ModContext context, Action<string> log)
    {
        // The engine throws for a record it does not find, and that would stop the whole mod for one bed.
        if (context.Data.Find(Record) is not { Type: FcsRecordType.Building } bed)
        {
            log($"content: the data has no Couple Bed ({Record}): its places are left to the engine");
            return;
        }

        // A registered bed turns away whoever finds no free place, so one that another mod has made for more than it has places stays the engine's.
        int sleepers = bed.GetInt("max operators", 1), places = Places(context.Data, bed);
        if (sleepers > places)
        {
            log($"content: the Couple Bed is for {sleepers} and has {places} places: they are left to the engine");
            return;
        }

        context.SetFurnitureUse(new FurnitureUse(Record, []));
        log("content: a place of its own for each sleeper in the Couple Bed");
    }

    /// <summary>
    /// Once, at the start of the game. Without the method everybody gets up where he lay, and the log says so.
    /// Choice: a hook on <c>FixtureRegistry.LeaveBed</c>, through which everybody gets up from a bed, and not a look a tick later: an order gets the
    /// sleeper up there before its walk is planned, so the way begins beside the bed; and nobody is seen in the mattress for a tick. The engine has no
    /// call of its own for a mod when a user leaves its furniture.
    /// </summary>
    internal static void Install(Harmony harmony, Action<string> log)
    {
        try
        {
            harmony.Patch(AccessTools.Method(typeof(FixtureRegistry), nameof(FixtureRegistry.LeaveBed), [typeof(World), typeof(CharacterId)]) ?? throw new MissingMethodException("FixtureRegistry.LeaveBed"),
                prefix: new HarmonyMethod(typeof(CoupleBed), nameof(Before)), postfix: new HarmonyMethod(typeof(CoupleBed), nameof(After)));
        }
        catch (Exception e)
        {
            log($"content: who gets up from the inner place of the Couple Bed stands in it: {e.Message.ReplaceLineEndings(" ")}");
        }
    }

    /// <summary>The bed and where the sleeper lay: after the call neither is known any more. Of every other bed nothing.</summary>
    /// <param name="world">The parameters are the engine's, by name.</param>
    private static void Before(World world, CharacterId sleeper, out (Fixture Bed, Vector3 Lay)? __state)
    {
        CharacterTable table = world.Characters;
        __state = table.TryResolveNext(sleeper, out int slot) && table.Cold(slot) is { InSomething: HeldState.Bed, InWhat: { } name }
            && world.Fixtures.Find(name) is { RecordId: Record } bed ? (bed, table.Next[slot].Position) : null;
    }

    private static void After(World world, CharacterId sleeper, bool __result, (Fixture Bed, Vector3 Lay)? __state)
    {
        if (!__result || __state is not var (bed, lay) || world.SystemOf<CokSystem>()?.Cok is not { ReadyTold: true, Suspended: null } cok) return;

        cok.Guard("the getting up from a couple bed", () => cok.Infant.Joining.Beside.Up(world, sleeper, bed, lay));
    }

    /// <summary>The use nodes of the bed, counted as the engine does (<c>FixtureRegistry.UseNodeInstances</c>, which is not open to mods).</summary>
    private static int Places(GameDatabase data, GameRecord bed) => bed.Instances.Values.Count(instance => !instance.IsCleared
        && data.Find(instance.Target) is { } node && node.GetBool("is node") && node.GetInt("node type") == UseNodeMarkerLayout.UseNodeType);
}
