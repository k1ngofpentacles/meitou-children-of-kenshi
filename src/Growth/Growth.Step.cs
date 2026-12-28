using System.Globalization;
using Meitou.Simulation;

namespace MeitouChildrenOfKenshi;

/// <summary>
/// Unit 5 of growth (design/growth.md 3.3, 3.5, 3.6): the due day of each child, growth's part of the serial step, one full update,
/// the race mismatch, and a growth time that changes while children grow. A normal tick costs one comparison of the day with the
/// earliest due day.
/// </summary>
public sealed partial class Growth
{
    // In memory only (2.1): when each growing child is next due, and the earliest of them. Infinity: not stepped until the
    // character is loaded, alive and the player's again. Rebuilt in the first step after a load from LastGrowthDay.
    private readonly Dictionary<long, double> _nextDue = [];
    private double _nextDueMin = double.PositiveInfinity;
    private double? _lastStepDay;
    private bool _first = true;
    private SettingsSnapshot? _settings;
    private RaceRegistry? _races;

    /// <summary>When the child is next due; null when it is not a growing child with a birth day.</summary>
    public double? NextDue(Child child) => _nextDue.TryGetValue(child.Lasting, out double due) ? due : null;

    /// <summary>The earliest due day of all children: the one number a normal tick compares the day with. Infinity while nobody
    /// is to be stepped. It may lie behind for one step after a child's due day was taken away; the next walk sets it right.</summary>
    public double EarliestDue => _nextDueMin;

    /// <summary>
    /// The world became ready, or was started afresh: what growth keeps in memory begins anew, and every character of a player's
    /// faction is queued to be considered (3.2).
    /// </summary>
    public void Ready()
    {
        _queue.Clear();
        _queued.Clear();
        _joined.Clear();
        _once.Clear();
        _nextDue.Clear();
        ForgetSwaps();
        ForgetHair();
        _raceAsked.Clear();
        _limbAsked.Clear();
        NoteSkins();
        NoteRipenings();
        (_nextDueMin, _lastStepDay, _first, _settings, _races) = (double.PositiveInfinity, null, true, null, null);
        if (Engine is not { } engine) return;

        _scratch.Clear();
        engine.PlayerCharacters(_scratch);
        foreach (CharacterId id in _scratch) Queue(id);
    }

    /// <summary>Growth's part of step 4.</summary>
    public void Step()
    {
        if (Engine is not { } engine) return;

        double day = world.Clock.Day;
        long tick = engine.Tick;

        // 3.6, before anything else: in the first step after a load, and whenever the settings or the races are another object.
        // A snapshot is a new object also when no value differs, so the values are compared, child by child.
        SettingsSnapshot settings = world.Settings;
        RaceRegistry races = world.Races;
        if (_first || !ReferenceEquals(settings, _settings) || !ReferenceEquals(races, _races))
        {
            if (_first) Reschedule();
            ReckonAll();

            // A reload of the races, a changed end of the stat ramp and a list file read again make all children due at once.
            if (!_first && (!ReferenceEquals(races, _races) || EndsDiffer(settings, _settings!)
                || !ReferenceEquals(settings.GrowthPace, _settings!.GrowthPace)))
                AllDue();

            (_first, _settings, _races) = (false, settings, races);
        }

        // A race change under way is finished before the day is compared (3.3, 3.7).
        FinishSwaps(engine);
        if (_raceAsked.Count > 0) TellRaces(engine);
        if (_limbAsked.Count > 0) TellLimbs(engine);

        // A clock set back by more than 0.01 day (the save keeps it to the minute): all children are due at once (Q18).
        if (_lastStepDay is double last && day < last - 0.01) AllDue();

        if (_joined.Count > 0) ForgetOldJoins(tick);

        // Choice: before the queue and the due children, so that an imported child whose time is up in this very step comes of age
        // with its skin state. Design/growth.md 3.2 says "before step 5 draws it" and no more.
        if (_skinless.Count > 0) RollSkins(engine);

        if (_queue.Count > 0) RunQueue(engine);

        // The sweep covers what has no event: a changed race, a race file loaded again, a mark "full" that has gone.
        // Choice: it runs in the ticks that 300 divides, so that nothing but the world's tick steers it. It comes after the queue,
        // so whoever it queues is considered in the next step: a character that joined in this very tick is the player's already,
        // but its join is told only after this step, and row R2c has to hold for it.
        if (tick % SweepTicks == 0)
        {
            _scratch.Clear();
            engine.PlayerCharacters(_scratch);
            foreach (CharacterId id in _scratch) Queue(id);
        }

        if (day >= _nextDueMin) RunDue(engine, day);

        // The sweep's other half (3.10). Choice: after whatever may have ordered a race change in this very step, so that no hair is
        // ordered for the tick in which the race changes.
        if (tick % SweepTicks == 0) GrowHairBack(engine);
        if (_ripening.Count > 0) Ripen(day);
        _lastStepDay = day;
    }

