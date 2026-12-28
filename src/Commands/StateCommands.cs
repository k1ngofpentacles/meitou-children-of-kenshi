using System.Globalization;
using Meitou.Data.Fcs;

namespace MeitouChildrenOfKenshi;

/// <summary>
/// The commands of design/state.md 10.2 that the built units can answer: <c>cok-state</c> in its six forms and <c>cok-dice</c>
/// (7.4; decision V73 f), <c>cok-key</c>, <c>cok-forget</c>, <c>cok-people</c>, <c>cok-related</c>, <c>cok-kept</c>, <c>cok-kept-take</c> and
/// <c>cok-keep</c> (V210).
/// </summary>
internal static class StateCommands
{
    private const string StateUsage = "cok-state [dump <who>|restart|roundtrip|corrupt|newer|cut [behind]]";
    private const string KeyUsage = "cok-key <who> f|s|b|v <key> <value>";
    private const string PeopleUsage = "cok-people [<who>]";
    private const string KeepUsage = "cok-keep [<who>|<name>]";
    private const string DiceUsage = "cok-dice <Kind> <v> ...|<Kind> const <v>|<Kind> seq <k>|load <n>|off|check";

    internal static void Add(CommandTable table)
    {
        table.Add(new CommandSpec("cok-state", StateUsage,
            "what the mod keeps for this game: the counts, one character's saved fields, or restart to start afresh when the mod has paused itself "
            + "(corrupt, newer and cut are test commands)", CommandClass.R, State)
        {
            // restart stands for the way out the notice of a suspended world names, so it is never locked; the three faults are tests.
            ClassOf = static words => words.Count == 0 ? CommandClass.R : words[0] switch
            {
                "restart" => CommandClass.P,
                "corrupt" or "newer" or "cut" => CommandClass.T,
                _ => CommandClass.R,
            },
        });

        table.Add(new CommandSpec("cok-key", KeyUsage,
            "puts a value as the original scripts kept it (f number, s text, b true or false, v three numbers x,y,z) into a character's look, for a test",
            CommandClass.T, Key)
        {
            StepOf = static _ => CommandStep.Step4,
            Check = static call => KeyOf(call),
        });

        table.Add(new CommandSpec("cok-forget", "cok-forget <who>",
            "forgets a character, so that the next step takes over what the original scripts kept in its look, as at first sight, for a test",
            CommandClass.T, ForgetWho));

        table.Add(new CommandSpec("cok-people", PeopleUsage, "the persons of the family tree, or one character's, with parents and foreign keys",
            CommandClass.R, People));

        table.Add(new CommandSpec("cok-related", "cok-related <a> <b>", "whether two characters are too closely related to have a child together, and through whom",
            CommandClass.P, Related));

        table.Add(new CommandSpec("cok-keep", KeepUsage,
            "those who left you and are protected while nobody is near: where they are and whether the game keeps their squad", CommandClass.R, Keep));

        table.Add(new CommandSpec("cok-kept", "cok-kept <who>", "the look a character passes on to children, kept since the mod first saw it as an adult",
            CommandClass.R, static call =>
            {
                CommandTarget who = call.Who(0);
                call.Line(KeptLine(who.Name, who.Lasting is long lasting ? call.World.Kept.GetValueOrDefault(lasting) : null));
            }));

        table.Add(new CommandSpec("cok-kept-take", "cok-kept-take <who>", "takes the look a character passes on anew from its present look, for a test",
            CommandClass.T, KeptTake));

        table.Add(new CommandSpec("cok-dice", DiceUsage,
            "fixes the draws of one kind (a list of numbers from 0 to below 1, one number, or a sequence), fixes the number of the load, "
            + "ends all of it, or checks the arithmetic", CommandClass.T, Dice)
        {
            // The number of the load is held by the mod object and given before a world's first tick; the check reads fixed
            // numbers (decision V73 a 5 names cok-dice load). A list belongs to a world.
            NeedsWorld = static words => words.Count == 0 || words[0] is not ("load" or "check" or "off"),
        });
    }

    /// <summary>The key and what sets it. The words are read before the command is noted, so a wrong one is its error at once.</summary>
    private static (string Key, string Value, Action<FcsRecord> Set) KeyOf(CommandCall call)
    {
        string key = call.Word(2), value = call.Word(3);
        switch (call.Word(1))
        {
            case "f":
                float number = TestCommands.Single(call, 3);
                return (key, number.ToString(CultureInfo.InvariantCulture), look => look.Floats[key] = number);

            case "s":
                // A text can have blanks in it.
                string text = call.Rest(3);
                return (key, text, look => look.Strings[key] = text);

            case "b" when value is "true" or "false":
                return (key, value, look => look.Bools[key] = value == "true");

            case "v":
                float[] three = [.. value.Split(',').Select(part => float.TryParse(part, NumberStyles.Float, CultureInfo.InvariantCulture, out float n) ? n : float.NaN)];
                if (three.Length != 3 || !three.All(float.IsFinite)) call.Fail($"'{value}' is not three numbers x,y,z");
                return (key, value, look => look.Vector3S[key] = new System.Numerics.Vector3(three[0], three[1], three[2]));

            default:
                throw new CommandError("usage: " + KeyUsage);
        }
    }

