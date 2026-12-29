using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using Meitou.Simulation;

namespace MeitouChildrenOfKenshi;

/// <summary>
/// The one command type of the mod (design/tests.md 2.2): every <c>cok-</c> console command is queued as this record and handled in
/// step 1 of the mod's system. It is a paused command, so it is taken while the game is paused too. <see cref="Tag"/> is the last
/// word of the line when that began with <c>@</c>, without the <c>@</c>; the console callback has removed it from the words.
/// </summary>
public sealed record CokCommand(string Verb, string[] Arguments, string? Tag) : SimCommand, IPausedCommand;

/// <summary>The class of a command (design/tests.md 3): R reads or only tells; P is a function the originals gave players on the
/// console, or its replacement; T changes state for a test and is locked until <c>cok-test on</c>.</summary>
public enum CommandClass
{
    R,
    P,
    T,
}

/// <summary>When a command is carried out (design/tests.md 2.2, rules 5 to 7).</summary>
public enum CommandStep
{
    /// <summary>In step 1, also in a pause: it shows something or changes only the mod's own numbers.</summary>
    AtOnce,

    /// <summary>It changes the world: noted in step 1, carried out in step 4 of the next <c>SlowWorld</c>. Not in a suspended world.</summary>
    Step4,

    /// <summary>The content area's commands: noted, and carried out in step 3b, which runs in a suspended world too.</summary>
    Step3b,
}

/// <summary>
/// A character a command names (design/tests.md 2.3). <see cref="Id"/> is none for a character that is not in the world and that
/// the mod's tables still know; <see cref="Lasting"/> is null for one that was never given a lasting id.
/// </summary>
public readonly record struct CommandTarget(CharacterId Id, long? Lasting, string Name)
{
    /// <summary><c>#</c> and the lasting id, unsigned as in <see cref="PersonId"/>; without one, the engine's id as <c>c:slot.generation</c>.</summary>
    public string Label => Lasting is long lasting
        ? "#" + unchecked((ulong)lasting).ToString(CultureInfo.InvariantCulture)
        : string.Create(CultureInfo.InvariantCulture, $"c:{Id.Slot}.{Id.Generation}");
}

/// <summary>
/// What a command asks of the engine's world. <c>CokSystem</c> answers from the world it was handed; the offline program answers
/// from a list. Asked only in the serial phases of the mod's system.
/// </summary>
public interface ICommandWorld
{
    /// <summary>The player's selection as the simulation has it.</summary>
    IReadOnlyList<CharacterId> Selected { get; }

    CommandTarget? Find(CharacterId id);

    /// <summary>What another mod is told about a character through <see cref="ChildrenApi"/>, asked the way another mod asks: the type and
    /// its members found by name. Null where there is no game to ask in.</summary>
    (bool Child, double? AgeYears)? AskAsAnotherMod(CharacterId id) => null;

    /// <summary>The character in the world with this lasting id, dead or alive.</summary>
    CommandTarget? FindLasting(long lasting);

    /// <summary>The characters of a player's faction with exactly this name.</summary>
    IReadOnlyList<CommandTarget> PlayerNamed(string name);

    /// <summary>Every living character of that name, a player's or not: for <c>cok-recruit</c>, whose character is in no player's
    /// faction.</summary>
    IReadOnlyList<CommandTarget> Named(string name);

    /// <summary>The engine's own hours (day x 24 + time of day), without the test offset of the mod's clock.</summary>
    double GameHours { get; }

    /// <summary>Gives a character a name by the engine's own rule for a typed name (blanks at the ends taken off, cut to its longest
    /// length). Returns the name the character then has; null when the id names nobody or nothing is left of the name.</summary>
    string? Rename(CharacterId id, string name);

    /// <summary>Orders the engine's own dismissal of a character from the player's faction, for the next tick or paused frame, as the
    /// player's hand does (design/tests.md 2.3, <c>cok-dismiss</c>). Returns the reason it could not, or null.</summary>
    string? Dismiss(CharacterId id);

    /// <summary>What the character would pass on if it were read as a parent now (<see cref="ParentValues.Read"/>). Null for one that is
    /// not in the world or has no look record.</summary>
    ParentValues? Parent(CharacterId id);

    /// <summary>Orders the engine's own debug recruitment for the next tick: the character joins the host player's faction and
    /// squad (<c>cok-recruit</c>). Returns the reason it could not, or null.</summary>
    string? Recruit(CharacterId id);
}

/// <summary>A command could not act: the reason becomes its <c>error:</c> line (<see cref="CommandCall.Fail"/>).</summary>
public sealed class CommandError(string reason) : Exception(reason);

