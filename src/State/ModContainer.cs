using System.Text;
using Meitou.Data.Save;

namespace MeitouChildrenOfKenshi;

/// <summary>What a data file gave.</summary>
/// <param name="Entry">The entry asked for, whole; null when none stood before the end, or before the fault.</param>
/// <param name="Fault">What is wrong with the file; null when it reads as a container.</param>
internal readonly record struct ContainerRead(byte[]? Entry, string? Fault);

/// <summary>
/// The mod's own reader of the file that holds a code mod's entries in a save (docs/formats/save.md, "Mod data"; design/state.md 4.3,
/// step 2): the engine's class for it, <c>ModSaveFile</c>, is internal. Used where the engine hands this mod nothing: at a load whose
/// file it could not read (4.2, step 2), and at a world import (<see cref="WorldImport"/>).
/// </summary>
internal static class ModContainer
{
    // The bytes "MTMD", read as a little-endian number.
    private const uint Magic = 0x444D544D;
    private const int Format = 1;

    /// <summary>Where the data file of a mod stands in the folder of a save.</summary>
    internal static string PathIn(string folder, string modId) => Path.Combine(folder, SaveFolder.ModDataDirectory, modId + ".dat");

    /// <summary>
    /// The entry of one system, and whether the file reads as a container. It never throws: what stood whole before a fault is given
    /// all the same. As the engine reads it: of two entries with one name the last counts, and what stands after the last entry is not
    /// looked at.
    /// </summary>
    internal static ContainerRead Read(byte[] file, string system)
    {
        byte[]? found = null;
        try
        {
            var c = new StateCursor(file, 0, file.Length, null);
            if (c.UInt32() != Magic) throw new StateDamagedException("not a file of a code mod");

            int format = c.Int32();
            if (format != Format) throw new StateDamagedException($"format {format} of the file, this build reads {Format}");

            for (int left = c.Count(); left > 0; left--)
            {
                string name = c.Str();
                byte[] data = c.Bytes(c.Count());
                if (name == system) found = data;
            }

            return new ContainerRead(found, null);
        }
        catch (StateDamagedException e)
        {
            return new ContainerRead(found, e.Message);
        }
    }

    /// <summary>The entry of one system out of a file that must be whole, or null when it has none: it throws for any fault, also for one
    /// behind the entry.</summary>
    internal static byte[]? Entry(byte[] file, string system)
    {
        ContainerRead read = Read(file, system);
        return read.Fault is { } fault ? throw new StateDamagedException(fault) : read.Entry;
    }

    /// <summary>The self-check <c>container</c> (design/tests.md 4.2; decision V145), on files made here.</summary>
    internal static IEnumerable<string> Check()
    {
        byte[] state = [7, 8, 9];
        byte[] whole = Make(Magic, Format, 2, ("other", [1]), ("state", state));

        static bool Gives(byte[] file, byte[]? entry, bool fault)
        {
            ContainerRead read = Read(file, "state");
            return read.Fault is not null == fault && (entry is null ? read.Entry is null : read.Entry is { } got && got.AsSpan().SequenceEqual(entry));
        }

        if (!Gives(whole, state, false)) yield return "a whole file with the entry";
        if (!Gives(Make(Magic, Format, 1, ("other", [1])), null, false)) yield return "a whole file without the entry";
        if (!Gives(Make(Magic, Format, 1, ("state", [])), [], false)) yield return "a whole file whose entry has zero bytes";
        if (!Gives(Make(Magic, Format, 2, ("state", state), ("other", [1, 2]))[..^1], state, true)) yield return "a file damaged behind the whole entry";
        if (!Gives(Make(Magic + 1, Format, 1, ("state", state)), null, true)) yield return "a wrong magic";
        if (!Gives(Make(Magic, Format + 1, 1, ("state", state)), null, true)) yield return "another format number";
        for (int length = 0; length < whole.Length; length++)
        {
            if (!Gives(whole[..length], null, true)) yield return $"a file cut short to {length} of {whole.Length} bytes, before the entry is whole";
        }
    }

    private static byte[] Make(uint magic, int format, int count, params (string Name, byte[] Data)[] entries)
    {
        using var stream = new MemoryStream();
        using var w = new BinaryWriter(stream, Encoding.UTF8);
        w.Write(magic);
        w.Write(format);
        w.Write(count);
        foreach ((string name, byte[] data) in entries)
        {
            w.Write(name);
            w.Write(data.Length);
            w.Write(data);
        }

        w.Flush();
        return stream.ToArray();
    }
}
