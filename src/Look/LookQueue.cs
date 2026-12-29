using Meitou.Data.Characters;
using Meitou.Data.Fcs;
using Meitou.Simulation;

namespace MeitouChildrenOfKenshi;

/// <summary>Why a look is written. The first six are the queue's, in the order it takes them (design/look.md 3.1, point 5); the
/// last three are the writes outside the queue (point 8).</summary>
internal enum LookReason : byte
{
    Load,
    Entered,
    Changed,
    Maps,
    Aged,
    Npc,
    Born,
    Matured,
    Left,
}

/// <summary>
/// The look service (design/look.md 3.1 and 4): it runs in serial step 5. Growth, Bloodlines and the events only request a look;
/// the queue computes it when the entry is taken, so it is always the newest, and applies at most one a tick. It is not saved and
/// not part of the state hash: everything that can wait in it is found again after a load by the age test, the record test or
/// the load path.
/// </summary>
internal sealed partial class LookQueue
{
    private sealed class Entry
    {
        public LookReason Reason;
        public long Seq, Tick;
        public bool Force;
        public double? Age;
    }

    /// <summary>How many entries a tick looks at, at most, until one has really been applied (point 6).</summary>
    internal const int PerTick = 8;

    private readonly CokWorld _world;
    private readonly Dictionary<LookKey, Entry> _entries = [];

    // Choice: "logged once per character and reason" (point 6) is taken by its words: once in a world, also when a look of that
    // reason has succeeded in between. cok-look-stats counts every failure.
    private readonly HashSet<(LookKey Who, LookReason Reason)> _failLogged = [];
    // Asked by the character screen's thread too (EditorLook).
    private readonly System.Collections.Concurrent.ConcurrentDictionary<string, double?> _breastMinimum = new(StringComparer.Ordinal);
    private readonly List<long> _order = [];
    // The children this world has met loaded and not yet drawn, in memory only: after a load each is met anew.
    private readonly HashSet<long> _met = [];
    private long _seq, _appliedNowTick = -1;
    private double _hourSeen = double.NaN;
    private bool _firstLogged;
    private bool _laterLogged;

    internal LookQueue(CokWorld world)
    {
        _world = world;
        ChestBake.CountAnew();
        // 3. Requests by others. A daily update of growth, hold or follow is not a request: the age test sees it.
        // Not for a met child of the world (point 7).
        world.Events.Tagged += child =>
        {
            if (!OfTheWorld(child)) Request(child.Lasting, LookReason.Entered);
        };
        world.Events.Released += child => Request(child.Lasting, LookReason.Changed);
        world.Events.Conceived += (woman, _, _) => Conceived(woman);
    }

    private ILookWorld? Engine => _world.LookEngine;

    // ---- what cok-look-stats shows, counted since the world was made ----

    internal int Applied { get; private set; }

    internal int Equal { get; private set; }

    internal int Failures { get; private set; }

    internal long Longest { get; private set; }

    internal Dictionary<LookReason, int> By { get; } = [];

    internal int Count => _entries.Count;

    internal bool IsEmpty => _entries.Count == 0;

    /// <summary>After each entry the queue is done with: the lasting id, the reason, and whether a look was applied.</summary>
    internal event Action<long, LookReason, bool>? Done;

    /// <summary>While <see cref="Done"/> is told: the entry was dropped because the look is the one the character has already.</summary>
    internal bool WasSame { get; private set; }

    /// <summary>The entry waiting for a character, for a command to show: its reason, or null.</summary>
    internal LookReason? Waiting(long lasting) => _entries.TryGetValue(lasting, out Entry? entry) ? entry.Reason : null;

    /// <summary>
    /// Asks for a look (point 4): at most one entry a lasting id. A second request keeps the sequence number of the first and the
    /// reason that stands earlier in the order; <c>Force</c> is set by reason <c>Maps</c> and stays set.
    /// </summary>
    /// <param name="age">For reason <c>Npc</c>: the model age the look is drawn at, in the steps of the drawn age. The child's own age is raised
    /// to it only when that look stands (point 7).</param>
    internal void Request(LookKey who, LookReason reason, bool force = false, double? age = null)
    {
        if (reason > LookReason.Npc) throw new ArgumentException("a write outside the queue is not requested", nameof(reason));

        force |= reason == LookReason.Maps;
        if (_entries.TryGetValue(who, out Entry? entry))
        {
            if (reason < entry.Reason) entry.Reason = reason;
            entry.Force |= force;
            entry.Age = age ?? entry.Age;
            return;
        }

        _entries[who] = new Entry { Reason = reason, Seq = _seq++, Force = force, Age = age, Tick = _world.Growth.Engine?.Tick ?? 0 };
    }

    /// <summary>Runs the age test for one child and nothing more (point 3): for an area whose update moved a child's progress.</summary>
    internal void ProgressChanged(long lasting)
    {
        // The caller is growth or the hold, which know nothing of whom point 1 passes over: "no model age is computed for it".
        if (Engine is { } engine && _world.Children.TryGetValue(lasting, out Child? child) && !Rests(child) && !OfTheWorld(child) && Loaded(child, engine) is { } body
            && !_world.Growth.JustJoined(body.Id) && !_world.Growth.RaceMissing(child))
            AgeTest(child, body);
    }

