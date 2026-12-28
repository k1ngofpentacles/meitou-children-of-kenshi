using System.Globalization;
using System.Numerics;
using Meitou.Data.Characters;

namespace MeitouChildrenOfKenshi;

/// <summary>What a stage of the brows does to the sheet (design/faceskin.md 3.2). A boy's sheet has no eyeliner painted, so his
/// two last values are 1, "as authored".</summary>
/// <param name="From">The model age the stage begins at.</param>
/// <param name="Darkness">The strength of the painted brow, 1 as authored.</param>
/// <param name="Thinning">Pixels taken off each edge of a stroke, on a sheet of 1024.</param>
internal readonly record struct BrowStage(double From, double Darkness, double Thinning, double Flicks, double Line);

/// <summary>The strength of a boy's painted beard shading by area, 1 as authored, from a beard age on.</summary>
internal readonly record struct BeardStage(double From, double Lip, double Chin, double Jaw);

/// <summary>One of Kenshi's own adult heads as the source of a painted eye.</summary>
/// <param name="Sheet">The bare name of its colour texture.</param>
internal sealed record KenshiEye(string Name, string Id, string Sheet);

/// <summary>A child colour of one sex and the grown eye it ends in.</summary>
/// <param name="ChildHead">The head record of the child.</param>
/// <param name="ChildSheet">The bare name of its sheet, which its "(Swap)" head names too.</param>
/// <param name="GrownEye">0 for the usual line of the colour; 1 to 3 for the lines of the starting child's page (V90).</param>
/// <param name="Eye">The Kenshi eye it ends in, or the donor of a new one.</param>
/// <param name="New">The grown eye is made from <paramref name="Eye"/> in the child's colour (V41).</param>
internal sealed record EyeLine(bool Female, string Colour, string ChildHead, string ChildSheet, byte GrownEye, KenshiEye Eye, bool New)
{
    /// <summary>Gold, Ruby and Silver are the Scorchlanders'; the other eight the Greenlanders'.</summary>
    internal bool Scorchlander => Colour is "Gold" or "Ruby" or "Silver";
}

/// <summary>What a founder's roll reads of a look: <c>F</c>, <c>R</c> and <c>L</c> of design/faceskin.md 3.5.</summary>
/// <param name="Fairness">0 the darkest tone a human race has, 1 the palest.</param>
/// <param name="Redness">1 for a saturated orange-red, 0 for grey, black, brown without red and blond without red.</param>
/// <param name="Lightness">Of the hair, 0 to 1.</param>
internal readonly record struct Complexion(double Fairness, double Redness, double Lightness);

/// <summary>
/// The numbers of the face skin (design/faceskin.md 3.2, 3.3 and 3.5): which paint a face has at an age, which grown eye a child's
/// eye ends in, how much of a freckle pattern shows, and the roll of a founder's level, pattern and beard timing. Nothing here
/// touches a file or a look; <c>cok-self-check skin</c> and <c>cok-golden skin</c> print the tables.
/// </summary>
internal static class FaceCurves
{
    // ---- the stages by age (3.2) -----------------------------------------------------------------------------------------------

    /// <summary><c>S</c> of a grown woman without a skin state who wears a "(Swap)" head: all the authored paint, the freckles too,
    /// and the grown eye (V114). No age gives it.</summary>
    internal const int AuthoredStage = 7;

    /// <summary>The stage of the brows at which both sexes have their grown eye.</summary>
    internal const int LastStage = 6;

    /// <summary>How many years one step of <c>BeardShift</c> moves the beard shading.</summary>
    internal const double ShiftYears = 1.5;

    /// <summary>A girl's <c>S</c>, 0 to 7.</summary>
    private static readonly BrowStage[] Girl =
    [
        new(3, 0.72, 0.8, 0, 0.5),
        new(5, 0.76, 0.64, 0, 0.5),
        new(8, 0.84, 0.4, 0, 0.5),
        new(11, 0.91, 0.16, 0, 0.5),
        new(13.5, 0.95, 0, 0.17, 0.58),
        new(15, 0.98, 0, 0.67, 0.83),
        new(16, 1, 0, 1, 1),
        new(double.PositiveInfinity, 1, 0, 1, 1),
    ];

