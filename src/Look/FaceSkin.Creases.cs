using System.Collections.Concurrent;
using System.Globalization;
using Meitou.Data;

namespace MeitouChildrenOfKenshi;

/// <summary>A map of a child's head without the creases of a grown face, or of an old one's with furrows, which a worker is asked to make (V238; design/aging.md 11).</summary>
/// <param name="Target">The full path the finished file gets in the cache folder.</param>
/// <param name="Source">The colour sheet, or for <paramref name="Relief"/> the relief map.</param>
/// <param name="Places">For a relief map the colour sheet on which its places are found; else <paramref name="Source"/>.</param>
/// <param name="Wear">The step of an old face's skin (<see cref="MeitouChildrenOfKenshi.Wear"/>); 0 for a child's.</param>
internal sealed record CreaseFile(string Target, string Source, string Places, CreaseFace Face, double Strength, bool Relief, int Wear = 0);

/// <summary>The maps of one head at one step. A human child's paint is not among them: it is a part of its variant (<see cref="SkinPlan"/>).</summary>
internal sealed record CreasePlan(CreaseFile? Paint, CreaseFile? Relief);

/// <summary>
/// The part of the face skin that takes a grown face's creases off a child's head by its age (V238): which maps a head names at a step, and their
/// making. A human child has one relief map a sex and step beside its variants; a child on Kenshi's Shek heads has a copy of its colour sheet and of
/// its relief map, and none of the brows, eyes and freckles.
/// </summary>
internal static partial class FaceSkin
{
    /// <summary>The word in the name of a relief map made here, beside <see cref="VariantWord"/> and <see cref="MaskWord"/>.</summary>
    internal const string ReliefWord = ".cokrelief.";

    private const string NormalMap = "normal map";

    private static readonly ConcurrentDictionary<(string Paint, string? Relief, byte Step), CreasePlan?> CreasePlans = new();
    private static readonly ConcurrentDictionary<(string Paint, string? Relief, byte Wear, CreaseFace Face), CreasePlan?> WornPlans = new();
    private static int _firstCreaseLogged, _firstWornLogged;

    /// <summary>Kenshi's colour sheets of the Shek heads.</summary>
    private static readonly (string Name, CreaseFace Face)[] ShekPaints =
    [
        ("bone_female_head_diffuse_HI.dds", CreaseFace.ShekGirl),
        ("bone_female_head_diffuse_variant2_HI.dds", CreaseFace.ShekGirl),
        ("bone_female_head_diffuse_variant3_HI.dds", CreaseFace.ShekGirl),
        ("bone_male_head_diffuse_HI.dds", CreaseFace.ShekBoy),
        ("bone_male_head_diffuse_variant2_HI.dds", CreaseFace.ShekBoy),
        ("bone_male_head_diffuse_variant3_HI.dds", CreaseFace.ShekBoy),
    ];

    /// <summary>
    /// The relief maps, each with the one colour sheet on which its places are found, as in the trial: a relief map is shared by heads of several
    /// colours (Kenshi's third Shek head of a sex names the first relief map), and one file a step is made of it.
    /// Choice: a human one takes the blue-eyed sheet with the paint of the youngest at every step, as the trial did; V238 names no sheet.
    /// </summary>
    private static readonly (string Name, CreaseFace Face, string Places)[] Reliefs =
    [
        ("headFemaleChildNormal.dds", CreaseFace.Girl, "headFemaleChildDiffuse_eyes_blue.dds"),
        ("headMaleChildNormal.dds", CreaseFace.Boy, "headMaleChildDiffuse_eyes_blue.dds"),
        ("bone_female_head_normal_HI.dds", CreaseFace.ShekGirl, "bone_female_head_diffuse_HI.dds"),
        ("bone_female_head_normal_variant2_HI.dds", CreaseFace.ShekGirl, "bone_female_head_diffuse_variant2_HI.dds"),
        ("bone_male_head_normal_HI.dds", CreaseFace.ShekBoy, "bone_male_head_diffuse_HI.dds"),
        ("bone_male_head_normal_variant2_HI.dds", CreaseFace.ShekBoy, "bone_male_head_diffuse_variant2_HI.dds"),
    ];

    /// <summary>Makes a map without creases, as <see cref="Maker"/> makes the others. Without one a map that is not in the folder is not waited for.</summary>
    internal static Func<CreaseFile, bool>? CreaseMaker { get; set; }

