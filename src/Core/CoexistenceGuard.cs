using System.Reflection;
using Meitou.Content;
using Meitou.Modding;

namespace MeitouChildrenOfKenshi;

/// <summary>
/// Looks for the original mods and for the old patch beside this one (design/data.md 7). The engine cannot refuse the originals,
/// because they have no <c>meitou.json</c>: their data is loaded twice, so the player is told. The mod runs on in every case. Made
/// once in <c>Mod.Initialize</c>, outside any world.
/// </summary>
internal sealed class CoexistenceGuard
{
    private const string Main = "ChildrenOfKenshi", Bloodlines = "ChildrenOfKenshi_Bloodlines", Patch = "MeitouBloodlinesPatch",
        OwnFile = "MeitouChildrenOfKenshi.mod";

    private static readonly string[] Originals = [Main, Bloodlines];

    private readonly HashSet<string> _below = new(StringComparer.Ordinal);
    private readonly bool _installedKnown;
    private bool _shown;

    public CoexistenceGuard(ModContext context) : this(context.Data.Files, Installed)
    {
    }

    /// <param name="files">The data files applied, in load order: what was really loaded, whatever list the game was started with.</param>
    /// <param name="installed">The names of the mods on disk, null when the Kenshi folder is not found. It may throw.</param>
    internal CoexistenceGuard(IReadOnlyList<string> files, Func<IEnumerable<string>?> installed)
    {
        int own = IndexOf(files, OwnFile);
        (string Name, int At)[] enabled = [.. Originals.Select(name => (name, IndexOf(files, name + ".mod"))).Where(static o => o.Item2 >= 0).OrderBy(static o => o.Item2)];
        EnabledOriginals = [.. enabled.Select(static o => o.Name)];
        _below.UnionWith(enabled.Where(o => o.At > own).Select(static o => o.Name));
        PatchEnabled = IndexOf(files, Patch + ".mod") >= 0;

        string[]? onDisk = null;
        try
        {
            onDisk = installed()?.ToArray();
        }
        catch (Exception)
        {
            // An installed original does no harm: when the folders cannot be read, only its line is missing (7.2, item 3).
        }

        _installedKnown = onDisk is not null;
        // Choice: only the originals get a "found:" line; the old patch, installed and not enabled, gets none. design/data.md 7.1 E
        // speaks of "an original", 7.3 of "one line per mod found".
        IdleOriginals = [.. Originals.Where(name => !EnabledOriginals.Contains(name) && onDisk?.Contains(name, StringComparer.OrdinalIgnoreCase) == true)];
    }

    /// <summary>The enabled originals by name, in load order.</summary>
    public IReadOnlyList<string> EnabledOriginals { get; }

    /// <summary>The originals that are installed and not enabled.</summary>
    public IReadOnlyList<string> IdleOriginals { get; }

    public bool PatchEnabled { get; }

    /// <summary>The last part of the <c>loaded:</c> line (7.3).</summary>
    public string Summary => EnabledOriginals.Count > 0 ? "ENABLED"
        : !_installedKnown ? "not enabled"
        : IdleOriginals.Count > 0 ? "installed, not enabled"
        : "none";

    /// <summary>The notice in English, one whole sentence for each case so that a translator never gets a glued name; null when no
    /// original is enabled.</summary>
    internal string? NoticeText => (EnabledOriginals.Contains(Main), EnabledOriginals.Contains(Bloodlines)) switch
    {
        (true, true) => "MeitouChildrenOfKenshi replaces Children of Kenshi and Children of Kenshi: Bloodlines. Turn both off in the launcher and restart.",
        (true, false) => "MeitouChildrenOfKenshi replaces Children of Kenshi: turn the original off in the launcher and restart.",
        (false, true) => "MeitouChildrenOfKenshi replaces Children of Kenshi: Bloodlines. Turn the original off in the launcher and restart.",
        _ => null,
    };

    /// <summary>Writes the log lines, and registers the notice if one is due. Frame callbacks do not run over the title screen, so it
    /// comes when the first world is shown, once per run of the game.</summary>
    public void Report(ModContext context)
    {
        WriteLines(context.Log, context.LogError);
        if (NoticeText is null) return;

        context.AddFrame(frame =>
        {
            if (TakeNotice(context.Log) is { } text) frame.Notify(context.Tr(text), error: true);
        });
    }

    /// <summary>One line per mod found; what the player should change goes to the error output.</summary>
    internal void WriteLines(Action<string> log, Action<string> logError)
    {
        foreach (string name in EnabledOriginals)
        {
            logError(_below.Contains(name)
                ? $"[cok] conflict: {name}.mod is enabled below this mod; its data overrides this mod's fixes. Turn it off in the launcher; it may stay installed."
                : $"[cok] conflict: {name}.mod is enabled above this mod; its data is loaded twice. Turn it off in the launcher; it may stay installed.");
        }

        if (PatchEnabled) logError($"[cok] conflict: {Patch} is enabled; the game refused it because this mod replaces it. Turn it off in the launcher.");
        foreach (string name in IdleOriginals) log($"[cok] found: {name}.mod is installed but not enabled; that is fine.");
    }

    /// <summary>The notice the first time it is asked for, with its log line; null ever after.</summary>
    internal string? TakeNotice(Action<string> log)
    {
        if (_shown || NoticeText is not { } text) return null;

        _shown = true;
        log("[cok] first notice: originals enabled");
        return text;
    }

    private static int IndexOf(IReadOnlyList<string> files, string file)
    {
        for (int i = 0; i < files.Count; i++)
        {
            if (string.Equals(files[i], file, StringComparison.OrdinalIgnoreCase)) return i;
        }

        return -1;
    }

    private static IEnumerable<string>? Installed() =>
        GameInstall.Locate() is { } install ? ModList.Discover(install).Select(static mod => mod.Name) : null;
}

/// <summary>The version of the running Meitou, held against the one the mod was tested with (design/data.md 6).</summary>
internal static class RunningEngine
{
    /// <summary>The build's git tag; null for a build without one. The engine's own class that reads it is internal.</summary>
    internal static string? Tag => typeof(ModContext).Assembly.GetCustomAttributes<AssemblyMetadataAttribute>()
        .FirstOrDefault(static a => a.Key == "GitTag")?.Value;

    /// <summary>The version as the <c>loaded:</c> line names it.
    /// Choice: "untagged" for a build without a tag, the engine's own word, and a tag that is no version as it stands; 7.3 says
    /// only "Meitou &lt;version&gt;".</summary>
    internal static string Shown(string? tag) => CodeModVersion.OfTag(tag)?.ToString() ?? tag ?? "untagged";

    /// <summary>The running version when it is newer than <paramref name="tested"/>, with its log line; else null, and no line.</summary>
    internal static string? Untested(string? tag, string tested, Action<string> logError)
    {
        if (CodeModVersion.OfTag(tag) is not { } running || CodeModVersion.ParseOrNull(tested) is not { } known || running.CompareTo(known) <= 0) return null;

        logError($"[cok] untested engine: {running} (tested with {tested})");
        return running.ToString();
    }
}