    /// <summary>A boy's <c>B</c>, 0 to 6.</summary>
    private static readonly BrowStage[] Boy =
    [
        new(3, 0.65, 1.0, 1, 1),
        new(5, 0.68, 0.86, 1, 1),
        new(8, 0.75, 0.65, 1, 1),
        new(11, 0.82, 0.44, 1, 1),
        new(14, 0.88, 0.2, 1, 1),
        new(16, 0.95, 0, 1, 1),
        new(18, 1, 0, 1, 1),
    ];

    /// <summary>A boy's <c>G</c>, 0 to 9.</summary>
    private static readonly BeardStage[] Beard =
    [
        new(double.NegativeInfinity, 0, 0, 0),
        new(13, 0.05, 0, 0),
        new(14, 0.15, 0, 0),
        new(15, 0.30, 0.10, 0),
        new(16, 0.50, 0.25, 0.10),
        new(17, 0.65, 0.40, 0.25),
        new(18, 0.80, 0.55, 0.40),
        new(19.5, 0.95, 0.78, 0.63),
        new(21, 1, 1, 0.85),
        new(22, 1, 1, 1),
    ];

    /// <summary>The stages of a sex, <c>S</c> or <c>B</c>, by number.</summary>
    internal static IReadOnlyList<BrowStage> BrowStages(bool female) => female ? Girl : Boy;

    /// <summary>The stages <c>G</c> by number.</summary>
    internal static IReadOnlyList<BeardStage> BeardStages => Beard;

    /// <summary><c>S</c> of a girl or <c>B</c> of a boy at a model age, or at the age after maturity. Never <see cref="AuthoredStage"/>.</summary>
    internal static int BrowStageAt(bool female, double age)
    {
        BrowStage[] stages = female ? Girl : Boy;
        int stage = 0;
        while (stage + 1 < stages.Length && age >= stages[stage + 1].From) stage++;
        return stage;
    }

    /// <summary><c>G</c> at an age with a beard timing; 0 for a girl, whose timing is only passed on.</summary>
    internal static int BeardStageAt(bool female, double age, int beardShift)
    {
        if (female) return 0;

        double beardAge = age + ShiftYears * beardShift;
        int stage = 0;
        while (stage + 1 < Beard.Length && beardAge >= Beard[stage + 1].From) stage++;
        return stage;
    }

    /// <summary>
    /// The first ages of the steps by which the creases of a grown face come (V238, point 3): 0, 1 and 2, then the starts of the brow stages of the
    /// sex, up to the last at which at least <see cref="LeastCrease"/> of the change is left. Step n is entry n - 1.
    /// </summary>
    private static readonly double[] GirlCreases = CreaseAges(Girl), BoyCreases = CreaseAges(Boy);

    /// <summary>The change is whole at birth and gone at this age.</summary>
    internal const double CreaseEnd = 16;

    /// <summary>Less than this is not drawn: the step has the unchanged maps.</summary>
    private const double LeastCrease = 0.1;

    private static double[] CreaseAges(BrowStage[] stages) =>
        [.. new[] { 0.0, 1, 2 }.Concat(stages.Select(static stage => stage.From)).Where(static age => 1 - age / CreaseEnd >= LeastCrease)];

    /// <summary>How many steps a sex has: 1 to this.</summary>
    internal static int CreaseSteps(bool female) => (female ? GirlCreases : BoyCreases).Length;

    /// <summary>The step at a model age; 0 from the first age on at which nothing is changed any more.</summary>
    internal static int CreaseStepAt(bool female, double age)
    {
        double[] ages = female ? GirlCreases : BoyCreases;

        // The stage of the brows after the last step is the first with the unchanged maps: a girl's from 15 on.
        if (age >= (female ? Girl : Boy).First(stage => stage.From > ages[^1]).From) return 0;

        int step = 1;
        while (step < ages.Length && age >= ages[step]) step++;
        return step;
    }

