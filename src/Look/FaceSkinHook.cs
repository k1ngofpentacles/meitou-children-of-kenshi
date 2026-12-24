using System.Collections.Concurrent;
using System.Globalization;
using System.Reflection;
using HarmonyLib;
using Meitou.Data;
using Meitou.Data.Characters;
using Meitou.Data.Fcs;
using Meitou.Data.World;

namespace MeitouChildrenOfKenshi;

/// <summary>A file of the face skin that a worker is asked to make (design/faceskin.md 3.6, 3.9).</summary>
/// <param name="Target">The full path the finished file gets in the cache folder.</param>
/// <param name="Source">A variant: the child sheet. A mask: the girls' brown-eyed sheet, from which the spots are read (3.4).</param>
/// <param name="Eye">A variant: Kenshi's sheet with the grown eye; null when it is not on disk (the child's disc stays, V115).</param>
/// <param name="Mask">True for a freckle mask; then <paramref name="Half"/> says which of a pattern's two files.</param>
internal sealed record SkinFile(string Target, string Source, string? Eye, EyeLine Line, SkinSide Skin, bool Mask, int Half);

/// <summary>What one look's face skin names: the files, and where the look's head came from.</summary>
/// <param name="Sheet">The child sheet on disk.</param>
/// <param name="Eye">Kenshi's sheet on disk, or null.</param>
/// <param name="Variant">The variant's full path in the cache folder.</param>
/// <param name="Mask">The mask's full path, null at step 0 or when its source is not on disk.</param>
/// <param name="Channel">The mask's channel for the step: 0 red, 1 green, 2 blue, 3 alpha.</param>
internal sealed record SkinPlan(EyeLine Line, string Sheet, string? Eye, string Variant, string? Mask, int Half, int Channel);

/// <summary>
/// The face skin's part of the postfix on <c>CharacterAppearance.Build</c> (design/faceskin.md 3.6), for both sexes: a look whose
/// side entry has a <see cref="SkinSide"/> and whose head names one of the 22 child sheets gets a copy of its head record that
/// names the sheet's variant for its stages, and, at a freckle step above 0 and without a beard, an overlay record that names the
/// mask. Both only when the file is finished: the engine's texture cache remembers a missing name for the whole session, so a name
/// is never given before the file is whole and in place (point 4).
/// <para>
/// The table of finished files and the waiting list are the body maps' (<see cref="SkinMaps.Files"/>). The files
/// themselves are made by <see cref="Maker"/>. Like the first part, this one knows no world and has its own
/// catch.
/// </para>
/// </summary>
internal static class FaceSkin
{
    /// <summary>The name <c>cok-hook-fail</c> knows the face skin by (design/faceskin.md 5).</summary>
    internal const string HookName = "skin";

    /// <summary>The version of the painting in a file's name (3.9): a changed algorithm makes new files.</summary>
    internal const int AlgorithmVersion = 1;

    /// <summary>The sheet the freckles are read from, whatever sheet the character has (3.4).</summary>
    internal const string MaskSource = "headFemaleChildDiffuse.dds";

    /// <summary>The words in a file's name that say what it is; no file of the game or of a mod has them (3.9).</summary>
    internal const string VariantWord = ".cokface.", MaskWord = ".cokfreckles.";

    private const string ModId = "MeitouChildrenOfKenshi";
    private const string TextureMap = "texture map";

    private static MethodInfo? _setHead, _setBeard;
    private static volatile bool _available, _overlay;
    private static int _missingLogged, _faultLogged, _firstLogged;
    private static int _set;
    private static int _failVariant, _failMask;
    private static string _cache = "";

    // One copy per head id and file, one overlay record per file and channel, made once and shared (3.6 point 2, 3.4).
    private static readonly ConcurrentDictionary<(string Head, string File), GameRecord> Heads = new();
    private static readonly ConcurrentDictionary<(string File, int Channel), GameRecord> Overlays = new(new FileAndChannel());

