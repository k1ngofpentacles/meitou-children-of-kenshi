using System.Text;
using Meitou.Localisation;

namespace MeitouChildrenOfKenshi;

/// <summary>
/// The host's side of the list file (design/interface.md 3.6): where the player's <c>lists.txt</c> is, reading it at the start and
/// when the page's button was pressed, and reading another file for a test (<c>cok-lists</c>). The lists of a reading go into
/// the settings store, which lays them into every snapshot until the next reading.
/// </summary>
public sealed class ListFiles(SettingsStore store, Action<string> log)
{
    internal const string NotRead = "lists.txt could not be read (see the log).";

    internal const string WasRead = "lists.txt read.";

    internal const string ReadWithErrors = "lists.txt read; {1} of its lists had errors (see the log).";

    // Set by the page's button on the interface thread, taken by the next frame callback.
    private int _reread;

    /// <summary>The player's own <c>lists.txt</c>; null where there is none (a test without a data folder).</summary>
    public string? OwnPath { get; set; }

    /// <summary>The notice in the game's language: the engine asks only its own catalogue for a text a mod posts.</summary>
    public Func<string, object?[], string> Tr { get; set; } = Loc.Format;

    /// <summary>Whether an id names a character template of the loaded data; null: not asked.</summary>
    public Func<string, bool>? IsTemplate { get; set; }

    /// <summary>
    /// Reads the player's file, which is first written with the shipped lists when it is missing. Null when there is no such file
    /// here or it could not be read: the lists then stay as they are, and the log says why.
    /// </summary>
    public ListReading? ReadOwn()
    {
        if (OwnPath is not { } path) return null;

        try
        {
            if (!File.Exists(path))
            {
                Directory.CreateDirectory(Path.GetDirectoryName(path)!);

                // Written beside it and then named: a writing that fails half-way leaves no lists.txt, and not an empty one that
                // would be read as the player's own and never be written again.
                string aside = path + ".new";
                File.WriteAllText(aside, ListFile.ShippedText);
                File.Move(aside, path);
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            // There is no lists.txt then, so the reading below fails and says so; the next one tries again.
            _ = e;
        }

        return Read(path, log);
    }

    /// <summary>Reads one list file; each of its log lines goes to <paramref name="say"/>, without a prefix. Null when the file
    /// could not be opened: nothing is changed then.</summary>
    public ListReading? Read(string path, Action<string> say)
    {
        string text;
        try
        {
            text = File.ReadAllText(path);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            say($"lists: {path} could not be read: {e.Message.ReplaceLineEndings(" ")}");
            return null;
        }

        ListReading reading = ListFile.Parse(text, IsTemplate);
        foreach (string line in reading.Log) say(line);
        store.SetLists(reading);
        return reading;
    }

    /// <summary>
    /// Writes the lists of the originals' settings file into the player's <c>lists.txt</c> (design/interface.md 3.7, step 7), each only
    /// where the file still has the shipped one. The headings whose list is the player's own are left alone and returned. Null, with a
    /// line in the log, when the file could not be read or written: then nothing in it has changed.
    /// </summary>
    /// <param name="lists">By heading, each list as <see cref="ListReading.Of"/> gives it.</param>
    public IReadOnlySet<string>? Import(IReadOnlyDictionary<string, object> lists, Action<string> say)
    {
        try
        {
            if (OwnPath is not { } path) throw new IOException("the mod has no data folder");

            // Strict: bytes that are no text would come back as question marks in the player's own comments.
            string old;
            Encoding encoding;
            using (var reader = new StreamReader(path, new UTF8Encoding(false, throwOnInvalidBytes: true), detectEncodingFromByteOrderMarks: true))
            {
                old = reader.ReadToEnd();
                encoding = reader.CurrentEncoding;
            }

            HashSet<string> own = [.. lists.Keys.Where(heading => !ListFile.StillShipped(old, heading))];
            string text = old;
            foreach ((string heading, object list) in lists)
            {
                if (!own.Contains(heading)) text = ListFile.Put(text, heading, list);
            }

            if (text != old)
            {
                // Beside it and then named, as in ReadOwn: a writing that fails half-way leaves the player's file whole.
                string aside = path + ".new";
                File.WriteAllText(aside, text, encoding);
                File.Move(aside, path, overwrite: true);
            }

            return own;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            say($"config: the lists could not be written into {ListFile.FileName}: {e.Message.ReplaceLineEndings(" ")}");
            return null;
        }
    }

    /// <summary>The page's button "Read lists.txt again". It runs on the interface thread, so it only sets a flag.</summary>
    public void AskReread() => Interlocked.Exchange(ref _reread, 1);

    /// <summary>The frame callback's part: the file is read again when the button was pressed. Returns the notice to show and
    /// whether it is an error; null when nothing was asked.</summary>
    public (string Text, bool Error)? OnFrame()
    {
        if (Interlocked.Exchange(ref _reread, 0) == 0) return null;

        if (ReadOwn() is not { } reading) return (Tr(NotRead, []), true);

        return (reading.WithErrors == 0 ? Tr(WasRead, []) : Tr(ReadWithErrors, [reading.WithErrors]), false);
    }
}
