using System.Collections.Frozen;
using System.Reflection;
using HarmonyLib;
using Meitou.Simulation;

namespace MeitouChildrenOfKenshi;

/// <summary>
/// The world's side of the Christmas beards (answer 211): which characters of this world the mod holds as children. It hands the set to
/// <see cref="ChristmasDress"/>, which the drawing asks. A steady tick compares two values and allocates nothing. Nothing of it is
/// saved or hashed: it only steers a drawing.
/// </summary>
public sealed class ChildrenFeed(CokWorld world)
{
    private FrozenSet<CharacterId>? _children;
    private ulong _revision;
    private bool _loaded;

    /// <summary>A tracked child came into the world again, under a new engine id: nothing saved changes with that.</summary>
    public void ChildLoaded() => _loaded = true;

    /// <summary>
    /// Run in step 7, and at the end of <c>Ready</c>: a loaded world can stand in a pause before its first tick, and it is drawn then.
    /// Choice: "held as a child" is every entry of <c>CokWorld.Children</c>, so also a child whose growth <c>cok-untag</c> stopped and a
    /// grown one that a mark or a failed race change keeps in the child's body. The entry goes when the race change is finished.
    /// Choice: a suspended mod names no child and the game's own beards stand, as everything else of the mod rests.
    /// </summary>
    public void Step()
    {
        if (world.Suspended is not null) _children = FrozenSet<CharacterId>.Empty;
        else if (_children is null || _loaded || _revision != world.Revision)
        {
            var ids = new HashSet<CharacterId>();
            foreach (Child child in world.Children.Values)
            {
                // One that is not in the world now has no engine id; it is asked again when it is loaded.
                CharacterId id = world.Growth.Engine?.Find(child.Lasting) ?? CharacterId.None;
                if (!id.IsNone) ids.Add(id);
            }

            // The revision rises far more often than a child comes or goes.
            if (_children is null || !_children.SetEquals(ids)) _children = ids.ToFrozenSet();
            (_revision, _loaded) = (world.Revision, false);
        }

        world.Host.Christmas.Children = _children;
    }
}

/// <summary>
/// No white Christmas beard on a child (answer 211): from 23 to 31 December the engine dresses everybody of the
/// player's squad. A postfix on the engine's <c>ChristmasState.Wears</c>, which both the drawing and the tick boxes of the inventory's
/// Christmas window ask, turns the default of the beard off for the mod's children. The player's own tick stands, and so does every
/// other piece. One object for the run of the game, held by <see cref="CokHost"/>.
/// </summary>
public sealed class ChristmasDress(CokHost host)
{
    /// <summary>The name <c>cok-hook-fail</c> knows the hook by.</summary>
    internal const string HookName = "christmas";

    private const string Instead = "children wear the Christmas beard as adults do";

    // Harmony calls static methods: the one static reference to the host's object.
    private static ChristmasDress? _installed;

    // Written by the world's step and read by the drawing, on its own threads: an immutable set, replaced as a whole.
    private volatile FrozenSet<CharacterId> _children = FrozenSet<CharacterId>.Empty;
    private volatile bool _available;
    private int _told, _failed;

    // The engine's bit of the beard, asked of the running engine: a constant would be the one of the engine this was built with.
    private int _beard;

    /// <summary>The children of the running world, by the engine's ids.</summary>
    internal FrozenSet<CharacterId> Children
    {
        get => _children;
        set => _children = value;
    }

    /// <summary>False when the hook is not in place, has thrown, or is treated as missing: the engine's defaults stand.</summary>
    internal bool Available => _available;

    internal int Beard => _beard;

    #region Start

    /// <summary>Puts the postfix on. One line says how it went; nothing here stops the mod.</summary>
    internal void Install(Harmony harmony) => Install(harmony, typeof(World).Assembly.GetType("Meitou.Simulation.ChristmasState"));

    /// <summary>With the engine class handed in, so that a test can hand in one that lacks a member.</summary>
    internal void Install(Harmony harmony, Type? state)
    {
        const BindingFlags any = BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;
        var missing = new List<string>();
        MethodInfo? wears = null;
        try
        {
            wears = state?.GetMethod("Wears", any, [typeof(CharacterId), typeof(int)]);
            if (wears is null || wears.IsStatic || wears.ReturnType != typeof(bool)) missing.Add("ChristmasState.Wears");

            // Without the choices a player's own tick could not be told from the default.
            if (state?.GetProperty("Outfits", any)?.PropertyType != typeof(IReadOnlyList<ChristmasOutfit>)) missing.Add("ChristmasState.Outfits");
            _beard = state?.GetMethod("Part", any, [typeof(string)])?.Invoke(null, ["beards"]) is int bit ? bit : 0;
            if (_beard == 0) missing.Add("ChristmasState.Part(beards)");

            if (missing.Count == 0) harmony.Patch(wears, postfix: new HarmonyMethod(typeof(ChristmasDress), nameof(AfterWears)));
        }
        catch (Exception e)
        {
            missing.Add($"ChristmasState ({e.GetType().Name}: {e.Message.ReplaceLineEndings(" ")})");
        }

        _installed = this;
        _available = missing.Count == 0;
        host.Log(_available ? "look: Christmas beards ok" : MissingLine(string.Join(", ", missing)));
    }

    private static string MissingLine(string names) => $"look: Christmas beards missing {names}; {Instead}";

    /// <summary><c>cok-hook-fail christmas</c>: the hook is treated as missing until the game is closed. One line; none when it was
    /// missing before, which the start has said.</summary>
    internal void TreatAsMissing()
    {
        if (!_available) return;

        _available = false;
        host.Log(MissingLine("ChristmasState.Wears"));
    }

    #endregion

    #region The postfix

    /// <summary>A throw here would reach the game's drawing: it switches the feature off instead, and the engine's answer stands.</summary>
    private static void AfterWears(object __instance, CharacterId __0, int __1, ref bool __result)
    {
        if (!__result || _installed is not { _available: true } dress || __1 != dress._beard) return;

        try
        {
            if (!dress._children.Contains(__0) || HasOwnChoice(__instance, __0, __1)) return;

            __result = false;
            if (Interlocked.Exchange(ref dress._told, 1) == 0) dress.Log("first Christmas beard left off a child");
        }
        catch (Exception e)
        {
            dress._available = false;
            if (Interlocked.Exchange(ref dress._failed, 1) == 0)
                dress.Log($"look: Christmas beards failed: {e.GetType().Name}: {e.Message.ReplaceLineEndings(" ")}; {Instead}");
        }
    }

    private void Log(string text) => host.Log(text);

    /// <summary>Whether the player has set this box for this character: the engine's own test, which comes before its default. In a
    /// method of its own, so that an engine without one of these members throws into the catch above.</summary>
    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
    private static bool HasOwnChoice(object state, CharacterId id, int part)
    {
        IReadOnlyList<ChristmasOutfit> outfits = ((ChristmasState)state).Outfits;
        for (int i = 0; i < outfits.Count; i++)
        {
            if (outfits[i].Character == id && (outfits[i].Specified & part) != 0) return true;
        }

        return false;
    }

    #endregion
}
