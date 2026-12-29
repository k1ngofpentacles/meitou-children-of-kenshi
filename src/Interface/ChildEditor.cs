using System.Collections.Concurrent;
using System.Reflection;
using HarmonyLib;
using Meitou.Data;
using Meitou.Data.Characters;
using Meitou.Data.Fcs;
using Meitou.Game.Ui;
using Meitou.Localisation;
using Meitou.Simulation;
using Meitou.Simulation.Carrying;
using Meitou.Simulation.Editing;
using Meitou.Simulation.Factions;
using Meitou.Simulation.Ragdolls;

namespace MeitouChildrenOfKenshi;

/// <summary>
/// The texts of the limited editor a player reads (design/interface.md 3.10 and 3.12): each is a message id of the catalogues, and
/// nothing but messages stands here, because the check of the catalogues reads every constant of this class.
/// </summary>
internal static class ChildEditorTexts
{
    /// <summary>On the BODY and the FACE tab, where nothing else is left (V150 D 2).</summary>
    internal const string Heading = "A growing child's body and face cannot be changed.";

    /// <summary>Under it, but not for a race without hair styles, whose HAIR tab is empty too.</summary>
    internal const string HeadingHair = "Its hair is on the HAIR tab.";

    /// <summary>
    /// The line of a surgeon's for a child with hair styles (answer 135: "with some appropriate dialogue for the scenario"). The price is in it, as
    /// it is in the line it stands for. The words are the player's pick (2026-12-25, about 19:57).
    /// </summary>
    internal const string Surgeon = "What'll it be, kid? A haircut? 200 cats.";

    /// <summary>His line for a child without hair styles (Shek and Cannibal children), who can only have a new name for the fee: he sells it
    /// as false papers (answer 487). The words are the player's pick (answer 489, 2026-12-28).</summary>
    internal const string SurgeonPapers = "New name, kid? Fresh papers, good as real. 200 cats.";
}

/// <summary>
/// The rule of the limited editor (design/interface.md 3.12 A; answer 241; V143 C, V150 D): what it offers for a growing child, and what of
/// a confirmed edit stays. Without an interface and without a world, so that both sides and the checks ask the same place.
/// </summary>
internal static class ChildEdit
{
    /// <summary>The look record's key of the hair style.</summary>
    internal const string Style = "hair style";

    /// <summary>The look record's keys of the hair colour, in the order of <c>Child.Hair</c>.</summary>
    internal static readonly string[] Colour = ["Hair Colour", "Hair Saturation", "Hair Brightness"];

    /// <summary>
    /// The rows of one tab a growing child keeps: the hair style and the three of the hair colour, told by their public kinds, and the mod's own
    /// heading. A beard row goes always, and so does every row of another mod. Of a race without hair styles (Shek and Cannibal
    /// children) nothing is left but the heading: such a child has its name alone, which is no row (V150 D 5).
    /// </summary>
    /// <param name="colour">False for the free screen, which has the style and never the colour (answer 249).</param>
    internal static List<EditorControl> Limit(IReadOnlyList<EditorControl> rows, bool styles, bool colour, string modId)
    {
        var kept = new List<EditorControl>();
        foreach (EditorControl row in rows)
        {
            bool offered = row.Kind switch
            {
                EditorControlKind.HairStyle => styles,
                EditorControlKind.HairHue or EditorControlKind.HairSaturation or EditorControlKind.HairBrightness => styles && colour,
                EditorControlKind.ModHeader => row.Mod == modId,
                _ => false,
            };
            if (offered) kept.Add(row);
        }

        return kept;
    }