    /// <summary>For <c>cok-forget</c>: the character is met anew.</summary>
    internal void Forget(long lasting)
    {
        _met.Remove(lasting);
        _entries.Remove(lasting);
        _womenToBuild.Remove(lasting);
    }

    /// <summary>
    /// A met child of the world, whose looks design/npc.md asks for itself (3.1, point 7): no age test, no record test and no load path (<see cref="PutBack"/>).
    /// Not one that is still held in Early Childhood after it left the player, which is drawn by the ordinary rules, and not one that is the player's again.
    /// Choice: the second is asked of the world and not read from the part, which such a child loses when it joins (npc.md 4.7, unit 5 of that file).
    /// Choice: the first only while the setting is on: with it off the held one stops changing like the others (npc.md 4.8; the hold passes over it, <c>Hold.Step</c>).
    /// </summary>
    private bool OfTheWorld(Child child) => child.Npc is { } part && !(part.Former && child.Phase == Phase.Held && _world.Settings.NpcChildren)
        && !(_world.Growth.Engine is { } engine && engine.Find(child.Lasting) is { IsNone: false } id && engine.Body(id) is { Player: true });

    /// <summary>A stopped child and a dead one are left as they are (points 1 and 2), and so is an infant whose record was lost: there is nothing to draw it from
    /// (<see cref="Infant.Lost"/>). Every other infant is drawn like a child (V230 A).</summary>
    private bool Rests(Child child) => child.Has(ChildFlags.GrowthOff) || Infant.Lost(child) || _world.People.Find(child.Lasting) is { Dead: true };

    /// <summary>The look of an infant was written, outside the queue: that was the tick's one look (point 8).</summary>
    internal void WroteOutside() => _appliedNowTick = _world.Growth.Engine?.Tick ?? -1;

    // ---- the serial step ----

    /// <summary>Step 5 of the mod's serial step.</summary>
    internal void Step()
    {
        if (Engine is not { } engine || _world.Growth.Engine is not { } growth) return;

        // Choice: "Each time Clock.Hour changes, in either direction" (3.1 point 1). The clock counts hours with their fraction
        // (design/state.md 3.1), so by its letter that is every tick; npc.md and childhood.md call it the hourly rule, and the whole
        // hour is taken.
        double whole = Math.Floor(_world.Clock.Hour);
        bool hour = whole != _hourSeen;
        _hourSeen = whole;

        // Before the queue runs (3.6, point 5): the records whose painted maps or face files have all finished since they were
        // built without them. Null in nearly every tick.
        HashSet<FcsRecord>? woken = SkinMaps.Files.Due();

        _order.Clear();
        _order.AddRange(_world.Children.Keys);
        _order.Sort();
        foreach (long lasting in _order)
        {
            Child child = _world.Children[lasting];
            _world.Guard("a child's look", () =>
            {
                // A stopped child, a dead one and one whose race entry is gone are left as they are (points 1 and 2, "When the
                // race entry is missing").
                if (Rests(child)) return;
                if (Loaded(child, engine) is not { } body)
                {
                    child.Model.Away = true;
                    return;
                }

                bool back = child.Model.Away;
                child.Model.Away = false;
                // One that joined as it came back is redrawn by the record test after the ten ticks ("The editor at recruiting").
                if (_world.Growth.JustJoined(body.Id)) return;

                // The load path also with the race entry missing (section 4): side and layers need only sex, age and targets. For a
                // child that has no look in memory, and for one that was away and came back with another record than the last one. Not
                // for one that came back in another race: growth settles that at its next update (point 6), and until then a body that
                // may be grown must not get a child's factors. Not for a met child of the world (point 7).
                bool worlds = OfTheWorld(child);
                if (!worlds && child.Model is { HasDrawn: true, HasLeft: false }
                    && (child.Model.Drawn is null || (back && child.RaceKey == body.RaceId && !ReferenceEquals(body.Record, child.Model.Record))))
                    Restore(child, body, engine);
                if (_world.Growth.RaceMissing(child)) return;

                // Met: the first step of this world that finds the child loaded and never drawn. Not read from the saved fields
                // (Base is saved): a child that was met before a save and comes back loaded after it would wait for the hour.
                bool met = !worlds && !child.Model.HasDrawn && _met.Add(lasting);
                Enter(child, body);
                // Choice: design/look.md 3.1 has the age test only "each time Clock.Hour changes", and 3.2 a look "computed without a new age
                // test" at the drawn age as it stands: a child tagged within the hour would be drawn at 3 until the hour turns. So the
                // test also runs before a first look, in the step in which the child is met and while its entry waits. Not in every step
                // until it is drawn: a first look that failed was dropped, and would be built and fail again at each tick.
                if (!worlds && (hour || met || (!child.Model.HasDrawn && _entries.ContainsKey(lasting)))) AgeTest(child, body);
                // A changed face strength changes every child's face (point 3): each look knows the strength it was computed
                // with, so a child that was away or had just joined when the setting changed is not missed.
                if (!worlds && child.Model.Drawn is not null && (child.Model.DrawnStrength != _world.Settings.FaceStrength || child.Model.DrawnBySize != _world.Settings.BodyBySize)) Request(lasting, LookReason.Changed);
                // An infant falls asleep or wakes between two ages: laid down, taken up, at 20:00 and at 06:00 (V247 D 4).
                if (!worlds && child.Phase == Phase.Infant && child.Model.Drawn is { } shown && shown.Side.EyesClosed != _world.Infant.EyesClosed(child)) Request(lasting, LookReason.Changed);

                // A rebuild the load path asked for and the queue dropped is asked for again (point 6: "the next request tries again").
                // Choice: point 6 does not say when. One that was dropped without a try (the character had just joined or was not
                // loaded) is asked for in the next step; one that could not be built is asked for when the hour turns, as a first
                // look is, or it would be built and fail again at every tick.
                if (child.Model.NeedsBuild && !_entries.ContainsKey(lasting) && (hour || !_failLogged.Contains((lasting, LookReason.Load))))
                    Request(lasting, LookReason.Load, force: true);

                // 2. The record test: one pointer comparison. A look the editor has remade has no side entry and would stand
                // there without bone factors.
                if (!worlds && child.Model.Record is not null && !ReferenceEquals(body.Record, child.Model.Record)) Request(lasting, LookReason.Changed);

                // The files this character's look lacked are finished: "request a rebuild of the character whose current record it
                // is" (3.6, point 5). The reason Maps sets Force, so the queue builds the look although it is the same as the drawn one.
                // Choice: asked only of a child this step goes on with. One that rests, is away, has just joined or has lost its race
                // entry is not asked for; its record is off the list all the same, and the load path or the record test builds its
                // look when it is taken up again (a dead child keeps the look it died with: points 1 and 2).
                if (woken is not null && (IsIn(woken, child.Model.Record) || IsIn(woken, body.Record) || IsIn(woken, body.OwnRecord)))
                    Request(lasting, LookReason.Maps);
            });
        }

        Grown(engine, woken);
        OldPeople(engine, hour, woken, growth.Tick);
        Pregnant(engine, hour, woken);
        int applied = Applied;
        Take(engine, growth.Tick);
        if (Applied == applied) OneStranger(engine, woken, growth.Tick);
    }

