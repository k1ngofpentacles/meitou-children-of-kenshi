using System.Text;

namespace MeitouChildrenOfKenshi;

/// <summary>The header of the save stream (design/state.md 2.2).</summary>
public sealed record StateHeader(ushort Format, ushort MinReader, string ModVersion, double SavedDay);

/// <summary>One section: its name and its payload. The length and the check value are worked out when the stream is joined.</summary>
public sealed record StateSection(string Name, byte[] Payload);

/// <summary>The stream cannot be read: wrong magic, cut short, a wrong check, a value out of its enum, a negative count, a name index
/// outside the table, the same key twice (design/state.md 4.4).</summary>
public sealed class StateDamagedException(string detail) : Exception(detail);

/// <summary>The stream needs a reader newer than this build.</summary>
public sealed class StateNewerException(string detail) : Exception(detail);

/// <summary>
/// The container of the save stream (design/state.md 2.2): a magic, a header, then sections that each carry a length and a check
/// value, so that a build skips what it does not know. <c>BinaryWriter</c> encoding: UTF-8, little-endian.
/// </summary>
public static class StateStream
{
    /// <summary>The bytes <c>MCOK</c>.</summary>
    public const uint Magic = 0x4B4F434D;

    /// <summary>The version of this layout, and the highest <c>minReader</c> this build reads. 2: the infant (decision V78 b).</summary>
    public const ushort Format = 2;

    /// <summary>The lowest format a build must know to read safely what this one writes. 2, in every save, whether an infant is in it
    /// or not: a build of format 1 does not know <see cref="Phase.Infant"/> and would call the save damaged, while the header makes
    /// it say that the save is a newer version's (design/state.md 2.2).</summary>
    public const ushort MinReader = 2;

    /// <summary>FNV-1a over the bytes, with the basis and prime of the engine's <c>Rng.StableHash</c>.</summary>
    public static ulong Check(ReadOnlySpan<byte> bytes)
    {
        ulong h = 0xCBF29CE484222325UL;
        foreach (byte b in bytes) h = (h ^ b) * 0x100000001B3UL;
        return h;
    }

    /// <param name="corrupt">A test fault (<c>cok-state corrupt</c>): one byte of this section's payload is flipped after its check
    /// was worked out.</param>
    public static byte[] Join(StateHeader header, IReadOnlyList<StateSection> sections, string? corrupt = null)
    {
        using var stream = new MemoryStream();
        using var w = new BinaryWriter(stream, Encoding.UTF8);
        w.Write(Magic);
        w.Write(header.Format);
        w.Write(header.MinReader);
        w.Write(header.ModVersion);
        w.Write(header.SavedDay);
        w.Write(sections.Count);
        foreach (StateSection section in sections)
        {
            w.Write(section.Name);
            w.Write(section.Payload.Length);
            w.Write(Check(section.Payload));
            if (section.Name == corrupt && section.Payload.Length > 0)
            {
                byte[] flipped = [.. section.Payload];
                flipped[^1] ^= 0xFF;
                w.Write(flipped);
            }
            else
            {
                w.Write(section.Payload);
            }
        }

        w.Flush();
        return stream.ToArray();
    }

    /// <summary>Header and sections of an entry, each section's check tested. Throws <see cref="StateNewerException"/> before it
    /// reads anything a newer layout may have changed, and <see cref="StateDamagedException"/> for the rest.</summary>
    public static (StateHeader Header, List<StateSection> Sections) Split(byte[] entry)
    {
        var c = new StateCursor(entry, 0, entry.Length, null);
        if (c.UInt32() != Magic) throw new StateDamagedException("wrong magic");

        ushort format = c.UInt16();
        ushort minReader = c.UInt16();
        if (minReader > Format) throw new StateNewerException($"format {format}, needs a reader of {minReader}; this build reads {Format}");

        var header = new StateHeader(format, minReader, c.Str(), c.Double());
        int count = c.Count();
        var sections = new List<StateSection>();
        for (int i = 0; i < count; i++)
        {
            string name = c.Str();
            int length = c.Count();
            ulong check = c.UInt64();
            byte[] payload = c.Bytes(length);
            if (Check(payload) != check) throw new StateDamagedException($"section {name}: wrong check");

            sections.Add(new StateSection(name, payload));
        }

        // The count of sections has no check of its own. No writer of this layout leaves bytes after the counted sections (a newer
        // build's section is inside the count), so bytes here mean a count that was damaged downwards: whole tables would come
        // back empty without this.
        if (!c.AtEnd) throw new StateDamagedException($"{c.Left} byte(s) after the last of {count} section(s)");

        return (header, sections);
    }
}

/// <summary>
/// A reading position in a stretch of bytes. The strict reads throw <see cref="StateDamagedException"/> when the stretch ends in
/// the middle of a value. The reads with a fallback are for the fields of a record: a record that ends early, at the border of a
/// field, was written by an older build, and the missing fields keep the value a new object has (design/state.md 2.2, "Defaults").
/// A number that is NaN or infinite is read as absent and counted in <see cref="StateNotes"/> (4.4).
/// </summary>
public sealed class StateCursor(byte[] data, int start, int end, StateNotes? notes)
{
    private static readonly UTF8Encoding Utf8 = new(false, true);