    /// <summary>What steers a rule here and is not in the save (2.1): the queue of characters to consider, the ticks of joining,
    /// the race changes under way, the children whose skin state is still to be rolled, those whose hair was asked for, and the hair
    /// colours that wait for a <see cref="Child"/>.</summary>
    public void AddTo(ref StateHasher hasher)
    {
        hasher.Add(_queue.Count);
        foreach (CharacterId id in _queue)
        {
            hasher.Add(id.Slot);
            hasher.Add(id.Generation);
        }

        // A dictionary has no fixed order: the ticks are added so that the order does not count.
        hasher.Add(_joined.Count);
        ulong joins = 0;
        foreach ((CharacterId id, long tick) in _joined) joins += unchecked(Rng.Mix(((ulong)(uint)id.Slot << 32) | (uint)id.Generation) ^ Rng.Mix((ulong)tick));
        hasher.Add(joins);
        AddSwapsTo(ref hasher);
        AddSkinsTo(ref hasher);
        AddHairTo(ref hasher);
    }

    // ---- the queue of Consider ---------------------------------------------------------------------------------------------------

    private void RunQueue(IGrowthWorld engine)
    {
        // Only what was queued before this step: a character that stays is kept in its place for the next one.
        int count = _queue.Count, kept = 0;
        for (int i = 0; i < count; i++)
        {
            CharacterId id = _queue[i];
            bool stays = false;
            try
            {
                Run(engine, id, act: true, out stays);
            }
            catch (Exception e)
            {
                // One character's error skips that character (Q14); the sweep meets it again.
                world.Failed("growth of a character", e);
            }

            if (stays)
            {
                _queue[kept++] = id;
                continue;
            }

            // A chosen hair colour waits no longer than its place in the queue (3.10).
            _queued.Remove(id);
            _hairWaiting.Remove(id);
        }

        _queue.RemoveRange(kept, count - kept);
    }

    private void ForgetOldJoins(long tick)
    {
        _scratch.Clear();
        foreach ((CharacterId id, long joined) in _joined)
        {
            if (tick - joined >= JoinTicks) _scratch.Add(id);
        }

        foreach (CharacterId id in _scratch) _joined.Remove(id);
    }

    // ---- due days (3.3) ----------------------------------------------------------------------------------------------------------

    /// <summary>Whether growth steps this child at all: growing, with a birth day. A child stopped by <c>cok-untag</c> has none.</summary>
    private static bool Steps(Child child) => child.Phase == Phase.Growing && child.GrowthBornDay is not null;

    /// <summary>The due day that follows from the saved day of the last update; that day missing means "at once".</summary>
    private double DueFrom(Child child) => child.LastGrowthDay is double last && child.GrowthBornDay is double born
        ? GrowthMath.NextDue(last, born + child.DaysInForce, child.GrowthDaysOverride is > 0)
        : double.NegativeInfinity;

