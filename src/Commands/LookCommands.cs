using System.Globalization;
using Meitou.Data.Characters;
using Meitou.Simulation;

namespace MeitouChildrenOfKenshi;

/// <summary>The commands of design/look.md 6.1, as far as the look units are built, and three for the scenarios of the writer.
/// Choice: without an age <c>cok-curve</c> gives one line for each age.</summary>
internal static class LookCommands
{
    private const string CurveUsage = "cok-curve <girl|boy|shek-girl|shek-boy> <key> [<age>]";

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

        table.Add(new CommandSpec("cok-stride", "cok-stride <who>",
            "shows how size limits a child's speed: its scale, the share of its speed it keeps, its top and walking speed, how fast its legs swing, and how fast it moves now",
            CommandClass.R, static call =>
            {
                CommandTarget who = call.Who(0);
                call.Line($"stride '{who.Name}' {call.World.Stride.Line(who.Id) ?? "none"}");
            }));

        table.Add(new CommandSpec("cok-size", "cok-size <who> | cok-size train <who> <stat> <amount> <times>",
            "shows what a child's size makes of its body: its age and muscle, the ceiling of the stats that make muscle, its blood, and the health of each part",
            CommandClass.R, static call =>
            {
                if (call.Count == 5 && call.Word(0) == "train")
                {
                    CommandTarget trained = call.Who(1);
                    if (call.World.Body.Train(trained.Id, call.Word(2), call.Number(3), (int)Math.Clamp(call.Whole(4), 0, 100000)) is { } reason) call.Fail(reason);
                    call.Line($"size train '{trained.Name}' {call.Word(2)}");
                    return;
                }

                CommandTarget who = call.WhoOfAll(0);
                foreach (string line in call.World.Body.Lines(who.Id, who.Lasting)) call.Line($"size '{who.Name}' {line}");
            })
        {
            ClassOf = static words => words.Count > 1 ? CommandClass.T : CommandClass.R,
        });

        table.Add(new CommandSpec("cok-old", "cok-old <who> | cok-old away | cok-old set <who> <age> [<thinned>] [<age of the body>]",
            "shows how a grown person ages: its age, how far its blood has thinned, and how well it is kept, on how many of its calves it walks, and of each stat that falls the best it was, how far it can be won back and where its price counts from; away: everybody who left and is not in the world",
            CommandClass.R, static call =>
            {
                if (call.Count == 1 && call.Word(0) == "away")
                {
                    foreach (string line in call.World.Aging.Away()) call.Line(line);
                    return;
                }

                bool set = call.Count > 1 && call.Word(0) == "set";
                CommandTarget who = call.WhoOfAll(set ? 1 : 0);
                if (set && call.World.Aging.Set(who.Lasting, call.Number(2), call.Count > 3 ? call.Number(3) : null, call.Count > 4 ? call.Number(4) : null) is { } reason) call.Fail(reason);
                call.Line($"old '{who.Name}' {call.World.Aging.Line(who.Lasting)}");
            })
        {
            ClassOf = static words => words.Count > 1 ? CommandClass.T : CommandClass.R,
        });

        table.Add(new CommandSpec("cok-old-look", "cok-old-look <who>",
            "shows how old a grown person is drawn: the steps of its look, its bearing in degrees and shares of a step, how thick arm, thigh and waist are drawn beside its own sliders, and nose, hair, bulges and the maps of its head",
            CommandClass.R, OldLookOf));

        table.Add(new CommandSpec("cok-look-check", "cok-look-check <who>",
            "computes a child's look again at the age it is drawn at and compares the character's look record, side entry and layers with it",
            CommandClass.R, LookCheck));

        table.Add(new CommandSpec("cok-preg-look", "cok-preg-look <who>",
            "shows how a woman's pregnancy is drawn: the share of the term that has passed and the belly's share by it, then what is on her now: three sliders, belly, breasts and navel, and her own three sliders as they are kept",
            CommandClass.R, PregLook));

