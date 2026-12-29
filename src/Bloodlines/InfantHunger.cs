using System.Globalization;
using System.Numerics;
using Meitou.Simulation;
using Meitou.Simulation.Bodies;
using Meitou.Simulation.Items;
using Meitou.Simulation.Locks;

namespace MeitouChildrenOfKenshi;

/// <summary>
/// The hunger of a carried infant and who feeds it (design/childhood.md 4.12 g). Its hunger is the engine's own, with a pace by its age. A
/// nursing mother feeds it from her own body; from the second third of the carried days on whoever carries it also from ration packs. An
/// infant that has had no hour's rest for a day, or that acid rain burns, frets and gets hungry faster, in its mother's arms too. The rules
/// run at a beat; what the engine's body step asks between two beats (<see cref="Rate"/>) stands in a list the beat has made.
/// </summary>
public sealed class InfantHunger(CokWorld world)
{
    /// <summary>
    /// The period of the rules and the tick of it.
    /// Choice: 40 ticks, the period of the conception step, 1.3 seconds of play; the design speaks of a beat and gives no length. Much shorter,
    /// and a slow walker would come less far than <see cref="StillWithin"/> in it.
    /// </summary>
    internal const int BeatTicks = 40, BeatPhase = 11;

    /// <summary>After a load nobody carries the infant for up to 20 ticks (4.12 e): no rule acts before the next one.</summary>
    internal const int QuietTicks = 21;

    /// <summary>The level of a full body.</summary>
    internal const double Full = MedicalState.MaxHunger;

    /// <summary>A mother whose own level is below this has no milk (V144, n3).</summary>
    internal const double MilkFrom = 1;

    /// <summary>First values (V78 g, V124, V139): the hours in which nursing fills an empty infant, how much faster one that frets gets hungry,
    /// how far from the bed of a nursing mother it may lie, and within how many units of its last place it counts as not moved.</summary>
    internal const double FillHours = 6, FretFactor = 1.5, Reach = 40, StillWithin = 1;

    /// <summary>The share of the carried days in which only a nursing mother can feed it: the first week as shipped (answer 201).</summary>
    internal const double MilkOnly = 1 / 3.0;

    /// <summary>The level under which a carrier gives it a bite (V78 g).</summary>
    internal const double BiteBelow = 2.5;

    /// <summary>The game's food item "Ration Pack" (V144, n4).</summary>
    internal const string RationPack = "42337-changes_otto.mod";

    /// <summary>What of a grown body's food its body holds, and how fast it uses it up, by its age in years (patch answer 6). In between both
    /// run in a straight line.</summary>
    private static readonly (double Age, double Reserve, double Pace)[] Ages = [(0, 0.07, 2.3), (0.5, 0.13, 1.7), (1.5, 0.18, 1.7), (3, 0.25, 1.7)];

    /// <summary>One line of the list for the body step: a rate in place of the game's, or a factor on it.</summary>
    private readonly record struct Need(CharacterId Who, bool Whole, float Rate);

    private readonly record struct Note(double Hour, Vector3 At);

    /// <summary>A woman who can nurse at this beat.</summary>
    private readonly record struct Nurse(long Lasting, CharacterId Id, bool InBed, Vector3 At);

    // In memory only: a load begins with none of it, and FedTo is not in the engine's save either. By lasting id: the hour and the
    // place of each infant at the last beat, and the infants the mod keeps fed.
    private SortedDictionary<long, Note> _notes = [], _notesNow = [];
    private SortedSet<long> _fed = [], _fedNow = [];
    private long _from;

    // Read by the engine's parallel body step: never changed, only replaced as a whole.
    private Need[] _needs = [];

    private readonly List<Need> _needsNow = [];
    private readonly List<long> _infants = [];
    private readonly List<Nurse> _nurses = [];
    private bool _nursedTold, _bittenTold, _fretsTold, _outsideTold;

    // ---- the numbers -----------------------------------------------------------------------------------------------------------------------

    /// <summary>The food its body holds, as a share of a grown one's.</summary>
    internal static double Reserve(double age) => At(age, static row => row.Reserve);

    /// <summary>How fast it uses up what it holds; 1 is a grown body that is up and about.</summary>
    internal static double Pace(double age) => At(age, static row => row.Pace);

    /// <summary>By what share a nursing mother's own hunger falls faster for it.</summary>
    internal static double Share(double age) => Reserve(age) * Pace(age);