    private void DueAt(Child child, double due)
    {
        _nextDue[child.Lasting] = due;
        if (due < _nextDueMin) _nextDueMin = due;
    }

    /// <summary>After a load: every growing child's due day from what was saved.</summary>
    private void Reschedule()
    {
        _nextDue.Clear();
        _nextDueMin = double.PositiveInfinity;
        foreach (Child child in world.Children.Values)
        {
            if (Steps(child)) DueAt(child, DueFrom(child));
        }
    }

    /// <summary>A character left a player's faction: its child is not stepped until <see cref="Consider"/> has met it again, which
    /// after a new join waits for the ten ticks. Without this a child that joins again in the tick it is due in would be updated
    /// before its join is told.</summary>
    public void Left(long lasting)
    {
        if (_nextDue.ContainsKey(lasting)) _nextDue[lasting] = double.PositiveInfinity;
    }

    /// <summary>The core has dropped the <see cref="Child"/> of a dead character whose body is gone: nothing of it stays here, or
    /// a due day in the past would make every tick walk the children.</summary>
    public void Forget(long lasting)
    {
        _nextDue.Remove(lasting);
        _tries.Remove(lasting);
        _skinless.Remove(lasting);
    }

    /// <summary>All children become due at once.</summary>
    public void AllDue()
    {
        foreach (Child child in world.Children.Values)
        {
            if (Steps(child)) DueAt(child, double.NegativeInfinity);
        }
    }

    private void RunDue(IGrowthWorld engine, double day)
    {
        // In ascending order of lasting id, because a dictionary has no fixed order (2.1).
        foreach (long lasting in world.Children.Keys.Order().ToList())
        {
            if (!world.Children.TryGetValue(lasting, out Child? child) || !Steps(child)) continue;
            if (!_nextDue.TryGetValue(lasting, out double due))
            {
                due = DueFrom(child);
                _nextDue[lasting] = due;
            }

            if (due > day) continue;

            // Dead, not loaded or not the player's: not stepped, and not kept due, or every tick would walk this list. Consider
            // works its due day out again when it is loaded or joins again; days go on counting meanwhile.
            CharacterId id = world.People.Find(lasting) is { Dead: true } ? CharacterId.None : engine.Find(lasting);
            if (id.IsNone || engine.Body(id) is not { Dead: false, Player: true } body)
            {
                _nextDue[lasting] = double.PositiveInfinity;
                continue;
            }

            // Within the ten ticks after a join growth does nothing to it; it stays due (3.3).
            if (JustJoined(id)) continue;

            try
            {
                Update(engine, child, body);
            }
            catch (Exception e)
            {
                // Choice: a child whose update throws is tried again a day later, as one whose race entry is missing is. Left due
                // it would throw in every tick; "that character is skipped for the step" (design/00-core.md) says no more.
                world.Failed("growth of a child", e);
                if (world.Children.TryGetValue(lasting, out Child? still) && Steps(still)) _nextDue[lasting] = day + 1;
                else _nextDue.Remove(lasting);
            }
        }

        _nextDueMin = double.PositiveInfinity;
        foreach (double due in _nextDue.Values) _nextDueMin = Math.Min(_nextDueMin, due);
    }

    // ---- one full update (3.5) ---------------------------------------------------------------------------------------------------