    private static bool IsIn(HashSet<FcsRecord> records, FcsRecord? record) => record is not null && records.Contains(record);

    private LookBody? Loaded(Child child, ILookWorld engine)
    {
        CharacterId id = _world.Growth.Engine?.Find(child.Lasting) ?? CharacterId.None;
        return id.IsNone ? null : engine.Look(id);
    }

    /// <summary>"When it is made" (2.1): the record's value of each slider the model may write, copied once before the first draw.</summary>
    private void Enter(Child child, LookBody body)
    {
        ChildModelState m = child.Model;
        Later(child);
        if (m.HasDrawn || m.Base.Count > 0 || body.Record is not { } record) return;

        RaceEntry? entry = _world.Races.ByChildRace(child.RaceKey);
        ChildLook.TakeBase(child, entry, record);
        m.Record = record;
        double? estimate = entry is null ? null : Growth.Estimate(entry.Growth, child.Rule, child.Female);
        ModelAge.Enter(child, _world.Races, _world.Hold.Length(child), _world.Growth.EffectiveDays(child), estimate);
        m.FromImport = false;
        _world.Touch();
    }

    /// <summary>Own values an earlier build did not note (<see cref="ChildLook.TakeLater"/>). Nothing once a look of this session stands: it was asked before that one.</summary>
    private void Later(Child child)
    {
        if (child.Model.Drawn is not null || !ChildLook.TakeLater(child, _world.Races.ByChildRace(child.RaceKey))) return;

        _world.Touch();
        if (_laterLogged) return;

        _laterLogged = true;
        _world.Log($"look: a save of an earlier version: a child's own nose, cheekbones, chin, eyelids or horns noted for the faces by age ({_world.NameOf(child.Lasting)}, and any other without a line)");
    }

    /// <summary>1. The age test: the model age, and a request when its quantised step has moved on.</summary>
    private void AgeTest(Child child, LookBody body)
    {
        ChildModelState m = child.Model;
        if (child.Phase == Phase.Infant)
        {
            // Its age is worked out from its days and is no model age (V230 B): nothing is raised and no year is told.
            if (child.Target.Count > 0 && (m.Drawn is null || m.Drawn.Age != _world.Infant.DrawnAge(child))) Request(child.Lasting, m.HasDrawn ? LookReason.Aged : LookReason.Entered);
            return;
        }

        double before = m.AgeBefore ?? m.Age;
        m.AgeBefore = null;
        double? p = null, t = null;
        switch (child.Phase)
        {
            case Phase.Held:
                p = _world.Hold.Progress(child, _world.Growth.DayFor(child));
                break;
            case Phase.Growing:
                t = _world.Growth.Progress(child);
                break;
            default:
                // Grown, with q = 18, only while it stays in the child race: the race change failed or its race file refuses
                // it. Not one that a mark keeps a child, which is drawn at the age it had (3.7).
                bool stays = child.Has(ChildFlags.SwapFailed) || _world.Races.ByChildRace(child.RaceKey) is { Growth.SwapOnMaturity: false };
                if (!stays || child.GrownBy != GrownBy.None || _world.Growth.OverrideOf(child.TemplateId) is { Full: true })
                {
                    TellYear(child, before);
                    return;
                }

                break;
        }

        var saved = Saved(m);
        double q = ModelAge.Advance(child, _world.Hold.Length(child), _world.Growth.EffectiveDays(child), p, t, ModelAge.HoldByCommand(child, _world.Races));
        if (Saved(m) != saved) _world.Touch();
        TellYear(child, before);
        // Choice: without targets nothing of the model is drawn (the gate of 3.3), so nothing is asked for: only a child that was
        // drawn and has not yet been given its rule values back has something to ask for. By its letter 3.1 point 1 asks for a
        // look whenever Drawn is null; the request would be dropped unserved and take one of the tick's eight places.
        if (child.Target.Count == 0 && (!m.HasDrawn || m.HasLeft)) return;
        // With cok-baby-age the look stands at that age: nothing to ask for while it is drawn so.
        if (m.Drawn is null || m.Drawn.Age != (m.BabyAge ?? q)) Request(child.Lasting, m.HasDrawn ? LookReason.Aged : LookReason.Entered);
    }

