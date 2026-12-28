using System.Collections.Immutable;
using System.Globalization;
using System.Numerics;
using Meitou.Data.Ui;
using Meitou.Game.Ui;
using Meitou.Modding;
using Meitou.Simulation;

namespace MeitouChildrenOfKenshi;

/// <summary>The captions of the panel's three buttons and the tooltip of the fallback button. Each is a message id of the catalogues, and nothing but
/// messages stands here, because the check of the catalogues reads every constant of this class. The engine shows a node's text and its tooltip
/// through the mod's catalogue by itself.</summary>
internal static class PanelButtons
{
    internal const string Bloodline = "Bloodline", Up = "Up", Down = "Down", Tooltip = "Opens and closes the Bloodline panel.";
}

/// <summary>
/// Where the panel, its parts and its button stand (design/interface.md 3.1, 3.2): the originals' numbers, each times the interface's scale,
/// which is 1 at 1080 lines. Pure, in pixels of the screen; the rows and the two paging buttons are places inside the panel.
/// </summary>
internal static class PanelPlace
{
    private const float Width = 491, Height = 462, Gap = 8;

    /// <summary>The width of a row at the scale 1: what is wider is cut there.</summary>
    internal const float RowWidth = 442;

    /// <summary>Right of the stats window; else left of it; else against the right edge of the screen, over the window. Without a window's place
    /// the fixed one of the fallback (3.1).</summary>
    internal static UiRect Panel(UiRect? window, float scale, Vector2 screen)
    {
        float width = Width * scale, height = Height * scale;
        if (window is not { } beside) return new UiRect(screen.X - width - 20 * scale, 40 * scale, width, height);

        float x = beside.X + beside.Width + Gap * scale;
        if (x + width > screen.X) x = beside.X - width - Gap * scale;
        if (x < 0) x = Math.Max(0, screen.X - width);

        // The original lets it run off the bottom.
        return new UiRect(x, Math.Clamp(beside.Y, 0, Math.Max(0, screen.Y - height)), width, height);
    }

    /// <summary>Row 1 to 14. The 3 in these places is the border of the originals' window, inside which they count.</summary>
    internal static UiPlacement Row(int row, float scale) => Inside(3 + 34, 3 + 15 + (row - 1) * 28, RowWidth, 28, scale);

    internal static UiPlacement Up(float scale) => Inside(3 + 181, 3 + 415, 62, 25, scale);

    internal static UiPlacement Down(float scale) => Inside(3 + 247, 3 + 415, 62, 25, scale);

    /// <summary>The Bloodline button on a heading of the stats window: its right edge on the heading's, centred on its height. The heading is as it
    /// was drawn, so its height has the scale in it already.</summary>
    internal static UiRect Button(UiRect heading, float scale)
    {
        float width = 120 * scale, height = MathF.Floor(heading.Height * 1.20f + 0.5f);
        return new UiRect(heading.X + heading.Width - width, heading.Y + MathF.Floor((heading.Height - height) / 2), width, height);
    }

    /// <summary>The fallback button, in the upper right corner of the screen: the place of the originals' retired launcher.</summary>
    internal static UiPlacement Fallback(float scale, Vector2 screen) => new(132 * scale, 32 * scale, screen.X - 152 * scale);

    private static UiPlacement Inside(float x, float y, float width, float height, float scale) => new(width * scale, height * scale, x * scale, y * scale);
}

/// <summary>A character as a window shows it: who, and the name for the log.</summary>
internal readonly record struct ShownCharacter(CharacterId Id, string Name);

/// <summary>What the panel needs of one frame of the game. <c>Drawn</c>: the interface shows and no conversation is open. <c>Shown</c>: the player's
/// character the HUD shows, for a panel that is not tied to the stats window and for the fallback button.</summary>
internal readonly record struct PanelFrame(float Scale, Vector2 Screen, int World, bool StatsOpen, bool Drawn, ShownCharacter? Shown, PanelView? View, double Seconds);