    /// <summary>The first age of a step.</summary>
    internal static double CreaseAge(bool female, int step) => (female ? GirlCreases : BoyCreases)[step - 1];

    /// <summary>The strength of a step, that of its first age; 0 for step 0.</summary>
    internal static double CreaseStrength(bool female, int step) => step == 0 ? 0 : 1 - CreaseAge(female, step) / CreaseEnd;

    /// <summary>The share of the grown eye in the disc of a stage <c>S</c> or <c>B</c> (V42): the stature reached at the stage's first
    /// age, and 1 from the last stage on, which comes for a girl before her stature is full.</summary>
    internal static double DiscShare(bool female, int stage) =>
        stage >= LastStage ? 1 : GrowthCurve.Stature(female, (female ? Girl : Boy)[stage].From);

    // ---- the eye lines (3.2, V40, V41, V48) ------------------------------------------------------------------------------------

    private static readonly KenshiEye
        FemaleBase = new("HumanFemale00", "5348-chareditor.mod", "human_female_head_diffuse_HI.dds"),
        Female2 = new("HumanFemale01", "5349-chareditor.mod", "human_female_head_variant2_diffuse_HI.dds"),
        Female3 = new("ScorchFemale03", "5350-chareditor.mod", "human_female_head_variant3_diffuse_HI.dds"),
        Female5 = new("HumanFemale03", "42339-changes_otto.mod", "human_female_head_variant5_diffuse_HI.dds"),
        Female6 = new("HumanFemale04", "99183-Newwworld.mod", "human_female_head_variant6_diffuse_HI.dds"),
        MaleBase = new("HumanMale00", "5339-chareditor.mod", "human_male_head_diffuse_HI.dds"),
        Male2 = new("HumanMale01", "5341-chareditor.mod", "human_male_head_variant2_diffuse_HI.dds"),
        Male3 = new("ScorchMale03", "5346-chareditor.mod", "human_male_head_variant3_diffuse_HI.dds"),
        Male5 = new("HumanMale05", "5347-chareditor.mod", "human_male_head_variant5_diffuse_HI.dds"),
        Male6 = new("HumanMale06", "99184-Newwworld.mod", "human_male_head_variant6_diffuse_HI.dds");

    /// <summary>The usual line of each colour of each sex, then the three of the starting child's page. The lines that are not new
    /// say of each Kenshi head which child colour it stands for ("Kenshi's heads read backwards", V47).</summary>
    internal static IReadOnlyList<EyeLine> EyeLines { get; } =
    [
        Girls("Brown", 5007514, "", FemaleBase),
        Girls("L Brown", 5007400, "_eyes_lbrown", Female6),
        Girls("Blue", 5007786, "_eyes_blue", Female5),
        Girls("Grey", 5007515, "_eyes_grey", Female5, made: true),
        Girls("Green", 5007787, "_eyes_green", Female5, made: true),
        Girls("L Green", 5007778, "_eyes_lgreen", Female5, made: true),
        Girls("Hazel", 5007779, "_eyes_hazel", Female6, made: true),
        Girls("Yellow", 5007780, "_eyes_yellow", Female6, made: true),
        Girls("Gold", 5009762, "_eyes_gold", Female3),
        Girls("Ruby", 5009761, "_eyes_ruby", Female3, made: true),
        Girls("Silver", 5009760, "_eyes_silver", Female3, made: true),
        Boys("Brown", 5007513, "", Male6),
        Boys("L Brown", 5007781, "_eyes_lbrown", Male6, made: true),
        Boys("Blue", 5007785, "_eyes_blue", Male2, made: true),
        Boys("Grey", 5007516, "_eyes_grey", Male2),
        Boys("Green", 5007788, "_eyes_green", Male2, made: true),
        Boys("L Green", 5007782, "_eyes_lgreen", Male6, made: true),
        Boys("Hazel", 5007784, "_eyes_hazel", Male6, made: true),
        Boys("Yellow", 5007783, "_eyes_yellow", Male6, made: true),
        Boys("Gold", 5009765, "_eyes_gold", Male3),
        Boys("Ruby", 5009764, "_eyes_ruby", Male3, made: true),
        Boys("Silver", 5009763, "_eyes_silver", Male3, made: true),
        Girls("Brown", 5007514, "", Female2, grownEye: 1),
        Boys("Grey", 5007516, "_eyes_grey", MaleBase, grownEye: 2),
        Boys("Brown", 5007513, "", Male5, grownEye: 3),
    ];

