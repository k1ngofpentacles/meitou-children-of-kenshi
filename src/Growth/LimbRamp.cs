using Meitou.Simulation.Bodies;

namespace MeitouChildrenOfKenshi;

/// <summary>
/// The limb ramp (design/growth.md 3.8): the health of a child's body parts grows with it. Only the maximum the engine keeps for a
/// script (<c>ScriptBaseHp</c>) and <c>Flesh</c> are written, as in the original; stun, bandages, the splint and wear stay. The
/// engine saves the script maximum, so nothing has to be repaired after a load.
/// </summary>
public static class LimbRamp
{
    /// <summary>
    /// Brings every part to the multiplier <paramref name="next"/> of its race's own maximum. A stump, a robotic part and a part
    /// without a maximum are skipped. The multiplier a part has now is read from the part itself and not from the child's record: a
    /// part that was a stump or a prosthetic for a while was skipped then and still carries an older multiplier, or none.
    /// </summary>
    public static void Apply(IReadOnlyList<HealthPart> parts, Func<HealthPart, bool> robotic, double next)
    {
        foreach (HealthPart part in parts)
        {
            if (part.Limb == LimbState.Stump || robotic(part) || !(part.BaseHp > 0)) continue;

            // BaseHp is always the race's own value, so no baseline is stored.
            double lastPart = (double)(part.ScriptBaseHp ?? part.BaseHp) / part.BaseHp;
            part.ScriptBaseHp = next == 1 ? null : (float)(part.BaseHp * next);

            // Choice: a part whose script maximum was not above 0 (set so by something else) keeps its Flesh: there is no ratio
            // to scale it by. A negative Flesh stays negative.
            if (lastPart > 0) part.Flesh = (float)(part.Flesh * (next / lastPart));
        }
    }
}
