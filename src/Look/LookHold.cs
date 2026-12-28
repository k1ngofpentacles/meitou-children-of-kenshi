using System.Collections;
using System.Diagnostics;
using System.Reflection;
using HarmonyLib;
using Meitou.Data.Characters;
using Meitou.Game.Rendering.Frame;

namespace MeitouChildrenOfKenshi;

/// <summary>What stands of the correction of one look: the answers of all its parts together (V209, point 4 e).</summary>
internal enum Standing
{
    /// <summary>The engine has not built the look, or has not baked it since it was last dropped: nothing has been asked.</summary>
    Unasked,

    /// <summary>A worker is at one of its parts.</summary>
    Waiting,

    /// <summary>Every part is written, has nothing to write or is left alone.</summary>
    Answered,

    /// <summary>A part's correction cannot be made: a fault, no noted file, or no room on the graphics card.</summary>
    Impossible,
}

/// <summary>
/// The rules of the hold without the renderer (V209, points 2 and 4 c, d), so that the bench can play them: for each drawn character, whether
/// the look it asks for may be drawn, or what was on screen before stays, or nothing of it is drawn yet.
/// </summary>
internal sealed class HoldBook
{
    internal enum Act
    {
        /// <summary>The look is drawn.</summary>
        Pass,

        /// <summary>The look before it stays on screen, and the new one is made ready out of sight.</summary>
        Keep,

        /// <summary>Nothing was on screen before: the look is made ready out of sight and nothing is drawn.</summary>
        Hide,
    }

    /// <summary>The longest a look is held for its shape (V209, 4 c): about eight times the longest moment measured without the hold.</summary>
    internal const double Longest = 1.0;

    /// <summary>The longest a girl is held until the copies of her maps are made (V233, point 4): 3 to 9 seconds were measured.</summary>
    internal const double LongestForCopies = 20;

    /// <summary>The most one renderer update counts for: a standstill of the game (a save, a load) is no time a worker was waited for.</summary>
    private const double LongestUpdate = 0.1;

    private sealed class Wait
    {
        /// <summary>The look that is drawn although its correction is not answered: given up, or passed at once.</summary>
        public object? Let;

        /// <summary>The time waited for her shape, and for her copies.</summary>
        public double Seconds, ForCopies;

        /// <summary>Counted among the waits for copies.</summary>
        public bool Held;
        public long Update;
    }

    private readonly Dictionary<long, Wait> _waits = [];

    /// <summary>The holds that ended without an answer.</summary>
    internal int GaveUp { get; private set; }

    /// <summary>The girls who were drawn at last although their copies were not there.</summary>
    internal int CopiesGaveUp { get; private set; }

    /// <summary>The waits for copies that were begun, and the seconds of the longest.</summary>
    internal int CopiesHeld { get; private set; }

    internal double CopiesLongest { get; private set; }

    /// <summary>The characters that something is remembered of.</summary>
    internal int Count => _waits.Count;

    internal void ForgetLongest() => CopiesLongest = 0;

    internal void CountAnew() => (GaveUp, CopiesGaveUp, CopiesHeld, CopiesLongest) = (0, 0, 0, 0);

