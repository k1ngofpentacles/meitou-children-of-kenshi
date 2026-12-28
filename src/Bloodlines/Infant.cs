using System.Globalization;
using Meitou.Data.Fcs;
using Meitou.Simulation;

namespace MeitouChildrenOfKenshi;

/// <summary>
/// The carried days of a child born here, before its Early Childhood (design/childhood.md 4.12): how long they are and how far they have
/// run (a), the knock-out that lasts for all of them (d), the age it is drawn at, and its mark in the live look record, put on again where it is missing. The
/// birth's side is <see cref="Childhood.BeginInfant"/>, the end of these days <see cref="MeitouChildrenOfKenshi.Joining"/>; the carrying, the
/// hunger and the danger are units of their own.
/// </summary>
public sealed class Infant(CokWorld world)
{
    /// <summary>What happens when the days are over (4.12 i).</summary>
    internal Joining Joining { get; } = new(world);

    /// <summary>The knock-out that is given, in seconds, and what the timer may not fall below (4.12 d).</summary>
    internal const float Knockout = 600, RenewBelow = 300;

    /// <summary>The model age at which it joins.</summary>
    private const double JoiningAge = 3;

    // In memory only. A load makes a new world, whose first step reckons every length; what steers a step is hashed.
    private readonly List<CharacterId> _bundled = [];
    private readonly List<long> _infants = [];
    private readonly SortedDictionary<long, long> _refused = [];
    private SettingsSnapshot? _settings;
    private RaceRegistry? _races;
    private bool _firstTold;

    // ---- length and age (a) ----------------------------------------------------------------------------------------------------------------

    /// <summary>The share of the carried days that has passed at day <paramref name="now"/>, 0 to 1, by the length it was last reckoned
    /// with. 0 for a child that was never an infant.</summary>
    public double Progress(Child child, double now)
    {
        double days = child.InfantDaysInForce > 0 ? child.InfantDaysInForce : world.Childhood.InfantDays(child);
        return child.InfantDay is double born ? GrowthMath.Clamp01((now - born) / days) : 0;
    }

    /// <summary>The age in years, 0 at the birth to 3 at the joining. The child model has none for an infant.</summary>
    public double Age(Child child, double now) => JoiningAge * Progress(child, now);

    /// <summary>The age it is drawn at now, in the steps of every child's drawn age, and never the joining's own: while a joining waits it stands at the
    /// last step before (V230 B 1 and 2). It is worked out from the days and never stored.
    /// Choice: as long as it is wrapped it is drawn as the newborn it was at its birth. V230 B lets it grow to a year in that time, but the hold and the cloth
    /// are the newborn's alone (V247 B and C): the cloth goes with the bones and would be half as long again after a week, with the carrier's hands where they were.</summary>
    internal double DrawnAge(Child child) => StepNow(child) == 1 ? 0 : Math.Min(ModelAge.Quantise(Age(child, world.Clock.Day)), JoiningAge - 1 / ModelAge.Steps);

    /// <summary>
    /// Where a changed length of growth or of Early Childhood changes the length of the carried days too, the progress is kept and only the
    /// rest runs at the new length (answer 98). While the race entry is missing nothing is reckoned (V98): growth has no length for the
    /// child then. True when the first day was moved; <paramref name="old"/> is the length before.
    /// </summary>
    private bool Reckon(Child child, double now, out double old)
    {
        old = child.InfantDaysInForce;
        if (child is not { Phase: Phase.Infant, InfantDay: not null } || world.Growth.RaceMissing(child)) return false;

        double length = world.Childhood.InfantDays(child);
        if (!(Math.Abs(length - old) > 0.000001)) return false;

        double p = Progress(child, now);
        (child.InfantDay, child.InfantDaysInForce) = (now - p * length, length);
        world.Touch();
        return true;
    }

    /// <summary>One infant at once: for <c>cok-growth-days</c>, which has changed the length of its growth (V97).</summary>
    internal void Reckon(Child child)
    {
        if (Reckon(child, world.Clock.Day, out double old)) TellLength(1, old, child.InfantDaysInForce);
    }