    private static EyeLine Girls(string colour, int head, string suffix, KenshiEye eye, bool made = false, byte grownEye = 0) =>
        new(true, colour, $"{head}-ChildrenOfKenshi.mod", $"headFemaleChildDiffuse{suffix}.dds", grownEye, eye, made);

    private static EyeLine Boys(string colour, int head, string suffix, KenshiEye eye, bool made = false, byte grownEye = 0) =>
        new(false, colour, $"{head}-ChildrenOfKenshi.mod", $"headMaleChildDiffuse{suffix}.dds", grownEye, eye, made);

    /// <summary>Whether this is the id of one of the 22 heads the children wear.</summary>
    internal static bool IsChildHead(string id) => EyeLines.Any(line => line.ChildHead == id);

    /// <summary>
    /// The eye line of the sheet a head names, by its bare file name; null for a sheet that is none of the 22. A number of the grown
    /// eye that was made for another colour or sex counts as 0, the usual line (3.1).
    /// </summary>
    internal static EyeLine? LineOf(string sheet, byte grownEye)
    {
        // Records write both kinds of slash, whatever the machine's own is.
        string name = sheet[(sheet.LastIndexOfAny(['/', '\\']) + 1)..];
        EyeLine? usual = null;
        foreach (EyeLine line in EyeLines)
        {
            if (!line.ChildSheet.Equals(name, StringComparison.OrdinalIgnoreCase)) continue;
            if (line.GrownEye == grownEye) return line;
            if (line.GrownEye == 0) usual = line;
        }

        return usual;
    }

    /// <summary>How light a new eye is (V41): the child's lightness times the factor, never above the cap.</summary>
    internal static (double Factor, double Cap) NewEye(bool female, bool scorchlander) => (female, scorchlander) switch
    {
        (true, false) => (0.64, 56),
        (false, false) => (0.71, 81),
        (true, true) => (0.70, 81),
        (false, true) => (0.65, 70),
    };

    // ---- how much of a pattern shows (3.3) -------------------------------------------------------------------------------------

    private static readonly (double Age, double Share)[] SharePoints =
        [(2, 0), (3, 0.10), (6, 0.40), (8, 0.55), (10, 0.70), (13, 0.90), (15, 1)];

    /// <summary>The share of a character's spots that have come by an age.</summary>
    internal static double Share(double age)
    {
        if (!(age > SharePoints[0].Age)) return 0;

        for (int i = 1; i < SharePoints.Length; i++)
        {
            (double from, double low) = SharePoints[i - 1];
            (double to, double high) = SharePoints[i];
            if (age < to) return low + (high - low) * (age - from) / (to - from);
        }

        return 1;
    }

    /// <summary>The step of the overlay, 0 to 8; 0 draws none.</summary>
    internal static int Step(double freckles, double age) => (int)Math.Round(freckles * Share(age) * 8);

    // ---- who has which level: a founder (3.5) ----------------------------------------------------------------------------------

    internal const int Patterns = 8;

    /// <summary>The darkest tone a human race can be given: the first colour of the Scorchlander child's palette
    /// (<c>editor_scorchlander__child.xml</c> of the original, 41 47 50).</summary>
    private static readonly double DarkestSkin = Luma(new Vector3(41, 47, 50) / 255), PalestSkin = Luma(Vector3.One);

