using System.Collections;
using System.Reflection;
using System.Runtime.CompilerServices;
using HarmonyLib;
using Meitou.Data.Characters;
using Meitou.Data.Fcs;
using Meitou.Game.Rendering.Gpu;
using Meitou.Simulation;
using Meitou.Simulation.Editing;

namespace MeitouChildrenOfKenshi;

/// <summary>
/// The character screen shows a child as the mod will draw it (answer 223). The screen builds its figure from a draft, a copy of the look
/// record: during play the copy has no side entry (<see cref="LookSides"/>), and in the creation of a new game no child has been drawn yet. So
/// the engine's one builder of such figures is handed a copy of the draft with the mod's values and side entry. The draft itself is never
/// touched: CONFIRM sends what the player edited, and nothing else.
/// <para>
/// During play the values are those the child is drawn with now, so a slider the model writes does not move the figure: it does not hold after
/// CONFIRM either (design/look.md 3.1, "An edited record"). In creation they are worked out from the draft as they will be at the tagging, which
/// takes the adult targets and the freckles shown here (<see cref="Growth.TakePreviewed"/>).
/// </para>
/// Everything here runs on the thread that draws the screen, and has catches of its own: a fault costs one line and shows the engine's figure.
/// </summary>
internal static class EditorLook
{
    /// <summary>The name <c>cok-hook-fail</c> knows the two hooks by.</summary>
    internal const string HookName = "editor";

    private static volatile bool _off;

    /// <summary><c>cok-hook-fail editor</c>: the screen shows children as the game draws them until the game is closed.</summary>
    internal static void TreatAsMissing()
    {
        _off = true;
        _log?.Invoke("[cok] character screen: treated as missing; it shows children as the game draws them");
    }

    /// <summary>What the screen has shown of one draft: the record whose painted files are being made, and how often it was built again for them.</summary>
    private sealed class Shown
    {
        public FcsRecord? Waiting;
        public int Again;
    }

    private static readonly ConditionalWeakTable<CharacterDraft, Shown> Drafts = new();

    // The engine compares version numbers for equality only. Ours are far below any it counts up to, so a real edit always differs.
    private const int FirstVersion = int.MinValue, PerBuild = 100_000;

    private static FieldInfo? _panel, _editor;
    private static PropertyInfo? _drafts, _kind;
    private static Action<CharacterDraft, int>? _setVersion;
    private static Action<string>? _log;
    private static int _faultLogged, _firstLogged;

    // The figure that is being asked for: set by the first hook and read by the second, which runs inside it.
    private static CharacterId _id;
    private static CharacterDraft? _draft;
    private static bool _creation;

    /// <summary>The world that is ready: the races, and in creation what a look is worked out from. Null without one.</summary>
    internal static CokWorld? World { get; set; }

    internal static void Install(Harmony harmony, Action<string> log)
    {
        _log = log;
        try
        {
            Type previews = typeof(IGpuContext).Assembly.GetType("Meitou.Game.Editor.EditorPreviews") ?? throw new MissingMemberException("EditorPreviews not found");
            _panel = AccessTools.GetDeclaredFields(previews).Find(static f => f.FieldType.Name == "CharacterEditorPanel");
            _editor = _panel is null ? null : AccessTools.Field(_panel.FieldType, "Editor");
            _drafts = _editor?.FieldType.GetProperty("Drafts");
            _kind = _editor?.FieldType.GetProperty("Kind");
            MethodInfo? show = AccessTools.Method(previews, "EditorPreview", [typeof(CharacterId), typeof(CharacterAppearance)]);
            MethodInfo? build = AccessTools.Method(previews, "BuildLook", [typeof(Loadout), typeof(FcsRecord), typeof(CharacterAppearance), typeof(bool)]);
            MethodInfo? version = AccessTools.PropertySetter(typeof(CharacterDraft), nameof(CharacterDraft.Version));
            if (_drafts is null || _kind is null || show is null || build is null || version is null) throw new MissingMemberException("a member of EditorPreviews not found");

            _setVersion = version.CreateDelegate<Action<CharacterDraft, int>>();
            harmony.Patch(build, prefix: new HarmonyMethod(typeof(EditorLook), nameof(BeforeBuild)), postfix: new HarmonyMethod(typeof(EditorLook), nameof(AfterBuild)));
            harmony.Patch(show, prefix: new HarmonyMethod(typeof(EditorLook), nameof(BeforeShow)), finalizer: new HarmonyMethod(typeof(EditorLook), nameof(AfterShow)));
        }
        catch (Exception e)
        {
            log($"[cok] character screen: {e.Message.ReplaceLineEndings(" ")}; it shows children as the game draws them");
        }
    }

