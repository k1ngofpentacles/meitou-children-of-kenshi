using System.Globalization;
using Meitou.Data.Gameplay.Bodies;
using Meitou.Simulation;
using Meitou.Simulation.Bodies;

namespace MeitouChildrenOfKenshi;

/// <summary>
/// Early Childhood, the hold (design/childhood.md 4.2): a newborn stands at its race's newborn values, moves over
/// <c>HoldDays</c> days to its landing while its seven lowered stats come back, and is then released into growth. The look and growth
/// read its length and progress. The net for newborns that no birth reported, at the end of 4.2, is <see cref="Childhood"/>'s.
/// </summary>
public sealed class Hold(CokWorld world)
{
    /// <summary>The <c>Height</c> at which a child is released before its time, where its race names none (the original's
    /// <c>heightFailsafe</c>).</summary>
    public const double DefaultHeightLimit = 85;

    /// <summary>What every command that writes a child's phase or look answers for an infant (decision V78 l).</summary>
    public const string InfantError = "an infant; cok-join first";

    // In memory only. A load makes a new world and a new Hold, whose first step looks at every held child whatever the hour, and
    // reckons its length. cok-state restart keeps this one, and leaves no held child.
    private bool _first = true;
    private bool _reckonDue;
    private SettingsSnapshot? _settings;
    private bool _firstHoldTold;
    private bool _firstTold;

    /// <summary>The length of this child's Early Childhood in days: its own when a test set one, else the setting.</summary>
    public double Length(Child child) => child.HoldDaysOverride ?? world.Settings.HoldDays;

    /// <summary>The share of the hold that has passed at day <paramref name="now"/>, 0 to 1, by the length the birth day was last
    /// reckoned with, or the present length when none was.
    /// Choice: a child without a day of the hold's beginning stands at 0; 4.2 gives the formula and not this case.</summary>
    public double Progress(Child child, double now)
    {
        double days = child.HoldDaysInForce != 0 ? child.HoldDaysInForce : Length(child);
        return child.HoldBornDay is double born ? GrowthMath.Clamp01((now - born) / days) : 0;
    }

    // ---- the length changes (answer 98) --------------------------------------------------------------------------------------------

    /// <summary>
    /// The next step reckons every held child. For a child whose hold came by an import in play, which leaves its length at 0.
    /// Choice: 4.2 reckons after a load and with new settings only; a child that joins later with a hold from Kenshi would then have
    /// no length in force when the setting changes, and its progress would jump.
    /// </summary>
    internal void ReckonNext() => _reckonDue = true;

    /// <summary>
    /// A changed length keeps the progress: the hold's first day is moved, so that only the rest of the hold runs at the new length.
    /// A hold that was never reckoned takes the present length as the one it has run by. True when the first day was moved;
    /// <paramref name="old"/> is the length before.
    /// </summary>
    private bool Reckon(Child child, double now, out double old)
    {
        old = child.HoldDaysInForce;
        if (child.HoldBornDay is null) return false;

        double length = Length(child);
        if (old == 0)
        {
            child.HoldDaysInForce = length;
            world.Touch();
            return false;
        }

        if (!(Math.Abs(length - old) > 0.000001)) return false;

        double p = Progress(child, now);
        (child.HoldBornDay, child.HoldDaysInForce) = (now - p * length, length);
        world.Touch();
        return true;
    }

    /// <summary>Every living held child, loaded or not, in ascending order of lasting id; one line for each pair of an old and a new
    /// length.</summary>
    private void ReckonAll(double now)
    {
        List<(double Old, double New, int Count)>? changes = null;
        foreach (long lasting in HeldChildren())
        {
            Child child = world.Children[lasting];
            if (world.People.Find(lasting) is { Dead: true } || !Reckon(child, now, out double old)) continue;

            changes ??= [];
            int at = changes.FindIndex(c => c.Old == old && c.New == child.HoldDaysInForce);
            if (at < 0) changes.Add((old, child.HoldDaysInForce, 1));
            else changes[at] = (old, child.HoldDaysInForce, changes[at].Count + 1);
        }

        if (changes is null) return;

        foreach ((double old, double length, int count) in changes) TellLength(count, old, length);
    }

