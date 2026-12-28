using System.Globalization;
using Meitou.Simulation;

namespace MeitouChildrenOfKenshi;

/// <summary>Where a consideration ended: the rows of design/growth.md 3.2. R9 means the character was tagged.</summary>
public enum GrowthRow
{
    R1, R2, R2b, R2c, R3, R4, R4b, R5, R6, R7, R8, R9,
}

/// <summary>
/// Children of Kenshi's growth as a rule module (design/growth.md), reached as <c>CokWorld.Growth</c>. This file is unit 4: which
/// character becomes a growing child (<see cref="Consider"/>, rows R1 to R9), the estimate of its place in growth, the tagging and
/// the target rolls (3.2 to 3.4). Everything it reads of a character comes through <see cref="IGrowthWorld"/>, so the same code
/// runs without a game.
/// </summary>
public sealed partial class Growth(CokWorld world)
{
    /// <summary>Row R2c: nothing of growth touches a character for this many ticks after it joined a player's squad.</summary>
    public const int JoinTicks = 10;

    /// <summary>The slow sweep of the player's characters (3.2): 300 ticks are 10 s of game time.</summary>
    public const int SweepTicks = 300;

    /// <summary>An estimate from here on means "grown" (row R8).</summary>
    public const double GrownAt = 0.999;

    // In memory only (2.1). The queue of characters to consider, in the order they were told; the tick each joined at.
    private readonly List<CharacterId> _queue = [];
    private readonly HashSet<CharacterId> _queued = [];
    private readonly Dictionary<CharacterId, long> _joined = [];
    private readonly HashSet<string> _once = new(StringComparer.Ordinal);
    private readonly List<CharacterId> _scratch = [];
    private bool _firstTold;

    /// <summary>Set once by the system; null without a game, and growth then does nothing.</summary>
    public IGrowthWorld? Engine { get; set; }

    /// <summary>The characters that wait to be considered, in their order. The net for newborns that no birth reported walks it before
    /// growth does (design/childhood.md 4.2).</summary>
    internal IReadOnlyList<CharacterId> Queued => _queue;

    /// <summary>How many characters wait to be considered.</summary>
    public int QueueCount => _queue.Count;

    // ---- what tracking tells growth (3.2): observers may not change the world, so these only note --------------------------------

    /// <summary>A character to consider: it was loaded, it joined, the world became ready, or the sweep met it.</summary>
    public void Queue(CharacterId id)
    {
        // A suspended world steps nobody, and a world that was never told ready queues nothing (decision V73 a 5).
        if (!world.ReadyTold || world.Suspended is not null || id.IsNone) return;

        if (_queued.Add(id)) _queue.Add(id);
    }

    /// <summary>A character joined a player's squad at this tick (the engine's <c>RecruitChange.Tick</c>). The tick is kept in
    /// memory only: a character that joined before a load is no longer held back.</summary>
    public void Joined(CharacterId id, long tick)
    {
        if (!world.ReadyTold || world.Suspended is not null || id.IsNone) return;

        _joined[id] = tick;
        Queue(id);
    }

    /// <summary>The character joined a player's squad less than ten ticks ago (row R2c; 3.3, 3.9). The look asks it too.</summary>
    public bool JustJoined(CharacterId id) =>
        _joined.Count > 0 && Engine is { } engine && _joined.TryGetValue(id, out long tick) && engine.Tick - tick < JoinTicks;

    /// <summary>The character is in the queue of <see cref="Consider"/> (3.9): a start child is tagged before it is linked.</summary>
    public bool Waiting(long lasting) =>
        _queue.Count > 0 && Engine?.Find(lasting) is { IsNone: false } id && _queued.Contains(id);

    /// <summary>
    /// The override for a character template (2.2): the player's own list first and whole, else the race files'. Until the list file
    /// is read (interface unit 2) the snapshot's list is empty, so the race files answer alone.
    /// </summary>
    public GrowthOverride? OverrideOf(string templateId) =>
        world.Settings.GrowthPace.TryGetValue(templateId, out GrowthOverride? own) ? own : world.Races.Override(templateId);

    // ---- the clock of one child (3.3) --------------------------------------------------------------------------------------------

