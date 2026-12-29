using System.Globalization;
using Meitou.Data.Fcs;
using Meitou.Simulation;

namespace MeitouChildrenOfKenshi;

/// <summary>
/// The looks of who grows old (design/aging.md 11): when one is made anew, and how each bears itself. What is drawn is <see cref="OldLook"/>'s and <see cref="Stoop"/>'s. All of it
/// stands in the side entry, so the record keeps the person's own sliders, and with aging off the next look is as it always was.
/// </summary>
internal sealed partial class LookQueue
{
    /// <summary>How often everybody is looked at: the back moves between two of these by less than can be seen.</summary>
    private const int OldBeat = 25, OldPhase = 11;

    // In memory only: who is drawn old now, or should be.
    private readonly HashSet<long> _oldDrawn = [];
    private bool _firstOldTold, _oldNow;

    /// <summary>The next step looks at everybody: for a command that has moved an age.</summary>
    internal void OldAgain() => _oldNow = true;

    /// <summary>How old somebody is to be drawn; null for who does not age, or still looks as at 25.</summary>
    private OldSide? OldOf(in LookBody body)
    {
        if (body.Lasting is not long lasting || _world.Children.ContainsKey(lasting) || _world.Aging.LookOf(lasting) is not { } state) return null;

        // Choice: a body keeps the look it died with.
        if (body.Dead && body.Side?.Old is { } stays) return stays;

        OldSide side = OldLook.SideOf(state, _world.Enemies.FaceOf(body.RaceId), GreyShift(lasting), body.Side?.Old);
        return side.Body <= OldLookData.Ages[0] ? null : side;
    }

    /// <summary>Choice: up to eight years sooner or later than the mean, drawn once a person, so that a squad does not turn grey in one week.</summary>
    private double GreyShift(long lasting) => (_world.Dice.Fixed(lasting, DrawKind.StartAge, 1) - 0.5) * 16;

    /// <summary>A face skin with the wear of its age. A head of the game's own has no other face skin.</summary>
    private SkinSide? Worn(SkinSide? skin, in LookBody body)
    {
        if (OldOf(body) is not { Face: not OldFace.None } old || OldLook.WearOf(old) is var wear && wear == 0) return skin;

        CreaseFace face = old.Face == OldFace.Shek ? (body.Female ? CreaseFace.ShekGirl : CreaseFace.ShekBoy) : body.Female ? CreaseFace.Girl : CreaseFace.Boy;
        return (skin ?? default) with { Wear = wear, Worn = face };
    }

    /// <summary>The load path: the entry goes on at once, so the first drawn frame has the body, and a build follows for the face, the hair and the bulges.</summary>
    private void ReadyOld(ILookWorld engine)
    {
        _oldDrawn.Clear();
        _oldNow = true;
        foreach (long lasting in _world.Tables.Aged.Keys.Order().ToList())
        {
            _world.Guard("an old one's look", () =>
            {
                if (_world.Growth.Engine?.Find(lasting) is not { IsNone: false } id || engine.Look(id) is not { Record: { } record } body || OldOf(body) is not { } old) return;

                LookSide side = (body.Side ?? LookSide.Empty) with { Skin = GrownSkin(body), Old = old };
                LookSides.Put(record, side);
                if (body.OwnRecord is { } own && !ReferenceEquals(own, record)) LookSides.Put(own, side);
                _oldDrawn.Add(lasting);
                Request(lasting, LookReason.Load, force: true);
            });
        }
    }

    /// <summary>The part of step 5 for them.</summary>
    private void OldPeople(ILookWorld engine, bool hour, HashSet<FcsRecord>? woken, long tick)
    {
        Stoop stoop = _world.Host.Stoop;
        if (_oldDrawn.Count == 0 && !_world.Aging.On)
        {
            if (stoop.Bearings.Count > 0) stoop.Set([]);
            return;
        }

        if (woken is not null)
            foreach (long lasting in _oldDrawn)
                if (_world.Growth.Engine?.Find(lasting) is { IsNone: false } id && engine.Look(id) is { } body) Wake(body, woken);

        if (!_oldNow && !hour && tick % OldBeat != OldPhase) return;

        _oldNow = false;
        var bearings = new Dictionary<CharacterId, Bearing>();
        _order.Clear();
        _order.AddRange(_world.Tables.Aged.Keys);
        _order.Sort();
        foreach (long lasting in _order)
        {
            try
            {
                if (_world.Growth.Engine?.Find(lasting) is not { IsNone: false } id || engine.Look(id) is not { } body) continue;

                OldSide? due = OldOf(body), drawn = body.Side?.Old;
                if (due is not null && !body.Dead && _world.Aging.LookOf(lasting) is { } state && OldLook.BearingOf(body.Female, state) is { IsPlain: false } bearing) bearings[id] = bearing;
                if (due is null && drawn is null)
                {
                    _oldDrawn.Remove(lasting);
                    continue;
                }

                _oldDrawn.Add(lasting);
                if (due == drawn || _world.Growth.JustJoined(id) || _world.Children.ContainsKey(lasting) || _entries.ContainsKey(lasting)) continue;

                // The queue draws the dead only for the load path. One that could not be built is asked for again when the hour turns, as every look.
                LookReason reason = body.Dead ? LookReason.Load : due is null ? LookReason.Changed : LookReason.Aged;
                if (hour || !_failLogged.Contains((lasting, reason))) Request(lasting, reason);
            }
            catch (Exception e)
            {
                _world.Failed("an old one's look", e);
            }
        }

        stoop.Set(bearings);
    }

    private void TellOld(in LookBody body, OldSide old)
    {
        if (_firstOldTold) return;

        _firstOldTold = true;
        _world.Log(string.Create(CultureInfo.InvariantCulture, $"first old look: '{body.Name}' body {old.Body} last {old.Last}/{OldSide.Steps} grey {old.Grey}/{OldSide.Steps} wear {OldLook.WearOf(old)}/{Wear.Steps}"));
    }
}
