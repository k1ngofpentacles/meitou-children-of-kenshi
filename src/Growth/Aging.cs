using Meitou.Data.Gameplay.Bodies;
using Meitou.Simulation;
using Meitou.Simulation.Bodies;
using Meitou.Simulation.Population;

namespace MeitouChildrenOfKenshi;

/// <summary>
/// Natural aging and death (design/aging.md; answers 500 to 517): every grown person of the player's gets older while the setting <c>Aging</c> is on. After the peak the stats of the
/// body sink; what is lost can be won back in part, at the price of the first levels, and who does so has a younger body. From the end of middle age on the blood thins, and on the
/// day nothing is left above the floor the person dies, of a cause its stats name. Health and blood are put on the body by <see cref="ChildBody"/>, which does the same for children.
/// <para>Who leaves the player goes on aging, in the loaded world and out of it (answer 529): with the levels noted here while the game keeps them where nobody sees, and keeping
/// itself up as it did when it left (<see cref="AgingMath.Carried"/>). Who dies meanwhile lies dead where it is met again.</para>
/// <para>Only time while the setting is on counts. Switched off, everybody gets back what age had taken of the stats.</para>
/// </summary>
internal sealed class Aging(CokWorld world)
{
    /// <summary>The share of a day after which everybody is looked at again: finer than anything a player sees, and coarse enough that a stat's step is no rounding error.</summary>
    private const double Slice = 0.02;

    private const int OwedTicks = 50;

    /// <summary>How soon somebody who is in the world again has the levels of its age, or is dead, and how old the levels are at most that it is stored with: a third of a second.</summary>
    private const int BackTicks = 10, BackPhase = 4;

    private readonly List<CharacterId> _squad = [];
    private readonly List<long> _found = [];
    private World? _engine;
    private PopulationData? _data;
    private bool _told;

    // Whoever left and has no age yet is looked for in the next step that ages anybody.
    private bool _seek;

    // Switched off, somebody still lacks what age took: whoever is not in the world gets it when it is there again.
    private bool _owed;

    internal void Bind(World engine, PopulationData? data) => (_engine, _data, _told, _owed, _seek) = (engine, data, false, true, true);

    /// <summary>After every load and once a game day, on the pass of <see cref="KeepOutside.OnPass"/>. Not at once: whoever is found has the age of today, and the days until today are
    /// still to be added to the others.</summary>
    internal void SeekLater() => _seek = true;

    /// <summary>The levels of one person: the game's own, or those noted with it while it is out of the world.</summary>
    private readonly struct Levels(CharacterStats? stats, Dictionary<string, float> now)
    {
        /// <summary>False for a child that grew up where nobody saw it.</summary>
        internal bool Known => stats is not null || now.Count > 0;

        internal float this[AgingMath.Falling stat]
        {
            get => stats is not null ? stats.Stored(stat.Stat) : now.GetValueOrDefault(stat.Name, float.NaN);
            set
            {
                if (stats is not null) stats[stat.Stat] = value;
                else now[stat.Name] = value;
            }
        }
    }

    private static Levels LevelsOf(Aged person, CharacterStats? stats) => new(person is { Away: true, Now.Count: > 0 } ? null : stats, person.Now);

    /// <summary>Whether anybody ages now. Without the moment of a save nobody does: a save would hold thinned blood on the game's own scale.</summary>
    internal bool On => world.Settings.Aging && SaveScale.Available;

    /// <summary>The days of one year of a grown person of this race now.</summary>
    private double YearDays(string raceId) =>
        AgingMath.YearDays(world.Settings.GrowthDays * ((world.Races.ByAdultRace(raceId) ?? world.Races.ByChildRace(raceId))?.Growth.GrowthScale ?? 1), world.Settings.HoldDays);

    /// <summary>The living person's entry while it counts; null for who does not age, or while the setting is off.</summary>
    internal Aged? Of(long lasting) => On && world.Tables.Aged.GetValueOrDefault(lasting) is { InForce: true, Cause: NaturalCause.None } person ? person : null;

