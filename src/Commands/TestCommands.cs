using System.Globalization;
using Meitou.Simulation;

namespace MeitouChildrenOfKenshi;

/// <summary>
/// The core's commands of design/tests.md 3.2 and <c>cok-hook-fail</c> of 3.8. Of the others of 3.2, <c>cok-stat</c> is in
/// <c>GrowthCommands</c> and <c>cok-limb</c> in <c>LimbCommands</c>. <c>cok-body</c>, <c>cok-colours</c> and <c>cok-head</c> write a
/// look through the mod's own writer, so the mod does not take them for a player's edit; <c>cok-edit</c> goes the way of the game's
/// editor, so the mod does.
/// </summary>
internal static class TestCommands
{
    /// <summary>The guarded internals a test can treat as missing (design/tests.md 3.8; _consistency.md 11.1 item 9, which drops
    /// <c>record</c> and <c>lua</c>).</summary>
    private static readonly string[] Hooks = ["stats", "voice", "bones", "bulges", "hold", "maps", "editor", "editor-rows", "skin", AgeHair.HookName, OldHair.HookName, Stoop.HookName, "christmas", "rejoin", Cradle.HookName, InfantDanger.HookName, InfantDanger.GuardHook, WayBack.HookName, OneArm.HookName, StoryCages.HookName, WreckageDoors.HookName];

    private static readonly string[] TraceAreas = ["growth", "dice", "import", "npc"];

    private static readonly Func<IReadOnlyList<string>, bool> NoWorld = static _ => false;

    private static readonly Func<IReadOnlyList<string>, CommandStep> InStep4 = static _ => CommandStep.Step4;

    /// <summary>The value that takes a slider out of the record (<c>cok-body</c>).</summary>
    private const string TakeOut = "-";

