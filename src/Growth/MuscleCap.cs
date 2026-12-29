namespace MeitouChildrenOfKenshi;

/// <summary>
/// The most muscle and the most strength a child can have (design/growth.md 3.12; answers 494, 495 and 497). The stat goes by how strong the strongest children on record were
/// against the strongest at 18; the body by how muscular the most muscular on record were for their height. A child at the ceiling of its stat has the body of that record:
/// its strength is counted against its age, where the engine would draw a small child of that strength as a weak grown one.
/// </summary>
internal static class MuscleCap
{
    private const double FirstAge = 3;

    // The engine's muscle value is 0 at 20 of the stat, and rises by 1 over 79.
    private const double Plain = 20, Span = 79;

    /// <summary>The ceiling of strength and of the two smithing skills. Below 3 it is that of 3.</summary>
    internal static double Stat(double age) => Line(MuscleCapData.Strength, age);

    /// <summary>The muscle value of the record at this age.</summary>
    internal static double Most(bool female, double age) => Line(female ? MuscleCapData.Girl : MuscleCapData.Boy, age);

    /// <summary>
    /// The muscle value a child of this stat is drawn with and counts as: the stat is scaled up to what it would be at 18. Up to the plain build the engine's own line,
    /// so a weak child is as thin as a weak grown person; from there on in a straight line to the record at the ceiling, and no further.
    /// </summary>
    internal static double Muscle(bool female, double age, double stat)
    {
        double top = MuscleCapData.Strength[^1], grown = stat * top / Stat(age);
        return grown <= Plain ? (grown - Plain) / Span : Most(female, age) * Math.Min((grown - Plain) / (top - Plain), 1);
    }

    /// <summary>The same from the engine's own value, which is all the body's shape is told.</summary>
    internal static double Drawn(bool female, double age, double engine) => Muscle(female, age, Plain + Span * engine);

    private static double Line(double[] years, double age)
    {
        double at = Math.Clamp(age - FirstAge, 0, years.Length - 1);
        int low = Math.Min((int)at, years.Length - 2);
        return years[low] + (years[low + 1] - years[low]) * (at - low);
    }
}