    /// <summary>
    /// Makes the engine's edited <paramref name="record"/> the child's own again but for what the editor offers: the hair style and the
    /// hair colour, each only where the player changed it. The whole look and not single values, because the engine clamps every slider.
    /// </summary>
    /// <param name="copy">The look as it was when the editor opened.</param>
    /// <param name="asked">The look the confirm sent. The engine drops a style its race does not list, also one the child came with and
    /// nobody touched: by this record a style the player chose is told from that.</param>
    /// <param name="hue">Whether the colour was offered: not on the free screen, where RANDOMISE can change it all the same.</param>
    /// <param name="drawn">The numbers the model draws a tracked child with now, or null. In a pause they are those of the copy; where the clock
    /// runs while the editor is open, the child may have grown a step.</param>
    internal static void PutBack(FcsRecord record, FcsRecord copy, FcsRecord asked, bool styles, bool hue, IReadOnlyDictionary<string, float>? drawn)
    {
        string? style = styles && Text(asked) != Text(copy) ? Text(record) : null;
        var colour = new List<(string Key, float Value)>();
        foreach (string key in Colour)
        {
            if (styles && hue && asked.Floats.TryGetValue(key, out float chosen) && !(copy.Floats.TryGetValue(key, out float had) && had == chosen)
                && record.Floats.TryGetValue(key, out float made))
                colour.Add((key, made));
        }

        // A look read from a body file need not name its race and sex, and the look is built from the record's.
        record.References.TryGetValue("race", out var race);
        bool sexed = record.Bools.TryGetValue("sex female", out bool female);

        LookWriter.Fill(record, copy);
        LookWriter.DropPatchNumbers(record);
        if (race is not null) record.References.TryAdd("race", race);
        if (sexed) record.Bools.TryAdd("sex female", female);
        if (drawn is not null)
        {
            foreach ((string name, float value) in drawn) record.Floats[name] = value;
        }

        if (style is not null) record.Strings[Style] = style;
        foreach ((string key, float value) in colour) record.Floats[key] = value;
    }

    private static string Text(FcsRecord record) => record.Strings.TryGetValue(Style, out string? id) ? id ?? "" : "";

    /// <summary>The hair colour as a child's record has it. 50 is what the engine draws a slider with that the record lacks
    /// (<c>CharacterAppearance.HairColourOf</c>).</summary>
    internal static (float Colour, float Saturation, float Brightness) ColourOf(FcsRecord look)
    {
        return (Part(0), Part(1), Part(2));

        float Part(int at) => look.Floats.TryGetValue(Colour[at], out float value) ? value : 50;
    }

    /// <summary>The keys whose values differ between two looks, each with both values as text, in the order of the kinds of a record and
    /// then by name.</summary>
    internal static List<(string Key, string Before, string After)> Differences(FcsRecord before, FcsRecord after)
    {
        var found = new List<(string, string, string)>();
        Compare(before.Bools, after.Bools, static v => v ? "true" : "false");
        Compare(before.Floats, after.Floats, static v => v.ToString("0.###", System.Globalization.CultureInfo.InvariantCulture));
        Compare(before.Ints, after.Ints, static v => v.ToString(System.Globalization.CultureInfo.InvariantCulture));
        Compare(before.Vector3S, after.Vector3S, static v => v.ToString("0.###", System.Globalization.CultureInfo.InvariantCulture));
        Compare(before.Vector4S, after.Vector4S, static v => v.ToString("0.###", System.Globalization.CultureInfo.InvariantCulture));
        Compare(before.Strings, after.Strings, static v => v.Length == 0 ? "none" : v);
        Compare(before.Filenames, after.Filenames, static v => v.Length == 0 ? "none" : v);
        Compare(before.References, after.References, static v => string.Join('+', v.Select(static r => r.TargetStringId)));
        return found;

        void Compare<T>(IDictionary<string, T> one, IDictionary<string, T> two, Func<T, string> text)
        {
            foreach (string key in one.Keys.Union(two.Keys).Order(StringComparer.Ordinal))
            {
                bool had = one.TryGetValue(key, out T? a), has = two.TryGetValue(key, out T? b);
                if (had && has && Same(a!, b!)) continue;

                found.Add((key, had ? text(a!) : "-", has ? text(b!) : "-"));
            }
        }

        static bool Same<T>(T a, T b) => a is System.Collections.IEnumerable and not string
            ? ((System.Collections.IEnumerable)a).Cast<object>().SequenceEqual(((System.Collections.IEnumerable)b!).Cast<object>())
            : EqualityComparer<T>.Default.Equals(a, b);
    }
}

/// <summary>
/// The character editor has closed. The host's side tells it to the world, which then forgets the copies of the looks: a confirm that
/// changed nothing sends no command, and a copy that stayed would be laid over a later change by somebody else.
/// </summary>
public sealed record CokEditorClosed : SimCommand, IPausedCommand;

/// <summary>
/// The mod has opened the game's editor for this child, which is its one free screen (design/interface.md 3.12 B 5). The host's side sends it right
/// behind the engine's own <c>InPlayEditorOpened</c>, so it is taken after that. The world then clears the child's mark: once, whatever the
/// player does with the screen.
/// </summary>
public sealed record FreeScreenOpened(CharacterId Character) : SimCommand, IPausedCommand;