        table.Add(new CommandSpec("cok-look-stats", "cok-look-stats [mark]", "how many looks the mod has written in this world, by reason, what waits, and the work on girls' meshes (morph); mark: the longest time counts anew after the line", CommandClass.R, Stats));

        table.Add(new CommandSpec("cok-age", "cok-age <who> <years>",
            "moves a child's clock to a model age of 3 to 18 years, also back, for a test", CommandClass.T,
            call => Carry(call, (child, _) => call.World.Looks.SetAge(child, call.Number(1)), child => $"age {call.World.NameOf(child.Lasting)} = {F(call.Number(1))}"))
        {
            StepOf = InStep4,
            Check = static call => call.Number(1),
        });

        table.Add(new CommandSpec("cok-baby-age", BabyUsage,
            "draws a child as the growth model has it at 0 to 3 years, for pictures; its age stays; not saved, but a save made meanwhile holds the sliders drawn until its load", CommandClass.T,
            call => Carry(call, (child, _) =>
            {
                child.Model.BabyAge = BabyAge(call);
                call.World.Looks.Request(child.Lasting, LookReason.Changed, force: true);
                return null;
            }, child => $"baby-age '{call.World.NameOf(child.Lasting)}' {(child.Model.BabyAge is double years ? "= " + F(years) : "off")}"))
        {
            StepOf = InStep4,
            Check = static call => BabyAge(call),
        });

