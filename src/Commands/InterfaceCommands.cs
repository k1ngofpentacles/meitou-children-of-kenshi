using System.Globalization;

namespace MeitouChildrenOfKenshi;

/// <summary>
/// The interface area's commands (design/interface.md 6.1), each with its part: so far <c>cok-set</c>, <c>cok-settings</c>,
/// <c>cok-lists</c> and <c>cok-config-import</c>, which read and change only what belongs to the run of the game and so act in a
/// world that was never told ready, and <c>cok-voice</c> and <c>cok-notice-test</c>, which need the world.
/// </summary>
internal static class InterfaceCommands
{
    private static readonly Func<IReadOnlyList<string>, bool> NoWorld = static _ => false;

    internal static void Add(CommandTable table)
    {
        table.Add(new CommandSpec("cok-set", "cok-set <Property or original key> <value>|page",
            "changes a setting until the game is closed, without touching the saved ones; page brings the page's value back. "
            + "HoldDays, MotherKnockoutSeconds, NewbornKnockoutSeconds and BirthBlood always, every other name after cok-test on",
            CommandClass.P, Set)
        {
            // The four that stand for SetHoldDays and SetBirthEffects are never locked (V11); every other setting is a test's.
            // Choice: a name that is no setting is not locked either, so that a mistyped name answers "no setting" and not that the
            // test commands are off.
            ClassOf = static words => words.Count > 0 && SettingsSnapshot.Find(words[0]) is { AlwaysUsable: false } ? CommandClass.T : CommandClass.P,
            NeedsWorld = NoWorld,
        });

        table.Add(new CommandSpec("cok-settings", "cok-settings", "every setting and list as the rules see it, and which values are typed",
            CommandClass.P, Settings)
        {
            NeedsWorld = NoWorld,
        });

        table.Add(new CommandSpec("cok-lists", "cok-lists <file>",
            "reads another list file in place of lists.txt, for a test; its lists hold until lists.txt is next read",
            CommandClass.T, Lists)
        {
            NeedsWorld = NoWorld,
        });

        table.Add(new CommandSpec("cok-config-import", "cok-config-import <folder>",
            "reads the originals' settings file in that folder, for a test; its values hold until the game is closed and nothing is saved",
            CommandClass.T, ImportConfig)
        {
            NeedsWorld = NoWorld,
        });

        table.Add(new CommandSpec("cok-voice", "cok-voice <who>",
            "whether a character would cry out when hit or, as a young child, make no sound; plays nothing", CommandClass.R, Voice));

        table.Add(new CommandSpec("cok-notice-test", "cok-notice-test Matured|Story <who> | Suspended | Problem file|version",
            "posts a notice as if its event had come; it sets no mark", CommandClass.T, NoticeTest));
    }

    private static void Set(CommandCall call)
    {
        string name = call.Word(0);
        string word = call.Word(1);

        // Choice: more words than the two are the usage error; no value of a setting has a blank in it.
        if (call.Count > 2) call.Fail("usage: " + call.Spec?.Usage);

        // Choice: the error's text.
        SettingInfo info = SettingsSnapshot.Find(name) ?? throw new CommandError($"no setting '{name}'");
        SettingsStore store = call.Host.Settings;
        if (word == "page")
        {
            // Choice: without an entry the answer is the same line; V76 d gives no other for a property nobody typed.
            object back = store.End(info);
            call.World.TakeSettings();
            call.Line($"set {info.Property} = {Show(info, back)} (page)");
            return;
        }

        // Limited to the range and moved to the step as the page's own box does it ("cok-set has the same range").
        // Choice: a number outside the range is limited, not refused; the answer shows the value in force.
        object value = store.Lay(info, SettingsSnapshot.Convert(info, Read(call, info, word)));

        // The step has taken its snapshot before the commands: the world takes the new one now, so the rules of this very step see
        // the typed value (design/tests.md, settings-growth: "acts in the same step").
        call.World.TakeSettings();
        call.Line($"set {info.Property} = {Show(info, value)}");
    }

    /// <summary>The typed word as a value Convert takes: a switch as on or off, a choice by its name, a number that is finite.</summary>
    private static object Read(CommandCall call, SettingInfo info, string word)
    {
        switch (info.Kind)
        {
            case SettingKind.Switch:
                // Choice: on and off, as V76 d writes them, and true and false, as the engine's saved settings and most of the
                // originals' config keys write a switch. 1 and 0, which the originals also take for bloodlineTab, are refused here.
                return word switch
                {
                    "on" or "true" => true,
                    "off" or "false" => false,
                    _ => throw new CommandError($"'{word}' is not on or off"),
                };
            case SettingKind.Choice:
                string[] names = Enum.GetNames(info.Default.GetType());
                return names.Contains(word) ? word : throw new CommandError($"'{word}' is not one of {string.Join(", ", names)}");
            default:
                // Number refuses NaN and infinity: Math.Clamp would hand NaN on into the snapshot.
                return call.Number(1);
        }
    }

    /// <summary><c>cok-lists &lt;file&gt;</c>: the file's log lines are the answer, the last being <c>lists: &lt;n&gt; read, &lt;n&gt;
    /// refused</c>. A file that cannot be read is the error line, and the lists stay as they are.</summary>
    private static void Lists(CommandCall call)
    {
        call.Word(0);
        string path = call.Rest(0);

        // Whether the file was read is told by the reading and never by a line's text, which can hold any heading of the file.
        var said = new List<string>();
        if (call.Host.Lists.Read(path, said.Add) is null) call.Fail(string.Join(' ', said));
        foreach (string line in said) call.Line(line);

        // The step has taken its snapshot before the commands: the world takes the new one now, as after cok-set.
        call.World.TakeSettings();
    }

