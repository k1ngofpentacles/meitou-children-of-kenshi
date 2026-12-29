using Meitou.Data;
using Meitou.Data.Characters;
using Meitou.Data.Gameplay.Bodies;
using Meitou.Simulation;
using Meitou.Simulation.Bodies;
using Meitou.Simulation.Population;

namespace MeitouChildrenOfKenshi;

/// <summary>
/// What a child's size makes of its body in play (design/growth.md 3.11; answers 494 to 498): the health of each body part is what its volume is of a grown one's, its
/// blood is the floor and its share of the rest, and the three stats that make muscle stop at what the most muscular children on record had at its age. Muscle it
/// gains makes the parts larger, up to a grown one's health.
/// <para>The game's own numbers are not touched: the growth ramp (3.8) goes on writing the parts' maximum as before, and the engine asks this for the maximum that counts
/// (<c>IPartMaxFilter</c>). Blood goes through the modifier table and the ceiling of a stat through the experience filter. None of it is saved; the first step of a world
/// puts it back. The setting <c>BodyBySize</c> switches all of it (answer 499), also for the children there are: their wounds and their blood keep their share both ways.</para>
/// <para>The grown who age (<see cref="Aging"/>, design/aging.md) have the same three things here, by the tables of old age and under their own setting.</para>
/// </summary>
internal sealed class ChildBody(CokWorld world)
{
    internal const string Key = "MeitouChildrenOfKenshi.body";

    private const int BeatTicks = 10, BeatPhase = 7;

    /// <summary>What the engine's threads are answered from: a factor for each body part, and the ceiling of the three stats. Changed in the serial step only, when nobody
    /// asks; so a steady child costs no memory.</summary>
    private sealed class Answer(MedicalState medical)
    {
        /// <summary>The body the factors stand in: a character that is made again from a save has another one, whose health has none.</summary>
        internal readonly MedicalState Medical = medical;
        internal readonly float[] Factors = [.. medical.Parts.Select(static _ => 1f)];

        /// <summary>The ceiling of each stat by its number; infinite where there is none.</summary>
        internal readonly float[] Caps = [.. Enumerable.Repeat(float.PositiveInfinity, StatsInfo.Count)];

        /// <summary>Of who ages: up to where each stat is won back at the price of the first levels, and where that price counts from. 0 where nothing is to be won back.</summary>
        internal readonly float[] Backs = new float[StatsInfo.Count], Lows = new float[StatsInfo.Count];

        /// <summary>What the size makes of the blood it can hold, as a factor on the game's own amount; it stands in its present blood too.</summary>
        internal float Blood = 1;
        internal long Beat;

        /// <summary>A child's: its untreated wounds get worse by its size too (<see cref="WoundPace"/>).</summary>
        internal bool Child;
    }

    private Dictionary<CharacterId, Answer> _answers = [];

    // By lasting id: the same answers, whose factors stand in the child's present health.
    private readonly Dictionary<long, (CharacterId Id, Answer Answer)> _applied = [];
    private readonly Dictionary<(string Race, bool Female), BodyShare.Table> _tables = [];
    private long _beat;

    // What each part, a row of the tables, has of the whole one's health: filled for one body at a time, so that a step makes no garbage.
    private readonly double[] _shares = new double[BodyShare.Whole];
    private readonly Dictionary<string, (double ChildMin, double ChildMax, double AdultMin, double AdultMax)?> _blood = new(StringComparer.Ordinal);
    private World? _engine;
    private PopulationData? _data;
    private bool _first, _told;

    // First aid is not on the engine's curve: the seconds for a point of the skill at 0 and at 100.
    private (float At0, float At100) _medic;

    internal void Bind(World engine, PopulationData? data)
    {
        (_engine, _data) = (engine, data);
        _blood.Clear();
        _applied.Clear();
        _tables.Clear();
        (_first, _told) = (true, false);
        WoundPace.Clear();
        Volatile.Write(ref _answers, []);
    }

    // ---- asked by the engine, on any thread ----

