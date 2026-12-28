using System.Numerics;
using Meitou.Simulation;

namespace MeitouChildrenOfKenshi;

/// <summary>
/// The one form in which a parent reaches the inheritance (design/conception.md 2.3): read once, at the conception, and kept in the
/// pregnancy. All saved. <see cref="Read"/> fills it from the kept look, the genes and the live stats.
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

    /// <summary>The parent's grown eye, as <see cref="Child.GrownEye"/>: how a birth learns of an unusual one (V123). 0 for a father
    /// read from a Kenshi save.</summary>
    public byte GrownEye { get; set; }

    public byte[] Tail { get; set; } = [];

    /// <summary>
    /// The values a living character passes on, read now (design/conception.md 2.3; design/childhood.md 2.2): the looks from its kept
    /// look with its genes over them, or from its look record when none was kept yet; the stats as they are at this moment. Null
    /// when it has no look record. Nothing is stored, and nobody is given a lasting id: a caller that needs <see cref="Who"/> gives
    /// the id first. Asked in a serial phase.
    /// </summary>
    internal static ParentValues? Read(CokWorld cok, CharacterCold cold)
    {
        // Choice: null without a look record also for a character whose look was kept, as the design's sentence says it. The tests
        // of a couple (design/conception.md 3.4.2, 8 and 8b) refuse such a character too.
        if ((cold.Appearance?.Loadout?.Appearance.Record ?? cold.Appearance?.Body?.Record) is not { } record) return null;

        long? lasting = cold.LastingId.IsNone ? null : Ids.Of(cold.LastingId);
        KeptLook? kept = null;
        Genes? genes = null;
        Child? child = null;
        if (lasting is long id)
        {
            cok.Kept.TryGetValue(id, out kept);
            cok.Genes.TryGetValue(id, out genes);
            cok.Children.TryGetValue(id, out child);
        }

        // A founder's roll made here is made from the look before the genes are written over it, like the one of a kept look.
        KeptLook look = kept ?? cok.KeptLooks.LookOf(lasting, record);
        var values = new ParentValues
        {
            Who = lasting is long known ? PersonId.Of(known) : null,
            RaceId = cold.Race?.StringId ?? "",
            Female = cold.Appearance?.Female ?? false,
            Skin = genes?.Skin ?? look.Skin,
            Head = look.Head,
        };
        if (cold.Name.Length > 0) values.Name = cold.Name;

        foreach ((string name, float value) in look.Floats) values.Floats[name] = value;
        if (genes is not null)
        {
            foreach ((string name, float value) in genes.Targets) values.Floats[name] = value;
            if (genes.Hair is { } hair)
                (values.Floats["Hair Colour"], values.Floats["Hair Saturation"], values.Floats["Hair Brightness"]) = hair;
        }

        // Meitou's spawn roll leaves out those of the 18 that the race and sex have no limits for; the 100 exists only here.
        foreach (string name in SliderMix.KenshiNumbers) values.Floats.TryAdd(name, 100);

        ISkinState skin = genes is { Freckles: not null } ? genes : look;
        (values.Freckles, values.Pattern, values.BeardShift) = (skin.Freckles, skin.Pattern, skin.BeardShift);

        // Choice: the child record before the genes. The design names both without an order; a grown character that stays in its child
        // race has both, and coming of age copies the number, so the order is seen nowhere today.
        values.GrownEye = child?.GrownEye ?? genes?.GrownEye ?? EyeOfHead(values.Head, values.Female);

        if (cold.Stats is { } stats)
        {
            for (int i = 0; i < StatNames.Count; i++) values.Stats[i] = stats.Stored(StatNames.Engine[i]);
        }

        return values;
    }

    /// <summary>The number of the grown eye for one of Kenshi's three heads that no usual line ends in (V90): a woman's one, a man's
    /// two. 0 for every other head.</summary>
    private static byte EyeOfHead(string? head, bool female)
    {
        foreach (EyeLine line in FaceCurves.EyeLines)
        {
            if (line.GrownEye != 0 && line.Female == female && line.Eye.Id == head) return line.GrownEye;
        }

        return 0;
    }
}