    /// <summary>The length of this child's growth in days, by the first rule that applies. While its race entry is missing it is
    /// the length last reckoned with.</summary>
    public double EffectiveDays(Child child)
    {
        if (child.GrowthDaysOverride is > 0) return child.GrowthDaysOverride.Value;
        if (world.Races.ByChildRace(child.RaceKey) is not { } entry) return child.DaysInForce;

        double days = world.Settings.GrowthDays * entry.Growth.GrowthScale;
        if (OverrideOf(child.TemplateId) is { Multiplier: > 0 } pace) days *= pace.Multiplier.Value;

        // Choice: a length above the largest number is that number. The design gives a pace no upper limit, and an infinite length
        // would end the growth at once, with sliders that are no numbers, where a larger pace has to make it longer.
        return Math.Min(days, double.MaxValue);
    }

    /// <summary>The day one child's growth reads. A day is a day for every child of the player's; a met child of the world has its
    /// own while it is away (design/npc.md 4.9), and every place that reads the day for one child reads it here.</summary>
    public double DayFor(Child child) => world.NpcChildren.DayFor(child);

    // ---- considering (3.2) -------------------------------------------------------------------------------------------------------

    /// <summary>
    /// The one entry for a character that is not yet a growing child: it runs the rows R1 to R9 and returns the row that ended it.
    /// A character stopped by R2b, R2c or R3 stays queued and is met again in the next step. Serial step only.
    /// </summary>
    public GrowthRow Consider(CharacterId id)
    {
        if (Engine is not { } engine) return GrowthRow.R1;

        GrowthRow row = Run(engine, id, act: true, out bool stays);
        if (stays) Queue(id);
        return row;
    }

    /// <summary>The row at which <see cref="Consider"/> would end now, without writing anything: for <c>cok-growth</c>.</summary>
    public GrowthRow WouldEndAt(CharacterId id) => Engine is { } engine ? Run(engine, id, act: false, out _) : GrowthRow.R1;