    /// <summary>The ages at which a girl's paint changes, one inside each pair of a stage and a step.</summary>
    private static IEnumerable<double> GirlAges => Enumerable.Range(1, FaceCurves.CreaseSteps(true)).Select(static step => FaceCurves.CreaseAge(true, step))
        .Concat(FaceCurves.BrowStages(true).Take(FaceCurves.LastStage + 1).Select(static stage => stage.From)).Distinct();

    private static bool IsGirl(CreaseFace face) => face is CreaseFace.Girl or CreaseFace.ShekGirl;

    private static string CreasePart(int step) => step == 0 ? "" : string.Create(CultureInfo.InvariantCulture, $".c{step}");

    /// <summary>
    /// The maps without creases that a head names at this skin's step, or null for step 0 and for a head whose colour sheet is none of the 22 child sheets
    /// and none of Kenshi's Shek sheets. A relief map that is not the one of such a head stays as it is.
    /// </summary>
    internal static CreasePlan? CreasesFor(string installRoot, GameRecord? head, SkinSide skin)
    {
        if (skin.Wear > 0) return WornFor(installRoot, head, skin);
        if (skin.Crease == 0 || head?.GetPath(TextureMap) is not { Length: > 0 } paint) return null;

        // A head that wears copies made here is known by the maps they came from.
        if (Origins.TryGetValue(paint, out string? own)) paint = own;
        string? relief = head.GetPath(NormalMap);
        if (relief is not null && Origins.TryGetValue(relief, out own)) relief = own;
        return CreasePlans.GetOrAdd((paint, relief, skin.Crease), static (key, root) =>
        {
            CreaseFace face;
            CreaseFile? paint = null;
            if (FaceCurves.LineOf(key.Paint, 0) is { } line)
            {
                face = line.Female ? CreaseFace.Girl : CreaseFace.Boy;
            }
            else if (ShekPaints.FirstOrDefault(sheet => Names(key.Paint, sheet.Name)) is { Name: not null } shek)
            {
                face = shek.Face;
                paint = PaintFile(root, key.Paint, face, key.Step);
            }
            else
            {
                return null;
            }

            CreaseFile? relief = key.Relief is { Length: > 0 } map && Reliefs.FirstOrDefault(r => r.Face == face && Names(map, r.Name)) is { Name: not null } known
                ? ReliefFile(root, map, known.Places, face, key.Step) : null;
            return paint is null && relief is null ? null : new CreasePlan(paint, relief);
        }, installRoot);
    }

    private static string WearPart(int wear) => wear == 0 ? "" : string.Create(CultureInfo.InvariantCulture, $".w{wear}");

    /// <summary>The maps of an old one's head, whatever head it is: its relief map, and its colour sheet unless that is one of the 22, whose variant is worn already.</summary>
    private static CreasePlan? WornFor(string installRoot, GameRecord? head, SkinSide skin)
    {
        if (head?.GetPath(TextureMap) is not { Length: > 0 } paint) return null;
        if (Origins.TryGetValue(paint, out string? own)) paint = own;
        string? relief = head.GetPath(NormalMap);
        if (relief is not null && Origins.TryGetValue(relief, out own)) relief = own;
        return WornPlans.GetOrAdd((paint, relief, skin.Wear, skin.Worn), static (key, root) =>
        {
            CreaseFile? File(string map, bool relief)
            {
                if (SkinMaps.Source(root, map, quiet: true) is not { } source || Identity(source) is not { } id) return null;

                string target = Path.Combine(_cache, $"{Path.GetFileNameWithoutExtension(source)}.{id}{WearPart(key.Wear)}{(relief ? ReliefWord : VariantWord)}{key.Face}.a{AlgorithmVersion}.dds");
                Origins.TryAdd(target, map);
                return new CreaseFile(target, source, source, key.Face, 0, relief, key.Wear);
            }

            CreaseFile? worn = FaceCurves.LineOf(key.Paint, 0) is null ? File(key.Paint, relief: false) : null, deep = key.Relief is { Length: > 0 } map ? File(map, relief: true) : null;
            return worn is null && deep is null ? null : new CreasePlan(worn, deep);
        }, installRoot);
    }

    /// <summary>Whether a record's path names this file; records write both kinds of slash.</summary>
    private static bool Names(string path, string file) => path.AsSpan(path.LastIndexOfAny(['/', '\\']) + 1).Equals(file, StringComparison.OrdinalIgnoreCase);