    internal float Max(in PartMaxAsk ask) =>
        Volatile.Read(ref _answers).TryGetValue(ask.Character, out Answer? answer) && (uint)ask.Part < (uint)answer.Factors.Length ? ask.Max * answer.Factors[ask.Part] : ask.Max;

    /// <summary>The ceiling of a stat: of the three that make muscle for a child, of those of the body for who ages. The curve slows towards it as it does towards the game's own; a stat that stands above it (inherited, or set) is
    /// left as it is and does not grow, because the engine's curve would raise one above its top again.</summary>
    internal ExperienceGain Gain(in ExperienceGain gain)
    {
        // The number of a mod's own skill lies outside.
        if (!Volatile.Read(ref _answers).TryGetValue(gain.Character, out Answer? answer) || (uint)gain.Skill >= (uint)answer.Caps.Length) return gain;

        if (gain.Level < answer.Backs[(int)gain.Skill]) return WonBack(gain, answer.Backs[(int)gain.Skill], answer.Lows[(int)gain.Skill]);
        if (answer.Caps[(int)gain.Skill] is var cap && cap >= gain.Cap) return gain;

        return gain.Level >= cap ? gain with { Amount = 0 } : gain with { Cap = cap };
    }

    /// <summary>A gain that wins back what age took (answer 513). What it adds is reckoned here; the top it goes back with is so far off that the engine's curve adds all of it.</summary>
    private ExperienceGain WonBack(in ExperienceGain gain, double back, double low)
    {
        const float Straight = 1e7f;
        double add = gain.Source == ExperienceSource.FirstAid
            ? Math.Min(gain.Amount * Seconds(gain.Level) / Seconds(AgingMath.Counted(gain.Level, low)), back - gain.Level)
            : AgingMath.WonBack(gain.Amount, gain.Level, low, back, gain.Cap);
        return gain with { Amount = (float)add, Cap = Straight };

        double Seconds(double level) => _medic.At0 + (_medic.At100 - _medic.At0) * level / 100 is > 0 and var seconds ? seconds : 1;
    }

    // ---- the step ----

    internal void Step()
    {
        if (_engine is not { } engine || (!_first && engine.Tick % BeatTicks != BeatPhase)) return;

        _first = false;
        _beat++;
        bool changed = false;
        int seen = 0;
        foreach (Child child in world.Children.Values)
        {
            if (!world.Settings.BodyBySize || !SaveScale.Available || child.Phase is Phase.Grown || Body(engine, child.Lasting, out CharacterId id) is not { Medical: { Dead: false } medical, Stats: { } stats } cold
                || world.Races.ByChildRace(child.RaceKey) is not { } entry) continue;

            (BodyShare.Table table, double age, double muscle, double cap) = Of(child, entry, stats);
            Answer answer = Answering(child.Lasting, id, medical, ref changed);
            if (!answer.Child) WoundPace.Add(answer.Medical);
            answer.Child = true;
            seen++;

            // The race file's own number, or the settings'; asked for by itself, because the table of all of them is made anew at each call.
            double end = entry.Growth.StatEnd is { } own ? own.GetValueOrDefault(StatRamp.Limbs, 1) : world.Settings.StatLimbs;
            for (int row = 0; row < _shares.Length; row++) _shares[row] = BodyShare.Health(table, row, age, muscle);
            Health(answer.Factors, cold, medical, end);
            foreach (StatsEnumerated stat in MakesMuscle) answer.Caps[(int)stat] = (float)cap;
            if (Races(entry.ChildRaceId, entry.AdultRaceId) is { } both) Blood(engine, id, answer, both, BodyShare.Share(table, BodyShare.Whole, age), stats);
            if (_told) continue;

            _told = true;
            world.Log(FormattableString.Invariant($"first child's body: {cold.Name} age {age:0.##} muscle {muscle:0.###} stat cap {cap:0.#}"));
        }

        if (world.Aging.On)
        {
            if (_medic == default && engine.SystemOf<BodySystem>()?.Constants is { } constants) _medic = (constants.XpRateMedic1, constants.XpRateMedic99);
            foreach (Aged person in world.Tables.Aged.Values)
            {
                if (world.Aging.Of(person.Lasting) is null || Body(engine, person.Lasting, out CharacterId id) is not { Medical: { Dead: false } medical, Stats: { } stats, Race: { } race } cold) continue;

                Answer answer = Answering(person.Lasting, id, medical, ref changed);
                seen++;
                bool female = cold.Appearance?.Female == true;
                if (!_tables.TryGetValue((race.StringId, female), out BodyShare.Table? table)) _tables[(race.StringId, female)] = table = Aging.TableOf(world, female, race.StringId);
                double years = person.Years, muscle = AgingMath.Muscle(female, years, Most(stats));
                for (int row = 0; row < _shares.Length; row++) _shares[row] = AgingMath.Health(table, row, person.Body, muscle);
                Health(answer.Factors, cold, medical, null);
                Array.Fill(answer.Caps, float.PositiveInfinity);
                Array.Clear(answer.Backs);
                if (years > AgingMath.Peak)
                {
                    // Up to the one at the price of the first levels; past it at the normal one, as far as the best on record came (answer 500).
                    foreach (AgingMath.Falling stat in AgingMath.Stats)
                    {
                        double back = Aging.CapOf(person, stat, years);
                        (answer.Backs[(int)stat.Stat], answer.Lows[(int)stat.Stat]) = ((float)back, person.Low.GetValueOrDefault(stat.Name));
                        answer.Caps[(int)stat.Stat] = (float)Math.Max(back, AgingMath.Record(stat, years));
                    }
                }

                if (Races(race.StringId, race.StringId) is { } both) Blood(engine, id, answer, both, AgingMath.Blood(person.Thinned), stats);
            }
        }

        if (seen < _applied.Count)
        {
            foreach ((long lasting, var one) in _applied.Where(one => one.Value.Answer.Beat != _beat).ToArray()) changed |= TakeOff(engine, lasting, one.Answer);
        }

        if (changed) Publish();
    }