/// <summary>
/// The host's side of the Bloodline panel (design/interface.md 3.1, 3.2, 3.4): whether it is open and for whom, the place in the list of
/// children, and the drawing: the panel over the interface in both styles, its button inside the Faithful style's stats window, and the fallback
/// button of both styles. The texts come from the world (<see cref="PanelFeed"/>), which is told with a <see cref="PanelShow"/> whom to build
/// them for. Everything here runs on the host's thread, is in no save, and ends with the world.
/// An infant cannot be selected, so the stats window never shows one and it gets no panel of its own (3.2).
/// The button in Meitou's own stats window is drawn by <see cref="StatsWindowHooks"/>, which gives <see cref="Window"/> and calls <see cref="Press"/>.
/// </summary>
internal sealed class PanelUi(CokHost host) : IUiExtension
{
    /// <summary>The engine's id of the stats screen, in both styles.</summary>
    private const string Stats = "stats";

    /// <summary>So long, in drawn time, the engine may go without asking for the overlay before it counts as not drawn, and so long at most one
    /// frame counts: it asks at least every 0.05 seconds, and a hitch is one frame.</summary>
    private const double Unasked = 0.5, FrameMost = 0.1;

    /// <summary>So long the Faithful stats window may be open, in drawn time, before one of its two headings is asked for (3.1). Time and not
    /// frames: the engine keeps an arrangement for up to 0.05 seconds.</summary>
    private const double HeadingsWithin = 1;

    /// <summary>The font of the rows, and the size of their text at the scale 1.</summary>
    private const string RowFont = "Kenshi_StandardFont_Small";
    private const float RowText = 1.25f;

    private string _panelStyle = "", _rowStyle = "", _buttonStyle = "", _press = "", _pressFallback = "", _up = "", _down = "";

    // The two headings of the arrangement that is being made: the engine asks for them before it asks for the window's root.
    private UiRect? _attributes, _skills;

    private UiRect? _window;
    private ShownCharacter? _windowShows;
    private PanelFrame _frame;

    // The view as it came, the same with every text in the form that fits, and what that was measured for. The page is one of the fitted view.
    private PanelView? _came, _fitted, _paged;
    private (float Scale, Vector2 Screen, UiMode Mode) _fittedFor;
    private PanelPage? _page;
    private string _name = "";
    private double _unasked;
    private bool _buttonTold, _panelTold, _failed;

    // The style the overlay was last asked for in; null before the first time.
    private UiMode? _style;

    // The Faithful stats window: for how long it has been open without a heading, whether one came since it opened, and, until the game is closed,
    // that none came in time.
    private double _headless;
    private bool _headed, _noHeadings;
    private string? _fallbackTold;

    public string Id => host.ModId + ".panel";

    internal bool Open { get; private set; }

    /// <summary>Whose panel it is; null while it is closed.</summary>
    internal CharacterId? Shown { get; private set; }

    /// <summary>The one it showed last. It outlives closing, so that opening it again for the same character keeps the place in the list.</summary>
    internal CharacterId? LastShown { get; private set; }

    /// <summary>The first line of the list that is seen, from 0.</summary>
    internal int Scroll { get; private set; }

    /// <summary>It was opened from the stats window, stands beside it, follows it and closes with it.</summary>
    internal bool Tied { get; private set; }

    /// <summary>The interface's scale in the last frame; 0 before the first.</summary>
    internal float Scale => _frame.Scale;

    /// <summary>Why the button cannot stand inside the stats window of the style that is on; null when it can.</summary>
    private string? Lost => _style switch
    {
        UiMode.Meitou when !host.StatsWindow.Available => host.StatsWindow.Why,
        UiMode.Faithful when _noHeadings => "no headings in the stats window",
        _ => null,
    };

    /// <summary>"Bloodline button" acts only while "Family features" is on (answer 108). Read at every use: the switch acts both ways at once.</summary>
    internal bool ButtonOn => host.Settings.Current is { BloodlineButton: true, FamilyFeatures: true };