    /// <summary>What her age leaves of a woman's chance to conceive; 1 for who does not age. A man's age does not count.</summary>
    internal double ChildBearing(long lasting) => Of(lasting) is { } person ? AgingMath.ChildBearing(person.Years) : 1;

    /// <summary>Whoever died of age, whatever the setting is now; null for everybody else.</summary>
    internal Aged? DeadOf(long lasting) => world.Tables.Aged.GetValueOrDefault(lasting) is { Cause: not NaturalCause.None } person ? person : null;

    /// <summary>
    /// What the look of somebody needs of its age (design/aging.md 11; answers 512 and 514): the age of the body, how much of the look of the last years, how well the body is kept, and
    /// what age took of the muscle. Null for who does not age or is not in the world, and for everybody while the setting is off. Of who died of age what it was on the last day.
    /// </summary>
    internal OldState? LookOf(long lasting)
    {
        if (!On || world.Tables.Aged.GetValueOrDefault(lasting) is not { InForce: true } person || world.Growth.Engine is not { } engine
            || engine.Find(lasting) is not { IsNone: false } id || engine.Body(id) is not { Stats: { } stats } body)
            return null;

        double deathAge = world.Settings.DeathAge, left = 0, kept = 0;
        if (person.Cause == NaturalCause.None)
        {
            Levels levels = LevelsOf(person, stats);
            kept = Kept(person, levels, person.Years);

            // Only past the age of death does it matter how long is left.
            left = person.Years <= deathAge ? OldLook.LastYears : AgingMath.YearsLeft(person.Years, person.Heart, person.Thinned, deathAge,
                AgingMath.Pace(ArmOf(body), Lost(body, BodyPartType.Arm), CalvesUsed(body)), kept, Near(levels, person.Years));
        }

        double smith = Math.Max(stats.Stored(StatsEnumerated.SmithingWeapon), stats.Stored(StatsEnumerated.SmithingArmour));
        AgingMath.Falling strength = AgingMath.Stats[0];
        double best = person.Full.GetValueOrDefault(strength.Name), taken = AgingMath.MuscleTaken(best, AgingMath.Aged(strength, best, BestAgeOf(person, strength), person.Body), smith);
        return new OldState(OldLook.Scaled(person.Body, deathAge), OldLook.Last(person.Years, left, deathAge), kept, taken);
    }

    internal void Step()
    {
        if (world.Growth.Engine is not { } engine) return;

        StateTables tables = world.Tables;
        double now = world.Clock.Day;
        if (engine.Tick % BackTicks == BackPhase) Meet(engine);
        if (!On)
        {
            bool turned = tables.AgedTo is not null;
            if (turned)
            {
                (tables.AgedTo, _owed) = (null, true);
                world.Log("aging: off");
                world.Touch();
            }

            if (_owed && (turned || engine.Tick % OwedTicks == 0)) _owed = GiveBackAll(engine);
            return;
        }

        if (tables.AgedTo is double to && now >= to && now - to < Slice) return;

        double days = tables.AgedTo is double then ? Math.Max(0, now - then) : 0;
        _seek |= tables.AgedTo is null;
        tables.AgedTo = now;
        world.Touch();
        _squad.Clear();
        engine.PlayerCharacters(_squad);
        foreach (CharacterId id in _squad)
        {
            // One that fails does not keep the others young.
            try
            {
                if (engine.Body(id) is { } body && Ages(body)) Age(engine, body, days);
            }
            catch (Exception e)
            {
                world.Failed("aging", e);
            }
        }

        foreach (Aged person in tables.Aged.Values)
        {
            try
            {
                Outside(engine, person, days);
            }
            catch (Exception e)
            {
                world.Failed("the aging of one who left", e);
            }
        }

        if (!_seek) return;

        _seek = false;
        world.Guard("the look for those who left and grow old", () => Seek(engine, days));
    }

