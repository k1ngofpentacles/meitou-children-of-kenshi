namespace MeitouChildrenOfKenshi;

/// <summary>
/// The model age (design/look.md 3.2): the age, 3 to 18 years, at which a child is drawn. A held child ages from 3 to the age
/// <c>R</c> that the lengths of Early Childhood and of growth give; a growing child from where it stood to 18. The age never
/// falls, and it is drawn in steps of 1/8 year. These are the patch's <c>ChildModel.HoldEndAge</c> and <c>AgeOf</c>, with the
/// quantised age and the rule for a changed length added. No engine types: lengths and progress in, the child's model state changed.
/// </summary>
internal static class ModelAge
{
    internal const double Start = 3, Adult = 18;

    /// <summary>The step of the drawn age, at every length of childhood (V54): at most 120 looks from 3 to 17.875.</summary>
    internal const double Steps = 8;

    /// <summary>The age at which a hold ends, by the hold's length <paramref name="h"/> and growth's <paramref name="g"/> in days.</summary>
    internal static double R(double h, double g) => h + g > 0 ? Start + 15 * h / (h + g) : 8;

    internal static double Quantise(double age) => Math.Floor(age * Steps) / Steps;

    /// <summary>The age of a growing child at the share <paramref name="t"/> of its growth, which it entered at the age <paramref name="from"/> and the
    /// share <paramref name="t0"/>.</summary>
    internal static double Grown(double from, double t0, double t) => t0 >= 1 ? Adult : from + (Adult - from) * (t - t0) / (1 - t0);

    /// <summary>The same for a child, with the age and the share it entered its growth at, which are set here once, at the first computation in that
    /// phase, and never again. The age reached is not raised.</summary>
    /// <param name="r">The age at which a child that was never held begins to grow.</param>
    internal static double Growing(ChildModelState m, double r, double t)
    {
        if (m.T0 is null)
        {
            m.GrowthR = m.HeldSeen ? m.Age : r;
            m.T0 = m.HeldSeen ? t : 0;
        }

        return Grown(m.GrowthR ?? r, m.T0.Value, t);
    }

    /// <summary>The held formula with the model's present <c>A0</c>, <c>P0</c> and <c>HoldR</c>, at hold progress <paramref name="p"/>.</summary>
    private static double HeldAge(ChildModelState m, double p)
    {
        double k = ((m.HoldR ?? 8) - Start) / 15;
        double end = m.A0 + (Adult - m.A0) * k * (1 - m.P0) / (1 - k * m.P0);
        return m.P0 >= 1 ? m.A0 : m.A0 + (end - m.A0) * (p - m.P0) / (1 - m.P0);
    }

    /// <summary>
    /// One computation of the age test (3.1, point 1): raises <c>Age</c> and <c>DrawnAge</c> and returns the drawn age q.
    /// </summary>
    /// <param name="h">The hold's length in days.</param>
    /// <param name="g">Growth's length in days.</param>
    /// <param name="p">Hold progress, 0 to 1; null: not known, the age stays.</param>
    /// <param name="t">Growth progress, 0 to 1; null: not known, the age stays.</param>
    /// <param name="holdByCommand">A hold of a child that is no newborn (V74 d): the age stays for the whole hold.</param>
    internal static double Advance(Child child, double h, double g, double? p, double? t, bool holdByCommand)
    {
        ChildModelState m = child.Model;
        double r = R(h, g);
        double age = m.Age;
        switch (child.Phase)
        {
            case Phase.Held:
                // Set in a hold by command too, although its formula does not run: at the release the child goes on from the
                // age it was drawn at.
                m.HeldSeen = true;
                if (holdByCommand || p is not double share) break;

                m.HoldR ??= r;
                if (Math.Abs(r - m.HoldR.Value) > 0.000001)
                {
                    // A changed length (answer 98; BK21): the age so far stands, and what is left of the hold runs at one pace.
                    m.A0 = Math.Clamp(Math.Max(HeldAge(m, share), m.Age), Start, Adult);
                    m.P0 = share;
                    m.HoldR = r;
                }

                age = HeldAge(m, share);
                break;

            case Phase.Growing:
                if (t is double grown) age = Growing(m, r, grown);
                break;

            case Phase.Grown:
                // Tested "the same way with q = 18" (3.1, point 1): the caller asks only for one that stays in the child race.
                age = Adult;
                break;
        }

        if (double.IsFinite(age)) m.Age = Math.Clamp(Math.Max(age, m.Age), Start, Adult);
        m.DrawnAge = Math.Max(m.DrawnAge, Quantise(m.Age));
        return m.DrawnAge;
    }

    /// <summary>
    /// A hold by command (V74 d): a hold of a child without the mark of the newborn values whose race has a preset or whose
    /// record is no newborn template. <c>cok-hold</c> here or <c>HoldSelected</c> in Kenshi stopped a child; no newborn was held.
    /// </summary>
    internal static bool HoldByCommand(Child child, RaceRegistry races) =>
        child.Phase == Phase.Held && !child.Has(ChildFlags.Preset)
        && (races.ByChildRace(child.RaceKey)?.Preset is not null || races.ByNewbornTemplate(child.TemplateId) is null);

