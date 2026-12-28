using Meitou.Simulation;
using HairColour = (float Colour, float Saturation, float Brightness);

namespace MeitouChildrenOfKenshi;

/// <summary>
/// Unit 4b of growth (design/growth.md 3.10): a child's hair. One that was shaved as a slave gets it back by itself once it is free
/// (answer 163), and a hair colour the player picks for a child is never passed on (answers 128 and 249).
/// </summary>
public sealed partial class Growth
{
    // In memory only (2.1): the children whose hair was asked for, until they are slaves again, and the colours chosen for characters
    // that have no Child yet, which wait as long as the character stands in the queue of Consider.
    private readonly HashSet<long> _hairAsked = [];
    private readonly Dictionary<CharacterId, (HairColour Before, HairColour Chosen)> _hairWaiting = [];
    private bool _firstShavenTold, _firstColourTold;

    private void ForgetHair()
    {
        _hairAsked.Clear();
        _hairWaiting.Clear();
    }

    private void AddHairTo(ref StateHasher hasher)
    {
        // Neither has a fixed order: each is summed, so that the order does not count.
        ulong asked = 0;
        foreach (long lasting in _hairAsked) asked = unchecked(asked + Rng.Mix((ulong)lasting));
        hasher.Add(asked);

        ulong waiting = 0;
        foreach ((CharacterId id, (HairColour before, HairColour chosen)) in _hairWaiting)
        {
            ulong one = Rng.Mix(((ulong)(uint)id.Slot << 32) | (uint)id.Generation);
            foreach (float number in (ReadOnlySpan<float>)[before.Colour, before.Saturation, before.Brightness, chosen.Colour, chosen.Saturation, chosen.Brightness])
                one = Rng.Mix(one ^ BitConverter.SingleToUInt32Bits(number));
            waiting = unchecked(waiting + one);
        }

        hasher.Add(waiting);
    }

    // ---- the shaven child --------------------------------------------------------------------------------------------------------

    /// <summary>
    /// The part of the slow sweep that gives a freed child its hair back. The engine does so only when an ex-slave's days end or an
    /// editor opens; a child freed in a conversation, bought free or bailed out gets neither. For every child of the player's,
    /// growing or not (V198).
    /// </summary>
    private void GrowHairBack(IGrowthWorld engine)
    {
        // A child that came of age or left growth is asked anew if it ever is a child again.
        _hairAsked.RemoveWhere(lasting => !world.Children.ContainsKey(lasting));

        // In ascending order of lasting id, because a dictionary has no fixed order (2.1).
        foreach (long lasting in world.Children.Keys.Order().ToList())
        {
            // Choice: a dead child is passed over, as everywhere in growth; design/growth.md 3.10 says "loaded player's child".
            CharacterId id = engine.Find(lasting);
            if (id.IsNone || engine.Body(id) is not { Dead: false, Player: true } body || engine.Slave(id) is not { } slave) continue;

            // Slave, escaped or former slave: it waits for the free state. Whoever shaves it now, it will be asked for again.
            if (slave.State != 0)
            {
                _hairAsked.Remove(lasting);
                continue;
            }

            // Shaven by its own record: no slaver did it (BK14).
            if (!engine.Shaven(id) || engine.ShavenByRecord(body.TemplateId)) continue;

            // The command drops an editor request that waits for the player: it may be this child's own, raised at its recruiting.
            if (JustJoined(id)) continue;

            // Grown: only while it is still a child, and not between the two ticks of its race change. "Ordered and not finished"
            // (V198): the note of a try that failed stands on for its day, and such a child is asked for.
            // An infant is met again by a later sweep, when it has joined.
            Child child = world.Children[lasting];
            if (child.Phase == Phase.Infant) continue;
            if (child.Phase == Phase.Grown && (body.RaceId != child.RaceKey || SwapUnderWay(lasting))) continue;

            if (!_hairAsked.Add(lasting)) continue;

            engine.OrderHair(id);
            if (_firstShavenTold) continue;

            _firstShavenTold = true;
            world.Log($"first shaven child: {body.Name}");
        }
    }

    // ---- a chosen hair colour ----------------------------------------------------------------------------------------------------

    /// <summary>
    /// The player confirmed another hair colour for a child in the limited editor (design/interface.md 3.12); <paramref name="before"/> is
    /// the one on the look when the editor opened. Called where the editor puts a look back, in a pause too, and only when the colour was
    /// changed. The colour of before is kept for what the child passes on; what is drawn is the look record's and no business of growth's.
    /// </summary>
    public void HairChosen(CharacterId id, HairColour before, HairColour chosen)
    {
        if (Engine is not { } engine || engine.Body(id) is not { } body) return;

        if (body.Lasting is long lasting && world.Children.TryGetValue(lasting, out Child? child))
        {
            GiveHair(child, before, chosen);
        }
        else
        {
            // A recruit whose join line opened the editor: its Child is made ten ticks after the join (R2c), and it has its place in
            // the queue already. Choice: one that has none gets it; without it nothing would put the colours on or forget them.
            Queue(id);
            if (!_queued.Contains(id)) return;

            _hairWaiting[id] = (_hairWaiting.TryGetValue(id, out var earlier) ? earlier.Before : before, chosen);
        }

        // Choice: a line at the first use, as every feature writes one (AGENTS.md); section 8 of design/growth.md has none for this.
        if (_firstColourTold) return;

        _firstColourTold = true;
        world.Log($"first hair colour chosen: {body.Name}");
    }

    /// <summary>The first choice keeps the colour the child had: the inherited one, else the one of before the editor. A later choice
    /// finds it kept.</summary>
    private void GiveHair(Child child, HairColour before, HairColour chosen)
    {
        child.BornHair ??= child.Hair ?? before;
        child.Hair = chosen;
        world.Touch();
    }

    /// <summary>A <see cref="Child"/> was just made: the colours that waited for it are put on it.</summary>
    private void TakeChosenHair(CharacterId id, Child child)
    {
        if (_hairWaiting.Remove(id, out var waiting)) GiveHair(child, waiting.Before, waiting.Chosen);
    }
}