    /// <summary>A living grown person of flesh and blood. A robot does not age (answer 501), nor does a child, or who stays one by a mark.</summary>
    private bool Ages(in GrowthBody body)
    {
        if (body is not { Dead: false, Humanoid: true, InCreation: false, Stats: { Boosted: false } } || body.RaceId.Length == 0 || IsRobot(body.Id)) return false;
        if (body.Lasting is long lasting && world.Children.TryGetValue(lasting, out Child? child)) return child is { Phase: Phase.Grown, GrownBy: GrownBy.None };

        // A child of Repopulate The Wasteland's has a grown race, and grows up by that mod's rules.
        if (_engine is { } engine && Repopulate.IsChild(engine, body.Id)) return false;

        return world.Races.ByChildRace(body.RaceId) is null;
    }

    private bool IsRobot(CharacterId id) => _engine is { } engine && engine.Characters.TryResolveNext(id, out int slot) && engine.Characters.Cold(slot)?.Race is { IsRobot: true };

    private void Age(IGrowthWorld engine, in GrowthBody body, double days)
    {
        double yearDays = YearDays(body.RaceId);
        long lasting = body.Lasting ?? engine.Lasting(body.Id);
        if (!world.Tables.Aged.TryGetValue(lasting, out Aged? person))
        {
            double first = FirstAge(lasting, yearDays);
            world.Tables.Aged.Add(lasting, person = new Aged(lasting) { Years = first, Body = first, Heart = first });
            days = 0;
        }

        if (person.Away) Back(person, body);
        var levels = new Levels(body.Stats, person.Now);
        if (!person.InForce) Take(person, levels);
        double end = person.Years + days / yearDays;
        double pace = AgingMath.Pace(ArmOf(body), Lost(body, BodyPartType.Arm), CalvesUsed(body));
        Live(person, levels, end, pace, left: !body.Player);
        if (!_told)
        {
            _told = true;
            world.Log(FormattableString.Invariant($"aging: first person {body.Name} age {end:0.##}, a year is {yearDays:0.###} days"));
        }

        if (!body.Player) Note(person, body);
        else if (person.Race.Length > 0) Unnote(person);
        if (person.Thinned >= 1) Die(person, levels, body.Name, Lost(body, BodyPartType.Leg), body);
    }

    private void Live(Aged person, Levels levels, double end, double pace, bool left)
    {
        double deathAge = world.Settings.DeathAge;

        // In play a step is far shorter than one of these; only a jump of the clock has many, and nobody trains in it.
        do Pass(person, levels, Math.Min(end, person.Years + LongestStep), deathAge, pace, left);
        while (person.Years < end && person.Thinned < 1);

        // Nobody lives longer than the best kept can, a lost arm or not (answer 510).
        if (end >= deathAge + AgingMath.MostAdded) person.Thinned = 1;
    }

    /// <summary>In years: over a longer time than this the share of its level somebody holds changes too much to be taken as one.</summary>
    private const double LongestStep = 0.25;

    /// <summary>One stretch of somebody's life: the stats sink, the body gets older by how they were kept until then, and the blood thins with it.</summary>
    /// <param name="left">Not with the player: nobody trains it, and it keeps itself up as it did when it left.</param>
    private static void Pass(Aged person, Levels levels, double to, double deathAge, double pace, bool left)
    {
        double from = person.Years;
        foreach (AgingMath.Falling stat in AgingMath.Stats)
            if (levels[stat] is var value && float.IsFinite(value)) Remember(person, stat, value, from);

        // Choice: a child that grew up where nobody saw it keeps itself up, and counts as one of no great strength: it gets as old as who does not train, in the body of who does.
        double kept = levels.Known ? Kept(person, levels, from) : 1, near = levels.Known ? Near(levels, from) : 0;
        foreach (AgingMath.Falling stat in AgingMath.Stats)
        {
            float value = levels[stat];
            if (!float.IsFinite(value)) continue;

            float next = (float)(left ? AgingMath.Carried(stat, value, person.Full.GetValueOrDefault(stat.Name), BestAgeOf(person, stat), from, to) : AgingMath.Aged(stat, value, from, to));
            if (next != value) levels[stat] = next;
        }

        double heart = person.Heart + AgingMath.HeartYears(from, to, deathAge, kept, near);
        person.Thinned = Math.Min(1, person.Thinned + AgingMath.Thinned(person.Heart, heart, deathAge, pace));
        person.Body += AgingMath.BodyYears(from, to, deathAge, kept);
        (person.Years, person.Heart) = (to, heart);
    }

