using System.Globalization;
using Meitou.Simulation;

namespace MeitouChildrenOfKenshi;

/// <summary>The one place where the engine's <c>ulong</c> lasting id becomes the mod's <c>long</c> and back (design/00-core.md, "Identity").</summary>
public static class Ids
{
    public static long Of(LastingId id) => unchecked((long)id.Value);

    public static LastingId To(long lasting) => new(unchecked((ulong)lasting));
}

/// <summary>
/// A person of the family tree: <c>L:</c> and the lasting id for anyone seen on Meitou, <c>K:</c> and the foreign key as it stands
/// for an ancestor known only from a Kenshi save's ancestry string.
/// </summary>
public readonly record struct PersonId(string Text) : IComparable<PersonId>
{
    /// <summary>The unsigned decimal, as in the engine's character-ids.json, so an id above <c>long.MaxValue</c> is not written negative.</summary>
    public static PersonId Of(long lasting) => new("L:" + unchecked((ulong)lasting).ToString(CultureInfo.InvariantCulture));

    public static PersonId Foreign(string key) => new("K:" + key);

    /// <summary>The lasting id of an <c>L:</c> person; null for one known only by a key.</summary>
    public long? Lasting => Text.StartsWith("L:", StringComparison.Ordinal)
        && ulong.TryParse(Text.AsSpan(2), NumberStyles.None, CultureInfo.InvariantCulture, out ulong value)
            ? unchecked((long)value)
            : null;

    /// <summary>Ordinal, the order the family marks are kept in (design/state.md 2.1).</summary>
    public int CompareTo(PersonId other) => string.CompareOrdinal(Text, other.Text);
}