    internal static void Add(CommandTable table)
    {
        table.Add(new CommandSpec("cok-help", "cok-help", "every command of Children of Kenshi with what it does", CommandClass.R, call =>
        {
            foreach (CommandSpec spec in call.Host.Commands.Specs)
                call.Line($"{spec.Usage}: {spec.Help}{(spec.Class == CommandClass.T && !call.Host.TestOn ? " (test)" : "")}");
        })
        {
            NeedsWorld = NoWorld,
        });

        table.Add(new CommandSpec("cok-test", "cok-test on|off", "unlocks or locks the test commands, until the game is closed", CommandClass.P, call =>
        {
            call.Host.TestOn = OnOff(call, 0);

            // A hook that runs on the engine's threads cannot read the host: under the test lock a painted map that is lacking is
            // made inside the build that asks for it (SkinMaps.InPlace says why).
            SkinMaps.InPlace = call.Host.TestOn;
            call.Line(call.Host.TestOn ? "test commands on" : "test commands off");
        })
        {
            NeedsWorld = NoWorld,
        });

        SelfCheck.AddCommand(table);
        table.Add(new CommandSpec("cok-perf", "cok-perf start [<ticks>] | cok-perf report",
            "measures what the mod's step costs per tick, and reports it", CommandClass.R, PerfCommand));

        table.Add(new CommandSpec("cok-trace", "cok-trace growth|dice|import|npc on|off", "switches the per-event log lines of that area",
            CommandClass.R, call =>
            {
                string area = call.Word(0);
                if (!TraceAreas.Contains(area)) call.Fail($"no trace area '{area}' (areas: {string.Join(", ", TraceAreas)})");

                bool on = OnOff(call, 1);
                if (on) call.Host.Trace.Add(area);
                else call.Host.Trace.Remove(area);

                // Choice: the answer's text; design/tests.md 3.2 gives none.
                call.Line($"trace {area} {(on ? "on" : "off")}");
            })
        {
            NeedsWorld = NoWorld,
        });

        table.Add(new CommandSpec("cok-throw", "cok-throw <part>|ready|skin-variant|skin-mask|birth-spawn|birth-ground|infant-begin",
            "the next run of that part of the step throws once (" + string.Join(", ", Perf.PartNames.Take((int)StepPart.Observers))
            + "); ready: the next start of a world; skin-variant, skin-mask: the next file of that kind of the face skin cannot be made; "
            + "birth-spawn: the next child is not made; birth-ground: the next search for ground at a birth finds none; "
            + "infant-begin: the next infant is not begun at its birth, given twice not in the second try either", CommandClass.T, Throw)
        {
            // The request for the next Ready is kept by the host, because that Ready belongs to a world that does not exist yet.
            NeedsWorld = static words => words.Count == 0 || words[0] != "ready",
        });

        table.Add(new CommandSpec("cok-hours", "cok-hours", "the game's hours, the mod's day and the days a test added", CommandClass.R, call =>
            call.Line(string.Create(CultureInfo.InvariantCulture,
                $"hours game={Hours(call):F4} clock={call.World.Clock.Day:F4} offset={call.World.Clock.TestOffsetDays:F4}"))));

        table.Add(new CommandSpec("cok-clock", "cok-clock <days>", "moves the mod's clock by that many game days", CommandClass.T, call =>
        {
            // The mod's own number: it acts at once, and every rule sees the new day in the next step (design/tests.md 2.6, rule 3).
            call.World.Clock.TestOffsetDays += call.Number(0);
            call.World.Clock.Set(Hours(call));
            call.World.Touch();
            call.Line(string.Create(CultureInfo.InvariantCulture, $"clock day={call.World.Clock.Day:F4} offset={call.World.Clock.TestOffsetDays:F4}"));
        }));

        table.Add(new CommandSpec("cok-name", "cok-name <who> <name>", "gives a character a name, as the game's own renaming does", CommandClass.T, call =>
        {
            // One stored value of a character: it acts at once, also in a pause (design/tests.md 2.2, rule 6).
            CommandTarget who = call.WhoOfAll(0);
            call.Word(1);
            if (who.Id.IsNone) call.Fail($"{who.Label} is not in the world");

            string name = (call.Engine ?? throw new CommandError(CommandTable.NotReadyError)).Rename(who.Id, call.Rest(1))
                ?? throw new CommandError("usage: " + call.Spec?.Usage);
            call.Line($"name {who.Label} = {name}");
        }));

        // cok-dismiss and cok-recruit (design/tests.md 2.3): the engine's own orders, a dismissal taken in the next tick or paused frame, a
        // recruiting one tick later. They are what tells the mod's observer of a join or a leaving.
        table.Add(new CommandSpec("cok-dismiss", "cok-dismiss <who>", "sends the game's own order that dismisses a character from the player's faction, as the player's hand does, for a test",
            CommandClass.T, call => Order(call, "dismiss", static (engine, id) => engine.Dismiss(id))));

        table.Add(new CommandSpec("cok-recruit", "cok-recruit <who>", "has a character join the player's faction and first squad by the game's own order, one tick later, for a test",
            CommandClass.T, call => Order(call, "recruit", static (engine, id) => engine.Recruit(id), anyone: true)));

        table.Add(new CommandSpec("cok-body", "cok-body <who> <slider> [<value>|-]",
            "shows one slider of a character's look, or sets it, for a tracked child in its rule values too; - takes the slider out; for a test",
            CommandClass.T, Body)
        {
            // Choice: without a value the command only shows and acts at once, also in a pause, as cok-limb does. design/tests.md 2.2
            // names cok-body among the noted ones without that difference, which it makes for cok-head ("with a head").
            StepOf = static words => words.Count > 1 && SliderWords(words).Change ? CommandStep.Step4 : CommandStep.AtOnce,
            Check = static call => SliderOf(call),
        });

        // Choice: a command of its own. A goal comes from parents, and no command links a child to any yet; cok-key only plants what an import reads.
        table.Add(new CommandSpec("cok-goal", "cok-goal <who> <slider> <value>",
            "gives a child an inherited grown value for one slider, as a family link does: it keeps its place in the race's range; for a test",
            CommandClass.T, Goal)
        {
            StepOf = InStep4,
            Check = static call => GoalOf(call),
        });

        table.Add(new CommandSpec("cok-colours", "cok-colours <who> <h> <s> <b> <r> <g> <b2>",
            "gives a character a hair colour (hue, saturation, brightness) and a skin tone (red, green, blue), for a test", CommandClass.T, Colours)
        {
            StepOf = InStep4,
            Check = static call => ColourNumbers(call),
        });

        table.Add(new CommandSpec("cok-head", "cok-head <who> [<head id>]",
            "shows a character's head by its record id, or gives it another one that its race lists, for a test", CommandClass.T, Head)
        {
            StepOf = static words => words.Count > 1 ? CommandStep.Step4 : CommandStep.AtOnce,
        });

        table.Add(new CommandSpec("cok-edit", "cok-edit <who> [<seed>]",
            "changes a character's look as RANDOMISE ALL and CONFIRM in the game's character editor do, for a test", CommandClass.T, Edit)
        {
            StepOf = InStep4,
            Check = static call => Seed(call),
        });

        table.Add(new CommandSpec("cok-hook-fail", "cok-hook-fail <name>",
            "treats one guarded engine internal as missing until the game is closed: " + string.Join(", ", Hooks), CommandClass.T, call =>
            {
                string name = call.Word(0);
                if (!Hooks.Contains(name)) call.Fail($"no hook '{name}' (hooks: {string.Join(", ", Hooks)})");

                call.Host.HooksOff.Add(name);

                // A hook that runs on the engine's threads cannot read the host's set: it has its own flag.
                if (name == BoneFactors.HookName) BoneFactors.TreatAsMissing();
                if (name == ChestBake.HookName) ChestBake.TreatAsMissing();
                if (name == LookHold.HookName) LookHold.TreatAsMissing();
                if (name == SkinMaps.HookName) SkinMaps.TreatAsMissing();
                if (name == EditorLook.HookName) EditorLook.TreatAsMissing();
                if (name == StatsWindowHooks.HookName) call.Host.StatsWindow.TreatAsMissing();
                if (name == ChildVoice.HookName) call.Host.Voice.TreatAsMissing();
                if (name == ChildEditor.HookName) call.Host.Editor.TreatAsMissing();
                if (name == FaceSkin.HookName) FaceSkin.TreatAsMissing();
                if (name == AgeHair.HookName) AgeHair.TreatAsMissing();
                if (name == OldHair.HookName) OldHair.TreatAsMissing();
                if (name == Stoop.HookName) call.Host.Stoop.TreatAsMissing();
                if (name == ChristmasDress.HookName) call.Host.Christmas.TreatAsMissing();
                if (name == HandOverStep.HookName) HandOverStep.TreatAsMissing(call.Host);
                if (name == Cradle.HookName) call.Host.Cradle.TreatAsMissing();
                if (name is InfantDanger.HookName or InfantDanger.GuardHook or WayBack.HookName) InfantDanger.TurnOff(call.Host, name, "treated as missing by a test");
                if (name == OneArm.HookName) OneArm.TreatAsMissing();
                if (name == StoryCages.HookName) StoryCages.TreatAsMissing(call.Host);
                if (name == WreckageDoors.HookName) WreckageDoors.TreatAsMissing(call.Host);
                call.Line($"hook {name}: treated as missing");
            })
        {
            NeedsWorld = NoWorld,
        });
    }

