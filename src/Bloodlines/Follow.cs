namespace MeitouChildrenOfKenshi;

/// <summary>
/// The follow of the static sliders (design/childhood.md 4.7). This is its stage-1 part (unit 7b): the final write, which is the
/// handler of growth's event <c>Maturing</c>. Arming the follow and its daily step are stage 2.
/// </summary>
public sealed class Follow(CokWorld world)
{
    /// <summary>
    /// Every followed slider takes its goal, and the follow is done. Followed are the names with a goal that are not in the race's
    /// growth list for the child's sex; for the built-in races these are the static sliders. Growth raises <c>Maturing</c> before
    /// the genes are written and before the adult look, so every way to adulthood passes through these lines: without them a child
    /// bred in Kenshi would keep for life a posture part-way between the newborn's and the one it inherited.
    /// </summary>
    public void Finish(Child child)
    {
        RaceEntry? entry = world.Races.ByChildRace(child.RaceKey);
        foreach ((string name, float goal) in child.Goal)
        {
            if (entry?.Grows(name, child.Female) != true) child.Rule[name] = goal;
        }

        child.Set(ChildFlags.FollowFinal, true);
        world.Touch();
    }
}