    /// <summary>One line for each pair of an old and a new length.
    /// Choice: the words, after those of the hold's line; the design gives none.</summary>
    private void TellLength(int count, double old, double length) =>
        world.Log($"infant length: {count} infants, {Days(old)} to {Days(length)} days, progress kept");

    // ---- the step --------------------------------------------------------------------------------------------------------------------------

    /// <summary>
    /// Before the other parts of Bloodlines' step. The lengths are reckoned in the first step after a load and whenever the settings are
    /// another object, for every living infant, loaded or not. One whose days are over joins; any other whose look record has lost its mark
    /// gets it back. Its age is drawn by <see cref="LookQueue"/>, like every child's.
    /// Choice: also when the races are other ones, as growth does for its own length: an infant whose race file was away is then reckoned as
    /// soon as it is back. The design names the load and the settings.
    /// </summary>
    internal void Step()
    {
        bool reckon = !ReferenceEquals(world.Settings, _settings) || !ReferenceEquals(world.Races, _races);
        (_settings, _races) = (world.Settings, world.Races);
        Joining.Rise();

        _infants.Clear();
        foreach (Child child in world.Children.Values)
        {
            if (child.Phase == Phase.Infant && world.People.Find(child.Lasting) is not { Dead: true }) _infants.Add(child.Lasting);
        }

        if (_infants.Count == 0) return;

        // In ascending order of lasting id, because a dictionary has no fixed order.
        _infants.Sort();
        if (reckon) ReckonAll();
        // The whole hour, as the look service takes it.
        bool hour = world.Clock.LastHour is not double last || Math.Floor(last) != Math.Floor(world.Clock.Hour);
        foreach (long lasting in _infants)
        {
            Child child = world.Children[lasting];
            try
            {
                if (Joining.Try(child)) continue;
            }
            catch (Exception e)
            {
                world.Failed("the joining of an infant", e);
            }

            try
            {
                PutBack(child);
                if (world.Growth.Engine?.Find(child.Lasting) is { IsNone: false } lying) Joining.Measure(lying);
                if (hour && !Drawable(child)) Turn(child);
            }
            catch (Exception e)
            {
                // One infant's error skips that infant for this step and nobody else.
                world.Failed("the mark of an infant", e);
            }
        }
    }

    private void ReckonAll()
    {
        List<(double Old, double New, int Count)>? changes = null;
        foreach (long lasting in _infants)
        {
            Child child = world.Children[lasting];
            if (!Reckon(child, world.Clock.Day, out double old)) continue;

            changes ??= [];
            int at = changes.FindIndex(c => c.Old == old && c.New == child.InfantDaysInForce);
            if (at < 0) changes.Add((old, child.InfantDaysInForce, 1));
            else changes[at] = (old, child.InfantDaysInForce, changes[at].Count + 1);
        }

        if (changes is null) return;

        foreach ((double old, double length, int count) in changes) TellLength(count, old, length);
    }

    /// <summary>
    /// After a save that was made without the mod the infant is a stand-in of the engine's, awake and without the key (design/state.md 8.1;
    /// design/look.md 3.11, "After a load"): it is drawn at its present age again, with the key, and the renewal knocks it out in the next step. One that
    /// is not in the world waits.
    /// Choice: what it wears and holds is left to it, unlike at its birth: the player had it as somebody of the squad and may have given it
    /// things. The design names the key alone.
    /// </summary>
    private void PutBack(Child child)
    {
        if (world.Growth.Engine is not { } engine || engine.Find(child.Lasting) is not { IsNone: false } id || engine.LookRecord(id) is not { } record || Bundle.IsOn(record)) return;

        // One that could not be written is tried again when the hour has turned, or it would be built and fail at every tick.
        long hour = (long)Math.Floor(world.Clock.Hour);
        if (_refused.TryGetValue(child.Lasting, out long tried) && tried == hour) return;

        // Choice: the words of the lines.
        if (Drawable(child) ? world.Looks.DrawInfant(child) : Mark(id, child))
        {
            world.Log($"infant taken up again: {Label(child.Lasting)}");
            return;
        }

        if (Drawable(child)) world.Log($"bundle not written: {Label(child.Lasting)}: its look was refused");
        _refused[child.Lasting] = hour;
    }

