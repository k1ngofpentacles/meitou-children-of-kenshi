using System.Globalization;
using Meitou.Simulation;

namespace MeitouChildrenOfKenshi;

/// <summary>
/// What a draw is for (design/state.md 7.3, with the kinds 33 and 34 of decision V73 b). The numbers are part of a save's meaning:
/// changing one changes what is still to be drawn in a game under way. They are never reused. Ranges: 1-19 growth, 20-49
/// Bloodlines, 50-59 families, 60-79 look, 80-99 NPC children, 900-999 tests. 27 is free and stays free.
/// </summary>
public enum DrawKind
{
    TargetRoll = 1,
    TargetRollBorn = 2,
    AdultHead = 3,

    /// <summary>The age somebody without a birth day in the mod begins to age at (answer 502). A fixed draw.</summary>
    StartAge = 4,
    FertilityOffset = 20,
    Conception = 21,
    Sex = 22,
    SliderMix = 23,
    HairParent = 24,
    SkinParent = 25,
    StatShuffle = 26,
    Line = 28,
    FaceScatter = 29,
    EyeColour = 30,
    Freckles = 31,
    NewbornHair = 32,

    /// <summary>The pregnancy's number: the 64 bits of a draw made with the number of the load (V73 b).</summary>
    ChildSeed = 33,

    /// <summary>Drawn from the pregnancy's number: n 0 the seed for the engine's look generator, n 1 the roll for the name (V73 b).</summary>
    NewbornLook = 34,
    FaceSkin = 60,
    NpcName = 80,
    NpcPace = 81,
}

/// <summary>
/// The three parts of a draw's key (V73 b). <see cref="Seed"/> null: the draw is made with the world's seed and the number of the
/// load, so a reload changes it. A value: the pregnancy's number, or the world's seed alone for a fixed draw.
/// </summary>
public readonly record struct DrawKey(ulong? Seed, long Entity, long Index);

/// <summary>Where the 64 bits of a draw come from. The number between 0 and 1 is made from them (<see cref="Dice.Unit"/>).</summary>
public interface IDiceSource
{
    ulong NextBits(ulong? seed, long lasting, DrawKind kind, long index, int n);
}

/// <summary>
/// What the dice keep for the whole run of the game, across worlds: it belongs to the mod object (V73 b and f). Not saved.
/// </summary>
public sealed class DiceHost
{
    /// <summary>The number of <c>cok-dice load</c>. It wins over the number a world's <c>Ready</c> queued, until <c>cok-dice off</c>.</summary>
    public ulong? FixedLoad { get; set; }

    /// <summary>How many <c>cok-conceive</c> and <c>cok-newborn</c> commands were given: one counter for both, so that no two of them
    /// share a number, and none shares one with an hourly or imported draw, whose n is 0.</summary>
    public int CommandCount { get; private set; }

    public int NextCommandNumber() => ++CommandCount;
}

/// <summary>
/// Every random draw of the mod (design/state.md 7; decision V73 a, b and f). A draw is a hash of a seed, the character, the kind,
/// an index and n, so the order of rules and of threads never changes a roll. Three ways to draw, by what a reload may change:
/// <see cref="Draw"/> (new at each load), <see cref="DrawChild"/> (settled by the pregnancy's number) and <see cref="Fixed"/> (the
/// world's seed alone). One object per world; drawn from in the serial step only, because a list of <c>cok-dice</c> counts its use.
/// </summary>
public sealed class Dice : IDiceSource
{
    private const double UnitStep = 1.0 / (1UL << 53);

    private readonly Func<ulong> _worldSeed;
    private readonly RngPurpose _purpose;
    private readonly DiceHost _host;
    private readonly Action<string> _log;
    private readonly SortedDictionary<DrawKind, Replacement> _lists = [];

