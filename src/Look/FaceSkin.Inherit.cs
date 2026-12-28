namespace MeitouChildrenOfKenshi;

/// <summary>
/// The skin state of a child with parents (design/faceskin.md 3.5; answers 92, 96, 127 and 128; stage 2, unit 11a): its level of
/// freckles, their pattern, the timing of a boy's beard, and which grown eye it gets from its parent of its own sex.
/// </summary>
internal static partial class FaceSkin
{
    /// <summary>How many draws a child with a known parent takes: the kinds <see cref="DrawKind.Freckles"/> and <see cref="DrawKind.FaceSkin"/>.</summary>
    private const int FreckleDraws = 9, TimingDraws = 3;

    /// <summary>
    /// Writes the skin state and the number of the grown eye into a newborn. Called at a birth, after its head, hair and skin are
    /// settled and before its first look is drawn; never at a family link or at the import (answers 149, 150). As with the founder's
    /// roll, the caller raises the world's revision and logs the first one, with the name.
    /// Choice: the design's short form is <c>Inherit(child, father?, mother?, key)</c>. The head and the colours are handed in, because
    /// they stand in no field of the child before its first look is written (design/childhood.md 4.3, step 7), and so are the dice.
    /// </summary>
    /// <param name="head">The head the child has once the eye rule has run: the chosen one, or the one that stayed.</param>
    /// <param name="own">The child's own colours (<see cref="FaceCurves.ComplexionOf"/>), the inherited hair and skin among them.</param>
    /// <param name="father">Null, or without a level: not known. So for <paramref name="mother"/>.</param>
    /// <param name="key">The draw key of the birth, with the pregnancy's number.</param>
    internal static void Inherit(Child child, string? head, Complexion own, ParentValues? father, ParentValues? mother, Dice dice, DrawKey key)
    {
        child.GrownEye = EyeRule.GrownEye(head, child.Female, father, mother);
        if (father?.Freckles is null && mother?.Freckles is null)
        {
            // Choice: a child without a known parent has the founder's roll by the key of its birth, not by its own id and index 0 as
            // other founders. design/faceskin.md 3.5 has the latter for a founder; design/childhood.md 4.3 has everything of a birth
            // drawn from the pregnancy's number, so that a reload before the birth changes none of it (answer 134).
            // Choice: two parents without a level count as none; the design has the unknown parent only beside a known one.
            FaceCurves.RollFounder(dice, key, own, child);
            return;
        }

        // Choice: every draw is made, in the order of its n, whether the rule comes to need it or not, as for a founder. So the nth
        // number of a cok-dice list is always the draw n of design/faceskin.md 3.5.
        double[] u = [.. Enumerable.Range(0, FreckleDraws).Select(n => dice.Next(key, DrawKind.Freckles, n))];
        double[] timing = [.. Enumerable.Range(0, TimingDraws).Select(n => dice.Next(key, DrawKind.FaceSkin, n))];

        // A parent nobody knows is a founder, rolled in the child's own colours.
        (double Level, byte Pattern, sbyte Shift) Of(ParentValues? parent) => parent is { Freckles: { } known }
            ? (known, parent.Pattern, parent.BeardShift)
            : (FaceCurves.FounderLevel(own, u[6], u[7]), FaceCurves.PatternOf(u[8]), FaceCurves.BeardShiftOf(timing[2]));

        (double Level, byte Pattern, sbyte Shift) ofMother = Of(mother), ofFather = Of(father);
        bool neither = ofMother.Level == 0 && ofFather.Level == 0;

        // Choice: with the child's own roll comes its own pattern, although the rule for the pattern names no exception: the table of the
        // draws gives n 0, 1 and 2 to "the child's own roll when both parents have 0".
        bool rolled = neither && u[4] < 0.15;
        child.Freckles = (float)(rolled ? FaceCurves.FounderLevel(own, u[0], u[1]) : neither ? 0 : Mixed((ofMother.Level + ofFather.Level) / 2, u[3], own));
        child.Pattern = rolled || u[5] >= 0.8 ? FaceCurves.PatternOf(u[2]) : u[5] < 0.4 ? ofMother.Pattern : ofFather.Pattern;
        child.BeardShift = timing[1] < 0.5 ? ofFather.Shift : FaceCurves.BeardShiftOf(timing[0]);
    }

    /// <summary>The level between two parents, moved by a draw and by the child's own hair and skin; a trace of freckles counts as none.</summary>
    private static double Mixed(double mid, double draw, Complexion own)
    {
        double level = Math.Clamp(mid + 0.35 * (draw - 0.5) + 0.10 * (own.Redness - 0.3) + 0.10 * (own.Fairness - 0.5), 0, 1);
        return level < 0.08 ? 0 : level;
    }