    /// <summary>One run of the growth step for one child: rule values, both ramps, and the test for maturity.</summary>
    private void Update(IGrowthWorld engine, Child child, GrowthBody body)
    {
        double day = DayFor(child);

        // 1: the race entry, before the test of the live race, as in the original. Time goes on counting while it is missing.
        if (world.Races.ByChildRace(child.RaceKey) is not { } entry)
        {
            LogOnce("entry|" + child.RaceKey, $"growth: no race entry for {child.RaceKey}; its children wait");
            DueAt(child, day + 1);
            return;
        }

        // 2
        if (body.RaceId != child.RaceKey)
        {
            Mismatch(engine, child, body);
            return;
        }

        // 3
        if (Reckon(child, out double old)) TimeChanged(old, child.DaysInForce, 1);
        if (child.GrowthBornDay is not double born) return;

        // 4
        double days = child.DaysInForce;
        (child.LastGrowthDay, child.Female) = (day, body.Female);
        double t = GrowthMath.Progress(day, born, days);

        // 5: with the entry's own value where a start or a target is missing.
        GrowthEntry growth = entry.Growth;
        Sample(child, growth, t);

        // 6
        Ramp(child, growth, body, GrowthMath.Curve(growth.StatCurve, t), finish: false);
        world.Touch();
        if (world.Host.Trace.Contains("growth"))
            world.Log(string.Create(CultureInfo.InvariantCulture, $"growth: update {body.Name} day={day:F3} t={t:F4}"));

        // 7
        if (t < 1)
        {
            DueAt(child, GrowthMath.NextDue(day, born + days, child.GrowthDaysOverride is > 0));

            // The look queue runs its age test for this child and nothing more (design/look.md 3.1 point 3): a daily update is
            // no request for a look, but the age may have crossed an eighth of a year.
            world.Looks.ProgressChanged(child.Lasting);
            return;
        }

        // 8
        Mature(engine, child, body, entry);
    }

    /// <summary>Step 5: the rule value of every slider of the race's list at the share <paramref name="t"/> of the growth.</summary>
    private static void Sample(Child child, GrowthEntry growth, double t)
    {
        foreach (GrowthSlider slider in growth.Sliders)
        {
            if (!GrowthMath.Applies(slider, child.Female)) continue;

            double start = child.Start.TryGetValue(slider.Name, out float s) ? s : slider.From;
            double target = child.Target.TryGetValue(slider.Name, out float g) ? g : slider.To;
            child.Rule[slider.Name] = (float)GrowthMath.Value(slider.Curve, start, target, t);
        }
    }

    /// <summary>
    /// The rule values of a growing child at the place its clock has now, for <c>cok-age</c>, which has moved it.
    /// Choice: the rule values alone. The stats, the limbs and the coming of age stay with the next daily update; making the child
    /// due at once would turn one set to 18 into an adult before it could be seen at 18. Design/look.md 6.1 says only "moves the
    /// child's clock to that model age". Only a growing child has a progress to compute them from: those of a held child, and of one
    /// that a mark keeps a child, stay as they are.
    /// </summary>
    internal void Resample(Child child)
    {
        if (Progress(child) is double t && world.Races.ByChildRace(child.RaceKey) is { } entry) Sample(child, entry.Growth, t);
    }

    /// <summary>Both ramps at the share <paramref name="t"/> of the stat curve (3.8). A group name of a race file that has no
    /// stats is ignored with one log line. Choice: the text of that line.</summary>
    private void Ramp(Child child, GrowthEntry growth, GrowthBody body, double t, bool finish) =>
        StatRamp.Ramp(child, StatRamp.EndsOf(growth, world.Settings), growth.StatRevert, t, finish, body.Stats, body.Parts, body.Robotic,
            group => LogOnce($"group|{child.RaceKey}|{group}", $"growth: race {child.RaceKey} names the stat group '{group}', which has no stats; ignored"));

