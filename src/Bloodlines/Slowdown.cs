using System.Globalization;
using Meitou.Simulation;
using Meitou.Simulation.Movement;

namespace MeitouChildrenOfKenshi;

/// <summary>
/// The late slowdown (design/conception.md 3.6): from <c>SlowStart</c> of her term on a pregnant woman walks and runs slower day by day,
/// down to <c>SlowMin</c> of her speed on the due day, and after a birth or a miscarriage she gets her speed back over
/// <c>SlowRecovery</c> hours. Nothing of hers is overwritten: the factor becomes a cap on her speed, the engine's own
/// (<see cref="SpeedCaps"/>), which holds her out of combat only and is not saved. So the first beat after a load sets it again, and without the mod it is gone.
/// The engine reads the caps in its movement step; every caller here is in the mod's serial step.
/// </summary>
internal sealed class Slowdown(CokWorld world)
{
    /// <summary>The name of the cap. Caps are shared by every mod, and the lowest holds.</summary>
    internal const string Key = "MeitouChildrenOfKenshi.pregnancy";

    /// <summary>From this factor on she counts as not slowed.</summary>
    private const double Full = 0.9999;

    /// <summary>A cap that has moved by no more than this, in units per second, is left as it is.</summary>
    private const float CapStep = 0.01f;

    private bool _told;

    /// <summary>The world became ready, or was started afresh.</summary>
    internal void Ready() => _told = false;

    /// <summary>
    /// Her factor and her cap as of now: step 3 of her turn, before the miscarriage and the birth, which take the factor over into the
    /// recovery. Whoever ends a pregnancy so outside the beat calls this first, because the factor is not saved.
    /// </summary>
    internal void Update(World engine, int slot, CharacterCold her, Cycle woman, double now)
    {
        SettingsSnapshot settings = world.Settings;
        double factor = 1;
        bool recovering = false;
        if (settings.SlowEnabled)
        {
            if (woman.Pregnancy is { } pregnancy && pregnancy.DueDay > pregnancy.ConceptionDay)
                factor = ConceptionMath.SlowFactor(ConceptionMath.Progress(pregnancy, now), settings.SlowStart, settings.SlowMin);
            else if (woman is { RecoverFrom: { } from, RecoverDay: { } since })
            {
                factor = ConceptionMath.RecoveryFactor(from, since, now, settings.SlowRecovery);
                recovering = factor < 1;
            }
        }

        // A new pregnancy, the end of the recovery and the switch end it for good, so that nothing of it comes back later.
        if (!recovering && EndRecovery(woman)) world.Touch();

        double before = woman.SlowNow;
        woman.SlowNow = factor;

        // Her top speed as she is now: training, a wound, a load or sneaking moves the cap with it.
        if (Apply(her, woman, engine.Characters.Next[slot].MaxSpeed, factor) || Tenth(before) != Tenth(factor)) Tell(her.Name, woman);
    }

    /// <summary>
    /// A pregnancy ends, by its reason; the caller raises the revision. After a birth, a stillbirth or a miscarriage she recovers from
    /// the factor of this moment; a cancelled one gives her speed back at once; for a dead woman nothing is applied.
    /// </summary>
    internal void End(World? engine, Cycle woman, PregnancyEnd reason, double now)
    {
        switch (reason)
        {
            case PregnancyEnd.MotherDied:
                EndRecovery(woman);
                break;
            case PregnancyEnd.Cancelled:
                EndRecovery(woman);
                woman.SlowNow = 1;
                TakeOff(engine, woman);
                break;
            default:
                if (woman.SlowNow < Full) (woman.RecoverFrom, woman.RecoverDay) = ((float)woman.SlowNow, now);
                break;
        }
    }

    /// <summary>She comes off the list of women, or her speed is hers again at once. Nothing when her body is not in the world.</summary>
    internal void TakeOff(World? engine, Cycle woman)
    {
        if (engine is not null && engine.Characters.TryResolveNext(woman.Id, out int slot) && engine.Characters.Cold(slot) is { } her)
        {
            if (Remove(her, woman)) Tell(her.Name, woman);
        }

        woman.CapSet = float.NaN;
    }

    /// <summary>True when the cap was set for the first time or removed; not when it has only moved.</summary>
    private static bool Apply(CharacterCold her, Cycle woman, float normal, double factor)
    {
        if (factor >= Full || !(normal > 0)) return Remove(her, woman);

        float cap = ConceptionMath.SpeedCap(normal, factor);
        bool first = float.IsNaN(woman.CapSet);
        if (first || Math.Abs(cap - woman.CapSet) > CapStep)
        {
            her.SpeedCaps.Set(Key, cap);
            woman.CapSet = cap;
        }

        return first;
    }

    /// <summary>The cap itself is asked for too: one of a <see cref="Cycle"/> that was thrown away is known to nobody.</summary>
    private static bool Remove(CharacterCold her, Cycle woman)
    {
        if (float.IsNaN(woman.CapSet) && !her.SpeedCaps.All.ContainsKey(Key)) return false;

        her.SpeedCaps.Remove(Key);
        woman.CapSet = float.NaN;
        return true;
    }

    private static bool EndRecovery(Cycle woman)
    {
        if (woman.RecoverFrom is null && woman.RecoverDay is null) return false;

        (woman.RecoverFrom, woman.RecoverDay) = (null, null);
        return true;
    }

    /// <summary>The cap of a character in the world as a share of what the slowdown acts on, the inverse of
    /// <see cref="ConceptionMath.SpeedCap"/>; null without a cap.</summary>
    internal static double? CapFactor(World engine, CharacterId id) =>
        engine.Characters.TryResolveNext(id, out int slot) && engine.Characters.Cold(slot) is { } her && her.SpeedCaps.All.TryGetValue(Key, out float cap)
            ? ConceptionMath.CapFactor(engine.Characters.Next[slot].MaxSpeed, cap)
            : null;

    private static int Tenth(double factor) => factor >= Full ? 10 : (int)(factor * 10);

    private void Tell(string name, Cycle woman)
    {
        if (!_told && !float.IsNaN(woman.CapSet))
        {
            _told = true;
            world.Log($"first slowdown: {name}");
        }

        string cap = float.IsNaN(woman.CapSet) ? "-" : woman.CapSet.ToString("0.##", CultureInfo.InvariantCulture);
        world.Log(string.Create(CultureInfo.InvariantCulture, $"slow: {name} factor {woman.SlowNow:0.###} cap {cap}"));
    }
}
