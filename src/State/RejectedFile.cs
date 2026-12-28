using System.Runtime.CompilerServices;
using HarmonyLib;
using Meitou.Modding;
using Meitou.Simulation;

namespace MeitouChildrenOfKenshi;

/// <summary>
/// The family data of a save whose data file is damaged, after the player has begun afresh with <c>cok-state restart</c> or the mod has taken its data out of the file
/// itself (<see cref="CokWorld.Rescued"/>). From Meitou 0.55 on the engine keeps
/// a file it cannot read and writes it into every later save of that world, without asking the mod: whoever played on had the damaged file
/// back at the next load, and nothing of the time between. So before a save of such a world the mod's own file goes out of what the
/// engine keeps. Until then it stays, as decision V145 has it: a damaged file is not written over.
/// </summary>
internal static class RejectedFile
{
    private static AccessTools.FieldRef<ModHost, ConditionalWeakTable<World, Dictionary<string, byte[]>>>? _kept;
    private static Action<string>? _log;
    private static string _mod = "";

    /// <summary>An engine without the field keeps nothing, and nothing is to be done. Choice: the words of the lines.</summary>
    internal static void Install(Harmony harmony, Action<string> log, string mod)
    {
        (_log, _mod) = (log, mod);
        if (AccessTools.Field(typeof(ModHost), "_rejectedSaveFiles") is not { } field) return;

        string? fault = null;
        try
        {
            _kept = AccessTools.FieldRefAccess<ModHost, ConditionalWeakTable<World, Dictionary<string, byte[]>>>(field);
            if (AccessTools.Method(typeof(ModHost), nameof(ModHost.CaptureSaveData)) is { } capture) harmony.Patch(capture, prefix: new HarmonyMethod(typeof(RejectedFile), nameof(Before)));
            else fault = "ModHost.CaptureSaveData";
        }
        catch (Exception e)
        {
            fault = $"{e.GetType().Name}: {e.Message.ReplaceLineEndings(" ")}";
        }

        if (fault is not null) log($"[cok] saves: damaged family data missing {fault}; a save goes on holding the damaged data, also after cok-state restart");
    }

    /// <summary>The names of the parameters are the engine's.</summary>
    internal static void Before(ModHost __instance, World world)
    {
        if (_kept is null || world.SystemOf<CokSystem>()?.Cok is not { } cok || !(cok.Restarted || cok.Rescued) || !_kept(__instance).TryGetValue(world, out Dictionary<string, byte[]>? files) || !files.Remove(_mod)) return;

        _log?.Invoke("[cok] saves: the damaged family data is let go after " + (cok.Restarted ? "the restart" : "the rescue"));
    }
}
