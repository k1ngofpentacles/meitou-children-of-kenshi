using System.Numerics;

namespace MeitouChildrenOfKenshi;

/// <summary>
/// A person of the family tree (design/00-core.md, "Identity"; design/state.md 2.1). Never removed: lineage needs the dead and the
/// dismissed. All fields are saved.
/// </summary>
public sealed class Person(PersonId id)
{
    /// <summary>Set anew only by the replacement of ids after a world import (design/state.md 4.3, step 5).</summary>
    public PersonId Id { get; internal set; } = id;

    /// <summary>The name at last sight.</summary>
    public string Name { get; set; } = "";

    /// <summary>Null for a person known only by a key.</summary>
    public bool? Female { get; set; }

    /// <summary>The string id of the race record the person has now.</summary>
    public string? RaceKey { get; set; }

    public PersonId? Father { get; set; }

    public PersonId? Mother { get; set; }

    public double? BornDay { get; set; }

    public bool Dead { get; set; }

    /// <summary>Ancestors known only from an ancestry string, with their depth, 1 to 4. Null and empty are saved alike.</summary>
    public Dictionary<PersonId, int>? Known { get; set; }

    /// <summary>A parent's name as the original stored it, used only while <see cref="Father"/> is null.</summary>
    public string? FatherText { get; set; }

    public string? MotherText { get; set; }

    public byte[] Tail { get; set; } = [];
}

/// <summary>
/// A grown character's inherited targets, kept for good (design/00-core.md; design/state.md 2.1). The entry matters even when it is
/// empty: a character with one is never tagged and never held again.
/// </summary>
public sealed class Genes(long lasting) : ISkinState
{
    /// <summary>The id it is saved under. Set anew only by the replacement of ids after a world import (design/state.md 4.3, step 5).</summary>
    public long Lasting { get; internal set; } = lasting;

    /// <summary>Read slider by slider; a name that is missing is read from the kept look.</summary>
    public Dictionary<string, float> Targets { get; } = new(StringComparer.Ordinal);

    public (float Colour, float Saturation, float Brightness)? Hair { get; set; }

    public Vector3? Skin { get; set; }

    /// <summary>Only a record of what happened.</summary>
    public Dictionary<string, float> StatBonus { get; } = new(StringComparer.Ordinal);

    /// <summary>Null: no skin state, and the five fields after it mean nothing. So it is for everybody grown at the import (answer 96).</summary>
    public float? Freckles { get; set; }

    public byte Pattern { get; set; }

    public sbyte BeardShift { get; set; }

    public bool Female { get; set; }

    public double MaturedDay { get; set; }

    public double YearDays { get; set; }

    /// <summary>The number of the grown eye, as <see cref="Child.GrownEye"/>, for life. Not one of the five after
    /// <see cref="Freckles"/>: it counts without a skin state too (design/state.md 2.1; V90).</summary>
    public byte GrownEye { get; set; }

    public byte[] Tail { get; set; } = [];
}

/// <summary>
/// What an adult of the player's passes on in looks, taken once and never changed (answer 128; design/state.md 2.1). Only
/// <c>ParentValues.Read</c> reads it; nothing draws from it.
/// </summary>
public sealed class KeptLook(long lasting) : ISkinState
{
    /// <summary>The id it is saved under. Set anew only by the replacement of ids after a world import (design/state.md 4.3, step 5).</summary>
    public long Lasting { get; internal set; } = lasting;

    /// <summary>All numbers of the look record except the originals' own keys.</summary>
    public Dictionary<string, float> Floats { get; } = new(StringComparer.Ordinal);

    public Vector3? Skin { get; set; }

    /// <summary>The record's <c>head</c>, for the eyes.</summary>
    public string? Head { get; set; }

    /// <summary>The founder's roll. Null: the character's <see cref="Genes"/> have a skin state, which counts instead.</summary>
    public float? Freckles { get; set; }

    public byte Pattern { get; set; }

    public sbyte BeardShift { get; set; }

    /// <summary><c>Clock.Day</c> when it was taken. No rule reads it.</summary>
    public double TakenDay { get; set; }

    public byte[] Tail { get; set; } = [];
}

/// <summary>
/// A grown person of the player's that has aged, or one that left the player and goes on aging (design/aging.md 8). Who died of age is never removed: the family tree tells what it
/// died of. All fields are saved.
/// </summary>
public sealed class Aged(long lasting)
{
    /// <summary>The id it is saved under. Set anew only by the replacement of ids after a world import (design/state.md 4.3, step 5).</summary>
    public long Lasting { get; internal set; } = lasting;

    /// <summary>Its age; for who died of it the age at death.</summary>
    public double Years { get; set; }

    /// <summary>The age of its body: that of the person, less what training has held back.</summary>
    public double Body { get; set; }

    /// <summary>The age of its heart and vessels, by which the blood thins: as the body's, but how strong it is counts too.</summary>
    public double Heart { get; set; }

    /// <summary>How far its blood has thinned: 0 up to the end of middle age, 1 on the day it dies.</summary>
    public double Thinned { get; set; }

    /// <summary>Whether what age takes is taken off its stats now.</summary>
    public bool InForce { get; set; }

    /// <summary>By stat name: while it is in force the best the stat ever was, else what was given back when aging was switched off.</summary>
    public Dictionary<string, float> Full { get; } = new(StringComparer.Ordinal);

    /// <summary>By stat name: the age it was at that best, from which on age takes something of it.</summary>
    public Dictionary<string, float> BestAge { get; } = new(StringComparer.Ordinal);

    /// <summary>By stat name: where it stood lowest since all that can be won back was last won back. The price of the next level counts from there.</summary>
    public Dictionary<string, float> Low { get; } = new(StringComparer.Ordinal);

    public NaturalCause Cause { get; set; }

    /// <summary>It is not with the player and not in the world: its levels are those of <see cref="Now"/>, and the game's own stand where they were when it was last there. Of who died of
    /// age meanwhile: its body does not know of it yet.</summary>
    public bool Away { get; set; }

    /// <summary>By stat name: the levels of who left the player, as of its last step. Empty for who is with the player, and for who was never seen grown.</summary>
    public Dictionary<string, float> Now { get; } = new(StringComparer.Ordinal);

    /// <summary>How fast its blood thins by the limbs it was last seen with (<see cref="AgingMath.Pace"/>), and whether a leg was gone. Only of who left the player.</summary>
    public double Pace { get; set; } = 1;

    public bool LegLost { get; set; }

    /// <summary>The string id of the race it was last seen with, which says how long its years are. Only of who left the player; empty for who is with it.</summary>
    public string Race { get; set; } = "";

    public byte[] Tail { get; set; } = [];
}

/// <summary>What the start-family rule has done for a character (design/state.md 2.1; design/childhood.md 2.3).</summary>
public sealed class FamilyMarks
{
    /// <summary>Member of a group that was linked or left out.</summary>
    public bool Done { get; set; }

    /// <summary>On a child of a named family: the parents it was linked to. Ordinal order of the text.</summary>
    public SortedSet<PersonId> LinkedParents { get; } = [];

    /// <summary>On a parent of a named family: template ids of the children it has had with it in the squad.</summary>
    public SortedSet<string> LinkedKids { get; } = new(StringComparer.Ordinal);

    public byte[] Tail { get; set; } = [];
}