    /// <summary>
    /// An infant whose record was lost and made anew (<see cref="MakeAnew"/>) has no value of its own and no target: nothing can be worked out of it, so it
    /// is not drawn anew while it is carried, and its look stays the one it was last drawn with.
    /// Choice: V230 F leaves open what it gets; the look it has is the nearest to the child it was, and at its joining one is rolled for it, as before (V96).
    /// </summary>
    internal static bool Lost(Child child) => child.Phase == Phase.Infant && child.Rule.Count == 0 && child.Target.Count == 0;

    /// <summary>Whether the model can draw it: not one that is <see cref="Lost"/>, and not one that was given up and still waits for its joining (<see cref="LastResort"/>),
    /// which has no targets until then. Those get the mark alone, or nothing would keep them asleep.</summary>
    private static bool Drawable(Child child) => child.Target.Count > 0;

    /// <summary>The mark of the present step for one that is not <see cref="Drawable"/>; of every other the mark is one number of its look.</summary>
    private void Turn(Child child)
    {
        if (world.Growth.Engine is not { } engine || engine.Find(child.Lasting) is not { IsNone: false } id || engine.LookRecord(id) is not { } record || !Bundle.IsOn(record)) return;

        float now = record.Floats[Bundle.Key];
        if (now != StepNow(child) && Mark(id, child)) TellStep(child, now, StepNow(child));
    }

    /// <summary>The step of the carried days it is in now.</summary>
    internal int StepNow(Child child) => Bundle.StepAt(Progress(child, world.Clock.Day));

    /// <summary>
    /// Whether its eyes are closed now (V247 D): the newborn's always; an older one's whenever it lies on the ground or in a bed, and at night in arms too.
    /// </summary>
    internal bool EyesClosed(Child child)
    {
        if (StepNow(child) == 1) return true;

        double hour = world.Clock.Hour % 24;
        return hour is < NightEnds or >= NightBegins || world.Growth.Engine?.Find(child.Lasting) is not { IsNone: false } id || world.InfantEngine?.InArms(id) != true;
    }

    private const double NightBegins = 20, NightEnds = 6;

    /// <summary>Choice: a line, and its words; the design gives none.</summary>
    internal void TellStep(Child child, float before, float now) =>
        world.Log(string.Create(CultureInfo.InvariantCulture, $"bundle: {Label(child.Lasting)} step {before} -> {now}"));

    /// <summary>The mark alone, with the present step. False, with a line, when the look could not be written; nothing is changed then.</summary>
    private bool Mark(CharacterId id, Child child)
    {
        int step = StepNow(child);
        if (Write(id, record => record.Floats[Bundle.Key] = step, out string? refused)) return true;

        // Choice: the words of the line.
        world.Log($"bundle not written: {Label(child.Lasting)}: {refused}");
        return false;
    }

    /// <summary>An edit outside the look queue, which then applies nothing in this tick. What the look has beside its record stays (V103).</summary>
    internal bool Write(CharacterId id, Action<FcsRecord> edit, out string? refused)
    {
        refused = "there is no look side";
        LookSide side = LookSides.Of(world.Growth.Engine?.LookRecord(id)) ?? LookSide.Empty;
        if (world.LookEngine?.Write(id, edit, side, out refused) is null) return false;

        world.Looks.WroteOutside();
        return true;
    }

    // ---- kept unconscious (d) --------------------------------------------------------------------------------------------------------------

    /// <summary>Everybody whose look record had the bundle key when <see cref="KeepOut"/> last looked: at the beginning of this step.</summary>
    internal IReadOnlyList<CharacterId> Bundled => _bundled;

