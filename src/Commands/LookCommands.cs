using System.Globalization;
using Meitou.Simulation;

namespace MeitouChildrenOfKenshi;

/// <summary>The commands of design/look.md 6.1, as far as the look units are built, and three for the scenarios of the writer.
/// Choice: without an age <c>cok-curve</c> gives one line for each age.</summary>
internal static class LookCommands
{
    private const string CurveUsage = "cok-curve <girl|boy> <key> [<age>]";

    private static readonly Func<IReadOnlyList<string>, CommandStep> InStep4 = static _ => CommandStep.Step4;

    internal static void Add(CommandTable table)
    {
        table.Add(new CommandSpec("cok-curve", CurveUsage, "the growth curve's value of a key at an age, or at every year 3 to 18",
            CommandClass.R, call => call.Line(Curve(call)))
        {
            // It reads fixed tables only, so it needs no world (decision V73 a 5).
            NeedsWorld = static _ => false,
        });

        table.Add(new CommandSpec("cok-look", "cok-look <who> [<slider>]",
            "shows how the mod draws a child: its phase, model age, the age it is drawn at, and what hangs beside its look; with a slider, where that slider's drawn value comes from",
            CommandClass.R, Look));

        table.Add(new CommandSpec("cok-look-check", "cok-look-check <who>",
            "computes a child's look again at the age it is drawn at and compares the character's look record, side entry and layers with it",
            CommandClass.R, LookCheck));

        table.Add(new CommandSpec("cok-look-stats", "cok-look-stats", "how many looks the mod has written in this world, by reason, and what waits", CommandClass.R, Stats));

        table.Add(new CommandSpec("cok-age", "cok-age <who> <years>",
            "moves a child's clock to a model age of 3 to 18 years, also back, for a test", CommandClass.T,
            call => Carry(call, (child, _) => call.World.Looks.SetAge(child, call.Number(1)), child => $"age {call.World.NameOf(child.Lasting)} = {F(call.Number(1))}"))
        {
            StepOf = InStep4,
            Check = static call => call.Number(1),
        });

        table.Add(new CommandSpec("cok-look-part", "cok-look-part <who> <head|sculpt|chest|factors|maps|all> <on|off>",
            "draws a child with or without one part of the model, for pictures; not saved", CommandClass.T,
            call => Carry(call, (child, _) =>
            {
                if (call.Word(2) == "off") child.Model.PartsOff.Add(call.Word(1));
                else if (call.Word(1) == "all") child.Model.PartsOff.Clear();
                else child.Model.PartsOff.Remove(call.Word(1));

                call.World.Looks.Request(child.Lasting, LookReason.Changed, force: true);
                return null;
            }, child => $"look-part '{call.World.NameOf(child.Lasting)}' {call.Word(1)} {call.Word(2)}"))
        {
            StepOf = InStep4,
            Check = static call =>
            {
                if (call.Word(1) is not ("head" or "sculpt" or "chest" or "factors" or "maps" or "all") || call.Word(2) is not ("on" or "off"))
                    call.Fail("usage: " + call.Spec?.Usage);
            },
        });

        table.Add(new CommandSpec("cok-look-hair", "cok-look-hair <who> <style|fix>",
            "gives a character a hair style by its record id, or with the word fix the hair colour and skin tone of the picture sheets, for a test",
            CommandClass.T, Hair)
        {
            StepOf = InStep4,
            Check = static call => call.Word(1),
        });

        table.Add(new CommandSpec("cok-strangers", "cok-strangers <on|off>", "draws children who are in nobody's squad, or leaves them as the game has them, for a test",
            CommandClass.T, static call =>
            {
                string word = call.Word(0);
                if (word is not ("on" or "off")) call.Fail("usage: " + call.Spec?.Usage);
                call.World.Looks.StrangersOff = word == "off";
                call.Line($"strangers {word}: {call.World.Looks.StrangersDrawn} drawn so far");
            }));
        table.Add(new CommandSpec("cok-look-edit", "cok-look-edit <who> <slider> <value>",
            "changes one slider of a tracked child's look through the engine's own character edit, as a player's edit would, one tick later, for a test",
            CommandClass.T, Edit)
        {
            StepOf = InStep4,
            Check = static call => SliderValue(call),
        });

        table.Add(new CommandSpec("cok-skin", "cok-skin <who>",
            "shows a character's face skin: the level, pattern and beard timing it has for life, the age it is painted for, its stages, the step of its freckles, the number of its grown eye and the share of the disc, and the files of its variant and its mask with their state",
            CommandClass.R, Skin));

        table.Add(new CommandSpec("cok-skin-set", "cok-skin-set <who> level|pattern|shift <value>",
            "sets the freckle level (0 to 1), the pattern (0 to 7) or the beard timing (-1, 0, 1) of a character that has a face skin of its own, and draws it anew, for a test",
            CommandClass.T, SkinSet)
        {
            StepOf = InStep4,
            Check = static call => SkinValue(call),
        });

        table.Add(new CommandSpec("cok-skin-cache", "cok-skin-cache", "how many files of the face skin lie in the mod's cache folder, by kind, and their bytes together",
            CommandClass.R, static call =>
            {
                (int variants, int masks, long bytes) = SkinCache.Count(FaceSkin.Cache);
                call.Line(string.Create(CultureInfo.InvariantCulture, $"skin-cache variants={variants} masks={masks} bytes={bytes}"));
            })
        {
            NeedsWorld = static _ => false,
        });

        // Choice: a command of the Christmas unit's own (answer 211), because the calendar and the game's settings decide whether
        // anybody is dressed: the answer is that of the engine's own rule for a world in which everything is on, on any day.
        table.Add(new CommandSpec("cok-christmas", "cok-christmas <who> [on|off]",
            "what the game's Christmas dress puts on a character by default, and its beard with the player's own tick and without; on or off sets the beard's box as the inventory's Christmas window does, for a test",
            CommandClass.R, Christmas)
        {
            ClassOf = static words => words.Count > 0 && words[^1] is "on" or "off" && words.Count > 1 ? CommandClass.T : CommandClass.R,
        });

        // Choice: three commands design/look.md 6.1 does not list. Unit 4's scenarios (look-equip, look-hidden "with a test
        // edit") need a look written with a side entry before any child model exists, a way to read the entry of the look the
        // engine holds now, and a way to hide a slot without the inventory window.
        table.Add(new CommandSpec("cok-look-side", "cok-look-side <who> [mark]",
            "shows what the mod drew beside a character's look record: bone factors, the steps of the painted chest and navel, whether the look without hidden slots has the same, "
            + "and how many body shapes the engine has computed with bone factors since the word mark was last given",
            CommandClass.R, Side));

        // Choice: one more that design/look.md 6.1 does not list. handover-height asks for "hair, beard, hair colour and skin as
        // before; no layer" of an adult, whom cok-look does not show: it reads a tracked child.
        table.Add(new CommandSpec("cok-look-record", "cok-look-record <who> [layers]",
            "shows the hair, beard, hair colours and skin tone in the look record of any character; with the word layers, the mod's body shapes the engine holds for it",
            CommandClass.R, Record));

        table.Add(new CommandSpec("cok-look-write", "cok-look-write <who> <slider or bone factor>=<value>[;<name>=<value>...]",
            "writes a character's look with these slider values and bone factors (percent, 100 is none), for a test",
            CommandClass.T, Write)
        {
            StepOf = InStep4,
            Check = static call => Pairs(call),
        });

        table.Add(new CommandSpec("cok-look-hide", "cok-look-hide <who> <slot> <on|off>",
            "hides or shows an equipment slot of a character by the game's own command, one tick later, for a test",
            CommandClass.T, Hide)
        {
            StepOf = InStep4,
            Check = static call =>
            {
                if (call.Word(2) is not ("on" or "off")) call.Fail("usage: " + call.Spec?.Usage);
            },
        });
    }

