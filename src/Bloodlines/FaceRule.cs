using Meitou.Content;
using Meitou.Data;
using Meitou.Data.Characters;

namespace MeitouChildrenOfKenshi;

/// <summary>
/// One face trait as an axis the child inherits: its heritability, and the slider a man's and a woman's face carry it under (null: that
/// sex has none).
/// </summary>
public sealed record FaceAxis(string Trait, double H2, string? Male, string? Female)
{
    public string? KeyFor(bool female) => female ? Female : Male;
}

/// <summary>An axis in the sliders' own units for one sex of one race: the editor's range, taken as two standard deviations to each
/// side of the mean.</summary>
public readonly record struct FaceSpan(double Lo, double Hi, double Mean)
{
    public double Sd => (Hi - Lo) / 4;

    public double Z(double value) => Sd > 0 ? (value - Mean) / Sd : 0;

    public double At(double z) => Math.Clamp(Mean + Sd * z, Lo, Hi);
}

/// <summary>
/// The numbers of the face rule (design/childhood.md 4.5), moved from the patch's <c>FaceModel</c> without its generator. The player
/// decided them (answers 24 and 25).
/// </summary>
public static class FaceModel
{
    /// <summary>The z of a child is held within this to both sides.</summary>
    public const double MostZ = 2;

    /// <summary>In the order in which they are drawn. 0.50 stands where no figure was found: it is the one for the face as a whole.</summary>
    public static IReadOnlyList<FaceAxis> Axes { get; } =
    [
        new("Eye spacing", 0.59, "close_eyes", "close_eyes"),
        new("Eye size and opening", 0.52, "big_eyes", "big_eyes"),
        new("Eye size and opening", 0.52, "narrow_eyes", "narrow_eyes"),
        new("Eye height, depth, tilt", 0.50, "high_eyes", "high_eyes"),
        new("Eye height, depth, tilt", 0.50, "shallow_eyes", "shallow_eyes"),
        new("Eye height, depth, tilt", 0.50, "tiltup_eyes", "tiltup_eyes"),
        new("Brow height and tilt", 0.50, "high_brow", "high_brows"),
        new("Brow height and tilt", 0.50, "tiltup_brow", "tiltup_brow"),
        new("Nose projection", 0.53, "long_nose", "long_nose"),
        new("Nose height", 0.57, "high_nose", "high_nose"),
        new("Nose width", 0.70, "wide_nose", "wide_nose"),
        new("Nose bridge", 0.54, "arch_nose", "arch_nose"),
        new("Nose tip tilt", 0.50, "tiltup_nose", "tiltup_nose"),
        new("Lip prominence", 0.58, "big_mouth", "big_mouth"),
        new("Mouth width", 0.51, "wide_mouth", "wide_mouth"),
        new("Cheekbone width", 0.70, "wide_cheekbones", "wide_cheekbones"),
        new("Chin depth", 0.49, "overbite", "overbite"),
        new("Chin height", 0.34, null, "up_chin"),
        new("Chin width", 0.70, null, "wide_chin"),
        // One trait across the sexes: a man's jaw is the width of the bone, a woman's the pair wide and narrow.
        new("Jaw width", 0.66, "Jaw", "wide_jaw"),
        new("Cheek fullness", 0.47, null, "wide_cheeks"),
        new("Head size", 0.70, "Head size", "Head size"),
        new("Head width", 0.66, "Head shape", "Head shape"),
    ];

    /// <summary>Steps 5 and 6: the z the parents' own z predict, and the standard deviation an additive model leaves around it. A parent
    /// who is not known for the axis is null; null when neither is.</summary>
    public static (double Expected, double Residual)? Predict(double h2, double? father, double? mother) => (father, mother) switch
    {
        ({ } f, { } m) => (h2 * (f + m) / 2, Math.Sqrt(1 - h2 * h2 / 2)),
        ({ } f, null) => (h2 / 2 * f, Math.Sqrt(1 - h2 * h2 / 4)),
        (null, { } m) => (h2 / 2 * m, Math.Sqrt(1 - h2 * h2 / 4)),
        _ => null,
    };

    /// <summary>Two numbers in [0, 1) made one of the standard normal distribution (Box and Muller).</summary>
    public static double Gauss(double u1, double u2) => Math.Sqrt(-2 * Math.Log(1 - u1)) * Math.Cos(2 * Math.PI * u2);
}

/// <summary>
/// The character editor's limits of each race and sex, read from the game's files once for the run of the game, held by
/// <see cref="CokHost"/>. Asked in the serial step only.
/// </summary>
public sealed class EditorLimits(Func<string, bool, AppearanceLimits?> read, Action<string> log)
{
    private readonly Dictionary<(string Race, bool Female), AppearanceLimits?> _known = [];
    private readonly HashSet<string> _told = new(StringComparer.Ordinal);