        table.Add(new CommandSpec("cok-look-part", "cok-look-part <who> <head|sculpt|chest|factors|maps|all|tie|move|shape> <on|off>",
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
                if (call.Word(1) is not ("head" or "sculpt" or "chest" or "factors" or "maps" or "all" or "tie" or "move" or "shape") || call.Word(2) is not ("on" or "off"))
                    call.Fail("usage: " + call.Spec?.Usage);
            },
        });

        // Choice: the word beard is not in design/look.md 6.1. Nothing else gives a grown man of this mod a beard without the editor's window.
        table.Add(new CommandSpec("cok-look-hair", "cok-look-hair <who> <style|fix|beard <style>>",
            "gives a character a hair style by its record id, with the word beard a beard, or with the word fix the hair colour and skin tone of the picture sheets, for a test",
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

        table.Add(new CommandSpec("cok-creases", "cok-creases <who>",
            "shows how far the creases of a grown face are taken off a child's face: the step of its age, its strength, and the colour sheet and relief map its head names, with the state of each that is made for it",
            CommandClass.R, CreasesOf));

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
                (int variants, int masks, _, long bytes) = SkinCache.Count(FaceSkin.Cache);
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
        table.Add(new CommandSpec("cok-look-record", "cok-look-record <who> [layers|hidden]",
            "shows the hair, beard, hair colours and skin tone in the look record of any character; with the word layers, the mod's body shapes the engine holds for it; with the word hidden, the parts of its body that are not drawn",
            CommandClass.R, Record));

        table.Add(new CommandSpec("cok-look-worn", "cok-look-worn <who> [again]",
            "shows for each worn piece which parts of the body are not drawn under it, and whether the answer came with the mod, from the disk or was measured; with the word again it is measured now",
            CommandClass.R, Worn));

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

        // Choice: a command of its own beside cok-look-hide, and not more words in the line of cok-look-side, which many scenarios
        // and checks read as it stands: a look written by the mod has to keep the player's choice for the hair under a hat.
        table.Add(new CommandSpec("cok-hat-hair", "cok-hat-hair <who> [default|show|hide]",
            "shows what the player chose for the hair under a character's headgear and what its looks have of it; with a word, chooses it by the game's own command, one tick later, for a test",
            CommandClass.R, HairUnderHat)
        {
            ClassOf = static words => words.Count > 1 ? CommandClass.T : CommandClass.R,
            StepOf = static words => words.Count > 1 ? CommandStep.Step4 : CommandStep.AtOnce,
            Check = static call =>
            {
                if (call.WordOr(1) is { } word && HatHairModeOf(word) is null) call.Fail("usage: " + call.Spec?.Usage);
            },
        });
    }

    private static HeadgearHairMode? HatHairModeOf(string word) => word switch
    {
        "default" => HeadgearHairMode.Default,
        "show" => HeadgearHairMode.Show,
        "hide" => HeadgearHairMode.Hide,
        _ => null,
    };

    private const string BabyUsage = "cok-baby-age <who> <years 0..3 | off>";

    /// <summary>The years of <c>cok-baby-age</c>; null for the word off.</summary>
    // Choice: outside 0 to 3 is refused. cok-look (q=) and cok-skin (age=) show the age it sets, as the drawn one.
    private static double? BabyAge(CommandCall call)
    {
        if (call.Count != 2) call.Fail("usage: " + BabyUsage);
        if (call.Word(1) == "off") return null;

        double years = call.Number(1);
        if (!(years >= 0 && years <= GrowthCurve.StartAge)) call.Fail("the baby age is 0 to 3, or off");
        return years;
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
        if (child.Phase == Phase.Infant) call.Fail(Hold.InfantError);
        if (act(child, body) is { } reason) call.Fail(reason);

        call.Line(done(child));
    }

    private static string LayerText(IReadOnlyList<(int Bulges, float Strength)> layers) => layers.Count == 0
        ? "none"
        : string.Join(',', layers.Select((l, i) => $"{(i < LookLayers.Names.Count ? LookLayers.Names[i] : "?")}:{l.Bulges}:{F(l.Strength)}"));

    private static void Look(CommandCall call)
    {
        (Child child, ILookWorld engine, LookBody body) = ChildOf(call);
        if (child.Phase == Phase.Infant)
        {
            // Choice: the age it is drawn at, and beside it what no child has: its mark and its hold. A slider's name is passed over.
            call.Line($"look '{body.Name}' phase=Infant bundle={F(body.Record is { } bundled && bundled.Floats.TryGetValue(Bundle.Key, out float step) ? step : null)} age={F(child.Model.Drawn?.Age)} eyes={(child.Model.Drawn is not { } shown ? "-" : shown.Side.EyesClosed ? "closed" : "open")} cradle={(call.Host.Cradle.Holds(body.Id) ? "yes" : "no")}");
            return;
        }

        ChildModelState m = child.Model;
        LookSide? side = body.Side;
        RaceEntry? race = call.World.Races.ByChildRace(child.RaceKey);
        int anchors = ChildLook.ModelNames(child.Female, ChildLook.BoneNamed(race)).Count(n => ChildLook.AnchorOf(child, n, race) is not null);
        string line = $"look '{body.Name}' phase={child.Phase} age={F(m.Age)} q={F(m.BabyAge ?? m.DrawnAge)} draws={m.Draws} anchors={anchors} factors={side?.Factors.Count ?? 0} "
            + $"chest={side?.ChestStep ?? 0} navel={side?.NavelStep ?? 0} layers={LayerText(engine.LayersOf(body.Id))} own={(body.OwnRecord is null ? "no" : "yes")}";
        if (call.Count > 1)
        {
            string slider = call.Rest(1);
            (double Value, int Rule)? anchor = ChildLook.AnchorOf(child, slider, race);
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
        // An infant whose record was lost: nothing can be worked out of it but its mark.
        if (Infant.Lost(child))
        {
            float? mark = body.Record?.Floats.TryGetValue(Bundle.Key, out float has) == true ? has : null;
            int step = call.World.Infant.StepNow(child);
            Verdict(mark == step ? [] : [$"the bundle is {F(mark)} not {step}"]);
            return;
        }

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

        Verdict(bad);

        void Verdict(List<string> wrong) => call.Line(wrong.Count == 0 ? $"look-check '{body.Name}': OK" : $"look-check '{body.Name}': BAD {string.Join("; ", wrong.Take(12))}");
    }

    /// <summary><c>f</c> and <c>p</c> are worked out from the pregnancy at this moment; everything else is read off her look, so an answer in which
    /// they do not fit together shows a step that has not been drawn. Without a pregnancy both are "-".
    /// Choice: five decimals, where the other look commands have three: every value of the 32 steps is exact with them.</summary>
    private static void PregLook(CommandCall call)
    {
        (CommandTarget who, ILookWorld engine, LookBody body) = Target(call);
        Cycle? woman = who.Lasting is long lasting ? call.World.Women.GetValueOrDefault(lasting) : null;
        double? f = woman?.Pregnancy is { } pregnancy ? ConceptionMath.Progress(pregnancy, call.World.Clock.Day) : null;
        double? p = f is double share ? (double)PregnancyShape.StepOf(share) / PregnancyShape.Steps : null;
        PregnancyDrawn drawn = PregnancyDrawn.Of(engine, body);
        string own = string.Join('/', new[] { PregnancyShape.Stomach, PregnancyShape.Waist, PregnancyShape.Posture }
            .Select(name => N(woman is not null && woman.OwnShape.TryGetValue(name, out float value) ? value : null)));
        call.Line($"preg-look '{body.Name}' f={N(f)} p={N(p)} stomach={N(drawn.Stomach)} waist={N(drawn.Waist)} posture={N(drawn.Posture)} "
            + $"belly={N(drawn.Belly)} breast={N(drawn.Breast)} navel={drawn.Navel} own={own}");

        static string N(double? value) => value is double number ? number.ToString("0.#####", CultureInfo.InvariantCulture) : "-";
    }

    private static void Stats(CommandCall call)
    {
        LookQueue looks = call.World.Looks;
        string by = looks.By.Count == 0 ? "none" : string.Join(',', looks.By.OrderBy(static p => p.Key).Select(static p => $"{p.Key}:{p.Value}"));
        call.Line($"look-stats applied={looks.Applied} by={by} equal={looks.Equal} failed={looks.Failures} queue={looks.Count} longest={looks.Longest} {ChestBake.CountsText()}");

        // After the line: a scenario marks, takes a girl over a step of her look, and reads how long that one was uncorrected.
        if (call.WordOr(0) != "mark") return;

        ChestBake.ForgetLongest();
        LookHold.ForgetLongest();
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
        (Child child, ILookWorld engine, LookBody body) = ChildOf(call);
        if (child.Phase == Phase.Infant) call.Fail(Hold.InfantError);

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
        (CommandTarget who, ILookWorld engine, LookBody body) = Target(call);
        call.RefuseInfant(who);
        string what = call.Rest(1);
        bool fix = what == "fix", beard = what.StartsWith("beard ", StringComparison.Ordinal);
        if (engine.Write(body.Id, record =>
            {
                if (beard) record.Strings["beard"] = what["beard ".Length..].Trim();
                else if (!fix) record.Strings["hair style"] = what;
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
        // Choice: also somebody of the world by a name only one living character has: a scenario cannot know the id of one it has spawned.
        CommandTarget who = call.WhoOfAll(0);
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
            ? string.Join(',', BoneFactors.Names.Append(BoneFactors.BreastTie).Where(side.Factors.ContainsKey).Select(n => $"{n}:{F(side.Factors[n])}"))
            : "none";
        string own = body.OwnRecord is null ? "none"
            : ReferenceEquals(body.OwnRecord, body.Record) || (side is not null && side.SameAs(LookSides.Of(body.OwnRecord))) ? "same"
            : side is null && LookSides.Of(body.OwnRecord) is null ? "same" : "other";
        call.Line($"look-side '{body.Name}' entry={(side is null ? "no" : "yes")} factors={factors} chest={side?.ChestStep ?? 0} navel={side?.NavelStep ?? 0} "
            + $"hidden={body.Hidden} own={own} shapes={BoneFactors.Applied - call.Host.ShapesMark}");

        // After the line: a scenario marks, changes what the character wears, and reads how many shapes that made.
        if (call.WordOr(1) == "mark") call.Host.ShapesMark = BoneFactors.Applied;
    }

    private static void OldLookOf(CommandCall call)
    {
        (CommandTarget who, _, LookBody body) = Target(call);
        OldSide? drawn = body.Side?.Old;
        call.Line(drawn is { } side ? $"old-look '{body.Name}' body={side.Body} last={side.Last}/{OldSide.Steps} muscle={side.Muscle} grey={side.Grey}/{OldSide.Steps} wear={body.Side?.Skin?.Wear ?? 0}/{Wear.Steps} face={side.Face}"
            : $"old-look '{body.Name}' none");
        call.Line(call.Host.Stoop.Bearings.TryGetValue(who.Id, out Bearing bears)
            ? FormattableString.Invariant($"old-bears '{body.Name}' back={bears.Back:0.0}/{bears.BackRun:0.0} knee={bears.Knee:0.0} legs={bears.LegsWalk:0.00}/{bears.LegsRun:0.00} arms={bears.ArmsWalk:0.00}/{bears.ArmsRun:0.00} swing={call.World.Stride.Expected(who.Id):0.00}")
            : $"old-bears '{body.Name}' as ever");
        if (body.Shown is not { Body.Record: { } record } shown || call.Host.Data is not { } data) return;

        // With the entry, as the engine works a shape out, and by the record alone.
        CharacterShapeInput now = CharacterShape.InputFor(data, shown);
        var sliders = CharacterShape.Sliders.Where(record.Floats.ContainsKey).ToDictionary(static s => s, s => record.Floats[s]);
        CharacterShapeResult with = CharacterShape.Compute(now, static _ => true), own = CharacterShape.Compute(now with { Sliders = sliders }, static _ => true);
        string Of(string bone) => FormattableString.Invariant($"{with.BoneSize[bone].X:0.000}/{own.BoneSize[bone].X:0.000}");
        call.Line($"old-drawn '{body.Name}' arm={Of("Bip01 L UpperArm")} thigh={Of("Bip01 L Thigh")} waist={Of("Bip01 Spine1")}");

        string nose = (body.Side?.Old?.Face == OldFace.Shek ? ChildLook.BonePrefix : "") + "long_nose";
        call.Line(FormattableString.Invariant($"old-head '{body.Name}' nose={shown.PoseWeights.GetValueOrDefault(nose):0.000}/{record.Floats.GetValueOrDefault(nose):0.000} bulges={shown.Bulges.Count} hair={shown.HairColour.X:0.00}/{shown.HairColour.Y:0.00}/{shown.HairColour.Z:0.00} ")
            + $"paint={Path.GetFileName(shown.Head?.GetPath("texture map")) ?? "-"} relief={Path.GetFileName(shown.Head?.GetPath("normal map")) ?? "-"}");
    }

    private static void Worn(CommandCall call)
    {
        (_, _, LookBody body) = Target(call);
        if (call.Count > 1 && call.Word(1) != "again") call.Fail("usage: " + call.Spec?.Usage);
        if (body.Shown is not { } shown) throw new CommandError($"'{body.Name}' is not drawn");

        foreach (string line in SkinUnderClothes.Explain(shown.Race, shown.Female, shown.Parts.Select(static p => p.Record).Where(static r => r.Type == Meitou.Data.Fcs.FcsRecordType.Armour).Distinct(), call.Count > 1))
            call.Line($"look-worn '{body.Name}' {line}");
    }

    private static void Record(CommandCall call)
    {
        (_, ILookWorld engine, LookBody body) = Target(call);
        if (call.Count > 1)
        {
            if (call.Word(1) is not ("layers" or "hidden")) call.Fail("usage: " + call.Spec?.Usage);

            call.Line(call.Word(1) == "layers"
                ? $"look-record '{body.Name}' layers={LayerText(engine.LayersOf(body.Id))}"
                : $"look-record '{body.Name}' hidden={Undrawn(body.Shown)} own={Undrawn(body.Own)} body={Path.GetFileName(body.Shown?.BodyMesh) ?? "-"}");
            return;
        }

        if (body.Record is not { } record) throw new CommandError($"'{body.Name}' has no look record");

        string Id(string key) => record.Strings.TryGetValue(key, out string? id) && id.Length > 0 ? id : "-";
        string Number(string key) => F(record.Floats.TryGetValue(key, out float value) ? value : null);
        string skin = record.Vector3S.TryGetValue("Skin Tone", out System.Numerics.Vector3 tone) ? $"{F(tone.X)}/{F(tone.Y)}/{F(tone.Z)}" : "-";

        // Choice: for an infant also the step of its bundle, how many numbers its record holds, and how many things it wears and holds, and what it is
        // drawn in without wearing it, which no other command tells. It answers by the key, so also for one that has no record of the mod's, which cok-look does not know.
        string bundle = Bundle.IsOn(record) ? $" bundle={F(record.Floats[Bundle.Key])} numbers={record.Floats.Count} things={call.World.Eligibility.Find(body.Id)?.Inventory?.Items.Count} drawn-in={string.Join('+', body.Parts.Where(part => part != body.Hair?.Name).Select(static part => part.Replace(' ', '_')))}" : "";
        // Below 3 the look is drawn with the hair of its age and not with the record's: the style that was asked for, and the one the look has.
        if (body.Side?.Hair is { } asked) bundle += $" age-hair={asked} drawn-hair={body.Hair?.StringId ?? "-"}";
        call.Line($"look-record '{body.Name}' hair={Id("hair style")} beard={Id("beard")} colour={Number("Hair Colour")}/{Number("Hair Saturation")}/{Number("Hair Brightness")} skin={skin}{bundle}");
    }

    private static string Undrawn(CharacterAppearance? look) => look?.HiddenRegions.ToString().Replace(", ", "+") ?? "-";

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

        // For a man with a beard the file that has its shading too (design/faceskin.md 3.8). A beard that cannot have one is worn without
        // freckles: then the mask of the step is named, which nothing sets.
        string? mask = plan is null ? null : FaceSkin.MaskFor(call.Host.InstallRoot, plan, skin, body.Beard)?.Target ?? plan.Mask;
        double? age = genes is not null ? FaceSkin.AgeOf(genes, world.Clock.Day) : child?.Model.BabyAge ?? child?.Model.DrawnAge;
        string own = state?.Freckles is float level ? $"level={F(level)} pattern={skin.Pattern} shift={state.BeardShift} age={F(age)}" : $"level=- pattern={skin.Pattern} shift=- age=-";
        return $"skin '{body.Name}' {own} stages={skin.Brow}/{skin.Beard} step={skin.Step} eye={plan?.Line.GrownEye ?? skin.GrownEye} disc={disc} "
            + $"variant={variant} mask={FileText(mask, body.Beard?.GetPath("head texture"))}";
    }

    private static void CreasesOf(CommandCall call)
    {
        (_, _, LookBody body) = Target(call);
        if (body.Side?.Skin is not { } skin) call.Fail($"'{body.Name}' has no face skin");

        skin = body.Side!.Skin!.Value;
        string? paint = body.Head?.GetPath("texture map"), relief = body.Head?.GetPath("normal map");
        CreasePlan? creases = FaceSkin.CreasesFor(call.Host.InstallRoot, body.Head, skin);
        string? made = creases is null ? null : creases.Paint?.Target ?? FaceSkin.PlanFor(call.Host.InstallRoot, body.Head, skin)?.Variant;
        double strength = creases is null ? 0 : FaceCurves.CreaseStrength(body.Female, skin.Crease);
        call.Line(string.Create(CultureInfo.InvariantCulture, $"creases '{body.Name}' step={skin.Crease} strength={strength:0.####} ")
            + $"paint={Map(made, paint)} relief={Map(creases?.Relief?.Target, relief)}");

        // Without a file of its own: the head's map, by its name.
        static string Map(string? file, string? named) => file is not null ? FileText(file, named) : named is { Length: > 0 } ? named[(named.LastIndexOfAny(['/', '\\']) + 1)..] : "-";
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
        call.RefuseInfant(who);
        CokWorld world = call.World;
        (Child? child, Genes? genes) = SkinOwner(world, who);
        ISkinState? state = genes is not null ? genes : child;
        if (state?.Freckles is null) call.Fail($"'{body.Name}' has no face skin of its own");

        set(state!);
        world.Touch();
        world.Looks.Request(who.Lasting!.Value, LookReason.Changed);

        // "The new cok-skin line": what the look asked for will show. It is drawn later in this same step, so "set" stands for the
        // files the character wears until then.
        SkinSide? due = genes is not null ? FaceSkin.SideFor(genes, world.Clock.Day) : FaceSkin.SideFor(child!, child!.Model.BabyAge ?? child.Model.DrawnAge);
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
        (CommandTarget who, ILookWorld engine, LookBody body) = Target(call);

        // Choice: refused as the others are, though design/tests.md 2.2 does not know this command: it writes a look. cok-key is not: it plants a
        // number as a save would have it, and infant-suspended needs that.
        call.RefuseInfant(who);
        var factors = new Dictionary<string, float>(StringComparer.Ordinal);
        var sliders = new List<(string Name, float Value)>();
        foreach ((string name, float value) in Pairs(call))
        {
            if (name == BoneFactors.BreastTie)
            {
                // Not one of the names: 0 is none and 100 the whole tie (V187). Never a slider of the record.
                if (value > 0) factors[name] = value;
            }
            else if (Array.IndexOf(BoneFactors.Names, name) < 0) sliders.Add((name, value));
            else if (value != 100f) factors[name] = value;
        }

        // The steps of the painted maps stay as they are: this command writes sliders and factors only.
        var side = new LookSide(BoneFactors.Available ? factors : new Dictionary<string, float>(StringComparer.Ordinal),
            body.Side?.ChestStep ?? 0, body.Side?.NavelStep ?? 0, body.Side?.Skin) { Shek = body.Side?.Shek ?? false };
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

    private static void HairUnderHat(CommandCall call)
    {
        (_, ILookWorld engine, LookBody body) = Target(call);
        if (call.WordOr(1) is { } word && HatHairModeOf(word) is { } choice)
        {
            if (engine.ChooseHatHair(body.Id, choice) is { } reason) call.Fail(reason);

            call.Line($"hat-hair '{body.Name}' {word}: ordered");
            return;
        }

        if (engine.HatHairOf(body.Id) is not { } hair) throw new CommandError($"{body.Name} is not in the world");

        static string Look(HeadgearHairMode mode, bool drawn) => $"{mode}/{(drawn ? "hair" : "no-hair")}";
        call.Line($"hat-hair '{body.Name}' choice={hair.Choice} shown={Look(hair.Shown, hair.ShownHair)} own={(hair.Own is { } own ? Look(own, hair.OwnHair) : "none")}");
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
        if (arguments.Count < 2 || arguments[0] is not ("girl" or "boy" or "shek-girl" or "shek-boy")) call.Fail("usage: " + CurveUsage);

        bool female = arguments[0].EndsWith("girl", StringComparison.Ordinal), shek = arguments[0].StartsWith("shek-", StringComparison.Ordinal);
        double age = 0;
        bool one = arguments.Count > 2
            && double.TryParse(arguments[^1], NumberStyles.Float, CultureInfo.InvariantCulture, out age);
        string key = string.Join(' ', arguments.Skip(1).Take(arguments.Count - (one ? 2 : 1)));

        if (!GrowthCurve.IsModelled(female, shek, key))
            call.Fail($"{arguments[0]} has no modelled key '{key}' (keys: {string.Join(", ", GrowthCurve.ModelledKeys(female, shek))})");

        IEnumerable<double> ages = one ? [age] : Enumerable.Range(3, 16).Select(a => (double)a);
        return string.Join('\n', ages.Select(a => string.Create(CultureInfo.InvariantCulture,
            $"curve {arguments[0]} {key} {a} = {GrowthCurve.Value(female, shek, key, a):F3}")));
    }
}