    /// <summary>A stat's best with the age of it, and where the price of the next level counts from: at a new best, and where all that can be won back is, the count begins anew.</summary>
    private static void Remember(Aged person, AgingMath.Falling stat, float value, double age)
    {
        if (!person.Full.TryGetValue(stat.Name, out float best) || value > best)
        {
            (person.Full[stat.Name], person.BestAge[stat.Name], person.Low[stat.Name]) = (value, (float)Math.Max(age, AgingMath.Peak), value);
        }
        else if (!person.Low.TryGetValue(stat.Name, out float low) || value < low || value >= CapOf(person, stat, age) - Whole)
        {
            person.Low[stat.Name] = value;
        }
    }

    /// <summary>So near the cap everything is won back: age takes about three thousandths of a level in a <see cref="Slice"/>.</summary>
    private const double Whole = 0.01;

    /// <summary>How far training brings a stat back at an age.</summary>
    internal static double CapOf(Aged person, AgingMath.Falling stat, double age) => AgingMath.Cap(stat, person.Full.GetValueOrDefault(stat.Name), BestAgeOf(person, stat), age);

    private static double BestAgeOf(Aged person, AgingMath.Falling stat) => person.BestAge.TryGetValue(stat.Name, out float age) ? age : AgingMath.Peak;

    /// <summary>How much of what can be won back of the four stats of the body stands, 0 to 1: it keeps the body young, whatever its level.</summary>
    private static double Kept(Aged person, Levels levels, double age) =>
        AgingMath.OfTheBody(stat => AgingMath.Held(stat, levels[stat], person.Full.GetValueOrDefault(stat.Name), BestAgeOf(person, stat), age));

    /// <summary>How near the four stats of the body are to the most anybody can have, 0 to 1: it says how far past the age of death somebody gets.</summary>
    private static double Near(Levels levels, double age) => AgingMath.OfTheBody(stat => levels[stat] / AgingMath.Most(stat, age));

    private double ArmOf(in GrowthBody body)
    {
        BodyShare.Table table = TableOf(world, body.Female, body.RaceId);
        return AgingData.Limbs(table.People, table.Female).Arm;
    }

    /// <summary>The table of a grown person's people; a race without the Shek's meshes that is not known has the Greenlander's.</summary>
    internal static BodyShare.Table TableOf(CokWorld world, bool female, string raceId) =>
        BodyShare.Of(female, ChildLook.BoneNamed(world.Races.ByAdultRace(raceId) ?? world.Races.ByChildRace(raceId)), raceId);

    /// <summary>How many of its own calves a body walks on (answer 511).</summary>
    private static int CalvesUsed(in GrowthBody body)
    {
        int own = 0, useless = 0;
        foreach (HealthPart part in body.Parts ?? [])
        {
            if (part.Template.Type != BodyPartType.Leg) continue;
            if (part.Limb is LimbState.Stump or LimbState.Crushed) useless++;
            else if (part.Limb == LimbState.Original) own++;
        }

        return AgingMath.CalvesUsed(own, useless);
    }

    /// <summary>How many arms or legs of its own a body has lost. A robotic one counts as lost: it holds no blood.</summary>
    private static int Lost(in GrowthBody body, BodyPartType type)
    {
        int lost = 0;
        foreach (HealthPart part in body.Parts ?? [])
            if (part.Template.Type == type && part.Limb is LimbState.Stump or LimbState.Replaced) lost++;
        return lost;
    }

    // ---- who left the player (answer 529) ----

