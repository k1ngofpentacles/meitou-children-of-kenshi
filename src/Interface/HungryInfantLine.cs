using System.Collections.Immutable;
using Meitou.Simulation;

namespace MeitouChildrenOfKenshi;

/// <summary>
/// The line over the head of whoever of the player's holds an infant that gets hungry (design/interface.md 3.11; answer 202; V105, V121, V122):
/// one of <c>[hungry infant lines]</c> in the text file, once each time the infant's hunger level falls below 2, and again only after it was fed above
/// that. It is speech and no notice: no setting governs it, and it goes on while "Family features" is off and somebody still carries an infant.
/// </summary>
public sealed class HungryInfantLine
{
    private readonly CokWorld _world;

    // In memory only, by lasting id: the infants that are hungry and of whom it has been told, or was known already when the world began. An infant
    // that nobody of the player's holds gets no mark, so that the line comes when somebody takes it up.
    private readonly SortedSet<long> _marked = [];

    // Of one step, kept so that a steady one makes no list.
    private readonly List<long> _due = [];
    private bool _told;

    internal HungryInfantLine(CokWorld world)
    {
        _world = world;
        world.Events.Joined += child => _marked.Remove(child.Lasting);
        world.Events.Died += lasting => _marked.Remove(lasting);
    }

    /// <summary>
    /// The world became ready, or was started afresh: one that is hungry by now is no news.
    /// Choice: neither is one that is not in the world yet. Whether it was hungry at the save cannot be asked until it is there; should it turn up fed,
    /// the first step takes the mark off again.
    /// </summary>
    internal void Ready()
    {
        _marked.Clear();
        _told = false;
        foreach (Child child in _world.Children.Values)
        {
            if (child.Phase == Phase.Infant && !(BodyOf(child) is { Level: >= InfantMark.HungryBelow })) _marked.Add(child.Lasting);
        }
    }

    /// <summary>In every step, after the infants were fed.</summary>
    internal void Step()
    {
        if (_world.HungerEngine is not { } engine) return;

        _due.Clear();
        foreach (Child child in _world.Children.Values)
        {
            if (child.Phase != Phase.Infant || BodyOf(child) is not { Dead: false } body) continue;

            if (body.Level >= InfantMark.HungryBelow) _marked.Remove(child.Lasting);
            else if (!_marked.Contains(child.Lasting) && Holder(engine, body)) _due.Add(child.Lasting);
        }

        if (_due.Count == 0) return;

        // In ascending order of lasting id, because a dictionary has no fixed order.
        _due.Sort();
        foreach (long lasting in _due)
        {
            // Marked first, with an empty list too: an error in the line, or lines written later, bring no old news.
            _marked.Add(lasting);
            try
            {
                Say(lasting, BodyOf(_world.Children[lasting])!.Value.CarriedBy);
            }
            catch (Exception e)
            {
                // One infant's error skips that infant and nobody else.
                _world.Failed("the line of a hungry infant", e);
            }
        }
    }

    /// <summary>Only one of the player's says it (V105).</summary>
    private static bool Holder(IHungerWorld engine, in HungerBody infant) => !infant.CarriedBy.IsNone && engine.Body(infant.CarriedBy) is { Player: true, Dead: false };

    private void Say(long infant, CharacterId holder)
    {
        ImmutableArray<string> lines = _world.Settings.HungryLines;
        if (lines.Length == 0) return;

        if (!_told) _world.Log($"first hungry infant line: {_world.Eligibility.Find(holder)?.Name} for {_world.NameOf(infant)}");
        _told = true;
        _world.Conception.SayHungry(holder, infant, lines);
    }

    private HungerBody? BodyOf(Child infant) =>
        _world.HungerEngine is { } engine && _world.Growth.Engine?.Find(infant.Lasting) is { IsNone: false } id ? engine.Body(id) : null;

    /// <summary>Who is marked steers whether a line is drawn, and is not in the save.</summary>
    internal void AddTo(ref StateHasher hasher)
    {
        hasher.Add(_marked.Count);
        foreach (long lasting in _marked) hasher.Add(lasting);
    }
}
