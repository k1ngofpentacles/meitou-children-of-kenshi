using System.Runtime.CompilerServices;
using HarmonyLib;
using Meitou.Simulation.Bodies;

namespace MeitouChildrenOfKenshi;

/// <summary>
/// An untreated wound of a small child gets worse at the pace of its size (answer 519; design/growth.md 3.11). The engine heals a part by its size and lets it get worse by a fixed
/// number of points an hour (<c>MedicalState.TickPart</c>, private), made for parts of about 100: a newborn with a scratch was dead of it in two and a half hours. After the
/// engine's step of a part the share of the loss that its size does not call for is put back.
/// </summary>
internal static class WoundPace
{
    /// <summary>What a grown part has in the game's data: the engine heals by <c>maximum / 100</c>, and by the same a wound gets worse here.</summary>
    internal const float Grown = 100;

    // The bodies it holds for: the children whose health goes by their size. Written in the serial step, asked in the engine's parallel one.
    private static ConditionalWeakTable<MedicalState, object> _children = [];
    private static readonly object Mark = new();

    internal static bool Available { get; private set; }

    internal static void Install(Harmony harmony, Action<string> log)
    {
        try
        {
            if (AccessTools.Method(typeof(MedicalState), "TickPart") is { } tick && tick.GetParameters() is [{ Name: "i" }, ..] && tick.GetParameters()[0].ParameterType == typeof(int))
            {
                harmony.Patch(tick, prefix: new HarmonyMethod(typeof(WoundPace), nameof(Before)), postfix: new HarmonyMethod(typeof(WoundPace), nameof(After)));
                Available = true;
            }
        }
        catch (Exception e)
        {
            log($"[cok] children's wounds: the engine's step of a wound could not be hooked: {e.GetType().Name}: {e.Message.ReplaceLineEndings(" ")}");
        }

        if (!Available) log("[cok] children's wounds missing MedicalState.TickPart; an untreated wound of a small child gets worse as fast as a grown person's");
    }

    /// <summary>A new world: nobody of the old one counts.</summary>
    internal static void Clear() => _children = [];

    internal static void Add(MedicalState child) => _children.AddOrUpdate(child, Mark);

    internal static void Remove(MedicalState child) => _children.Remove(child);

    /// <summary>What a part has after a step in which it got worse: the engine's loss, by the part's size.</summary>
    /// <param name="healed">What the same step healed, which goes by the size already.</param>
    internal static float Slowed(float before, float after, float healed, float most) =>
        before + healed - after is > 0 and var lost && most < Grown ? after + lost * (1 - Math.Max(most, 0) / Grown) : after;

    // The factor on a part is below 1 for few besides children, so everybody else costs no more than that look.
    private static void Before(MedicalState __instance, int i, out (float Flesh, float Bandage) __state)
    {
        HealthPart part = __instance.Parts[i];
        __state = part.MaxHp < part.StoredMaxHp && _children.TryGetValue(__instance, out _) ? (part.Flesh, part.Bandage) : (float.NaN, 0);
    }

    private static void After(MedicalState __instance, int i, (float Flesh, float Bandage) __state)
    {
        if (float.IsNaN(__state.Flesh) || __instance.Dead) return;

        HealthPart part = __instance.Parts[i];
        part.Flesh = Slowed(__state.Flesh, part.Flesh, Math.Max(__state.Bandage - part.Bandage, 0), part.MaxHp);
    }
}
