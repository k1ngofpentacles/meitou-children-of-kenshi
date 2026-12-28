using System.Buffers.Binary;
using System.Text;

namespace MeitouChildrenOfKenshi;

/// <summary>What <c>cok-state cut</c> does to this mod's data file in the next save that is written, for a test of decision V145.</summary>
public enum DataFileFault
{
    None,

    /// <summary>Cut short before the entry <c>state</c> is whole.</summary>
    Cut,

    /// <summary>The entry <c>state</c> stays whole, and what follows it is cut short.</summary>
    CutBehind,
}

/// <summary>
/// Damages the data file of a save on disk, between the save and the load (design/state.md 10.4: "it cuts the data file of a save short on
/// disk"). The scenario runner has no step for it, and what the mod itself writes is only an entry of the file.
/// </summary>
internal static class DataFileFaults
{
    /// <summary>From the engine's listener for a written save, on the host's thread: it touches no world.</summary>
    internal static void SaveWritten(CokHost host, string folder)
    {
        DataFileFault fault = host.TakeDataFileFault();
        if (fault == DataFileFault.None) return;

        // A throw would take the listener out for the rest of the run, and say so without the mod's prefix.
        string name = Path.GetFileName(Path.TrimEndingDirectorySeparator(folder));
        try
        {
            string path = ModContainer.PathIn(folder, host.ModId);
            byte[] whole = File.ReadAllBytes(path);
            byte[] damaged = Damaged(whole, fault);
            File.WriteAllBytes(path, damaged);
            host.Log($"test: the data file of the save {name} damaged ({(fault == DataFileFault.Cut ? "cut" : "cut behind")}): {whole.Length} bytes before, {damaged.Length} now");
        }
        catch (Exception e)
        {
            host.Log($"test: damaging the data file of the save {name} failed: {e.GetType().Name}: {e.Message.ReplaceLineEndings(" ")}");
        }
    }

    /// <summary>The file with the fault in it. It is one the engine has just written, whose entry <c>state</c> stands last: this mod has one system.</summary>
    internal static byte[] Damaged(byte[] whole, DataFileFault fault)
    {
        if (fault == DataFileFault.Cut) return whole[..(whole.Length / 2)];

        // One more entry is counted, and it says more bytes than there are.
        byte[] damaged = [.. whole, 5, .. Encoding.UTF8.GetBytes("later"), 100, 0, 0, 0, 1, 2, 3];
        Span<byte> count = damaged.AsSpan(8, 4);
        BinaryPrimitives.WriteInt32LittleEndian(count, BinaryPrimitives.ReadInt32LittleEndian(count) + 1);
        return damaged;
    }
}
