using System.Globalization;
using Meitou.Data.Characters;
using Meitou.Data.Fcs;
using Meitou.Simulation;
using Meitou.Simulation.Editing;

namespace MeitouChildrenOfKenshi;

/// <summary>
/// The commands of the limited editor (interface unit E1; design/tests.md 3 and 5.5): what the open character editor offers, and two for tests.
/// Choice: <c>cok-editor-look</c> and <c>cok-editor-send</c> are not in the design. "Everything else is as kept, hidden values included"
/// (<c>edit-child-*</c>) needs the whole look compared, which no command shows; and the simulator has no editor, so there the two orders the
/// editor gives the world are sent by hand.
/// </summary>
internal static class EditorCommands
{
    // The look's texts a confirm can carry; every other name is a slider.
    private static readonly string[] Texts = [ChildEdit.Style, "beard", "head", "idle stance"];

    internal static void Add(CommandTable table)
    {
        table.Add(new CommandSpec("cok-editor-rows", "cok-editor-rows",
            "what the open character editor offers for the character it shows: whether it is limited, as for a growing child, whether it is the free screen of a child that has joined, "
            + "and every row of its three tabs; and for whom that screen is to open next",
            CommandClass.R, Rows));

        table.Add(new CommandSpec("cok-editor-look", "cok-editor-look <who> keep|compare",
            "keeps a copy of a character's whole look, or names every value that differs from the copy now, for a test", CommandClass.T, Look));

        table.Add(new CommandSpec("cok-editor-send", "cok-editor-send <who> open|free|closed|confirm|far|paid [<name>=<value>[;<name>=<value>...]]",
            "sends the orders the game's character editor gives: opened, opened as the free screen, closed, or CONFIRM with these values changed (name, hair style, any slider, or look=<who> for another character's whole look, as IMPORT takes one); "
            + "far and paid confirm at a surgeon who is not there, unpaid, which the game refuses, and paid, which it takes since Meitou 0.56.0, for a test", CommandClass.T, Send));
    }

    /// <summary>
    /// <c>cok-editor-rows</c>.
    /// Choice: behind what the design gives it a line that names the child for whom the free screen is to open, while there is one. The simulator
    /// has no screens, and in the game too nothing else shows a child that waits because the game has another screen open.
    /// </summary>
    private static void Rows(CommandCall call)
    {
        if (call.Host.Editor.Shown is not { } shown)
        {
            call.Line("no editor");
        }
        else
        {
            call.Line($"editor '{shown.Name}' limited={(shown.Limited ? "yes" : "no")} free={(shown.Free ? "yes" : "no")}");
            foreach ((EditorTab tab, string label) in shown.Rows) call.Line($"editor row {tab}| {label}");
        }

        if (call.World.FreeScreen.Due is { } due) call.Line($"editor due '{call.World.LookEngine?.Look(due)?.Name}'");
    }

    private static void Look(CommandCall call)
    {
        (CommandTarget who, _, LookBody body) = LookCommands.Target(call);
        if (body.Record is not { } record) throw new CommandError($"'{body.Name}' has no look record");

        Dictionary<CharacterId, FcsRecord> copies = call.World.Edits.ForTest;
        switch (call.Word(1))
        {
            case "keep":
                copies[who.Id] = CharacterDraft.Copy(record);
                call.Line($"editor-look '{body.Name}': kept");
                break;
            case "compare":
                if (!copies.TryGetValue(who.Id, out FcsRecord? copy)) throw new CommandError($"no look of '{body.Name}' is kept");

                var changed = ChildEdit.Differences(copy, record);
                call.Line(changed.Count == 0
                    ? $"editor-look '{body.Name}': the same"
                    : $"editor-look '{body.Name}': {string.Join("; ", changed.Select(static d => $"{d.Key} {d.Before} -> {d.After}"))}");
                break;
            default:
                call.Fail("usage: " + call.Spec?.Usage);
                break;
        }
    }

    /// <summary>
    /// <c>cok-editor-send</c>: queued as the editor itself queues them, so in a pause the next paused step takes them. In the simulator that is
    /// the one of the next command.
    /// </summary>
    private static void Send(CommandCall call)
    {
        (CommandTarget who, ILookWorld engine, LookBody body) = LookCommands.Target(call);
        string what = call.Word(1);
        long tick = call.Host.Tick;
        SimCommand order;
        switch (what)
        {
            case "open":
                order = new InPlayEditorOpened([who.Id]) { Tick = tick };
                break;
            case "free":
                call.Host.Enqueue(new InPlayEditorOpened([who.Id]) { Tick = tick });
                order = new FreeScreenOpened(who.Id) { Tick = tick };
                break;
            case "closed":
                order = new CokEditorClosed { Tick = tick };
                break;
            case "confirm" or "far" or "paid":
                if (body.Record is not { } record) throw new CommandError($"'{body.Name}' has no look record");

                (FcsRecord look, string name) = Changed(call, engine, CharacterDraft.Copy(record), body.Name);
                order = new EditCharacter(who.Id, look, name, what == "confirm" ? EditKind.Recruit : EditKind.Surgery) { Paid = what != "far", Tick = tick };
                break;
            default:
                throw new CommandError("usage: " + call.Spec?.Usage);
        }

        call.Host.Enqueue(order);
        call.Line($"editor-send '{body.Name}' {what}: ordered");
    }

    private static (FcsRecord Look, string Name) Changed(CommandCall call, ILookWorld engine, FcsRecord look, string name)
    {
        foreach (string part in call.Rest(2).Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            int at = part.IndexOf('=');
            if (at <= 0) throw new CommandError($"'{part}' is not <name>=<value>");

            string key = part[..at].Trim(), value = part[(at + 1)..].Trim();
            if (key == "name")
            {
                name = value;
            }
            else if (key == "look")
            {
                IReadOnlyList<CommandTarget> named = call.Engine?.PlayerNamed(value) ?? [];
                if (named is not [var other] || engine.Look(other.Id) is not { Record: { } theirs }) throw new CommandError($"no character '{value}'");

                look = CharacterDraft.Copy(theirs);
            }
            else if (Texts.Contains(key))
            {
                look.Strings[key] = value;
            }
            else
            {
                look.Floats[key] = float.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out float number)
                    ? number
                    : throw new CommandError($"'{part}' is not <name>=<number>");
            }
        }

        return (look, name);
    }
}
