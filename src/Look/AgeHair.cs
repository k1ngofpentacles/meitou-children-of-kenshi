using System.Reflection;
using HarmonyLib;
using Meitou.Data;
using Meitou.Data.Characters;
using Meitou.Data.Fcs;

namespace MeitouChildrenOfKenshi;

/// <summary>
/// The hair a child is drawn with follows the age it is drawn at (V229 A, V230 D of research/decisions-sitting-carried-baby-2026-12-26.md; answer 303):
/// none below 2, one short cut from 2, its own style from 3. The style stands in the look's side entry (<see cref="LookSide.Hair"/>), and the
/// engine is handed it at the one place where it reads a look's hair, at every build: also when the engine builds a look again by itself, after a
/// change of clothes. The record is never touched, so a save and whoever asks for the child's style have its own.
/// </summary>
internal static class AgeHair
{
    /// <summary>The name <c>cok-hook-fail</c> knows the hook by.</summary>
    internal const string HookName = "hair";

    internal const string Member = "CharacterAppearance.AddHairAndBeard";

    /// <summary>The game's styles "bald" (number 1 of the hair sheets) and "short" (number 19).</summary>
    internal const string Bald = "2172-gamedata.base", Short = "2651-clothes_v2.mod";

    /// <summary>The age from which a child has hair.</summary>
    internal const double HairAge = 2;

    private const string StyleKey = "hair style";

    private static volatile bool _available;
    private static int _firstLogged, _faultLogged;
    private static Action<string>? _log;

    /// <summary>The style drawn at the age <paramref name="q"/> in place of the child's own; null: its own.</summary>
    internal static string? At(double q) => q >= GrowthCurve.StartAge ? null : q < HairAge ? Bald : Short;

    internal static void Install(Harmony harmony, Action<string> log)
    {
        _log = log;
        try
        {
            MethodInfo add = AccessTools.Method(typeof(CharacterAppearance), "AddHairAndBeard") ?? throw new MissingMethodException(Member);
            harmony.Patch(add, prefix: new HarmonyMethod(typeof(AgeHair), nameof(Before)));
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
        _log?.Invoke($"[cok] look: {member} not found; a child below 3 keeps its own hair");
    }

    /// <summary>The engine reads two texts of <paramref name="body"/> here, hair and beard: it gets a look file with these two and the age's style.
    /// A style the child's race does not list is not drawn (V229 A, point 2).
    /// Choice: a hook inside the build. V230 D has the style come "through the look's side entry", which it does; the trial swapped it in the record
    /// for the length of its own build and had to ask for another look each time the engine had built one by itself.</summary>
    private static void Before(ref AppearanceFile? body, GameRecord race)
    {
        if (!_available || body?.Record is not { } record || LookSides.Of(record)?.Hair is not { } style) return;

        try
        {
            if (!race.GetReferences("hairs").Any(r => r.TargetStringId == style)) return;

            FcsRecord drawn = CharacterDraft.Copy(record);
            drawn.Strings[StyleKey] = style;
            body = new AppearanceFile { Record = drawn };
            if (Interlocked.Exchange(ref _firstLogged, 1) == 0) _log?.Invoke($"[cok] first hair by age: '{style}', the record keeps '{record.Strings.GetValueOrDefault(StyleKey)}'");
        }
        catch (Exception e)
        {
            if (Interlocked.Exchange(ref _faultLogged, 1) == 0) _log?.Invoke($"[cok] look failed: hair by age: {e.GetType().Name}: {e.Message.ReplaceLineEndings(" ")}");
        }
    }
}
