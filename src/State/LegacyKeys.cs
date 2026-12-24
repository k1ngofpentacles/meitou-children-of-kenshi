using System.Collections.Immutable;
using System.Numerics;
using Meitou.Data.Fcs;
using Meitou.Data.Characters;

namespace MeitouChildrenOfKenshi;

/// <summary>
/// The keys the originals' scripts wrote into a character's look record (design/state.md 5.4 and 5.6). They stay in the record, as
/// decided: this class names them, reads them with the checks of 5.4, and keeps the engine from drawing them. It knows no world and
/// holds nothing, so the same question always has the same answer.
/// </summary>
public static class LegacyKeys
{
    /// <summary>What every name of the originals begins with, and those of the earlier patch and of Happy Families' gate (5.6).</summary>
    public static ImmutableArray<string> FloatPrefixes { get; } = ["Growth", "CKBloodlines", "CKStartFamily", "MeitouBL_", "NextAllowedChildCheck"];

    /// <summary>True for a name the originals wrote. Every routine that copies all numbers of a look record leaves such names out,
    /// or the old keys would be saved again as slider values (_consistency.md A10).</summary>
    public static bool IsLegacy(string name) => name.StartsWith(StrangerMarks.Prefix, StringComparison.Ordinal) || IsOriginal(name);

    /// <summary>The originals' names alone, without the marks of <see cref="StrangerMarks"/>.</summary>
    private static bool IsOriginal(string name)
    {
        foreach (string prefix in FloatPrefixes)
        {
            if (name.StartsWith(prefix, StringComparison.Ordinal)) return true;
        }

        return false;
    }

    /// <summary>
    /// The source for <c>ModContext.AddLookExtras</c>: the engine turns every non-zero number of a look record into a pose weight, and
    /// a weight of 0 takes the pose off, so each number of the originals is answered with 0. Null when the record has none. The engine
    /// may ask on any thread and builds every look of a load before <c>Ready</c>, so this never rests and reads nothing but the record.
    /// </summary>
    public static LookExtras? Extras(LookExtrasContext context) => Extras(context.Look);

    public static LookExtras? Extras(FcsRecord look)
    {
        Dictionary<string, float>? off = null;
        foreach (string name in look.Floats.Keys)
        {
            if (IsLegacy(name)) (off ??= new Dictionary<string, float>(StringComparer.Ordinal))[name] = 0;
        }

        return off is null ? null : new LookExtras { PoseWeights = off };
    }

    // ---- typed reading (5.4: "A value of the wrong type, NaN or infinite counts as absent") ------------------------------------
    // The record has one table for each type, as the scripts' fdata, sdata, bdata and vecdata were: a key that stands in another
    // table than the one its row of 5.4 names is of the wrong type, and so absent here.

    /// <summary>A number of <c>fdata</c>; null when absent or not finite.</summary>
    public static double? Number(FcsRecord look, string key) =>
        look.Floats.TryGetValue(key, out float value) && float.IsFinite(value) ? value : null;

    /// <summary>A text of <c>sdata</c>; null when absent. An empty text is returned as it stands: its row of 5.4 says what it means.</summary>
    public static string? Text(FcsRecord look, string key) => look.Strings.TryGetValue(key, out string? value) ? value : null;

    /// <summary>A mark of <c>bdata</c>: only the value true counts.</summary>
    public static bool Flag(FcsRecord look, string key) => look.Bools.TryGetValue(key, out bool value) && value;

    /// <summary>Three numbers of <c>vecdata</c>; null when absent or when one of them is not finite.</summary>
    public static Vector3? Vector(FcsRecord look, string key) =>
        look.Vector3S.TryGetValue(key, out Vector3 value) && float.IsFinite(value.X) && float.IsFinite(value.Y) && float.IsFinite(value.Z)
            ? value
            : null;

    /// <summary>
    /// Every finite number of <c>fdata</c> whose name begins with the prefix, under the rest of its name, in the order of the record:
    /// <c>GrowthStart_&lt;slider&gt;</c>, <c>CKBloodlinesFatherStat_&lt;stat&gt;</c> and the like. A name that is the prefix alone is
    /// left out.
    /// </summary>
    public static IEnumerable<KeyValuePair<string, double>> Numbers(FcsRecord look, string prefix)
    {
        foreach ((string name, float value) in look.Floats)
        {
            if (name.Length > prefix.Length && name.StartsWith(prefix, StringComparison.Ordinal) && float.IsFinite(value))
                yield return new KeyValuePair<string, double>(name[prefix.Length..], value);
        }
    }

    /// <summary>Whether the record holds any key of the originals, in any of its four tables (npc.md 4.3 step 3; the line
    /// <c>import:</c> is written "once per batch that held at least one key").</summary>
    public static bool Any(FcsRecord look) =>
        look.Floats.Keys.Any(IsOriginal) || look.Strings.Keys.Any(IsOriginal) || look.Bools.Keys.Any(IsOriginal) || look.Vector3S.Keys.Any(IsOriginal);
}