/// <summary>One command of the table: what the console shows of it, its class, and what it does.</summary>
public sealed class CommandSpec(string verb, string usage, string help, CommandClass @class, Action<CommandCall> run)
{
    public string Verb { get; } = verb;

    public string Usage { get; } = usage;

    public string Help { get; } = help;

    /// <summary>The class of the command as <c>cok-help</c> shows it.</summary>
    public CommandClass Class { get; } = @class;

    public Action<CommandCall> Run { get; } = run;

    /// <summary>A command can have two classes; the test is then made on its words (design/tests.md 2.2, rule 8).</summary>
    public Func<IReadOnlyList<string>, CommandClass> ClassOf { get; init; } = _ => @class;

    /// <summary>False for words that read or change only fixed tables or what belongs to the run of the game: such a command acts
    /// in a world that was never told ready (decision V73 a 5).</summary>
    public Func<IReadOnlyList<string>, bool> NeedsWorld { get; init; } = static _ => true;

    public Func<IReadOnlyList<string>, CommandStep> StepOf { get; init; } = static _ => CommandStep.AtOnce;

    /// <summary>For a noted command: run when it is noted, before <c>queued</c>, so that wrong words are an error of the command
    /// itself and not a line some ticks later. It changes nothing.</summary>
    public Action<CommandCall>? Check { get; init; }

    /// <summary>For a command that tells what is on the screen: its lines, asked for on the host's thread, which is the one that draws
    /// (design/tests.md 2.2, <c>cok-panel-text</c>). Null for every other one, which is queued.</summary>
    public Func<CokHost, IEnumerable<string>>? OnHost { get; init; }
}

/// <summary>
/// The verbs of the mod's commands and the rules every one of them follows (design/tests.md 2.2 and 2.3): the tag, the lines
/// <c>done</c> and <c>error:</c>, the lock of the test commands, the answer of a world that is not ready or is suspended, and the
/// commands that are noted and carried out later. One table for the run of the game, held by <see cref="CokHost"/>.
/// </summary>
public sealed class CommandTable
{
    public const string LockedError = "test commands are off (cok-test on)";
    public const string NotReadyError = "the world is not ready";
    public const string PausedError = "the mod is paused for this save";

    /// <summary>What the console prints for a command: it runs on the host's thread and may only queue, so it never has the answer.
    /// Choice: this text; no text says what the console shows.</summary>
    public const string ConsoleReply = "sent; the answer is in the log (lines with [cok])";

    private readonly Dictionary<string, CommandSpec> _byVerb = new(StringComparer.Ordinal);
    private readonly List<CommandSpec> _specs = [];

    /// <summary>In the order they were added, which is the order of <c>cok-help</c>.</summary>
    public IReadOnlyList<CommandSpec> Specs => _specs;

    public void Add(CommandSpec spec)
    {
        _byVerb.Add(spec.Verb, spec);
        _specs.Add(spec);
    }

    public CommandSpec? Find(string verb) => _byVerb.GetValueOrDefault(verb);

    /// <summary>The command for the words typed after a verb: a last word that begins with <c>@</c> is the tag and is taken off.</summary>
    public static CokCommand Make(string verb, IReadOnlyList<string> words, long tick)
    {
        string? tag = words.Count > 0 && words[^1].Length > 1 && words[^1][0] == '@' ? words[^1][1..] : null;
        return new CokCommand(verb, [.. words.Take(tag is null ? words.Count : words.Count - 1)], tag) { Tick = tick };
    }

    /// <summary>What the console's callback does with a command that was typed: it is queued, and step 1 of the mod's system answers it. One that
    /// tells what is on the screen is answered here, by the same rule of the tag, <c>done</c> and <c>error:</c>.</summary>
    internal static void Give(CommandSpec spec, CokCommand command, CokHost host, Action<SimCommand> enqueue)
    {
        if (spec.OnHost is not { } lines)
        {
            enqueue(command);
            return;
        }

        string tag = command.Tag is null ? "" : $"@{command.Tag} ";
        try
        {
            foreach (string line in lines(host)) host.Log(tag + line);
            if (command.Tag is not null) host.Log(tag + "done");
        }
        catch (Exception e)
        {
            host.Log($"{tag}error: {e.GetType().Name}: {e.Message.ReplaceLineEndings(" ")}");
        }
    }

    /// <summary>The verb as an answer names it, without <c>cok-</c>.
    /// Choice: design/tests.md 2.2 gives only the pattern <c>&lt;verb&gt; queued</c>; every other answer line names its command so.</summary>
    public static string Short(string verb) => verb.StartsWith("cok-", StringComparison.Ordinal) ? verb[4..] : verb;