    private static bool OnOff(CommandCall call, int index) => call.Word(index) switch
    {
        "on" => true,
        "off" => false,
        _ => throw new CommandError("usage: " + call.Spec?.Usage),
    };

    private static double Hours(CommandCall call) => (call.Engine ?? throw new CommandError(CommandTable.NotReadyError)).GameHours;

    private static void PerfCommand(CommandCall call)
    {
        CokWorld world = call.World;
        switch (call.Word(0))
        {
            case "start":
                int ticks = call.Count > 1 ? (int)Math.Clamp(call.Whole(1), 1, Perf.MaxTicks) : Perf.DefaultTicks;

                // Choice: the answer's text; design/tests.md 7.2 gives none for start.
                call.Line($"perf started ticks={world.Perf.Start(ticks)}");
                break;
            case "report":
                // npc: the met children of the world, who are not among the children. queue is the looks that wait.
                foreach (string line in world.Perf.Report(world.NpcChildren.OwnCount, world.Women.Count, world.NpcChildren.MetCount, world.Looks.Count)) call.Line(line);
                break;
            default:
                call.Fail("usage: " + call.Spec?.Usage);
                break;
        }
    }

    private static void Throw(CommandCall call)
    {
        string part = call.Word(0);
        if (part == "ready")
        {
            call.Host.ThrowReady = true;
        }
        else if (part is "skin-variant" or "skin-mask")
        {
            // The files are made away from the step, where nobody can read the host: the maker has its own flag.
            FaceSkin.FailNext(mask: part == "skin-mask");
        }
        else if (part == "birth-spawn")
        {
            call.World.Birth.RefuseNext();
        }
        else if (part == "birth-ground")
        {
            call.World.Birth.NoGroundNext();
        }
        else if (part == "infant-begin")
        {
            call.World.Childhood.ThrowNextInfant();
        }
        else
        {
            int index = Perf.PartNames.ToList().IndexOf(part);
            if (index < 0 || index >= (int)StepPart.Observers) call.Fail($"no part '{part}'");

            call.World.ThrowNext((StepPart)index);
        }

        // Choice: the answer's text; design/tests.md 3.2 gives none.
        call.Line($"throw {part}: next");
    }