    public void Register(UiRegistration registration)
    {
        // The skins, fonts and colours of the templates the originals' script names. The rows are the light grey of the author's Workshop
        // pictures and not the template's near-black, which cannot be read on this skin (confirmed by the player on 2026-12-18).
        _panelStyle = registration.RegisterStyle("window", new UiStyle { Skin = "Kenshi_GenericWindowSkin" });
        _rowStyle = registration.RegisterStyle("row", new UiStyle
        {
            Skin = "Kenshi_TextBoxEmptySkin", FontName = RowFont, Text = new Vector4(0.596f, 0.596f, 0.588f, 1), TextAlign = "Left VCenter",
        });
        _buttonStyle = registration.RegisterStyle("button", new UiStyle
        {
            Skin = "Kenshi_Button1Skin", FontName = "Kenshi_PaintedTextFont_Medium", Text = new Vector4(0.4f, 0.3804f, 0.3569f, 1), TextAlign = "Center",
        });
        _press = registration.RegisterAction("press", _ =>
        {
            // While the window shows nobody a press does nothing.
            if (_windowShows is { } who) Press(who);
        });
        _pressFallback = registration.RegisterAction("press-fallback", _ =>
        {
            if (_frame.Shown is { } who) Press(who, tied: false);
        });
        _up = registration.RegisterAction("up", _ => Turn(-1));
        _down = registration.RegisterAction("down", _ => Turn(1));

        // Meitou's own stats window asks for none of the three.
        registration.AddScreenControls(Stats, "lbAttributes", UiAnchorPlacement.Inside, context => Heading(ref _attributes, context.Anchor));
        registration.AddScreenControls(Stats, "lbSkills", UiAnchorPlacement.Inside, context => Heading(ref _skills, context.Anchor));
        registration.AddScreenControls(Stats, "Root", UiAnchorPlacement.Inside, Button);
        registration.Contribute(UiSlots.Overlay, Build, 910);
    }

    // ---- opening, closing, paging ----------------------------------------------------------------------------------------------------------

    /// <summary>Each frame of a world on screen (<c>ModContext.AddFrame</c>). Nothing leaves it: a throw would remove the callback for good.</summary>
    internal void OnFrame(ModFrame frame)
    {
        try
        {
            // Who the HUD shows matters only to a panel that is not tied and to the fallback button.
            ShownCharacter? shown = (Open && !Tied) || Lost is not null ? Own(frame.Shown, frame.Snapshot) : null;
            Step(new PanelFrame(frame.UiScale, frame.ScreenSize, frame.WorldNumber, frame.IsOpen(Stats), frame.UiVisible && !frame.DialogueOpen, shown,
                frame.Snapshot.Extra<CokView>()?.Panel, frame.Seconds));
        }
        catch (Exception e)
        {
            if (!_failed) host.Log($"interface: the panel failed: {e.GetType().Name}: {e.Message.ReplaceLineEndings(" ")}; it is tried again with every frame");
            _failed = true;
        }
    }

    /// <summary>The character the HUD shows, when it is one of the player's.</summary>
    internal static ShownCharacter? Own(CharacterId? shown, WorldSnapshot snapshot) =>
        shown is not null && snapshot.Characters.FirstOrDefault(c => c.Id == shown) is { IsPlayer: true } own ? new ShownCharacter(own.Id, own.Name) : null;

    internal void Step(in PanelFrame frame)
    {
        bool another = frame.World != _frame.World;
        _frame = frame;
        if (another)
        {
            // The new world's feed begins closed, so it needs no order.
            (Open, Shown, LastShown, Scroll) = (false, null, null, 0);
            Window(null, null);
        }

        if (Open && (!ButtonOn || (Tied && !frame.StatsOpen))) Close();

        // While the stats window shows nobody, its panel keeps its character.
        if (Open && (Tied ? _windowShows : frame.Shown) is { } who)
        {
            if (who.Id != Shown) Show(who);
        }
        else if (Open && !Tied)
        {
            Close();
        }

        // Choice: "not drawn" for cok-panel-text is also half a second in which the engine did not ask for the overlay: it asks for none under the
        // character editor and the graphics page of the settings, and for the second a mod has no sign.
        _unasked += Math.Min(frame.Seconds, FrameMost);
        if (!Open || !frame.Drawn || _unasked > Unasked) host.PanelDrawn = null;

        // Choice: the second without a heading is one of drawn time, a frame counting for at most FrameMost: a hitch just after the window opened, or
        // the interface hidden with the window open, would else bring the fallback button for the rest of the game.
        if (!frame.StatsOpen || _style != UiMode.Faithful) (_headless, _headed) = (0, false);
        else if (!_headed && frame.Drawn && _unasked <= Unasked) _headless += Math.Min(frame.Seconds, FrameMost);
        _noHeadings |= _headless > HeadingsWithin;
    }