/// <summary>
/// The world's side of the limited editor (design/interface.md 3.12 A 6): the putting back. It copies a child's whole look when the editor opens
/// (<c>InPlayEditorOpened</c>), and when a confirm has been applied (<c>EditCharacter</c>) it writes the look back but for the hair style
/// and the hair colour. The name is the engine's own to change. It runs in step 1, in the mod's one system, which stands after the engine's player
/// system, and so in the paused step too. An edit without an open editor (a developer's tool, a script of another mod) has no copy and
/// gets no routine (_consistency.md 11.11, rule 4). Nothing of it is saved: no editor is open in a save.
/// </summary>
internal sealed class ChildEdits(CokWorld world)
{
    /// <param name="Look">The look, copied.</param>
    /// <param name="Source">The record object it was copied from: while the character has this one, no edit has been applied.</param>
    private sealed record Kept(FcsRecord Look, FcsRecord Source, LookSide? Side, string RaceId, bool Female, ulong Hash);

    private readonly Dictionary<CharacterId, Kept> _open = [];

    // For whom the open editor is the mod's own free screen, which offers no colour (V150 D 6). Forgotten when it has closed.
    private CharacterId? _free;

    // The same command, sent by growth for a freed child whose hair is to grow back (Growth.GrowHairBack): no editor opens with it.
    private readonly HashSet<SimCommand> _own = new(ReferenceEqualityComparer.Instance);

    /// <summary>The looks <c>cok-editor-look keep</c> has copied, for a test; of this world and not saved.</summary>
    internal Dictionary<CharacterId, FcsRecord> ForTest { get; } = [];

    /// <summary>How many looks are copied, for a check.</summary>
    internal int Count => _open.Count;

    /// <summary>An order of the mod's own that only looks like an opened editor.</summary>
    internal void Own(InPlayEditorOpened order) => _own.Add(order);

    /// <summary>One command of step 1 that is the editor's. Not in a suspended world: there the game's editor is left as it is.</summary>
    internal void Take(SimCommand command)
    {
        switch (command)
        {
            case InPlayEditorOpened opened when !_own.Remove(opened):
                _free = null;   // another editor than the one before
                foreach (CharacterId id in opened.Characters) Open(id);
                break;
            case EditCharacter { Appearance: { } asked } edit when _open.Remove(edit.Character, out Kept? kept):
                Confirmed(edit.Character, asked, kept);
                break;
            case FreeScreenOpened screen:
                _free = screen.Character;
                break;
            case CokEditorClosed:
                _open.Clear();
                _free = null;
                break;
        }
    }

    /// <summary>The engine has grown a shaven head back by now, in the same commands (V150 D 7): the copy has the hair, and it stays.</summary>
    private void Open(CharacterId id)
    {
        _open.Remove(id);
        if (world.LookEngine?.Look(id) is not { Record: { } record } body || world.Races.ByChildRace(body.RaceId) is null) return;

        FcsRecord copy = CharacterDraft.Copy(record);
        var text = new System.Text.StringBuilder();
        foreach ((string key, _, string value) in ChildEdit.Differences(new FcsRecord(), copy)) text.Append(key).Append('=').Append(value).Append('\n');
        _open[id] = new Kept(copy, record, body.Side, body.RaceId, body.Female, Rng.StableHash(text.ToString()));
    }

    private void Confirmed(CharacterId id, FcsRecord asked, Kept kept)
    {
        if (world.LookEngine is not { } engine || engine.Look(id) is not { Record: { } made } body) return;

        // Refused by the engine (the surgeon is too far away): the child still has the look of before, or one the mod drew since.
        Child? child = body.Lasting is long lasting ? world.Children.GetValueOrDefault(lasting) : null;
        if (ReferenceEquals(made, kept.Source) || ReferenceEquals(made, child?.Model.Record)) return;

        // Choice: an edit that gave the character another race or sex is left alone. Only the developer's window can do it, and the look of
        // before does not fit the new body; growth settles a changed race at its next update.
        if (body.RaceId != kept.RaceId || body.Female != kept.Female) return;

        bool styles = world.Host.Editor.HasStyles(kept.RaceId);
        // One that has just come back to the player is not drawn yet: it keeps the look it came with until its ten ticks are over (R2c). Nor does
        // the model draw one in another race than its entry's until growth has settled that.
        bool joined = world.Growth.JustJoined(id);
        DrawnLook? drawn = !joined && child is { Model: { Drawn: { } look, HasLeft: false } } && child.RaceKey == body.RaceId ? look : null;
        FcsRecord? written = engine.Write(id, record => ChildEdit.PutBack(record, kept.Look, asked, styles, hue: _free != id, drawn?.Floats),
            drawn?.Side ?? kept.Side ?? LookSide.Empty, out string? refused);
        if (written is null)
        {
            world.Log($"limited editor failed: '{body.Name}' {refused}");
            return;
        }

        if (drawn is not null) engine.SetLayers(id, drawn.Layers);

        // The record just written counts as the mod's own, by which the look service would take such a child for drawn.
        if (joined && child is not null) world.Looks.Request(child.Lasting, LookReason.Changed, force: true);

        // Choice: a line for each confirm and not for the first alone. It is as rare as a click on CONFIRM, and it is the only trace of values
        // the player saw change and did not get.
        var before = ChildEdit.ColourOf(kept.Look);
        var chosen = ChildEdit.ColourOf(written);
        bool style = ChildEdit.Differences(kept.Look, written).Exists(static d => d.Key == ChildEdit.Style);
        world.Log($"limited editor: '{body.Name}' confirmed: style {(style ? "changed" : "kept")}, colour {(before != chosen ? "changed" : "kept")}, "
            + $"{ChildEdit.Differences(made, written).Count} other value(s) put back");
        if (before != chosen) world.Growth.HairChosen(id, before, chosen);
    }