    /// <param name="key">The character in the draw list.</param>
    /// <param name="look">The look it asks for, one with a marked set.</param>
    /// <param name="before">The look it was drawn with in the update before; null when it was not drawn.</param>
    /// <param name="alike">Whether that look may stand in for the new one: the same race, sex and headlessness (4 d).</param>
    /// <param name="seconds">The time since the update before.</param>
    /// <param name="update">The number of this update.</param>
    /// <param name="gaveUp">True when this call ended a hold without an answer.</param>
    /// <param name="lacks">Whether the look was built without a copy of its maps (<see cref="SkinMaps.Lacks"/>). It is never the one that is waited for: when
    /// the copies are made, another look takes its place.</param>
    internal Act Decide(long key, object look, Standing standing, object? before, bool alike, double seconds, long update, out bool gaveUp, bool lacks = false)
    {
        gaveUp = false;
        if (standing == Standing.Answered && !lacks)
        {
            _waits.Remove(key);
            return Act.Pass;
        }

        if (!_waits.TryGetValue(key, out Wait? wait)) _waits[key] = wait = new Wait();
        wait.Update = update;

        // On screen already (the character editor has just been closed): taking her away would be worse. Another race, sex or head passes at once.
        if (ReferenceEquals(before, look) || before is not null && !alike)
        {
            (wait.Let, wait.Seconds) = (look, 0);
            return Act.Pass;
        }

        // Her copies have a clock of their own, which goes on over every look that lacks one, until she has a look that lacks none.
        bool copies = false;
        if (lacks && wait.ForCopies < LongestForCopies)
        {
            if (!wait.Held) (wait.Held, CopiesHeld) = (true, CopiesHeld + 1);
            wait.ForCopies += Math.Clamp(seconds, 0, LongestUpdate);
            CopiesLongest = Math.Max(CopiesLongest, wait.ForCopies);
            copies = wait.ForCopies < LongestForCopies;
            if (!copies)
            {
                CopiesGaveUp++;
                gaveUp = true;
            }
        }

        if (!copies && ReferenceEquals(wait.Let, look))
        {
            if (standing != Standing.Unasked) return Act.Pass;

            // The engine has dropped her parts since, so they are asked for anew.
            (wait.Let, wait.Seconds) = (null, 0);
        }

        // Choice: the clock runs only while a worker is waited for. A look the engine has not built or baked yet could not be drawn if it were let
        // through, and drawn the moment it is baked it would be uncorrected. A second change goes on with the clock of the first (4 c).
        if (standing == Standing.Waiting) wait.Seconds += Math.Clamp(seconds, 0, LongestUpdate);
        if (standing == Standing.Answered) wait.Seconds = 0;
        if (copies) return before is null ? Act.Hide : Act.Keep;
        if (standing == Standing.Answered) return Act.Pass;

        if (standing == Standing.Impossible || wait.Seconds >= Longest)
        {
            (wait.Let, wait.Seconds) = (look, 0);
            GaveUp++;
            gaveUp = true;
            return Act.Pass;
        }

        return before is null ? Act.Hide : Act.Keep;
    }

    /// <summary>Forgets who has not been asked about for <paramref name="updates"/> updates.</summary>
    internal void Forget(long update, long updates)
    {
        foreach ((long key, Wait wait) in _waits)
            if (update - wait.Update > updates) _waits.Remove(key);
    }
}

/// <summary>
/// No child is drawn before the correction of her shape is answered (unit look-23; V209 of
/// research/decisions-sitting-dismissed-loss-2026-12-25.md). The engine bakes a look's parts when it first draws it, and the mod's correction of
/// them (<see cref="ChestBake"/>) is written some updates later. So a look with a marked set is baked out of sight first: a prefix on the
/// renderer's gathering of the draw list lists it once more, hidden, under a key of its own that is among the portrait keys, which makes the engine
/// pose and bake it without drawing it; the correction is written over it as ever; and until every part is answered the look before stays in its
/// place, or nothing where nothing was. Then the look is let through: its parts are the ones already corrected.
/// <para>
/// The eighth hook, with a flag of its own: without it a girl keeps her corrected body and today's moment. It also counts the updates in which a
/// look was drawn uncorrected, by the parts and not by the jobs: a second girl with the same parts starts no job.
/// </para>
/// <para>
/// A second cause (V233 of research/decisions-sitting-carried-baby-2026-12-26.md): a girl's look that was built before the copies of her body's and her
/// shirt's maps were made has the grown woman's paint on it (<see cref="SkinMaps.Lacks"/>). It is held in the same way, 20 seconds at most; when the
/// copies are there the look queue builds her another, and that one is let through.
/// </para>
/// </summary>
internal static class LookHold
{
    /// <summary>The name <c>cok-hook-fail</c> knows the eighth hook by.</summary>
    internal const string HookName = "hold";

    /// <summary>Whether looks are held. False: they are drawn at once, and still counted while the hook is in place.</summary>
    internal static bool Available => _placed && !_off;

    /// <summary>The character editor is open: no look is held there (4 f), so that nothing that waits for a figure waits for a worker.</summary>
    internal static bool EditorOpen { get; set; }

    /// <summary>The bit that makes the key of the copy out of sight. Bits 50 to 55 are the engine's, from 56 on stands the world's number, and
    /// below 49 the character's.</summary>
    internal const long KeyBit = 1L << 49;

    /// <summary>The engine's drawings of no character of the world: the previews of a start (50) and of the editor (51), a cut-off head and the dye
    /// preview (54), a look that waits for its files (55).</summary>
    private const long NotHeld = 1L << 50 | 1L << 51 | 1L << 54 | 1L << 55;

    private static volatile bool _placed, _off;
    private static int _firstLogged, _firstForCopies;
    private static string _causesLogged = "";