    private static CreaseFile? PaintFile(string root, string map, CreaseFace face, int step)
    {
        if (SkinMaps.Source(root, map, quiet: true) is not { } sheet || Identity(sheet) is not { } id) return null;

        string target = Path.Combine(_cache, $"{Path.GetFileNameWithoutExtension(sheet)}.{id}{CreasePart(step)}{VariantWord}young.a{AlgorithmVersion}.dds");
        Origins.TryAdd(target, map);
        return new CreaseFile(target, sheet, sheet, face, FaceCurves.CreaseStrength(IsGirl(face), step), Relief: false);
    }

    private static CreaseFile? ReliefFile(string root, string map, string places, CreaseFace face, int step)
    {
        if (SkinMaps.Source(root, map, quiet: true) is not { } source || Identity(source) is not { } id
            || SkinMaps.Source(root, places, quiet: true) is not { } paint || Identity(paint) is not { } paintId)
            return null;

        string target = Path.Combine(_cache, $"{Path.GetFileNameWithoutExtension(source)}.{id}{CreasePart(step)}{ReliefWord}{paintId}.a{AlgorithmVersion}.dds");
        Origins.TryAdd(target, map);
        return new CreaseFile(target, source, paint, face, FaceCurves.CreaseStrength(IsGirl(face), step), Relief: true);
    }

    /// <summary>The girls' maps of every step but a human girl's paint, for <see cref="Ahead"/>.</summary>
    private static IEnumerable<CreaseFile> GirlCreaseFiles(string root)
    {
        for (int step = 1; step <= FaceCurves.CreaseSteps(true); step++)
        {
            foreach ((string name, CreaseFace face, string places) in Reliefs)
                if (IsGirl(face) && ReliefFile(root, name, places, face, step) is { } relief) yield return relief;
            foreach ((string name, CreaseFace face) in ShekPaints)
                if (IsGirl(face) && PaintFile(root, name, face, step) is { } paint) yield return paint;
        }
    }

    /// <summary>On a worker: a finished file is taken as it is.</summary>
    private static bool Make(Func<CreaseFile, bool> maker, CreaseFile file) =>
        (File.Exists(file.Target) && Dxt5.IsWholeFile(file.Target)) || (maker(file) && Dxt5.IsWholeFile(file.Target));

    /// <summary>The mod's own <see cref="CreaseMaker"/>.</summary>
    internal static bool MakeCreases(CreaseFile file) => SheetVariants.Finish(file.Target, () =>
    {
        byte[] source = File.ReadAllBytes(file.Source);
        int size = SheetVariants.SizeOf(source);
        float[][] own = SheetVariants.Planes(source, Dxt5.Levels(source)[0], alpha: file.Relief), made = [.. own.Select(static plane => (float[])plane.Clone())];
        if (file is { Wear: > 0, Relief: true }) Wear.Relief(made, size, file.Face, file.Wear);
        else if (file.Wear > 0) Wear.Paint(made, size, file.Face, file.Wear);
        else if (file.Relief) Creases.Relief(made, PlacesPicture(file, size), size, file.Face, file.Strength);
        else Creases.Paint(made, size, file.Face, file.Strength);
        return SheetVariants.Repack(source, own, made, keepLevels: true);
    });

    /// <summary>The colour sheet a relief map's places are found on, at the relief map's size; a human one with the paint of the youngest, as in the trial.</summary>
    private static float[][] PlacesPicture(CreaseFile file, int size)
    {
        byte[] sheet = File.ReadAllBytes(file.Places);
        foreach (Dxt5.Level level in Dxt5.Levels(sheet))
        {
            if (level.Width != size || level.Height != size) continue;

            float[][] picture = SheetVariants.Planes(sheet, level);
            return file.Face is CreaseFace.Girl or CreaseFace.Boy ? SheetVariants.Compose(picture, size, file.Face == CreaseFace.Girl, default) : picture;
        }

        throw new NotSupportedException($"no picture of {size} x {size} in {Path.GetFileName(file.Places)}");
    }

    private static void SayFirstWorn(string? paint, string? relief)
    {
        if (Interlocked.Exchange(ref _firstWornLogged, 1) == 0)
            Say($"[cok] first worn face: paint {(paint is null ? "-" : Path.GetFileName(paint))}, relief {(relief is null ? "-" : Path.GetFileName(relief))}");
    }

    private static void SayFirstCreases(string? paint, string? relief)
    {
        if (Interlocked.Exchange(ref _firstCreaseLogged, 1) == 0)
            Say($"[cok] first face without creases: paint {(paint is null ? "-" : Path.GetFileName(paint))}, relief {(relief is null ? "-" : Path.GetFileName(relief))}");
    }
}
