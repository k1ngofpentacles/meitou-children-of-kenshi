using Meitou.Data.Characters;

namespace MeitouChildrenOfKenshi;

/// <summary>One layer of a drawn look (design/look.md 2.4): its bulges and its one strength. No bulges, or strength 0: the layer
/// is cleared.</summary>
internal readonly record struct LayerState(IReadOnlyList<LookBulge> Bulges, float Strength)
{
    internal static LayerState None { get; } = new([], 0);

    /// <summary>Whether the layer draws anything (3.5: an empty list or a strength of 0 gets <c>Clear</c> and nothing else).</summary>
    internal bool Draws => Bulges.Count > 0 && Strength != 0;

    internal bool SameAs(LayerState other)
    {
        // Two layers that draw nothing are the same layer, whatever is left in their fields.
        if (!Draws || !other.Draws) return Draws == other.Draws;
        if (BitConverter.SingleToInt32Bits(Strength) != BitConverter.SingleToInt32Bits(other.Strength) || Bulges.Count != other.Bulges.Count) return false;

        for (int i = 0; i < Bulges.Count; i++)
            if (!Bulges[i].Equals(other.Bulges[i])) return false;
        return true;
    }
}

/// <summary>
/// What the model draws on a child at one age (design/look.md 2.4): every slider to write, the side entry, and one state for each
/// layer in the order of <c>LookLayers</c>. Never saved: the engine saves the record, and the rest is computed again after a load.
/// </summary>
/// <param name="Age">The quantised model age.</param>
internal sealed record DrawnLook(double Age, IReadOnlyDictionary<string, float> Floats, LookSide Side, IReadOnlyList<LayerState> Layers)
{
    /// <summary>All floats bit-equal, the sides equal by content, <c>Skin</c> included, and the layers equal by content. The
    /// compiler's record equality compares the collections by reference and must not be used.</summary>
    internal bool SameAs(DrawnLook? other)
    {
        if (other is null || Floats.Count != other.Floats.Count || Layers.Count != other.Layers.Count || !Side.SameAs(other.Side)) return false;

        foreach ((string name, float value) in Floats)
            if (!other.Floats.TryGetValue(name, out float theirs) || BitConverter.SingleToInt32Bits(theirs) != BitConverter.SingleToInt32Bits(value))
                return false;

        for (int i = 0; i < Layers.Count; i++)
            if (!Layers[i].SameAs(other.Layers[i])) return false;
        return true;
    }
}