    private static readonly StatsEnumerated[] MakesMuscle = [StatsEnumerated.Strength, StatsEnumerated.SmithingWeapon, StatsEnumerated.SmithingArmour];

    private static double Most(CharacterStats stats) =>
        Math.Max(stats[StatsEnumerated.Strength], Math.Max(stats[StatsEnumerated.SmithingWeapon], stats[StatsEnumerated.SmithingArmour]));

    /// <summary>The answer this body has, or a new one whose factors are all 1.</summary>
    private Answer Answering(long lasting, CharacterId id, MedicalState medical, ref bool changed)
    {
        bool known = _applied.TryGetValue(lasting, out var had) && ReferenceEquals(had.Answer.Medical, medical) && had.Answer.Factors.Length == medical.Parts.Count;
        Answer answer = known ? had.Answer : new Answer(medical);
        answer.Beat = _beat;
        if (known && had.Id == id) return answer;

        _applied[lasting] = (id, answer);
        changed = true;
        return answer;
    }

    private BodyShare.Table Table(Child child, RaceEntry entry)
    {
        if (!_tables.TryGetValue((child.RaceKey, child.Female), out BodyShare.Table? table))
            _tables[(child.RaceKey, child.Female)] = table = BodyShare.Of(child.Female, ChildLook.BoneNamed(entry), entry.AdultRaceId);
        return table;
    }

    /// <summary>A child is about to come of age: its health is whole again before the ramp is finished and the wounds are noted for the race change.</summary>
    internal void Release(long lasting)
    {
        if (_engine is { } engine && _applied.TryGetValue(lasting, out var one) && TakeOff(engine, lasting, one.Answer)) Publish();
    }

    private void Publish() => Volatile.Write(ref _answers, _applied.Values.ToDictionary(static one => one.Id, static one => one.Answer));

    /// <summary>The table, the age, the muscle that counts and the stat ceiling of a child as it is now.</summary>
    private (BodyShare.Table Table, double Age, double Muscle, double Cap) Of(Child child, RaceEntry entry, CharacterStats stats)
    {
        double age = child.Phase == Phase.Infant ? world.Infant.Age(child, world.Clock.Day) : child.Model.Age;
        double most = Most(stats);
        return (Table(child, entry), age, MuscleCap.Muscle(child.Female, age, most), MuscleCap.Stat(age));
    }