    /// <summary>The saved fields an age test may change: any of them raises <c>Revision</c> (design/state.md 2), not the age alone.</summary>
    private static (double, double, bool, double?, double, double, double?, double?) Saved(ChildModelState m) =>
        (m.Age, m.DrawnAge, m.HeldSeen, m.HoldR, m.A0, m.P0, m.GrowthR, m.T0);

    /// <summary>"When the whole number of years rises, step 5 raises Events.YearPassed" (2.1).</summary>
    private void TellYear(Child child, double before)
    {
        if (Math.Floor(child.Model.Age) > Math.Floor(before)) _world.Events.RaiseYearPassed(child.Lasting, (int)Math.Floor(child.Model.Age));
    }

    /// <summary>The look of a child at its drawn age as it stands, without an age test, or at a later one that was asked for; null by the gate of 3.3.
    /// <paramref name="sampled"/> gets the names of the sliders whose value was taken from <c>Rule</c>.</summary>
    internal DrawnLook? Compute(Child child, ILookWorld engine, ISet<string>? sampled = null, double? age = null)
    {
        RaceEntry? entry = _world.Races.ByChildRace(child.RaceKey);
        // Choice: the age of cok-baby-age also stands for one asked for by another (reason Npc), and is not rounded to the 1/8 year steps.
        bool infant = child.Phase == Phase.Infant;
        double q = infant ? _world.Infant.DrawnAge(child) : child.Model.BabyAge ?? Math.Max(child.Model.DrawnAge, ModelAge.Quantise(age ?? 0));
        DrawnLook? look = ChildLook.Compute(child, q, entry, _world.Settings.FaceStrength, BreastMinimum(child, engine), LookLayers.For(child, q, ChildLook.BoneNamed(entry), _world.Settings.FaceStrength), sampled,
            FaceSkin.GrownOf(_world, child), _world.Clock.Day);
        // Without the rule a child's muscle is the engine's, as nothing else of its strength goes by its age then (answer 499).
        if (look is not null && !_world.Settings.BodyBySize) look = look with { Side = look.Side with { MuscleAge = null } };
        // The mark of an infant is one of its look's numbers: the step goes with the age, and one that was lost is put back like any other number.
        if (look is not null && infant && _world.Infant.StepNow(child) == 1) look = look with { Floats = ChildLook.Wrapped(look.Floats, child.Female, ChildLook.BoneNamed(entry), q) };
        if (look is not null && infant) look = look with { Floats = new Dictionary<string, float>(look.Floats, StringComparer.Ordinal) { [Bundle.Key] = _world.Infant.StepNow(child) }, Side = look.Side with { EyesClosed = _world.Infant.EyesClosed(child) } };
        return look is null || child.Model.PartsOff.Count == 0 ? look : Without(look, child.Model.PartsOff);
    }

    /// <summary>The editor's lower limit of a girl's <c>Breast size</c>, asked of the engine once a race.</summary>
    private double? BreastMinimum(Child child, ILookWorld engine)
    {
        double? minimum = null;
        if (child.Female && !_breastMinimum.TryGetValue(child.RaceKey, out minimum))
            _breastMinimum[child.RaceKey] = minimum = engine.SliderMinimum(child.RaceKey, true, GrowthCurve.BreastKey);
        return minimum;
    }