    /// <summary>The rows, in their order. Without <paramref name="act"/> nothing is written and no lasting id is given.</summary>
    private GrowthRow Run(IGrowthWorld engine, CharacterId id, bool act, out bool stays)
    {
        stays = false;
        if (engine.Body(id) is not { Dead: false, Humanoid: true } body) return GrowthRow.R1;
        if (!body.Player) return GrowthRow.R2;

        Child? child = null;
        Genes? genes = null;
        if (body.Lasting is long known)
        {
            world.Children.TryGetValue(known, out child);
            world.Genes.TryGetValue(known, out genes);
        }

        RaceRegistry races = world.Races;
        if (child is null && genes is null)
        {
            // An infant without its record is childhood's, which has made one by now or has given it up (V78 c 11, d).
            if (body.Look?.ContainsKey(Bundle.Key) == true) return GrowthRow.R2b;

            if (races.ByNewbornTemplate(body.TemplateId) is not null && !world.Childhood.Offered(body.Lasting))
            {
                stays = true;
                return GrowthRow.R2b;
            }
        }

        if (JustJoined(id))
        {
            stays = true;
            return GrowthRow.R2c;
        }

        if (body.InCreation)
        {
            stays = true;
            return GrowthRow.R3;
        }

        // The template the override is asked for: the one kept at first sight, which finds it without the character being loaded.
        string template = child is { TemplateId.Length: > 0 } ? child.TemplateId : body.TemplateId;
        if (child is not null)
        {
            if (child.Has(ChildFlags.GrowthOff) || child.Phase is Phase.Held or Phase.Infant) return GrowthRow.R4;

            if (child.Phase == Phase.Grown)
            {
                bool full = OverrideOf(template) is { Full: true };

                // The player wrote a line "full" for a child that arrived grown from Kenshi (V74).
                if (act && full && child.GrownBy == GrownBy.KenshiMark)
                {
                    child.GrownBy = GrownBy.Mark;
                    world.Touch();
                }

                // A child whose mark "full" has gone grows on from where it stands (answer 193): it goes on to R5 with the Child
                // it has. Every other grown child is the retry's.
                if (!(child.GrownBy == GrownBy.Mark && !full && body.RaceId == child.RaceKey))
                {
                    if (act) GrownFound(engine, child, body);
                    return GrowthRow.R4;
                }
            }
            else if (child.GrowthBornDay is not null)
            {
                if (act)
                {
                    // Another race than the one it grows in: due at once, and the update finds the mismatch in this step. A
                    // child that was away, dead or not the player's when it was due is worked out again.
                    if (body.RaceId != child.RaceKey) DueAt(child, double.NegativeInfinity);
                    else if (!_nextDue.TryGetValue(child.Lasting, out double due) || double.IsPositiveInfinity(due)) DueAt(child, DueFrom(child));
                }

                return GrowthRow.R4;
            }
        }
        else if (genes is not null)
        {
            // R4b: a grown character that something turned back into a child race is changed again, as the original's mature
            // pass would. It gets no GrownBy, and its body is finished: no targets are ever rolled for it.
            if (act && races.ByChildRace(body.RaceId) is not null)
            {
                GrownFound(engine, FromGenes(genes, body), body);
            }

            return GrowthRow.R4b;
        }

        if (races.ByChildRace(body.RaceId) is not { } entry) return GrowthRow.R5;

        if (OverrideOf(template) is { Full: true })
        {
            // R6: it stays a child while the override stands, not tagged and not swapped.
            if (act)
            {
                child ??= Make(engine.Lasting(id), body);
                MarkFull(child, body);
            }

            return GrowthRow.R6;
        }

        // R7. Choice: the copy of the look record's numbers is made on the side and written only when the row goes on, because
        // "Stop means nothing is written" and this row can stop.
        Dictionary<string, float> rule = Merged(child, body);
        if (Estimate(entry.Growth, rule, body.Female) is not double t0)
        {
            if (act) Unread(body);
            return GrowthRow.R7;
        }

        if (!act) return t0 >= GrownAt ? GrowthRow.R8 : GrowthRow.R9;

        if (child is null)
        {
            child = MakeSeen(id, engine.Lasting(id), body);
        }

        foreach ((string name, float value) in rule) child.Rule.TryAdd(name, value);
        if (t0 >= GrownAt)
        {
            (child.RaceKey, child.Female) = (body.RaceId, body.Female);
            GrownAtFirstSight(engine, child, body, entry);
            return GrowthRow.R8;
        }

        // One that had its record before and has not all its targets: a mark kept it a child until now, or it was released and not tagged yet. What it was
        // drawn with as a child of the world is not rolled anew (V217).
        StrangerMarks.GiveOpen(body.Look, child);
        Tag(engine, child, body, entry, t0);
        return GrowthRow.R9;
    }

    /// <summary>A new <see cref="Child"/> for a character, with what is kept at first sight.</summary>
    private Child Make(long lasting, GrowthBody body)
    {
        var child = new Child(lasting) { TemplateId = body.TemplateId, Female = body.Female, RaceKey = body.RaceId };
        world.Children.Add(lasting, child);
        TakeChosenHair(body.Id, child);
        world.Touch();
        return child;
    }

    /// <summary>As <see cref="Make"/>, for a child that was drawn before it had a record, as a child of the world or in the creation: it grows towards the same
    /// adult and keeps its freckles (answer 217).</summary>
    private Child MakeSeen(CharacterId id, long lasting, GrowthBody body)
    {
        Child child = Make(lasting, body);
        if (!StrangerMarks.Give(body.Look, child)) TakePreviewed(id, child);
        return child;
    }

    /// <summary>The record of a newborn that no birth reported (design/childhood.md 4.2), held and marked for the newborn values, with the rule
    /// values of its look.
    /// Choice: the targets and freckles it was drawn with as a child of the world, or shown with in creation, it keeps as at a tagging (answer
    /// 217); design/childhood.md 4.2 has them rolled and names no exception.</summary>
    internal Child MakeNewborn(IGrowthWorld engine, CharacterId id, GrowthBody body)
    {
        Dictionary<string, float> rule = Merged(null, body);
        Child child = Make(engine.Lasting(id), body);
        child.Phase = Phase.Held;
        child.Set(ChildFlags.Preset, true);
        foreach ((string name, float value) in rule) child.Rule[name] = value;
        if (!StrangerMarks.Give(body.Look, child)) TakePreviewed(id, child);
        return child;
    }