    // A variant's path, and the sheet the head named before the copy took its place: a look that already wears a copy (the one
    // cok-skin reads) is still known by its sheet.
    private static readonly ConcurrentDictionary<string, string> Origins = new(StringComparer.OrdinalIgnoreCase);

    // The part of a name that says which file on disk it was made from: asked of the disk once in a session.
    private static readonly ConcurrentDictionary<string, string> Identities = new(StringComparer.OrdinalIgnoreCase);
    private static readonly ConcurrentDictionary<(string Sheet, string? Eye, SkinSide Skin, byte Number), SkinPlan> Plans = new();

    private sealed class FileAndChannel : IEqualityComparer<(string File, int Channel)>
    {
        public bool Equals((string File, int Channel) a, (string File, int Channel) b) =>
            a.Channel == b.Channel && string.Equals(a.File, b.File, StringComparison.OrdinalIgnoreCase);

        public int GetHashCode((string File, int Channel) key) => HashCode.Combine(StringComparer.OrdinalIgnoreCase.GetHashCode(key.File), key.Channel);
    }

    /// <summary>The postfix is in and the setter of <c>Head</c> was found: variants are set. Without it no overlay is set on a
    /// girl either, or she would have both sets of freckles (design/faceskin.md 5, second row).</summary>
    internal static bool Available => _available;

    /// <summary>The postfix is in and the setter of <c>Beard</c> was found: overlays are set.</summary>
    internal static bool OverlayAvailable => _overlay;

    /// <summary>
    /// Makes a file on a worker and says whether it is in place; given in <see cref="Install"/>. Without one (a test) a file that is
    /// not in the folder is neither waited for nor counted as failed: the head stays, and no second look follows.
    /// </summary>
    internal static Func<SkinFile, bool>? Maker { get; set; }

    /// <summary>How many looks have had a head or an overlay set, for a test.</summary>
    internal static int Set => Volatile.Read(ref _set);

    internal static string Cache => _cache;

    #region Start

    /// <summary>
    /// After <see cref="SkinMaps.Install"/>, whose postfix this part hangs on: looks the two setters up once, cleans the cache folder
    /// (<see cref="SkinCache"/>), and enters every whole file left there in the table of finished files, before any look is built (3.9). A member that is not found never
    /// stops the mod: one line, and the faces stay as the game draws them.
    /// </summary>
    internal static void Install()
    {
        try
        {
            if (!SkinMaps.HookIn)
            {
                Missing(SkinMaps.Member, "the authored face sheets stay, and no freckles are drawn");
                return;
            }

            _setHead = AccessTools.PropertySetter(typeof(CharacterAppearance), "Head");
            _setBeard = AccessTools.PropertySetter(typeof(CharacterAppearance), "Beard");
            _cache = LoadCaches.Folder(ModId, "face-skin");
            int found = SkinCache.Open(_cache, SkinMaps.Files);
            _available = _setHead is not null;
            _overlay = _setBeard is not null;
            Maker = MakeFile;
            if (_setHead is null) Missing("the setter of CharacterAppearance.Head", "the authored face sheets stay, and no freckles are drawn on girls");
            else if (_setBeard is null) Missing("the setter of CharacterAppearance.Beard", "no freckles are drawn");
            if (found > 0) Say($"[cok] skin: {found} made earlier");
        }
        catch (Exception e)
        {
            _available = _overlay = false;
            Missing($"{SkinMaps.Member} ({e.GetType().Name}: {e.Message.ReplaceLineEndings(" ")})", "the authored face sheets stay, and no freckles are drawn");
        }
    }

    private static void Missing(string member, string then)
    {
        if (Interlocked.Exchange(ref _missingLogged, 1) == 0) Say($"[cok] skin: {member} not found; {then}");
    }

    /// <summary><c>cok-hook-fail skin</c>: both guards off until the game is closed (design/faceskin.md 5).</summary>
    internal static void TreatAsMissing()
    {
        _available = _overlay = false;
        Missing(SkinMaps.Member, "the authored face sheets stay, and no freckles are drawn");
    }