    /// <summary>
    /// Notes whose figure is asked for. The engine shows a draft without an edit by the character's own look, which in creation is not yet the
    /// mod's, and builds a figure anew only when the draft's version number changes. So for the length of this call the draft has another number:
    /// for a child in creation always, and once more each time painted files a figure lacked are finished.
    /// </summary>
    private static void BeforeShow(object __instance, CharacterId id, CharacterAppearance? own, out (CharacterDraft Draft, int Version)? __state)
    {
        __state = null;
        try
        {
            (_id, _draft, _creation) = (id, null, false);
            if (own is null || _editor!.GetValue(_panel!.GetValue(__instance)) is not { } session) return;

            _creation = _kind!.GetValue(session) is EditKind.Creation;
            if (_drafts!.GetValue(session) is not IDictionary drafts || drafts[id] is not CharacterDraft draft) return;

            _draft = draft;
            if (!Ours(draft.Record, own)) return;

            Shown shown = Drafts.GetOrCreateValue(draft);
            if (shown.Waiting is { } record && !SkinMaps.Files.Waits(record))
            {
                shown.Waiting = null;
                shown.Again++;
            }

            // During play an unedited draft is the character's own look, which the mod has drawn already.
            if (draft.Version == 0 && !_creation) return;

            __state = (draft, draft.Version);
            _setVersion!(draft, FirstVersion + shown.Again * PerBuild + draft.Version);
        }
        catch (Exception e)
        {
            Fault(e);
        }
    }

    /// <summary>A finalizer, so that the draft has its own number again also after a throw: CONFIRM asks by it whether anything was edited.</summary>
    private static void AfterShow((CharacterDraft Draft, int Version)? __state)
    {
        if (__state is { } was) _setVersion!(was.Draft, was.Version);
    }

    private static bool Ours(FcsRecord record, CharacterAppearance own) =>
        !_off && (_creation ? World?.Races.ByChildRace(RaceOf(record)) is not null : LookSides.Of(own) is { IsEmpty: false });

    private static string RaceOf(FcsRecord record) => record.References.TryGetValue("race", out var race) && race.Count > 0 ? race[0].TargetStringId : "";

    private static void BeforeBuild(ref FcsRecord record, CharacterAppearance own, out (FcsRecord Record, IReadOnlyList<LayerState>? Layers, CharacterDraft? Draft)? __state)
    {
        __state = null;
        try
        {
            // Besides the figure itself the engine builds what the next click may show. Those get no painted face: a sheet takes seconds to
            // make, and there would be one for every head in the list.
            CharacterDraft? draft = _draft is { } d && ReferenceEquals(d.Record, record) ? d : null;
            if (!Ours(record, own) || (_creation ? Created(record, own, draft is not null) : Edited(record, own)) is not { } look) return;

            FcsRecord copy = CharacterDraft.Copy(record);
            foreach ((string name, float value) in look.Floats) copy.Floats[name] = value;
            LookSides.Put(copy, draft is null ? look.Side with { Skin = null } : look.Side);
            record = copy;
            __state = (copy, look.Layers, draft);
        }
        catch (Exception e)
        {
            Fault(e);
        }
    }

    private static void AfterBuild(ref CharacterAppearance? __result, (FcsRecord Record, IReadOnlyList<LayerState>? Layers, CharacterDraft? Draft)? __state)
    {
        if (__result is not { } look || __state is not { } state) return;

        try
        {
            if (state.Layers is { } layers && LookLayers.Pushes(look.Bulges, layers) is { } bulges) __result = look.WithSimulationBulges(bulges, look.Bulges.Count);
            if (state.Draft is not { } draft) return;

            Drafts.GetOrCreateValue(draft).Waiting = SkinMaps.Files.Waits(state.Record) ? state.Record : null;
            if (Interlocked.Exchange(ref _firstLogged, 1) == 0) _log?.Invoke($"[cok] first child in the character screen: {(_creation ? "creation" : "play")}");
        }
        catch (Exception e)
        {
            Fault(e);
        }
    }

    /// <summary>
    /// During play: the draft with the values and the side entry the character is drawn with. Its layers the engine adds itself, from the
    /// character's own look. An adult has no values of the model, only an entry.
    /// </summary>
    private static (IReadOnlyDictionary<string, float> Floats, LookSide Side, IReadOnlyList<LayerState>? Layers)? Edited(FcsRecord record, CharacterAppearance own)
    {
        if (LookSides.Of(own) is not { } side || (own.Loadout?.Appearance.Record ?? own.Body?.Record) is not { } drawn) return null;
        // The command window's edit of anybody can change race and sex, and the entry is for the ones it was made for.
        if (RaceOf(record) != own.Race.StringId || (record.Bools.TryGetValue("sex female", out bool female) && female) != own.Female) return null;

        var floats = new Dictionary<string, float>(StringComparer.Ordinal);
        if (World?.Races.ByChildRace(own.Race.StringId) is { } entry)
            foreach (string name in ChildLook.WrittenNames(own.Female, entry))
                if (drawn.Floats.TryGetValue(name, out float value)) floats[name] = value;
        return (floats, side, null);
    }

    private static (IReadOnlyDictionary<string, float> Floats, LookSide Side, IReadOnlyList<LayerState>? Layers)? Created(FcsRecord record, CharacterAppearance own, bool keep) =>
        World is { ReadyTold: true } world && world.Growth.Previewed(_id, own.Character?.StringId ?? "", RaceOf(record), record, keep) is { } child
            && world.LookEngine is { } engine && world.Looks.Compute(child, engine) is { } look
            ? (look.Floats, look.Side, look.Layers)
            : null;

    private static void Fault(Exception e)
    {
        if (Interlocked.Exchange(ref _faultLogged, 1) == 0) _log?.Invoke($"[cok] look failed: character screen: {e.GetType().Name}: {e.Message.ReplaceLineEndings(" ")}");
    }
}
