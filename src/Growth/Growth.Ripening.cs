namespace MeitouChildrenOfKenshi;

/// <summary>
/// Unit 6b of growth (design/faceskin.md 3.7): a grown man's painted beard goes on getting darker until it is whole, at 22 for the
/// usual timing. The set of the men it is not whole on is asked once a game day; the look service compares and asks for the look.
/// </summary>
public sealed partial class Growth
{
    // In memory only (design/growth.md 2.1), and in no state hash: it steers a drawing and no rule. Made anew from the genes at a load.
    private readonly SortedSet<long> _ripening = [];
    private double? _ripenedDay;

    /// <summary>How many grown men still wait for their last beard.</summary>
    public int RipeningCount => _ripening.Count;

    /// <summary>A woman's face never changes again, and one without a skin state keeps the authored paint.</summary>
    private void NoteRipening(Genes genes)
    {
        if (genes is { Female: false, Freckles: not null }) _ripening.Add(genes.Lasting);
    }

    private void NoteRipenings()
    {
        _ripening.Clear();
        _ripenedDay = null;
        foreach (Genes genes in world.Genes.Values) NoteRipening(genes);
    }

    /// <summary>Choice: "once a game day" is the first step of each whole day of the clock, and the first step after a load. A clock
    /// that is set back is another day too.</summary>
    private void Ripen(double day)
    {
        double whole = Math.Floor(day);
        if (whole == _ripenedDay) return;

        _ripenedDay = whole;
        foreach (long lasting in _ripening.ToList())
        {
            world.Guard("a grown man's beard", () =>
            {
                if (!world.Genes.TryGetValue(lasting, out Genes? genes) || genes.Freckles is null || world.People.Find(lasting) is { Dead: true }
                    || world.Looks.Ripened(genes))
                    _ripening.Remove(lasting);
            });
        }
    }
}
