using System.Numerics;
using System.Reflection;
using HarmonyLib;
using Meitou.Data.Characters;

namespace MeitouChildrenOfKenshi;

/// <summary>
/// Grey hair (design/aging.md 11): the engine works a look's hair colour out of the record at one place, at every build, for hair and beard alike. There an old one's gets its grey,
/// by the look's side entry. The record keeps the person's own colour.
/// </summary>
internal static class OldHair
{
    /// <summary>The name <c>cok-hook-fail</c> knows the hook by.</summary>
    internal const string HookName = "grey";

    internal const string Member = "CharacterAppearance.HairColourOf";

    private static volatile bool _available;
    private static int _firstLogged, _faultLogged;
    private static Action<string>? _log;

    internal static void Install(Harmony harmony, Action<string> log)
    {
        _log = log;
        try
        {
            MethodInfo colour = AccessTools.Method(typeof(CharacterAppearance), "HairColourOf") ?? throw new MissingMethodException(Member);
            if (colour.ReturnType != typeof(Vector3) || colour.GetParameters().All(static p => p.Name != "body")) throw new MissingMethodException(Member);
            harmony.Patch(colour, postfix: new HarmonyMethod(typeof(OldHair), nameof(After)));
            _available = true;
        }
        catch (Exception e)
        {
            Missing($"{Member} ({e.GetType().Name}: {e.Message.ReplaceLineEndings(" ")})");
        }
    }

    internal static void TreatAsMissing() => Missing(Member);

    private static void Missing(string member)
    {
        _available = false;
        _log?.Invoke($"[cok] look: {member} not found; the hair of the old does not turn grey");
    }

    private static void After(AppearanceFile? body, ref Vector3 __result)
    {
        if (!_available || body?.Record is not { } record || LookSides.Of(record)?.Old is not { Grey: > 0 } old) return;

        try
        {
            __result = OldLook.Hair(__result, old);
            if (Interlocked.Exchange(ref _firstLogged, 1) == 0) _log?.Invoke($"[cok] first grey hair: {old.Grey}/{OldSide.Steps}");
        }
        catch (Exception e)
        {
            if (Interlocked.Exchange(ref _faultLogged, 1) == 0) _log?.Invoke($"[cok] look failed: grey hair: {e.GetType().Name}: {e.Message.ReplaceLineEndings(" ")}");
        }
    }
}
