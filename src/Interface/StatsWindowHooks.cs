using System.Globalization;
using System.Reflection;
using HarmonyLib;
using Meitou.Data.Ui;
using Meitou.Game.Ui;
using Meitou.Simulation;

namespace MeitouChildrenOfKenshi;

/// <summary>
/// The Bloodline button in Meitou's own stats window (design/interface.md 3.1, 5.1), which takes no controls of a mod: one postfix tells where the
/// window stands, another draws the engine's own button on the Skills heading and tells whom the window shows. Both give what they see to
/// <see cref="PanelUi"/>. When the button cannot be drawn, <see cref="Available"/> is false and the panel shows its fallback button. One object
/// for the run of the game, held by <see cref="CokHost"/>; everything here but <see cref="TreatAsMissing"/> runs on the host's thread.
/// </summary>
public sealed class StatsWindowHooks(CokHost host)
{
    /// <summary>The name <c>cok-hook-fail</c> knows the hooks by (design/tests.md 3.8).</summary>
    internal const string HookName = "stats";

    /// <summary>The engine's id for the button's hover and press; any number that no control of its own has.</summary>
    private const ulong ButtonId = 0x434F4B424C4E;

    private const string Bounds = "MeitouStatsWindow.ResolveBounds", Grid = "MeitouStatsWindow.DrawSkillsGrid", Forged = "KitCanvas.ForgedButton";
    private const string OtherButton = "a button at the upper right of the screen opens the panel", OtherPlace = "the panel stands at a fixed place";

    // Harmony calls static methods: the one static reference to the host's object (design/interface.md 5, "Statics").
    private static StatsWindowHooks? _installed;

    private MethodInfo? _forged;
    private object?[] _arguments = [];
    private volatile bool _available, _placed;
    private UiRect? _window;
    private bool _told;

    /// <summary>False when the button is not drawn: a target is not there, the drawing has thrown, or the hooks are treated as missing.</summary>
    internal bool Available => _available;

    /// <summary>Why it is not, for the line of the fallback button.</summary>
    internal string Why { get; private set; } = "not installed";

    #region Start

    /// <summary>Looks the three members up and puts the two postfixes on, each by itself, so that one that is missing does not take the others with
    /// it. One line says how it went; nothing here stops the mod.
    /// Choice: a line of its own, as the voices and the limited editor have theirs; design/interface.md 5 has all three in one.</summary>
    internal void Install(Harmony harmony) => Install(harmony,
        typeof(UiHost).Assembly.GetType("Meitou.Game.Ui.Hud.MeitouStatsWindow"), typeof(UiHost).Assembly.GetType("Meitou.Game.Ui.Kit.KitCanvas"));

    /// <summary>With the two engine classes handed in, so that a test can hand in ones that lack a member.</summary>
    internal void Install(Harmony harmony, Type? window, Type? canvas)
    {
        var missing = new List<string>();
        _placed = Found(missing, Bounds, () => Method(window, "ResolveBounds") is { } bounds && bounds.ReturnType == typeof((UiRect, UiRect, UiRect))
            && Patch(harmony, bounds, nameof(AfterResolveBounds)));

        bool grid = Found(missing, Grid, () => Method(window, "DrawSkillsGrid") is { } draws && canvas is not null
            && Takes(draws, "canvas", canvas) && Takes(draws, "lead", typeof(CharacterSnapshot)) && Takes(draws, "r", typeof(UiRect)) && Takes(draws, "s", typeof(float))
            && Patch(harmony, draws, nameof(AfterDrawSkillsGrid)));
        bool forged = Found(missing, Forged, () => Method(canvas, "ForgedButton") is { } button && Prepare(button));

        _installed = this;
        _available = grid && forged;
        Why = string.Join(", ", missing) + " missing";
        host.Log(missing.Count == 0 ? "interface: stats window ok" : MissingLine(string.Join(", ", missing)));
    }

    private string MissingLine(string names) => $"interface: stats window missing {names}; {(_available ? OtherPlace : OtherButton)}";

    private static bool Found(List<string> missing, string name, Func<bool> look)
    {
        try
        {
            if (look()) return true;

            missing.Add(name);
        }
        catch (Exception e)
        {
            missing.Add($"{name} ({e.GetType().Name}: {e.Message.ReplaceLineEndings(" ")})");
        }

        return false;
    }

