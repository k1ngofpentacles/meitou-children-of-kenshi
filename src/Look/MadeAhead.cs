using System.Diagnostics;
using System.Reflection;
using Meitou.Data;
using Meitou.Game.Rendering.Gpu;

namespace MeitouChildrenOfKenshi;

/// <summary>
/// The files girls' looks will ask for, made by the same workers from the start of the game on (V233 of
/// research/decisions-sitting-carried-baby-2026-12-26.md): once on a computer, and once more after a version that changes how they are made. So the
/// first girl met seldom waits for hers; who is met sooner is held back until they are there (<see cref="LookHold"/>).
/// </summary>
internal static class MadeAhead
{
    /// <summary>For tests: <c>off</c> makes nothing ahead, for a scenario that watches how a look asks for its files; <c>on</c> does it outside the game too.</summary>
    internal const string Variable = "MEITOU_COK_MADE_AHEAD";

    /// <summary>
    /// In the game, and not in a program that only loads its assemblies: the simulator draws nobody, and each of its runs would make them all.
    /// </summary>
    private static bool Wanted => Environment.GetEnvironmentVariable(Variable) switch
    {
        "off" => false,
        "on" => true,
        _ => Assembly.GetEntryAssembly() == typeof(IGpuContext).Assembly,
    };

    /// <summary>At the end of the mod's start. The records are looked up here, because another mod may still add to them; the disk is asked on a worker.</summary>
    internal static void Start(string installRoot, IEnumerable<RaceEntry> registered, Func<string, GameRecord?> find)
    {
        if (!Wanted) return;

        var races = new List<(GameRecord, bool)>();
        foreach (RaceEntry entry in registered)
            if (find(entry.ChildRaceId) is { } race) races.Add((race, ChildLook.BoneNamed(entry)));
        var heads = new Dictionary<string, GameRecord>(StringComparer.Ordinal);
        foreach (EyeLine line in FaceCurves.EyeLines)
            if (find(line.ChildHead) is { } head) heads[line.ChildHead] = head;

        Task.Run(() =>
        {
            try
            {
                var watch = Stopwatch.StartNew();
                SkinMaps.Files.Ahead(SkinMaps.Ahead(installRoot, races).Concat(FaceSkin.Ahead(installRoot, heads)), made =>
                {
                    if (made > 0) FaceSkin.Say(FormattableString.Invariant($"[cok] skin maps: {made} files made ahead in {watch.Elapsed.TotalSeconds:0.0} s"));
                });
            }
            catch (Exception e)
            {
                FaceSkin.Say($"[cok] skin maps: none made ahead ({e.GetType().Name}: {e.Message.ReplaceLineEndings(" ")}); each is made when a girl first needs it");
            }
        });
    }
}