    private int _at = start;

    public bool AtEnd => _at >= end;

    public int Left => end - _at;

    private void Need(int bytes)
    {
        if (bytes < 0 || Left < bytes) throw new StateDamagedException("cut short");
    }

    // ---- strict ----

    public byte Byte()
    {
        Need(1);
        return data[_at++];
    }

    public bool Bool() => Byte() switch
    {
        0 => false,
        1 => true,
        byte other => throw new StateDamagedException($"a yes-or-no byte is {other}"),
    };

    public ushort UInt16()
    {
        Need(2);
        ushort value = BitConverter.ToUInt16(data, _at);
        _at += 2;
        return value;
    }

    public uint UInt32()
    {
        Need(4);
        uint value = BitConverter.ToUInt32(data, _at);
        _at += 4;
        return value;
    }

    public int Int32() => unchecked((int)UInt32());

    public ulong UInt64()
    {
        Need(8);
        ulong value = BitConverter.ToUInt64(data, _at);
        _at += 8;
        return value;
    }

    public long Int64() => unchecked((long)UInt64());

    /// <summary>The bits as they stand, NaN included.</summary>
    public float RawSingle() => BitConverter.Int32BitsToSingle(Int32());

    public double Double() => BitConverter.Int64BitsToDouble(Int64());

    /// <summary>A count or a length: never negative.</summary>
    public int Count()
    {
        int count = Int32();
        if (count < 0) throw new StateDamagedException("a negative count");

        return count;
    }

    /// <summary>A string as <c>BinaryWriter.Write(string)</c> writes it: its byte length in 7-bit groups, then UTF-8.</summary>
    public string Str()
    {
        int length = 0;
        for (int shift = 0; ; shift += 7)
        {
            if (shift > 28) throw new StateDamagedException("a string's length cannot be read");

            byte b = Byte();
            length |= (b & 0x7F) << shift;
            if ((b & 0x80) == 0) break;
        }

        Need(length);
        try
        {
            string text = Utf8.GetString(data, _at, length);
            _at += length;
            return text;
        }
        catch (ArgumentException)
        {
            throw new StateDamagedException("a string is not UTF-8");
        }
    }

    public byte[] Bytes(int count)
    {
        Need(count);
        byte[] bytes = data[_at..(_at + count)];
        _at += count;
        return bytes;
    }

    public byte[] Rest() => Bytes(Left);

    /// <summary>A record: its byte length, then its fields. The cursor returned ends where the record ends.</summary>
    public StateCursor Rec()
    {
        int length = Count();
        Need(length);
        var rec = new StateCursor(data, _at, _at + length, notes);
        _at += length;
        return rec;
    }

    // ---- fields of a record: a fallback when the record has ended ----

    public byte Byte(byte fallback) => AtEnd ? fallback : Byte();

    public bool Bool(bool fallback) => AtEnd ? fallback : Bool();

    public int Int32(int fallback) => AtEnd ? fallback : Int32();

    public long Int64(long fallback) => AtEnd ? fallback : Int64();

    public string Str(string fallback) => AtEnd ? fallback : Str();

    public double Double(double fallback, string what)
    {
        if (AtEnd) return fallback;

        double value = Double();
        if (double.IsFinite(value)) return value;

        notes?.NotFinite(what);
        return fallback;
    }

    /// <summary>A number of a table that is not finite: counted, and its entry left out by the caller.</summary>
    public void Note(string what) => notes?.NotFinite(what);

    private bool Present() => !AtEnd && Bool();

    public double? OptDouble(string what)
    {
        if (!Present()) return null;

        double value = Double();
        if (double.IsFinite(value)) return value;

        notes?.NotFinite(what);
        return null;
    }

    public float? OptSingle(string what)
    {
        if (!Present()) return null;

        float value = RawSingle();
        if (float.IsFinite(value)) return value;

        notes?.NotFinite(what);
        return null;
    }

    public long? OptInt64() => Present() ? Int64() : null;

    public ulong? OptUInt64() => Present() ? UInt64() : null;

    public int? OptInt32() => Present() ? Int32() : null;

    public bool? OptBool() => Present() ? Bool() : null;

    public string? OptStr() => Present() ? Str() : null;

    public (float, float, float)? Opt3(string what)
    {
        if (!Present()) return null;

        float a = RawSingle(), b = RawSingle(), c = RawSingle();
        if (float.IsFinite(a) && float.IsFinite(b) && float.IsFinite(c)) return (a, b, c);

        notes?.NotFinite(what);
        return null;
    }

    /// <summary>A record inside a record; null when the outer one has ended.</summary>
    public StateCursor? RecOrNone() => AtEnd ? null : Rec();

    public StateCursor? OptRec() => Present() ? Rec() : null;
}

/// <summary>What a read met that is not a fault of the stream: numbers that are not finite, each read as absent.</summary>
public sealed class StateNotes
{
    public int NotFiniteCount { get; private set; }

    public string? FirstNotFinite { get; private set; }

    public void NotFinite(string what)
    {
        NotFiniteCount++;
        FirstNotFinite ??= what;
    }
}