    /// <summary><c>cok-look-part</c>: the look without the parts switched off for a picture.</summary>
    private static DrawnLook Without(DrawnLook look, HashSet<string> off)
    {
        bool all = off.Contains("all");
        LookSide side = look.Side;
        if (all || off.Contains("factors")) side = side with { Factors = new Dictionary<string, float>(StringComparer.Ordinal) };
        else if (off.Contains("tie") && side.Factors.ContainsKey(BoneFactors.BreastTie))
            side = side with { Factors = side.Factors.Where(static p => p.Key != BoneFactors.BreastTie).ToDictionary(static p => p.Key, static p => p.Value, StringComparer.Ordinal) };
        if (all || off.Contains("maps") || off.Contains("chest")) side = side with { ChestStep = 0, NavelStep = 0 };
        // Choice: "maps" takes the face skin too, "chest" does not. design/look.md 6.1 lists the parts and says of none what it
        // holds; the face skin is the second part of the postfix that draws the painted maps (3.6), and a picture "without
        // maps" is one with the game's own files.
        if (all || off.Contains("maps")) side = side with { Skin = null };
        if (all) side = side with { Hair = null };

        // The one move of a girl's trunk is the chest's marker and the two trunk items, whatever layer they stand in: "chest" and "move" take
        // it away whole (V182, V190), "sculpt" leaves it.
        bool move = all || off.Contains("chest") || off.Contains("move");
        var layers = new List<LayerState>(look.Layers);
        for (int i = 0; i < layers.Count && i < LookLayers.Names.Count; i++)
        {
            bool others = all || off.Contains(LookLayers.Names[i] switch { "Head" => "head", "Chest" => "chest", "Belly" => "belly", LookLayers.Shape => "shape", _ => "sculpt" });
            if (!move && !others) continue;

            LookBulge[] kept = [.. layers[i].Bulges.Where(b => TrunkMove.IsMarked(b.Stretch) ? !move : !others)];
            if (kept.Length != layers[i].Bulges.Count) layers[i] = kept.Length == 0 ? LayerState.None : new LayerState(kept, layers[i].Strength);
        }

        return look with { Side = side, Layers = layers };
    }

    /// <summary>
    /// The load path (section 4), for a child that has a drawn look and none in memory, or that was away and came back with another
    /// record: its side entry and layers go back on at the drawn age as it stands, without a build, and a rebuild is asked for only
    /// when one is needed. It runs in <c>Ready</c> and in the step in which the child is first seen loaded.
    /// Choice: section 4 has a character that is loaded later noted by ICharacterLoadedObserver. Here a child counts as loaded later
    /// when a step found it not loaded; one that left and came back between two steps goes through the record test.
    /// </summary>
    private void Restore(Child child, LookBody body, ILookWorld engine)
    {
        ChildModelState m = child.Model;
        Later(child);
        if (body.Record is not { } record || Compute(child, engine) is not { } look) return;

        LookSides.Put(record, look.Side);
        if (body.OwnRecord is { } own && !ReferenceEquals(own, record)) LookSides.Put(own, look.Side);
        (m.Record, m.Drawn, m.DrawnStrength, m.DrawnBySize) = (record, look, _world.Settings.FaceStrength, _world.Settings.BodyBySize);
        engine.SetLayers(body.Id, look.Layers);

        // Painted maps, the head's sheet and the hair by age are chosen when a look is built, and the engine built this one before the entry was on
        // its record; a float that differs has to be written. With the race entry missing floats are not compared and nothing is
        // drawn anew.
        bool rebuild = !_world.Growth.RaceMissing(child) && (look.Side.ChestStep > 0 || look.Side.NavelStep > 0 || look.Side.Hair is not null || look.Side.EyesClosed
            || FaceSkin.NamesFile(_world.Host.InstallRoot, body.Head, look.Side.Skin)
            || look.Floats.Any(f => !record.Floats.TryGetValue(f.Key, out float live) || BitConverter.SingleToInt32Bits(live) != BitConverter.SingleToInt32Bits(f.Value)));
        m.NeedsBuild = rebuild;
        if (rebuild) Request(child.Lasting, LookReason.Load, force: true);
        _world.Log(string.Create(System.Globalization.CultureInfo.InvariantCulture, $"look restored: '{body.Name}' age {look.Age:0.###} rebuild={(rebuild ? "yes" : "no")}"));
    }

    /// <summary>
    /// The load path for a met child of the world (design/npc.md 4.5, line 4), which asks for it: nothing for one that was never drawn, and nothing for one
    /// that only went away and came back with the look it had. Whether anything was put back.
    /// Choice: not on a body of another race than the child's, as for the player's children; line 4 does not name the case.
    /// </summary>
    internal bool PutBack(Child child)
    {
        if (Engine is not { } engine || child.Model is not { HasDrawn: true, HasLeft: false } m || Loaded(child, engine) is not { } body
            || child.RaceKey != body.RaceId || ReferenceEquals(body.Record, m.Record))
            return false;

        Restore(child, body, engine);
        return m.Drawn is not null && ReferenceEquals(body.Record, m.Record);
    }

    /// <summary>The load path in <c>Ready</c>, before the first tick: the first drawn frame already has factors and shapes.</summary>
    internal void Ready()
    {
        if (Engine is not { } engine) return;

        ReadyGrown(engine);
        ReadyOld(engine);
        foreach (long lasting in _world.Children.Keys.Order().ToList())
        {
            Child child = _world.Children[lasting];
            if (Infant.Lost(child)) continue;

            _world.Guard("a child's look", () =>
            {
                if (child.Has(ChildFlags.GrowthOff))
                {
                    // It left the model at cok-untag, which is not saved: cok-tag has it drawn anew and not restored (3.1).
                    child.Model.HasLeft = child.Model.HasDrawn;
                    return;
                }

                if (Loaded(child, engine) is not { } body) return;

                // A child without a drawn look must not get factors and layers on sliders that are not the model's.
                // With the race entry missing nothing is requested (3.1); side and layers still go back on a drawn child (section 4).
                if (!child.Model.HasDrawn)
                {
                    if (!_world.Growth.RaceMissing(child) && !OfTheWorld(child)) Request(lasting, LookReason.Entered);
                }
                else if (child.Model.Drawn is null && !child.Model.HasLeft && !OfTheWorld(child)) Restore(child, body, engine);
            });
        }

        ReadyPregnant(engine);
    }