    /// <summary>For a test without a game: the guards, the folder and the maker, and every table empty.</summary>
    internal static void ForTest(bool available, bool overlay, string cache, Func<SkinFile, bool>? maker)
    {
        _setHead ??= AccessTools.PropertySetter(typeof(CharacterAppearance), "Head");
        _setBeard ??= AccessTools.PropertySetter(typeof(CharacterAppearance), "Beard");
        _available = available;
        _overlay = overlay;
        _cache = cache;
        Maker = maker;
        Heads.Clear();
        Overlays.Clear();
        Origins.Clear();
        Identities.Clear();
        Plans.Clear();
        _missingLogged = _faultLogged = _firstLogged = 0;
        _failVariant = _failMask = 0;
        SkinCache.ForTest(null);
    }

    /// <summary><c>cok-throw skin-variant</c> and <c>skin-mask</c> (design/tests.md 3.2): the next file of that kind that is to be
    /// made is not.</summary>
    internal static void FailNext(bool mask) => Interlocked.Exchange(ref mask ? ref _failMask : ref _failVariant, 1);

    /// <summary>A line in the log, from any thread. Never throws.</summary>
    internal static void Say(string line)
    {
        try
        {
            SkinMaps.Log?.Invoke(line);
        }
        catch (Exception)
        {
            // Nothing can be said about a logger that cannot log.
        }
    }

    /// <summary>The catch of this part of the postfix: one line in a session, and the engine's head and beard stay.</summary>
    internal static void Fault(Exception e)
    {
        if (Interlocked.Exchange(ref _faultLogged, 1) == 0)
            Say($"[cok] look failed: face skin: {e.GetType().Name}: {e.Message.ReplaceLineEndings(" ")}");
    }

    #endregion

    #region The side entry

    /// <summary>
    /// The skin part of a child's side entry at a model age (3.6): the stages of its sex at that age, its beard timing, and the step
    /// of its freckles. Null without a skin state (3.1).
    /// Choice: every child with a skin state gets it, of whatever race; the hook leaves a head that names none of the 22 sheets. The
    /// design has null "for a race without these heads", which nothing here can ask yet; the cost is one look at each of a Shek
    /// child's stage changes, at ages where its look changes anyway.
    /// </summary>
    internal static SkinSide? SideFor(Child child, double q) => SideOf(child, child.Female, child.GrownEye, q);

    /// <summary>The skin part of a character that has come of age with this mod (3.6, 3.7), on a day of the clock.</summary>
    internal static SkinSide? SideFor(Genes genes, double day) => SideOf(genes, genes.Female, genes.GrownEye, AgeOf(genes, day));

    /// <summary>
    /// The skin part of an adult without a skin state who wears a "(Swap)" head (3.6; V39b, V113, V114): the sheet with all its
    /// authored paint and the grown eye of the head's own colour, no overlay. Null for any other head.
    /// Choice: a "(Swap)" head is known by its sheet, one of the 22, and by not being one of the 22 child heads. The design names the
    /// heads by the word in their names, which another mod's copy of one, or a translation, need not keep.
    /// </summary>
    internal static SkinSide? SideFor(GameRecord? head, bool female)
    {
        if (LineOf(head) is not { } line || line.Female != female || FaceCurves.IsChildHead(head!.StringId)) return null;

        return female ? new SkinSide(FaceCurves.AuthoredStage, 0, 0, 0) : new SkinSide(FaceCurves.LastStage, (byte)(FaceCurves.BeardStages.Count - 1), 0, 0);
    }

    /// <summary>The usual eye line of the sheet a head names, or null when it names none of the 22: "a race with these heads" is asked by
    /// the head the character wears. A look that wears a copy made here is known by the sheet the copy came from.</summary>
    internal static EyeLine? LineOf(GameRecord? head)
    {
        if (head?.GetPath(TextureMap) is not { Length: > 0 } map) return null;

        return FaceCurves.LineOf(Origins.TryGetValue(map, out string? origin) ? origin : map, 0);
    }