    /// <summary>One step of somebody who is not with the player, in the loaded world or out of it. Nothing for the player's own, who had theirs.</summary>
    private void Outside(IGrowthWorld engine, Aged person, double days)
    {
        if (person.Cause != NaturalCause.None || IsDead(person.Lasting)) return;

        if (engine.Find(person.Lasting) is { IsNone: false } id && engine.Body(id) is { } body)
        {
            if (Ages(body))
            {
                if (!body.Player) Age(engine, body, days);
                return;
            }

            // A child that came of age where nobody saw it, and has not grown up in the world yet. Everybody else does not age: a body, or one whose stats are not its own now.
            if (body.Dead || person.Full.Count > 0 || !world.Children.ContainsKey(person.Lasting)) return;
        }
        else if (!person.Away)
        {
            person.Away = true;
        }

        var levels = new Levels(null, person.Now);
        if (!person.InForce && levels.Known) Take(person, levels);
        string race = person.Race.Length > 0 ? person.Race : world.People.Find(person.Lasting)?.RaceKey ?? "";
        Live(person, levels, person.Years + days / YearDays(race), person.Pace, left: true);
        if (person.Thinned >= 1) Die(person, levels, world.NameOf(person.Lasting), person.LegLost ? 1 : 0, null);
    }

    private bool IsDead(long lasting) => world.People.Find(lasting) is { Dead: true };

    /// <summary>What somebody goes on aging with when its place is not in the world any more.</summary>
    private void Note(Aged person, in GrowthBody body)
    {
        foreach (AgingMath.Falling stat in AgingMath.Stats)
            if (body.Stats!.Stored(stat.Stat) is var value && float.IsFinite(value)) person.Now[stat.Name] = value;
        (person.Pace, person.LegLost, person.Race) = (AgingMath.Pace(ArmOf(body), Lost(body, BodyPartType.Arm), CalvesUsed(body)), Lost(body, BodyPartType.Leg) > 0, body.RaceId);
    }

    private static void Unnote(Aged person)
    {
        person.Now.Clear();
        (person.Pace, person.LegLost, person.Race) = (1, false, "");
    }

    /// <summary>Everybody who left and is in the world: who has just come back is told what the time away has done, and the levels of the others are noted for when they are gone again.</summary>
    private void Meet(IGrowthWorld engine)
    {
        foreach (Aged person in world.Tables.Aged.Values)
        {
            if ((person.Cause != NaturalCause.None && !person.Away) || engine.Find(person.Lasting) is not { IsNone: false } id || engine.Body(id) is not { } body) continue;

            try
            {
                if (person.Away) Back(person, body);
                else if (person.InForce && !body.Player && Ages(body)) Note(person, body);
            }
            catch (Exception e)
            {
                world.Failed("the return of one who left", e);
            }
        }
    }

    /// <summary>Somebody is in the world again: it has the levels of its age, or lies dead there when it died meanwhile. Also with the setting off: a death is not undone.</summary>
    private void Back(Aged person, in GrowthBody body)
    {
        if (person.Cause != NaturalCause.None)
        {
            if (!body.Dead) world.ContentEngine?.EndLife(body.Id);
        }
        else if (body is { Dead: false, Stats: { } stats })
        {
            // What it was given for a while goes first.
            if (stats.Boosted) return;

            foreach (AgingMath.Falling stat in AgingMath.Stats)
                if (person.Now.TryGetValue(stat.Name, out float value)) stats[stat.Stat] = value;
            world.Looks.OldAgain();
        }

        person.Away = false;
        world.Touch();
        world.Log(FormattableString.Invariant($"aging: {world.NameOf(person.Lasting)} is back, {(person.Cause == NaturalCause.None ? "age" : "died at")} {person.Years:0.##}"));
    }

