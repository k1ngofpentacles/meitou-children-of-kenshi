using Meitou.Data.Gameplay.Bodies;

namespace MeitouChildrenOfKenshi;

/// <summary>
/// The 33 stats of the originals, in their order (design/childhood.md 4.6; <c>CKBloodlines.lua</c> 207-223), the seven that the hold
/// reduces (H14), and the map to the engine's stats, which is the patch's (<c>MeitouBloodlinesPatch/src/HostWorld.cs:24-59</c>).
/// <see cref="ParentValues.Stats"/> keeps 33 numbers by this position, and the save writes them so: the order may never change.
/// </summary>
public static class StatNames
{
    public const int Count = 33;

    /// <summary>Note the two underscores of <c>__meleeAttack</c>.</summary>
    public static readonly IReadOnlyList<string> All =
    [
        "_strength", "_dexterity", "_toughness", "_athletics", "perception", "__meleeAttack", "_meleeDefence", "dodging",
        "unarmed", "katanas", "sabres", "hackers", "heavyWeapons", "blunt", "polearms", "bows", "turrets", "friendlyFire", "stealth",
        "thieving", "lockpicking", "assassin", "swimming", "labouring", "farming", "cooking", "medic", "engineer", "weaponSmith",
        "armourSmith", "bowSmith", "robotics", "science",
    ];

    /// <summary>The engine's stat for each name, in the same order.</summary>
    public static readonly IReadOnlyList<StatsEnumerated> Engine =
    [
        StatsEnumerated.Strength, StatsEnumerated.Dexterity, StatsEnumerated.Toughness, StatsEnumerated.Athletics,
        StatsEnumerated.Perception, StatsEnumerated.MeleeAttack, StatsEnumerated.MeleeDefence, StatsEnumerated.Dodge,
        StatsEnumerated.MartialArts, StatsEnumerated.Katanas, StatsEnumerated.Sabres, StatsEnumerated.Hackers,
        StatsEnumerated.HeavyWeapons, StatsEnumerated.Blunt, StatsEnumerated.Polearms, StatsEnumerated.Crossbows,
        StatsEnumerated.Turrets, StatsEnumerated.FriendlyFire, StatsEnumerated.Stealth, StatsEnumerated.Thieving,
        StatsEnumerated.Lockpicking, StatsEnumerated.Assassination, StatsEnumerated.Swimming, StatsEnumerated.Labouring,
        StatsEnumerated.Farming, StatsEnumerated.Cooking, StatsEnumerated.Medic, StatsEnumerated.Engineering,
        StatsEnumerated.SmithingWeapon, StatsEnumerated.SmithingArmour, StatsEnumerated.SmithingBow, StatsEnumerated.Robotics,
        StatsEnumerated.Science,
    ];

    /// <summary>The seven stats lowered in Early Childhood.</summary>
    public static readonly IReadOnlyList<string> Reduced =
        ["_strength", "_toughness", "_athletics", "__meleeAttack", "_meleeDefence", "unarmed", "dodging"];

    /// <summary>The keys of <see cref="Child.Stats"/> (design/state.md 2.1). Which stats a group holds is growth's table
    /// (design/growth.md 3.8) and comes with its unit; <c>limbs</c> holds body parts and no stat.</summary>
    public static readonly IReadOnlyList<string> Groups =
        ["strength", "athletics", "swimming", "dexterity", "perception", "toughness", "combat", "limbs"];

    private static readonly Dictionary<string, int> Positions =
        All.Select((name, index) => (name, index)).ToDictionary(p => p.name, p => p.index, StringComparer.Ordinal);

    /// <summary>The position of a name in the list, or -1.</summary>
    public static int IndexOf(string name) => Positions.GetValueOrDefault(name, -1);

    public static bool IsReduced(string name) => Reduced.Contains(name);

    /// <summary>The list is what the save's meaning rests on. Empty: correct.</summary>
    public static IReadOnlyList<string> Check()
    {
        var bad = new List<string>();
        if (All.Count != Count) bad.Add($"{All.Count} names, expected {Count}");
        if (Engine.Count != Count) bad.Add($"{Engine.Count} engine stats, expected {Count}");
        if (All.Distinct(StringComparer.Ordinal).Count() != All.Count) bad.Add("a name stands twice");
        if (Engine.Distinct().Count() != Engine.Count) bad.Add("an engine stat stands twice");
        if (Engine.Contains(StatsEnumerated.None)) bad.Add("an engine stat is None");
        foreach (string name in Reduced)
        {
            if (IndexOf(name) < 0) bad.Add($"reduced stat {name} is not in the list");
        }

        return bad;
    }
}