    /// <summary>The button: it closes the panel of the character it is pressed for, and opens that of any other.</summary>
    internal void Press(ShownCharacter who, bool tied = true)
    {
        if (Open && Shown == who.Id)
        {
            Close();
            return;
        }

        Tied = tied;
        Show(who);
    }

    /// <summary>Where the stats window stands and whom it shows, as it was drawn last; null for a place or a character it does not have.</summary>
    internal void Window(UiRect? place, ShownCharacter? shows) => (_window, _windowShows) = (place, shows);

    private void Show(ShownCharacter who)
    {
        if (LastShown != who.Id) Scroll = 0;
        (Open, Shown, LastShown, _name) = (true, who.Id, who.Id, who.Name);
        Order(who.Id);
    }

    private void Close()
    {
        (Open, Shown) = (false, null);
        Order(null);
    }

    private void Order(CharacterId? who) => host.Enqueue(new PanelShow(who) { Tick = host.Tick });

    /// <summary>"Up" and "Down". The world is not asked: the list is here, so the answer comes in the same frame.</summary>
    private void Turn(int lines)
    {
        // By the lines as they are drawn: a text that did not fit can have become two.
        if (View is { } view) Scroll = Math.Clamp(Scroll + lines, 0, Math.Max(0, (ReferenceEquals(view, _came) ? _fitted! : view).ChildRows.Length - PanelRows.Lines));
    }

    /// <summary>The texts, when they are of the character the panel shows: those of the one before stay in the snapshot until the world has taken the
    /// order.</summary>
    private PanelView? View => _frame.View is { } view && view.Who == Shown ? view : null;

    // ---- drawing ---------------------------------------------------------------------------------------------------------------------------

    private UiNode? Heading(ref UiRect? heading, UiRect place)
    {
        (heading, _headed) = (place, true);
        return null;
    }

    /// <summary>The line of the first button drawn inside the stats window, one for each style.</summary>
    internal static string ButtonLine(UiRect at) =>
        string.Create(CultureInfo.InvariantCulture, $"interface: button in the stats window at {at.X:0} {at.Y:0} {at.Width:0} {at.Height:0}");

    /// <summary>The Bloodline button inside the Faithful stats window. It is made anew from the open window each time that is arranged, so there is
    /// always exactly one; none once the fallback button has taken its place.</summary>
    private UiNode? Button(UiScreenContext context)
    {
        UiRect window = context.Anchor;
        Window(window, context.Character is { } shown ? new ShownCharacter(shown.Id, shown.Name) : null);

        UiRect? heading = _skills ?? _attributes;
        (_skills, _attributes) = (null, null);
        float scale = _frame.Scale;

        // Choice: headings that come after the fallback button has been brought, which then stays until the game is closed, bring no second button.
        if (heading is not { } at || scale <= 0 || !ButtonOn || _noHeadings) return null;

        UiRect place = PanelPlace.Button(at, scale);
        if (!_buttonTold) host.Log(ButtonLine(place));
        _buttonTold = true;
        return new UiNode("cok-bloodline", UiNodeKind.Button)
        {
            Text = PanelButtons.Bloodline, Style = _buttonStyle, TextScale = scale, Action = _press,
            Placement = new UiPlacement(place.Width, place.Height, place.X - window.X, place.Y - window.Y),
        };
    }

