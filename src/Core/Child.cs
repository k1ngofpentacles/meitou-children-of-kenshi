using System.Numerics;
using Meitou.Data.Fcs;

namespace MeitouChildrenOfKenshi;

/// <summary>The one state of a child, in place of the originals' marks (design/growth.md 2.3). The numbers are saved.</summary>
public enum Phase : byte
{
    /// <summary>Early Childhood.</summary>
    Held = 1,
    Growing = 2,

    /// <summary>Grown and still in the child race: a race change that failed, is refused by the race file, or is held by a mark.</summary>
    Grown = 3,

    /// <summary>Stage 2: carried in arms, from the birth until the joining, when the phase becomes <see cref="Held"/> (decision V78 b).
    /// Only a child born here is one, so the import never gives it. A build of stage 1 does not know the number: a save this build
    /// writes needs a newer reader (<see cref="StateStream.MinReader"/>).</summary>
    Infant = 4,
}

/// <summary>
/// What the originals kept as marks, as named booleans (design/state.md 2.1). Saved as the set of the names that are true, so the
/// numbers here are free to change and a name is not.
/// </summary>
[Flags]
public enum ChildFlags
{
    None = 0,

    /// <summary>Growth: the last try at the race change failed.</summary>
    SwapFailed = 1 << 0,

    /// <summary>Growth was stopped by <c>cok-untag</c>.</summary>
    GrowthOff = 1 << 1,

    /// <summary>Childhood: the full goals of the static sliders are in <see cref="Child.Rule"/>.</summary>
    FollowFinal = 1 << 2,

    /// <summary>Childhood: inheritance has been done. It is never done twice.</summary>
    Inherited = 1 << 3,

    /// <summary>The child's adult look was made on the starting child's page (V22). A working name of design/state.md 2.1.</summary>
    PageLook = 1 << 4,

    /// <summary>Set by the import only: the child was held in Early Childhood in Kenshi.</summary>
    Released = 1 << 5,

    /// <summary>Set by the import only: a start family linked this child in Kenshi and it has inherited nothing yet (answer 118).</summary>
    LinkedInKenshi = 1 << 6,

    /// <summary>The newborn values were written (decision V74 d). Set by a birth, cleared at the release and by "finish now".</summary>
    Preset = 1 << 7,

    /// <summary>Stage 2: the free screen for this child's hair style and name is still to come (answer 241; decision V143 B). Set
    /// when a child of a birth joins, cleared when the editor has opened. The import never sets it.</summary>
    NameDue = 1 << 8,

    /// <summary>Stage 3: born to a mother who is not the player's, and not yet out of the player's faction and in the squad it belongs in
    /// (design/conception.md 3.13; V223). Saved (design/state.md 2.1), because a save made in the one tick between the two loses the order by which it leaves.</summary>
    Leaving = 1 << 9,

    /// <summary>It ran from enemies and is to go back to safety, or is on its way (design/childhood.md 4.12 p; answer 530). Saved, so that a child does not
    /// stand in the wild after a load. An older build keeps the name and does nothing by it.</summary>
    Returning = 1 << 10,
}

/// <summary>Why a child that a mark keeps a child became <see cref="Phase.Grown"/> (decision V74). The numbers are saved.</summary>
public enum GrownBy : byte
{
    None = 0,

    /// <summary>It became grown here because a mark "full" stood.</summary>
    Mark = 1,

    /// <summary>It arrived mature in a child race from a Kenshi save, and no mark stands here.</summary>
    KenshiMark = 2,
}

/// <summary>The skin state every bearer keeps under the same three names (design/faceskin.md 3.1).</summary>
public interface ISkinState
{
    /// <summary>The level, 0 to 1. Null: no skin state, and the other two mean nothing.</summary>
    float? Freckles { get; set; }

    /// <summary>Which pattern, 0 to 7.</summary>
    byte Pattern { get; set; }

    /// <summary>Boys: the beard shading comes earlier (1), on time (0) or later (-1).</summary>
    sbyte BeardShift { get; set; }
}

/// <summary>
/// A newborn's look while its birth fills it, before it goes into the live record: the tables of the record that are filled when a newborn's look is
/// put on. The mark of an infant is not in it. The order in which the record had its keys is not kept; the order of the references under one key is.
/// </summary>
public sealed class NewbornLook
{
    public Dictionary<string, float> Floats { get; } = new(StringComparer.Ordinal);

    public Dictionary<string, string> Strings { get; } = new(StringComparer.Ordinal);

    public Dictionary<string, bool> Bools { get; } = new(StringComparer.Ordinal);

    /// <summary>The record's <c>Vector3S</c>.</summary>
    public Dictionary<string, Vector3> Vectors { get; } = new(StringComparer.Ordinal);

    public Dictionary<string, List<FcsReference>> References { get; } = new(StringComparer.Ordinal);
}

