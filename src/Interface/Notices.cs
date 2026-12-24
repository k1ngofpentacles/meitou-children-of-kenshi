using Meitou.Localisation;

namespace MeitouChildrenOfKenshi;

/// <summary>
/// The messages the mod puts on the game's message line (design/interface.md 3.8): collected during the step, posted in its step 7.
/// One object for each world; that a notice of the start of the game has been told is remembered by <see cref="CokHost"/>. It
/// neither writes nor compares the saved marks: it only asks the settings whether to post. Each text is one whole message for the
/// translator, with <c>{1}</c> and <c>{2}</c>. The notices of stage 1 are here; the others come with the units that raise their events.
/// </summary>
internal sealed class Notices
{
    internal const string CameOfAge = "{1} has come of age.";

    internal const string OneFile = "Children of Kenshi: 1 file of another mod could not be used ({1}). Details are in the log.";

    internal const string SeveralFiles = "Children of Kenshi: {1} files of other mods could not be used ({2}). Details are in the log.";

    internal const string UntestedVersion = "Children of Kenshi has not been tested with Meitou {1}. If something is wrong, look in the log.";

    /// <summary>The hint of design/content.md 4.7.</summary>
    internal const string LeaderHint =
        "{1} leads the squad and is not handed over. To hand over {1} too, put someone else in first place, then come back.";

    /// <summary>The hand-over of design/content.md 4.4, row 5.</summary>
    internal const string Stays = "{1} stays: nobody else is left in your squad.";

    private const int NamedFiles = 3;

    private readonly CokWorld _world;

    // English for the log, and as the player reads it.
    private readonly List<(NoticeKind Kind, string English, string Shown)> _waiting = [];

    public Notices(CokWorld world)
    {
        _world = world;

        // Growth raises Matured also for a character it finds grown at first sight and for a grown one that something turned back
        // into a child race; "a character joining already grown raises no notice", and nobody comes of age twice. Neither has a
        // length of growth in force: only growing sets one, and it is saved.
        // Choice: this test. The cost: a child that cok-swap makes an adult before it ever grew (held, or kept a child by a mark
        // from the start) gets no notice.
        world.Events.Matured += child =>
        {
            if (child.DaysInForce > 0) Matured(world.NameOf(child.Lasting));
        };
    }

    /// <summary>Collects one message for step 7. False: the settings keep it from being shown, and it is dropped, so that a switch
    /// set on later releases no old news.</summary>
    public bool Add(NoticeKind kind, string text, params object?[] args) =>
        Collect(kind, Loc.Format(text, args), _world.Host.Tr(text, args));

    // Not named Add: a call with one argument would choose it, its message taken for the English text.
    private bool Collect(NoticeKind kind, string english, string shown)
    {
        if (!Wanted(kind, _world.Settings)) return false;

        _waiting.Add((kind, english, shown));
        return true;
    }

    /// <summary>Which setting governs a kind. A family notice needs the master and its own switch; a problem, the quest, the
    /// suspension and a mother's own squad have no switch.</summary>
    internal static bool Wanted(NoticeKind kind, SettingsSnapshot settings) => kind switch
    {
        NoticeKind.Matured => settings.EventNotices && settings.NoticeMatured,
        NoticeKind.Problem or NoticeKind.Story or NoticeKind.Suspended or NoticeKind.OwnSquad => true,

        // Loud, so that a unit of stage 2 that posts a kind cannot forget its switch.
        _ => throw new InvalidOperationException($"the notice {kind} has no rule for its switch yet"),
    };

    public bool Matured(string name) => Add(NoticeKind.Matured, CameOfAge, name);

    /// <summary>The mod is paused for this save, for this reason; the reason is a message of its own.</summary>
    public bool Suspended(string reason)
    {
        string message = SuspendedMessage(reason);
        return Collect(NoticeKind.Suspended, Loc.Format(message, reason), _world.Host.Tr(message, [_world.Host.Tr(reason, [])]));
    }

    /// <summary>Each of the three is one whole message, and the one about a newer version does not name the command.</summary>
    internal static string SuspendedMessage(string reason) => reason switch
    {
        StateReader.Newer => "Children of Kenshi is paused for this save: {1}. Update Children of Kenshi to use this save's family data.",
        CokWorld.ReadyFailed => "Children of Kenshi is paused for this save: {1}. Load or start the game again to try once more. If this stays, "
            + "cok-state restart starts afresh without this game's family data.",
        _ => "Children of Kenshi is paused for this save: {1}. To start afresh, type cok-state restart in the console.",
    };

    /// <summary>The files of other mods that could not be used, named as the player finds them.</summary>
    public bool Unusable(IReadOnlyList<string> files) => files.Count == 1
        ? Add(NoticeKind.Problem, OneFile, files[0])
        : Add(NoticeKind.Problem, SeveralFiles, files.Count,
            string.Join(", ", files.Take(NamedFiles)) + (files.Count > NamedFiles ? " ..." : ""));

    public bool Untested(string version) => Add(NoticeKind.Problem, UntestedVersion, version);

    /// <summary>
    /// The files the notice names and counts: every file of another mod with a fault that stops something (design/registry.md 4.6),
    /// each once. A fault that stops only births does not count while nothing is born (V111).
    /// Choice: in the order of the registry's lists, the faults of files before those against the game's data, and by the file's
    /// name alone; the log names the mod too.
    /// </summary>
    internal static IReadOnlyList<string> UnusableFiles(RaceRegistry races, int stage) =>
    [
        .. races.FileProblems.Concat(races.DataProblems)
            .Where(problem => problem.Stops && !problem.Origin.Builtin && (!problem.FromStage2 || stage >= 2))
            .Select(static problem => problem.Origin).Distinct().Select(static origin => origin.File),
    ];

    /// <summary>Takes back what waits of a kind: it would now be false.</summary>
    public void Withdraw(NoticeKind kind) => _waiting.RemoveAll(notice => notice.Kind == kind);

    /// <summary>Step 7: everything collected goes to the message line, each with its log line.</summary>
    public void Post(Action<string> post)
    {
        CokHost host = _world.Host;
        if (!host.StartNoticesTold)
        {
            // Once per start of the game, in the step of its first world: files read again later bring no notice.
            host.StartNoticesTold = true;
            if (UnusableFiles(host.Races, host.Stage) is { Count: > 0 } files) Unusable(files);
            if (host.UntestedEngine is { } version) Untested(version);
        }

        if (_waiting.Count == 0) return;

        // Emptied first: a post that throws is not met again at every tick.
        (NoticeKind Kind, string English, string Shown)[] due = [.. _waiting];
        _waiting.Clear();
        foreach ((NoticeKind kind, string english, string shown) in due)
        {
            // Choice: once for each kind and run of the game, as the guard's "first notice: originals enabled".
            if (host.NoticeKindsTold.Add(kind)) host.Log($"first notice: {kind}");
            host.Log($"notice {kind}: {english.ReplaceLineEndings(" ")}");
            post(shown);
        }
    }
}