    private void TellLength(int count, double old, double length) =>
        world.Log($"hold length: {count} children, {Days(old)} to {Days(length)} days, progress kept");

    /// <summary>The held children in a fixed order, which a dictionary does not have.</summary>
    private List<long> HeldChildren()
    {
        var held = new List<long>();
        foreach (Child child in world.Children.Values)
        {
            if (child.Phase == Phase.Held) held.Add(child.Lasting);
        }

        held.Sort();
        return held;
    }

    // ---- the beginning -------------------------------------------------------------------------------------------------------------

    /// <summary>
    /// Early Childhood begins at the day <paramref name="now"/>. A child with <see cref="ChildFlags.Preset"/> gets its race's newborn
    /// values and the lowered stats; without that mark, as after <c>cok-hold</c>, the hold only stops growth. Refused, with a line, for
    /// one that is not in a child race, is growing, grown or held already, or has genes; an infant is taken only from its joining.
    /// False when it was refused, and nothing is changed then.
    /// </summary>
    /// <param name="joining">The call comes from the joining of an infant (4.12 i).</param>
    public bool Begin(Child child, double now, bool joining = false)
    {
        GrowthBody? body = BodyOf(child);
        string? reason = WhyNot(child, body, joining) ?? (child.Phase == Phase.Growing ? "it is growing" : null);     // 1
        if (reason is not null)
        {
            // Choice: the words of this line; 4.2 says "refuse, with a log line".
            world.Log($"no hold: {Label(child)}: {reason}");
            return false;
        }

        RaceEntry race = world.Races.ByChildRace(body!.Value.RaceId)!;
        (child.Phase, child.HoldBornDay, child.HoldDaysInForce) = (Phase.Held, now, Length(child));                   // 2
        (child.LastHoldDay, child.HoldStatMult, child.ReleaseDay, child.FollowStartProgress, child.LastFollowDay) = (null, null, null, null, null);
        child.FollowFrom.Clear();
        child.Set(ChildFlags.FollowFinal, false);

        int written = 0;                                                                                              // 3
        if (child.Has(ChildFlags.Preset))
        {
            child.Model.PresetSeen = true;
            if (race.Preset is { } preset)
            {
                written = Write(child, preset, 0);
                SetStatMult(child, 0);
            }
        }

        world.Touch();
        world.Events.RaiseHeld(child);                                                                                // 4
        world.Log($"hold: {Label(child)} race={race.Key} preset={written} length={Days(child.HoldDaysInForce)}");
        if (!_firstHoldTold)
        {
            _firstHoldTold = true;
            world.Log($"first hold: {world.NameOf(child.Lasting)}");
        }

        return true;
    }

    /// <summary>Why no hold can begin for this child, its growth left aside, which <c>cok-hold</c> stops; null when one can.
    /// Choice: one that is not in the world is refused too, because its race cannot be read.</summary>
    private string? WhyNot(Child child, GrowthBody? body, bool joining)
    {
        if (body is not { } live) return "not in the world";
        if (world.Races.ByChildRace(live.RaceId) is null) return $"not in a child race: {live.RaceId}";
        if (world.Genes.ContainsKey(child.Lasting)) return "it has genes";

        return child.Phase switch
        {
            Phase.Infant when !joining => InfantError,
            Phase.Grown => "it is grown",
            Phase.Held when child.HoldBornDay is not null => "it is held already",
            _ => null,
        };
    }

    /// <summary>The value at the share <paramref name="p"/> of the hold, for every entry that applies to the child's sex; how many
    /// there were. Other names in <see cref="Child.Rule"/> are left alone.</summary>
    private static int Write(Child child, IReadOnlyList<PresetEntry> preset, double p)
    {
        int written = 0;
        foreach (PresetEntry entry in preset)
        {
            if (!PresetRule.Applies(entry, child.Female)) continue;

            double? goal = child.Goal.TryGetValue(entry.Name, out float aim) ? aim : null;
            child.Rule[entry.Name] = (float)PresetRule.Value(entry, p, goal);
            written++;
        }

        return written;
    }