    /// <summary>
    /// The live race is not the one the child grows in (3.5, step 2): the stat ramp is taken back, the body parts are left alone
    /// (the race change made new ones), and the child is estimated from its own rule values and tagged for the new race with new
    /// rolls, as the original does. A race without an entry ends its growth.
    /// </summary>
    private void Mismatch(IGrowthWorld engine, Child child, GrowthBody body)
    {
        world.Log($"growth: race mismatch {body.Name} expected {child.RaceKey} found {body.RaceId}");
        StatRamp.Undo(child, skipLimbs: true, body.Stats, body.Parts, body.Robotic);

        // What becomes of it is settled before the targets are cleared: a child that leaves here gets its rule values back from
        // the look (design/look.md 3.1), and after a load the look it last had is computed from the targets.
        RaceEntry? entry = world.Races.ByChildRace(body.RaceId);
        bool full = entry is not null && OverrideOf(child.TemplateId) is { Full: true };
        // From the child's present rule values, not from the look record, which holds drawn values.
        double? estimate = entry is null || full ? null : Estimate(entry.Growth, child.Rule, body.Female);
        if (entry is null || (!full && estimate is null)) world.Looks.ApplyNow(child.Lasting, LookReason.Left);

        child.Start.Clear();
        child.Target.Clear();
        (child.RollKind, child.GrowthBornDay, child.GrowthDaysOverride) = (null, null, null);
        _nextDue.Remove(child.Lasting);
        world.Touch();

        if (entry is null)
        {
            Leave(child);
            return;
        }

        if (full)
        {
            MarkFull(child, body);
            return;
        }

        if (estimate is not double t0)
        {
            Unread(body);
            Leave(child);
            return;
        }

        if (t0 >= GrownAt)
        {
            (child.RaceKey, child.Female) = (body.RaceId, body.Female);
            GrownAtFirstSight(engine, child, body, entry);
            return;
        }

        Tag(engine, child, body, entry, t0);
    }

    /// <summary>The child leaves growth without growing up: its <see cref="Child"/> is removed.</summary>
    private void Leave(Child child)
    {
        // The look first (design/look.md 3.1): its sliders go back to their rule values, with no factor and no layer.
        world.Looks.ApplyNow(child.Lasting, LookReason.Left);
        world.Children.Remove(child.Lasting);
        _nextDue.Remove(child.Lasting);
        world.Touch();
    }

    // ---- the growth time changes while children grow (3.6) -----------------------------------------------------------------------

    /// <summary>
    /// Progress is kept and only the rest runs at the new length (answer 98): when the child's length differs from the one its
    /// birth day was reckoned with, the birth day is moved so that its share of growth stays, and it is due at once.
    /// </summary>
    private bool Reckon(Child child, out double old)
    {
        old = child.DaysInForce;
        if (child.GrowthBornDay is not double born) return false;

        double days = EffectiveDays(child);
        if (!(Math.Abs(days - old) > 0.000001)) return false;

        // Choice: a length in force that is not above 0 (a damaged save) counts as no progress, in place of a division by it.
        double day = DayFor(child), p = old > 0 ? GrowthMath.Clamp01((day - born) / old) : 0;
        (child.GrowthBornDay, child.DaysInForce) = (GrowthMath.BornDay(day, p, days), days);
        world.Touch();
        if (Steps(child)) DueAt(child, double.NegativeInfinity);
        return true;
    }

    /// <summary>Every child with a birth day, those that are away included, in ascending order of lasting id; one line for each
    /// pair of an old and a new length.</summary>
    private void ReckonAll()
    {
        List<(double Old, double New, int Count)>? changes = null;
        foreach (long lasting in world.Children.Keys.Order().ToList())
        {
            Child child = world.Children[lasting];
            if (!Reckon(child, out double old)) continue;

            changes ??= [];
            int at = changes.FindIndex(c => c.Old == old && c.New == child.DaysInForce);
            if (at < 0) changes.Add((old, child.DaysInForce, 1));
            else changes[at] = (old, child.DaysInForce, changes[at].Count + 1);
        }

        if (changes is null) return;

        foreach ((double old, double now, int count) in changes) TimeChanged(old, now, count);
    }

    private void TimeChanged(double old, double now, int count) =>
        world.Log(string.Create(CultureInfo.InvariantCulture, $"growth: time changed {old:0.####} -> {now:0.####} days, {count} children"));

    private static bool EndsDiffer(SettingsSnapshot a, SettingsSnapshot b) =>
        a.StatLimbs != b.StatLimbs || a.StatAthletics != b.StatAthletics || a.StatSwimming != b.StatSwimming
        || a.StatStrength != b.StatStrength || a.StatDexterity != b.StatDexterity || a.StatPerception != b.StatPerception;
}