    /// <param name="worldSeed">Read at each draw: a load restores the seed after the world object is made.</param>
    /// <param name="purpose">The mod's own (<c>ModContext.RngPurpose</c>), made from its id: another id would change every draw.</param>
    public Dice(Func<ulong> worldSeed, RngPurpose purpose, DiceHost host, Action<string> log)
    {
        _worldSeed = worldSeed;
        _purpose = purpose;
        _host = host;
        _log = log;
        Source = this;
    }

    /// <summary>The hash by default. A test may put another source in its place.</summary>
    public IDiceSource Source { get; set; }

    /// <summary>The number this world's <c>Ready</c> queued; 0 until it has arrived (V73 a 3). Kept in memory, never saved.</summary>
    public ulong QueuedLoad { get; private set; }

    /// <summary>The number of the load in force: the one of <c>cok-dice load</c> when there is one, else this world's own.</summary>
    public ulong LoadNumber => _host.FixedLoad ?? QueuedLoad;

    /// <summary>Called for each draw while <c>cok-trace dice</c> is on: entity, kind, index, n, value.</summary>
    public Action<long, DrawKind, long, int, double>? Trace { get; set; }

    public void SetLoadNumber(ulong number) => QueuedLoad = number;

    /// <summary>Dice that draw what these draw now, without the lists of <c>cok-dice</c> and without the trace: <c>cok-odds</c> makes
    /// thousands of draws and may change nothing.</summary>
    internal Dice Apart() => new(_worldSeed, _purpose, new DiceHost { FixedLoad = LoadNumber }, _log);

    // ---- the three draws -------------------------------------------------------------------------------------------------------

    /// <summary>Kinds L and O of V73: made with the world's seed and the number of the load.</summary>
    public double Draw(long lasting, DrawKind kind, long index, int n = 0) => Next(new DrawKey(null, lasting, index), kind, n);

    /// <summary>Kind P: made with the pregnancy's number. The number of the load is left out, so a reload changes nothing.</summary>
    public double DrawChild(ulong childSeed, long lasting, DrawKind kind, long index, int n = 0) =>
        Next(new DrawKey(childSeed, lasting, index), kind, n);

    /// <summary>Made with the world's seed alone, never with the number of the load: the adult head of a child that has no
    /// pregnancy's number (V73 c, row 22).</summary>
    public double Fixed(long lasting, DrawKind kind, long index, int n = 0) => Next(FixedKey(lasting, index), kind, n);

    public DrawKey FixedKey(long lasting, long index) => new(_worldSeed(), lasting, index);

    /// <summary>The 64 bits of a draw of kind L or O: the pregnancy's number is made so (kind <see cref="DrawKind.ChildSeed"/>).</summary>
    public ulong Bits(long lasting, DrawKind kind, long index, int n = 0) => NextBits(new DrawKey(null, lasting, index), kind, n);

    /// <summary>The 64 bits of a draw of kind P (kind <see cref="DrawKind.NewbornLook"/>).</summary>
    public ulong BitsChild(ulong childSeed, long lasting, DrawKind kind, long index, int n = 0) =>
        NextBits(new DrawKey(childSeed, lasting, index), kind, n);

    /// <summary>While it is set the lists of <c>cok-dice</c> are passed over: for children of the world (<c>Growth.Stranger</c>), whom no test looks at.</summary>
    internal bool Unlisted { get; set; }

    /// <summary>A draw by its key: growth's target rolls take the key from their caller (V73 b).</summary>
    public double Next(DrawKey key, DrawKind kind, int n = 0)
    {
        double value = !Unlisted && Replaced(kind, out double listed) ? listed : Unit(Source.NextBits(key.Seed, key.Entity, kind, key.Index, n));
        Trace?.Invoke(key.Entity, kind, key.Index, n, value);
        return value;
    }