    private static void Key(CommandCall call)
    {
        (_, ILookWorld engine, LookBody body) = LookCommands.Target(call);
        (string key, string value, Action<FcsRecord> set) = KeyOf(call);
        TestCommands.WriteLook(call, engine, body, set);
        call.Line($"key {body.Name} {key} = {value}");
    }

    /// <summary>It changes only the mod's own data, so it acts at once; the import comes with the next step (design/state.md 10.2).</summary>
    private static void ForgetWho(CommandCall call)
    {
        NotSuspended(call.World);
        CommandTarget who = call.WhoOfAll(0);

        // Choice: refused for a character that is not in the world: nothing could import it again.
        if (who.Id.IsNone) call.Fail($"{who.Label} is not in the world");
        call.World.ForgetForTest(who.Id, (call.World.Growth.Engine ?? throw new CommandError(CommandTable.NotReadyError)).Lasting(who.Id));
        call.Line($"forgotten {who.Name}");
    }

    /// <summary>design/tests.md 3: <c>person &lt;key&gt; name=&lt;n&gt; father=&lt;key or -&gt; mother=&lt;key or -&gt; known=&lt;yes|no&gt; dead=&lt;yes|no&gt;
    /// aliases=&lt;list&gt;</c>, one line for each person in the order of the table, or the line of one character's person.</summary>
    private static void People(CommandCall call)
    {
        PeopleRegistry people = call.World.People;
        if (call.Count == 0)
        {
            // Choice: without a person there is one line that says so, so that the answer is never empty.
            if (people.Count == 0) call.Line("people: none");
            foreach (Person person in people.Table.Values) call.Line(PersonLine(people, person));
            return;
        }

        CommandTarget who = call.WhoOfAll(0);

        // Choice: a character without a person is an answer and no error ("cok-people shows that the stranger that came of age has
        // no person", design/npc.md, npc-mature), in the form of cok-state dump's "in no table".
        call.Line(who.Lasting is long lasting && people.Find(lasting) is { } found ? PersonLine(people, found) : $"person {who.Label}: none");
    }

    /// <summary>design/state.md 10.2: <c>related: &lt;a&gt; and &lt;b&gt; via &lt;name&gt; (&lt;depth&gt;, &lt;depth&gt;)</c> or <c>related: &lt;a&gt; and &lt;b&gt; no</c>, by
    /// the setting for the number of generations. It only reads.</summary>
    private static void Related(CommandCall call)
    {
        PeopleRegistry people = call.World.People;
        CommandTarget a = call.Who(0), b = call.Who(1);
        string pair = $"related: {a.Name} and {b.Name}".ReplaceLineEndings(" ");

        // Choice: a character without a lasting id is in no table, so it is a founder: related to nobody but itself, and this gives none.
        if (a.Lasting is not long one || b.Lasting is not long two)
        {
            call.Line(a.Id == b.Id && !a.Id.IsNone ? $"{pair} via {a.Name.ReplaceLineEndings(" ")} (0, 0)" : $"{pair} no");
            return;
        }

        if (!people.Related(PersonId.Of(one), PersonId.Of(two), call.World.Settings.KinGenerations, out PersonId shared, out int depthA, out int depthB))
        {
            call.Line($"{pair} no");
            return;
        }

        // Choice: an ancestor who is only a key of an old save has no name, so the key stands for it.
        string name = people.Find(shared) is { } person ? people.NameOf(person) : shared.Lasting is long lasting ? people.NameOf(lasting) : "";
        call.Line($"{pair} via {(name.Length > 0 ? name.ReplaceLineEndings(" ") : shared.Text)} ({depthA}, {depthB})");
    }

    /// <summary>The setting and everybody of the list who is away, one line each; or one person's line, whoever it is.
    /// Choice: a name is looked for among all persons the mod knows, not only among the player's characters as elsewhere (design/tests.md 2.3):
    /// those this command is about are nobody's of the player's any more.</summary>
    private static void Keep(CommandCall call)
    {
        KeepOutside keep = call.World.Keep;
        if (call.Count == 0)
        {
            call.Line(keep.Summary());
            foreach (long lasting in keep.Away().ToList()) call.Line(keep.Line(lasting));
            return;
        }

        List<long> named = [.. keep.Named(call.Rest(0))];
        if (named.Count == 0) named.Add(call.Who(0).Lasting ?? throw new CommandError($"'{call.Word(0)}' is in no table of the mod"));
        foreach (long lasting in named) call.Line(keep.Line(lasting));
    }

