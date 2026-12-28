using System.Globalization;
using Meitou.Simulation;

namespace MeitouChildrenOfKenshi;

/// <summary>
/// Unit 6 of design/npc.md (4.8): the setting "Children you have met grow up". Switched off, the children of the world stay as they are from that day
/// on; switched on again, the strangers go on from where they stopped, so that they do not all come of age at once. A former child stops changing too, but its
/// birth day stays, as in the originals: it is as old as the days that have passed.
/// </summary>
public sealed partial class NpcChildren
{
    /// <summary>A day of a stranger's, moved past the pause, so that it stands behind the day the setting was switched on as it stood behind the day of the pause.</summary>
    private static double AfterPause(double day, double paused, double now) => day + (now - paused);

    /// <summary>The same for the day it went away. One that left during the pause left on its first day, for its growth.</summary>
    private static double AwayAfterPause(double since, double paused, double now) => AfterPause(Math.Min(since, paused), paused, now);

    /// <summary>The first thing in step 6: the setting against the day of the pause, which is saved. Asked in every step and not when the setting is changed, so that a change made
    /// between two sessions, or before another save is loaded, is noticed too.</summary>
    private void TakeSetting()
    {
        if (world.Settings.NpcChildren == world.PausedDay is null) return;

        if (world.PausedDay is double paused) Resume(paused);
        else Pause();
    }

    /// <summary>What waits for its turn waits no more; what was begun is finished by the turn, which begins nothing while the setting is off. A growing child comes to its step again
    /// after the pause; one that was found grown and waited for its race change is taken up when it is next loaded (4.5, line 5), as one whose race change failed.</summary>
    private void Pause()
    {
        while (_due.TryDequeue(out (CharacterId Id, long Lasting) entry))
        {
            if (world.Children.GetValueOrDefault(entry.Lasting)?.Npc is { } part) part.WaitUntil = double.NaN;
        }

        world.PausedDay = world.Clock.Day;
        world.Touch();
        world.Log("npc paused");
    }

    private void Resume(double paused)
    {
        double now = world.Clock.Day;
        foreach (Child child in world.Children.Values)
        {
            if (child.Npc is not { Former: false } part) continue;

            if (child.GrowthBornDay is double born) child.GrowthBornDay = AfterPause(born, paused, now);
            if (part.AwaySince is double since) part.AwaySince = AwayAfterPause(since, paused, now);
        }

        world.PausedDay = null;
        world.Touch();
        world.Log(string.Create(CultureInfo.InvariantCulture, $"npc resumed after {now - paused:F1} days"));
    }
}