    // The number of the grown eye is written as 0 at stage 0, where the share of the disc is 0 and the picture is the usual line's (V43).
    private static SkinSide? SideOf(ISkinState state, bool female, byte grownEye, double age)
    {
        if (state.Freckles is not float level) return null;

        int brow = FaceCurves.BrowStageAt(female, age);
        return new SkinSide((byte)brow, (byte)FaceCurves.BeardStageAt(female, age, state.BeardShift), state.Pattern,
            (byte)FaceCurves.Step(level, age), brow == 0 ? (byte)0 : grownEye);
    }

    /// <summary>The age after maturity (3.7), in the character's own model years. Without a length of a year it is the age at which
    /// the latest beard is whole.</summary>
    internal static double AgeOf(Genes genes, double day) =>
        genes.YearDays > 0 ? GrowthCurve.AdultAge + Math.Max(0, day - genes.MaturedDay) / genes.YearDays : 22 + FaceCurves.ShiftYears;

    /// <summary>
    /// The genes a tracked child takes its face skin from, or null when it takes it from its <see cref="Child"/> (3.7): only a grown
    /// one that stays in its child race has them, and not while a mark keeps it a child, whose face stays at the age it had.
    /// </summary>
    internal static Genes? GrownOf(CokWorld world, Child child) =>
        child is { Phase: Phase.Grown, GrownBy: GrownBy.None } && world.Growth.OverrideOf(child.TemplateId) is not { Full: true }
            ? world.Genes.GetValueOrDefault(child.Lasting)
            : null;

    #endregion

    #region File names

    /// <summary>What a name says of the file it was made from: a hash of its full path, its length and its write time. Null when
    /// the file is not there.</summary>
    internal static string? Identity(string path) => Identities.GetOrAdd(path, static p =>
    {
        try
        {
            var info = new FileInfo(p);
            if (!info.Exists) return "";

            uint h = 2166136261;
            foreach (char c in Path.GetFullPath(p).ToLowerInvariant()) h = (h ^ c) * 16777619;
            return string.Create(CultureInfo.InvariantCulture, $"{h:x8}-{info.Length:x}-{info.LastWriteTimeUtc.Ticks:x}");
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            return "";
        }
    }) is { Length: > 0 } identity ? identity : null;

    /// <summary>
    /// A variant's file name (3.9): the sheet's base name and identity, the stages, the number of the grown eye, the identity of
    /// Kenshi's sheet or the word <c>none</c> when that file is missing (V115), and the algorithm's version. The words in it make it
    /// unlike any file of the game or a mod, which the engine would find first by the bare name.
    /// </summary>
    internal static string VariantName(string sheet, string? eye, int brow, int beard, int grownEye) => string.Create(CultureInfo.InvariantCulture,
        $"{Path.GetFileNameWithoutExtension(sheet)}.{Identity(sheet)}{VariantWord}s{brow}g{beard}.e{grownEye}.{(eye is null ? null : Identity(eye)) ?? "none"}.a{AlgorithmVersion}.dds");

    /// <summary>A mask's file name: the source's base name and identity, the pattern, the layout (f or m) and the half.</summary>
    internal static string MaskName(string source, int pattern, bool female, int half) => string.Create(CultureInfo.InvariantCulture,
        $"{Path.GetFileNameWithoutExtension(source)}.{Identity(source)}{MaskWord}p{pattern}{(female ? 'f' : 'm')}{half}.a{AlgorithmVersion}.dds");

