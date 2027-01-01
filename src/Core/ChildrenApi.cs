using Meitou.Simulation;

namespace MeitouChildrenOfKenshi;

/// <summary>
/// What another mod may ask of Children of Kenshi (docs: <c>mods/MeitouChildrenOfKenshi/API.md</c>): whether a character is a child, how
/// old, and whether a woman carries a child of this mod's. It is meant to be reached by reflection (<c>MeitouChildrenOfKenshi.ChildrenApi</c>), so that the asking mod needs no reference to this
/// one and works without it. The members only read: nothing here changes a child, a save or the state hash.
/// <para>No static holds anything of a world (design/00-core.md, "Statics"): each call finds this mod's system in the world it is handed.
/// Call on the simulation's thread from a serial step, as the mod's own tables are read without a lock.</para>
/// </summary>
public static class ChildrenApi
{
    /// <summary>2 (2 added <see cref="IsPregnant"/>). Raised when a member is added; no member is removed or changed.</summary>
    public static int Version => 2;

    /// <summary>
    /// Whether the character is a child now: carried, in Early Childhood, or growing, in the player's squads or of the world. False for a grown
    /// person, one who is grown and still has a child race included, for a character this world does not have, and in a world this mod does
    /// not run in.
    /// </summary>
    public static bool IsChild(World world, CharacterId who) => Answer(world, who).Child;

    /// <summary>
    /// The age in years the child is shown at: 0 to 3 while it is carried, 3 to 18 afterwards. Null when <see cref="IsChild"/> is false, and for
    /// a child of the world this mod keeps no age for (one the player has not met).
    /// </summary>
    public static double? ChildAgeYears(World world, CharacterId who) => Answer(world, who).AgeYears;

    /// <summary>
    /// Whether this mod has the woman pregnant now, from the conception to the end of the pregnancy, in the player's squads or after she left
    /// them. False for everybody else, for a character this world does not have, and in a world this mod does not run in. Another mod that
    /// makes pregnancies of its own (Repopulate The Wasteland) asks this so that no woman carries a child of both.
    /// </summary>
    public static bool IsPregnant(World world, CharacterId who) => world?.SystemOf<CokSystem>() is { } system && system.PregnantAnswer(who);

    private static (bool Child, double? AgeYears) Answer(World? world, CharacterId who) =>
        world?.SystemOf<CokSystem>() is { } system ? system.ChildAnswer(who) : default;
}
