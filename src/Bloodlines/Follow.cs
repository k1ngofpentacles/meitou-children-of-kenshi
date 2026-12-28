using System.Globalization;
using Meitou.Simulation;

namespace MeitouChildrenOfKenshi;

/// <summary>
/// The follow of the static sliders (design/childhood.md 4.7): while a child grows, the sliders that growth does not manage, such as
/// its posture, move from the value they had at the release to the value it inherited. They arrive at 0.95 of growth, as in the
/// original. A child without goals is not followed: those sliders stay as they are.
/// </summary>
public sealed class Follow(CokWorld world)
{
    /// <summary>The share of growth at which the goals are reached (the original's <c>followFinishAt</c>).</summary>
    private const double FinishAt = 0.95;

    private bool _firstTold;

    /// <summary>
    /// The followed sliders of a child: the names with a goal that are not in the race's growth list for the child's sex. For the
    /// built-in races these are the static sliders; for a plugin they include one with an end value that growth does not manage.
    /// </summary>
    internal IEnumerable<string> Followed(Child child)
    {
        RaceEntry? entry = world.Races.ByChildRace(child.RaceKey);
        return child.Goal.Keys.Where(name => entry?.Grows(name, child.Female) != true);
    }

    /// <summary>
    /// Begins the follow from where the child stands now, at its release or at a family link. Nothing happens for a child without
    /// goals, one that is followed already or whose follow is done, and one that growth cannot place now.
    /// </summary>
    public void Arm(Child child)
    {
        if (child.Goal.Count == 0 || child.FollowStartProgress is not null || child.Has(ChildFlags.FollowFinal)
            || world.Growth.Progress(child) is not double t)
            return;

        (child.FollowStartProgress, child.LastFollowDay) = ((float)t, null);
        child.FollowFrom.Clear();
        foreach (string name in Followed(child))
        {
            // One without a rule value has nothing to start from: it is left out here and in Step, and Finish writes it.
            if (child.Rule.TryGetValue(name, out float value)) child.FollowFrom[name] = value;
        }

        world.Touch();

        // Choice: the number is written with three decimals at most, as in the release line; design 6.2 gives the words only.
        string f0 = t.ToString("0.###", CultureInfo.InvariantCulture);
        world.Log($"follow start: {Label(child)} f0={f0} {child.FollowFrom.Count} sliders");
        if (!_firstTold)
        {
            _firstTold = true;
            world.Log($"first follow: {world.NameOf(child.Lasting)}");
        }
    }

    /// <summary>
    /// The follow's part of the serial step, after growth's: when the game hour is another than in the step before, in either
    /// direction, every followed child of the player that is loaded and alive is stepped, in ascending order of lasting id.
    /// </summary>
    public void Step()
    {
        if (world.Clock.LastHour is double last && Math.Floor(last) == Math.Floor(world.Clock.Hour)) return;
        if (world.Growth.Engine is not { } engine) return;

        // Stage 3: a child with Npc set is left out here; design/npc.md 4.4 steps it at its own turn.
        List<long>? followed = null;
        foreach (Child child in world.Children.Values)
        {
            if (child is { Phase: Phase.Growing, FollowStartProgress: not null }) (followed ??= []).Add(child.Lasting);
        }

        if (followed is null) return;

        // A dictionary has no fixed order.
        followed.Sort();
        foreach (long lasting in followed)
        {
            if (!world.Children.TryGetValue(lasting, out Child? child) || world.People.Find(lasting) is { Dead: true }) continue;

            try
            {
                CharacterId id = engine.Find(lasting);
                if (!id.IsNone && engine.Body(id) is { Dead: false, Player: true }) Step(child, world.Clock.Day);
            }
            catch (Exception e)
            {
                // One child's error skips that child for this hour and nobody else.
                world.Failed("the follow of a child", e);
            }
        }
    }

    /// <summary>
    /// One child: its followed sliders stand where growth's progress puts them between their start and their goal. Written once a
    /// day, and at once when the goals are reached. The value depends on the progress alone, so a clock set back takes it back.
    /// </summary>
    public void Step(Child child, double now)
    {
        // Without a progress (the race file is missing, or a test stopped growth) everything is kept and waits.
        if (child.Has(ChildFlags.FollowFinal) || child.FollowStartProgress is not float f0 || world.Growth.Progress(child) is not double t) return;

        double g = f0 >= FinishAt ? 1 : GrowthMath.Clamp01((t - f0) / (FinishAt - f0));
        double interval = child.GrowthDaysOverride is > 0 ? 0.1 : 1.0;
        if (g < 1 && child.LastFollowDay is double last && now - last >= 0 && now - last < interval - 0.000001) return;

        foreach (string name in Followed(child))
        {
            // Choice: a slider that got its goal after the follow had begun has no start value and is left to Finish, like one
            // without a rule value; 4.7 names only the second.
            if (child.Rule.ContainsKey(name) && child.FollowFrom.TryGetValue(name, out float from))
                child.Rule[name] = (float)(from + ((double)child.Goal[name] - from) * g);
        }

        child.LastFollowDay = now;
        if (g >= 1) Done(child);
        world.Touch();

        // A changed rule value alone is no reason for a new look; the age test decides (design/look.md 3.1 point 3).
        world.Looks.ProgressChanged(child.Lasting);
    }

    /// <summary>
    /// Every followed slider takes its goal, and the follow is done. The handler of <c>Maturing</c>, which growth raises before the
    /// genes are written and before the adult look, so every way to adulthood passes through these lines: without them a child bred
    /// in Kenshi would keep for life a posture part-way between the newborn's and the one it inherited.
    /// </summary>
    public void Finish(Child child)
    {
        foreach (string name in Followed(child)) child.Rule[name] = child.Goal[name];

        Done(child);
        world.Touch();
    }

    /// <summary>The mark, and the line once for a follow that had begun. Choice: a child that comes of age without ever having been
    /// followed gets no line; design 6.2 does not say.</summary>
    private void Done(Child child)
    {
        bool open = child.FollowStartProgress is not null && !child.Has(ChildFlags.FollowFinal);
        child.Set(ChildFlags.FollowFinal, true);
        if (open) world.Log($"follow done: {Label(child)}");
    }

    private string Label(Child child) => $"{world.NameOf(child.Lasting)} #{unchecked((ulong)child.Lasting)}";
}