    /// <summary>The copies steer what a confirm leaves, so they are part of the state hash; without an open editor one zero.</summary>
    internal void AddTo(ref StateHasher hasher)
    {
        // A dictionary has no fixed order: summed, so that it does not count.
        ulong sum = 0;
        foreach ((CharacterId id, Kept kept) in _open) sum = unchecked(sum + Rng.Mix(kept.Hash ^ Of(id)));
        if (_free is { } free) sum = unchecked(sum + Rng.Mix(~Of(free)));
        hasher.Add(sum);

        static ulong Of(CharacterId id) => Rng.Mix(((ulong)(uint)id.Slot << 32) | (uint)id.Generation);
    }
}

/// <summary>What the rule of the free screen asks about a child that is in the world.</summary>
/// <param name="Awake">Neither dead nor knocked out, and not asleep.</param>
/// <param name="Slave">A slave now. One who has escaped, or was one, is not.</param>
internal readonly record struct ScreenFacts(CharacterId Id, string? RaceId, bool Player, bool Awake, bool Caged, bool Slave, bool Carried);

/// <summary>What the rule of the free screen asks of the engine's world (design/interface.md 3.12 B 1).</summary>
internal interface IScreenWorld
{
    /// <summary>Null for one that is not in the world now.</summary>
    ScreenFacts? Facts(long lasting);

    /// <summary>Whether the character stands in a squad that the player leads.</summary>
    bool Led(CharacterId id);
}

internal sealed class ScreenWorld(Func<World?> current) : IScreenWorld
{
    // Choice: "awake" (V143 B) is the game's own word, by which whoever lies in a bed or sleeps on the ground is not: the screen waits until the child is up.
    public ScreenFacts? Facts(long lasting) =>
        current() is { } world && world.LastingIds.Find(Ids.To(lasting)) is { IsNone: false } id && Cold(world, id) is { } cold
            ? new ScreenFacts(id, cold.Race?.StringId, cold.IsPlayer, cold.Medical is not { Incapacitated: true } && !CarrySystem.Asleep(world.Characters, id.Slot),
                cold.IsImprisoned, cold.SlaveState == 1, !cold.CarriedBy.IsNone)
            : null;

    public bool Led(CharacterId id) =>
        current() is { } world && Cold(world, id) is { } cold && world.Players.Of(cold.Faction) is { } faction
        && SquadManagement.LedSquads(world, faction).Exists(squad => squad.Id == cold.SquadId);

    private static CharacterCold? Cold(World world, CharacterId id) => world.Characters.TryResolveNext(id, out int slot) ? world.Characters.Cold(slot) : null;
}

/// <summary>
/// The world's side of the free screen (design/interface.md 3.12 B; answers 241 and 249; V143 B): the game's editor, once and for nothing, for every
/// child of a birth on the day it joins. Step 7 looks for a child with the mark <see cref="ChildFlags.NameDue"/> for whom it may open now, and the
/// snapshot carries it to the host's side, which alone knows whether another screen is in the way. The mark is saved, so a screen that
/// could not open yet opens after a load too.
/// </summary>
internal sealed class FreeScreen(CokWorld world)
{
    private bool _told;

    /// <summary>For whom the screen is to open now; null for nobody.</summary>
    internal CharacterId? Due { get; private set; }