    #region The self-check (a part of "skin"; design/tests.md 4.2)

    internal static readonly string[] InheritColumns = ["level", "pattern", "beard timing", "grown eye"];

    /// <summary>The rule with fixed draws: what it gives, and what was worked out by hand from design/faceskin.md 3.5, in the order of
    /// <see cref="InheritColumns"/>. The numbers of a case are those of the draws n 0 to 8 and n 0 to 2.</summary>
    internal static IEnumerable<(string Name, double[] Got, double[] Want)> InheritCases()
    {
        // The palest skin with red hair: any freckles below 0.87, and a level of 0.6381968 at a second draw of a half. The pale one with
        // hair that is not red: 0.01 more than the middle of the parents.
        Complexion red = new(1, 1, 0.4), pale = new(0.9, 0, 0.3);
        const double Half = 0.6381968;
        const string BrownGirl = "5007514-ChildrenOfKenshi.mod";
        ParentValues mother = Parent(true, 0.6f, 2, 0), father = Parent(false, 0.2f, 5, 1), few = Parent(true, 0.1f, 2, 0), none = Parent(true, 0, 2, 0);

        yield return Case("the mother's pattern, the father's timing", false, pale, father, mother, [0, 0, 0, 0.7, 0, 0.39, 0, 0, 0], [0.9, 0.49, 0.9], [0.48, 2, 1, 0]);
        yield return Case("the father's pattern, a timing of its own", false, pale, father, mother, [0, 0, 0, 0, 0, 0.41, 0, 0, 0], [0.9, 0.51, 0], [0.235, 5, -1, 0]);
        yield return Case("a new pattern", false, pale, father, mother, [0, 0, 0.99, 0.5, 0, 0.81, 0, 0, 0], [0.5, 0.9, 0], [0.41, 7, 0, 0]);
        yield return Case("a trace is none", false, pale, Parent(false, 0.1f, 5, 1), few, [0, 0, 0, 0.4, 0, 0.5, 0, 0, 0], [0, 0, 0], [0, 5, 1, 0]);
        yield return Case("never above 1", false, red, Parent(false, 1, 5, 1), mother, [0, 0, 0, 0.99, 0, 0.5, 0, 0, 0], [0, 0, 0], [1, 5, 1, 0]);
        yield return Case("neither parent has any", false, red, Parent(false, 0, 5, 1), none, [0, 0.5, 0.4, 0.99, 0.15, 0.39, 0, 0, 0], [0, 0, 0], [0, 2, 1, 0]);
        yield return Case("neither has any, a roll of its own", false, red, Parent(false, 0, 5, 1), none, [0.86, 0.5, 0.4, 0.99, 0.149, 0.39, 0, 0, 0], [0, 0, 0], [Half, 3, 1, 0]);
        yield return Case("the father not known", false, red, null, mother, [0, 0, 0, 0.5, 0, 0.5, 0.86, 0.5, 0.9], [0.5, 0.49, 0.1], [(0.6 + Half) / 2 + 0.12, 7, 1, 0]);
        yield return Case("the mother not known", false, red, father, Parent(true, null, 2, 0), [0, 0, 0, 0.5, 0, 0.39, 0.88, 0, 0.6], [0.9, 0.51, 0], [0.22, 4, -1, 0]);
        yield return Case("no parent", false, red, null, null, [0.86, 0.5, 0.4], [0.1], [Half, 3, 1, 0]);

        ParentValues dark = Parent(true, 0.6f, 2, 0);
        (dark.Head, dark.GrownEye) = (BrownGirl, 1);
        yield return Case("a daughter with her mother's eye", true, pale, father, dark, [0, 0, 0, 0.7, 0, 0.39, 0, 0, 0], [0.9, 0.49, 0.9], [0.48, 2, 1, 1]);

        static ParentValues Parent(bool female, float? level, byte pattern, sbyte shift) => new() { Female = female, Freckles = level, Pattern = pattern, BeardShift = shift };

        static (string, double[], double[]) Case(string name, bool female, Complexion own, ParentValues? father, ParentValues? mother, double[] freckles, double[] timing, double[] want)
        {
            var dice = new Dice(static () => 1, Dice.PurposeOf(ModId), new DiceHost(), static _ => { });
            dice.SetList(DrawKind.Freckles, freckles);
            dice.SetList(DrawKind.FaceSkin, timing);
            var child = new Child(1) { Female = female };
            Inherit(child, BrownGirl, own, father, mother, dice, new DrawKey(1, 1, 0));
            return (name, [child.Freckles ?? double.NaN, child.Pattern, child.BeardShift, child.GrownEye], want);
        }
    }

    #endregion
}