    private static double At(double age, Func<(double Age, double Reserve, double Pace), double> value)
    {
        if (age <= Ages[0].Age) return value(Ages[0]);

        for (int i = 1; i < Ages.Length; i++)
        {
            if (age < Ages[i].Age) return value(Ages[i - 1]) + (age - Ages[i - 1].Age) / (Ages[i].Age - Ages[i - 1].Age) * (value(Ages[i]) - value(Ages[i - 1]));
        }

        return value(Ages[^1]);
    }

    /// <summary>The rest it has in hand after so many hours (V139): an hour of stillness covers the next 24, and shorter halts add up. A saved
    /// number outside its range comes back into it here.</summary>
    internal static double Rest(double rest, bool still, double hours) =>
        Math.Clamp(rest + (still ? hours : 0) - hours * Childhood.RestNeed / Childhood.RestSpan, 0, Childhood.RestNeed);

    // ---- the step --------------------------------------------------------------------------------------------------------------------------

    /// <summary>The world became ready, or was started afresh. The first beat after it only notes the hour and the place.</summary>
    internal void Ready()
    {
        _notes.Clear();
        _from = (world.HungerEngine?.Tick ?? 0) + QuietTicks;
    }

    internal void Step()
    {
        if (world.HungerEngine is not { } engine || !engine.Beat(BeatTicks, BeatPhase) || engine.Tick < _from) return;

        _infants.Clear();
        foreach (Child child in world.Children.Values)
        {
            if (child.Phase == Phase.Infant && world.People.Find(child.Lasting) is not { Dead: true }) _infants.Add(child.Lasting);
        }

        if (_infants.Count == 0 && _needs.Length == 0 && _fed.Count == 0 && _notes.Count == 0) return;

        // In ascending order of lasting id, because a dictionary has no fixed order.
        _infants.Sort();
        FindNurses(engine);
        _needsNow.Clear();
        _notesNow.Clear();
        _fedNow.Clear();
        foreach (long lasting in _infants)
        {
            try
            {
                Turn(engine, world.Children[lasting]);
            }
            catch (Exception e)
            {
                // One infant's error skips that infant for this beat and nobody else.
                world.Failed("the hunger of an infant", e);
            }
        }

        // Fed at the last beat and not now, joined and dead ones among them: the game's own rule holds again, so that its food for a prisoner
        // or a slave can reach it.
        foreach (long lasting in _fed)
        {
            if (!_fedNow.Contains(lasting)) engine.FeedTo(IdOf(lasting), null);
        }

        (_fed, _fedNow) = (_fedNow, _fed);
        (_notes, _notesNow) = (_notesNow, _notes);
        Volatile.Write(ref _needs, [.. _needsNow]);
    }

    /// <summary>
    /// The women who can nurse now (answers 199, 201): the mothers of the living infants, those of the player's who are alive and not starving
    /// themselves. One whose infant has died or joined is none any more, unless she has another.
    /// </summary>
    private void FindNurses(IHungerWorld engine)
    {
        _nurses.Clear();
        foreach (long lasting in _infants)
        {
            if (world.People.Find(lasting)?.Mother?.Lasting is not long mother) continue;

            CharacterId id = IdOf(mother);
            if (engine.Body(id) is { Dead: false, Player: true, Level: >= MilkFrom } her) _nurses.Add(new Nurse(mother, id, her.Place == HeldState.Bed, her.At));
        }
    }

    /// <summary>Whether she is a mother who can nurse, as the last beat found it.</summary>
    internal bool CanNurse(CharacterId id)
    {
        foreach (Nurse nurse in _nurses)
        {
            if (nurse.Id == id) return true;
        }

        return false;
    }