    /// <summary>
    /// Step 1: one command that is due. It acts at once, or is noted for step 4 or 3b of the next <c>SlowWorld</c>. Nothing it
    /// throws leaves this method.
    /// </summary>
    /// <param name="engine">Null when the system has no engine world yet.</param>
    public void Take(CokCommand command, CokWorld world, ICommandWorld? engine)
    {
        var call = new CommandCall(world, command, _byVerb.GetValueOrDefault(command.Verb)) { Engine = engine };
        try
        {
            CommandSpec spec = call.Spec ?? throw new CommandError($"no command '{command.Verb}'");
            IReadOnlyList<string> words = call.Arguments;
            if (spec.ClassOf(words) == CommandClass.T && !world.Host.TestOn) throw new CommandError(LockedError);

            CommandStep step = spec.StepOf(words);
            if ((step != CommandStep.AtOnce || spec.NeedsWorld(words)) && !world.ReadyTold) throw new CommandError(NotReadyError);

            if (step == CommandStep.AtOnce)
            {
                // Choice: a command that acts at once acts in a suspended world too (cok-state shows the reason there); only the
                // noted commands have the error of rule 7. No text says it of the others.
                spec.Run(call);
            }
            else
            {
                if (step == CommandStep.Step4 && world.Suspended is not null) throw new CommandError(PausedError);

                spec.Check?.Invoke(call);
                world.Note(step, call);
                call.Line(Short(spec.Verb) + " queued");
            }

            call.Done();
        }
        catch (CommandError e)
        {
            call.Error(e.Message);
        }
        catch (Exception e)
        {
            call.Error($"{e.GetType().Name}: {e.Message}");
        }
    }

    /// <summary>A noted command's turn. Its lines carry its tag; a failure is its error line, and there is no second <c>done</c>.</summary>
    public static void CarryOut(CommandCall call, ICommandWorld? engine)
    {
        call.Engine = engine;
        try
        {
            call.Spec!.Run(call);
        }
        catch (CommandError e)
        {
            call.Error(e.Message);
        }
        catch (Exception e)
        {
            call.Error($"{e.GetType().Name}: {e.Message}");
        }
    }
}

/// <summary>One command as its handler sees it: the words, the characters they name, and the lines of its answer.</summary>
public sealed class CommandCall(CokWorld world, CokCommand command, CommandSpec? spec)
{
    public CokWorld World { get; } = world;

    public CokHost Host => World.Host;

    public CommandSpec? Spec { get; } = spec;

    public ICommandWorld? Engine { get; internal set; }

    public string Verb => command.Verb;

    public IReadOnlyList<string> Arguments => command.Arguments;

    public string? Tag => command.Tag;

    public int Count => command.Arguments.Length;

    /// <summary>The word at a place, or the error with the usage when the line is shorter.
    /// Choice: the text of that error; no text gives one for a wrong number of words.</summary>
    public string Word(int index) => index < Count ? command.Arguments[index] : throw new CommandError("usage: " + Spec?.Usage);

    public string? WordOr(int index) => index < Count ? command.Arguments[index] : null;

    /// <summary>The words from a place on, joined by blanks: a name or key with blanks in it.</summary>
    public string Rest(int from) => string.Join(' ', command.Arguments.Skip(from));

    /// <summary>A number, read as the invariant culture writes it. Choice: the error's text.</summary>
    public double Number(int index)
    {
        string word = Word(index);
        // NaN and infinity read as numbers; no command can use one, and one in the clock could not be taken back.
        return double.TryParse(word, NumberStyles.Float, CultureInfo.InvariantCulture, out double value) && double.IsFinite(value)
            ? value
            : throw new CommandError($"'{word}' is not a number");
    }

    public long Whole(int index)
    {
        string word = Word(index);
        return long.TryParse(word, NumberStyles.Integer, CultureInfo.InvariantCulture, out long value)
            ? value
            : throw new CommandError($"'{word}' is not a whole number");
    }