    internal void Step()
    {
        Due = null;
        if (world.Suspended is not null || world.ScreenEngine is not { } engine) return;

        // Choice: of several the one whose lasting id was given first, which is the elder. The design says only "one after the other".
        ulong first = ulong.MaxValue;
        foreach (Child child in world.Children.Values)
        {
            ulong given = unchecked((ulong)child.Lasting);
            if (!child.Has(ChildFlags.NameDue) || given > first || engine.Facts(child.Lasting) is not { } facts || !MayOpen(facts) || !engine.Led(facts.Id)) continue;

            (first, Due) = (given, facts.Id);
        }
    }

    /// <summary>
    /// The conditions of 3.12 B 1 but for the squad, which is asked last because it takes a walk through all of them.
    /// Choice: and only while it is of a child race, by the one test of the limited editor. One that was a captive all its childhood would
    /// otherwise get the whole editor of an adult for nothing. Its mark stays and does nothing.
    /// </summary>
    internal bool MayOpen(ScreenFacts facts) =>
        facts is { Player: true, Awake: true, Caged: false, Slave: false, Carried: false } && facts.RaceId is { } race && world.Races.ByChildRace(race) is not null;

    /// <summary>The screen has opened: the mark goes, whether the player changes something or not. The next child is looked for at once, because in
    /// a pause no step 7 follows.</summary>
    internal void Opened(CharacterId id)
    {
        if (world.LookEngine?.Look(id)?.Lasting is not long lasting || world.Children.GetValueOrDefault(lasting) is not { } child || !child.Has(ChildFlags.NameDue)) return;

        child.Set(ChildFlags.NameDue, false);
        world.Touch();
        Step();
        if (_told) return;

        _told = true;
        world.Log($"first free screen: {world.NameOf(lasting)}");
    }
}

/// <summary>What the character editor shows, for <c>cok-editor-rows</c>: made on the host's thread, immutable, read by the step.</summary>
/// <param name="Free">It is the free screen, which the mod itself has opened.</param>
internal sealed record EditorShown(string Name, bool Limited, bool Free, IReadOnlyList<(EditorTab Tab, string Label)> Rows);

/// <summary>
/// The host's side of the limited editor (design/interface.md 3.12 A; answer 241): whenever the game's character editor shows a growing child,
/// whoever opened it, it offers the name, the hair style and the hair colour and nothing else. A postfix on the engine's public
/// <c>CharacterDraft.Controls</c>, which decides the rows in both interface styles; the mod's own heading on the two tabs that are left
/// empty; and in the Faithful style the buttons that change values no row shows are left out. What those buttons change in Meitou's own style
/// <see cref="ChildEdits"/> puts back. One object for the run of the game, held by <see cref="CokHost"/>.
/// </summary>
public sealed class ChildEditor(CokHost host)
{
    /// <summary>The name <c>cok-hook-fail</c> knows the postfix by (design/tests.md 3.8).</summary>
    internal const string HookName = "editor-rows";

    private const string Instead = "a growing child's whole editor shows, and what may not be changed is put back";

    /// <summary>
    /// The greeting of the bar's plastic surgeon, which names his work and his price (<c>200 'cats</c>); under it stand his two replies.
    /// Choice: the child's line is this one, and he alone has it. "One line of the surgeon's" (V143 C) names no surgeon; his talk is of nothing
    /// else, and the greeting is the last thing read before the money goes. His closing line, which opens the editor, is said over his head
    /// while the editor already covers him. The hospital, Doctor Chung, the Thieves' Guild and Grey keep their own talk.
    /// </summary>
    internal const string SurgeonGreeting = "2134-gamedata.base";

    private const string SurgeonPrice = "200";

    // Harmony calls static methods: the one static reference to the host's object (design/interface.md 5, "Statics").
    private static ChildEditor? _installed;

    // By race, for the run of the game: the data does not change in it. Asked by the host's thread and by the step.
    private readonly ConcurrentDictionary<string, bool> _styles = new(StringComparer.Ordinal);

    private volatile bool _available;
    private volatile CokWorld? _world;
    private volatile EditorShown? _shown;
    private int _told, _greeted;

    // The host's thread alone: the draft the open editor was last asked the rows of, whether it was limited, and what the last answer was made of.
    private CharacterDraft? _draft;
    private bool _limited, _wasOpen, _publishing;
    private (CharacterDraft? Draft, int Version, string Name, bool Limited) _published;