    /// <summary>Row R4b: the grown <see cref="Child"/> of a character that has <see cref="Genes"/>, with their targets, skin state and
    /// grown eye.</summary>
    private Child FromGenes(Genes genes, GrowthBody body)
    {
        Child child = Make(genes.Lasting, body);
        child.Phase = Phase.Grown;
        foreach ((string name, float value) in genes.Targets) child.Target[name] = value;
        (child.Freckles, child.Pattern, child.BeardShift) = (genes.Freckles, genes.Pattern, genes.BeardShift);
        child.GrownEye = genes.GrownEye;
        return child;
    }

    /// <summary>Row R6, also where a child goes "as in R6" (the mismatch, <c>Begin</c>): grown by its mark, with sex and race
    /// written so that both are known when it is finished (V74).</summary>
    private void MarkFull(Child child, GrowthBody body)
    {
        (child.Phase, child.GrownBy, child.Female, child.RaceKey) = (Phase.Grown, GrownBy.Mark, body.Female, body.RaceId);
        _nextDue.Remove(child.Lasting);
        world.Touch();
        world.Log($"growth: full override {body.Name}");
    }

    /// <summary>Row R7 without an estimate. Choice: the text of the line; 3.2 says "log once per race that no slider could be read".</summary>
    private void Unread(GrowthBody body) =>
        LogOnce("unread|" + body.RaceId, $"growth: no slider of race {body.RaceId} could be read for {body.Name}; not tagged");

    /// <summary>The child's rule values with every number of the look record that they do not hold yet, the originals' own keys
    /// left out (2.1, row R7). Of a look that was drawn as a child of the world's they are the numbers from before the drawing, for a
    /// child the import has just made too (npc.md 4.3, step 3).</summary>
    private static Dictionary<string, float> Merged(Child? child, GrowthBody body)
    {
        var own = new Dictionary<string, float>(StringComparer.Ordinal);
        if (body.Look is not null)
        {
            foreach ((string name, float value) in body.Look)
            {
                if (!LegacyKeys.IsLegacy(name)) own[name] = value;
            }

            StrangerMarks.Undo(body.Look, own);
        }

        if (child is null) return own;

        Dictionary<string, float> rule = new(child.Rule, StringComparer.Ordinal);
        foreach ((string name, float value) in own) rule.TryAdd(name, value);
        return rule;
    }

    /// <summary>
    /// The share of growth a body stands at (3.2): over the entry's sliders that apply to the sex, have a value, move at all and do
    /// not look unset, the plain mean of where each stands on its curve. Goals play no part. Null: no such slider.
    /// </summary>
    public static double? Estimate(GrowthEntry entry, IReadOnlyDictionary<string, float> rule, bool female)
    {
        bool faceUnset = GrowthMath.FaceUnset(entry, rule, female);
        double sum = 0;
        int count = 0;
        foreach (GrowthSlider slider in entry.Sliders)
        {
            if (!GrowthMath.Applies(slider, female) || !rule.TryGetValue(slider.Name, out float current) || slider.To == slider.From
                || GrowthMath.LooksUnset(slider, current, faceUnset)) continue;

            sum += GrowthMath.Inverse(slider.Curve, GrowthMath.Clamp01((current - slider.From) / (slider.To - slider.From)));
            count++;
        }

        return count == 0 ? null : sum / count;
    }

    // ---- tagging (3.2) and the target rolls (3.4) --------------------------------------------------------------------------------