    /// <summary>The button that opens the panel when its place inside the stats window is lost (3.1), for the character the HUD shows.</summary>
    private UiNode Fallback(string why)
    {
        if (_fallbackTold != why) host.Log($"interface: fallback button shown ({why})");
        _fallbackTold = why;
        return new UiNode("cok-bloodline-fallback", UiNodeKind.Button)
        {
            Text = PanelButtons.Bloodline, Tooltip = PanelButtons.Tooltip, Style = _buttonStyle, TextScale = _frame.Scale, Action = _pressFallback,
            Placement = PanelPlace.Fallback(_frame.Scale, _frame.Screen),
        };
    }

    /// <summary>The panel and the fallback button over the interface. The engine also asks while the interface is hidden, and draws nothing of it
    /// then.</summary>
    private UiNode Build(UiFrameContext context)
    {
        (_unasked, _style) = (0, context.Mode);
        var root = new UiNode("cok-panel-root") { Placement = UiPlacement.Fill, Pickable = false, Layer = UiOverlayLayer.Popup };
        if (!_frame.Drawn) return root;

        if (Lost is { } why && ButtonOn && _frame is { Shown: not null, Scale: > 0 }) root.Children.Add(Fallback(why));
        if (!Open) return root;

        // Its texts carry the scale too: one that is given takes the place of the engine's own.
        float scale = _frame.Scale;
        UiRect at = PanelPlace.Panel(Tied ? _window : null, scale, _frame.Screen);
        PanelPage? page = Rows(context);
        var panel = new UiNode("cok-panel") { Style = _panelStyle, Placement = new UiPlacement(at.Width, at.Height, at.X, at.Y), Pickable = true };
        for (int row = 1; row <= PanelRows.Fixed + PanelRows.Lines; row++)
        {
            panel.Children.Add(new UiNode($"cok-panel-row{row}", UiNodeKind.Label)
            {
                Text = page?.Rows[row - 1] ?? "", Style = _rowStyle, TextScale = RowText * scale, Placement = PanelPlace.Row(row, scale),
            });
        }

        if (page?.Pages == true)
        {
            panel.Children.Add(new UiNode("cok-panel-up", UiNodeKind.Button) { Text = PanelButtons.Up, Style = _buttonStyle, TextScale = scale, Action = _up, Placement = PanelPlace.Up(scale) });
            panel.Children.Add(new UiNode("cok-panel-down", UiNodeKind.Button) { Text = PanelButtons.Down, Style = _buttonStyle, TextScale = scale, Action = _down, Placement = PanelPlace.Down(scale) });
        }

        root.Children.Add(panel);
        host.PanelDrawn = new PanelDrawn(at.X, at.Y, at.Width, at.Height, page?.Rows ?? NoRows);
        if (page is not null && !_panelTold)
        {
            _panelTold = true;
            host.Log($"first panel: {_name}");
        }

        return root;
    }

    private static readonly ImmutableArray<string> NoRows = [.. Enumerable.Repeat("", PanelRows.Fixed + PanelRows.Lines)];

    /// <summary>The fourteen rows at the present place, each text in the form that fits its row; null while the texts of this character are not
    /// there yet. Kept until the texts, the place or the size change, because the engine asks at least twenty times a second.</summary>
    private PanelPage? Rows(UiFrameContext context)
    {
        if (View is not { } came) return null;

        float scale = _frame.Scale;
        if (!ReferenceEquals(came, _came) || _fittedFor != (scale, _frame.Screen, context.Mode))
        {
            // A host that draws no text measures 0: there every text is shown whole.
            (_came, _fittedFor) = (came, (scale, _frame.Screen, context.Mode));
            _fitted = PanelRows.Fit(came, text => context.Measure(text, RowFont, RowText * scale).X <= PanelPlace.RowWidth * scale);
        }

        PanelView view = _fitted!;
        if (_page is { } kept && ReferenceEquals(view, _paged) && kept.Scroll == Scroll) return kept;

        PanelPage page = PanelRows.Page(view, Scroll, host.Tr);
        (_paged, _page, Scroll) = (view, page, page.Scroll);
        return page;
    }
}
