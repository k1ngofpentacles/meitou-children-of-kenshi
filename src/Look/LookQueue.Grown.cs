using Meitou.Data.Fcs;
using Meitou.Simulation;

namespace MeitouChildrenOfKenshi;

/// <summary>Whom an entry of the queue is for: the lasting id, or the engine's id of a person of the world who has none (design/look.md
/// 3.1, point 4). Such a person is not given one for a drawing.</summary>
internal readonly record struct LookKey(long? Lasting, CharacterId Id)
{
    public static implicit operator LookKey(long lasting) => new(lasting, CharacterId.None);

    internal static LookKey Of(in LookBody body) => body.Lasting is long lasting ? lasting : new LookKey(null, body.Id);
}

/// <summary>
/// The looks of grown characters, who have no <see cref="Child"/> (design/faceskin.md 3.6, 3.7; design/look.md 3.1 point 2b and 4):
/// those who came of age with this mod keep their face skin for life, and an adult who grew up under the originals gets the grown
/// eye. Nothing else is drawn on them: no slider, no factor, no layer (a pregnancy is LookQueue.Pregnant.cs's). The side entry hangs on the look's record, so whoever has a
/// new record gets it again here.
/// </summary>
internal sealed partial class LookQueue
{
    // All in memory only: nothing of this is saved (V113), and it steers a drawing and no rule.
    // Whose head is still to be looked at: told by the engine, or a child the engine has given another race already.
    private readonly List<CharacterId> _heads = [];
    // The adults found by their head, and those who got the same entry at the hand-over.
    private readonly List<CharacterId> _authored = [];
    private readonly List<CharacterId> _people = [];
    private bool _firstStep, _firstHeadTold;

    /// <summary>How many adults have been found by their head, for a test.</summary>
    internal int AuthoredCount => _authored.Count;

    /// <summary>A character that was loaded; from an observer, so it is only noted.</summary>
    internal void NoteLoaded(CharacterId id)
    {
        if (_world.ReadyTold && _world.Suspended is null && !id.IsNone) _heads.Add(id);
    }

    private static void Note(List<CharacterId> list, CharacterId id)
    {
        if (!list.Contains(id)) list.Add(id);
    }

    private bool HasSkinState(long? lasting) => lasting is long id && _world.Genes.TryGetValue(id, out Genes? genes) && genes.Freckles is not null;

    /// <summary>The face skin of a character without a <see cref="Child"/> on this day, or null: from its genes, else from its head, and worn by its age.</summary>
    private SkinSide? GrownSkin(in LookBody body) => Worn(OwnSkin(body), body);

    /// <summary>The same without what age does to it.</summary>
    private SkinSide? OwnSkin(in LookBody body)
    {
        if (body.Lasting is long lasting && _world.Genes.TryGetValue(lasting, out Genes? genes) && genes.Freckles is not null)
            return FaceSkin.SideFor(genes, _world.Clock.Day);

        // A child of the world is no adult, whatever head somebody gave it.
        return _world.Races.ByChildRace(body.RaceId) is null ? FaceSkin.SideFor(body.Head, body.Female) : null;
    }

    /// <summary>In <c>Ready</c>, after the import: the residents' heads (design/state.md 4.2, step 7b).</summary>
    private void ReadyGrown(ILookWorld engine)
    {
        _heads.Clear();
        _authored.Clear();
        _people.Clear();
        _strangers.Clear();
        _strangersDue.Clear();
        _firstStep = true;
        engine.Loaded(_people);
        foreach (CharacterId id in _people) TestHead(id, LookReason.Load, engine);
        _people.Clear();
    }

    /// <summary>
    /// The part of step 5 for grown characters: the skin test, the heads of those loaded since the last step, and a look for whoever
    /// lacked a file that is finished now.
    /// </summary>
    private void Grown(ILookWorld engine, HashSet<FcsRecord>? woken)
    {
        LookReason reason = _firstStep ? LookReason.Load : LookReason.Changed;
        _firstStep = false;

        _order.Clear();
        foreach ((long lasting, Genes genes) in _world.Genes)
        {
            if (genes.Freckles is not null && !_world.Children.ContainsKey(lasting)) _order.Add(lasting);
        }

        _order.Sort();
        foreach (long lasting in _order)
        {
            _world.Guard("a grown character's face", () =>
            {
                if (_world.Growth.Engine?.Find(lasting) is not { IsNone: false } id || engine.Look(id) is not { } body) return;

                // The skin test. It does not wait for the ten ticks after a join: it writes no slider and no record.
                if (body.Side?.Skin is null) Give(body, GrownSkin(body), reason);
                else Wake(body, woken);
            });
        }

        if (_heads.Count > 0)
        {
            _people.Clear();
            _people.AddRange(_heads);
            _heads.Clear();
            foreach (CharacterId id in _people) TestHead(id, LookReason.Changed, engine);
        }

        if (woken is null) return;

        // Open (RD-4 of the queue for the next sitting): whether an adult found by the head gets the entry back at once when the
        // editor or a surgeon has made its record anew (design/faceskin.md 3.7), or at the next load (design/look.md 4). Until that is
        // decided it is the next load. The other answer is one line here, outside the test of woken:
        // if (body.Side?.Skin is null) Give(body, GrownSkin(body), LookReason.Changed).
        for (int i = _authored.Count - 1; i >= 0; i--)
        {
            if (engine.Look(_authored[i]) is { } body) Wake(body, woken);
            else _authored.RemoveAt(i);
        }
    }