    private static string F(double value) => value.ToString("0.###", CultureInfo.InvariantCulture);

    private static string F(double? value) => value is double number ? F(number) : "-";

    private static (Child Child, ILookWorld Engine, LookBody Body) ChildOf(CommandCall call)
    {
        (CommandTarget who, ILookWorld engine, LookBody body) = Target(call);
        if (who.Lasting is not long lasting || !call.World.Children.TryGetValue(lasting, out Child? child)) throw new CommandError($"{who.Label} is no child the mod tracks");

        return (child, engine, body);
    }

    private static void Carry(CommandCall call, Func<Child, LookBody, string?> act, Func<Child, string> done)
    {
        (Child child, _, LookBody body) = ChildOf(call);
        if (act(child, body) is { } reason) call.Fail(reason);

        call.Line(done(child));
    }

    private static string LayerText(IReadOnlyList<(int Bulges, float Strength)> layers) => layers.Count == 0
        ? "none"
        : string.Join(',', layers.Select((l, i) => $"{(i < LookLayers.Names.Count ? LookLayers.Names[i] : "?")}:{l.Bulges}:{F(l.Strength)}"));

    private static void Look(CommandCall call)
    {
        (Child child, ILookWorld engine, LookBody body) = ChildOf(call);
        ChildModelState m = child.Model;
        LookSide? side = body.Side;
        bool boneNamed = ChildLook.BoneNamed(call.World.Races.ByChildRace(child.RaceKey));
        int anchors = ChildLook.ModelNames(child.Female, boneNamed).Count(n => ChildLook.AnchorOf(child, n) is not null);
        string line = $"look '{body.Name}' phase={child.Phase} age={F(m.Age)} q={F(m.DrawnAge)} draws={m.Draws} anchors={anchors} factors={side?.Factors.Count ?? 0} "
            + $"chest={side?.ChestStep ?? 0} navel={side?.NavelStep ?? 0} layers={LayerText(engine.LayersOf(body.Id))} own={(body.OwnRecord is null ? "no" : "yes")}";
        if (call.Count > 1)
        {
            string slider = call.Rest(1);
            (double Value, int Rule)? anchor = ChildLook.AnchorOf(child, slider);
            // Choice: design/look.md 6.1 has "anchor=<value and which rule 1 to 5>", and the 0 of the missing one of a pair comes from
            // none of the five (3.3): it is shown as 0/-.
            string rule1To5 = anchor is { Rule: > 0 } by ? by.Rule.ToString(CultureInfo.InvariantCulture) : "-";
            line += $" rule={F(child.Rule.TryGetValue(slider, out float rule) ? rule : null)} target={F(child.Target.TryGetValue(slider, out float target) ? target : null)} "
                + $"goal={F(child.Goal.TryGetValue(slider, out float goal) ? goal : null)} base={F(m.Base.TryGetValue(slider, out float own) ? own : null)} "
                + $"anchor={(anchor is { } a ? $"{F(a.Value)}/{rule1To5}" : "-/4")} drawn={F(body.Record is { } record && record.Floats.TryGetValue(slider, out float drawn) ? drawn : null)}";
        }

        call.Line(line);
    }