    /// <summary>
    /// Everybody who was once with the player and has no age yet: who left before aging was switched on, and who left as a child and is 18 now, in the world or not. And whoever the game
    /// keeps no more is forgotten here, or it would die of age where it is not.
    /// </summary>
    private void Seek(IGrowthWorld engine, double days)
    {
        StateTables tables = world.Tables;
        _found.Clear();

        // A kept look is taken of the player's own adults only, and genes that are not a stranger's belong to who grew up with the player or left it as a child.
        foreach (long lasting in world.Kept.Keys.Concat(world.Genes.Keys.Where(one => !world.NpcGrown.ContainsKey(one))).Concat(world.Children.Values.Where(static child => child.Npc is { Former: true }).Select(static child => child.Lasting)))
            if (!tables.Aged.ContainsKey(lasting) && !IsDead(lasting) && !world.People.WithPlayer(PersonId.Of(lasting))) _found.Add(lasting);

        // A walk through all the game keeps, so only when somebody is asked for.
        if ((_found.Count == 0 && !tables.Aged.Keys.Any(one => engine.Find(one).IsNone)) || world.NpcEngine?.KeptIds() is not { } kept) return;

        foreach (Aged person in tables.Aged.Values.Where(one => !kept.Contains(one.Lasting)).ToArray())
        {
            if (person.Cause == NaturalCause.None) tables.Aged.Remove(person.Lasting);
            person.Away = false;
        }

        foreach (long lasting in _found.Distinct().Order())
        {
            if (!kept.Contains(lasting) || GrownRace(engine, lasting) is not { } race) continue;

            double first = FirstAge(lasting, YearDays(race), days);
            tables.Aged[lasting] = new Aged(lasting) { Years = first, Body = first, Heart = first, Race = race };
            world.Log(FormattableString.Invariant($"aging: {world.NameOf(lasting)}, who left, is {first:0.##}"));
        }

        world.Touch();
    }

    /// <summary>The race of somebody who left, when it ages; null for a child, a robot, and who is not known well enough.</summary>
    private string? GrownRace(IGrowthWorld engine, long lasting)
    {
        // Choice: with "Children you have met grow up" off a child that left stays one (design/npc.md 4.8), so it does not get old either.
        if (world.Children.TryGetValue(lasting, out Child? child) && child.Phase != Phase.Grown)
            return world.Settings.NpcChildren && world.Growth.Progress(child) >= 1 ? child.RaceKey : null;

        if (engine.Find(lasting) is { IsNone: false } id && engine.Body(id) is { } body) return Ages(body) ? body.RaceId : null;

        // A robot out of the world is told by its race alone.
        return child is not { GrownBy: not GrownBy.None } && world.People.Find(lasting)?.RaceKey is { Length: > 0 } race && world.Races.ByChildRace(race) is null
            && _data?.Db.Find(race) is { } record && !record.GetBool("is robot") ? race : null;
    }

    // ---- the age somebody begins with ----

    /// <summary>
    /// The age at first sight: that of its growing up when that gives 40 at most, else a number drawn once between 20 and 40 (answer 502), which a reload does not change. A parent is
    /// 18 years older than its child as far as that range allows.
    /// </summary>
    /// <param name="days">Those of this step, when somebody is found after the others had them.</param>
    private double FirstAge(long lasting, double yearDays, double days = 0)
    {
        if (Reckoned(lasting, yearDays, days) is double own) return own;

        double age = AgingMath.DrawnFrom + (AgingMath.DrawnTo - AgingMath.DrawnFrom) * world.Dice.Fixed(lasting, DrawKind.StartAge, 0);
        foreach (Person child in world.People.ChildrenOf(PersonId.Of(lasting)))
            if (AgeOf(child.Id, yearDays) is double years) age = Math.Max(age, years + GrowthCurve.AdultAge);
        if (world.People.Find(lasting) is { } person)
        {
            foreach (PersonId? parent in new[] { person.Father, person.Mother })
                if (parent is { } who && AgeOf(world.People.Resolve(who), yearDays) is double years) age = Math.Min(age, years - GrowthCurve.AdultAge);
        }

        return Math.Clamp(age, AgingMath.DrawnFrom, AgingMath.DrawnTo);
    }