    /// <summary>Null when the race has none for this sex, which is said once for each race: its children then keep the body rule's
    /// values in the face (design/childhood.md 5, row 2).</summary>
    public AppearanceLimits? Of(string raceId, bool female)
    {
        if (_known.TryGetValue((raceId, female), out AppearanceLimits? limits)) return limits;

        _known[(raceId, female)] = limits = read(raceId, female);
        if (limits is null && _told.Add(raceId)) log($"face: no editor limits for the race '{raceId}', so no face is inherited by its ranges");
        return limits;
    }

    /// <summary>From the merged game data and the race's file in the game's folder, as the character editor reads them.</summary>
    internal static AppearanceLimits? Read(GameDatabase? data, string installRoot, string raceId, bool female) =>
        data?.Find(raceId) is { } race ? CharacterDraft.ReadLimits(data, installRoot, race, female) : null;

    /// <summary>The game's folder: where the engine finds it, else the one the mod itself lies in; empty when neither is one.</summary>
    internal static string InstallRoot(string modFolder) => (GameInstall.Locate() ?? Above(modFolder))?.Root ?? "";

    /// <summary>The game whose <c>mods</c> folder holds this mod folder; null for a mod that lies elsewhere.</summary>
    internal static GameInstall? Above(string modFolder) =>
        Directory.GetParent(Path.TrimEndingDirectorySeparator(modFolder))?.Parent?.FullName is { } root && GameInstall.IsValid(root)
            ? GameInstall.Open(root)
            : null;
}

/// <summary>
/// One axis of one child before anything is drawn: the slider it was found under, the pair it belongs to (<see cref="Neg"/> null: it
/// stands alone), the range of the child's own sex and race, and what the parents predict.
/// </summary>
public readonly record struct FaceTrait(string Key, string Pos, string? Neg, FaceSpan Span, double Expected, double Residual)
{
    /// <summary>Steps 6 and 7. Both numbers are drawn at every scatter, also at 0, so that a test's list is used up in one way.</summary>
    public double Draw(double scatter, Dice dice, DrawKey key)
    {
        int n = 2 * Dice.NameHash(Key);
        double u1 = dice.Next(key, DrawKind.FaceScatter, n), u2 = dice.Next(key, DrawKind.FaceScatter, n + 1);
        return Span.At(Math.Clamp(Expected + FaceModel.Gauss(u1, u2) * scatter * Residual, -FaceModel.MostZ, FaceModel.MostZ));
    }

    /// <summary>What a slider of the axis gets of a drawn value: the whole of it when it stands alone, else the side that is its own.</summary>
    public float Share(string slider, double value) => (float)(Neg is null ? value : Math.Max(slider == Pos ? value : -value, 0));
}

/// <summary>
/// The inherited face (design/childhood.md 4.5, row I7 of 3.3): each axis follows both parents by its heritability, measured against the
/// range of each one's own sex and race, with a scatter around what they predict. It reads the parents' values and changes only the goals.
/// </summary>
public static class FaceRule
{
    /// <summary>The prefix of a Shek's face sliders. It is written out, and not taken from the race files: the ranges are the game's.</summary>
    internal const string Bone = "bone_";

    private static readonly SliderPairs Pairs = new(["", Bone]);

    /// <summary>
    /// Writes the face over the goals of the body rule. With two known parents only sliders that have a goal already are written; with
    /// one known parent there are no goals before (design/childhood.md 4.9), and the sliders the child can inherit are written.
    /// </summary>
    /// <param name="father">Null: not known. So for <paramref name="mother"/>.</param>
    /// <param name="childRace">The child's race. Its face is measured by the limits of the race it becomes as an adult.</param>
    /// <param name="scatter">The setting <c>FaceScatter</c>.</param>
    /// <param name="sources">Told which goals are the face rule's, when given.</param>
    public static void Apply(Dictionary<string, float> goal, ParentValues? father, ParentValues? mother, RaceEntry childRace, bool female,
        EditorLimits limits, double scatter, Dice dice, DrawKey key, IDictionary<string, GoalSource>? sources = null)
    {
        HashSet<string>? inheritable = father is null || mother is null ? new(SliderMix.Names(childRace, female), StringComparer.Ordinal) : null;

        void Write(string slider, in FaceTrait trait, double value)
        {
            if (!(inheritable?.Contains(slider) ?? goal.ContainsKey(slider))) return;

            goal[slider] = trait.Share(slider, value);
            if (sources is not null) sources[slider] = GoalSource.Face;
        }

        foreach (FaceTrait trait in Traits(father, mother, childRace, female, limits))
        {
            // Drawn also when no slider of it is written, so that a test's list does not hang on the goals.
            double value = trait.Draw(scatter, dice, key);
            Write(trait.Pos, trait, value);
            if (trait.Neg is not null) Write(trait.Neg, trait, value);
        }
    }

