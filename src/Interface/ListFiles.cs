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