    private static void Order(CommandCall call, string verb, Func<ICommandWorld, CharacterId, string?> order, bool anyone = false)
    {
        ICommandWorld engine = call.Engine ?? throw new CommandError(CommandTable.NotReadyError);

        // The character cok-recruit is for is in no player's faction.
        CommandTarget who = anyone ? call.WhoOfAll(0) : call.Who(0);
        if (who.Id.IsNone) call.Fail($"{who.Label} is not in the world");

        if (order(engine, who.Id) is { } reason) call.Fail(reason);
        call.Line($"{verb} {who.Label}: ordered");
    }

    /// <summary>A slider's name may have blanks ("Breast size"), so a last word after it is the value when it is a number or
    /// <c>-</c>. No slider's name ends in such a word.</summary>
    private static (string Slider, string Value, bool Change) SliderWords(IReadOnlyList<string> words)
    {
        string last = words[^1];
        bool change = words.Count > 2 && (last == TakeOut || double.TryParse(last, NumberStyles.Float, CultureInfo.InvariantCulture, out _));
        return (string.Join(' ', words.Skip(1).Take(words.Count - (change ? 2 : 1))), last, change);
    }

    /// <summary>The slider and its new value; null stands for <c>-</c>.</summary>
    private static (string Slider, float? Value, bool Change) SliderOf(CommandCall call)
    {
        call.Word(1);
        (string slider, string value, bool change) = SliderWords(call.Arguments);
        return (slider, change && value != TakeOut ? Single(call, call.Count - 1) : null, change);
    }

    /// <summary>A number a look record can hold: one that a float has only as infinity is refused before the command is noted.</summary>
    internal static float Single(CommandCall call, int index) =>
        (float)call.Number(index) is var value && float.IsFinite(value) ? value : throw new CommandError($"'{call.Word(index)}' is too large a number");

    private static string F(float value) => value.ToString(CultureInfo.InvariantCulture);

    /// <summary>One edit of the look through the mod's own writer, with the side entry the look has: it is no edit from outside.</summary>
    internal static void WriteLook(CommandCall call, ILookWorld engine, LookBody body, Action<Meitou.Data.Fcs.FcsRecord> edit)
    {
        if (engine.Write(body.Id, edit, body.Side ?? LookSide.Empty, out string? refused) is null) call.Fail($"look failed: '{body.Name}' {refused}");
    }

    private static (string Slider, float Value) GoalOf(CommandCall call) =>
        SliderOf(call) is (var slider, float value, _) ? (slider, value) : throw new CommandError("no number is given");

    private static void Goal(CommandCall call)
    {
        CommandTarget who = call.Who(0);
        (string slider, float value) = GoalOf(call);
        if (who.Lasting is not long lasting || !call.World.Children.TryGetValue(lasting, out Child? child)) throw new CommandError($"{who.Label} is no child");

        call.World.Growth.SetGoals(child, new Dictionary<string, float>(StringComparer.Ordinal) { [slider] = value });
        call.Line($"goal {who.Name} {slider} = {F(value)} target={(child.Target.TryGetValue(slider, out float target) ? F(target) : TakeOut)}");
    }