    /// <summary>
    /// The files a head with this skin names, or null when the head names none of the 22 sheets or the sheet is not on disk. A
    /// number of the grown eye that does not fit the sheet's sex and colour counts as 0 (3.1), and so does any number at stage 0
    /// (V115: "A stage-0 variant of one of the page's own lines names the usual line's source file and the number 0").
    /// </summary>
    internal static SkinPlan? PlanFor(string installRoot, GameRecord? head, SkinSide skin)
    {
        if (head?.GetPath(TextureMap) is not { Length: > 0 } map) return null;

        // A copy made here names its variant; the sheet it was made from is the head's own.
        if (Origins.TryGetValue(map, out string? origin)) map = origin;
        if (FaceCurves.LineOf(map, skin.Brow == 0 ? (byte)0 : skin.GrownEye) is not { } line) return null;
        if (SkinMaps.Source(installRoot, map, quiet: true) is not { } sheet || Identity(sheet) is null) return null;

        string? eye = SkinMaps.Source(installRoot, line.Eye.Sheet, quiet: true);
        return Plans.GetOrAdd((sheet, eye, skin, line.GrownEye), static (key, state) =>
        {
            (string root, EyeLine line, string map) = state;
            string variant = Path.Combine(_cache, VariantName(key.Sheet, key.Eye, key.Skin.Brow, key.Skin.Beard, key.Number));
            Origins.TryAdd(variant, map);

            string? mask = null;
            int half = 0, channel = 0;
            if (key.Skin.Step > 0 && SkinMaps.Source(root, MaskSource, quiet: true) is { } source && Identity(source) is not null)
            {
                // For step s the file is half (s - 1) / 4 and the channel (s - 1) % 4 (3.4).
                half = (key.Skin.Step - 1) / 4;
                channel = (key.Skin.Step - 1) % 4;
                mask = Path.Combine(_cache, MaskName(source, key.Skin.Pattern, line.Female, half));
            }

            return new SkinPlan(line, key.Sheet, key.Eye, variant, mask, half, channel);
        }, (installRoot, line, map));
    }

    /// <summary>Whether a look built with this head and skin would name a file of the face skin: the load path asks it, because a
    /// look built before its side entry was there has to be built again then (design/look.md 4). Never with the hook out.</summary>
    internal static bool NamesFile(string installRoot, GameRecord? head, SkinSide? skin) =>
        (_available || _overlay) && skin is { } side && PlanFor(installRoot, head, side) is not null;

    #endregion

    #region The postfix's second part

    /// <summary>Points 1 to 5 of design/faceskin.md 3.6 for one look. Every name is worked out before anything is set.</summary>
    internal static void Face(string installRoot, CharacterAppearance c)
    {
        // 1. An animal, a headless look, no side entry or no Skin in it.
        if (c.Animal is not null || c.Headless || c.Head is not { } head || c.Body?.Record is not { } record || LookSides.Of(record)?.Skin is not { } skin) return;
        if (!_available && !_overlay) return;
        if (PlanFor(installRoot, head, skin) is not { } plan) return;

        MadeFiles files = SkinMaps.Files;
        Func<SkinFile, bool>? maker = Maker;
        List<SkinFile>? lacking = null;

        // Under the test lock a file that is lacking is made here, on this thread, so that no second look follows (SkinMaps.InPlace).
        void InPlace(SkinFile file)
        {
            if (SkinMaps.InPlace && maker is not null) files.MakeNow(file.Target, () => Make(maker, file));
        }

        // 2. The sheet. Finished: the copy of the head record. Failed: the head stays. Neither: the record waits.
        bool headSet = false, headWaits = false;
        if (_available)
        {
            var file = new SkinFile(plan.Variant, plan.Sheet, plan.Eye, plan.Line, skin, Mask: false, 0);
            InPlace(file);
            if (files.IsMade(plan.Variant))
            {
                _setHead!.Invoke(c, [HeadCopy(head, plan.Variant)]);
                headSet = true;
            }
            else if (maker is not null && !files.IsFailed(plan.Variant))
            {
                (lacking ??= []).Add(file);
                headWaits = true;
            }
        }

        // 3. The overlay, when the character wears no beard (a beard stays: stage 2 puts a merged mask there, 3.8). For a girl
        // only if point 2 set the head in this same call: her authored sheet still has every freckle, and the overlay on top
        // would double them. A boy's overlay does not wait for his sheet.
        bool maskSet = false;
        if (_overlay && plan.Mask is { } mask && NoBeard(c.Beard))
        {
            bool allowed = !plan.Line.Female || headSet;
            var file = new SkinFile(mask, SkinMaps.Source(installRoot, MaskSource, quiet: true)!, null, plan.Line, skin, Mask: true, plan.Half);
            if (allowed) InPlace(file);
            if (files.IsMade(mask))
            {
                if (allowed)
                {
                    _setBeard!.Invoke(c, [Overlay(mask, plan.Channel)]);
                    maskSet = true;
                }
            }
            // A girl whose sheet is being made asks for her mask in the same breath, so that one rebuild brings both.
            else if (maker is not null && !files.IsFailed(mask) && (allowed || headWaits))
            {
                (lacking ??= []).Add(file);
            }
        }

        if (headSet || maskSet)
        {
            if (headSet) SkinCache.Used(plan.Variant);
            if (maskSet) SkinCache.Used(plan.Mask!);
            Interlocked.Increment(ref _set);

            // Choice: the line names no character. design/faceskin.md 6 has "first face skin: <who>, variant <key>, mask <key>";
            // the look builder is not told whose look it builds, and the keys are the file names.
            if (Interlocked.Exchange(ref _firstLogged, 1) == 0)
                Say($"[cok] first face skin: variant {(headSet ? Path.GetFileName(plan.Variant) : "-")}, mask {(maskSet ? Path.GetFileName(plan.Mask) : "-")}");
        }

        // 5. No lost wake-up: the record goes on the list first and the files are asked for second.
        if (lacking is null) return;

        files.Wait(record, lacking.Select(static f => f.Target));
        foreach (SkinFile file in lacking) files.Ask(file.Target, () => Make(maker!, file));
    }