    /// <summary>Steps 1 to 5: the axes that a child of this sex has and at least one parent is known for, in the order of the table.</summary>
    internal static IEnumerable<FaceTrait> Traits(ParentValues? father, ParentValues? mother, RaceEntry childRace, bool female, EditorLimits limits)
    {
        foreach (FaceAxis axis in FaceModel.Axes)
        {
            if (Find(axis, childRace.AdultRaceId, female, limits) is not var (key, pos, neg, span, _)) continue;
            if (FaceModel.Predict(axis.H2, ParentZ(axis, father, limits), ParentZ(axis, mother, limits)) is not var (expected, residual)) continue;

            yield return new FaceTrait(key, pos, neg, span, expected, residual);
        }
    }

    /// <summary>Step 4: how far a parent is from the mean of its own sex and race; null when it is unknown for the axis.</summary>
    private static double? ParentZ(FaceAxis axis, ParentValues? parent, EditorLimits limits)
    {
        if (parent is null || Find(axis, parent.RaceId, parent.Female, limits) is not var (key, pos, neg, span, pose)) return null;

        // A body slider that is not there stands in the middle; a pose that is not there is a neutral face.
        double Pose(string? slider) => slider is null ? 0 : parent.Floats.GetValueOrDefault(slider);
        return span.Z(pose ? Pose(pos) - Pose(neg) : parent.Floats.TryGetValue(key, out float value) ? value : span.Mean);
    }

    /// <summary>
    /// Steps 1 to 3 for one sex of one race: the editor's row of the axis, by its plain slider or else by the Shek's, with the pair and the
    /// range. A row that drives a face pose counts in hundredths, one without is a slider of the body file.
    /// </summary>
    private static (string Key, string Pos, string? Neg, FaceSpan Span, bool Pose)? Find(FaceAxis axis, string raceId, bool female, EditorLimits limits)
    {
        if (raceId.Length == 0 || axis.KeyFor(female) is not { } plain || limits.Of(raceId, female) is not { } editor) return null;

        foreach (string key in (string[])[plain, Bone + plain])
        {
            if (editor.Ranges.FirstOrDefault(r => r.Target is null ? r.Name == key : r.Target == key || r.TargetOpposite == key) is not { } row) continue;

            (string pos, string? neg) = Pairs.Of(key) is var (first, second) ? (first, second) : (key, null);
            FaceSpan span = SpanOf(row, neg);

            // Choice: a row whose lower end is above its upper one, which only a broken file of another mod can hold, counts as no row. The
            // design does not name it; a throw here would cost the child its whole inheritance.
            return span.Lo <= span.Hi ? (key, pos, neg, span, row.Target is not null) : null;
        }

        return null;
    }

    private static FaceSpan SpanOf(AppearanceRange row, string? neg)
    {
        if (row.Target is null) return new FaceSpan(row.Min, row.Max, row.Mid);

        double lo = row.Min * 0.01, hi = row.Max * 0.01;
        if (row.Target == neg) return new FaceSpan(-hi, -lo, 0);

        // The lower end of the row drives another pose, which is no pair of this one: that end is not this slider's.
        return new FaceSpan(neg is null && row.TargetOpposite is not null ? Math.Max(lo, 0) : lo, hi, 0);
    }

    /// <summary>
    /// The part <c>face</c> of <c>cok-odds</c> (design/tests.md 3.2; V91): the goal that a child of the two gets for one face slider, drawn
    /// by the rule itself with the scatter of the settings.
    /// Choice: as in the part <c>mix</c> boys and girls take turns, a boy first, and only one sex where the other has no such goal; the
    /// number is the slider's own goal, so of a pair it is 0 whenever the other member is the one above 0. There are no outcomes.
    /// </summary>
    internal static Func<long, OddsDraw> Odds(ParentValues father, ParentValues mother, RaceRegistry races, EditorLimits limits, double scatter, string slider,
        Dice dice)
    {
        RaceEntry child = SliderMix.ChildRace(father, mother, races);
        FaceTrait[] sexes = [.. new[] { false, true }
            .Where(female => SliderMix.Goals(father, mother, child, female, races.SliderPairs, static _ => 0).ContainsKey(slider))
            .SelectMany(female => Traits(father, mother, child, female, limits).Where(trait => trait.Pos == slider || trait.Neg == slider))];
        if (sexes.Length == 0) throw new CommandError($"no child of the two inherits '{slider}' by the face rule");

        return entity =>
        {
            FaceTrait trait = sexes[entity % sexes.Length];
            return new OddsDraw(trait.Share(slider, trait.Draw(scatter, dice, new DrawKey(null, entity, 0))));
        };
    }

    /// <summary>Its words: <c>&lt;father&gt; &lt;mother&gt; &lt;key&gt;</c>, the parents as they would be read now.</summary>
    internal static void AddOdds(OddsParts parts) =>
        parts.Add("face", "<father> <mother> <key>", static (call, dice) =>
        {
            (ParentValues father, ParentValues mother, string slider) = SliderMix.OddsWords(call);
            return Odds(father, mother, call.World.Races, call.Host.EditorLimits, call.World.Settings.FaceScatter, slider, dice);
        });
}
