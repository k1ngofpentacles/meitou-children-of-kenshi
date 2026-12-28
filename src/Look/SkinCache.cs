using System.Collections.Concurrent;
using System.Globalization;

namespace MeitouChildrenOfKenshi;

/// <summary>
/// The folder of the face skin's made files between two starts of the game (design/faceskin.md 3.9). It is cleaned once, at the
/// start, before any look is built, and never while the game runs: the engine reads an idle texture from the disk again. The last
/// use of each file is kept in a small index beside them, a line for each file's first use in a session, written away from the
/// thread that builds the look (no hook for the closing of the game was found).
/// </summary>
internal static class SkinCache
{
    /// <summary>A file not used for this long, in real time, is deleted at the start.</summary>
    internal const int KeepDays = 30;

    /// <summary>Above this the least recently used go, at the start only: a session's own files can lie above it.</summary>
    internal const long TrimBytes = 400 * Megabyte;

    // 341 files of 1024 x 1024 with a full chain are the design's "455 MB": its MB is 1024 x 1024 bytes.
    private const long Megabyte = 1024 * 1024;

    /// <summary>Choice: the index's name and form; the design says "a small index file beside them". A line is the time of a use in
    /// UTC, a blank and the file's name; of two lines for one file the later time counts.</summary>
    internal const string IndexName = "last-used.txt";

    private const string TimeForm = "yyyy-MM-dd'T'HH:mm:ss'Z'";

    private static readonly ConcurrentDictionary<string, bool> UsedNow = new(StringComparer.OrdinalIgnoreCase);
    private static readonly Lock IndexLock = new();
    private static Action<Action>? _run;

    private sealed record Made(string Path, long Bytes, DateTime Last);

    /// <summary>
    /// The start: cleans the folder, checks every file left and enters it in the table, and says one line. A fault in the cleaning
    /// costs the cleaning only. Returns how many whole files were found.
    /// </summary>
    internal static int Open(string folder, MadeFiles files)
    {
        UsedNow.Clear();
        _run = static work => Task.Run(work);
        int removed = 0;
        try
        {
            removed = Clean(folder, DateTime.UtcNow, FaceSkin.AlgorithmVersion, TrimBytes);
        }
        catch (Exception e)
        {
            // Choice: the line; the design has none for a folder that cannot be cleaned.
            FaceSkin.Say($"[cok] skin: cache not cleaned ({e.GetType().Name}: {e.Message.ReplaceLineEndings(" ")})");
        }

        int before = Files(folder);
        int found = SkinMaps.FindMade(folder, files);
        int left = Files(folder);

        // Choice: a file cut short, which FindMade deletes, is counted among the removed.
        removed += before - left;
        FaceSkin.Say(string.Create(CultureInfo.InvariantCulture, $"[cok] skin: cache {left} files, {Count(folder).Bytes / (double)Megabyte:0.0} MB, removed {removed}"));
        return found;
    }

    /// <summary>
    /// The three rules in their order: another algorithm version; not used for <see cref="KeepDays"/>; and while the rest is above
    /// <paramref name="trim"/>, the least recently used. Only files with this mod's words in their names are touched. Returns how many
    /// were deleted.
    /// Choice: a temporary file that a crash left behind has no name of its own rule; it goes by the second and the third.
    /// </summary>
    internal static int Clean(string folder, DateTime now, int version, long trim)
    {
        if (!Directory.Exists(folder)) return 0;

        Dictionary<string, DateTime> index = ReadIndex(folder);
        int removed = 0;
        var kept = new List<Made>();
        foreach (FileInfo file in new DirectoryInfo(folder).EnumerateFiles())
        {
            if (!IsVariant(file.Name) && !IsMask(file.Name) && !IsRelief(file.Name)) continue;

            // Choice: a file the index does not know (made and never drawn, or put there by a test) counts from the day it was made. A
            // copied file keeps the write time of its original, so the later of the two times is taken. A time after now is now: the
            // clock of the machine was wrong then.
            DateTime last = index.TryGetValue(file.Name, out DateTime used) ? used
                : file.CreationTimeUtc > file.LastWriteTimeUtc ? file.CreationTimeUtc : file.LastWriteTimeUtc;
            if (last > now) last = now;

            bool finished = file.Name.EndsWith(".dds", StringComparison.OrdinalIgnoreCase);
            if ((finished && VersionOf(file.Name) != version) || now - last > TimeSpan.FromDays(KeepDays))
            {
                if (Delete(file.FullName))
                {
                    removed++;
                    continue;
                }
            }

            kept.Add(new Made(file.FullName, file.Length, last));
        }

        long total = kept.Sum(static f => f.Bytes);

        // By name among those of one time, so that the same folder is always cleaned the same way.
        foreach (Made file in kept.OrderBy(static f => f.Last).ThenBy(static f => f.Path, StringComparer.Ordinal).ToArray())
        {
            if (total <= trim) break;
            if (!Delete(file.Path)) continue;

            total -= file.Bytes;
            removed++;
            kept.Remove(file);
        }

        WriteIndex(folder, kept);
        return removed;
    }