    public ulong NextBits(DrawKey key, DrawKind kind, int n = 0)
    {
        // A list value v gives Bits = (ulong)(v * 2^53) (V73 f); the generator's seed is then made from it as from any Bits.
        double listed = 0;
        bool replaced = !Unlisted && Replaced(kind, out listed);
        ulong bits = replaced ? (ulong)(listed * (1UL << 53)) : Source.NextBits(key.Seed, key.Entity, kind, key.Index, n);
        Trace?.Invoke(key.Entity, kind, key.Index, n, replaced ? listed : Unit(bits));
        return bits;
    }

    /// <summary>The hash itself (design/state.md 7.1), with the seed of the key, or the world's seed and the number of the load.</summary>
    ulong IDiceSource.NextBits(ulong? seed, long lasting, DrawKind kind, long index, int n) =>
        Hash(seed ?? (_worldSeed() ^ LoadNumber), _purpose, lasting, kind, index, n);

    // ---- the arithmetic --------------------------------------------------------------------------------------------------------

    public static ulong Hash(ulong seed, RngPurpose purpose, long lasting, DrawKind kind, long index, int n)
    {
        unchecked
        {
            ulong c = Rng.Mix((ulong)(int)kind);
            c = Rng.Mix(c ^ (ulong)index);
            c = Rng.Mix(c ^ (uint)n);
            return Rng.Hash(seed, (ulong)lasting, purpose, c);
        }
    }

    /// <summary>64 bits made a number in [0, 1): 53 bits and not <c>Rng.Float</c>'s 24, because Lua's numbers are doubles.</summary>
    public static double Unit(ulong bits) => (bits >> 11) * UnitStep;

    /// <summary>A whole number from 1 to m, the original's <c>random(m)</c>.</summary>
    public static int Whole(double draw, int m) => 1 + (int)(draw * m);

    /// <summary>The n of a draw that stands for a name (a slider, a slider group). 30 bits, so that doubling it and adding 1 stays
    /// inside an int; adding a slider to a plugin does not change the others' draws.</summary>
    public static int NameHash(string name) => (int)(Rng.StableHash(name) & 0x3FFFFFFF);

    /// <summary>The seed for the engine's look generator from the 64 bits of a draw (V73 b): mixed first, so that list values such
    /// as 0.25 and 0.75 give different seeds.</summary>
    public static int EngineSeed(ulong bits) => unchecked((int)(uint)Rng.Mix(bits));

    /// <summary>How the engine makes a mod's purpose from its id (<c>ModContext.cs:55</c>). The game hands the purpose in; this is
    /// for the self-check and the offline program, which have no <c>ModContext</c>.</summary>
    public static RngPurpose PurposeOf(string modId) => (RngPurpose)(uint)(Rng.StableHash(modId) | 0x8000_0000UL);

    // ---- the replacement for tests (design/state.md 7.4; design/tests.md 3.2) ----------------------------------------------------

    /// <summary>A list for one kind: each draw of the kind takes the next number, P draws too.</summary>
    public void SetList(DrawKind kind, IReadOnlyList<double> values) => _lists[kind] = new Replacement { Values = [.. values] };

    /// <summary>The same number for every draw of the kind.</summary>
    public void SetConst(DrawKind kind, double value) => _lists[kind] = new Replacement { Const = value };

    /// <summary>The numbers u(k), u(k+1), ... of design/tests.md 3.2, which Lua computes as the same doubles.</summary>
    public void SetSeq(DrawKind kind, long k) => _lists[kind] = new Replacement { Seq = k };

    public static double SeqValue(long k)
    {
        double x = k * 0.6180339887498949;
        return x - Math.Floor(x);
    }

    /// <summary>Whether a number can stand in a list: at least 0 and below 1.</summary>
    public static bool Listable(double value) => value >= 0 && value < 1;

    /// <summary><c>cok-dice off</c>: no lists, and no fixed number of the load. This world then draws again with the number its
    /// own <c>Ready</c> queued, which was kept (V73 f).</summary>
    public void Off()
    {
        _lists.Clear();
        _host.FixedLoad = null;
    }

    /// <summary>How many kinds have a replacement.</summary>
    public int Replacements => _lists.Count;