    /// <summary>6. Takes entries, in the order of point 5, until one has really been applied or eight have been looked at.</summary>
    private void Take(ILookWorld engine, long tick)
    {
        // A write outside the queue in this tick was the tick's one look.
        if (_entries.Count == 0 || _appliedNowTick == tick) return;

        int looked = 0;
        foreach ((LookKey who, Entry entry) in _entries.OrderBy(static e => e.Value.Reason).ThenBy(static e => e.Value.Seq).ToList())
        {
            if (looked == PerTick) break;

            CharacterId id = who.Lasting is long known ? _world.Growth.Engine?.Find(known) ?? CharacterId.None : who.Id;
            // A character that has just joined is left alone; the entry stays and does not count towards the eight.
            if (!id.IsNone && _world.Growth.JustJoined(id)) continue;

            looked++;
            _entries.Remove(who);
            bool applied = false;
            WasSame = false;
            _world.Guard("a look", () => applied = Serve(who, entry, id, engine));
            if (applied) Longest = Math.Max(Longest, tick - entry.Tick);
            // Nobody waits for the look of a person without a lasting id.
            if (who.Lasting is long lasting) Done?.Invoke(lasting, entry.Reason, applied);
            if (applied) break;
        }
    }

    private bool Serve(LookKey who, Entry entry, CharacterId id, ILookWorld engine)
    {
        // Dropped: gone or not loaded; dead, unless the load path asked; stopped; in another race than its entry's, which growth
        // settles at its next update.
        if (id.IsNone || engine.Look(id) is not { } body) return false;
        if (body.Dead && entry.Reason != LookReason.Load) return false;
        if (who.Lasting is not long lasting || !_world.Children.TryGetValue(lasting, out Child? child))
        {
            return who.Lasting is long her && _world.Women.TryGetValue(her, out Cycle? woman) && PregnancyShape.Draws(woman)
                ? ServeShape(woman, entry, body, engine)
                : ServeGrown(who, entry, body, engine);
        }

        if (Infant.Lost(child) || child.Has(ChildFlags.GrowthOff) || child.RaceKey != body.RaceId || _world.Growth.RaceMissing(child)) return false;

        if (Compute(child, engine, age: entry.Age) is not { } look)
        {
            // The gate: a child the model has drawn and no longer draws is treated as one that left.
            return child.Model.HasDrawn && Leave(child, body, engine);
        }

        bool sameRecord = ReferenceEquals(body.Record, child.Model.Record);
        if (!entry.Force && sameRecord && look.SameAs(child.Model.Drawn))
        {
            // The look stands for the present face strength too (one drawn at 18 has no face weight left): without this the
            // step would ask for it again at every tick, because it knows a changed strength by this number.
            (child.Model.DrawnStrength, child.Model.DrawnBySize) = (_world.Settings.FaceStrength, _world.Settings.BodyBySize);
            Equal++;
            WasSame = true;
            Reach(child, entry.Age);
            return false;
        }

        // An edited record (3.1): the sliders the model writes return; nothing else is touched and nobody is told.
        if (!sameRecord && child.Model.Record is { } wrote && body.Record is { } live)
        {
            int edited = EditedSliders(look.Floats.Keys, live, wrote);
            if (edited > 0) _world.Log($"look edited: '{body.Name}' {edited} sliders");
        }

        if (!Apply(child, body, look, entry.Reason, null, engine)) return false;

        Reach(child, entry.Age);
        return true;
    }

    /// <summary>The look asked for at this age stands: only now is the child as old (point 7).</summary>
    private void Reach(Child child, double? age)
    {
        if (age is not double years) return;

        ChildModelState m = child.Model;
        double before = m.Age;
        (m.Age, m.DrawnAge) = (Math.Max(m.Age, years), Math.Max(m.DrawnAge, ModelAge.Quantise(years)));
        _world.Touch();
        TellYear(child, before);
    }