/// <summary>
/// A child the mod tracks, by lasting id (design/00-core.md, "A child"; the full list of fields is design/state.md 2.1, their meaning
/// is in the owning area's file). Every field is saved unless it says otherwise, in the order of design/state.md 2.2 with the four
/// fields of decisions V73 and V74, <see cref="GrownEye"/> of V90 and, after it, the infant's five fields of V78 b. It holds no
/// rule: areas change it and raise <c>CokWorld.Revision</c>.
/// </summary>
public sealed class Child(long lasting) : ISkinState
{
    /// <summary>The id it is saved under. Set anew only by the replacement of ids after a world import (design/state.md 4.3, step 5).</summary>
    public long Lasting { get; internal set; } = lasting;

    public Phase Phase { get; set; } = Phase.Growing;

    /// <summary><c>cold.RecordId</c> at first sight. It finds the override without the character being loaded.</summary>
    public string TemplateId { get; set; } = "";

    /// <summary>String id of the child race record whose entry grows it.</summary>
    public string RaceKey { get; set; } = "";

    public bool Female { get; set; }

    // The two clocks of the originals.
    public double? HoldBornDay { get; set; }

    public double? GrowthBornDay { get; set; }

    // Growth.
    public double? LastGrowthDay { get; set; }

    public double DaysInForce { get; set; }

    public double? GrowthDaysOverride { get; set; }

    /// <summary>Null: not rolled yet, or to be rolled anew.</summary>
    public DrawKind? RollKind { get; set; }

    public long RollEntity { get; set; }

    /// <summary>-1: never rolled. Kept when <see cref="RollKind"/> goes back to null; it only ever goes up.</summary>
    public long RollIndex { get; set; } = -1;

    /// <summary>The slider values as the originals' rules compute them. Not drawn, except for sliders the child model has no row for.</summary>
    public Dictionary<string, float> Rule { get; } = new(StringComparer.Ordinal);

    public Dictionary<string, float> Start { get; } = new(StringComparer.Ordinal);

    public Dictionary<string, float> Target { get; } = new(StringComparer.Ordinal);

    /// <summary>The inherited goals; empty for a child with no parents here.</summary>
    public Dictionary<string, float> Goal { get; } = new(StringComparer.Ordinal);

    /// <summary>The ramp's bookkeeping: the multiplier really applied last, per group (<see cref="StatNames.Groups"/>). A missing group means 1.</summary>
    public Dictionary<string, float> Stats { get; } = new(StringComparer.Ordinal);

    // Childhood.
    /// <summary>0: never held, or not reckoned yet.</summary>
    public double HoldDaysInForce { get; set; }

    public double? LastHoldDay { get; set; }

    public double? HoldDaysOverride { get; set; }

    /// <summary>The multiplier now inside the seven reduced stats. Null means 1.</summary>
    public float? HoldStatMult { get; set; }

    public double? ReleaseDay { get; set; }

    public float? FollowStartProgress { get; set; }

    public double? LastFollowDay { get; set; }

    public Dictionary<string, float> FollowFrom { get; } = new(StringComparer.Ordinal);

    /// <summary>Per stat name (33), what was inherited, before any multiplier.</summary>
    public Dictionary<string, float> StatBonus { get; } = new(StringComparer.Ordinal);

    /// <summary>The inherited hair colour. Set at a birth; a family link leaves it null. Once the player has chosen another one it is
    /// that one, and the colour of before is <see cref="BornHair"/>.</summary>
    public (float Colour, float Saturation, float Brightness)? Hair { get; set; }

    public Vector3? Skin { get; set; }

    public ChildFlags Flags { get; set; }

    /// <summary>Flag names a newer build saved and this one does not know. Kept and written back.
    /// Choice: design/state.md 2.2 says "set str flags that are true" and that a record only grows at its end; it does not say what
    /// an older build does with a name it does not know. Dropping it would destroy what the newer build stored.</summary>
    public SortedSet<string> UnknownFlags { get; } = new(StringComparer.Ordinal);

    public ChildModelState Model { get; } = new();

    public float? Freckles { get; set; }

    public byte Pattern { get; set; }

    public sbyte BeardShift { get; set; }

    public GrownBy GrownBy { get; set; }

    /// <summary>Drawn at the birth from the pregnancy's number and saved, for the head at 18 when no mapping gives one (V73 c, row 22).
    /// Null: the child has no pregnancy's number, and the head is a fixed draw.</summary>
    public double? AdultHeadRoll { get; set; }

    /// <summary>Which grown eye the child's eye ends in (V48, V90; design/faceskin.md 3.1). 0: the usual line of its colour; 1: a
    /// woman's variant2; 2: a man's base; 3: a man's variant5; 4 to 255 are free. Kept as it was set: whoever draws by it reads a
    /// value that does not fit the sex and the child colour as 0.</summary>
    public byte GrownEye { get; set; }

    /// <summary>The hair colour the child had before the player first chose another one for it (design/growth.md 3.10); null while nobody
    /// has. Its <see cref="Genes"/> get it in place of <see cref="Hair"/>, so that a chosen colour is never passed on (answers 128 and 249).</summary>
    public (float Colour, float Saturation, float Brightness)? BornHair { get; set; }