    /// <summary>
    /// The one reader of <c>&lt;who&gt;</c> (design/tests.md 2.3), tried in this order: <c>selected</c>, <c>c:slot.generation</c>,
    /// <c>#lasting id</c>, a name that exactly one character of a player's faction has.
    /// </summary>
    public CommandTarget Who(int index)
    {
        string text = Word(index);
        ICommandWorld engine = Engine ?? throw new CommandError(CommandTable.NotReadyError);
        CommandTarget? found;
        if (text == "selected")
        {
            found = engine.Selected.Count > 0 ? engine.Find(engine.Selected[0]) : null;
        }
        else if (text.StartsWith("selected:", StringComparison.Ordinal) && int.TryParse(text.AsSpan(9), NumberStyles.None, CultureInfo.InvariantCulture, out int place))
        {
            // Choice: "selected:<n>" is the n-th selected character, counted from 1. design/tests.md 2.3 has only "selected", the
            // first; a scenario cannot name a character it has just spawned in another way, because its engine id differs from run
            // to run (seen: c:119.0 and c:117.0 with the same seed) and its name is rolled.
            found = place >= 1 && engine.Selected.Count >= place ? engine.Find(engine.Selected[place - 1]) : null;
        }
        else if (EngineId(text) is CharacterId id)
        {
            found = engine.Find(id);
        }
        else if (LastingId(text) is long lasting)
        {
            // Choice: a lasting id that names nobody in the world still names a character the mod's tables know (a child that
            // left, a dead parent), so that its saved state can be shown. Its engine id is none.
            found = engine.FindLasting(lasting) ?? (World.Knows(lasting) ? new CommandTarget(CharacterId.None, lasting, World.NameOf(lasting)) : null);
        }
        else
        {
            IReadOnlyList<CommandTarget> named = engine.PlayerNamed(text);
            if (named.Count > 1)
                throw new CommandError($"{named.Count} characters are named '{text}': {string.Join(' ', named.Select(n => n.Label))}");

            found = named.Count == 1 ? named[0] : null;
        }

        return found ?? throw new CommandError($"no character '{text}'");
    }

    /// <summary>
    /// As <see cref="Who"/>, for a command whose character may be nobody of the player's.
    /// Choice: the one reader of design/tests.md 2.3 takes a name only from a player's faction. A name it does not find is looked for
    /// here among all living characters, and has to be one's; a scenario cannot know the id of such a one.
    /// </summary>
    public CommandTarget WhoOfAll(int index)
    {
        try
        {
            return Who(index);
        }
        catch (CommandError) when (Engine?.Named(Word(index)) is [_])
        {
            return Engine.Named(Word(index))[0];
        }
    }

    /// <summary>For a command that writes a child's phase or look: an infant keeps both until it has joined (design/tests.md 2.2; V78 l).</summary>
    public void RefuseInfant(CommandTarget who)
    {
        if (who.Lasting is long lasting && World.Children.TryGetValue(lasting, out Child? child) && child.Phase == Phase.Infant) Fail(Hold.InfantError);
    }

    private static CharacterId? EngineId(string text)
    {
        if (!text.StartsWith("c:", StringComparison.Ordinal)) return null;

        string[] parts = text[2..].Split('.');
        return parts.Length == 2
            && int.TryParse(parts[0], NumberStyles.None, CultureInfo.InvariantCulture, out int slot)
            && int.TryParse(parts[1], NumberStyles.None, CultureInfo.InvariantCulture, out int generation)
            ? new CharacterId(slot, generation)
            : null;
    }

    private static long? LastingId(string text) =>
        text.Length > 1 && text[0] == '#' && ulong.TryParse(text.AsSpan(1), NumberStyles.None, CultureInfo.InvariantCulture, out ulong value)
            ? unchecked((long)value)
            : null;

    /// <summary>One line of the answer, or several: every line gets the prefix and the tag, because the runner collects an answer
    /// line by line (design/tests.md 2.4).</summary>
    public void Line(string text)
    {
        foreach (string line in text.Split('\n')) Host.Log(Tag is null ? line : $"@{Tag} {line}");
    }

    /// <summary>A line that keeps a prefix of the originals (<c>[CKRace]</c>, <c>[CK-StartFamilies]</c>): the tag stands after it.</summary>
    public void Line(string prefix, string text)
    {
        foreach (string line in text.Split('\n')) Host.LogPlain(Tag is null ? $"{prefix} {line}" : $"{prefix} @{Tag} {line}");
    }

    /// <summary>The command cannot act: it ends here, with the line <c>error: reason</c> and no <c>done</c>.</summary>
    [DoesNotReturn]
    public void Fail(string reason) => throw new CommandError(reason);

    /// <summary>Written only with a tag: without one only an error line is written (rule 2).</summary>
    internal void Done()
    {
        if (Tag is not null) Host.Log($"@{Tag} done");
    }

    /// <summary>The reason on one line: the runner stops at the first error line, so a second line of a message would reach the log
    /// with neither prefix nor tag.</summary>
    internal void Error(string reason)
    {
        reason = reason.ReplaceLineEndings(" ");
        Host.Log(Tag is null ? $"error: {reason}" : $"@{Tag} error: {reason}");
    }
}