    /// <summary>One character's head, looked at once (V113).</summary>
    private void TestHead(CharacterId id, LookReason reason, ILookWorld engine) => _world.Guard("a grown character's head", () =>
    {
        if (engine.Look(id) is not { } body) return;
        if (body.Lasting is long lasting && _world.Children.TryGetValue(lasting, out Child? child))
        {
            // Choice: a tracked child whose race is not its child race any more is asked again in the next step. It came grown out of an old
            // save, or somebody changed its race: growth lets it go at its next look at it, and nobody would tell of its head then.
            if (child.RaceKey != body.RaceId) Note(_heads, id);
            return;
        }

        if (NoteStranger(id, body)) return;
        if (HasSkinState(body.Lasting) || OwnSkin(body) is null || GrownSkin(body) is not { } skin) return;

        Note(_authored, id);
        if (body.Side?.Skin is null) Give(body, skin, reason);
        if (_firstHeadTold) return;

        // Choice: the text of the line; the design has none for these adults.
        _firstHeadTold = true;
        _world.Log($"first grown eye by the head: '{body.Name}'");
    });

    /// <summary>Puts the face skin on the live record, beside what the entry already holds, and asks for a look when it names a file: the
    /// engine has built this one with the authored sheet.</summary>
    private void Give(in LookBody body, SkinSide? skin, LookReason reason)
    {
        if (skin is null || body.Record is not { } record) return;

        LookSides.Put(record, (body.Side ?? LookSide.Empty) with { Skin = skin });
        if (body.OwnRecord is { } own && !ReferenceEquals(own, record)) LookSides.Put(own, (LookSides.Of(own) ?? LookSide.Empty) with { Skin = skin });
        if (FaceSkin.NamesFile(_world.Host.InstallRoot, body.Head, skin)) Request(LookKey.Of(body), reason, force: true);
    }

    private void Wake(in LookBody body, HashSet<FcsRecord>? woken)
    {
        if (woken is not null && (IsIn(woken, body.Record) || IsIn(woken, body.OwnRecord))) Request(LookKey.Of(body), LookReason.Maps);
    }

    /// <summary>
    /// Growth's daily question for a grown man (<c>Ripening</c>): whether his last beard is on him, or never will be. While it is not, a
    /// look is asked for whenever his stage has moved on.
    /// </summary>
    internal bool Ripened(Genes genes)
    {
        // Not loaded: he is asked again another day, and drawn at his age when he is back.
        if (Engine is not { } engine || _world.Growth.Engine?.Find(genes.Lasting) is not { IsNone: false } id || engine.Look(id) is not { } body
            || FaceSkin.SideFor(genes, _world.Clock.Day) is not { } due)
            return false;

        // Choice: a dead man is let go by his body too. Growth asks the family tree, which knows nobody of the world (design/npc.md 4.6), and the queue drops
        // a look for the dead: a stranger's body would be asked for a new beard each day for as long as it lies there. design/faceskin.md 3.7 names no dead.
        if (body.Dead) return true;

        if (_world.Children.TryGetValue(genes.Lasting, out Child? child))
        {
            // Before its race changes it is a child still; one that a mark keeps a child has the face it had (3.7).
            if (_world.Growth.SwapUnderWay(genes.Lasting) || !ReferenceEquals(FaceSkin.GrownOf(_world, child), genes)) return false;
        }

        // A race without the child sheets has nothing that could change.
        if (FaceSkin.LineOf(body.Head) is null) return true;

        // Without an entry the skin test gives him one, with the stage of today.
        if (body.Side?.Skin is not { } now) return false;
        // What age has done to it since is no matter of the beard.
        if (now with { Wear = 0, Worn = default } == due) return due.Beard == FaceCurves.BeardStages.Count - 1;

        Request(genes.Lasting, LookReason.Aged);
        return false;
    }

    /// <summary>An entry of the queue for a character without a <see cref="Child"/> (3.1, point 4): no slider, and a side with the face
    /// skin and how old it is. There is no drawn look to compare with, so it is held against the entry on the live record.</summary>
    private bool ServeGrown(LookKey who, Entry entry, LookBody body, ILookWorld engine)
    {
        LookSide side = LookSide.Empty with { Skin = GrownSkin(body), Old = OldOf(body) };
        // One who is no longer drawn old gets a look without anything of it.
        if (side.IsEmpty && body.Side?.Old is null) return false;
        if (!entry.Force && side.SameAs(body.Side))
        {
            Equal++;
            return false;
        }

        Perf perf = _world.Perf;
        long started = perf.On ? perf.Stamp() : 0, allocated = perf.On ? perf.Allocated() : 0;
        if (engine.Write(body.Id, static _ => { }, side, out string? refused) is null)
        {
            Failures++;
            if (_failLogged.Add((who, entry.Reason))) _world.Log($"look failed: '{body.Name}' {refused}");
            return false;
        }

        if (perf.On) perf.Look(perf.Stamp() - started, perf.Allocated() - allocated);
        Applied++;
        By[entry.Reason] = By.GetValueOrDefault(entry.Reason) + 1;
        if (side.Old is { } old) TellOld(body, old);
        return true;
    }
}
