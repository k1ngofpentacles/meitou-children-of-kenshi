namespace MeitouChildrenOfKenshi;

/// <summary>
/// Everything of the mod that a save holds: the tables of design/state.md 2.1 as the stream of 2.2 carries them. The reader fills a
/// new one and hands it over only when every section was read, so a file that cannot be read never leaves half-filled tables.
/// Choice: one object for all tables. The design gives <c>CokWorld</c> each table as a member; it reaches them through this.
/// </summary>
public sealed class StateTables
{
    /// <summary>Every person the mod knows, in the ordinal order of the id's text.</summary>
    public SortedDictionary<PersonId, Person> People { get; } = [];

    /// <summary>Foreign keys that turned out to be somebody known (design/state.md 6.3).</summary>
    public SortedDictionary<string, PersonId> Aliases { get; } = new(StringComparer.Ordinal);

    /// <summary>The player's children and, with <see cref="Child.Npc"/> set, the children of the world the player has met. One table
    /// in memory, two sections in the save.</summary>
    public Dictionary<long, Child> Children { get; } = [];

    public Dictionary<long, Cycle> Women { get; } = [];

    public Dictionary<long, Genes> Genes { get; } = [];

    public Dictionary<long, KeptLook> Kept { get; } = [];

    /// <summary>Every character the import has looked at once. The only thing that prevents a second import.</summary>
    public SortedSet<long> Seen { get; } = [];

    public Dictionary<long, FamilyMarks> Families { get; } = [];

    /// <summary>The quest's hand-over (design/content.md 2.1; section quest). Set only when tables are made: <c>cok-state
    /// restart</c> gives the new, empty tables the quest of the old ones, which stays as it stands (design/state.md 4.4).</summary>
    public QuestState Quest { get; init; } = new();

    /// <summary>Each stranger that came of age, by lasting id, with the day it did (design/npc.md 2.1). It tells which of
    /// <see cref="Genes"/> belong to strangers, so that they can go when the person is gone for good.</summary>
    public Dictionary<long, double> NpcGrown { get; } = [];

    /// <summary>The day the ageing of children of the world was switched off; null while it is on (design/npc.md 4.8).
    /// Choice: it stands here beside the other saved values, and <c>CokWorld</c> has it as a member, as <see cref="NpcGrown"/>. The
    /// design saves it in the section npc and does not say which object holds it.</summary>
    public double? PausedDay { get; set; }

    /// <summary>The grown people of the player's that have aged (design/aging.md 8).</summary>
    public Dictionary<long, Aged> Aged { get; } = [];

    /// <summary>The day up to which they have aged; null while the setting is off, so that no time without it counts.</summary>
    public double? AgedTo { get; set; }

    /// <summary>Bytes after the fields of the one record of <c>npc</c>.</summary>
    public byte[] NpcTail { get; set; } = [];

    // The saved part of the clock (section misc).
    public double? LastDay { get; set; }

    public double? LastHour { get; set; }

    public double TestOffsetDays { get; set; }

    /// <summary>The name table as it was loaded, in its order. A write appends to a copy and never reorders, so an index inside
    /// bytes that this build keeps without understanding them stays right.</summary>
    public List<string> Names { get; } = [];

    /// <summary>Sections this build does not know, kept as bytes and written back in their place.</summary>
    public List<UnknownSection> Unknown { get; } = [];

    /// <summary>Bytes a newer build left after the last record of a section this build knows, by section name.
    /// Choice: kept and written back, like a record's tail; the design names only a record's tail and an unknown section.</summary>
    public SortedDictionary<string, byte[]> SectionTails { get; } = new(StringComparer.Ordinal);

    /// <summary>Bytes after the fields of the one record of <c>misc</c>.</summary>
    public byte[] MiscTail { get; set; } = [];

    // Of the header that was read; for the log only.
    public string ReadModVersion { get; set; } = "";

    public double ReadSavedDay { get; set; }

    public ushort ReadFormat { get; set; } = StateStream.Format;
}

/// <summary>A section kept as bytes. <see cref="After"/>: the last section this build knows that stood before it in the loaded
/// stream; null when it stood before all of them.</summary>
public sealed record UnknownSection(string Name, byte[] Payload, string? After);
