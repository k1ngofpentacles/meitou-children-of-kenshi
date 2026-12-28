namespace MeitouChildrenOfKenshi;

/// <summary>
/// What a child of the world has beside the fields every child has, once the player has met it (design/npc.md 2.1). A
/// <see cref="Child"/> with this part is saved in the section <c>npc</c> and not in <c>children</c>. It holds no rule:
/// <c>NpcChildren</c> changes it and raises <c>CokWorld.Revision</c>.
/// </summary>
public sealed class NpcPart
{
    /// <summary><c>Clock.Day</c> at the first meeting, or at the moment a former child left the player.</summary>
    public double MetDay { get; set; }

    /// <summary>The last step whose look and ramps have been applied, or the one it stood at when it was met; 0 to 19.</summary>
    public int AppliedStep { get; set; }

    /// <summary>True for one that was a child of the player's and left; false for a stranger.</summary>
    public bool Former { get; set; }

    /// <summary>The mod has drawn this child: before the meeting, as every child of the world (answer 217), or at a step. False while it has the look the
    /// engine rolled.</summary>
    public bool Shown { get; set; }

    /// <summary>How fast a stranger's days count while it is away (answers 123 and 134; V12): drawn once at the meeting, saved, and
    /// never worked out again. 1 for a former child.
    /// Choice: 1 for a new object too, and so for a record that ends before the field and for a number that is not finite.
    /// design/state.md 2.2 has 0 for a number its list of defaults does not name, and npc.md 2.2, which owns the fields, names none:
    /// with 0 the child would not grow while it is away.</summary>
    public double Pace { get; set; } = 1;

    /// <summary>The day a stranger went away. Null while it is loaded, and always for a former child (design/npc.md 4.9).</summary>
    public double? AwaySince { get; set; }

    /// <summary>Not saved: the day from which a waiting entry of the queue of rebuilds is handled even in view; NaN when nothing
    /// waits. It steers a rule, so <c>NpcChildren</c> adds it to the state hash (design/npc.md 2.1).</summary>
    public double WaitUntil { get; set; } = double.NaN;

    /// <summary>Bytes of this record that a newer build wrote after the fields this build knows. Written back after them.</summary>
    public byte[] Tail { get; set; } = [];
}