    private static MethodInfo? Method(Type? type, string name) => type is null ? null : AccessTools.Method(type, name);

    /// <summary>Harmony gives a postfix the arguments by their names.</summary>
    private static bool Takes(MethodInfo method, string name, Type type) => method.GetParameters().Any(p => p.Name == name && p.ParameterType == type);

    private static bool Patch(Harmony harmony, MethodInfo target, string postfix)
    {
        harmony.Patch(target, postfix: new HarmonyMethod(typeof(StatsWindowHooks), postfix));
        return true;
    }

    /// <summary>The arguments of the button's call: its id, place and caption, and the default of each of the others, however many this version of
    /// the engine has.</summary>
    private bool Prepare(MethodInfo button)
    {
        ParameterInfo[] parameters = button.GetParameters();
        if (button.ReturnType != typeof(bool) || parameters.Length < 3 || !parameters[3..].All(static p => p.HasDefaultValue)
            || parameters[0].ParameterType != typeof(ulong) || parameters[1].ParameterType != typeof(UiRect) || parameters[2].ParameterType != typeof(string)) return false;

        _arguments = [ButtonId, null, null, .. parameters[3..].Select(static p => p.DefaultValue)];
        _forged = button;
        return true;
    }

    /// <summary><c>cok-hook-fail stats</c>: all three are treated as missing until the game is closed. One line; none when the button was not
    /// there before, which has been said.</summary>
    internal void TreatAsMissing()
    {
        if (!_available) return;

        Why = $"{Bounds}, {Grid}, {Forged} missing";
        (_available, _placed) = (false, false);
        host.Log(MissingLine($"{Bounds}, {Grid}, {Forged}"));
    }

    #endregion

    #region The postfixes

    /// <summary>The window's place, at each drawing, before its parts are drawn.
    /// Choice: without the try/catch of design/interface.md 5.1a: one value is copied, and nothing here can throw.</summary>
    private static void AfterResolveBounds((UiRect Win, UiRect Head, UiRect Body) __result)
    {
        if (_installed is { } hooks) hooks._window = __result.Win;
    }

    /// <summary>A throw here would take the game's interface with it: it switches the button off instead.</summary>
    private static void AfterDrawSkillsGrid(object canvas, CharacterSnapshot? lead, UiRect r, float s)
    {
        if (_installed is not { } hooks) return;

        try
        {
            hooks.Drawn(canvas, lead, r, s);
        }
        catch (Exception e)
        {
            hooks.Failed(e);
        }
    }

    private void Failed(Exception e)
    {
        if (!_available) return;

        Why = "the drawing failed";
        _available = false;
        host.Log($"interface: stats window failed: {e.GetType().Name}: {e.Message.ReplaceLineEndings(" ")}; {OtherButton}");
    }

    /// <summary>The skills have been drawn into <paramref name="grid"/>; their heading is the strip above it, in the window's own scale.</summary>
    private void Drawn(object canvas, CharacterSnapshot? lead, UiRect grid, float windowScale)
    {
        // Told without the button too: a panel that was opened from the window stays tied to it.
        PanelUi panel = host.Panel;
        ShownCharacter? shown = lead is null ? null : new ShownCharacter(lead.Id, lead.Name);
        panel.Window(_placed ? _window : null, shown);
        if (!_available || !panel.ButtonOn || panel.Scale <= 0) return;

        // Not on whole pixels, as the window's own parts are not.
        var heading = new UiRect(grid.X, grid.Y - 18 * windowScale, grid.Width, 16 * windowScale);
        UiRect place = PanelPlace.Button(heading, panel.Scale);
        place = place with { Y = heading.Y + (heading.Height - place.Height) / 2 };
        if (!_told) host.Log(PanelUi.ButtonLine(place));
        _told = true;

        (_arguments[1], _arguments[2]) = (place, host.Tr(PanelButtons.Bloodline, []));
        if (_forged!.Invoke(canvas, BindingFlags.DoNotWrapExceptions, null, _arguments, CultureInfo.InvariantCulture) is true && shown is { } who) panel.Press(who);
    }

    #endregion
}