    /// <summary>Look and layers in the same serial step (3.4), then what the model remembers, then the log.</summary>
    private bool Apply(Child child, LookBody body, DrawnLook look, LookReason reason, Action<FcsRecord>? edit, ILookWorld engine)
    {
        // Time and bytes of one look, for cok-perf report (design/look.md 7, item 2): the write and the layers.
        Perf perf = _world.Perf;
        long started = perf.On ? perf.Stamp() : 0, allocated = perf.On ? perf.Allocated() : 0;
        FcsRecord? written = engine.Write(body.Id, record =>
        {
            foreach ((string name, float value) in look.Floats) record.Floats[name] = value;
            edit?.Invoke(record);
        }, look.Side, out string? refused);
        if (written is null)
        {
            Failures++;
            if (_failLogged.Add((child.Lasting, reason))) _world.Log($"look failed: '{body.Name}' {refused}");
            return false;
        }

        engine.SetLayers(body.Id, look.Layers);
        if (child.Phase == Phase.Infant && body.Record?.Floats.TryGetValue(Bundle.Key, out float step) == true && step != look.Floats[Bundle.Key]) _world.Infant.TellStep(child, step, look.Floats[Bundle.Key]);
        if (perf.On) perf.Look(perf.Stamp() - started, perf.Allocated() - allocated);
        ChildModelState m = child.Model;
        (m.Drawn, m.Record, m.HasDrawn, m.HasLeft, m.NeedsBuild, m.DrawnStrength, m.DrawnBySize) = (look, written, true, false, false, _world.Settings.FaceStrength, _world.Settings.BodyBySize);
        m.Draws++;
        Applied++;
        By[reason] = By.GetValueOrDefault(reason) + 1;
        _world.Touch();
        if (!_firstLogged)
        {
            _firstLogged = true;
            // Counted as cok-look counts them: what the look holds also has the sliders the newborn values give, which are plain.
            RaceEntry? race = _world.Races.ByChildRace(child.RaceKey);
            int anchors = ChildLook.ModelNames(child.Female, ChildLook.BoneNamed(race)).Count(name => ChildLook.AnchorOf(child, name, race) is not null);
            _world.Log(string.Create(System.Globalization.CultureInfo.InvariantCulture,
                $"first look: '{body.Name}' {(child.Female ? "girl" : "boy")} age {look.Age:0.###} anchors {anchors}"));
        }

        return true;
    }

    // ---- 8. writes outside the queue ----

    /// <summary>
    /// Computes and applies at once, for three reasons only: <c>Born</c>, <c>Matured</c> and <c>Left</c>. <paramref name="edit"/>
    /// runs on the new record after the drawn values. If one was applied in a tick, the queue applies nothing in it.
    /// <c>Matured</c> is the hand-over (3.7), applied for a dead character too: its body would keep the look the race command clamped.
    /// </summary>
    internal bool ApplyNow(long lasting, LookReason reason, string? head = null, Action<FcsRecord>? edit = null)
    {
        if (Engine is not { } engine || !_world.Children.TryGetValue(lasting, out Child? child) || Loaded(child, engine) is not { } body) return false;

        Later(child);
        bool applied;
        switch (reason)
        {
            case LookReason.Left:
                applied = Leave(child, body, engine);
                break;
            case LookReason.Matured:
                applied = HandOver(child, body, engine, head, edit);
                break;
            case LookReason.Born:
                // As the step does before any first look: the record's own numbers are kept, and the age stands where the hold does.
                Enter(child, body);
                AgeTest(child, body);
                if (Compute(child, engine) is not { } look) return false;

                applied = Apply(child, body, look, reason, record =>
                {
                    if (head is not null) record.Strings["head"] = head;
                    edit?.Invoke(record);
                }, engine);
                break;
            default:
                return false;
        }

        _entries.Remove(lasting);
        if (applied) _appliedNowTick = _world.Growth.Engine?.Tick ?? -1;
        return applied;
    }

    /// <summary>An infant's look at its present age, at once: for one that has lost its mark, without which nothing keeps it asleep.</summary>
    internal bool DrawInfant(Child child)
    {
        if (Engine is not { } engine || Loaded(child, engine) is not { } body) return false;

        Enter(child, body);
        if (Compute(child, engine) is not { } look || !Apply(child, body, look, LookReason.Changed, null, engine)) return false;

        _entries.Remove(child.Lasting);
        WroteOutside();
        return true;
    }

    /// <summary>
    /// A child that stops being tracked without growing up or dying: the rule value of every slider of the drawn look that has
    /// one, an empty side, no layers. <c>Drawn</c> is left null, so that the next age test draws the child after <c>cok-tag</c>.
    /// </summary>
    private bool Leave(Child child, LookBody body, ILookWorld engine)
    {
        ChildModelState m = child.Model;
        // Once: a child that has left and is asked again (the gate of 3.3 at every age test) already has its rule values.
        if (!m.HasDrawn || m.HasLeft) return false;

        DrawnLook? last = m.Drawn ?? Compute(child, engine);
        Dictionary<string, float> floats = ChildLook.Leaving(child, last);
        // A value of cok-baby-age on a slider without a rule value would stay on the one that left: the model's own value at the child's age goes back.
        if (m.BabyAge is not null)
        {
            m.BabyAge = null;
            if (Compute(child, engine) is { } plain)
                foreach (string name in last?.Floats.Keys ?? [])
                    if (plain.Floats.TryGetValue(name, out float value)) floats.TryAdd(name, value);
        }

        FcsRecord? written = engine.Write(body.Id, record =>
        {
            foreach ((string name, float value) in floats) record.Floats[name] = value;
        }, LookSide.Empty, out string? refused);
        if (written is null)
        {
            Failures++;
            if (_failLogged.Add((child.Lasting, LookReason.Left))) _world.Log($"look failed: '{body.Name}' {refused}");
            return false;
        }

        engine.ClearLayers(body.Id);
        // It has its rule values and nothing beside them: a rebuild the load path still wanted has nothing left to build.
        (m.Drawn, m.Record, m.HasLeft, m.NeedsBuild) = (null, written, true, false);
        Applied++;
        By[LookReason.Left] = By.GetValueOrDefault(LookReason.Left) + 1;
        _world.Touch();
        return true;
    }

