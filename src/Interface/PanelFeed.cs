using System.Collections.Immutable;
using Meitou.Simulation;
using Meitou.Simulation.Locks;

namespace MeitouChildrenOfKenshi;

/// <summary>
/// The Bloodline panel shows this character from now on; null: nothing is shown any more (design/interface.md 2.2). The panel's display sends
/// it (3.4). A paused command, so that the panel opens and follows in a pause. It has no network codec: the mod is for single player.
/// </summary>
public sealed record PanelShow(CharacterId? Who) : SimCommand, IPausedCommand;

/// <summary>The panel as the last frame drew it: its place and size on the screen and the texts of its rows, for <c>cok-panel-text</c>.</summary>
internal sealed record PanelDrawn(double X, double Y, double Width, double Height, ImmutableArray<string> Rows);

/// <summary>
/// What the rows of a tracked woman rest on and no event tells (design/interface.md 4): compared once a step with the one of the last build,
/// so that the rules of conception need no events for it. A value, so a steady step allocates nothing.
/// Choice: <see cref="Seen"/>, whether she has her offset, is not in the design's list. Row 5 says "not seen by Bloodlines yet" until her first
/// beat, which raises no event; without it the row would say so for up to a fiftieth of a day longer.
/// </summary>
public readonly record struct CycleMark(bool Session, int Rolled, PersonId? Father, bool Paused, Verdict Refusal, Waiting Waiting, bool NoRoom,
    int ChildCount, bool Pregnant, bool Seen)
{
    internal static CycleMark Of(Cycle cycle) => new(cycle.Session is not null, cycle.Session?.Rolled ?? 0, cycle.Session?.Father, cycle.Session?.PausedAt is not null,
        cycle.Refusal, cycle.Waiting, cycle.NoRoomSince is not null, cycle.ChildCount, cycle.Pregnancy is not null, cycle.Offset is not null);
}

/// <summary>
/// The game's own words that the mod shows beside its own, or answers for. The game's catalogue translates them (<c>ModContext.Tr</c> asks it for
/// what the mod's own does not have), so they stand in no catalogue of the mod and apart from its messages.
/// </summary>
internal static class GameWords
{
    internal const string Starving = "Starving", Hungry = "Hungry", Malnourished = "Malnourished", Unconscious = "Unconscious";
}

/// <summary>Where an infant is, as its line on the panel tells it (design/interface.md 3.3.2).</summary>
public enum InfantPlace
{
    /// <summary>Lying anywhere that has no word of its own: a cage of the player's too.</summary>
    Ground,

    /// <summary>One of the player's carries it.</summary>
    Arms,

    /// <summary>A stranger has it: carries it, has it in a cage that is not the player's, or keeps it as a slave.</summary>
    Taken,

    Bed,
}

/// <summary>
/// What an infant's line on the panel rests on and no event tells (design/interface.md 3.3.2, 4): the feed compares it once a step, as
/// <see cref="CycleMark"/>, and the line is made from it. A value, so a steady step allocates nothing. The days are not in it: they count down with the
/// feed's own fiftieth of a day.
/// Choice: <see cref="Late"/> is not in the design's list. The line loses its number when an infant that a stranger carries is past its last day,
/// which nothing else tells either.
/// </summary>
/// <param name="Infant">Its lasting id.</param>
/// <param name="Carrier">Whoever carries it, a stranger too.</param>
/// <param name="Hunger">The game's word for its hunger, one of <see cref="GameWords"/>; null from level 2 up.</param>
/// <param name="Late">Its days are over and a stranger carries it: it joins when it is set down (answer 203).</param>
public readonly record struct InfantMark(long Infant, InfantPlace Place, CharacterId Carrier, string? Hunger, bool Frets, bool Late)
{
    /// <summary>The bounds of the game's words. The mod has its own, because a wound or a knock-out can hide the game's word (V144, n3).</summary>
    internal const double StarvingBelow = 1, HungryBelow = 2;

    internal static InfantMark Of(CokWorld world, Child infant)
    {
        if (world.HungerEngine is not { } engine || world.Growth.Engine?.Find(infant.Lasting) is not { IsNone: false } id || engine.Body(id) is not { } body)
            return new InfantMark(infant.Lasting, InfantPlace.Ground, CharacterId.None, null, false, false);

        CharacterId carrier = body.CarriedBy;
        bool carried = !carrier.IsNone, ours = carried && engine.Body(carrier) is { Player: true };
        InfantPlace place = ours ? InfantPlace.Arms
            : carried || world.Eligibility.Standing(infant.Lasting).Captive ? InfantPlace.Taken
            : body.Place == HeldState.Bed ? InfantPlace.Bed
            : InfantPlace.Ground;
        return new InfantMark(infant.Lasting, place, carrier, WordOf(body.Level, body.Stomach), world.Hunger.Frets(infant), carried && !ours && DaysLeft(world, infant) <= 0);
    }

    /// <summary>The game's own word, picked as the game picks it, by the stomach (<c>HudPanels.WellWord</c>); null for a level that has none.</summary>
    internal static string? WordOf(double level, double stomach) =>
        level < StarvingBelow ? GameWords.Starving : level >= HungryBelow ? null : stomach <= 0 ? GameWords.Hungry : GameWords.Malnourished;

    /// <summary>The days until it joins; 0 or less from its last day on.</summary>
    internal static double DaysLeft(CokWorld world, Child infant)
    {
        // An infant always has its first day and its length.
        double now = world.Clock.Day;
        return (infant.InfantDay ?? now) + infant.InfantDaysInForce - now;
    }

    /// <summary>
    /// The living infant this character of the player's carries; null for none.
    /// Choice: an infant that is not the player's any more has no line on its carrier's panel; on that of a parent it is <c>(away)</c>, as any child who
    /// has left, and two lines would tell two stories. The design speaks of the player's own infants.
    /// </summary>
    internal static Child? CarriedBy(CokWorld world, CharacterCold? who) =>
        who is { IsPlayer: true, Carrying: { IsNone: false } held } && world.HungerEngine?.Body(held) is { Dead: false, Player: true }
        && world.Eligibility.Find(held) is { LastingId: { IsNone: false } lasting } && world.Children.TryGetValue(Ids.Of(lasting), out Child? infant) && infant.Phase == Phase.Infant
            ? infant
            : null;
}

