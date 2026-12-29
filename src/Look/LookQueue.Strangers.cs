using Meitou.Data.Fcs;
using Meitou.Simulation;

namespace MeitouChildrenOfKenshi;

/// <summary>
/// The looks of children who are in nobody's squad (answer 217): each is drawn once when it is loaded, as it would be drawn on joining. They have a list of their own beside the queue, are
/// served when the queue has nothing to do, one a tick, and are in none of its counts.
/// </summary>
internal sealed partial class LookQueue
{
    private readonly Dictionary<CharacterId, Child> _strangers = [];
    private readonly Queue<CharacterId> _strangersDue = [];
    private bool _firstStrangerTold, _firstKeyedTold;

    /// <summary><c>cok-strangers off</c>: nobody outside the squad is drawn, for a test that fixes what a recruit gets.</summary>
    internal bool StrangersOff { get; set; }

    /// <summary>How many children of the world have been drawn, for a test.</summary>
    internal int StrangersDrawn { get; private set; }

    /// <summary>From the test of a loaded character's head: whether it is a child of the world.</summary>
    private bool NoteStranger(CharacterId id, in LookBody body)
    {
        if (StrangersOff || body.Dead || _world.Races.ByChildRace(body.RaceId) is null || _world.Growth.Stranger(id) is not { } child) return false;

        ChildLook.TakeBase(child, _world.Races.ByChildRace(child.RaceKey), body.Record!);
        _strangers[id] = child;
        _strangersDue.Enqueue(id);
        return true;
    }

    /// <summary>Whether a look of this child of the world is still to be drawn here: its first, or the one with a painted file that is finished now.
    /// The meeting waits for it (design/npc.md 4.3).</summary>
    internal bool StrangerWaits(CharacterId id) => !StrangersOff && _strangersDue.Contains(id);

    /// <summary>
    /// A child of the world was met (design/npc.md 4.3): what its record says of itself is kept, as for any child the model first sees (design/look.md
    /// 2.1), and the look it was given here is from now on the look of this <see cref="Child"/>, so that nothing is drawn at the meeting and the
    /// load path finds it. Its age is the drawn one: no model age ever falls. Whether it had one. A child held in Early Childhood, which only the import can
    /// bring, was drawn as one by its keys and goes on from there.
    /// Choice: one that is held now and was drawn as a growing child, because its keys were not there or could not be read, does not keep that look: it is of at least
    /// the age a hold ends at, and as its own it would keep the child at that age for the whole hold.
    /// </summary>
    internal bool Met(Child child)
    {
        if (Engine is not { } engine || Loaded(child, engine) is not { } body) return false;

        Enter(child, body);
        if (!_strangers.Remove(body.Id, out Child? stranger) || stranger.Model is not { Drawn: { } look } was
            || (child.Phase == Phase.Held && stranger.Phase != Phase.Held)) return false;

        ChildModelState m = child.Model;
        (m.Age, m.DrawnAge) = (Math.Max(m.Age, was.Age), Math.Max(m.DrawnAge, was.DrawnAge));
        if (child.Phase == Phase.Growing) (m.GrowthR, m.T0) = (m.GrowthR ?? was.GrowthR, m.T0 ?? was.T0);
        if (child.Phase == Phase.Held) (m.HeldSeen, m.HoldR, m.A0, m.P0) = (was.HeldSeen, was.HoldR, was.A0, was.P0);
        (m.HasDrawn, m.Drawn, m.Record, m.DrawnStrength, m.DrawnBySize) = (true, look, body.Record, _world.Settings.FaceStrength, _world.Settings.BodyBySize);
        _world.Touch();
        return true;
    }

    /// <summary>One child of the world, when the queue is empty and has applied nothing in this tick.</summary>
    private void OneStranger(ILookWorld engine, HashSet<FcsRecord>? woken, long tick)
    {
        if (woken is not null)
        {
            foreach (CharacterId id in _strangers.Keys.ToList())
            {
                if (engine.Look(id) is not { } body) _strangers.Remove(id);
                else if ((IsIn(woken, body.Record) || IsIn(woken, body.OwnRecord)) && !_strangersDue.Contains(id)) _strangersDue.Enqueue(id);
            }
        }

        if (StrangersOff || _entries.Count > 0 || _appliedNowTick == tick) return;

        while (_strangersDue.TryDequeue(out CharacterId id))
        {
            // Gone, or a child of the player's by now: the queue has it.
            if (!_strangers.TryGetValue(id, out Child? child)) continue;
            if (engine.Look(id) is not { Dead: false, Record: not null } body || body.RaceId != child.RaceKey
                || (body.Lasting is long lasting && _world.Children.ContainsKey(lasting)))
            {
                _strangers.Remove(id);
                continue;
            }

            bool drawn = false;
            _world.Guard("the look of a child of the world", () => drawn = Draw(id, child, body, engine));
            if (drawn) return;
        }
    }

    private bool Draw(CharacterId id, Child child, LookBody body, ILookWorld engine)
    {
        if (Compute(child, engine) is not { } look) return false;

        FcsRecord? written = engine.Write(id, record =>
        {
            StrangerMarks.Put(record, look.Floats.Keys, child);
            foreach ((string name, float value) in look.Floats) record.Floats[name] = value;
        }, look.Side, out string? refused);
        if (written is null)
        {
            _strangers.Remove(id);
            _world.Log($"look failed: '{body.Name}' {refused}");
            return false;
        }

        engine.SetLayers(id, look.Layers);
        child.Model.Drawn = look;
        StrangersDrawn++;
        if (child.Model.FromImport && !_firstKeyedTold)
        {
            _firstKeyedTold = true;
            _world.Log(string.Create(System.Globalization.CultureInfo.InvariantCulture,
                $"first child of the world drawn by its Kenshi keys: '{body.Name}' {(child.Female ? "girl" : "boy")} {(child.Phase == Phase.Held ? "held" : "growing")} age {look.Age:0.###}"));
        }

        if (_firstStrangerTold) return true;

        _firstStrangerTold = true;
        _world.Log(string.Create(System.Globalization.CultureInfo.InvariantCulture,
            $"first child of the world drawn: '{body.Name}' {(child.Female ? "girl" : "boy")} age {look.Age:0.###}"));
        return true;
    }
}