    // The infant (stage 2; design/childhood.md 2.1 and 4.12).
    /// <summary>The day the carried stage began, moved when its length changes. Null: never an infant. <c>Person.BornDay</c> stays
    /// the day of the birth, and <see cref="HoldBornDay"/> is then the day of the joining.</summary>
    public double? InfantDay { get; set; }

    /// <summary>The length of the stage that <see cref="InfantDay"/> was last reckoned with.</summary>
    public double InfantDaysInForce { get; set; }

    /// <summary>The rest the infant has in hand, in hours of the game's clock, 0 to 1; at 0 it frets (answer 242; V139). It is the
    /// infant's own, whoever carries it, and saved, so that neither a hand-over nor a load calms it. A new object has 0: whoever
    /// makes an infant gives it the full hour.</summary>
    public double InfantRest { get; set; }

    /// <summary>The name the birth of an infant drew, which it gets at its joining (V143 A). Null for everybody else, and for an infant whose data was lost.</summary>
    public string? InfantName { get; set; }

    /// <summary>The lasting id of the carrier whose ranged switch the mod turned off, so that she gets it back after a load too
    /// (answer 204). Null: the mod has turned none off.</summary>
    public long? RangedOffFor { get; set; }

    /// <summary>Stage 3: set for a child of the world the player has met, a former child of the player's included; null for the player's
    /// children (design/npc.md 2.1). It decides the section the child is saved in: <c>npc</c> with it, <c>children</c> without.</summary>
    public NpcPart? Npc { get; set; }

    /// <summary>Bytes of this record that a newer build wrote after the fields this build knows. Written back after them.</summary>
    public byte[] Tail { get; set; } = [];

    public bool Has(ChildFlags flag) => (Flags & flag) != 0;

    public void Set(ChildFlags flag, bool on) => Flags = on ? Flags | flag : Flags & ~flag;
}

/// <summary>The drawn side of a child (design/look.md 2.1), with <see cref="PresetSeen"/> of decision V74 d.</summary>
public sealed class ChildModelState
{
    /// <summary>Highest model age reached, 3 to 18.</summary>
    public double Age { get; set; } = 3;

    /// <summary>The child has been in phase <see cref="Phase.Held"/> in this mod.</summary>
    public bool HeldSeen { get; set; }

    public double? GrowthR { get; set; }

    public double? T0 { get; set; }

    public bool HasDrawn { get; set; }

    /// <summary>The record's value of each modelled slider, copied once before the first draw.</summary>
    public Dictionary<string, float> Base { get; } = new(StringComparer.Ordinal);

    public double A0 { get; set; } = 3;

    public double P0 { get; set; }

    public double? HoldR { get; set; }

    public double DrawnAge { get; set; } = 3;

    /// <summary>Steers anchor rule 4 of design/look.md 3.3 alone: the value comes from the newborn preset. Set, never cleared.</summary>
    public bool PresetSeen { get; set; }

    /// <summary>Not saved: the record object last written or, after a load, the one it was loaded with. Compared by reference.</summary>
    public FcsRecord? Record { get; set; }

    public byte[] Tail { get; set; } = [];

    /// <summary>Not saved: what was last applied; null after a load.</summary>
    internal DrawnLook? Drawn { get; set; }

    /// <summary>Not saved: the model wrote the child's rule values back because it left (<c>cok-untag</c>); the next look is
    /// drawn anew by the age test and not put back by the load path.</summary>
    internal bool HasLeft { get; set; }

    /// <summary>Not saved: the face strength the look in <see cref="Drawn"/> was computed with; a changed setting is seen by it.</summary>
    internal double DrawnStrength { get; set; } = double.NaN;

    /// <summary>Not saved: whether the look in <see cref="Drawn"/> counts its muscle against its age, as the setting <c>BodyBySize</c> had it.</summary>
    internal bool DrawnBySize { get; set; }

    /// <summary>Not saved: the load path found that the look has to be built again, and no build has happened since.</summary>
    internal bool NeedsBuild { get; set; }

    /// <summary>Not saved: the character was not loaded at the last step (design/look.md 4, "A character that is loaded later").</summary>
    internal bool Away { get; set; }

    /// <summary>Not saved: the age before <c>cok-age</c> set another, until the next age test has compared the years.</summary>
    internal double? AgeBefore { get; set; }

    /// <summary>Not saved: how many looks the model has applied to this child since the world was loaded (<c>cok-look</c>).</summary>
    internal int Draws { get; set; }

    /// <summary>Not saved: the parts <c>cok-look-part</c> switched off for a picture (head, sculpt, chest, factors, maps, all).</summary>
    internal HashSet<string> PartsOff { get; } = new(StringComparer.Ordinal);

    /// <summary>Not saved: the age <c>cok-baby-age</c> draws the child at, 0 to 3, in place of its drawn age, for pictures. The age
    /// machinery does not see it.</summary>
    internal double? BabyAge { get; set; }

    /// <summary>Not saved: set by the import for a child it brought from a Kenshi save, and read once when the model first sees
    /// the child (design/look.md 2.1, "When it is made"). It stays set on the child of a drawing before the meeting (<see cref="StrangerMarks.Put"/>).</summary>
    internal bool FromImport { get; set; }
}