    /// <summary>The lightness of a stored colour, 0 to 1, with the weights the research on the painted faces used.</summary>
    private static double Luma(Vector3 colour) => 0.299 * colour.X + 0.587 * colour.Y + 0.114 * colour.Z;

    /// <summary>
    /// <c>F</c> of a <c>Skin Tone</c>. The engine multiplies the painted skin with it (<c>SkinToneParameter</c> is 1 minus it, and the
    /// shader takes 1 minus that), so white is the palest; a look without one is drawn with white.
    /// </summary>
    // Choice: the lightness of the tone on a straight line between the darkest colour of the human races' palettes and white.
    // design/faceskin.md 3.5 names the two ends and leaves the function to this unit. The other way was the place on the
    // editor's slider, which a colour set by another mod does not have, and which each race's palette counts differently.
    internal static double Fairness(Vector3? skinTone) =>
        Math.Clamp((Luma(skinTone ?? Vector3.One) - DarkestSkin) / (PalestSkin - DarkestSkin), 0, 1);

    /// <summary><c>R</c> of the three hair sliders, 0 to 100 each.</summary>
    // Choice: the product of three ramps, one for each slider, set by the game's own hair colours: its "Red" (hue 12 degrees, saturation
    // 0.55, brightness 0.64) is 1; its brown (27), light brown (24.7) and blond (45) fall out by the hue, its white by the
    // saturation and its black, which has a red hue, by the brightness.
    internal static double Redness(double hue, double saturation, double brightness)
    {
        double turn = hue / 100, degrees = 360 * (turn - Math.Floor(turn));
        if (degrees > 180) degrees -= 360;
        double byHue = degrees < 0 ? Ramp(degrees, -30, -10) : 1 - Ramp(degrees, 17, 24);
        return byHue * Ramp(saturation / 100, 0.2, 0.5) * Ramp(brightness / 100, 0.2, 0.4);
    }

    /// <summary>0 up to <paramref name="from"/>, 1 from <paramref name="to"/> on, straight between.</summary>
    private static double Ramp(double x, double from, double to) => Math.Clamp((x - from) / (to - from), 0, 1);

    /// <summary><c>L</c> of the three hair sliders, 0 to 100 each: the lightness of the colour the engine makes of them.</summary>
    internal static double HairLightness(double hue, double saturation, double brightness) =>
        Luma(CharacterAppearance.FromHsb((float)(hue / 100), (float)(saturation / 100), (float)(brightness / 100)));

    /// <summary>The three numbers of a look: its record's numbers and its <c>Skin Tone</c>.</summary>
    internal static Complexion ComplexionOf(IReadOnlyDictionary<string, float> numbers, Vector3? skinTone)
    {
        double hue = Slider("Hair Colour"), saturation = Slider("Hair Saturation"), brightness = Slider("Hair Brightness");
        return new Complexion(Fairness(skinTone), Redness(hue, saturation, brightness), HairLightness(hue, saturation, brightness));

        // 50 is what the engine draws a slider with that the record lacks (CharacterAppearance.HairColourOf).
        double Slider(string name) => numbers.TryGetValue(name, out float value) ? value : 50;
    }

    /// <summary>The chance that a founder has any freckles.</summary>
    internal static double AnyChance(Complexion look) =>
        Math.Clamp(0.08 + 0.45 * look.Fairness + 0.30 * look.Redness + 0.10 * look.Lightness, 0.05, 0.90);

    /// <summary>A founder's level from its two draws.</summary>
    internal static double FounderLevel(Complexion look, double any, double level) =>
        any < AnyChance(look) ? 0.15 + 0.85 * Math.Pow(level, 1.6 - 0.8 * Math.Max(look.Redness, look.Fairness / 2)) : 0;

    internal static byte PatternOf(double draw) => (byte)(Patterns * draw);