    private static readonly HoldBook Book = new();
    private static readonly List<CharacterInstance> Hidden = [];

    /// <summary>Who is drawn with a marked set in this update, under which key.</summary>
    private static readonly List<long> Marked = [];

    private static object? _renderer;
    private static long _uncorrected, _unflattened, _lastTicks;

    #region The engine's members

    private const BindingFlags Any = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;

    private static MethodInfo? _gather;
    private static PropertyInfo? _draws, _loadBudget;
    private static FieldInfo? _assets, _portraitKeys, _states, _stamp, _stateAsset, _stateSeen, _look, _active, _bound, _entries, _partial, _sequence, _lastUsed;

    private static FieldInfo Field(Type type, string name) => type.GetField(name, Any) ?? throw new MissingMemberException($"{type.Name}.{name}");

    private static PropertyInfo Property(Type type, string name) => type.GetProperty(name, Any) ?? throw new MissingMemberException($"{type.Name}.{name}");

    /// <summary>Looks the members up; throws with the name of the first that is not there or not what it was.</summary>
    internal static void Find()
    {
        Type renderer = ChestBake.Renderer("CharacterRenderer") ?? throw new MissingMemberException("CharacterRenderer");
        Type asset = ChestBake.Renderer("CharacterAsset") ?? throw new MissingMemberException("CharacterAsset");
        _gather = AccessTools.Method(renderer, "GatherLive") ?? throw new MissingMemberException("CharacterRenderer.GatherLive");
        (_draws, _loadBudget) = (Property(renderer, "Draws"), Property(renderer, "LoadBudget"));
        (_assets, _portraitKeys, _states, _stamp) = (Field(renderer, "_assets"), Field(renderer, "_portraitKeys"), Field(renderer, "_states"), Field(renderer, "_updateStamp"));
        Type state = _states.FieldType.IsGenericType ? _states.FieldType.GetGenericArguments()[^1] : throw new MissingMemberException("CharacterRenderer._states");
        (_stateAsset, _stateSeen) = (Field(state, "Asset"), Field(state, "Seen"));
        (_look, _active, _bound) = (Field(asset, "Appearance"), Field(asset, "ActiveBulges"), Field(asset, "BulgeBound"));
        (_entries, _partial, _sequence) = (Field(_bound.FieldType, "Entries"), Field(_bound.FieldType, "Partial"), Field(_bound.FieldType, "Sequence"));
        _lastUsed = Field(_entries.FieldType.GetElementType() ?? throw new MissingMemberException("BulgeBinding.Entries"), "LastUsedFrame");

        if (_draws.PropertyType != typeof(CharacterDrawList) || _loadBudget.PropertyType != typeof(int) || _portraitKeys.FieldType != typeof(HashSet<long>)
            || !typeof(IDictionary).IsAssignableFrom(_assets.FieldType) || !typeof(IDictionary).IsAssignableFrom(_states.FieldType) || _stamp.FieldType != typeof(long)
            || _stateSeen.FieldType != typeof(long) || _lastUsed.FieldType != typeof(long) || _partial.FieldType != typeof(bool) || _look.FieldType != typeof(CharacterAppearance))
            throw new MissingMemberException("a member of CharacterRenderer is not what it was");
    }

    #endregion

    /// <summary>After <see cref="ChestBake.Install"/>: without its hooks there is no correction to wait for.</summary>
    internal static void Install(Harmony harmony, Action<string> log)
    {
        if (!ChestBake.Available) return;

        try
        {
            Find();
            harmony.Patch(_gather, prefix: new HarmonyMethod(typeof(LookHold), nameof(BeforeGather)));
            _placed = true;
        }
        catch (Exception e)
        {
            log($"[cok] look hold: {e.Message.ReplaceLineEndings(" ")} not found; a girl's new look is drawn some pictures before its shape is ready");
        }
    }

    /// <summary><c>cok-hook-fail hold</c>: no look is held until the game is closed. They are still counted.</summary>
    internal static void TreatAsMissing()
    {
        _off = true;
        ChestBake.Log?.Invoke("[cok] look hold: treated as missing; a girl's new look is drawn some pictures before its shape is ready");
    }

    /// <summary>The longest wait for copies counts anew, as that of the shapes' jobs does (<c>cok-look-stats mark</c>).</summary>
    internal static void ForgetLongest() => Book.ForgetLongest();

