using System.Globalization;
using Meitou.Data.Gameplay.Bodies;
using Meitou.Simulation;
using Meitou.Simulation.Bodies;

namespace MeitouChildrenOfKenshi;

/// <summary>
/// Early Childhood, the hold (design/childhood.md 4.2). This is its stage-1 part (unit 7b): the length and the progress of a hold,
/// which the look and growth read, the stat reduction, and the short release that <c>cok-tag</c> on a held child needs. Beginning a
/// hold, its daily move and the release by time and height are stage 2.
/// </summary>
public sealed class Hold(CokWorld world)
{
    private bool _firstTold;

    /// <summary>The length of this child's Early Childhood in days: its own when a test set one, else the setting.</summary>
    public double Length(Child child) => child.HoldDaysOverride ?? world.Settings.HoldDays;

    /// <summary>The share of the hold that has passed at day <paramref name="now"/>, 0 to 1, by the length the birth day was last
    /// reckoned with, or the present length when none was.
    /// Choice: a child without a day of the hold's beginning stands at 0; 4.2 gives the formula and not this case.</summary>
    public double Progress(Child child, double now)
    {
        double days = child.HoldDaysInForce != 0 ? child.HoldDaysInForce : Length(child);
        return child.HoldBornDay is double born ? GrowthMath.Clamp01((now - born) / days) : 0;
    }

    /// <summary>
    /// The reduction of the seven stats of a held child: brought to the multiplier for the share <paramref name="p"/> of the hold,
    /// or taken out whole for null. Only the ratio to the multiplier applied last is applied, so what was trained meanwhile is
    /// scaled with the rest, and a stat of 0 is left alone. False when the character's stats could not be reached; nothing is
    /// changed then.
    /// </summary>
    public bool SetStatMult(Child child, double? p)
    {
        double last = child.HoldStatMult ?? 1;
        double nerf = world.Settings.NewbornStatNerf;
        if (nerf >= 1 || nerf <= 0) p = null;                                                               // 1
        if (p is null && last == 1) return true;                                                            // 2

        double m = p is double share ? nerf + (1 - nerf) * GrowthMath.Curve(world.Settings.NewbornStatCurve, share) : 1;   // 3
        if (p is not null && Math.Abs(m - last) < 0.0005) return true;

        if (world.Growth.Engine is not { } engine || engine.Find(child.Lasting) is not { IsNone: false } id || engine.Body(id) is not { Stats: { } stats })
            return false;

        double ratio = m / last;                                                                            // 4
        foreach (string name in StatNames.Reduced)
        {
            StatsEnumerated stat = StatNames.Engine[StatNames.IndexOf(name)];
            float value = stats.Stored(stat);
            if (value > 0) stats[stat] = (float)(value * ratio);
        }

        child.HoldStatMult = p is null ? null : (float)m;                                                   // 5
        world.Touch();
        return true;
    }

    /// <summary>
    /// The short release of stage 1, which only <c>cok-tag</c> on a held child calls, with the reason <c>command</c>: the stat
    /// reduction is taken out, the child is growing, and growth begins in the same step, from <paramref name="t0"/> when one is
    /// given, else from its estimate. Arming the follow comes with stage 2. Within the ten ticks after a join it does nothing and
    /// returns false: growth leaves a character alone while the editor at recruiting may be open.
    /// </summary>
    public bool Release(Child child, double now, string why, double? t0 = null)
    {
        CharacterId id = world.Growth.Engine?.Find(child.Lasting) ?? CharacterId.None;
        if (!id.IsNone && world.Growth.JustJoined(id)) return false;

        SetStatMult(child, null);                                                                           // 1
        (child.Phase, child.ReleaseDay) = (Phase.Growing, now);                                             // 2
        (child.HoldDaysOverride, child.LastHoldDay, child.FollowStartProgress, child.LastFollowDay) = (null, null, null, null);
        child.Set(ChildFlags.Preset, false);
        world.Touch();
        world.Growth.Begin(child, t0);                                                                      // 3

        // 4: a child that Begin made grown at once was served by the handler of Maturing (Follow.Finish).
        world.Events.RaiseReleased(child);                                                                  // 5
        string days = (now - (child.HoldBornDay ?? now)).ToString("0.##", CultureInfo.InvariantCulture);
        string from = t0 is double given ? given.ToString("0.###", CultureInfo.InvariantCulture) : "none";
        world.Log($"release: {world.NameOf(child.Lasting)} #{unchecked((ulong)child.Lasting)} by {why} after {days} days, t0={from}");
        if (!_firstTold)
        {
            _firstTold = true;
            world.Log($"first release: {world.NameOf(child.Lasting)}");
        }

        return true;
    }
}
