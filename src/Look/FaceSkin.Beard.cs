using System.Collections.Concurrent;
using System.Globalization;
using Meitou.Data;
using Meitou.Data.Fcs;

namespace MeitouChildrenOfKenshi;

/// <summary>
/// The freckles of a man who wears a beard (design/faceskin.md 3.8; stage 2, unit 11b). A beard's record uses the one slot the
/// freckles are drawn through: its sheet darkens the skin under the beard. So for him a file is made that holds both, and the look
/// gets a copy of his beard's record that names this file and the channel of his step. The record keeps its mesh and everything else,
/// and the beard's part of the look is not touched.
/// </summary>
internal static partial class FaceSkin
{
    private const string HeadTexture = "head texture", HeadAlphaChannel = "head alpha channel";

    // One copy per beard, file and channel, made once and shared, as the heads' copies are.
    private static readonly ConcurrentDictionary<(string Beard, string File, int Channel), GameRecord> BeardCopies = new();

    // What a record made here stands for in a look that wears it: the beard it is a copy of, or null for an overlay. cok-skin asks
    // about a finished look, which wears these and not the game's own.
    private static readonly ConcurrentDictionary<GameRecord, GameRecord?> StandsFor = new(ReferenceEqualityComparer.Instance);

    // Beards' sheets that are not on disk: said once a sheet and session.
    private static readonly ConcurrentDictionary<string, bool> Unfound = new(StringComparer.OrdinalIgnoreCase);
    private static int _firstBeardLogged;

    /// <summary>
    /// The beard a look wears, or null when nothing is worn that an overlay would take away. The engine gives every male it rolls a
    /// beard record, and the child races list only the base game's "No beard" (2722-gamedata.base), which draws nothing: with a test for
    /// null no rolled boy had freckles.
    /// </summary>
    private static GameRecord? BeardOf(GameRecord? worn)
    {
        if (worn is not null && StandsFor.TryGetValue(worn, out GameRecord? own)) worn = own;
        return worn is null || (worn.GetPath("mesh").Length == 0 && worn.GetPath(HeadTexture).Length == 0) ? null : worn;
    }

    /// <summary>
    /// The file with the freckles of a look that wears this beard, or null when it gets none: at step 0, without the sheet the spots are
    /// read from, and beside a beard that stays as it is. Without a beard it is the plan's own mask.
    /// Choice: a beard on a girl or a woman stays as it is, without freckles, as in stage 1: 3.8 is about a man, and the game gives women
    /// none. A boy who is given one is treated as a man is.
    /// Choice: a beard that is a mesh alone covers no skin, so his file is the plain mask; every beard of the base game has a sheet.
    /// Choice: a beard whose sheet is not found stays as it is, and one line says so; the design names no such case.
    /// </summary>
    internal static SkinFile? MaskFor(string installRoot, SkinPlan plan, SkinSide skin, GameRecord? worn)
    {
        if (plan.Mask is not { } mask || SkinMaps.Source(installRoot, MaskSource, quiet: true) is not { } source) return null;

        var plain = new SkinFile(mask, source, null, plan.Line, skin, Mask: true, plan.Half);
        if (BeardOf(worn) is not { } beard) return plain;
        if (plan.Line.Female) return null;
        if (beard.GetPath(HeadTexture) is not { Length: > 0 } map) return plain;

        if (SkinMaps.Source(installRoot, map, quiet: true) is not { } sheet || Identity(sheet) is null)
        {
            if (Unfound.TryAdd(map, true)) Say($"[cok] skin: {Path.GetFileName(map.Replace('\\', '/'))} not found, no freckles beside that beard");
            return null;
        }

        // As the engine reads the field (CharacterContent.BodyMaterial, Channel): green when it is missing, red for any other number.
        int channel = beard.GetInt(HeadAlphaChannel, 1) is >= 1 and <= 3 and int named ? named : 0;
        return plain with { Target = Path.Combine(_cache, BeardMaskName(sheet, channel, source, skin.Pattern, plan.Half)), Beard = sheet, BeardChannel = channel };
    }

    /// <summary>
    /// The name of the file with both (3.8, 3.9): the beard sheet's base name, identity and channel, then what a mask's name says of the
    /// spots. Choice: it has the mask's word, so the cache cleans and counts it as a mask, and cok-skin-cache has no kind of its own for it.
    /// </summary>
    internal static string BeardMaskName(string sheet, int channel, string source, int pattern, int half) => string.Create(CultureInfo.InvariantCulture,
        $"{Path.GetFileNameWithoutExtension(sheet)}.{Identity(sheet)}.c{channel}{MaskWord}{Identity(source)}.p{pattern}m{half}.a{AlgorithmVersion}.dds");

    /// <summary>The copy of a beard's record that names the file and the channel of the step. A man's two fields alone: the copy is for
    /// nobody else.</summary>
    private static GameRecord BeardCopy(GameRecord beard, string file, int channel) => BeardCopies.GetOrAdd((beard.StringId, file, channel), static (key, beard) =>
    {
        FcsRecord fields = beard.ToFcsRecord();
        fields.Filenames[HeadTexture] = key.File;
        fields.Ints[HeadAlphaChannel] = key.Channel;
        GameRecord copy = GameRecord.Local(fields, ModId);
        StandsFor[copy] = beard;
        return copy;
    }, beard);

    /// <summary>One line for the first beard of a session. Choice: its text; the design has none for it.</summary>
    private static void SayFirstBeard(string file)
    {
        if (Interlocked.Exchange(ref _firstBeardLogged, 1) == 0) Say($"[cok] first freckles beside a beard: {Path.GetFileName(file)}");
    }
}