    /// <summary>
    /// The factor on each part's maximum, and the present health moved with it: a wound stays the same share of the part. Health without a factor, of a child just met or
    /// just loaded, is on the game's own scale: a save never holds another (<see cref="SaveScale"/>).
    /// </summary>
    /// <param name="end">What the growth ramp makes of a part's own health in the end; null for a grown person, whose stored health is the whole.</param>
    private void Health(float[] factors, CharacterCold cold, MedicalState medical, double? end)
    {
        IReadOnlyList<HealthPart> parts = medical.Parts;
        for (int i = 0; i < factors.Length; i++)
        {
            HealthPart part = parts[i];
            int row = BodyShare.PartOf(part.Template);
            float base0 = part.ScriptBaseHp ?? part.BaseHp, had = factors[i];
            factors[i] = 1;
            if (row < 0 || part.Limb is LimbState.Stump or LimbState.Replaced || (cold.Race is { } race && part.IsRobotic(race)) || !(base0 > 0) || end is <= 0 or double.NaN) continue;

            // Against the grown health the ramp runs to, whatever the ramp stands at now.
            float factor = (float)Math.Round(end is double whole ? _shares[row] * whole * part.BaseHp / base0 : _shares[row], 4);
            factors[i] = factor;
            if (had != factor) part.Flesh *= factor / had;
        }
    }

    /// <summary>The blood of the child race and of its adult race at strength 0 and 100, as the game's data has them; null when a race is not there.</summary>
    private (double ChildMin, double ChildMax, double AdultMin, double AdultMax)? Races(string childRace, string adultRace)
    {
        if (_blood.TryGetValue(childRace, out var known)) return known;

        (double, double, double, double)? found = _data?.Db.Find(childRace) is { } child && _data.Db.Find(adultRace) is { } adult
            ? (Number(child, "min blood", 75), Number(child, "max blood", 150), Number(adult, "min blood", 75), Number(adult, "max blood", 150))
            : null;
        return _blood[childRace] = found;

        // The defaults are the engine's (RaceData).
        static double Number(GameRecord race, string name, double otherwise) => race.GetFloat(name) is > 0 and var value ? value : otherwise;
    }

    private static void Blood(World engine, CharacterId id, Answer answer, (double ChildMin, double ChildMax, double AdultMin, double AdultMax) both, double share, CharacterStats stats)
    {
        (double factor, double amount) = BodyShare.Blood(share, both.ChildMin, both.ChildMax, both.AdultMin, both.AdultMax);
        ModifierSet modifiers = engine.Modifiers.ForCharacter(id);
        modifiers.Set(Key, ModifierTarget.Of(BodyNumber.BloodCapacity), ModifierOp.Multiply, (float)Math.Round(factor, 3));
        modifiers.Set(Key, ModifierTarget.Of(BodyNumber.BloodCapacity), ModifierOp.Add, (float)Math.Round(amount, 2));

        // The table acts at once. The present blood goes with it: who has lost a third of it has lost a third afterwards.
        double own = both.ChildMin + (both.ChildMax - both.ChildMin) * stats.Strength / 100, had = answer.Blood;
        answer.Blood = own > 0 && own * factor + amount > 0 ? (float)((own * factor + amount) / own) : 1;
        if (answer.Blood != had) answer.Medical.Blood *= (float)(answer.Blood / had);
    }

    /// <summary>A child that is none any more, or has left the mod: its health goes back to the whole part, its blood to the race's.</summary>
    private bool TakeOff(World engine, long lasting, Answer answer)
    {
        // One that is not in the world, or lies dead, keeps its entry.
        if (Body(engine, lasting, out CharacterId id) is not { Medical: { Dead: false } medical }) return false;

        ModifierSet modifiers = engine.Modifiers.ForCharacter(id);
        modifiers.Remove(Key, ModifierTarget.Of(BodyNumber.BloodCapacity), ModifierOp.Multiply);
        modifiers.Remove(Key, ModifierTarget.Of(BodyNumber.BloodCapacity), ModifierOp.Add);

        WoundPace.Remove(answer.Medical);

        // After the table: the blood of a body that can hold little would be cut off at that.
        if (ReferenceEquals(answer.Medical, medical)) Unscale(answer);
        return _applied.Remove(lasting);
    }