    /// <summary>A new world counts from here.</summary>
    internal static void CountAnew()
    {
        _uncorrected = _unflattened = 0;
        Book.CountAnew();
    }

    /// <summary>
    /// <c>uncorrected</c>: the renderer updates in which somebody with a marked set was drawn, in the world or in a portrait, while a part was not
    /// answered; <c>hold-gave-up</c>: the holds that ended without an answer. <c>unflattened</c> and <c>copies-gave-up</c>: the same of girls who lack a
    /// copy of their maps; <c>copies-held</c> and <c>copies-longest</c>: how many waits for copies there were, and the longest. Without the hook nobody
    /// counts.
    /// </summary>
    internal static string CountsText() => _placed
        ? FormattableString.Invariant($"unflattened={_unflattened} copies-held={Book.CopiesHeld} copies-longest={Book.CopiesLongest:0.0}s copies-gave-up={Book.CopiesGaveUp} uncorrected={_uncorrected} hold-gave-up={Book.GaveUp}")
        : "uncorrected=unknown hold-gave-up=0";

    /// <summary>Render thread, after the draw list is filled and the portrait keys are gathered, before the update's jobs start.</summary>
    private static void BeforeGather(object __instance)
    {
        Marked.Clear();
        _renderer = __instance;
        try
        {
            Hold(__instance);
        }
        catch (Exception e)
        {
            Hidden.Clear();
            ChestBake.Fault("CharacterRenderer.GatherLive", e);
        }
    }

    private static void Hold(object renderer)
    {
        long now = Stopwatch.GetTimestamp();
        double seconds = _lastTicks == 0 ? 0 : Stopwatch.GetElapsedTime(_lastTicks, now).TotalSeconds;
        _lastTicks = now;

        var draws = (CharacterDrawList)_draws!.GetValue(renderer)!;
        HashSet<long>? portraits = null;
        long update = 0;
        bool holds = false;
        List<CharacterInstance> items = draws.Items;
        for (int i = 0; i < items.Count; i++)
        {
            CharacterInstance one = items[i];
            if (one.Appearance is null) continue;

            bool marked = IsMarked(one.Appearance), lacks = SkinMaps.Lacks(one.Appearance);
            if (!marked && !lacks) continue;

            if (portraits is null)
            {
                portraits = (HashSet<long>)_portraitKeys!.GetValue(renderer)!;
                update = (long)_stamp!.GetValue(renderer)!;
                holds = Available && !EditorOpen && (int)_loadBudget!.GetValue(renderer)! != 0;
            }

            // Hidden and without a portrait: the engine does not draw it, and bakes nothing.
            if (one.Hidden && !portraits.Contains(one.Key)) continue;

            if (holds && (one.Key & NotHeld) == 0 && one.BlendFrom is null && one.FreezeFrom is null)
            {
                CharacterAppearance look = one.Appearance;
                string cause = "";
                Standing standing = marked ? StandingOf(renderer, look, update, out cause) : Standing.Answered;
                CharacterAppearance? before = Before(renderer, one.Key, update);
                bool alike = before is not null && before.Race == look.Race && before.Female == look.Female && before.Headless == look.Headless;
                int copies = Book.CopiesGaveUp;
                HoldBook.Act act = Book.Decide(one.Key, look, standing, before, alike, seconds, update, out bool gaveUp, lacks);
                if (copies != Book.CopiesGaveUp) SayGaveUp("the copies of her maps are not made yet", "with the game's own paint");
                else if (gaveUp) SayGaveUp(cause, "without the correction of her shape");
                if (act != HoldBook.Act.Pass)
                {
                    Hidden.Add(one with
                    {
                        Key = one.Key ^ KeyBit, Hidden = true, Character = null, Anchor = null, Bones = null, Bolts = [], BoneMeshes = [], Mouth = null, FullRateAnimation = false,
                    });
                    if (lacks)
                    {
                        if (Interlocked.Exchange(ref _firstForCopies, 1) == 0) ChestBake.Log?.Invoke($"[cok] first look held until the copies of its maps are made ({(act == HoldBook.Act.Keep ? "the look before stays" : "not drawn before")})");
                    }
                    else if (Interlocked.Exchange(ref _firstLogged, 1) == 0) ChestBake.Log?.Invoke($"[cok] first look held until its shape is ready ({(act == HoldBook.Act.Keep ? "the look before stays" : "not drawn before")})");
                    if (act == HoldBook.Act.Hide)
                    {
                        items.RemoveAt(i--);
                        continue;
                    }

                    items[i] = one with { Appearance = before! };
                    if (!IsMarked(before!) && !SkinMaps.Lacks(before!)) continue;
                }
            }

            Marked.Add(one.Key);
        }

        foreach (CharacterInstance hidden in Hidden)
        {
            items.Add(hidden);
            portraits!.Add(hidden.Key);
        }

        Hidden.Clear();
        if (update % 600 == 0 && Book.Count > 0) Book.Forget(update, 600);
    }

