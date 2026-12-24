using Meitou.Simulation;

namespace MeitouChildrenOfKenshi;

/// <summary>
/// Game time as every rule of the mod reads it (design/00-core.md, "Time"). No area reads <c>world.GameHours</c> itself: the test
/// offset below would be missed. <see cref="Set(World)"/> takes the moment at the start of a step, so that every rule of one step
/// sees the same one (design/state.md 4.2 and 4.5). The clock can jump either way, so a step compares with the last day it ran for.
/// </summary>
public sealed class Clock
{
    /// <summary>Game days with their fraction, as of the last <see cref="Set(World)"/>.</summary>
    public double Day { get; private set; }

    /// <summary>The same moment in hours, the test offset included.</summary>
    public double Hour => Day * 24;

    /// <summary>0 in play. A test command adds to it, because the host writes the world's hours anew before every tick. Saved.</summary>
    public double TestOffsetDays { get; set; }

    /// <summary>The last day a step ran for; null before the first. Saved.</summary>
    public double? LastDay { get; set; }

    /// <summary>The last hour a step ran for; null before the first. Saved.</summary>
    public double? LastHour { get; set; }

    public void Set(World world) => Set(world.GameHours);

    public void Set(double gameHours) => Day = gameHours / 24 + TestOffsetDays;

    /// <summary>At the end of a step: this moment becomes the last one.</summary>
    public void Store()
    {
        LastDay = Day;
        LastHour = Hour;
    }
}