    /// <summary><c>cok-size train</c>: the engine's own gain of a stat, so many times, through every filter; for a test. The reason it could not, or null.</summary>
    internal string? Train(CharacterId id, string stat, double amount, int times)
    {
        int at = StatNames.IndexOf(stat);
        if (at < 0) return $"no stat is called {stat}";
        if (_engine is not { } engine || !engine.Characters.TryResolveNext(id, out int slot) || engine.Characters.Cold(slot)?.Stats is not { } stats) return "it is not in the world";

        for (int i = 0; i < times; i++) stats.Gain(StatNames.Engine[at], (float)amount, CharacterStats.XpCap, ExperienceSource.Training);
        return null;
    }

    /// <summary><c>cok-size</c>: what counts for a character now, and what it is made of when it is a child of the mod's.</summary>
    internal IEnumerable<string> Lines(CharacterId id, long? lasting)
    {
        if (_engine is not { } engine || !engine.Characters.TryResolveNext(id, out int slot) || engine.Characters.Cold(slot) is not { Medical: { } medical, Stats: { } stats, Race: { } race }) yield break;

        if (lasting is long of && _applied.ContainsKey(of) && world.Children.TryGetValue(of, out Child? child) && world.Races.ByChildRace(child.RaceKey) is { } entry)
        {
            (BodyShare.Table table, double age, double muscle, double cap) = Of(child, entry, stats);
            yield return FormattableString.Invariant($"people={table.People} age={age:0.000} muscle={muscle:0.0000} most={MuscleCap.Most(child.Female, age):0.0000} stat-cap={cap:0.00} volume={BodyShare.Share(table, BodyShare.Whole, age):0.0000}");
        }
        else
        {
            yield return "no child's body";
        }

        yield return FormattableString.Invariant($"blood={medical.Blood:0.00} most={MedicalState.BloodCapacity(race, stats.Strength):0.00} strength={stats.Strength:0.00}");
        foreach (HealthPart part in medical.Parts) yield return FormattableString.Invariant($"part {Growth.PartName(part)} flesh={part.Flesh:0.00} max={part.MaxHp:0.00}");
    }

    private static void Unscale(Answer answer)
    {
        for (int i = 0; i < answer.Factors.Length && i < answer.Medical.Parts.Count; i++) answer.Medical.Parts[i].Flesh /= answer.Factors[i];
        answer.Medical.Blood /= answer.Blood;
    }

    // ---- a save ----

    private readonly List<(HealthPart Part, float Flesh)> _held = [];
    private readonly List<(MedicalState Medical, float Blood)> _heldBlood = [];

    /// <summary>
    /// The game is about to write a save: every child's health and blood go to the game's own scale, those of children off the map too. A body without this mod, or in a world it is
    /// paused for, would else have 5 of 70 in a part that is whole, and the game would let the child die of the wound.
    /// </summary>
    internal void BeforeSave()
    {
        AfterSave();
        foreach ((_, Answer answer) in _applied.Values)
        {
            foreach (HealthPart part in answer.Medical.Parts) _held.Add((part, part.Flesh));
            _heldBlood.Add((answer.Medical, answer.Medical.Blood));
            Unscale(answer);
        }
    }

    /// <summary>The save is taken: the health and the blood are what it was, to the bit.</summary>
    internal void AfterSave()
    {
        foreach ((HealthPart part, float flesh) in _held) part.Flesh = flesh;
        foreach ((MedicalState medical, float blood) in _heldBlood) medical.Blood = blood;
        _held.Clear();
        _heldBlood.Clear();
    }

    private static CharacterCold? Body(World engine, long lasting, out CharacterId id)
    {
        id = engine.LastingIds.Find(Ids.To(lasting));
        return !id.IsNone && engine.Characters.TryResolveNext(id, out int slot) ? engine.Characters.Cold(slot) : null;
    }
}