    private static void LookCheck(CommandCall call)
    {
        (Child child, ILookWorld engine, LookBody body) = ChildOf(call);
        var bad = new List<string>();
        // Choice: design/look.md 6.1 "Recomputes at the drawn age and compares", and 3.1 point 3 "A plain slider is drawn from `Rule`, so it is
        // sampled only when the quantised age moves on": by the first alone a child drawn as the second wants is BAD after each daily
        // update. So a slider that takes its value from Rule is compared with the value it was drawn with at this drawn age.
        var sampled = new HashSet<string>(StringComparer.Ordinal);
        if (call.World.Looks.Compute(child, engine, sampled) is not { } look) bad.Add("the model draws nothing for this child (no targets)");
        else
        {
            DrawnLook? last = child.Model.Drawn is { } drawn && drawn.Age == look.Age ? drawn : null;
            foreach ((string name, float now) in look.Floats)
            {
                float value = sampled.Contains(name) && last is not null && last.Floats.TryGetValue(name, out float then) ? then : now;
                float? live = body.Record is { } record && record.Floats.TryGetValue(name, out float has) ? has : null;
                if (live is not float have || Math.Abs(have - value) > 0.0001f) bad.Add($"{name} is {F(live)} not {F(value)}");
            }

            if (!look.Side.SameAs(body.Side)) bad.Add("the side entry differs");
            if (body.OwnRecord is { } own && !look.Side.SameAs(LookSides.Of(own))) bad.Add("the side entry of the look without hidden slots differs");

            IReadOnlyList<(int Bulges, float Strength)> layers = engine.LayersOf(body.Id);
            for (int i = 0; i < look.Layers.Count; i++)
            {
                (int bulges, float strength) = i < layers.Count ? layers[i] : (0, 0f);
                LayerState want = look.Layers[i];
                if (want.Draws ? bulges != want.Bulges.Count || Math.Abs(strength - want.Strength) > 1f / 64 : bulges != 0)
                    bad.Add($"layer {(i < LookLayers.Names.Count ? LookLayers.Names[i] : i.ToString(CultureInfo.InvariantCulture))} is {bulges}:{F(strength)} not {(want.Draws ? want.Bulges.Count : 0)}:{F(want.Draws ? want.Strength : 0)}");
            }
        }

        call.Line(bad.Count == 0 ? $"look-check '{body.Name}': OK" : $"look-check '{body.Name}': BAD {string.Join("; ", bad.Take(12))}");
    }

