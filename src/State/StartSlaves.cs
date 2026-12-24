using Meitou.Simulation;

namespace MeitouChildrenOfKenshi;

/// <summary>
/// The escaped slaves of a game start (Meitou 0.47.1). The engine notes the hour of the escape while the world still has its default time
/// (day 1, 13:00: <c>WorldSettings.StartHours</c>, <c>PopulationSystem.SetStartSlaves</c>), and only then sets the game's clock to the start's
/// 10:00. The escape so lies three hours in the future, and <c>FixtureRegistry.LayLow</c> frees such a slave at once: the Parent of the quest's
/// own start came as a free person instead of an escaped slave (data: <c>slave</c> 2). In a start town without an owner the hour is not noted
/// at all, and the slave counts as escaped long ago.
/// Choice: every start's escaped slaves are put right, not the Parent's alone: the fault and what the engine means to do are the same.
/// </summary>
internal static class StartSlaves
{
    /// <summary>The state of an escaped slave; it lasts 12 hours from the escape.</summary>
    private const byte Escaped = 2;

    /// <summary>Before anything of the new game's first tick looks at the hour. Returns how many were put right.</summary>
    internal static int Stamp(World world)
    {
        int count = 0;
        CharacterTable table = world.Characters;
        for (int slot = 0; slot < table.HighWater; slot++)
        {
            if (!table.Next[slot].Alive || table.Cold(slot) is not { IsPlayer: true, SlaveState: Escaped } cold) continue;
            if (cold.SlaveSince > 0 && cold.SlaveSince <= world.GameHours) continue;

            cold.SlaveSince = world.GameHours;
            count++;
        }

        return count;
    }
}
