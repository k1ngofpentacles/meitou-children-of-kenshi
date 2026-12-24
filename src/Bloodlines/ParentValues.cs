using System.Numerics;

namespace MeitouChildrenOfKenshi;

/// <summary>
/// The one form in which a parent reaches the inheritance (design/conception.md 2.3): read once, at the conception, and kept in the
/// pregnancy. All saved. <c>ParentValues.Read</c>, which fills it from the kept look, the genes and the live stats, is stage 2.
/// </summary>
public sealed class ParentValues : ISkinState
{
    public PersonId? Who { get; set; }

    /// <summary>For display when the person cannot be found.</summary>
    public string Name { get; set; } = "unknown";

    /// <summary><c>cold.Race.StringId</c>.</summary>
    public string RaceId { get; set; } = "";

    public bool Female { get; set; }

    /// <summary>The numbers of the kept look, with the genes written over them.</summary>
    public Dictionary<string, float> Floats { get; } = new(StringComparer.Ordinal);

    public Vector3? Skin { get; set; }

    public string? Head { get; set; }

    /// <summary>Read live at the conception, in the order of <see cref="StatNames.All"/>; NaN for one that cannot be read.
    /// Choice: a new object has NaN in all 33, "no value", not 0, which would read as a stat of 0.</summary>
    public float[] Stats { get; } = [.. Enumerable.Repeat(float.NaN, StatNames.Count)];

    /// <summary>Null: not known, as for a father read from a Kenshi save.</summary>
    public float? Freckles { get; set; }

    public byte Pattern { get; set; }

    public sbyte BeardShift { get; set; }

    /// <summary>The parent's grown eye, as <see cref="Child.GrownEye"/>: how a birth learns of an unusual one (V123). 0 until
    /// <c>ParentValues.Read</c> fills it.</summary>
    public byte GrownEye { get; set; }

    public byte[] Tail { get; set; } = [];
}