/// <summary>
/// The world's side of the Bloodline panel (design/interface.md 2.2, 4): whom it shows, and its texts, which are a view of the state and never
/// old. A <see cref="PanelShow"/> builds them at once, in a pause too; step 7 builds them again when something they tell of may have changed.
/// Nothing here is saved, steers a rule or goes into the state hash, and with the panel closed a step costs one comparison.
/// </summary>
public sealed class PanelFeed
{
    /// <summary>A fiftieth of a day is finer than the tenth of a day the rows show.</summary>
    private const double SlicesPerDay = 50;

    private readonly CokWorld _world;

    // Made once: a step that builds nothing allocates nothing.
    private readonly Action _build;

    // Of the last build: the infants of the list, and the lasting id of the one the character shown carries, 0 for none.
    private readonly List<InfantMark> _infants = [];
    private long _carried;

    internal PanelFeed(CokWorld world)
    {
        (_world, _build) = (world, Build);

        // For anybody, not only for the one shown: a parent or a child of theirs may be concerned.
        CokEvents events = world.Events;
        events.Tagged += _ => Mark();
        events.Matured += _ => Mark();
        events.Conceived += (_, _, _) => Mark();
        events.PregnancyEnded += (_, _, _, _) => Mark();
        events.Born += (_, _, _, _) => Mark();
        events.Joined += _ => Mark();
        events.Held += _ => Mark();
        events.Released += _ => Mark();
        events.Linked += _ => Mark();
        events.Renamed += _ => Mark();
        events.SquadChanged += Mark;
        events.Died += _ => Mark();
    }

    /// <summary>Whom the panel shows; null while it is closed.</summary>
    public CharacterId? Who { get; private set; }

    /// <summary>The texts as they were built last; null while the panel is closed. Replaced only by one with another text. It stays when the
    /// character is not in the world any more, and can then be of the one shown before: whoever draws it compares <see cref="PanelView.Who"/>.</summary>
    public PanelView? View { get; private set; }

    /// <summary>Something happened that a row may tell of; cleared by a build.</summary>
    public bool Dirty { get; private set; }

    /// <summary>The fiftieth of a day of the last build.</summary>
    public long LastSlice { get; private set; }

    /// <summary>The mark of the last build; null for everybody but a tracked woman.</summary>
    public CycleMark? Last { get; private set; }

    /// <summary>The marks of the infants whose lines the last build made.</summary>
    internal IReadOnlyList<InfantMark> Infants => _infants;

    /// <summary>The rows are to be built again in the next step 7: for the events, a new settings snapshot, a change of the suspension.</summary>
    internal void Mark() => Dirty = true;

    /// <summary>A <see cref="PanelShow"/>, in step 1, also in a pause.</summary>
    internal void Show(CharacterId? who)
    {
        Who = who;
        if (who is null) View = null;
        else _world.Guard("the panel", _build);
    }

    /// <summary>Step 7.</summary>
    internal void Step()
    {
        if (Who is not { } who) return;
        if (Dirty || Slice != LastSlice || MarkOf(who) != Last || InfantsChanged(who)) _world.Guard("the panel", _build);
    }

    private long Slice => (long)Math.Floor(_world.Clock.Day * SlicesPerDay);

    private void Build()
    {
        if (Who is not { } who) return;

        // Noted before the rows are made: an error in them is met again with the next change and not at every tick.
        (Dirty, LastSlice, Last) = (false, Slice, MarkOf(who));
        Note(who);
        if (PanelRows.Build(_world, who) is { } view && !Same(view, View)) View = view;
    }

    private CycleMark? MarkOf(CharacterId who) =>
        _world.Eligibility.Find(who) is { LastingId: { IsNone: false } lasting } && _world.Women.TryGetValue(Ids.Of(lasting), out Cycle? cycle) ? CycleMark.Of(cycle) : null;

    private void Note(CharacterId who)
    {
        _infants.Clear();
        _carried = Carried(who);

        // The rows of a suspended world tell of nobody.
        if (_world.Suspended is not null || _world.Eligibility.Find(who) is not { } cold) return;
        foreach (Child infant in PanelRows.Infants(_world, cold)) _infants.Add(InfantMark.Of(_world, infant));
    }

    /// <summary>One that has died or joined, and one that was born, have their events.</summary>
    private bool InfantsChanged(CharacterId who)
    {
        if (Carried(who) != _carried) return true;

        for (int i = 0; i < _infants.Count; i++)
        {
            InfantMark then = _infants[i];
            if (!_world.Children.TryGetValue(then.Infant, out Child? infant) || InfantMark.Of(_world, infant) != then) return true;
        }

        return false;
    }

    private long Carried(CharacterId who) => InfantMark.CarriedBy(_world, _world.Eligibility.Find(who))?.Lasting ?? 0;

    /// <summary>Text by text: the record compares its arrays as references.</summary>
    private static bool Same(PanelView view, PanelView? other) =>
        other is not null && view.Who == other.Who && view.Rows.SequenceEqual(other.Rows) && view.ChildRows.SequenceEqual(other.ChildRows);
}