    /// <summary>
    /// The knock-out of every infant is given again when little of it is left, in every step. It goes by the bundle key and not by the
    /// mod's own records, so it also runs while the mod is suspended for a save, whoever the infant belongs to: it never wakes before its time.
    /// The engine gives a dead one none.
    /// </summary>
    internal void KeepOut()
    {
        if (world.InfantEngine is not { } engine) return;

        _bundled.Clear();
        engine.Bundled(_bundled);
        foreach (CharacterId id in _bundled)
        {
            if (engine.KnockedOutFor(id) < RenewBelow) engine.KnockOut(id, Knockout);
        }
    }

    // ---- an infant without a record --------------------------------------------------------------------------------------------------------

    /// <summary>Whether a character without a <see cref="Child"/> is an infant all the same: its look record has the key, or it stands alone in
    /// a squad of the player's that the player does not lead (4.2).</summary>
    internal bool Is(CharacterId id) => HasKey(id) || world.InfantEngine?.AloneUnled(id) == true;

    internal bool HasKey(CharacterId id) => Bundle.IsOn(world.Growth.Engine?.LookRecord(id));

    /// <summary>The step whose model is drawn for one of <see cref="Bundled"/>, by its look record alone; the first for one that is gone since.</summary>
    internal Func<CharacterId, int> Drawn => field ??= id => world.Growth.Engine?.LookRecord(id) is { } record && Bundle.IsOn(record) ? Bundle.Drawn(record) : 1;

    /// <summary>
    /// Step 5b of <c>Ready</c> (design/state.md 4.2; V78 d, V99): every living infant whose record is lost, after <c>cok-state restart</c> or in an
    /// imported world without the mod's data. It stands before the import.
    /// Choice: one that is not the player's too, since it can leave with a parent; one that is out of the loaded world then gets its record when it
    /// comes back (<see cref="NpcChildren"/>). design/state.md names the player's faction, design/childhood.md 4.12 d nobody.
    /// </summary>
    internal void Ready()
    {
        _refused.Clear();
        Joining.Ready();
        if (world.Growth.Engine is not { } engine || world.InfantEngine is not { } infants) return;

        var here = new List<CharacterId>();
        infants.Bundled(here);
        foreach (CharacterId id in here)
        {
            // A throw for one must not suspend the mod.
            world.Guard("an infant without its record", () =>
            {
                if (engine.Body(id) is { Dead: false } body && !(body.Lasting is long known && world.Children.ContainsKey(known))) MakeAnew(engine, id, body);
            });
        }
    }

    // ---- one that is not the player's --------------------------------------------------------------------------------------------------------

    /// <summary>
    /// After every load and once a game day, on the daily pass of those who left (<see cref="KeepOutside.OnPass"/>; V200, point 4 f; V210, point 6):
    /// an infant that is not the player's and that the game keeps no more is gone for good. The family tree is told that it is dead, in the next
    /// step and by the way of the player's own whose body is gone, so that its clock stops and nobody lists it as away.
    /// </summary>
    internal void LookForGone()
    {
        long[] away = [.. world.Children.Values.Where(child => child.Phase == Phase.Infant && !world.People.WithPlayer(PersonId.Of(child.Lasting))).Select(static child => child.Lasting).Order()];

        // The game's answer is a walk through everything it keeps, so it is asked only when there is somebody to ask for.
        if (away.Length == 0 || world.NpcEngine?.KeptIds() is not { } kept) return;

        foreach (long lasting in away)
        {
            if (kept.Contains(lasting)) continue;

            // Choice: the words of the line, after the one for a former child.
            world.Log($"infant gone: {Label(lasting)}");
            world.QueueRemoved(lasting, dead: true);
        }
    }