    private void Turn(IHungerWorld engine, Child child)
    {
        // One that is not in the world waits. It begins again with a beat that only notes, as one that comes back to the player does.
        CharacterId id = IdOf(child.Lasting);
        if (engine.Body(id) is not { Dead: false } body) return;

        // One that is not the player's does not starve, at no cost to anybody, and its rest is not counted (V141, point 4). For most the game's own
        // food for its people says the same; not for a slave or a prisoner. After a load the engine has forgotten it, and the next beat says it again.
        if (!body.Player)
        {
            _fedNow.Add(child.Lasting);
            engine.FeedTo(id, Full);
            TellOnce(ref _outsideTold, $"first infant kept fed outside: {world.NameOf(child.Lasting)}");
            return;
        }

        double now = world.Clock.Day, hour = world.Clock.Hour, age = world.Infant.Age(child, now);
        bool carried = !body.CarriedBy.IsNone;

        // Its own place is that of whoever carries it, so nobody has to be remembered: not who carried it, and not where she stood.
        double hours = _notes.TryGetValue(child.Lasting, out Note last) ? Math.Max(0, hour - last.Hour) : 0;
        bool still = !carried || (Vector3.Distance(last.At, body.At) < StillWithin && !engine.InFight(body.CarriedBy));
        _notesNow[child.Lasting] = new Note(hour, body.At);
        double rest = Rest(child.InfantRest, still, hours);
        if (rest != child.InfantRest)
        {
            child.InfantRest = rest;
            world.Touch();
        }

        bool frets = Frets(child, body);
        if (frets) TellOnce(ref _fretsTold, $"first fretting infant: {world.NameOf(child.Lasting)}");

        double pace = Pace(age);
        if (NurseOf(child, body) is { } nurse)
        {
            // Fretting does not raise her share (answer 206).
            AddShare(nurse.Id, Share(age));
            TellOnce(ref _nursedTold, $"first nursing: {world.NameOf(nurse.Lasting)} feeds {world.NameOf(child.Lasting)}");

            // Nursing covers its usual hunger and not what the fretting adds.
            if (frets) pace *= FretFactor - 1;
            else
            {
                _fedNow.Add(child.Lasting);
                engine.FeedTo(id, Full);
                if (body.Level < Full && hours > 0) engine.SetLevel(id, Math.Min(Full, body.Level + Full / FillHours * hours));
            }
        }
        else
        {
            if (frets) pace *= FretFactor;
            if (body.Level < BiteBelow && world.Infant.Progress(child, now) >= MilkOnly) FromRations(engine, child, id, body, Reserve(age));
        }

        // The rate stands in place of the game's slower one for a body that is knocked out; the race's own stays in.
        _needsNow.Add(new Need(id, Whole: true, (float)(body.RaceRate * pace)));
    }

    /// <summary>
    /// Who nurses it at this beat: whoever carries it, when she can; or one in a bed, when it lies in a bed or on the ground near her.
    /// Choice: of several in their beds its own mother does, else the nearest; the design says that any of them feeds it and not whose hunger
    /// pays for it.
    /// </summary>
    private Nurse? NurseOf(Child child, in HungerBody body)
    {
        long? mother = world.People.Find(child.Lasting)?.Mother?.Lasting;
        Nurse? best = null;
        float nearest = float.MaxValue;
        foreach (Nurse nurse in _nurses)
        {
            if (!body.CarriedBy.IsNone)
            {
                if (nurse.Id == body.CarriedBy) return nurse;
                continue;
            }

            float away = Vector3.Distance(nurse.At, body.At);
            if (body.Place == HeldState.Imprisoned || !nurse.InBed || away > Reach) continue;
            if (nurse.Lasting == mother) return nurse;
            if (away < nearest) (best, nearest) = (nurse, away);
        }

        return best;
    }

    /// <summary>
    /// A bite from a ration pack of whoever carries it, one at a beat; one that nobody carries has nobody to ask.
    /// Choice (design/childhood.md section 7, row 14: no decision gives the number): the game's own bite of 50 charges, which is half a level
    /// of a grown body, times the share of a grown body's food that the infant holds: 3.5 to 12.5 charges, and its level rises by that same
    /// half. So a day of ration packs costs what a day of nursing costs a mother who is up and about. The level is written at once and not put into its stomach,
    /// which would take most of a day to fill an empty infant.
    /// </summary>
    private void FromRations(IHungerWorld engine, Child child, CharacterId id, in HungerBody body, double reserve)
    {
        if (engine.Bite(body.CarriedBy, RationPack, FeedSystem.BiteSize * reserve) is not { } bite) return;

        engine.SetLevel(id, Math.Min(Full, body.Level + bite.Taken / 100 / reserve));
        CharacterId carrier = body.CarriedBy;
        TellOnce(ref _bittenTold, string.Create(CultureInfo.InvariantCulture,
            $"first ration pack for an infant: {world.Growth.Engine?.Body(carrier)?.Name} feeds {world.NameOf(child.Lasting)}, {bite.Taken:0.##} charges, {bite.Left:0.##} left"));
    }

    /// <summary>
    /// Choice: the share is a factor on the pace she has at the moment, as "falls faster by the share" reads; a mother who lies in a bed, where
    /// the game takes a third, pays a third of it. The other reading would add the same amount whatever she does.
    /// </summary>
    private void AddShare(CharacterId id, double share)
    {
        int at = _needsNow.FindIndex(need => need.Who == id);
        if (at < 0) _needsNow.Add(new Need(id, Whole: false, (float)(1 + share)));
        else _needsNow[at] = _needsNow[at] with { Rate = _needsNow[at].Rate + (float)share };
    }

