using HarmonyLib;
using Meitou.Simulation;
using Meitou.Simulation.Saving;

namespace MeitouChildrenOfKenshi;

/// <summary>
/// The moment of a save (<c>SaveCapture.BeginState</c>, public): what is written of a child's health is on the game's own scale (<see cref="ChildBody.BeforeSave"/>), so that a
/// save is right without this mod too. Without this hook a child's health does not go by its size at all.
/// </summary>
internal static class SaveScale
{
    internal static bool Available { get; private set; }

    private static Action<string>? _log;

    internal static void Install(Harmony harmony, Action<string> log)
    {
        _log = log;
        try
        {
            // Every way to a save goes through it, and it reads the bodies there and then; what a worker finishes later was frozen by it.
            if (AccessTools.Method(typeof(SaveCapture), nameof(SaveCapture.BeginState)) is { } begin && begin.GetParameters() is [{ Name: "world" }, ..])
            {
                harmony.Patch(begin, prefix: new HarmonyMethod(typeof(SaveScale), nameof(Before)), finalizer: new HarmonyMethod(typeof(SaveScale), nameof(After)));
                Available = true;
            }
        }
        catch (Exception e)
        {
            log($"[cok] child's body: the moment of a save could not be hooked: {e.GetType().Name}: {e.Message.ReplaceLineEndings(" ")}");
        }

        if (!Available) log("[cok] child's body missing SaveCapture.BeginState; a child has the game's own health and blood, and no ceiling of strength");
    }

    /// <summary>For a test without a game: as if the hook were in place.</summary>
    internal static void AssumeAvailable() => Available = true;

    private static void Before(World world) => Guarded(() => world.SystemOf<CokSystem>()?.Cok.Body.BeforeSave());

    private static void After(World world) => Guarded(() => world.SystemOf<CokSystem>()?.Cok.Body.AfterSave());

    private static void Guarded(Action act)
    {
        try
        {
            act();
        }
        catch (Exception e)
        {
            _log?.Invoke($"[cok] error in child's body at a save: {e.GetType().Name}: {e.Message.ReplaceLineEndings(" ")}");
        }
    }
}
