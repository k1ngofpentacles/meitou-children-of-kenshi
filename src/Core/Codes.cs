namespace MeitouChildrenOfKenshi;

/// <summary>
/// The mod's own numbers that both its data file and its code name (design/data.md 4.2b). A number that changes here changes in
/// <c>data/recipe.json</c> too; <c>cok-data</c> then says <c>fixes=ok</c> again only once the data file is built again.
/// </summary>
internal static class Codes
{
    /// <summary>The task types of the three goals of the mod's own: the flight of whoever carries a baby or is late in a pregnancy, the father's
    /// guard, and a child's way back to safety. The code that acts on them claims them with <c>AddGoalType</c>; unclaimed, the game never chooses them.</summary>
    internal const int FlightGoal = 733101, GuardGoal = 733102, ReturnGoal = 733103;
}