    /// <summary>
    /// The child enters growth at the share <paramref name="t0"/>: its birth day is set back by that share, missing targets are
    /// rolled, and the start values are chosen so that the update at <paramref name="t0"/> gives back the values it has. The first
    /// full update runs in the same step.
    /// </summary>
    private void Tag(IGrowthWorld engine, Child child, GrowthBody body, RaceEntry entry, double t0)
    {
        GrowthEntry growth = entry.Growth;
        (child.RaceKey, child.Female, child.Phase, child.GrownBy) = (entry.ChildRaceId, body.Female, Phase.Growing, GrownBy.None);
        double days = EffectiveDays(child);
        child.GrowthBornDay = GrowthMath.BornDay(DayFor(child), t0, days);
        child.DaysInForce = days;
        child.LastGrowthDay = null;

        RollTargets(child, growth, seed: null);

        RollSkin(engine, child, body);

        bool faceUnset = GrowthMath.FaceUnset(growth, child.Rule, child.Female);
        foreach (GrowthSlider slider in growth.Sliders)
        {
            if (!GrowthMath.Applies(slider, child.Female)) continue;

            // A value that is missing or looks unset is taken as the one expected at t0, with the entry's end and not the target.
            double c0 = GrowthMath.Curve(slider.Curve, t0), current = slider.From + (slider.To - slider.From) * c0;
            if (!child.Rule.TryGetValue(slider.Name, out float value))
                LogOnce($"slider|{child.RaceKey}|{slider.Name}", $"growth: {body.Name} has no value for slider {slider.Name}");
            else if (!GrowthMath.LooksUnset(slider, value, faceUnset))
                current = value;

            child.Start[slider.Name] = (float)GrowthMath.StartFor(current, child.Target[slider.Name], c0);
        }

        world.Touch();
        world.Log(string.Create(CultureInfo.InvariantCulture, $"growth: tagged {body.Name} race={child.RaceKey} t0={t0:F3} days={days:F1}"));
        if (!_firstTold)
        {
            // Choice: what the line says after its name; section 8 gives "first growth: ...".
            _firstTold = true;
            world.Log($"first growth: {body.Name}");
        }

        world.Events.RaiseTagged(child);
        Update(engine, child, body);
    }

    /// <summary>
    /// The adult targets of every applying slider that has none (3.4), round the inherited goal where there is one, else round the
    /// race's end value. Sliders of one group share one roll. A child that was never rolled, or is to be rolled anew, first gets
    /// the arguments of this roll: its own id, and an index that no earlier roll of it had.
    /// </summary>
    /// <param name="seed">The pregnancy's number at a birth; null otherwise, and the draw is made with the number of the load.</param>
    /// <param name="dice">Other dice than the world's, for a child that is only shown (<see cref="Previewed"/>).</param>
    private void RollTargets(Child child, GrowthEntry entry, ulong? seed, Dice? dice = null)
    {
        if (child.RollKind is null)
        {
            child.RollKind = DrawKind.TargetRoll;
            child.RollEntity = child.Lasting;
            child.RollIndex = Math.Max((long)Math.Floor(world.Clock.Hour), child.RollIndex + 1);
        }

        var key = new DrawKey(seed, child.RollEntity, child.RollIndex);
        DrawKind kind = child.RollKind.Value;
        Dictionary<string, double>? rolled = null;
        foreach (GrowthSlider slider in entry.Sliders)
        {
            if (!GrowthMath.Applies(slider, child.Female) || child.Target.ContainsKey(slider.Name)) continue;

            bool hasGoal = child.Goal.TryGetValue(slider.Name, out float goal);
            double centre = hasGoal ? goal : slider.To;
            double? range = slider.RandomRange ?? entry.RandomRange;
            if (range is not > 0)
            {
                // No spread: the centre is the target, and no number is drawn.
                child.Target[slider.Name] = (float)centre;
                continue;
            }

            string rollKey = slider.Group ?? $"slider:{slider.Name}:{SexText(slider.Sex)}";
            rolled ??= new Dictionary<string, double>(StringComparer.Ordinal);
            if (!rolled.TryGetValue(rollKey, out double roll))
            {
                // Two draws, in this order.
                int h = Dice.NameHash(rollKey);
                double first = (dice ?? world.Dice).Next(key, kind, 2 * h);
                double second = (dice ?? world.Dice).Next(key, kind, 2 * h + 1);
                rolled[rollKey] = roll = GrowthMath.Roll(first, second);
            }

            child.Target[slider.Name] = (float)GrowthMath.Target(centre, range.Value, hasGoal, roll);
        }

        if (dice is null) world.Touch();
    }

    /// <summary>The sex of a slider as its roll key writes it (3.4, step 4).</summary>
    private static string SexText(SliderSex sex) => sex switch
    {
        SliderSex.Female => "female",
        SliderSex.Male => "male",
        _ => "both",
    };

    private void LogOnce(string key, string line)
    {
        if (_once.Add(key)) world.Log(line);
    }
}