    /// <summary><c>cok-config-import &lt;folder&gt;</c>: the import's lines are the answer. A file that is missing or cannot be used is
    /// a line of the import and not the error line (design/tests.md 3.8).</summary>
    private static void ImportConfig(CommandCall call)
    {
        call.Word(0);
        call.Host.Config.ReadFolder(call.Rest(0), call.Line);
        call.World.TakeSettings();
    }

    /// <summary>
    /// <c>cok-voice</c>: the answer comes from the view the last step left, which is what the sound hook would read.
    /// Choice: in a pause a setting typed just before is therefore seen after the next step, as it would be by a blow.
    /// </summary>
    private static void Voice(CommandCall call)
    {
        CommandTarget who = call.Who(0);
        if (call.World.Growth.Engine?.Body(who.Id) is not { } body) throw new CommandError($"{who.Label} is not in the world");

        bool silent = call.Host.Voice.Silent(call.World.View?.Voices, body.RaceId, who.Id);
        string age = who.Lasting is long lasting && call.World.Children.TryGetValue(lasting, out Child? child)
            ? child.Model.Age.ToString("F4", CultureInfo.InvariantCulture)
            : "none";
        call.Line($"voice {who.Name}: {(silent ? "silent" : "heard")}, race {(body.RaceId.Length > 0 ? body.RaceId : "none")}, age {age}, limit {call.World.Settings.SilentUntilAge}");
    }

    /// <summary><c>cok-notice-test</c>: the answer is the event line <c>notice &lt;kind&gt;: &lt;text&gt;</c>, written when the notice is
    /// posted, in step 7 of the next tick; in a pause that waits for the game to go on.</summary>
    private static void NoticeTest(CommandCall call)
    {
        Notices notices = call.World.Notices;
        string kind = call.Word(0);
        bool wanted;
        switch (kind)
        {
            case nameof(NoticeKind.Matured):
                wanted = notices.Matured(call.Who(1).Name);
                break;
            case nameof(NoticeKind.Story):
                // Choice: of the quest's texts the hint about a leader, because it names a character.
                wanted = notices.Add(NoticeKind.Story, Notices.LeaderHint, call.Who(1).Name);
                break;
            case nameof(NoticeKind.Suspended):
                // Choice: this world's own reason, or that of damaged data; the notice names no character, so it asks for none.
                wanted = notices.Suspended(call.World.Suspended ?? StateReader.Damaged);
                break;
            case nameof(NoticeKind.Problem) when call.Word(1) == "file":
                // Choice: the files the start would name, or a made-up name when every file is good.
                wanted = notices.Unusable(Notices.UnusableFiles(call.Host.Races, call.Host.Stage) is { Count: > 0 } files ? files : ["CKRace_Example.lua"]);
                break;
            case nameof(NoticeKind.Problem) when call.Word(1) == "version":
                wanted = notices.Untested(call.Host.UntestedEngine ?? RunningEngine.Shown(RunningEngine.Tag));
                break;
            case nameof(NoticeKind.Problem):
                throw new CommandError("usage: " + call.Spec?.Usage);
            default:
                throw new CommandError($"no notice '{kind}' in this build");
        }

        // Choice: a notice that its switches keep back gets a line, so that the command never seems to have done nothing.
        if (!wanted) call.Line($"notice-test {kind}: not posted, its switch is off");
    }

    private static void Settings(CommandCall call)
    {
        // "As the rules see it": the snapshot this world has taken. A world that was never told ready takes none and no rule runs
        // in it, so there it is the one a world would take.
        SettingsStore store = call.Host.Settings;
        SettingsSnapshot now = call.World.ReadyTold ? call.World.Settings : store.Current;
        foreach (SettingInfo info in SettingsSnapshot.All) call.Line($"setting {info.Property} = {Show(info, info.Get(now))}");

        IReadOnlyList<string> typed = store.Typed;
        if (typed.Count > 0) call.Line("typed: " + string.Join(", ", typed));

        // Choice: the four lists of the originals under the headings of lists.txt, then the player's own list of single characters,
        // which counts as shipped while it is empty. The newborn hair styles have another shape and come with their stage.
        List("hourly chance", now.HourlyChance.Length, now.HourlyChanceShipped);
        List("fertile window lines", now.FertilityLines.Length, now.FertilityLinesShipped);
        List("conception lines", now.ConceptionLines.Length, now.ConceptionLinesShipped);
        List("test conception lines", now.ExplicitLines.Length, now.ExplicitLinesShipped);
        List("growth pace", now.GrowthPace.Count, now.GrowthPace.IsEmpty);

        void List(string heading, int count, bool shipped) => call.Line($"list {heading}: {count} entries, {(shipped ? "shipped" : "own")}");
    }

    /// <summary>A value as an answer line writes it.
    /// Choice: a number with four places (design/tests.md 3: "Decimals are printed with four places unless the format says
    /// otherwise"), a whole number as it is, a switch as on or off, a choice by its name.</summary>
    internal static string Show(SettingInfo info, object value) => info.Kind switch
    {
        SettingKind.Number => ((double)value).ToString("F4", CultureInfo.InvariantCulture),
        SettingKind.Whole => ((int)value).ToString(CultureInfo.InvariantCulture),
        SettingKind.Switch => (bool)value ? "on" : "off",
        _ => value.ToString() ?? "",
    };
}
