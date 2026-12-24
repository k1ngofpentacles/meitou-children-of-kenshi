namespace MeitouChildrenOfKenshi;

/// <summary>
/// Bloodlines' childhood (design/childhood.md). This is its first part, unit 9b: the one question growth asks before it tags a
/// character made from a newborn template (design/growth.md 3.2, row R2b). The hold, the follow and inheritance are later units.
/// </summary>
public sealed class Childhood(CokWorld world)
{
    /// <summary>
    /// Whether Bloodlines has had its turn with this newborn, so that growth may tag it (design/childhood.md 4.2, "A newborn nobody
    /// reported"). True for everybody who has a <see cref="Child"/> or <see cref="Genes"/> (design/_consistency.md 11.2, item 1).
    /// In stage 1 nothing is born, so no newborn waits for an offer and the answer is always true: a newborn template placed by
    /// console is tagged as an ordinary child. The net of unit 9 replaces the last line.
    /// Choice: the id may be null, for a character that was never given a lasting id; the design writes <c>Offered(long lasting)</c>,
    /// and a question that only reads must not give an id.
    /// </summary>
    public bool Offered(long? lasting)
    {
        if (lasting is long id && (world.Children.ContainsKey(id) || world.Genes.ContainsKey(id))) return true;

        return true;
    }
}
