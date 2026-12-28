using HarmonyLib;
using Meitou.Game.Rendering.Frame;
using Meitou.Game.Rendering.Gpu;
using Meitou.Simulation;
using Meitou.Simulation.Carrying;

namespace MeitouChildrenOfKenshi;

/// <summary>
/// Draws an older baby on its carrier's pelvis (V248 A). The engine's own place for a carried body is on the upper arm: a postfix on
/// <c>CharacterFeed.AnchorOf</c>, which tells the renderer the bone, gives the pelvis for such an infant. Without it the infant keeps the hang on the
/// arm, which puts it at the same place, a tick late.
/// </summary>
internal static class HipAnchor
{
    private const string Method = "CharacterFeed.AnchorOf";

    private static volatile Cradle? _cradle;
    private static Action<string>? _log;
    private static int _firstLogged;

    /// <summary>One line says how it went; nothing here stops the mod. Choice: the words of the lines.</summary>
    internal static void Install(Harmony harmony, Action<string> log, Cradle cradle)
    {
        (_log, _cradle) = (log, cradle);
        string? fault = null;
        try
        {
            if (AccessTools.Method(typeof(IGpuContext).Assembly.GetType("Meitou.Game.Host.WorldSync.CharacterFeed"), "AnchorOf") is { } anchor && anchor.ReturnType == typeof(CharacterAnchor?))
                harmony.Patch(anchor, postfix: new HarmonyMethod(typeof(HipAnchor), nameof(After)));
            else fault = Method;
        }
        catch (Exception e)
        {
            fault = $"{Method} ({e.GetType().Name}: {e.Message.ReplaceLineEndings(" ")})";
        }

        log("[cok] look: " + (fault is null ? "a baby on the hip ok" : $"a baby on the hip missing {fault}; it hangs on the arm and trails a little"));
    }

    /// <summary>The names of the parameters are the engine's.</summary>
    internal static void After(CharacterSnapshot c, ref CharacterAnchor? __result)
    {
        if (__result is not { } anchor || c.CarriedBy.IsNone || _cradle?.OnHip(c.Id) is not CarryOnBone place) return;

        __result = anchor with { Bone = Bundle.Bone, Offset = place.Offset, Rotation = place.Rotation };
        if (Interlocked.Exchange(ref _firstLogged, 1) == 0) _log?.Invoke("[cok] first baby on the hip");
    }
}