    /// <summary>A founder's beard timing from its draw: earlier, on time or later with the chances 0.25, 0.5 and 0.25.</summary>
    internal static sbyte BeardShiftOf(double draw) => draw < 0.25 ? (sbyte)1 : draw < 0.75 ? (sbyte)0 : (sbyte)-1;

    /// <summary>
    /// The founder's roll (answer 92): level, pattern and beard timing of a character without parents in this mod, written into
    /// <paramref name="bearer"/>. The one function for a child tagged by growth, an imported child, and an adult whose kept look is
    /// taken (answers 96, 128). Its caller has seen to it that no roll was made before; a child made from a body file gets no level
    /// and pattern from here (3.5), which is its caller's rule too. Every founder has a beard timing: a woman passes hers on.
    /// </summary>
    /// <param name="lasting">The character's own lasting id. The index is 0: a founder is rolled once.</param>
    /// <param name="numbers">The numbers of its look record, for the hair.</param>
    internal static void RollFounder(Dice dice, long lasting, IReadOnlyDictionary<string, float> numbers, Vector3? skinTone, ISkinState bearer) =>
        RollFounder(dice, new DrawKey(null, lasting, 0), ComplexionOf(numbers, skinTone), bearer);

    /// <summary>The same roll by another key: a child born without a known parent is drawn with the key of its birth
    /// (<see cref="FaceSkin.Inherit"/>).</summary>
    internal static void RollFounder(Dice dice, DrawKey key, Complexion look, ISkinState bearer)
    {
        // Choice: all four draws are made whatever they give, so that a founder always takes three numbers of a cok-dice list
        // for Freckles and one for FaceSkin. design/faceskin.md 3.5 numbers the draws and does not say whether one is left out.
        double any = dice.Next(key, DrawKind.Freckles, 0), level = dice.Next(key, DrawKind.Freckles, 1);
        double pattern = dice.Next(key, DrawKind.Freckles, 2), timing = dice.Next(key, DrawKind.FaceSkin, 0);
        bearer.Freckles = (float)FounderLevel(look, any, level);
        bearer.Pattern = PatternOf(pattern);
        bearer.BeardShift = BeardShiftOf(timing);
    }

    /// <summary>
    /// The skin state of a child made from a body file (3.5, answer 26): a girl has every spot of the authored pattern, because her
    /// sheet carries them, a boy none. Only the beard timing is drawn, as for any founder.
    /// </summary>
    internal static void GiveBodyFileState(Dice dice, long lasting, bool female, ISkinState bearer)
    {
        bearer.Freckles = female ? 1 : 0;
        bearer.Pattern = 0;
        bearer.BeardShift = BeardShiftOf(dice.Draw(lasting, DrawKind.FaceSkin, 0, 0));
    }

    // ---- the tables (design/faceskin.md 6; design/tests.md 4.2 and 4.5) --------------------------------------------------------

    private static readonly (string Name, Complexion Look, double Chance, double Within, double Level)[] FounderRows =
    [
        ("palest, saturated red", new(1, 1, 0.4), 0.87, 0.005, 0.64),
        ("palest, blond", new(1, 0, 0.8), 0.61, 0.005, 0.52),
        ("palest, black", new(1, 0, 0), 0.53, 0.005, 0.52),
        ("middle, brown", new(0.5, 0, 0.3), 0.335, 0.0005, 0.47),
        ("darkest, black", new(0, 0, 0), 0.08, 0.005, 0.43),
    ];

    /// <summary>The hair colours Kenshi gives its Greenlanders, as its records store them.</summary>
    private static readonly (string Name, int R, int G, int B)[] HairColours =
    [
        ("Black", 47, 26, 15), ("Blond", 219, 203, 155), ("Brown", 89, 62, 40), ("Light Brown", 151, 111, 83), ("Red", 163, 91, 73), ("White", 247, 244, 242),
    ];

    /// <summary>The colours of the skin slider of Kenshi's humans, then the two ends of the Scorchlander child's.</summary>
    private static readonly (int R, int G, int B)[] SkinColours =
        [(255, 255, 255), (251, 219, 219), (201, 190, 180), (137, 119, 102), (97, 73, 61), (67, 64, 69), (43, 65, 82), (41, 47, 50)];