    private static void Stats(CommandCall call)
    {
        LookQueue looks = call.World.Looks;
        string by = looks.By.Count == 0 ? "none" : string.Join(',', looks.By.OrderBy(static p => p.Key).Select(static p => $"{p.Key}:{p.Value}"));
        call.Line($"look-stats applied={looks.Applied} by={by} equal={looks.Equal} failed={looks.Failures} queue={looks.Count} longest={looks.Longest}");
    }

    /// <summary>A slider's name may have blanks ("Hair Colour"), so the value is the last word.</summary>
    private static (string Slider, float Value) SliderValue(CommandCall call)
    {
        if (call.Count < 3 || !float.TryParse(call.Word(call.Count - 1), NumberStyles.Float, CultureInfo.InvariantCulture, out float value) || !float.IsFinite(value))
            throw new CommandError("usage: " + call.Spec?.Usage);

        return (string.Join(' ', call.Arguments.Skip(1).Take(call.Count - 2)), value);
    }

    /// <summary>
    /// <c>cok-look-edit</c> (design/look.md 6.1): a changed copy of the record goes on the character through the engine's own
    /// edit, so the record is another object without a side entry, and the record test of 3.1 has something to find.
    /// </summary>
    private static void Edit(CommandCall call)
    {
        (_, ILookWorld engine, LookBody body) = ChildOf(call);
        (string slider, float value) = SliderValue(call);
        if (engine.Edit(body.Id, record => record.Floats[slider] = value) is { } reason) call.Fail(reason);

        call.Line($"look-edit '{body.Name}' {slider} {F(value)}: ordered");
    }

    // The hair colour, saturation, brightness and skin tone the patch's picture sheets were taken with (its blc-hair fix): a test
    // child's own rolls differ from run to run.
    private static readonly (string Name, float Value)[] FixedHair = [("Hair Colour", 6.9f), ("Hair Saturation", 45f), ("Hair Brightness", 59f)];
    private static readonly System.Numerics.Vector3 FixedSkin = new(0.8f, 0.72f, 0.65f);

    /// <summary>
    /// <c>cok-look-hair</c> (design/look.md 6.1, "as blc-hair"). Through the mod's own writer, with the side entry the look has:
    /// it is no edit from outside, so a child's bone factors stay and the queue is asked nothing.
    /// </summary>
    private static void Hair(CommandCall call)
    {
        (_, ILookWorld engine, LookBody body) = Target(call);
        string what = call.Rest(1);
        bool fix = what == "fix";
        if (engine.Write(body.Id, record =>
            {
                if (!fix) record.Strings["hair style"] = what;
                else
                {
                    foreach ((string name, float value) in FixedHair) record.Floats[name] = value;
                    record.Vector3S["Skin Tone"] = FixedSkin;
                }
            }, body.Side ?? LookSide.Empty, out string? refused) is null)
            call.Fail($"look failed: '{body.Name}' {refused}");

        call.Line($"look-hair '{body.Name}' {what}");
    }

    /// <summary><c>name=value</c> pairs divided by <c>;</c>: a slider's name may have blanks.</summary>
    private static List<(string Name, float Value)> Pairs(CommandCall call)
    {
        var pairs = new List<(string, float)>();
        foreach (string part in call.Rest(1).Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            int at = part.LastIndexOf('=');
            if (at <= 0 || !float.TryParse(part.AsSpan(at + 1), NumberStyles.Float, CultureInfo.InvariantCulture, out float value) || !float.IsFinite(value))
                throw new CommandError($"'{part}' is not <name>=<number>");

            pairs.Add((part[..at].Trim(), value));
        }

        if (pairs.Count == 0) call.Fail("usage: " + call.Spec?.Usage);
        return pairs;
    }

