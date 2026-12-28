using Meitou.Data.Fcs;
using Meitou.Simulation;

namespace MeitouChildrenOfKenshi;

/// <summary>
/// The kept look (answer 128; design/state.md 2.1, 4.5): what an adult of the player's passes on in looks is taken once, when the
/// character is first seen as an adult, and never changed after that. This is the taking, step 3 of the serial step; the removal
/// for a dead character whose body is gone stands with the deaths in <see cref="CokWorld"/>.
/// </summary>
internal sealed class KeptLooks(CokWorld world)
{
    // In memory only: the characters of a player's faction whose look is still to be taken, in the order they were told. A child
    // stays here until it has grown up.
    private readonly List<CharacterId> _waiting = [];
    private readonly HashSet<CharacterId> _known = [];
    private readonly List<CharacterId> _scratch = [];
    private bool _firstTold;

    /// <summary>How many characters wait for their look to be taken.</summary>
    internal int WaitingCount => _waiting.Count;

    /// <summary>The world became ready, or was started afresh: every character of the player's is asked in the first step.</summary>
    internal void Ready()
    {
        _firstTold = false;
        QueueAll();
    }

    /// <summary>A character that was loaded or joined; from an observer, so it is only noted.</summary>
    internal void Queue(CharacterId id)
    {
        if (!world.ReadyTold || world.Suspended is not null || id.IsNone) return;

        if (_known.Add(id)) _waiting.Add(id);
    }

    private void QueueAll()
    {
        if (world.Growth.Engine is not { } engine) return;

        _scratch.Clear();
        engine.PlayerCharacters(_scratch);
        foreach (CharacterId id in _scratch) Queue(id);
    }

    /// <summary>Step 3's part: takes every look that nothing holds back any more.</summary>
    internal void Step()
    {
        if (world.Growth.Engine is not { } engine || world.LookEngine is not { } looks) return;

        int kept = 0;
        for (int i = 0; i < _waiting.Count; i++)
        {
            CharacterId id = _waiting[i];
            bool stays = false;
            try
            {
                stays = Consider(engine, looks, id);
            }
            catch (Exception e)
            {
                // One character's error skips that character; the sweep meets it again.
                world.Failed("a kept look", e);
            }

            if (stays) _waiting[kept++] = id;
            else _known.Remove(id);
        }

        _waiting.RemoveRange(kept, _waiting.Count - kept);

        // Choice: growth's slow sweep is made here too, for a character no observer told of and one whose taking threw. It comes
        // after the looks are taken, so whoever it meets is asked in the next step: a character that joined in this very tick is
        // the player's already, but its join is told only after this step, and its ten ticks have to hold.
        if (engine.Tick % Growth.SweepTicks == 0) QueueAll();
    }

    /// <returns>Whether the character stays queued: its look is to be taken, and not yet.</returns>
    private bool Consider(IGrowthWorld engine, ILookWorld looks, CharacterId id)
    {
        // Dead, gone, not the player's or an animal: whoever becomes one again is told again.
        if (engine.Body(id) is not { Dead: false, Player: true, Humanoid: true } body) return false;
        if (body.Lasting is long known && world.Kept.ContainsKey(known)) return false;
        if (Waits(body)) return true;
        if (looks.Look(id)?.Record is not { } record) return false;

        Take(engine.Lasting(id), record);
        if (!_firstTold)
        {
            _firstTold = true;
            world.Log($"first kept look: {body.Name}");
        }

        return false;
    }

    /// <summary>Whether something holds the taking back (4.5): the three cases of D29, and the fourth and fifth beside them.</summary>
    internal bool Waits(in GrowthBody body)
    {
        // What is confirmed in the editor at recruiting counts, and so does the editor of a new game.
        if (world.Growth.JustJoined(body.Id) || body.InCreation) return true;

        Child? child = null;
        Genes? genes = null;
        if (body.Lasting is long lasting)
        {
            world.Children.TryGetValue(lasting, out child);
            world.Genes.TryGetValue(lasting, out genes);
        }

        // Growth tags in step 4, after this step: a child not tagged yet would have its child look taken for life.
        if (child is null) return genes is null && world.Races.ByChildRace(body.RaceId) is not null;

        // Held or growing, or an infant (decision V78 l).
        if (child.Phase != Phase.Grown) return true;

        // Grown one tick or more before its race changes, or kept a child by a mark.
        if (child.GrownBy != GrownBy.None || world.Growth.SwapUnderWay(child.Lasting)) return true;

        return body.RaceId == child.RaceKey && !child.Has(ChildFlags.SwapFailed)
            && world.Races.ByChildRace(child.RaceKey) is { Growth.SwapOnMaturity: true }
            && world.Growth.OverrideOf(child.TemplateId) is not { Full: true };
    }

    /// <summary>Takes the look of this record, in place of an earlier one: only <c>cok-kept-take</c> has a second one taken.</summary>
    internal KeptLook Take(long lasting, FcsRecord record)
    {
        KeptLook look = LookOf(lasting, record);
        world.Kept[lasting] = look;
        world.Touch();
        return look;
    }

    /// <summary>
    /// What a kept look taken of this record now would hold, without keeping it: <see cref="ParentValues.Read"/> reads a parent that
    /// has none by the same rules (design/conception.md 2.3).
    /// </summary>
    /// <param name="lasting">Null: a character without a lasting id. It is in no table, and a founder's roll is keyed by the id, so
    /// none is made and the skin state stays unknown.</param>
    internal KeptLook LookOf(long? lasting, FcsRecord record)
    {
        var look = new KeptLook(lasting ?? 0) { TakenDay = world.Clock.Day };
        foreach ((string name, float value) in record.Floats)
        {
            if (!LegacyKeys.IsLegacy(name)) look.Floats[name] = value;
        }

        if (record.Vector3S.TryGetValue("Skin Tone", out var skin)) look.Skin = skin;
        if (record.Strings.TryGetValue("head", out string? head)) look.Head = head;
        if (lasting is not long id) return look;

        if (world.Women.TryGetValue(id, out Cycle? cycle)) OwnShape(look.Floats, cycle);

        // A skin state in the genes counts instead of a founder's.
        if (!world.Genes.TryGetValue(id, out Genes? genes) || genes.Freckles is null)
            FaceCurves.RollFounder(world.Dice, id, look.Floats, look.Skin, look);

        return look;
    }

    /// <summary>
    /// The shape of a pregnancy is never inherited (design/conception.md 2.3): a woman's own three numbers in place of the drawn
    /// ones, while she is pregnant and until the shape has come off her record. One without an own value stays as it is.
    /// </summary>
    private static void OwnShape(Dictionary<string, float> floats, Cycle cycle)
    {
        if (cycle.Pregnancy is { } pregnancy)
        {
            if (pregnancy.OwnStomach is float stomach) floats["Stomach"] = stomach;
            if (pregnancy.OwnWaist is float waist) floats["Waist"] = waist;
            if (pregnancy.OwnPosture is float posture) floats["Posture"] = posture;
            return;
        }

        foreach ((string name, float value) in cycle.OwnShape) floats[name] = value;
    }

    /// <summary>Who waits steers when a look is taken and is not in the save.</summary>
    internal void AddTo(ref StateHasher hasher)
    {
        hasher.Add(_waiting.Count);
        foreach (CharacterId id in _waiting)
        {
            hasher.Add(id.Slot);
            hasher.Add(id.Generation);
        }
    }
}
