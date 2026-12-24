using System.Diagnostics;
using System.Globalization;

namespace MeitouChildrenOfKenshi;

/// <summary>The parts of the serial step that are guarded, timed and can be made to throw by <c>cok-throw</c> (design/tests.md
/// 3.2), with the observers as a counter of their own for <c>cok-perf</c>.</summary>
public enum StepPart
{
    Inputs,
    Import,
    Tracking,
    Content,
    Growth,
    Families,
    Bloodlines,
    Looks,
    Npc,
    Feed,
    Observers,
}

/// <summary>
/// What the mod's step costs (design/tests.md 7.2, <c>cok-perf</c>). While it is off each measuring point pays one test of a bool. A tick has
/// two spans, the mod's <c>Inputs</c> and its <c>SlowWorld</c>; the time between two marks goes to the part that ended, and the
/// tick's number is the sum of its spans. What <c>Inputs</c> costs in a pause is added to the next tick that runs. Nothing is
/// allocated while it measures: the array for the ticks is made by <see cref="Start"/>.
/// </summary>
public sealed class Perf
{
    public const int DefaultTicks = 6000;
    public const int MaxTicks = 100000;

    /// <summary>The names of the parts in the report and in <c>cok-throw</c>, by <see cref="StepPart"/>.</summary>
    public static readonly IReadOnlyList<string> PartNames =
        ["inputs", "import", "tracking", "content", "growth", "families", "bloodlines", "looks", "npc", "feed", "observers"];

    private readonly long[] _partSum = new long[PartNames.Count];
    private readonly long[] _partWorst = new long[PartNames.Count];
    private readonly long[] _partNow = new long[PartNames.Count];
    private long[] _tickTime = [];
    private int _ticks;
    private long _timeNow;
    private long _bytesNow;
    private long _bytesTotal;
    private int _allocatingTicks;
    private bool _inSpan;
    private long _spanStart;
    private long _spanBytes;
    private long _mark;
    private int _looks;
    private int _looksNow;
    private int _looksSameTick;
    private long _lookSum;
    private long _lookWorst;
    private long _lookBytes;

    public bool On { get; private set; }

    /// <summary>The stopwatch's stamp, and how many of them are a second. A test puts its own in.</summary>
    public Func<long> Stamp { get; set; } = Stopwatch.GetTimestamp;

    public long StampsPerSecond { get; set; } = Stopwatch.Frequency;

    /// <summary>The bytes this thread has allocated so far.</summary>
    public Func<long> Allocated { get; set; } = GC.GetAllocatedBytesForCurrentThread;

    /// <summary><c>cok-perf start</c>: clears the counters and makes room for that many ticks now.</summary>
    public int Start(int ticks)
    {
        ticks = Math.Clamp(ticks, 1, MaxTicks);
        _tickTime = new long[ticks];
        _ticks = 0;
        Array.Clear(_partSum);
        Array.Clear(_partWorst);
        Array.Clear(_partNow);
        (_timeNow, _bytesNow, _bytesTotal, _allocatingTicks, _inSpan) = (0, 0, 0, 0, false);
        (_looks, _looksNow, _looksSameTick, _lookSum, _lookWorst, _lookBytes) = (0, 0, 0, 0, 0, 0);
        On = true;
        return ticks;
    }

    public void BeginSpan()
    {
        if (!On) return;

        _spanBytes = Allocated();
        _spanStart = _mark = Stamp();
        _inSpan = true;
    }

    /// <summary>The part that ran since the last mark, or since the span began.</summary>
    public void Mark(StepPart part)
    {
        if (!On || !_inSpan) return;

        long now = Stamp();
        _partNow[(int)part] += now - _mark;
        _mark = now;
    }

    /// <param name="tick">The span was the tick's last: its numbers are stored as one tick.</param>
    public void EndSpan(bool tick)
    {
        if (!On || !_inSpan) return;

        _inSpan = false;
        _timeNow += Stamp() - _spanStart;
        _bytesNow += Allocated() - _spanBytes;
        if (tick) Close();
    }

    /// <summary>An observer of the engine ran outside the spans, from a stamp it took itself.</summary>
    public void Observer(long started)
    {
        if (!On) return;

        long took = Stamp() - started;
        _partNow[(int)StepPart.Observers] += took;
    }

    /// <summary>One look was applied (the look queue's part of the report).</summary>
    public void Look(long stamps, long bytes)
    {
        if (!On) return;

        _looks++;
        _looksNow++;
        _lookSum += stamps;
        _lookWorst = Math.Max(_lookWorst, stamps);
        _lookBytes += bytes;
    }

    private void Close()
    {
        _tickTime[_ticks++] = _timeNow;
        _bytesTotal += _bytesNow;
        if (_bytesNow > 0) _allocatingTicks++;
        for (int part = 0; part < _partNow.Length; part++)
        {
            _partSum[part] += _partNow[part];
            _partWorst[part] = Math.Max(_partWorst[part], _partNow[part]);
            _partNow[part] = 0;
        }

        _looksSameTick = Math.Max(_looksSameTick, _looksNow);
        (_timeNow, _bytesNow, _looksNow) = (0, 0, 0);

        // The array is full: measuring ends, and each measuring point is back to one test of a bool. The report says how many ticks it has.
        if (_ticks == _tickTime.Length) On = false;
    }

    /// <summary><c>cok-perf report</c>: the four kinds of line of design/tests.md 7.2. Times in milliseconds with five decimals.</summary>
    public IReadOnlyList<string> Report(int children, int women, int npc, int queue)
    {
        long[] sorted = _tickTime[.._ticks];
        Array.Sort(sorted);
        var lines = new List<string>
        {
            string.Create(CultureInfo.InvariantCulture,
                $"perf ticks={_ticks} median={Ms(Rank(sorted, 0.5))} p95={Ms(Rank(sorted, 0.95))} p99={Ms(Rank(sorted, 0.99))} worst={Ms(Rank(sorted, 1))} bytes={_bytesTotal} allocating-ticks={_allocatingTicks}"),
        };
        for (int part = 0; part < PartNames.Count; part++)
            lines.Add($"perf part {PartNames[part]} mean={Ms(Mean(_partSum[part], _ticks))} worst={Ms(_partWorst[part])}");

        lines.Add(string.Create(CultureInfo.InvariantCulture,
            $"perf looks applied={_looks} mean={Ms(Mean(_lookSum, _looks))} worst={Ms(_lookWorst)} bytes={(_looks == 0 ? 0 : _lookBytes / _looks)} same-tick={_looksSameTick}"));
        lines.Add(string.Create(CultureInfo.InvariantCulture, $"perf sets children={children} women={women} npc={npc} queue={queue}"));
        return lines;
    }

    /// <summary>Choice: the percentile is the nearest rank (the smallest value that at least that share of the ticks do not
    /// exceed), and a mean is the sum over the ticks measured. design/tests.md 7.2 names the numbers and not how they are made.</summary>
    private static double Rank(long[] sorted, double share) =>
        sorted.Length == 0 ? 0 : sorted[Math.Clamp((int)Math.Ceiling(share * sorted.Length) - 1, 0, sorted.Length - 1)];

    private static double Mean(long sum, int count) => count == 0 ? 0 : (double)sum / count;

    private string Ms(double stamps) => (stamps * 1000 / StampsPerSecond).ToString("F5", CultureInfo.InvariantCulture);
}