    internal static (CommandTarget Who, ILookWorld Engine, LookBody Body) Target(CommandCall call)
    {
        CommandTarget who = call.Who(0);
        if (who.Id.IsNone) call.Fail($"{who.Label} is not in the world");

        ILookWorld engine = call.World.LookEngine ?? throw new CommandError(CommandTable.NotReadyError);
        LookBody body = engine.Look(who.Id) ?? throw new CommandError($"{who.Label} is not in the world");
        return (who, engine, body);
    }

    private static void Side(CommandCall call)
    {
        (_, _, LookBody body) = Target(call);
        LookSide? side = body.Side;
        string factors = side is { Factors.Count: > 0 }
            ? string.Join(',', BoneFactors.Names.Where(side.Factors.ContainsKey).Select(n => $"{n}:{F(side.Factors[n])}"))
            : "none";
        string own = body.OwnRecord is null ? "none"
            : ReferenceEquals(body.OwnRecord, body.Record) || (side is not null && side.SameAs(LookSides.Of(body.OwnRecord))) ? "same"
            : side is null && LookSides.Of(body.OwnRecord) is null ? "same" : "other";
        call.Line($"look-side '{body.Name}' entry={(side is null ? "no" : "yes")} factors={factors} chest={side?.ChestStep ?? 0} navel={side?.NavelStep ?? 0} "
            + $"hidden={body.Hidden} own={own} shapes={BoneFactors.Applied - call.Host.ShapesMark}");

        // After the line: a scenario marks, changes what the character wears, and reads how many shapes that made.
        if (call.WordOr(1) == "mark") call.Host.ShapesMark = BoneFactors.Applied;
    }

    private static void Record(CommandCall call)
    {
        (_, ILookWorld engine, LookBody body) = Target(call);
        if (call.Count > 1)
        {
            if (call.Word(1) != "layers") call.Fail("usage: " + call.Spec?.Usage);

            call.Line($"look-record '{body.Name}' layers={LayerText(engine.LayersOf(body.Id))}");
            return;
        }

        if (body.Record is not { } record) throw new CommandError($"'{body.Name}' has no look record");

        string Id(string key) => record.Strings.TryGetValue(key, out string? id) && id.Length > 0 ? id : "-";
        string Number(string key) => F(record.Floats.TryGetValue(key, out float value) ? value : null);
        string skin = record.Vector3S.TryGetValue("Skin Tone", out System.Numerics.Vector3 tone) ? $"{F(tone.X)}/{F(tone.Y)}/{F(tone.Z)}" : "-";
        call.Line($"look-record '{body.Name}' hair={Id("hair style")} beard={Id("beard")} colour={Number("Hair Colour")}/{Number("Hair Saturation")}/{Number("Hair Brightness")} skin={skin}");
    }

    private static void Skin(CommandCall call)
    {
        (CommandTarget who, _, LookBody body) = Target(call);
        call.Line(SkinLine(call, who, body, body.Side?.Skin));
    }

    /// <summary>The state and the age as the look takes them (design/faceskin.md 3.7): from the child, or from the genes once it is grown.</summary>
    private static (Child? Child, Genes? Genes) SkinOwner(CokWorld world, CommandTarget who)
    {
        Child? child = who.Lasting is long lasting ? world.Children.GetValueOrDefault(lasting) : null;
        return (child, child is not null ? FaceSkin.GrownOf(world, child) : who.Lasting is long grown ? world.Genes.GetValueOrDefault(grown) : null);
    }