    /// <summary>It changes only the mod's own data, so it acts at once (design/state.md 10.2).</summary>
    private static void KeptTake(CommandCall call)
    {
        CokWorld world = call.World;
        NotSuspended(world);
        CommandTarget who = call.Who(0);
        if (world.Growth.Engine is not { } engine || world.LookEngine is not { } looks) throw new CommandError(CommandTable.NotReadyError);

        // Choice: the three errors for a character whose look step 3 never takes; the design words only the one of a look not to be
        // taken yet.
        if (engine.Body(who.Id) is not { } body) throw new CommandError($"{who.Label} is not in the world");
        if (!body.Player || body.Dead) call.Fail($"{who.Label} is no living character of the player's");
        if (world.KeptLooks.Waits(body)) call.Fail("no adult look to keep yet");
        if (!body.Humanoid || looks.Look(who.Id)?.Record is not { } record) throw new CommandError($"{who.Label} has no look to keep");

        call.Line(KeptLine(body.Name, world.KeptLooks.Take(engine.Lasting(who.Id), record)));
    }

    // Choice: the numbers as cok-state dump writes them, whole, so that two answers that are the same are the same look.
    private static string KeptLine(string name, KeptLook? kept) => kept is null
        ? $"kept: {name} none"
        : string.Create(CultureInfo.InvariantCulture,
            $"kept: {name} numbers={kept.Floats.Count} skin={(kept.Skin is { } skin ? $"{skin.X},{skin.Y},{skin.Z}" : "none")} head={kept.Head ?? "none"} "
            + $"freckles={kept.Freckles?.ToString(CultureInfo.InvariantCulture) ?? "none"} pattern={kept.Pattern} beard={kept.BeardShift} day={kept.TakenDay}");

    private static string PersonLine(PeopleRegistry people, Person person)
    {
        // Choice: the aliases are joined by commas, and - stands for none, as it does for a parent.
        // Choice: the name is the one a text shows (design/state.md 6.5), so the live one for a person whose character is in the
        // world and not dead; the stored name of a person with a lasting id is in cok-state dump (one known only by a key is shown
        // by its stored name here).
        string aliases = string.Join(',', people.AliasesOf(person.Id));
        return $"person {person.Id.Text} name={people.NameOf(person).ReplaceLineEndings(" ")} father={person.Father?.Text ?? "-"} mother={person.Mother?.Text ?? "-"} "
            + $"known={(person.Known is { Count: > 0 } ? "yes" : "no")} dead={(person.Dead ? "yes" : "no")} aliases={(aliases.Length > 0 ? aliases : "-")}";
    }

    private static void State(CommandCall call)
    {
        CokWorld world = call.World;
        switch (call.WordOr(0))
        {
            case null:
                call.Line($"state children={world.NpcChildren.OwnCount} women={world.Women.Count} genes={world.Genes.Count} people={world.People.Count} "
                    + $"families={world.Families.Count} seen={world.Seen.Count} origin={world.Origin} suspended={world.Suspended ?? "no"} kept={world.Kept.Count}");
                break;

            case "dump":
                // Choice: also a child of the world by a name only one living character has, as cok-npc meet takes it.
                CommandTarget who = call.WhoOfAll(1);
                if (who.Lasting is not long lasting) call.Fail($"{who.Label} has no lasting id: the mod keeps nothing for it");

                IReadOnlyList<string> lines = StateDump.Lines(world.Tables, who.Lasting!.Value);

                // Choice: a character that no table has gets one line that says so, so that the answer is never empty.
                if (lines.Count == 0) call.Line($"dump {who.Label}: in no table");
                foreach (string line in lines) call.Line(line);
                break;

            case "restart":
                // Noted, and carried out at the beginning of the next step, before the test of Suspended: it gives lasting ids,
                // which the engine refuses in a pause that follows a save (design/state.md 4.4). The answer is that it was noted;
                // the event line "started:" comes with that step.
                world.NoteRestart();
                call.Line("restarted");
                break;

            case "roundtrip":
                NotSuspended(world);
                call.Line(Roundtrip(world));
                break;

            case "corrupt":
                NotSuspended(world);
                world.FaultNextWrite(new StateWriteFaults(CorruptChildren: true));
                call.Line("next write: corrupt");
                break;

            case "newer":
                NotSuspended(world);
                world.FaultNextWrite(new StateWriteFaults(Newer: true));
                call.Line("next write: newer");
                break;

            case "cut":
                // Choice: a test command damages the data file on disk between the save and the load, the first of the two ways V145
                // names; the scenario runner has no step for it. It acts on the next save that is written, also by a paused mod.
                bool behind = call.WordOr(1) == "behind";
                if (call.Count > (behind ? 2 : 1)) call.Fail("usage: " + StateUsage);

                call.Host.DamageNextSave(behind ? DataFileFault.CutBehind : DataFileFault.Cut);
                call.Line(behind ? "next save: data file cut behind the entry" : "next save: data file cut");
                break;

            default:
                call.Fail("usage: " + StateUsage);
                break;
        }
    }