    // ---- what others ask -------------------------------------------------------------------------------------------------------------------

    /// <summary>The engine's question for a character's hunger rate, from any thread of its body step and for the panel (<c>INeedRateFilter</c>).
    /// The list is short, and empty while there is no infant.</summary>
    internal float Rate(CharacterId who, float rate)
    {
        foreach (Need need in Volatile.Read(ref _needs))
        {
            if (need.Who == who) return need.Whole ? need.Rate : rate * need.Rate;
        }

        return rate;
    }

    /// <summary>Whether an infant frets now: it has no rest left, or it is in weather that harms a body, carried or not. In the serial step.</summary>
    internal bool Frets(Child child) => world.HungerEngine?.Body(IdOf(child.Lasting)) is { } body ? Frets(child, body) : child.InfantRest <= 0;

    private static bool Frets(Child child, in HungerBody body) => child.InfantRest <= 0 || body.AcidRain;

    /// <summary>What steers the next beat and the body step and is not in the save. Whom the mod keeps fed is in the engine's own hash, with the
    /// level of each character's free food.</summary>
    internal void AddTo(ref StateHasher hasher)
    {
        hasher.Add(_from);
        hasher.Add(_notes.Count);
        foreach ((long lasting, Note note) in _notes)
        {
            hasher.Add(lasting);
            hasher.Add(note.Hour);
            hasher.Add(note.At.X);
            hasher.Add(note.At.Y);
            hasher.Add(note.At.Z);
        }

        hasher.Add(_needs.Length);
        foreach (Need need in _needs)
        {
            hasher.Add(need.Who);
            hasher.Add(need.Whole);
            hasher.Add(need.Rate);
        }
    }

    // ----------------------------------------------------------------------------------------------------------------------------------------

    private CharacterId IdOf(long lasting) => world.Growth.Engine?.Find(lasting) ?? CharacterId.None;

    /// <summary>The first time in this world. Choice: the words of the three lines; design/tests.md 3.11 says that none are given yet.</summary>
    private void TellOnce(ref bool told, string line)
    {
        if (told) return;

        told = true;
        world.Log(line);
    }

    /// <summary>
    /// The self-check <c>infant</c> (design/tests.md 4.2), as far as it is about hunger and rest: the days from full to dead without food, the
    /// mother's share, the rest.
    /// The load is in <see cref="InfantCarry.Check"/>.
    /// Choice: its other rows (the length of the stage, the steps of the bundle) come with whoever builds or next touches those.
    /// </summary>
    internal static IEnumerable<string> Check()
    {
        // A grown body at pace 1 loses 0.4 of its 3 levels in a day.
        foreach ((string race, double rate, double newborn, double half) in new[] { ("Greenlander", 1.0, 3.3, 4.4), ("Scorchlander", 0.9, 3.6, 4.9), ("Shek", 1.25, 2.6, 3.5) })
        {
            foreach ((double age, double expected) in new[] { (0.0, newborn), (0.5, half) })
            {
                double days = Full / (0.4 * rate * Pace(age));
                if (Math.Abs(days - expected) > 0.05) yield return string.Create(CultureInfo.InvariantCulture, $"{race} at {age}: {days} days from full to dead, not {expected}");
            }
        }

        (string What, double Got, double Expected)[] rows =
        [
            ("the reserve at 0", Reserve(0), 0.07), ("at half a year", Reserve(0.5), 0.13), ("at a year", Reserve(1), 0.155), ("at one and a half", Reserve(1.5), 0.18), ("just before 3", Reserve(3), 0.25),
            ("the pace at 0", Pace(0), 2.3), ("at a quarter", Pace(0.25), 2), ("at half a year", Pace(0.5), 1.7), ("just before 3", Pace(3), 1.7),
            ("the mother's share at the birth", Share(0), 0.161), ("just before 3", Share(3), 0.425),
            ("the rest after a day without stillness", Rest(1, false, 24), 0), ("after half a day", Rest(1, false, 12), 0.5), ("after one still hour from 0", Rest(0, true, 1), 0.9583),
            ("never below 0", Rest(0.01, false, 5), 0), ("never above 1", Rest(1, true, 5), 1), ("a saved number too high", Rest(7, false, 0), 1), ("too low", Rest(-7, false, 0), 0),
        ];
        foreach ((string what, double got, double expected) in rows)
        {
            if (Math.Abs(got - expected) > 0.0005) yield return string.Create(CultureInfo.InvariantCulture, $"{what}: {got}, not {expected}");
        }
    }
}