    /// <summary>
    /// The hand-over at 18 (3.7): the adult look, then the child's layers go, also when the look could not be written, because the
    /// character is an adult by then. A throw leaves both to growth's next try.
    /// </summary>
    private bool HandOver(Child child, LookBody body, ILookWorld engine, string? head, Action<FcsRecord>? edit)
    {
        FcsRecord? written = Handover.Apply(_world, child, body, engine, BreastMinimum(child, engine), head, edit, out string? refused);
        if (written is null)
        {
            Failures++;
            if (_failLogged.Add((child.Lasting, LookReason.Matured))) _world.Log($"look failed: '{body.Name}' {refused}");
        }
        else
        {
            Applied++;
            By[LookReason.Matured] = By.GetValueOrDefault(LookReason.Matured) + 1;
            // One without a skin state has the entry of an adult found by the head, and like one it may still lack a file.
            if (!HasSkinState(child.Lasting) && LookSides.Of(written)?.Skin is not null) Note(_authored, body.Id);
        }

        ClearChild(child);
        return written is not null;
    }

    /// <summary>
    /// Nothing of the child's drawing may stay on an adult: the layers are cleared, the drawn look is forgotten and a waiting entry
    /// goes. The side entry is not touched. For the hand-over, and for growth when it gives up finishing a race change (3.7, point 4).
    /// </summary>
    internal void ClearChild(Child child)
    {
        _entries.Remove(child.Lasting);
        (child.Model.Drawn, child.Model.HasLeft, child.Model.NeedsBuild) = (null, true, false);
        if (Engine is { } engine && Loaded(child, engine) is { } body) engine.ClearLayers(body.Id);
    }

    // ---- cok-age ----

    /// <summary>
    /// <c>cok-age</c>: moves the child's clock to a model age, and may lower the age (6.1). A growing child's day of birth is set
    /// so that its growth stands where that age is; a held child's likewise for the hold. Returns the reason it could not.
    /// Choice: an age below the one a growing child's growth began at (<c>GrowthR</c>) is before its clock's first day, so growth is
    /// made to begin at that age today, with nothing grown yet: at the progress it had, the younger child would keep the plain
    /// sliders of the older one. 6.1 says only "moves the child's clock to that model age", and 3.2 that both are set once.
    /// Choice: "whatever its phase" (design/tests.md 3.7) takes in a grown child that a mark keeps a child: it has no clock, and is
    /// drawn at the age it had (3.7), so that age is moved. A grown child that is drawn at 18 whatever its age, and one stopped by
    /// <c>cok-untag</c>, which is not drawn, are refused.
    /// </summary>
    internal string? SetAge(Child child, double years)
    {
        if (!(years >= ModelAge.Start && years <= ModelAge.Adult)) return "the age is 3 to 18";

        ChildModelState m = child.Model;
        double day = _world.Growth.DayFor(child);
        switch (child.Phase)
        {
            case Phase.Growing when child.GrowthBornDay is not null && child.DaysInForce > 0:
                double now = _world.Growth.Progress(child) ?? 0;
                if (m.T0 is not double t0 || m.GrowthR is not double from)
                {
                    from = m.HeldSeen ? m.Age : ModelAge.R(_world.Hold.Length(child), _world.Growth.EffectiveDays(child));
                    t0 = m.HeldSeen ? now : 0;
                }

                if (years < from)
                {
                    (m.GrowthR, m.T0) = (years, 0);
                    child.GrowthBornDay = day;
                }
                else if (t0 >= 1) (m.GrowthR, m.T0) = (years, now);
                else
                {
                    (m.GrowthR, m.T0) = (from, t0);
                    double t = Math.Clamp(t0 + (years - from) / (ModelAge.Adult - from) * (1 - t0), 0, 1);
                    child.GrowthBornDay = day - t * child.DaysInForce;
                }

                break;
            case Phase.Held when child.HoldBornDay is not null:
                // Back to an unchanged hold from 3: its formula is then age = 3 + (R - 3) p.
                double r = ModelAge.R(_world.Hold.Length(child), _world.Growth.EffectiveDays(child));
                double days = child.HoldDaysInForce != 0 ? child.HoldDaysInForce : _world.Hold.Length(child);
                (m.A0, m.P0, m.HoldR) = (ModelAge.Start, 0, r);
                child.HoldBornDay = day - (r > ModelAge.Start ? Math.Clamp((years - ModelAge.Start) / (r - ModelAge.Start), 0, 1) : 0) * days;
                break;
            case Phase.Grown when child.GrownBy != GrownBy.None || _world.Growth.OverrideOf(child.TemplateId) is { Full: true }:
                Request(child.Lasting, LookReason.Changed);   // the age test asks nothing for it
                break;
            default:
                return "the child is neither growing nor held";
        }

        // The next age test tells a year that has passed (2.1); of two commands in one step the age before the first counts.
        m.AgeBefore ??= m.Age;
        (m.Age, m.DrawnAge) = (years, ModelAge.Quantise(years));
        // The look is drawn in this very step, before growth's next daily update: its plain sliders are to be those of that age.
        _world.Growth.Resample(child);
        _hourSeen = double.NaN;   // the next step runs the age test
        _world.Touch();
        return null;
    }
}