    private static readonly (string Name, int Shift)[] Timings = [("early", 1), ("on time", 0), ("late", -1)];

    /// <summary>The ages of the printed table: 3 to 23.5, by which the latest beard is whole.</summary>
    private static IEnumerable<double> TableAges => Enumerable.Range(0, 42).Select(i => 3 + i * 0.5);

    /// <summary>Every table as the items of the golden set <c>skin</c>, in one order, so that a changed number shows as its own line.</summary>
    internal static IEnumerable<GoldenItem> Table()
    {
        foreach (double age in TableAges)
        {
            int s = BrowStageAt(true, age);
            BrowStage paint = Girl[s];
            yield return Row($"girl/{N(age)}", s, paint.Darkness, paint.Thinning, paint.Flicks, paint.Line, DiscShare(true, s));
        }

        BrowStage authored = Girl[AuthoredStage];
        yield return Row("girl/authored", AuthoredStage, authored.Darkness, authored.Thinning, authored.Flicks, authored.Line, DiscShare(true, AuthoredStage));
        foreach ((string timing, int shift) in Timings)
        {
            foreach (double age in TableAges)
            {
                int b = BrowStageAt(false, age), g = BeardStageAt(false, age, shift);
                BrowStage brow = Boy[b];
                BeardStage beard = Beard[g];
                yield return Row($"boy/{timing}/{N(age)}", b, g, brow.Darkness, brow.Thinning, beard.Lip, beard.Chin, beard.Jaw, DiscShare(false, b));
            }
        }

        // The levels as a bearer keeps them, in single precision.
        foreach (double age in TableAges) yield return Row($"share/{N(age)}", Share(age), Step(0.1f, age), Step(0.3f, age), Step(1f, age));
        foreach (var row in FounderRows) yield return Row($"founder/{row.Name}", AnyChance(row.Look), FounderLevel(row.Look, 0, 0.5));
        foreach ((string name, double[] got, _) in FaceSkin.InheritCases()) yield return Row($"inherit/{name}", got);
        foreach ((string name, int r, int g, int b) in HairColours)
        {
            Complexion look = Of((r, g, b), null);
            yield return Row($"hair/{name}", look.Redness, look.Lightness);
        }

        foreach ((int R, int G, int B) skin in SkinColours) yield return Row($"skin/{skin.R} {skin.G} {skin.B}", Fairness(Stored(skin)));
        yield return Row("variants/girl", Variants(true, 0).Count);
        yield return Row("variants/boy on time", Variants(false, 0).Count);
        yield return Row("variants/boy", Timings.SelectMany(timing => Variants(false, timing.Shift)).Distinct().Count());
        foreach (EyeLine line in EyeLines)
        {
            yield return new GoldenItem($"eye/{(line.Female ? "girl" : "boy")}/{line.Colour}/{line.GrownEye}",
                [line.ChildHead, line.ChildSheet, line.New ? "new" : line.Eye.Name, line.Eye.Name, line.Eye.Id, line.Eye.Sheet]);
        }

        // Each Kenshi head's child colour, and the number that brings the child back to that head's own eye.
        foreach (EyeLine line in EyeLines.Where(line => !line.New)) yield return new GoldenItem($"kenshi/{line.Eye.Name}", [line.Colour, N(line.GrownEye)]);
        foreach (bool female in new[] { true, false })
        {
            foreach (bool scorchlander in new[] { false, true })
            {
                (double factor, double cap) = NewEye(female, scorchlander);
                yield return Row($"new eye/{(scorchlander ? "Scorchlander" : "Greenlander")} {(female ? "girl" : "boy")}", factor, cap);
            }
        }

        static GoldenItem Row(string key, params double[] values) => new(key, [.. values.Select(N)]);
        static string N(double value) => GoldenSets.Number(value);
    }