    private bool Replaced(DrawKind kind, out double value)
    {
        value = 0;
        if (!_lists.TryGetValue(kind, out Replacement? list)) return false;

        if (list.Const is double fixedValue)
        {
            value = fixedValue;
            return true;
        }

        if (list.Seq is long k)
        {
            value = SeqValue(k + list.Used++);
            return true;
        }

        if (list.Used < list.Values.Length)
        {
            value = list.Values[list.Used++];
            return true;
        }

        // Used up: the draw falls back to the hash. Said once per list; a scenario treats the line as a failure.
        if (!list.ToldEmpty) _log($"dice: list for {kind} is empty");
        list.ToldEmpty = true;
        return false;
    }

    private sealed class Replacement
    {
        public double[] Values = [];
        public double? Const;
        public long? Seq;
        public int Used;
        public bool ToldEmpty;
    }

    // ---- the state hash (design/state.md 2.3) ----------------------------------------------------------------------------------

    /// <summary>What steers a draw and is not in the save: the number of the load, the command counter, and how far each list has
    /// been used.</summary>
    public void AddTo(ref StateHasher hasher)
    {
        hasher.Add(LoadNumber);
        hasher.Add(_host.CommandCount);
        hasher.Add(_lists.Count);
        foreach ((DrawKind kind, Replacement list) in _lists)
        {
            hasher.Add((int)kind);
            hasher.Add(list.Used);
        }
    }

    // ---- the self-check (design/tests.md 4.2, check "dice") --------------------------------------------------------------------

    /// <summary>The purpose the engine makes from this mod's id (design/state.md 10.3). Another id would change every draw.</summary>
    public const uint ExpectedPurpose = 0xDC572700;

    private const string CheckedModId = "MeitouChildrenOfKenshi";

    private static readonly (ulong Seed, long Lasting, DrawKind Kind, long Index, int N, double Value)[] Golden =
    [
        (1, 1, DrawKind.FertilityOffset, 0, 0, 0.6716251294852627),
        (1, 1, DrawKind.Conception, 100, 0, 0.7986139292359102),
        (1, 2, DrawKind.Conception, 100, 0, 0.35858910430770596),
        (1, 1, DrawKind.Conception, -1, 0, 0.14846842200951194),
        (12345, 7, DrawKind.TargetRoll, 24, 786411524, 0.7838837918333075),
        (12345, 7, DrawKind.TargetRoll, 24, 786411525, 0.6263874566849373),
    ];

    /// <summary>
    /// The six values of design/state.md 10.3, to 1e-15, drawn with a number of the load of 0, and the two constants beside them.
    /// It makes its own dice, so no list and no number of a running world reaches it. Empty: correct.
    /// </summary>
    public static IReadOnlyList<string> Check()
    {
        var bad = new List<string>();
        RngPurpose purpose = PurposeOf(CheckedModId);
        if ((uint)purpose != ExpectedPurpose) bad.Add($"purpose of {CheckedModId}: 0x{(uint)purpose:X8}, expected 0x{ExpectedPurpose:X8}");
        if (NameHash("Height") != 393205762) bad.Add($"hash(Height): {NameHash("Height")}, expected 393205762");
        if (2 * NameHash("Height") != Golden[4].N)
            bad.Add($"2 * hash(Height) is {2 * NameHash("Height")}, the table's n is {Golden[4].N}");

        foreach (var row in Golden)
        {
            var dice = new Dice(() => row.Seed, purpose, new DiceHost(), _ => { });
            double got = dice.Draw(row.Lasting, row.Kind, row.Index, row.N);
            if (!(Math.Abs(got - row.Value) <= 1e-15))
            {
                bad.Add(string.Create(CultureInfo.InvariantCulture,
                    $"seed {row.Seed} lasting {row.Lasting} kind {(int)row.Kind} index {row.Index} n {row.N}: {got:R}, expected {row.Value:R}"));
            }
        }

        return bad;
    }
}