    /// <summary>The mod's own <see cref="Maker"/>: a mask by its pattern, everything else a variant by its stages.</summary>
    internal static bool MakeFile(SkinFile file) => file.Mask ? FrecklePatterns.Make(file) : SheetVariants.Make(file);

    /// <summary>On a worker. 4: a file is finished only when it is in place, whole, with its length and header checked.</summary>
    private static bool Make(Func<SkinFile, bool> maker, SkinFile file)
    {
        if (File.Exists(file.Target) && Dxt5.IsWholeFile(file.Target)) return true;
        if (Interlocked.Exchange(ref file.Mask ? ref _failMask : ref _failVariant, 0) != 0)
        {
            Say($"[cok] skin: {Path.GetFileName(file.Target)} not made (cok-throw)");
            return false;
        }

        return maker(file) && Dxt5.IsWholeFile(file.Target);
    }

    /// <summary>The copy of a head record whose <c>texture map</c> is the variant's full path; the id and the other maps stay.</summary>
    private static GameRecord HeadCopy(GameRecord head, string variant) => Heads.GetOrAdd((head.StringId, variant), static (key, head) =>
    {
        FcsRecord fields = head.ToFcsRecord();
        fields.Filenames[TextureMap] = key.File;
        return GameRecord.Local(fields, ModId);
    }, head);

    /// <summary>The overlay record of 3.4: an attachment whose head texture, for both sexes, is the mask and whose alpha channel
    /// is the step's.</summary>
    /// <summary>
    /// Nothing is worn that the overlay would take away. The engine gives every male it rolls a beard record, and the child races list
    /// only the base game's "No beard" (2722-gamedata.base), which draws nothing: with a test for null no rolled boy had freckles.
    /// </summary>
    private static bool NoBeard(GameRecord? beard) =>
        beard is null || beard.GetPath("mesh").Length == 0 && beard.GetPath("head texture").Length == 0;

    private static GameRecord Overlay(string mask, int channel) => Overlays.GetOrAdd((mask, channel), static key =>
    {
        string name = Path.GetFileNameWithoutExtension(key.File) + "." + key.Channel.ToString(CultureInfo.InvariantCulture);
        var fields = new FcsRecord { RecordType = FcsRecordType.Attachment, Name = name, StringId = name + "-" + ModId };
        fields.Filenames["head texture"] = key.File;
        fields.Filenames["head texture female"] = key.File;
        fields.Ints["head alpha channel"] = key.Channel;
        fields.Ints["head alpha channel female"] = key.Channel;
        return GameRecord.Local(fields, ModId);
    });

    #endregion
}