    // The free screen (3.12 B), the host's thread alone too. Whether the mod has opened the editor itself; the draft that editor showed first, by
    // which a later editor is told from it; for whom it was opened in which world, until the snapshot says that the mark is gone; and since which
    // tick the snapshot has named the child it names now.
    private bool _free;
    private CharacterDraft? _freeDraft;
    private (CokWorld? World, CharacterId Id)? _asked;
    private (CokWorld? World, CharacterId Id, long Since)? _named;

    /// <summary>The name under which the hidden buttons and the surgeon's line are registered.</summary>
    internal string InterfaceId => host.ModId + ".editor";

    /// <summary>False when the postfix is not in place, has thrown, or is treated as missing.</summary>
    internal bool Available => _available;

    /// <summary>The world that is ready; null before the first.</summary>
    internal CokWorld? World
    {
        get => _world;
        set
        {
            _world = value;
            // The game keeps a dialogue line as it was last shown, and in another world the mod may be suspended.
            ShownText.Refresh();
        }
    }

    /// <summary>What the open editor shows; null without one.</summary>
    internal EditorShown? Shown => _shown;

    /// <summary>
    /// The one test for a growing child: a look of a registered child race that is not in a new game's creation. The engine hands the editor's
    /// code the look and not the character, so this also holds for a child that has just joined and has no <c>Child</c> yet, and for a
    /// character that stays in its child race. While the mod is suspended no rule runs, and the game's editor is left as it is.
    /// </summary>
    internal bool Growing(string raceId, bool creation) =>
        !creation && _world is { ReadyTold: true, Suspended: null } world && world.Races.ByChildRace(raceId) is not null;

    /// <summary>
    /// Whether a race has hair styles to choose from: one in the engine's own list of them that draws anything.
    /// Choice: "a race without hair styles" (V150 D 5) names Shek and Cannibal children, and the data gives both one style, <c>Bald</c>, a
    /// record without a single file. The engine counts it, so the game shows them a hair row with "None" and "Bald" and three rows of
    /// a colour that nothing wears; by the engine's count alone neither race would be the one the decision means.
    /// </summary>
    internal bool HasStyles(string raceId) => _styles.GetOrAdd(raceId, static (id, data) =>
    {
        if (data?.Find(id) is not { Type: FcsRecordType.Race } race) return false;

        var look = new FcsRecord();
        look.References["race"] = [new FcsReference(id, 0, 0, 0)];

        // Without the install's folder: the editor's limits are not asked here, and a file that is not found is none.
        return new CharacterDraft(data, "", look, "", race).Options(EditorControlKind.HairStyle)
            .Any(static hair => hair is not null && hair.Filenames.Values.Any(static path => path.Length > 0));
    }, host.Data);

    #region Start

    /// <summary>Puts the postfix on. One line says how it went; nothing here stops the mod.</summary>
    internal void Install(Harmony harmony) => Install(harmony, typeof(CharacterDraft));

    /// <summary>With the engine class handed in, so that a test can hand in one that lacks the member.</summary>
    internal void Install(Harmony harmony, Type drafts)
    {
        string? missing = null;
        try
        {
            MethodInfo? controls = drafts.GetMethod("Controls", BindingFlags.Instance | BindingFlags.Public, [typeof(EditorTab)]);
            if (controls is null || controls.ReturnType != typeof(IReadOnlyList<EditorControl>)) missing = "CharacterDraft.Controls";
            else harmony.Patch(controls, postfix: new HarmonyMethod(typeof(ChildEditor), nameof(AfterControls)));
        }
        catch (Exception e)
        {
            missing = $"CharacterDraft.Controls ({e.GetType().Name}: {e.Message.ReplaceLineEndings(" ")})";
        }

        _installed = this;
        _available = missing is null;
        host.Log(missing is null ? "interface: limited editor ok" : MissingLine(missing));
    }

    private static string MissingLine(string names) => $"interface: limited editor missing {names}; {Instead}";

    /// <summary><c>cok-hook-fail editor-rows</c>: the postfix is treated as missing until the game is closed. One line; none when it was
    /// missing before, which the start has said.</summary>
    internal void TreatAsMissing()
    {
        if (!_available) return;

        _available = false;
        host.Log(MissingLine("CharacterDraft.Controls"));
    }

    #endregion

    #region The rows

    /// <summary>A throw here would reach the game's interface: it switches the feature off instead, and the engine's rows stand.</summary>
    private static void AfterControls(CharacterDraft __instance, ref IReadOnlyList<EditorControl> __result)
    {
        if (_installed is not { } editor) return;

        try
        {
            __result = editor.Offered(__instance, __result);
        }
        catch (Exception e)
        {
            editor._limited = false;
            if (!editor._available) return;

            editor._available = false;
            editor.Failed(e);
        }
    }

