using System.Collections.Immutable;
using HarmonyLib;
using Meitou.Data;
using Meitou.Data.Characters;
using Meitou.Data.Fcs;

namespace MeitouChildrenOfKenshi;

/// <summary>
/// Boys' and girls' hair (answer 218). The originals' Greenlander and Scorchlander child
/// races list 40 styles in one list for both, and the engine rolls from it. After that roll a style of the other sex is replaced by one of the
/// race's own list that fits. The engine's random numbers are not touched, so nothing else about a rolled child changes; a style that is
/// chosen by hand, or stands in a save, is left alone.
/// Choice: which style is whose was sorted by the dispatcher from the pictures <c>picture-hair-1</c> and <c>-2</c>. What is in neither list is for both.
/// </summary>
internal static class ChildHair
{
    private static readonly ImmutableHashSet<string> Girls = ImmutableHashSet.Create(StringComparer.Ordinal,
    [
        "2643-clothes_v2.mod", "2644-clothes_v2.mod", "2645-clothes_v2.mod", "2652-clothes_v2.mod", "2653-clothes_v2.mod", "2654-clothes_v2.mod",
        "2648-clothes_v2.mod", "59437-Ark Haircuts.mod", "59439-Ark Haircuts.mod", "59443-Ark Haircuts.mod", "65830-rebirth.mod",
        "65829-rebirth.mod",
    ]);

    private static readonly ImmutableHashSet<string> Boys = ImmutableHashSet.Create(StringComparer.Ordinal,
    [
        "2172-gamedata.base", "2620-clothes_v2.mod", "2621-clothes_v2.mod", "2622-clothes_v2.mod", "2623-clothes_v2.mod", "2624-clothes_v2.mod",
        "2625-clothes_v2.mod", "2626-clothes_v2.mod", "2627-clothes_v2.mod", "2629-clothes_v2.mod", "2646-clothes_v2.mod", "2647-clothes_v2.mod",
        "2650-clothes_v2.mod", "5391-hair_fix_otto.mod", "5394-hair_fix_otto.mod", "5393-hair_fix_otto.mod", "59435-Ark Haircuts.mod",
        "59451-Ark Haircuts.mod", "59436-Ark Haircuts.mod", "59452-Ark Haircuts.mod", "59440-Ark Haircuts.mod", "59453-Ark Haircuts.mod",
        "59442-Ark Haircuts.mod",
    ]);

    private static readonly ImmutableHashSet<string> Races = ImmutableHashSet.Create(StringComparer.Ordinal, "1535099-ChildrenOfKenshi.mod", "1535459-ChildrenOfKenshi.mod");

    internal static bool Fits(string style, bool female) => !(female ? Boys : Girls).Contains(style);

    /// <summary>A member that is not found costs one line, and the children keep the hair the engine rolls.</summary>
    internal static void Install(Harmony harmony, Action<string> log)
    {
        try
        {
            harmony.Patch(AccessTools.Method(typeof(CharacterGenerator), "RollHair") ?? throw new MissingMethodException("CharacterGenerator.RollHair"),
                postfix: new HarmonyMethod(typeof(ChildHair), nameof(After)));
        }
        catch (Exception e)
        {
            log($"[cok] hair: {e.Message.ReplaceLineEndings(" ")}; boys and girls share one list of styles");
        }
    }

    private static void After(GameDatabase db, GameRecord race, FcsRecord look)
    {
        if (!Races.Contains(race.StringId) || !look.Strings.TryGetValue("hair style", out string? style)) return;

        bool female = look.Bools.TryGetValue("sex female", out bool f) && f;
        if (Fits(style, female)) return;

        string[] own = [.. race.GetReferences("hairs").Select(static r => r.TargetStringId).Where(id => Fits(id, female) && IsHair(db, id))];
        if (own.Length > 0) look.Strings["hair style"] = own[Pick(style, look) % (uint)own.Length];
    }

    internal static bool IsHair(GameDatabase db, string id) =>
        db.Find(id) is { Type: FcsRecordType.Attachment } hair && hair.GetInt("attach slot", (int)AttachSlot.Hair) == (int)AttachSlot.Hair;

    /// <summary>The same look gives the same style on every PC: from the style that was rolled and the numbers of the hair colour.</summary>
    private static uint Pick(string style, FcsRecord look)
    {
        uint hash = 2166136261;
        void Add(uint value) => hash = (hash ^ value) * 16777619;
        foreach (char c in style) Add(c);
        foreach (string name in (string[])["Hair Colour", "Hair Saturation", "Hair Brightness"])
            Add(BitConverter.SingleToUInt32Bits(look.Floats.GetValueOrDefault(name)));
        return hash ^ (hash >> 15);
    }
}