    /// <summary>The age of who grew up in the mod, by the day it came of age; null for everybody else and past the age somebody is drawn at, for time without the setting ages nobody.</summary>
    private double? Reckoned(long lasting, double yearDays, double days = 0)
    {
        // The day it was 18, of who left as a child too: its genes are written when somebody is there again to see it.
        double? since = world.Children.TryGetValue(lasting, out Child? child) && child is { Phase: Phase.Growing, GrowthBornDay: double born } ? world.NpcChildren.DayFor(child) - born - child.DaysInForce
            : world.Genes.TryGetValue(lasting, out Genes? genes) && genes.YearDays > 0 ? world.Clock.Day - genes.MaturedDay : null;
        double age = GrowthCurve.AdultAge + Math.Max(0, since ?? 0) / yearDays;
        return since is null || age - days / yearDays > AgingMath.DrawnTo ? null : age;
    }

    private double? AgeOf(PersonId id, double yearDays) =>
        id.Lasting is not long lasting ? null
        : world.Tables.Aged.TryGetValue(lasting, out Aged? person) ? person.Years
        : world.Children.TryGetValue(lasting, out Child? child) ? (child.Phase == Phase.Infant ? 0 : child.Model.Age)
        : Reckoned(lasting, yearDays);

    // ---- on and off ----

    /// <summary>
    /// Aging takes hold of somebody, for the first time or again: what age had taken when it was switched off is gone again. And nobody has more than can be won back at its age, which is
    /// what somebody has lost by now that grew old where nobody saw it: its levels are of the day it was last seen, so they count as those of its best years.
    /// </summary>
    private static void Take(Aged person, Levels levels)
    {
        foreach (AgingMath.Falling stat in AgingMath.Stats)
        {
            float value = levels[stat], taken = person.Full.GetValueOrDefault(stat.Name);
            if (!float.IsFinite(value)) continue;

            person.Full[stat.Name] = value;
            if (!person.BestAge.ContainsKey(stat.Name)) person.BestAge[stat.Name] = (float)(person.Years <= AgingMath.DrawnTo ? Math.Max(person.Years, AgingMath.Peak) : AgingMath.Peak);
            float next = Math.Min(Math.Max(0, value - Math.Max(taken, 0)), (float)CapOf(person, stat, person.Years));
            if (next != value) levels[stat] = next;
        }

        person.InForce = true;
    }

    /// <summary>The stats are again the best they ever were, and what that added is remembered for when aging goes on.</summary>
    private static void GiveBack(Aged person, CharacterStats stats)
    {
        foreach (AgingMath.Falling stat in AgingMath.Stats)
        {
            float value = stats.Stored(stat.Stat);
            if (!float.IsFinite(value) || !person.Full.TryGetValue(stat.Name, out float full)) continue;

            float best = Math.Max(full, value);
            if (value > full) (person.BestAge[stat.Name], person.Low[stat.Name]) = ((float)Math.Max(person.Years, AgingMath.Peak), value);
            person.Full[stat.Name] = best - value;
            if (best != value) stats[stat.Stat] = best;
            if (person.Now.ContainsKey(stat.Name)) person.Now[stat.Name] = best;
        }

        person.InForce = false;
    }

    /// <summary>Whether somebody who is not in the world is still owed something.</summary>
    private bool GiveBackAll(IGrowthWorld engine)
    {
        bool left = false;
        foreach (Aged person in world.Tables.Aged.Values)
        {
            if (!person.InForce || person.Cause != NaturalCause.None) continue;

            if (engine.Find(person.Lasting) is not { IsNone: false } id || engine.Body(id) is not { } body)
            {
                left = true;
            }
            else if (body is { Dead: false, Stats: { Boosted: false } stats })
            {
                if (person.Away) Back(person, body);
                GiveBack(person, stats);
                world.Touch();
            }
        }

        return left;
    }

    // ---- the end ----