    private static bool IsMarked(CharacterAppearance look)
    {
        IReadOnlyList<LookBulge> bulges = look.Bulges;
        for (int i = 0; i < bulges.Count; i++)
            if (TrunkMove.IsMarked(bulges[i].Stretch)) return true;
        return false;
    }

    /// <summary>The look that <paramref name="key"/> was drawn with in the update before this one, or null.</summary>
    private static CharacterAppearance? Before(object renderer, long key, long update) =>
        ((IDictionary)_states!.GetValue(renderer)!)[key] is { } state && (long)_stateSeen!.GetValue(state)! == update - 1 && _stateAsset!.GetValue(state) is { } asset
            ? (CharacterAppearance?)_look!.GetValue(asset)
            : null;

    private static Standing StandingOf(object renderer, CharacterAppearance look, long update, out string cause)
    {
        cause = "no answer in time";
        var assets = (IDictionary)_assets!.GetValue(renderer)!;
        if (!assets.Contains(look)) return Standing.Unasked;

        // Null: the engine could not build it and draws nobody.
        return assets[look] is { } asset ? StandingOf(asset, update, ref cause) : Standing.Answered;
    }

    /// <summary>
    /// The answers of an asset's parts together. An answered one's parts are marked as used in <paramref name="update"/>: between here and the
    /// bake of the same update the engine may drop parts that were idle, to make room for somebody else's.
    /// </summary>
    internal static Standing StandingOf(object asset, long update, ref string cause)
    {
        if (_bound!.GetValue(asset) is not { } bound || !ReferenceEquals(_sequence!.GetValue(bound), _active!.GetValue(asset))) return Standing.Unasked;

        var entries = (Array)_entries!.GetValue(bound)!;
        var all = Standing.Answered;
        foreach (object entry in entries)
        {
            if (!ChestBake.IsAlive(entry)) return Standing.Unasked;

            switch (ChestBake.AnswerOf(entry))
            {
                case ChestBake.Answer.Failed: (all, cause) = (Standing.Impossible, "a correction could not be made"); break;
                case ChestBake.Answer.NoFile: (all, cause) = (Standing.Impossible, "a part without a noted mesh file"); break;
                case ChestBake.Answer.NotAsked or ChestBake.Answer.UnderWay when all == Standing.Answered: all = Standing.Waiting; break;
            }
        }

        if ((bool)_partial!.GetValue(bound)!) (all, cause) = (Standing.Impossible, "no room on the graphics card");
        if (all == Standing.Answered)
            foreach (object entry in entries) _lastUsed!.SetValue(entry, update);
        return all;
    }

    /// <summary>After the update's bake: whether somebody is drawn with a part that is not answered.</summary>
    internal static void Count()
    {
        if (Marked.Count == 0 || _renderer is not { } renderer) return;

        long update = (long)_stamp!.GetValue(renderer)!;
        var states = (IDictionary)_states!.GetValue(renderer)!;
        string cause = "";
        bool uncorrected = false, unflattened = false;
        foreach (long key in Marked)
        {
            // Not gathered in this update: too small to show, out of reach, or not built yet.
            if (states[key] is not { } state || (long)_stateSeen!.GetValue(state)! != update || _stateAsset!.GetValue(state) is not { } asset) continue;

            var look = (CharacterAppearance)_look!.GetValue(asset)!;
            uncorrected = uncorrected || IsMarked(look) && StandingOf(asset, update, ref cause) != Standing.Answered;
            unflattened = unflattened || SkinMaps.Lacks(look);
            if (uncorrected && unflattened) break;
        }

        if (uncorrected) _uncorrected++;
        if (unflattened) _unflattened++;
        Marked.Clear();
    }

    private static void SayGaveUp(string cause, string drawn)
    {
        if (_causesLogged.Contains(cause, StringComparison.Ordinal)) return;

        _causesLogged += cause + ";";
        ChestBake.Log?.Invoke($"[cok] look hold given up: {cause}; she is drawn {drawn}");
    }
}
