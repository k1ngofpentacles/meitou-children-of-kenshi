using System.Globalization;
using Meitou.Localisation;

namespace MeitouChildrenOfKenshi;

/// <summary>
/// The messages the mod puts on the game's message line (design/interface.md 3.8): collected during the step, posted in its step 7.
/// One object for each world; that a notice of the start of the game has been told is remembered by <see cref="CokHost"/>. It
/// neither writes nor compares the saved marks: it only asks the settings whether to post. Each text is one whole message for the
/// translator, with <c>{1}</c> and <c>{2}</c>. It hears of what happened from <see cref="CokEvents"/>, never from the rules.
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

    /// <summary>What holds one who was to leave with the recruiter (answer 244, "Tell me, keep waiting"): three whole messages, for the
    /// translator.</summary>
    internal const string WaitsInBed = "{1} is lying in a bed and cannot leave with the recruiter yet. {1} leaves as soon as that is over.";

    internal const string WaitsLockedUp = "{1} is locked up and cannot leave with the recruiter yet. {1} leaves as soon as that is over.";

    internal const string WaitsCarried = "{1} is being carried and cannot leave with the recruiter yet. {1} leaves as soon as that is over.";

    internal const string Expecting = "{1} is expecting a child.";

    internal const string ExpectingBy = "{1} and {2} are expecting a child.";

    internal const string LostChild = "{1} has lost the child she was carrying.";

    /// <summary>The two causes of a stillbirth (answers 196 and 197).</summary>
    internal const string StillbornNoRoom = "{1}'s child was stillborn: your faction had no room for it.";

    internal const string StillbornNoGround = "{1}'s child was stillborn: there was no ground to bear it on.";

    internal const string Girl = "{1} has given birth to a girl, {2}.";

    internal const string Boy = "{1} has given birth to a boy, {2}.";

    /// <summary>The three of a woman who had left the player, under the same switches (design/conception.md 3.13; V201, point 8).</summary>
    internal const string LostChildOutside = "{1}, who left you, has lost the child she was carrying.";

    internal const string GirlOutside = "{1}, who left you, has given birth to a girl, {2}.";

    internal const string BoyOutside = "{1}, who left you, has given birth to a boy, {2}.";

    /// <summary>An infant has turned 3, where the player's people are or in strangers' hands (answer 203); each once more for a mother who got
    /// a squad of her own by it (answer 126).</summary>
    internal const string WalksNow = "{1} can walk now and has joined {2}.";

    internal const string WalksNowOwnSquad = "{1} can walk now and has joined {2}. {3} now leads her own squad: the old one was full.";

    internal const string InCaptivity = "{1} has turned 3 in captivity.";

    internal const string InCaptivityOwnSquad = "{1} has turned 3 in captivity. {2} now leads her own squad: the old one was full.";

    internal const string LeadsOwnSquad = "{1} now leads her own squad: the old one was full.";

    /// <summary>The mother is <c>{1}</c>, the infant <c>{2}</c>.</summary>
    internal const string InfantDead = "{2}, the child of {1}, is dead.";

    /// <summary>A death of old age (answer 504): the name, the whole years and the cause, which is a message of its own.</summary>
    internal const string OldAge = "{1} has died at the age of {2}: {3}.";

    internal const string NoRoomSoon = "{1} is due in {2} days, and your faction has no room for the child. Without room it will be lost.";

    internal const string NoRoomNow = "{1} is due, and your faction has no room for the child. Without room it will be lost.";

    internal const string ChildhoodOver = "{1}'s Early Childhood is over.";

    internal const string Fertile = "{1} is fertile for the next {2} days.";

    internal const string TryingForChild = "{1} and {2} are trying for a child.";

    internal const string BirthRefused =
        "{1} is due, but the game refuses to make her child. The birth is tried again until it works. Details are in the log.";

    private const int NamedFiles = 3;

    private readonly CokWorld _world;

    // English for the log, and as the player reads it.
    private readonly List<(NoticeKind Kind, string English, string Shown)> _waiting = [];

    public Notices(CokWorld world)
    {
        _world = world;
        CokEvents events = world.Events;

        // Growth raises Matured also for a character it finds grown at first sight and for a grown one that something turned back
        // into a child race; "a character joining already grown raises no notice", and nobody comes of age twice. Neither has a
        // length of growth in force: only growing sets one, and it is saved.
        // Choice: this test. The cost: a child that cok-swap makes an adult before it ever grew (held, or kept a child by a mark
        // from the start) gets no notice.
        // And none for a stranger (design/npc.md 4.8): the player does not know the names of a town's children. The world has its NpcChildren by the time
        // anybody comes of age.
        events.Matured += child =>
        {
            if (child.DaysInForce > 0 && !world.NpcChildren.IsStranger(child)) Matured(world.NameOf(child.Lasting));
        };

        // Of anybody else who is not the player's nothing is told, but for what comes with the mark "outside" (design/conception.md 3.13).
        events.Conceived += (woman, father, _) =>
        {
            if (Ours(woman)) Conceived(world.NameOf(woman), world.People.Find(father) is { } person ? world.People.NameOf(person) : null);
        };
        events.PregnancyEnded += (woman, _, end, outside) =>
        {
            // Of one who had left the loss alone is told: her death and her being gone have no notice, as her death has none at home (V201, point 8).
            if (!outside && !Ours(woman)) return;

            if (end == PregnancyEnd.Miscarriage) Miscarried(world.NameOf(woman), outside);
            else if (end == PregnancyEnd.Stillbirth) Stillborn(world.NameOf(woman), world.Women[woman].StillbornFor);
        };
        events.Born += (child, woman, _, outside) =>
        {
            // Without a person the lineage has failed, which has its line in the log, and the sex is not known.
            if ((outside || Ours(woman)) && world.People.Find(child) is { Female: { } girl }) Born(world.NameOf(woman), world.NameOf(child), girl, outside);
        };
        events.BirthHeldUp += (woman, reason) =>
        {
            if (!Ours(woman)) return;

            if (reason == Waiting.Place) Refused(world.NameOf(woman));
            else if (world.Women[woman].Pregnancy is { } pregnancy) BirthWaits(world.NameOf(woman), pregnancy.DueDay - world.Clock.Day);
        };
        events.WindowOpened += (woman, days) =>
        {
            if (Ours(woman)) WindowOpened(world.NameOf(woman), days);
        };
        events.TryingStarted += (woman, man) =>
        {
            if (Ours(woman)) Trying(world.NameOf(woman), world.NameOf(man));
        };
        events.Joined += child =>
        {
            if (Ours(child.Lasting)) Joined(child.Lasting, carried: child.InfantDay is not null);
        };
        events.Died += lasting =>
        {
            // Choice: an infant whose body has left the world before its death was handled counts as nobody's, because whose it was cannot
            // be asked any more; the game's own line has told of it.
            if (world.Children.GetValueOrDefault(lasting) is { Phase: Phase.Infant } && Ours(lasting)) InfantDied(lasting);
        };
        events.Released += child =>
        {
            if (Ours(child.Lasting)) Released(world.NameOf(child.Lasting));
        };
    }

    private bool Ours(long lasting) => _world.People.WithPlayer(PersonId.Of(lasting));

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

    /// <summary>Which setting governs a kind. A family notice needs the master and its own switch, and one about pregnancies and births the
    /// family features too (answer 108); those about her fertility go with what the panel shows of it (answer 109). A problem, the quest,
    /// the suspension and a mother's own squad have no switch.</summary>
    internal static bool Wanted(NoticeKind kind, SettingsSnapshot settings) => kind switch
    {
        NoticeKind.Matured => settings.EventNotices && settings.NoticeMatured,
        NoticeKind.Conceived => settings.EventNotices && settings.FamilyFeatures && settings.NoticeConceived,
        NoticeKind.Miscarried or NoticeKind.Stillbirth => settings.EventNotices && settings.FamilyFeatures && settings.NoticeMiscarried,
        NoticeKind.BornGirl or NoticeKind.BornBoy => settings.EventNotices && settings.FamilyFeatures && settings.NoticeBorn,
        NoticeKind.BirthWaits => settings.EventNotices && settings.FamilyFeatures && settings.NoticeBirthWaits,
        NoticeKind.WindowOpened or NoticeKind.Trying => settings.EventNotices && settings.FamilyFeatures && settings.ShowFertility,
        NoticeKind.Joined => settings.EventNotices && settings.NoticeJoined,
        NoticeKind.InfantDied => settings.EventNotices && settings.NoticeInfantDied,
        NoticeKind.Released => settings.EventNotices && settings.NoticeReleased,
        NoticeKind.DiedOfAge or NoticeKind.Problem or NoticeKind.Story or NoticeKind.Suspended or NoticeKind.OwnSquad => true,

        // Loud, so that whoever adds a kind cannot forget its switch.
        _ => throw new InvalidOperationException($"the notice {kind} has no rule for its switch"),
    };

    public bool Matured(string name) => Add(NoticeKind.Matured, CameOfAge, name);

    /// <param name="him">Null or empty: nobody knows the father, or his name.</param>
    public bool Conceived(string her, string? him) =>
        string.IsNullOrEmpty(him) ? Add(NoticeKind.Conceived, Expecting, her) : Add(NoticeKind.Conceived, ExpectingBy, her, him);

    /// <param name="outside">She had left the player.</param>
    public bool Miscarried(string her, bool outside = false) => Add(NoticeKind.Miscarried, outside ? LostChildOutside : LostChild, her);

    public bool Stillborn(string her, Waiting cause) => Add(NoticeKind.Stillbirth, cause == Waiting.Faction ? StillbornNoRoom : StillbornNoGround, her);

    /// <param name="outside">She had left the player.</param>
    public bool Born(string her, string child, bool girl, bool outside = false) =>
        girl ? Add(NoticeKind.BornGirl, outside ? GirlOutside : Girl, her, child) : Add(NoticeKind.BornBoy, outside ? BoyOutside : Boy, her, child);

    /// <summary>The warning before a stillbirth, so many days before she is due; 0 or less: she is due.</summary>
    public bool BirthWaits(string her, double days) => days > 0 ? Add(NoticeKind.BirthWaits, NoRoomSoon, her, Tenth(days)) : Add(NoticeKind.BirthWaits, NoRoomNow, her);

    public bool Refused(string her) => Add(NoticeKind.Problem, BirthRefused, her);

    public bool WindowOpened(string her, double days) => Add(NoticeKind.WindowOpened, Fertile, her, Tenth(days));

    public bool Trying(string her, string him) => Add(NoticeKind.Trying, TryingForChild, her, him);

    public bool Released(string child) => Add(NoticeKind.Released, ChildhoodOver, child);

    public bool OwnSquad(string her) => Add(NoticeKind.OwnSquad, LeadsOwnSquad, her);

    /// <summary>
    /// A child stands in a squad: the notice about it, which says too that its mother got a squad of her own by it. Where that notice does
    /// not come, because it is switched off or because the child never was an infant, the squad has one of its own (answer 126), so it is
    /// always told and never twice.
    /// </summary>
    /// <param name="carried">It was an infant until now. A newborn that joins at its birth has its birth's notice.</param>
    public bool Joined(long child, bool carried)
    {
        Person? mother = MotherOf(child);
        string? leads = mother?.Id.Lasting is long hers && _world.Women.GetValueOrDefault(hers) is { OwnSquad: true } ? _world.People.NameOf(mother) : null;
        if (carried)
        {
            string name = _world.NameOf(child);
            (string squad, bool captive) = _world.Eligibility.Standing(child);
            bool told = captive
                ? leads is null ? Add(NoticeKind.Joined, InCaptivity, name) : Add(NoticeKind.Joined, InCaptivityOwnSquad, name, leads)
                : leads is null ? Add(NoticeKind.Joined, WalksNow, name, squad) : Add(NoticeKind.Joined, WalksNowOwnSquad, name, squad, leads);
            if (told) return true;
        }

        return leads is not null && OwnSquad(leads);
    }

    /// <summary>One whose mother is not on record has the game's own line alone.</summary>
    public bool InfantDied(long infant) =>
        MotherOf(infant) is { } mother && _world.People.NameOf(mother) is { Length: > 0 } hers && Add(NoticeKind.InfantDied, InfantDead, hers, _world.NameOf(infant));

    /// <summary>Always shown: a person of the player's is gone, and the game's own line names no cause.</summary>
    public bool DiedOfAge(string name, Aged person)
    {
        string years = Whole(person.Years), cause = PanelRows.CauseText(person.Cause);
        return Collect(NoticeKind.DiedOfAge, Loc.Format(OldAge, name, years, cause), _world.Host.Tr(OldAge, [name, years, _world.Host.Tr(cause, [])]));
    }

    private static string Whole(double years) => Math.Floor(years).ToString("F0", CultureInfo.InvariantCulture);

    private Person? MotherOf(long child) => _world.People.Find(child)?.Mother is { } mother ? _world.People.Find(mother) : null;

    /// <summary>C's <c>%.1f</c>, as the panel has the days.</summary>
    private static string Tenth(double days) => days.ToString("F1", CultureInfo.InvariantCulture);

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
    /// each once. A fault that stops only births, or the days in which an infant is carried, does not count while nothing is born (V111).
    /// Choice: in the order of the registry's lists, the faults of files before those against the game's data, and by the file's
    /// name alone; the log names the mod too.
    /// Choice: a race whose bodies the game cannot carry is told whatever the setting CarriedInfant says. The setting is read at a birth and
    /// by nothing else, and that switching it off brings no such message (design/interface.md 3.5) holds by itself: the entry is a race's.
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
