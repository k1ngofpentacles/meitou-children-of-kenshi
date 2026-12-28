using System.Globalization;

namespace MeitouChildrenOfKenshi;

/// <summary>
/// Unit 3b of design/npc.md: the own pace (4.9; answer 123). The days of a stranger count at its own pace while it is away from the world, and at 1
/// while it is loaded. While it is away nothing is worked out for it: <see cref="DayFor"/> says which day its growth stands at, and when it is
/// back <see cref="Settle"/> puts the difference into its birth day. A former child has no pace of its own (rule 16).
/// </summary>
public sealed partial class NpcChildren
{
    /// <summary>The characters the engine said are leaving the world, for step 3 (2.1).</summary>
    private readonly Queue<(long Lasting, bool Dead)> _gone = [];

    /// <summary>The first step after a load has looked for the strangers who are not there, and for those who are the player's by now.</summary>
    private bool _absentSought;

    /// <summary>The own pace for this draw of 0 to 1: every pace from 0.75 to 1.25 is equally likely (4.3, step 6).</summary>
    internal static double PaceOf(double draw) => 0.75 + 0.5 * draw;

    /// <summary>From the removed observer, which may not change the world: only noted. It tells of unloading, despawning and decay alike.</summary>
    internal void QueueGone(long lasting, bool dead) => _gone.Enqueue((lasting, dead));

    /// <summary>The world begins anew.</summary>
    private void ForgetGone()
    {
        _gone.Clear();
        _absentSought = false;
    }

    /// <summary>
    /// In step 3 of the mod's step, before growth: who joined the player or left, then who left the world, each in the order they were told (4.7).
    /// </summary>
    internal void Track()
    {
        if (_moved.Count > 0) TakeMoved();
        while (_gone.TryDequeue(out (long Lasting, bool Dead) gone))
        {
            if (gone.Dead) BodyGone(gone.Lasting);
            else if (world.Children.TryGetValue(gone.Lasting, out Child? child)) GoAway(child);
        }

        if (_absentSought || world.Growth.Engine is not { } growth) return;

        // A save made between a notice and the step has neither the notice nor what follows from it.
        _absentSought = true;
        TakeUntold(growth);
        foreach (Child child in world.Children.Values)
        {
            if (child.Npc is not null && growth.Find(child.Lasting).IsNone) GoAway(child);
        }
    }

    private void GoAway(Child child)
    {
        // Choice: a day that stands already stays. One that comes back and leaves again before the step has looked at it was away all the time;
        // 4.9 says "AwaySince = Clock.Day" without naming the case, and the days since the first one would jump from its pace to 1.
        if (child is not { Phase: not Phase.Grown, Npc: { Former: false, AwaySince: null } part }) return;

        // Choice: not a day before the pause, when the clock was set back during it. By 4.9's "AwaySince = Clock.Day" the days from there to the pause would count at
        // its pace a second time, and its share would jump while the setting is off.
        part.AwaySince = Math.Max(world.Clock.Day, DayHere(child));
        world.Touch();
    }

    /// <summary>The day by which this child's growth is reckoned: a stranger's stands still while the setting is off (4.8), and runs at its own
    /// pace from the day it went away.</summary>
    public double DayFor(Child child) =>
        child.Npc is { AwaySince: double since } part ? PacedDay(DayHere(child), since, part.Pace) : DayHere(child);

    /// <summary>The first line of <see cref="DayFor"/>: the day for one that is loaded.</summary>
    private double DayHere(Child child) => child.Npc is { Former: false } && world.PausedDay is double paused ? paused : world.Clock.Day;

    private static double PacedDay(double day, double since, double pace) => day > since ? since + (day - since) * pace : day;

    /// <summary>The birth day of one that is back, so that it stands where <see cref="PacedDay"/> had it, and its days count at 1 from now on.</summary>
    private static double BornAfter(double born, double day, double since, double pace) => day > since ? born - (day - since) * (pace - 1) : born;

    /// <summary>The child is back: its share of growth is the same just before and just after. Called before anything else reads the child: when
    /// it is loaded (4.5, line 3b), and when it joins the player (4.7).</summary>
    internal void Settle(Child child)
    {
        if (child.Npc is not { AwaySince: double since } part) return;

        double day = DayHere(child);
        if (child.GrowthBornDay is double born) child.GrowthBornDay = BornAfter(born, day, since, part.Pace);
        part.AwaySince = null;
        world.Touch();
        if (day > since)
        {
            string t = world.Growth.Progress(child) is double share ? share.ToString("F3", CultureInfo.InvariantCulture) : "-";
            world.Log(string.Create(CultureInfo.InvariantCulture, $"npc back {Number(child)} away={day - since:F1} pace={part.Pace:F2} t={t}"));
        }
    }

    private void AddGoneTo(ref Meitou.Simulation.StateHasher hasher)
    {
        hasher.Add(_absentSought);
        hasher.Add(_gone.Count);
        foreach ((long lasting, bool dead) in _gone)
        {
            hasher.Add(lasting);
            hasher.Add(dead);
        }
    }
}
