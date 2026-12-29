using System.Runtime.CompilerServices;
using Meitou.Data.Characters;
using Meitou.Data.Fcs;

namespace MeitouChildrenOfKenshi;

/// <summary>The face skin's part of a side entry (design/faceskin.md 3.6). Brow: S for a girl, with 7 for a grown woman who wears
/// a "(Swap)" head and has no skin state (V114), B for a boy; Beard: G, 0 for a girl; GrownEye: the number of the grown eye
/// (V90), 0 on a usual line and at stage 0. It is taken as stored: whoever reads it counts a number that does not fit the head's
/// sex and colour as 0 (<see cref="FaceCurves.LineOf"/>). Crease: the step at which the creases of a grown face are taken off (V238,
/// <see cref="FaceCurves.CreaseStepAt"/>), 0 for none. Wear: how worn the skin of an old face is (<see cref="OldLook.WearOf"/>), 0 for none, on the kind of head
/// that Worn names.</summary>
internal readonly record struct SkinSide(byte Brow, byte Beard, byte Pattern, byte Step, byte GrownEye = 0, byte Crease = 0, byte Wear = 0, CreaseFace Worn = default);

/// <summary>
/// What the mod draws on a character beside its record (design/look.md 2.3): the bone factors, the steps of the painted chest and
/// navel, and the face skin. It is never changed after it is made: a new entry replaces it.
/// </summary>
/// <param name="Factors">Names of <see cref="BoneFactors.Names"/> without prefix, only values other than 100; and a girl's <see cref="BoneFactors.BreastTie"/>, only above 0.</param>
/// <param name="Skin">Null: neither a skin state nor a "(Swap)" head, or a race without the child sheets.</param>
internal sealed record LookSide(IReadOnlyDictionary<string, float> Factors, int ChestStep, int NavelStep, SkinSide? Skin)
{
    /// <summary>The hair style the look is built with in place of the record's, below 3 only (<see cref="AgeHair"/>); null: the child's own.</summary>
    internal string? Hair { get; init; }

    /// <summary>An infant whose eyes are closed (<see cref="Infant.EyesClosed"/>): the pose is given with the look and never stands in the record (V247 D 3).</summary>
    internal bool EyesClosed { get; init; }

    /// <summary>Whether a girl's chest is that of the Shek's mesh (<see cref="ChildLook.BoneNamed"/> of her race): which family's table her painted
    /// maps follow, the one the marks of her trunk's move follow too.</summary>
    internal bool Shek { get; init; }

    /// <summary>The age a child's muscle is counted at (<see cref="MuscleCap.Drawn"/>); null for anybody else, whose muscle is the engine's.
    /// Nothing is drawn by it alone, so a side with it and nothing else is still an empty one.</summary>
    internal float? MuscleAge { get; init; }

    /// <summary>How old a grown person is drawn (<see cref="OldLook"/>); null for everybody who does not age.</summary>
    internal OldSide? Old { get; init; }

    /// <summary>"An empty side": no factors, both steps 0, no skin, its own hair.</summary>
    internal static LookSide Empty { get; } = new(new Dictionary<string, float>(StringComparer.Ordinal), 0, 0, null);

    internal bool IsEmpty => Factors.Count == 0 && ChestStep == 0 && NavelStep == 0 && Skin is null && Hair is null && !EyesClosed && Old is null;

    /// <summary>Equal by content, factors bit for bit. The compiler's record equality compares the table by reference
    /// (design/look.md 2.4) and must not be used.</summary>
    internal bool SameAs(LookSide? other)
    {
        if (other is null || ChestStep != other.ChestStep || NavelStep != other.NavelStep || Shek != other.Shek || Hair != other.Hair || MuscleAge != other.MuscleAge || EyesClosed != other.EyesClosed || Old != other.Old || !Nullable.Equals(Skin, other.Skin)
            || Factors.Count != other.Factors.Count)
            return false;

        foreach ((string name, float value) in Factors)
            if (!other.Factors.TryGetValue(name, out float theirs)
                || BitConverter.SingleToInt32Bits(theirs) != BitConverter.SingleToInt32Bits(value))
                return false;

        return true;
    }
}

/// <summary>
/// The side table (design/look.md 2.3): keyed by the look's record object, not by the look, because the engine makes a new look
/// from the same record whenever equipment, a shave, a limb or a bulge changes. Static because Harmony targets are static; it
/// holds nothing about a world: an entry is a property of one record object and disappears with it (the one weak table that the
/// rule on statics allows, _consistency.md CC17). Reads may come from any thread.
/// </summary>
internal static class LookSides
{
    private static readonly ConditionalWeakTable<FcsRecord, LookSide> Table = new();

    /// <summary>Put in before the look is built: the skin-map hook runs inside the build.</summary>
    internal static void Put(FcsRecord record, LookSide side) => Table.AddOrUpdate(record, side);

    internal static LookSide? Of(FcsRecord? record) => record is not null && Table.TryGetValue(record, out LookSide? side) ? side : null;

    internal static LookSide? Of(CharacterAppearance look) => Of(look.Body?.Record);

    /// <summary>Takes the entry off a record: the record is then the engine's own again.
    /// Choice: design/look.md 2.3 names Put and Of only; `cok-untag` asks for "no factor" (6.3, look-untag), and an entry that is
    /// gone says that more plainly than an empty one that stays for the record's life.</summary>
    internal static void Remove(FcsRecord record) => Table.Remove(record);
}