    private void Failed(Exception e) => host.Log($"interface: limited editor failed: {e.GetType().Name}: {e.Message.ReplaceLineEndings(" ")}; {Instead}");

    /// <summary>The rows of one tab as this draft's editor shows them. The engine asks for them at every frame, before it lays out the buttons.</summary>
    private IReadOnlyList<EditorControl> Offered(CharacterDraft draft, IReadOnlyList<EditorControl> rows)
    {
        _draft = draft;
        _limited = _available && Growing(draft.Race.StringId, draft.Creation);
        // Only an open editor asks for rows, and it is the one sign of it the mod gets: see OnFrame.
        _wasOpen = true;
        if (_free) _freeDraft ??= draft;
        Publish(draft);
        if (!_limited) return rows;

        if (Interlocked.Exchange(ref _told, 1) == 0) host.Log($"first limited editor: {draft.Name}");
        return ChildEdit.Limit(rows, HasStyles(draft.Race.StringId), colour: !ShowsFree, host.ModId);
    }

    /// <summary>
    /// The heading, by the engine's own way for a mod's rows: on the BODY and the FACE tab, which the postfix leaves empty otherwise.
    /// Choice: a row for each of its two sentences, where the design has one row for both. A heading is one line in capitals that is not wrapped,
    /// and in the Faithful style a row is about 520 wide and such a letter about 9 (measured on the picture <c>1-adult</c> of
    /// <c>data-editor-heads</c>): the 79 letters together would lose both ends, the longer sentence alone needs about 450.
    /// Choice: none while the postfix is missing: the design has the whole editor show then, and under all its rows the sentence would stand
    /// at the end of a list that says the opposite.
    /// </summary>
    internal IEnumerable<LookRow> Rows(LookRowContext context)
    {
        if (!_available || !Growing(context.Race.StringId, context.Creation)) return [];

        string[] sentences = HasStyles(context.Race.StringId) ? [ChildEditorTexts.Heading, ChildEditorTexts.HeadingHair] : [ChildEditorTexts.Heading];
        return [.. from tab in new[] { EditorTab.Body, EditorTab.Face } from sentence in sentences select LookRow.Header(tab, host.Tr(sentence, []))];
    }

    #endregion

    #region Buttons, the surgeon's line, the frame

    /// <summary>
    /// The buttons of the Faithful style that change values no row shows, by their names in the game's window.
    /// Choice: IMPORT with the three that were tried. Read in the engine's source the overrides reach every widget of the window by its
    /// name; whether this one goes too is for the first run to show (<c>edit-child-faithful</c>). What it changes is put back either way.
    /// </summary>
    internal static readonly string[] Buttons = ["RandomiseAllButton", "RandomiseButton", "ResetButton", "ImportButton"];

    /// <summary>Whether the window that is being laid out shows a limited editor. The rows were asked just before.</summary>
    internal bool HidesButtons => _limited;

    /// <summary>The surgeon's greeting as a growing child of the player's hears it; null leaves every text as it is. Asked on any thread. Only
    /// what is shown changes: the talk, its replies, its price and the game's own records stay.</summary>
    internal string? SurgeonText(ShownTextContext shown)
    {
        if (shown is not { Kind: ShownTextKind.DialogueLine, Key: SurgeonGreeting, Dialogue: { Speaker.Player: false, Listener: { Player: true } listener } }) return null;

        // Where another mod has given him another price, its own line has to stand.
        if (!shown.Text.Contains(SurgeonPrice, StringComparison.Ordinal) || !Growing(listener.Race, creation: false)) return null;

        if (Interlocked.Exchange(ref _greeted, 1) == 0) host.Log("first surgeon's line for a child");
        return host.Tr(HasStyles(listener.Race) ? ChildEditorTexts.Surgeon : ChildEditorTexts.SurgeonPapers, []);
    }