    private static void Body(CommandCall call)
    {
        (CommandTarget who, ILookWorld engine, LookBody body) = LookCommands.Target(call);
        (string slider, float? value, bool change) = SliderOf(call);
        if (!change)
        {
            if (body.Record is not { } record) throw new CommandError($"{who.Label} has no look");

            // A slider the look has no number for is "-": also a mistyped name or value, which this command cannot tell from one.
            call.Line($"body {body.Name} {slider} = {(record.Floats.TryGetValue(slider, out float has) ? F(has) : TakeOut)}");
            return;
        }

        call.RefuseInfant(who);
        WriteLook(call, engine, body, record =>
        {
            if (value is float set) record.Floats[slider] = set;
            else record.Floats.Remove(slider);
        });

        // The child model draws from the rule value, not from the record. A goal or target of the same slider still comes before it
        // at the next look (design/look.md 3.3), and growth writes the rule value of its own sliders anew at each update.
        if (who.Lasting is long lasting && call.World.Children.TryGetValue(lasting, out Child? child))
        {
            if (value is float rule) child.Rule[slider] = rule;
            else child.Rule.Remove(slider);
            call.World.Touch();
        }

        call.Line($"body {body.Name} {slider} = {(value is float now ? F(now) : TakeOut)}");
    }

    private static float[] ColourNumbers(CommandCall call)
    {
        if (call.Count != 7) call.Fail("usage: " + call.Spec?.Usage);
        return [.. Enumerable.Range(1, 6).Select(i => Single(call, i))];
    }

    private static void Colours(CommandCall call)
    {
        (CommandTarget who, ILookWorld engine, LookBody body) = LookCommands.Target(call);
        float[] n = ColourNumbers(call);
        call.RefuseInfant(who);
        WriteLook(call, engine, body, record =>
        {
            (record.Floats["Hair Colour"], record.Floats["Hair Saturation"], record.Floats["Hair Brightness"]) = (n[0], n[1], n[2]);
            record.Vector3S["Skin Tone"] = new System.Numerics.Vector3(n[3], n[4], n[5]);
        });

        // Choice: the answer's text; design/tests.md 3.2 gives none.
        call.Line($"colours {body.Name} = {string.Join(' ', n.Select(F))}");
    }

    private static void Head(CommandCall call)
    {
        (CommandTarget who, ILookWorld engine, LookBody body) = LookCommands.Target(call);
        if (call.WordOr(1) is not { } head)
        {
            if (body.Record is not { } record) throw new CommandError($"{who.Label} has no look");

            call.Line($"head {body.Name} = {(record.Strings.TryGetValue("head", out string? has) && has.Length > 0 ? has : TakeOut)}");
            return;
        }

        call.RefuseInfant(who);

        // Choice: a head the race does not list for the sex is refused, as the game's editor offers none; design/tests.md 3.2 does not
        // say. The writer would take any text, and a mistyped id would then show only as a wrong picture.
        IGrowthWorld races = call.World.Growth.Engine ?? throw new CommandError(CommandTable.NotReadyError);
        if (!races.RaceListsHead(body.RaceId, body.Female, head)) call.Fail($"the race of '{body.Name}' lists no head '{head}' for its sex");

        WriteLook(call, engine, body, record => record.Strings["head"] = head);
        call.Line($"head {body.Name} = {head}");
    }

    /// <summary>Choice: without a seed it is 7, as in the earlier patch's <c>bl-edit</c>, which this command comes from.</summary>
    private static int Seed(CommandCall call)
    {
        if (call.Count < 2) return 7;

        long seed = call.Whole(1);
        return seed is >= int.MinValue and <= int.MaxValue ? (int)seed : throw new CommandError($"'{call.Word(1)}' is too large a seed");
    }

    private static void Edit(CommandCall call)
    {
        (CommandTarget who, ILookWorld engine, LookBody before) = LookCommands.Target(call);
        call.RefuseInfant(who);
        bool child = who.Lasting is long lasting && call.World.Children.ContainsKey(lasting);
        if (engine.Randomise(before.Id, Seed(call)) is { } reason) call.Fail(reason);

        // The engine tells the player and not the caller when it refuses an edit: the record is then the same object.
        bool same = ReferenceEquals(engine.Look(before.Id)?.Record, before.Record);
        call.Line($"edit {before.Name}: child={(child ? "yes" : "no")} record={(same ? "same" : "new")}");
    }
}