    /// <summary>A look names this file: its first use in a session is written down, on a worker. Without <see cref="Open"/> (a test)
    /// nothing is written.</summary>
    internal static void Used(string path)
    {
        if (_run is not { } run || !UsedNow.TryAdd(path, true)) return;

        run(() =>
        {
            try
            {
                string line = Line(DateTime.UtcNow, Path.GetFileName(path));
                lock (IndexLock) File.AppendAllText(Path.Combine(Path.GetDirectoryName(path)!, IndexName), line);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                // The file is then as old as its last line, at worst made again one day.
            }
        });
    }

    /// <summary>The files in the folder by kind, and their bytes together (<c>cok-skin-cache</c>). Finished files only.</summary>
    internal static (int Variants, int Masks, int Reliefs, long Bytes) Count(string folder)
    {
        int variants = 0, masks = 0, reliefs = 0;
        long bytes = 0;
        if (!Directory.Exists(folder)) return default;

        foreach (FileInfo file in new DirectoryInfo(folder).EnumerateFiles("*.dds"))
        {
            if (IsVariant(file.Name)) variants++;
            else if (IsMask(file.Name)) masks++;
            else if (IsRelief(file.Name)) reliefs++;
            else continue;

            bytes += file.Length;
        }

        return (variants, masks, reliefs, bytes);
    }

    private static int Files(string folder) => Count(folder) is var (variants, masks, reliefs, _) ? variants + masks + reliefs : 0;

    /// <summary>For a test without a game: nothing used yet, and who writes the index (null: nobody).</summary>
    internal static void ForTest(Action<Action>? run)
    {
        UsedNow.Clear();
        _run = run;
    }

    private static bool IsVariant(string name) => name.Contains(FaceSkin.VariantWord, StringComparison.OrdinalIgnoreCase);

    private static bool IsRelief(string name) => name.Contains(FaceSkin.ReliefWord, StringComparison.OrdinalIgnoreCase);

    private static bool IsMask(string name) => name.Contains(FaceSkin.MaskWord, StringComparison.OrdinalIgnoreCase);

    /// <summary>The number after <c>.a</c> at the end of a finished file's name; -1 when there is none, which is no version of ours.</summary>
    private static int VersionOf(string name)
    {
        string stem = Path.GetFileNameWithoutExtension(name);
        int at = stem.LastIndexOf(".a", StringComparison.OrdinalIgnoreCase);
        return at >= 0 && int.TryParse(stem.AsSpan(at + 2), NumberStyles.None, CultureInfo.InvariantCulture, out int version) ? version : -1;
    }

    private static bool Delete(string path)
    {
        try
        {
            File.Delete(path);
            return true;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return false;   // Somebody holds it; the next start tries again.
        }
    }

    private static string Line(DateTime time, string name) => $"{time.ToString(TimeForm, CultureInfo.InvariantCulture)} {name}\n";

    private static Dictionary<string, DateTime> ReadIndex(string folder)
    {
        var index = new Dictionary<string, DateTime>(StringComparer.OrdinalIgnoreCase);
        string path = Path.Combine(folder, IndexName);
        if (!File.Exists(path)) return index;

        // A line that is no such line, as one cut short by a crash, is passed over.
        foreach (string line in File.ReadLines(path))
        {
            int blank = line.IndexOf(' ');
            if (blank <= 0 || !DateTime.TryParseExact(line.AsSpan(0, blank), TimeForm, CultureInfo.InvariantCulture,
                    DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal, out DateTime time)) continue;

            string name = line[(blank + 1)..];
            if (!index.TryGetValue(name, out DateTime before) || time > before) index[name] = time;
        }

        return index;
    }

    /// <summary>The index anew, one line a file that is still there.</summary>
    private static void WriteIndex(string folder, List<Made> kept)
    {
        string path = Path.Combine(folder, IndexName), temp = path + ".tmp";
        if (kept.Count == 0 && !File.Exists(path)) return;

        File.WriteAllText(temp, string.Concat(kept.OrderBy(static f => f.Path, StringComparer.Ordinal).Select(static f => Line(f.Last, Path.GetFileName(f.Path)))));
        File.Move(temp, path, overwrite: true);
    }
}