    /// <summary>The variants a character walks through, by the steps the model age is drawn in, until the latest beard is whole.</summary>
    private static HashSet<(int, int)> Variants(bool female, int shift)
    {
        var seen = new HashSet<(int, int)>();
        for (double age = ModelAge.Start; age <= 24; age += 1 / ModelAge.Steps) seen.Add((BrowStageAt(female, age), BeardStageAt(female, age, shift)));
        return seen;
    }

    private static Vector3 Stored((int R, int G, int B) colour) => new Vector3(colour.R, colour.G, colour.B) / 255;

    /// <summary>A look with a stored hair colour, as the engine's generator writes it into the three sliders.</summary>
    private static Complexion Of((int R, int G, int B) hair, Vector3? skinTone)
    {
        (float hue, float saturation, float brightness) = CharacterGenerator.ToHsb(Stored(hair));
        return ComplexionOf(new Dictionary<string, float> { ["Hair Colour"] = hue * 100, ["Hair Saturation"] = saturation * 100, ["Hair Brightness"] = brightness * 100 }, skinTone);
    }

    /// <summary>The numbers of design/faceskin.md that its tables do not hold themselves: the shares of the disc, the founder's table,
    /// the counts of variants, and how the game's own colours are read. What failed; empty means correct.</summary>
    internal static IReadOnlyList<string> SelfCheck()
    {
        var bad = new List<string>();
        void Is(string what, double got, double want, double within = 1e-9)
        {
            if (!(Math.Abs(got - want) <= within)) bad.Add(string.Create(CultureInfo.InvariantCulture, $"{what}: {got} not {want}"));
        }

        // The design prints the shares with two places.
        double[] girl = [0, 0.20, 0.46, 0.72, 0.91, 0.97, 1, 1], boy = [0, 0.18, 0.39, 0.57, 0.81, 0.95, 1];
        for (int i = 0; i < girl.Length; i++) Is($"disc, girl, stage {i}", DiscShare(true, i), girl[i], 0.005);
        for (int i = 0; i < boy.Length; i++) Is($"disc, boy, stage {i}", DiscShare(false, i), boy[i], 0.005);
        Is("the last stage has the whole grown eye", DiscShare(true, LastStage) + DiscShare(false, LastStage), 2);

        Is("variants of a girl", Variants(true, 0).Count, 7);
        Is("variants of a boy on time", Variants(false, 0).Count, 13);
        Is("variants of a boy, three timings", Timings.SelectMany(timing => Variants(false, timing.Shift)).Distinct().Count(), 24);

        foreach (var row in FounderRows)
        {
            Is($"chance, {row.Name}", AnyChance(row.Look), row.Chance, row.Within);
            Is($"level, {row.Name}", FounderLevel(row.Look, 0, 0.5), row.Level, 0.005);
        }

        foreach ((string name, int r, int g, int b) in HairColours) Is($"redness of {name}", Of((r, g, b), null).Redness, name == "Red" ? 1 : 0);
        Is("the palest skin", Fairness(Vector3.One), 1);
        Is("the darkest skin", Fairness(Stored((41, 47, 50))), 0);

        foreach ((double age, double share) in new[] { (1.5, 0), (3, 0.10), (4.5, 0.25), (6, 0.40), (8, 0.55), (10, 0.70), (13, 0.90), (15, 1), (40, 1) })
            Is(string.Create(CultureInfo.InvariantCulture, $"share at {age}"), Share(age), share);
        Is("a level of 0.0625 never shows", Step(0.0625, 18), 0);
        Is("a half goes to the even step", Step(0.1875, 18), 2);
        Is("the whole pattern", Step(1, 18), 8);

        // A child with parents, from fixed draws.
        foreach ((string name, double[] got, double[] want) in FaceSkin.InheritCases())
        {
            for (int i = 0; i < want.Length; i++) Is($"inherited, {name}, {FaceSkin.InheritColumns[i]}", got[i], want[i], 1e-6);
        }

        return bad;
    }
}