    private static string SkinLine(CommandCall call, CommandTarget who, in LookBody body, SkinSide? side)
    {
        if (side is not { } skin) return $"skin '{body.Name}' none";

        // The files are those of the head the look has now; a head that names none of the 22 sheets has none.
        SkinPlan? plan = FaceSkin.PlanFor(call.Host.InstallRoot, body.Head, skin);
        bool female = plan?.Line.Female ?? body.Female;
        string disc = FaceCurves.DiscShare(female, skin.Brow).ToString("0.00", CultureInfo.InvariantCulture);

        // The words after level, pattern, shift and age are those of the entry the caller names.
        // Choice: "-" for the three words when the character has an entry and no skin state, which only a test's own write gives.
        CokWorld world = call.World;
        (Child? child, Genes? genes) = SkinOwner(world, who);
        ISkinState? state = genes is not null ? genes : child;
        string variant = FileText(plan?.Variant, body.Head?.GetPath("texture map"));
        if (state?.Freckles is null && FaceSkin.SideFor(body.Head, body.Female) == skin)
        {
            // An adult who grew up under the originals (V39b, V114): all the authored paint, and the grown eye.
            return $"skin '{body.Name}' authored stages={skin.Brow}/{skin.Beard} eye={plan?.Line.GrownEye ?? skin.GrownEye} disc={disc} variant={variant}";
        }

        double? age = genes is not null ? FaceSkin.AgeOf(genes, world.Clock.Day) : child?.Model.DrawnAge;
        string own = state?.Freckles is float level ? $"level={F(level)} pattern={skin.Pattern} shift={state.BeardShift} age={F(age)}" : $"level=- pattern={skin.Pattern} shift=- age=-";
        return $"skin '{body.Name}' {own} stages={skin.Brow}/{skin.Beard} step={skin.Step} eye={plan?.Line.GrownEye ?? skin.GrownEye} disc={disc} "
            + $"variant={variant} mask={FileText(plan?.Mask, body.Beard?.GetPath("head texture"))}";
    }

    private static Action<ISkinState> SkinValue(CommandCall call)
    {
        string what = call.Word(1);
        if (call.Count != 3 || what is not ("level" or "pattern" or "shift")) call.Fail("usage: " + call.Spec?.Usage);

        double value = call.Number(2);
        switch (what)
        {
            case "level" when value is >= 0 and <= 1:
                return state => state.Freckles = (float)value;
            case "pattern" when value is >= 0 and <= 7 && value == Math.Floor(value):
                return state => state.Pattern = (byte)value;
            case "shift" when value is -1 or 0 or 1:
                return state => state.BeardShift = (sbyte)value;
            default:
                throw new CommandError(what switch { "level" => "the level is 0 to 1", "pattern" => "the pattern is 0 to 7", _ => "the shift is -1, 0 or 1" });
        }
    }

    /// <summary><c>cok-skin-set</c> (design/faceskin.md 6): the value on whoever the face is drawn from, and a look for it.</summary>
    private static void SkinSet(CommandCall call)
    {
        (CommandTarget who, _, LookBody body) = Target(call);
        Action<ISkinState> set = SkinValue(call);
        CokWorld world = call.World;
        (Child? child, Genes? genes) = SkinOwner(world, who);
        ISkinState? state = genes is not null ? genes : child;
        if (state?.Freckles is null) call.Fail($"'{body.Name}' has no face skin of its own");

        set(state!);
        world.Touch();
        world.Looks.Request(who.Lasting!.Value, LookReason.Changed);

        // "The new cok-skin line": what the look asked for will show. It is drawn later in this same step, so "set" stands for the
        // files the character wears until then.
        SkinSide? due = genes is not null ? FaceSkin.SideFor(genes, world.Clock.Day) : FaceSkin.SideFor(child!, child!.Model.DrawnAge);
        call.Line(SkinLine(call, who, body, due));
    }

    /// <summary>A file of the face skin by its name, its state in the table of made files, and whether the look names it now.</summary>
    // Choice: a fourth word, "absent", beside the three of design/tests.md 4.5 (finished, waiting, failed): a file that is not in
    // the folder and that nobody was asked for: no look with it was built yet.
    private static string FileText(string? file, string? named)
    {
        if (file is null) return "-";

        MadeFiles files = SkinMaps.Files;
        string state = files.IsMade(file) ? "finished" : files.IsFailed(file) ? "failed" : files.IsAsked(file) ? "waiting" : "absent";
        return $"{Path.GetFileName(file)} {state} {(string.Equals(named, file, StringComparison.OrdinalIgnoreCase) ? "set" : "not set")}";
    }