    // ---- the hourly step -----------------------------------------------------------------------------------------------------------

    /// <summary>
    /// The hold's part of the serial step, after growth's and before the follow's. The lengths are reckoned first, in the first step
    /// after a load and whenever the settings are another object. Then, when the game hour is another than in the step before, in
    /// either direction, and in the first step after a load, every held child that is loaded and alive, and the player's or a former
    /// child of theirs (design/npc.md 4.7), is stepped, in ascending order of lasting id.
    /// Choice: not a former child while the setting "Children you have met grow up" is off: npc.md 4.8 has "A former child stops changing, as in the originals", and
    /// 4.7, which has its hold go on out there, does not name the setting. Its days run on, and what they bring comes in the first hour after the setting is on again.
    /// </summary>
    public void Step()
    {
        double now = world.Clock.Day;
        bool first = _first;
        if (_reckonDue || !ReferenceEquals(world.Settings, _settings))
        {
            (_first, _reckonDue, _settings) = (false, false, world.Settings);
            ReckonAll(now);
        }

        if (!first && world.Clock.LastHour is double last && Math.Floor(last) == Math.Floor(world.Clock.Hour)) return;
        if (world.Growth.Engine is not { } engine) return;

        foreach (long lasting in HeldChildren())
        {
            if (!world.Children.TryGetValue(lasting, out Child? child) || world.People.Find(lasting) is { Dead: true }) continue;

            try
            {
                // One born outside is still the player's in the tick of its birth, and nothing of home is told of it (design/conception.md 3.13).
                if (child.Has(ChildFlags.Leaving)) continue;

                CharacterId id = engine.Find(lasting);
                if (!id.IsNone && engine.Body(id) is { Dead: false } body && (body.Player || (child.Npc is { Former: true } && world.Settings.NpcChildren))) Step(child, now);
            }
            catch (Exception e)
            {
                // One child's error skips that child for this hour and nobody else.
                world.Failed("the hold of a child", e);
            }
        }
    }

    /// <summary>
    /// One held child: its newborn sliders and its stats stand where the share of the hold puts them, written once a day, more often
    /// in the last day; at the end of its time, or at the height limit, it is released. The values depend on the progress alone, so
    /// a clock set back takes them back.
    /// </summary>
    public void Step(Child child, double now)
    {
        if (child.HoldBornDay is null)                                                                      // 1
        {
            // An error stopped its beginning. Choice: the words of this line.
            (child.HoldBornDay, child.HoldDaysInForce) = (now, Length(child));
            world.Touch();
            world.Log($"hold without a first day: {Label(child)} is held from now");
        }

        double p = Progress(child, now);

        // Without the race file the clock, the return of the stats and the release go on, and the sliders stand still.
        RaceEntry? race = world.Races.ByChildRace(child.RaceKey);
        IReadOnlyList<PresetEntry>? preset = child.Has(ChildFlags.Preset) ? race?.Preset : null;
        if (p >= 1)                                                                                         // 2
        {
            if (preset is not null)
            {
                Write(child, preset, 1);
                world.Touch();
            }

            Release(child, now, "time");
            return;
        }

        double interval = child.HoldDaysOverride is not null ? 0.1 : Length(child) * (1 - p) <= 1 ? 0.25 : 1;     // 3
        if (child.LastHoldDay is not double last || now - last >= interval - 0.000001 || now < last)
        {
            child.LastHoldDay = now;
            world.Touch();
            if (preset is not null)
            {
                Write(child, preset, p);
                world.Looks.ProgressChanged(child.Lasting);
            }

            // Also without a preset when a reduction stands: the race file can go during a hold.
            if (preset is not null || child.HoldStatMult is not null) SetStatMult(child, p);
        }

        double limit = world.Host.HeightLimit ?? race?.HeightFailsafe ?? DefaultHeightLimit;                      // 4
        if (child.Rule.TryGetValue("Height", out float height) && height >= limit) Release(child, now, "height");
    }

