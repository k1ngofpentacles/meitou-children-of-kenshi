using System.Runtime.CompilerServices;
using HarmonyLib;
using Meitou.Simulation.Bodies;

namespace MeitouChildrenOfKenshi;

/// <summary>
/// The weaker skills of whoever carries an infant (design/childhood.md 4.12 f; answer 204): the game's own penalty for a missing arm. A postfix
/// on <c>MedicalState.Aggregates</c> calls the left arm of a carrier disabled. The arm itself is left alone: the engine asks <c>ArmWorks</c>
/// whether a carrier has to drop whom it holds, so nobody drops an infant by this.
/// </summary>
internal static class OneArm
{
    /// <summary>The name <c>cok-hook-fail</c> knows the hook by (design/tests.md 3.8).</summary>
    internal const string HookName = "onearm";

    private const string Instead = "whoever carries an infant keeps full skills";

    // The bodies of the carriers. The engine asks on many threads, so the array is never changed, only replaced as a whole.
    private static volatile MedicalState[] _carriers = [];

    private static volatile bool _available;
    private static Action<string>? _log;

    /// <summary>
    /// Puts the postfix on and asks it once, with a body of its own: a method that the compiler has copied into its caller is patched and never
    /// asked. One line says how it went; nothing here stops the mod.
    /// Choice: the words of the lines.
    /// </summary>
    internal static void Install(Harmony harmony, Action<string> log)
    {
        _log = log;
        _available = false;
        string? fault;
        try
        {
            if (AccessTools.Method(typeof(MedicalState), nameof(MedicalState.Aggregates), [typeof(bool)]) is not { } aggregates) fault = "MedicalState.Aggregates";
            else
            {
                harmony.Patch(aggregates, postfix: new HarmonyMethod(typeof(OneArm), nameof(After)));
                _available = true;
                fault = Answers() ? null : "MedicalState.Aggregates (patched, and not asked)";
                if (fault is not null) harmony.Unpatch(aggregates, HarmonyPatchType.Postfix, harmony.Id);
            }
        }
        catch (Exception e)
        {
            fault = $"MedicalState.Aggregates ({e.GetType().Name}: {e.Message.ReplaceLineEndings(" ")})";
        }

        _available = fault is null;
        log("[cok] " + (fault is null ? "carrying: arm penalty ok" : MissingLine(fault)));
    }

    private static string MissingLine(string name) => $"carrying: arm penalty missing {name}; {Instead}";

    /// <summary>In a method of its own, which is compiled after the patch.</summary>
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static bool Answers()
    {
        MedicalState carrier = new([]), other = new([]);
        _carriers = [carrier];
        try
        {
            return carrier.Aggregates().LeftArmDisabled && !other.Aggregates().LeftArmDisabled;
        }
        finally
        {
            _carriers = [];
        }
    }

    /// <summary><c>cok-hook-fail onearm</c>: the hook is treated as missing until the game is closed. One line; none when it was missing before,
    /// which the start has said.</summary>
    internal static void TreatAsMissing()
    {
        if (!_available) return;

        _available = false;
        _log?.Invoke("[cok] " + MissingLine("MedicalState.Aggregates"));
    }

    /// <summary>Who carries an infant from now on; from the serial step.</summary>
    internal static void Set(List<MedicalState> carriers)
    {
        // Nearly always the same as in the step before.
        if (!carriers.SequenceEqual(_carriers, ReferenceEqualityComparer.Instance)) _carriers = [.. carriers];
    }

    // The engine leaves an animal's arms out, and so does this. An arm that is really gone stays gone.
    private static void After(MedicalState __instance, bool exemptFromWear, ref BodyAggregates __result)
    {
        if (exemptFromWear || !_available) return;

        foreach (MedicalState carrier in _carriers)
        {
            if (ReferenceEquals(carrier, __instance)) __result = __result with { LeftArmDisabled = true };
        }
    }
}