    private static void Write(CommandCall call)
    {
        (_, ILookWorld engine, LookBody body) = Target(call);
        var factors = new Dictionary<string, float>(StringComparer.Ordinal);
        var sliders = new List<(string Name, float Value)>();
        foreach ((string name, float value) in Pairs(call))
        {
            if (Array.IndexOf(BoneFactors.Names, name) < 0) sliders.Add((name, value));
            else if (value != 100f) factors[name] = value;
        }

        // The steps of the painted maps stay as they are: this command writes sliders and factors only.
        var side = new LookSide(BoneFactors.Available ? factors : new Dictionary<string, float>(StringComparer.Ordinal),
            body.Side?.ChestStep ?? 0, body.Side?.NavelStep ?? 0, body.Side?.Skin);
        if (engine.Write(body.Id, record => { foreach ((string name, float value) in sliders) record.Floats[name] = value; }, side, out string? refused) is null)
            call.Fail($"look failed: '{body.Name}' {refused}");

        call.Line($"look-write '{body.Name}': {sliders.Count} sliders, {side.Factors.Count} factors");
    }

    private static void Hide(CommandCall call)
    {
        (_, ILookWorld engine, LookBody body) = Target(call);
        bool hide = call.Word(2) == "on";
        if (engine.HideSlot(body.Id, call.Word(1), hide) is { } reason) call.Fail(reason);

        call.Line($"look-hide '{body.Name}' {call.Word(1)} {(hide ? "on" : "off")}: ordered");
    }

    /// <summary><c>cok-christmas</c>: the hook acts on these made-up states as on the world's own.</summary>
    private static void Christmas(CommandCall call)
    {
        CommandTarget who = call.Who(0);
        ChristmasDress dress = call.Host.Christmas;
        if (who.Id.IsNone) throw new CommandError($"{who.Label} is not in the world");

        const int beard = ChristmasState.Beards;
        if (call.WordOr(1) is { } word)
        {
            if (word is not ("on" or "off")) call.Fail("usage: " + call.Spec?.Usage);

            // The engine takes it only while its Christmas has beards, and only for a character of the player's.
            call.Host.Enqueue(new ChristmasCostume(word == "on") { Character = who.Id, Part = beard, Tick = call.Host.Tick });
            call.Line($"christmas {who.Name}: beard {word} sent");
            return;
        }

        var all = new ChristmasState { Parts = ChristmasState.Part("all") };
        ChristmasState ticked = all with { Outfits = [new ChristmasOutfit(who.Id, beard, beard)] }, unticked = all with { Outfits = [new ChristmasOutfit(who.Id, beard, 0)] };
        ChristmasState none = ticked with { Parts = all.Parts & ~beard };
        string Worn(ChristmasState state, int part) => state.Wears(who.Id, part) ? "yes" : "no";
        call.Line($"christmas {who.Name}: child={(dress.Children.Contains(who.Id) ? "yes" : "no")} hat={Worn(all, ChristmasState.Hats)} beard={Worn(all, beard)} "
            + $"ticked={Worn(ticked, beard)} unticked={Worn(unticked, beard)} switched-off={Worn(none, beard)}");
    }

    /// <summary>A key may have spaces ("Arm bulk"), so the age is the last argument only when it is a number.</summary>
    internal static string Curve(CommandCall call)
    {
        IReadOnlyList<string> arguments = call.Arguments;
        if (arguments.Count < 2 || arguments[0] is not ("girl" or "boy")) call.Fail("usage: " + CurveUsage);

        bool female = arguments[0] == "girl";
        double age = 0;
        bool one = arguments.Count > 2
            && double.TryParse(arguments[^1], NumberStyles.Float, CultureInfo.InvariantCulture, out age);
        string key = string.Join(' ', arguments.Skip(1).Take(arguments.Count - (one ? 2 : 1)));

        if (!GrowthCurve.IsModelled(female, key))
            call.Fail($"{arguments[0]} has no modelled key '{key}' (keys: {string.Join(", ", GrowthCurve.ModelledKeys(female))})");

        IEnumerable<double> ages = one ? [age] : Enumerable.Range(3, 16).Select(a => (double)a);
        return string.Join('\n', ages.Select(a => string.Create(CultureInfo.InvariantCulture,
            $"curve {arguments[0]} {key} {a} = {GrowthCurve.Value(female, key, a):F3}")));
    }
}