    /// <param name="body">Null for who is not in the world: it lies dead where it was when its place is in the world again (<see cref="Back"/>).</param>
    private void Die(Aged person, Levels levels, string name, int legsLost, GrowthBody? body)
    {
        person.Cause = levels.Known ? AgingMath.Cause(stat => levels[AgingMath.Stats.First(one => one.Stat == stat)], person.Years, legsLost) : NaturalCause.Asleep;
        world.Log(FormattableString.Invariant($"aging: {name} died at {person.Years:0.##} of {person.Cause}{(body is null ? ", away" : "")}"));

        // Of who left only when it stands in somebody's Bloodline tab (answer 529): anybody else is one of many who once worked for the player.
        if (body is { Player: true } || InATab(person.Lasting)) world.Notices.DiedOfAge(name, person);

        // The calls of the engine's own test command: the death is found and told as any other, in this step's sweep.
        if (body is { } here) world.ContentEngine?.EndLife(here.Id);
        else if (world.People.Find(person.Lasting) is not null) world.NoteDead(person.Lasting);
    }

    private bool InATab(long lasting) => world.People.Find(lasting) is { } person && (KeepOutside.OfFamilies(person) || world.People.ChildrenOf(person.Id).Count > 0);

    // ---- for tests ----

    /// <summary><c>cok-old</c>: sets an age, how far the blood has thinned, and an age of the body other than the person's. The reason it could not, or null.</summary>
    internal string? Set(long? lasting, double years, double? thinned, double? grown)
    {
        if (lasting is not long id || Of(id) is not { } person) return "it does not age";

        person.Years = person.Body = person.Heart = Math.Clamp(years, GrowthCurve.AdultAge, 200);
        foreach (string stat in person.BestAge.Keys.ToArray()) person.BestAge[stat] = (float)Math.Clamp(person.BestAge[stat], AgingMath.Peak, Math.Max(years, AgingMath.Peak));
        if (grown is double body) person.Body = person.Heart = Math.Clamp(body, GrowthCurve.AdultAge, person.Years);
        if (thinned is double share) person.Thinned = Math.Clamp(share, 0, 1);
        world.Looks.OldAgain();
        world.Touch();
        return null;
    }

    internal string Line(long? lasting) =>
        lasting is not long id || !world.Tables.Aged.TryGetValue(id, out Aged? person) ? "none"
            : FormattableString.Invariant($"age={person.Years:0.000} body={person.Body:0.000} heart={person.Heart:0.000} thinned={person.Thinned:0.0000} blood-share={AgingMath.Blood(person.Thinned):0.0000} in-force={person.InForce} cause={person.Cause} ")
                + How(person)
                + (person.Away ? "away=yes " : "")
                + string.Join(' ', AgingMath.Stats.Select(stat => FormattableString.Invariant(
                    $"{stat.Name}={person.Full.GetValueOrDefault(stat.Name):0.00}/{CapOf(person, stat, person.Years):0.00}/{person.Low.GetValueOrDefault(stat.Name):0.00}")));

    /// <summary><c>cok-old away</c>: everybody who ages and is not in the world, with the levels noted here.</summary>
    internal IEnumerable<string> Away() => world.Tables.Aged.Values.Where(static one => one.Away).OrderBy(static one => one.Lasting).Select(person =>
        $"old '{world.NameOf(person.Lasting)}' {Line(person.Lasting)} now {string.Join(' ', AgingMath.Stats.Select(stat => FormattableString.Invariant($"{stat.Name}={person.Now.GetValueOrDefault(stat.Name):0.00}")))}");

    /// <summary>How well it is kept now, and on how many calves of its own it walks; nothing for who is not in the world.</summary>
    private string How(Aged person) =>
        world.Growth.Engine is { } engine && engine.Find(person.Lasting) is { IsNone: false } id && engine.Body(id) is { Stats: { } stats } body
            ? FormattableString.Invariant($"kept={Kept(person, LevelsOf(person, stats), person.Years):0.000} near={Near(LevelsOf(person, stats), person.Years):0.000} calves={CalvesUsed(body)} ") : "";
}