    // ---- the stats -----------------------------------------------------------------------------------------------------------------

    /// <summary>
    /// The reduction of the seven stats of a held child: brought to the multiplier for the share <paramref name="p"/> of the hold,
    /// or taken out whole for null. Only the ratio to the multiplier applied last is applied, so what was trained meanwhile is
    /// scaled with the rest, and a stat of 0 is left alone. False when the character's stats could not be reached; nothing is
    /// changed then.
    /// </summary>
    public bool SetStatMult(Child child, double? p)
    {
        double last = child.HoldStatMult ?? 1;
        double nerf = world.Settings.NewbornStatNerf;
        if (nerf >= 1 || nerf <= 0) p = null;                                                               // 1
        if (p is null && last == 1) return true;                                                            // 2

        double m = p is double share ? nerf + (1 - nerf) * GrowthMath.Curve(world.Settings.NewbornStatCurve, share) : 1;   // 3
        if (p is not null && Math.Abs(m - last) < 0.0005) return true;

        if (world.Growth.Engine is not { } engine || engine.Find(child.Lasting) is not { IsNone: false } id || engine.Body(id) is not { Stats: { } stats })
            return false;

        double ratio = m / last;                                                                            // 4
        foreach (string name in StatNames.Reduced)
        {
            StatsEnumerated stat = StatNames.Engine[StatNames.IndexOf(name)];
            float value = stats.Stored(stat);
            if (value > 0) stats[stat] = (float)(value * ratio);
        }

        child.HoldStatMult = p is null ? null : (float)m;                                                   // 5
        world.Touch();
        return true;
    }

    // ---- the release ---------------------------------------------------------------------------------------------------------------

    /// <summary>
    /// The end of the hold, by <c>time</c>, <c>height</c> or <c>command</c>: the stat reduction is taken out, the child is growing,
    /// growth begins in the same step, from <paramref name="t0"/> when <c>cok-tag</c> gives one, else from its estimate, and the
    /// follow of its static sliders begins. Within the ten ticks after a join it does nothing and returns false: growth leaves a
    /// character alone while the editor at recruiting may be open. The hourly step finds the same condition again.
    /// </summary>
    public bool Release(Child child, double now, string why, double? t0 = null)
    {
        CharacterId id = world.Growth.Engine?.Find(child.Lasting) ?? CharacterId.None;
        if (!id.IsNone && world.Growth.JustJoined(id)) return false;

        SetStatMult(child, null);                                                                           // 1
        (child.Phase, child.ReleaseDay) = (Phase.Growing, now);                                             // 2
        (child.HoldDaysOverride, child.LastHoldDay, child.FollowStartProgress, child.LastFollowDay) = (null, null, null, null);
        child.Set(ChildFlags.Preset, false);
        world.Touch();
        world.Growth.Begin(child, t0);                                                                      // 3

        // 4: a child that Begin made grown at once was served by the handler of Maturing (Follow.Finish), and one that a mark
        // keeps a child waits for its next tagging. Growth gives neither a progress, and Arm then does nothing.
        world.Follow.Arm(child);
        world.Events.RaiseReleased(child);                                                                  // 5
        string days = (now - (child.HoldBornDay ?? now)).ToString("0.##", CultureInfo.InvariantCulture);
        string from = t0 is double given ? given.ToString("0.###", CultureInfo.InvariantCulture) : "none";
        world.Log($"release: {Label(child)} by {why} after {days} days, t0={from}");
        if (!_firstTold)
        {
            _firstTold = true;
            world.Log($"first release: {world.NameOf(child.Lasting)}");
        }

        return true;
    }

    // ---- the commands (6.1) --------------------------------------------------------------------------------------------------------
    // Each returns the reason it could not act, or null.