    /// <summary>Choice: while the mod is suspended a write gives back the bytes that were read and never the tables, so these
    /// three forms have nothing to act on and answer the error of a suspended world.</summary>
    private static void NotSuspended(CokWorld world)
    {
        if (world.Suspended is not null) throw new CommandError(CommandTable.PausedError);
    }

    /// <summary>Writes to memory, reads back into new tables, writes again (design/state.md 10.2).</summary>
    internal static string Roundtrip(CokWorld world)
    {
        byte[] first = world.Bytes();
        StateReadResult read = StateReader.Read(first);

        // Choice: what the line says when the bytes just written cannot be read; the design names only a section.
        if (read.Tables is null) return $"roundtrip: differs in the reading ({read.Detail})";

        byte[] second = StateWriter.Write(read.Tables, world.Host.Version, world.Clock.Day);
        if (first.AsSpan().SequenceEqual(second)) return $"roundtrip: same {first.Length} bytes";

        (StateHeader headA, List<StateSection> a) = StateStream.Split(first);
        (StateHeader headB, List<StateSection> b) = StateStream.Split(second);
        if (headA != headB) return "roundtrip: differs in header";

        for (int i = 0; i < Math.Max(a.Count, b.Count); i++)
        {
            if (i >= a.Count || i >= b.Count || a[i].Name != b[i].Name || !a[i].Payload.AsSpan().SequenceEqual(b[i].Payload))
                return $"roundtrip: differs in {(i < a.Count ? a[i].Name : b[i].Name)}";
        }

        return "roundtrip: differs in the frame";
    }

    private static void Dice(CommandCall call)
    {
        Dice dice = call.World.Dice;
        string first = call.Word(0);
        switch (first)
        {
            case "off":
                dice.Off();
                call.Line("dice: off");
                return;

            case "check":
                IReadOnlyList<string> bad = MeitouChildrenOfKenshi.Dice.Check();

                // "dice: check ok or the first row that differs" (design/state.md 7.4).
                if (bad.Count > 0) call.Fail("dice: check: " + bad[0]);
                call.Line("dice: check ok");
                return;

            case "load":
                string word = call.Word(1);
                bool hex = word.StartsWith("0x", StringComparison.OrdinalIgnoreCase);
                if (!ulong.TryParse(hex ? word[2..] : word, hex ? NumberStyles.AllowHexSpecifier : NumberStyles.None, CultureInfo.InvariantCulture, out ulong number))
                    call.Fail($"'{word}' is not a number of a load (a whole number from 0, or 0x and hex digits)");

                call.Host.Dice.FixedLoad = number;

                // Choice: the line; decision V73 f gives no text ("a line with the number that is now in force", design/tests.md 3.3).
                call.Line(string.Create(CultureInfo.InvariantCulture, $"dice: load {dice.LoadNumber}"));
                return;
        }

        // The name as DrawKind spells it and nothing else: TryParse also reads a number, a sign and a list with commas, which it joins.
        if (!Enum.TryParse(first, ignoreCase: false, out DrawKind kind) || !Enum.IsDefined(kind) || kind.ToString() != first)
            call.Fail($"no draw kind '{first}' (kinds: {string.Join(", ", Enum.GetNames<DrawKind>())})");

        switch (call.Word(1))
        {
            case "const":
                double value = Listed(call, call.Word(2));
                dice.SetConst(kind, value);

                // Choice: the lines of const and seq; the design gives one only for a list.
                call.Line(string.Create(CultureInfo.InvariantCulture, $"dice: {kind} const {value:R}"));
                return;

            case "seq":
                long k = call.Whole(2);
                dice.SetSeq(kind, k);
                call.Line(string.Create(CultureInfo.InvariantCulture, $"dice: {kind} seq {k}"));
                return;
        }

        // Numbers separated by blanks or commas, each at least 0 and below 1.
        double[] values = [.. call.Rest(1).Split([' ', ','], StringSplitOptions.RemoveEmptyEntries).Select(text => Listed(call, text))];
        dice.SetList(kind, values);
        call.Line($"dice: {kind} {values.Length} values");
    }

    private static double Listed(CommandCall call, string text)
    {
        if (!double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out double value)) call.Fail($"'{text}' is not a number");
        if (!MeitouChildrenOfKenshi.Dice.Listable(value)) call.Fail($"{text} is not at least 0 and below 1");

        return value;
    }
}