    /// <summary>
    /// "When it is made" (2.1): what a child's past asks of its model state, once, when the model first sees it (Base is empty
    /// and nothing was drawn). <paramref name="estimate"/> is the share of growth its body shows (growth's estimate at a tagging),
    /// null when there is none.
    /// </summary>
    internal static void Enter(Child child, RaceRegistry races, double h, double g, double? estimate)
    {
        ChildModelState m = child.Model;
        double r = R(h, g);
        double shown = Math.Clamp(r + (Adult - r) * (estimate ?? double.NaN), Start, Adult);
        if (!double.IsFinite(shown)) shown = Start;

        // Bloodlines held it in Kenshi and released it there.
        if (child.Phase == Phase.Growing && child.Has(ChildFlags.Released))
        {
            m.HeldSeen = true;
            m.GrowthR = r;
            m.T0 = 0;
        }

        // Its fixed sliders are newborn values although no mark may say so; without this they would be taken for adult ones.
        if (child.Has(ChildFlags.Released)
            || (m.FromImport && races.ByNewbornTemplate(child.TemplateId) is { Preset: not null }))
            m.PresetSeen = true;

        // A hold begins with the newborn values written: the same holds for a child born or held here.
        // An infant has them from its birth, and its Early Childhood begins with them.
        if (child.Phase == Phase.Infant || (child.Phase == Phase.Held && child.Has(ChildFlags.Preset))) m.PresetSeen = true;

        // Choice: the two rules below are written for imported children ("Imported in a hold by command", "Imported Grown with
        // GrownBy set", look.md 2.1). They are applied to every child the model first sees in that state: whether a child came by
        // the import is not saved, and a child held by cok-hold here before its first look would otherwise be drawn as 3.
        if (HoldByCommand(child, races)) m.Age = Math.Max(m.Age, shown);
        if (child.Phase == Phase.Grown && child.GrownBy != GrownBy.None && child.Target.Count > 0)
        {
            m.Age = Math.Max(m.Age, shown);
            m.DrawnAge = Math.Max(m.DrawnAge, Quantise(m.Age));
        }
    }

    /// <summary>The checks of the formulas with fixed numbers (design/tests.md 4.2 style): what failed; empty means correct.</summary>
    internal static IReadOnlyList<string> SelfCheck()
    {
        var bad = new List<string>();
        void Is(string what, double got, double want)
        {
            if (!(Math.Abs(got - want) <= 1e-9)) bad.Add($"{what}: {got} not {want}");
        }

        // The shipped lengths: a hold of 35 days and growth of 70 give 8.
        Is("R(35, 70)", R(35, 70), 8);
        Is("R(0, 0)", R(0, 0), 8);
        Is("R(80, 70)", R(80, 70), 11);

        // A held child runs from 3 to R, then a growing one from there to 18.
        var held = new Child(1) { Phase = Phase.Held };
        Is("held at 0", Advance(held, 35, 70, 0, null, false), 3);
        Is("held at half", Advance(held, 35, 70, 0.5, null, false), 5.5);
        Is("held at the end", Advance(held, 35, 70, 1, null, false), 8);
        held.Phase = Phase.Growing;
        Is("released: growth goes on from the age drawn", Advance(held, 35, 70, null, 0.25, false), 8);
        Is("and reaches 18", Advance(held, 35, 70, null, 1, false), 18);

        // A child that was never held starts at R.
        var recruit = new Child(2) { Phase = Phase.Growing };
        Is("never held: R at t 0.3 (T0 is 0)", Advance(recruit, 35, 70, null, 0.3, false), 11);
        Is("the age never falls", Advance(recruit, 35, 70, null, 0.1, false), 11);

        // A changed length neither jumps nor stops (BK21): half-way through a hold to 8, the length of growth changes.
        var changed = new Child(3) { Phase = Phase.Held };
        Advance(changed, 35, 70, 0.5, null, false);
        double before = changed.Model.Age;
        Advance(changed, 35, 140, 0.5, null, false);
        Is("a changed length does not jump", changed.Model.Age, before);
        double end = changed.Model.A0 + (18 - changed.Model.A0) * ((R(35, 140) - 3) / 15) * 0.5 / (1 - (R(35, 140) - 3) / 15 * 0.5);
        Is("and runs on to its new end", HeldAge(changed.Model, 1), end);

        // The step: 1/8 year, never back.
        Is("quantised down", Quantise(7.99), 7.875);
        var step = new Child(4) { Phase = Phase.Growing };
        Is("drawn age in steps", Advance(step, 0, 70, null, 0.011, false), Quantise(3 + 15 * 0.011));
        return bad;
    }
}