    /// <summary>
    /// <c>cok-hold</c>: stops the growth of a child for the time of a hold. Its ramps are taken back, its targets are cleared and
    /// rolled anew, as the original's <c>HoldSelected</c> has them rolled anew, and the hold begins. Without the mark of the newborn
    /// values it writes none and lowers no stat.
    /// </summary>
    public string? CommandHold(CharacterId id)
    {
        if (Mine(id, out GrowthBody body, out Child? child) is { } not) return not;
        if (world.Races.ByChildRace(body.RaceId) is null) return $"not in a child race: {body.RaceId}";

        // Choice: a character of a child race that growth has not met yet is refused; 6.1 names a growing child.
        if (child is null) return "no child of the mod's";
        if (WhyNot(child, body, joining: false) is { } reason) return reason;

        // Choice: refused with the words of cok-swap; growth's next update settles a race that changed.
        if (child.RaceKey != body.RaceId) return $"race mismatch: it grows as {child.RaceKey} and is {body.RaceId}";

        if (child.Phase == Phase.Growing)
        {
            world.Growth.Stop(child);

            // Choice: the mark of cok-untag goes with the growth it stopped. Left on, the child would be drawn by nobody, in the hold
            // and after the release.
            child.Set(ChildFlags.GrowthOff, false);
            (child.Phase, child.HoldBornDay, child.RollKind) = (Phase.Held, null, null);
            child.Target.Clear();
            world.Touch();

            // Without a kind growth takes the child and the present hour, never an index it had before.
            world.Growth.PlanTargets(child, new DrawKey(null, child.Lasting, child.RollIndex));
        }

        Begin(child, world.Clock.Day);
        return null;
    }

    /// <summary><c>cok-release</c>: ends the hold where it stands, without the landing.</summary>
    public string? CommandRelease(CharacterId id) =>
        Mine(id, out _, out Child? child) ?? NotHeld(child) ?? (Release(child!, world.Clock.Day, "command") ? null : Growth.JoinedError);

    /// <summary><c>cok-hold-days</c>: a length of its own for one child, for a test; null ends it. The progress stays.</summary>
    public string? CommandDays(Child? child, double? days)
    {
        if (NotHeld(child) is { } reason) return reason;

        child!.HoldDaysOverride = days;
        world.Touch();
        if (Reckon(child, world.Clock.Day, out double old)) TellLength(1, old, child.HoldDaysInForce);
        return null;
    }

    /// <summary><c>cok-hold-age</c>: the hold began that many days earlier, and the next hourly step writes at once.</summary>
    public string? CommandAge(Child? child, double days)
    {
        if (NotHeld(child) is { } reason) return reason;
        if (child!.HoldBornDay is not double born) return "its hold has no first day yet";

        (child.HoldBornDay, child.LastHoldDay) = (born - days, null);
        world.Touch();
        return null;
    }

    private static string? NotHeld(Child? child) => child?.Phase switch
    {
        Phase.Held => null,
        Phase.Infant => InfantError,
        _ => "not held",
    };

    /// <summary>Whether the character under this id is a living one of the player's, with its child when it has one; else the reason.
    /// Choice: the texts, which are those of growth's commands.</summary>
    private string? Mine(CharacterId id, out GrowthBody body, out Child? child)
    {
        (body, child) = (default, null);
        if (world.Growth.Engine?.Body(id) is not { } found) return "not in the world";

        body = found;
        if (body.Lasting is long lasting) world.Children.TryGetValue(lasting, out child);
        if (body.Dead || !body.Humanoid) return "not a living humanoid";
        return body.Player ? null : "not the player's";
    }

    private GrowthBody? BodyOf(Child child) =>
        world.Growth.Engine is { } engine && engine.Find(child.Lasting) is { IsNone: false } id ? engine.Body(id) : null;

    private string Label(Child child) => $"{world.NameOf(child.Lasting)} #{unchecked((ulong)child.Lasting)}";

    private static string Days(double days) => days.ToString("0.####", CultureInfo.InvariantCulture);
}