    /// <summary>
    /// A mod's frame, on the host's thread: tells the world when the editor has closed. The game gives the mods no frame while its editor is
    /// open (0.49.1: <c>HeadlessGameLoop.UpdateWorldFeeds</c> and <c>WorldFrameRunner</c> return before; seen in <c>edit-child-faithful</c> on
    /// 2026-12-25), so that it is open is known from its asking for the rows, and the first frame after that is the sign that it has closed.
    /// A workaround: row 4 of docs/upstream/README.md, to be taken out when the game frames the mods there.
    /// </summary>
    /// <param name="open">True only in a version of the game that does frame the mods under its editor.</param>
    internal void OnFrame(bool open)
    {
        if (open)
        {
            _wasOpen = true;
            if (_draft is { } draft) Publish(draft);
            return;
        }

        if (!_wasOpen) return;

        (_wasOpen, _limited, _draft, _shown, _published) = (false, false, null, null, default);
        (_free, _freeDraft) = (false, null);
        host.Enqueue(new CokEditorClosed { Tick = host.Tick });
    }

    /// <summary>Whether the editor that is open is the free screen: it has one child, and so one draft, for as long as it is open.</summary>
    private bool ShowsFree => _free && ReferenceEquals(_draft, _freeDraft);

    /// <summary>
    /// For so many ticks a child is up before its screen opens. A body that was carried or lay knocked out is drawn with the bones of its fall until the
    /// engine has let go of them: a tick after its carrier has, or 0.75 seconds after it woke. The engine's editor draws them too, and an editor
    /// that is open stops the clock they fade by: the child stood in it with its head and its arms hanging for as long as it was open (seen on
    /// 2026-12-26). A second has 30 ticks; one tick more, because a frame is drawn between two of them.
    /// Choice: the time and not the bones themselves, because a limb that is crippled hangs on, and its child is to get its screen.
    /// </summary>
    internal static readonly int GetsUp = (int)MathF.Ceiling(RagdollSystem.GetUpBlend * 30) + 1;

    /// <summary>
    /// Opens the free screen for the child the snapshot names (design/interface.md 3.12 B 1 and 5): asked again in each frame until the game opens
    /// it, which it does not while another editor or a modal screen is open, and not before the child has got up (<see cref="GetsUp"/>). The snapshot
    /// goes on naming the child until the world has taken the order below, so it is remembered for whom that was; in another world, after a load, the
    /// same id is another matter.
    /// </summary>
    /// <param name="due">Null when nobody waits.</param>
    /// <param name="open">Asks the game to open its editor for that character; whether it has.</param>
    /// <returns>Whether it has opened now.</returns>
    internal bool OpenDue(CharacterId? due, Func<CharacterId, bool> open)
    {
        if (due is not { } id)
        {
            (_asked, _named) = (null, null);
            return false;
        }

        if (_asked == (_world, id)) return false;

        long now = host.Tick;
        if (_named is not { } named || named.World != _world || named.Id != id) _named = named = (_world, id, now);
        if (now - named.Since < GetsUp || !open(id)) return false;

        // As open from here on, also where the postfix is missing and no question for the rows ever comes: it has to be told when it closes.
        (_free, _wasOpen, _asked) = (true, true, (_world, id));
        host.Enqueue(new FreeScreenOpened(id) { Tick = host.Tick });
        return true;
    }

    /// <summary>
    /// Keeps the answer of <c>cok-editor-rows</c>.
    /// Choice: the command reads what was kept here and does not run on the host's thread itself (design/tests.md 3): every command of the
    /// mod is answered in its step, which may not touch the interface.
    /// </summary>
    private void Publish(CharacterDraft draft)
    {
        // The rows of every tab are asked again only when something of them can have changed. Asking comes back here through the postfix.
        if (_publishing || (_published == (draft, draft.Version, draft.Name, _limited) && _shown is not null)) return;

        var rows = new List<(EditorTab, string)>();
        _publishing = true;
        try
        {
            foreach (EditorTab tab in Enum.GetValues<EditorTab>())
            {
                foreach (EditorControl row in draft.Controls(tab)) rows.Add((tab, row.Label));
            }
        }
        finally
        {
            _publishing = false;
        }

        _shown = new EditorShown(draft.Name, _limited, ShowsFree, rows);
        _published = (draft, draft.Version, draft.Name, _limited);
    }

    #endregion
}

/// <summary>What the limited editor registers with the game's interface: the hidden buttons and the surgeon's line.</summary>
internal sealed class ChildEditorUi(ChildEditor editor) : IUiExtension
{
    private static readonly UiWidgetOverride Hidden = new() { Visible = false };

    public string Id => editor.InterfaceId;

    public void Register(UiRegistration registration)
    {
        foreach (string button in ChildEditor.Buttons) registration.AddScreenOverrides("editor", button, _ => editor.HidesButtons ? Hidden : null);
        registration.AddText(editor.SurgeonText, dialogue: true);
    }
}