    /// <summary>
    /// The record of an infant that has lost it: its age is the start of the step its mark shows, and it is rested. Its name and what it was drawn
    /// from are gone: rule values, targets and skin state it gets at the joining, from the look rolled for it then (V96).
    /// </summary>
    internal void MakeAnew(IGrowthWorld engine, CharacterId id, in GrowthBody body)
    {
        // Afresh nobody is in the family tree either, and without a person its death would not be told of.
        world.People.Touch(id);
        var child = new Child(engine.Lasting(id)) { Phase = Phase.Infant, TemplateId = body.TemplateId, RaceKey = body.RaceId, Female = body.Female, InfantRest = Childhood.RestNeed };
        double share = Bundle.StartOf(engine.LookRecord(id)!), days = world.Childhood.InfantDays(child);
        (child.InfantDay, child.InfantDaysInForce) = (world.Clock.Day - share * days, days);
        world.Children.Add(child.Lasting, child);
        world.Touch();

        // Choice: the words of the line.
        world.Log(string.Create(CultureInfo.InvariantCulture, $"infant made anew: {Label(child.Lasting)} p={share:0.###} length={Days(days)}"));
    }

    /// <summary>
    /// The net's last resort, for an infant whose beginning failed twice (4.2): it joins at once with what there is, the look it was rolled with
    /// and the name of its birth. It inherits nothing.
    /// Choice: its record is that of an infant until the joining is done, so that one which has to wait, because a stranger holds it or its
    /// look is refused, is kept asleep and tried again by the same step as any other. A load in between makes it an infant like any other.
    /// </summary>
    /// <param name="facts">Those of its birth; null when nothing is known of it, and then no free screen is due for it.</param>
    internal void LastResort(CharacterId id, in GrowthBody body, BirthFacts? facts, string why)
    {
        IGrowthWorld engine = world.Growth.Engine!;
        world.People.Touch(id);
        var child = new Child(engine.Lasting(id)) { Phase = Phase.Infant, TemplateId = body.TemplateId, RaceKey = body.RaceId, Female = body.Female, InfantRest = Childhood.RestNeed };
        (child.InfantDay, child.InfantDaysInForce) = (facts?.BornDay ?? world.Clock.Day, world.Childhood.InfantDays(child));
        // Its numbers are its own: with them it is no <see cref="Lost"/> one, and the look stays.
        foreach ((string name, float value) in engine.LookRecord(id) is { } record ? Childhood.LookOf(record).Floats : []) child.Rule[name] = value;
        child.InfantName = facts?.KeptName;

        world.Children.Add(child.Lasting, child);
        world.Touch();
        world.Log($"infant given up: {Label(child.Lasting)}: {why}; it joins now");
        world.Guard("the joining of an infant", () => Joining.Now(child, nameDue: facts is not null));
    }

    /// <summary><c>cok-infant-age</c>: it was born that many days earlier. The reason it could not, or null.</summary>
    internal string? CommandAge(Child? child, double days)
    {
        if (child is not { Phase: Phase.Infant, InfantDay: double born }) return Joining.NoInfant;

        child.InfantDay = born - days;
        world.Looks.ProgressChanged(child.Lasting);
        world.Touch();
        return null;
    }

    // ----------------------------------------------------------------------------------------------------------------------------------------

    /// <summary>The line of a birth that has made an infant.</summary>
    internal void Tell(Child child)
    {
        world.Log($"infant: {Label(child.Lasting)} length={Days(child.InfantDaysInForce)}");
        if (_firstTold) return;

        _firstTold = true;
        world.Log($"first infant: {world.NameOf(child.Lasting)}");
    }

    /// <summary>What steers the next step here and is not in the save: which bundles were refused, and at what hour.</summary>
    internal void AddTo(ref StateHasher hasher)
    {
        hasher.Add(_refused.Count);
        foreach ((long lasting, long hour) in _refused)
        {
            hasher.Add(lasting);
            hasher.Add(hour);
        }

        Joining.AddTo(ref hasher);
    }

    internal string Label(long lasting) => $"{world.NameOf(lasting)} #{unchecked((ulong)lasting)}";

    private static string Days(double days) => days.ToString("0.####", CultureInfo.InvariantCulture);
}
