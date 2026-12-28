using System.Globalization;
using Meitou.Simulation;

namespace MeitouChildrenOfKenshi;

/// <summary>
/// Unit 5 of design/npc.md (4.7): a met child that joins the player is one of the player's children from then on, and a child that leaves is a former child, which goes on ageing
/// as one of the world. What is kept of a stranger goes when its dead body leaves the world, and once a day of everybody the game keeps no more.
/// </summary>
public sealed partial class NpcChildren
{
    /// <summary>The joins and departures the engine told of, for step 3; <c>Lasting</c> is 0 for one that had no lasting id then (2.1).</summary>
    private readonly Queue<(CharacterId Id, long Lasting, bool Joined)> _moved = [];

    /// <summary>From the recruit observer, which may not change the world: only noted. The lasting id is read at once, because the notice can come
    /// while the character is leaving the world.</summary>
    internal void QueueMoved(CharacterId id, long? lasting, bool joined)
    {
        if (world.ReadyTold && world.Suspended is null && !id.IsNone) _moved.Enqueue((id, lasting ?? 0, joined));
    }

    /// <summary>The world begins anew.</summary>
    private void ForgetMoved() => _moved.Clear();

    // ---- joining and leaving -------------------------------------------------------------------------------------------------------------

    private void TakeMoved()
    {
        while (_moved.TryDequeue(out (CharacterId Id, long Lasting, bool Joined) moved))
        {
            // One that throws does not cost the others theirs.
            world.Guard(moved.Joined ? "the joining of a child of the world" : "the leaving of a child", () =>
            {
                if (moved.Joined) Join(moved.Id, moved.Lasting);
                else Leave(moved.Id, moved.Lasting);
            });
        }
    }

    /// <summary>
    /// Somebody is the player's now. A met child is an ordinary child of the player's from here on: birth day, targets and multipliers stay, a day counts as a day, and growth has
    /// its update when the ten ticks after the join are over. A rebuild or race change that is under way finishes as that of a child of the player's.
    /// </summary>
    private void Join(CharacterId id, long lasting)
    {
        _unmet.Remove(id);

        // One that had no lasting id when it was told of has one by now: the import comes before this.
        if (lasting == 0) lasting = world.Growth.Engine?.Body(id)?.Lasting ?? 0;

        // The genes of a grown one are kept for good from now on: nothing names them as a stranger's any more.
        bool known = world.NpcGrown.Remove(lasting);
        Child? child = world.Children.GetValueOrDefault(lasting);
        if (child?.Npc is { } part)
        {
            known = true;
            Settle(child);
            if (!part.Former && world.PausedDay is double paused && child.GrowthBornDay is double born) child.GrowthBornDay = AfterPause(born, paused, world.Clock.Day);
            Unlist(lasting);
            child.Npc = null;
            if (_busy is { } busy && busy.Lasting == lasting) _busy = busy with { Stranger = false };
            world.Growth.DueNow(child);
        }

        IntoTree(id);
        if (!known) return;

        world.Touch();
        world.Log($"npc joined {Number(lasting)} t={ShareOf(child)}");
    }

    /// <summary>Somebody is the player's no more. Nothing for a grown one, whose genes stay, and nothing for an infant.</summary>
    private void Leave(CharacterId id, long lasting)
    {
        if (world.Children.GetValueOrDefault(lasting) is not { } child) return;

        // One born outside is loaded and leaves within a tick, and the notice of the loading, which comes first, has made it one already (design/conception.md 3.13).
        if (child.Npc is { Former: true }) return;

        // A grown or a dead one goes from the list at the next look at it (4.4).
        TurnFormer(id, child);
        if (child.Npc is not null && world.Growth.Engine?.Body(id) is not null) _here.Add((id, lasting));
    }

    /// <summary>A child that left the player is a former child from here on.</summary>
    private void TurnFormer(CharacterId id, Child child)
    {
        BecomeFormer(child);
        if (child.Npc is null) return;

        IntoTree(id);
        world.Log($"npc left {Number(child)} t={ShareOf(child)}");
    }

    /// <summary>
    /// The handler of <c>Joined</c>, the last step of a joining: an infant that something had moved out of the player's faction has turned three where it is, in no squad of the
    /// player's. It is a former child now, because the notice of its leaving has long passed (V109). Nothing for a child in the squad.
    /// Choice: by that event, so that it holds whichever of the two units is there first; npc.md 4.7 has the call in the joining itself (childhood unit I6).
    /// </summary>
    internal void TurnedThree(Child child)
    {
        if (child.Npc is null && world.Growth.Engine is { } growth && growth.Find(child.Lasting) is { IsNone: false } id && growth.Body(id) is { Player: false }) Leave(id, child.Lasting);
    }

    /// <summary>
    /// The first step after a load or a world import: who joined between the last step and the save, or while the mod was off (V221, point 2).
    /// Choice: the save has neither the notice nor what follows from it, and the engine tells of no join after the load. 4.5 names the like for one that left (line 3) and drops
    /// one that is the player's (line 1): it would be saved as a child of the world and never be updated.
    /// </summary>
    private void TakeUntold(IGrowthWorld growth)
    {
        _scratch.Clear();
        growth.PlayerCharacters(_scratch);
        foreach (CharacterId id in _scratch)
        {
            if (growth.Body(id)?.Lasting is long lasting && (world.NpcGrown.ContainsKey(lasting) || world.Children.GetValueOrDefault(lasting)?.Npc is not null))
                world.Guard("the joining of a child of the world", () => Join(id, lasting));
        }
    }

    /// <summary>
    /// Everybody who is or was the player's is in the family tree (design/state.md 6.1, 6.5), under the name it has now. A child that was met before it joined is not in it: the
    /// import, which enters the others, passes over whoever was seen before. And the sweep that notices a new name goes over the player's characters alone.
    /// </summary>
    private void IntoTree(CharacterId id)
    {
        if (world.Growth.Engine?.Body(id) is not null) world.People.Touch(id);
    }

    // ---- a former child in Early Childhood -------------------------------------------------------------------------------------------------

    /// <summary>The handler of <c>Released</c>: the hold has drawn it until now, and from here on it goes by its steps.</summary>
    internal void Released(Child child)
    {
        if (child.Npc is not { } part) return;

        part.AppliedStep = StepOf(world.Growth.Progress(child) ?? 0);
        world.Touch();
    }

    // ---- death, and whoever is gone for good -----------------------------------------------------------------------------------------------

    /// <summary>The handler of <c>Died</c>: it waits for nothing any more. What is kept of it stays while the body is in the world, because its look needs it after a load.</summary>
    internal void Died(long lasting)
    {
        if (world.Growth.Engine?.Find(lasting) is { IsNone: false } id) _unmet.Remove(id);
        Unlist(lasting);
    }

    /// <summary>A dead body has left the world. The notice's word decides, because a stranger has no person that could be marked as dead; a former child is handled as the player's
    /// own are.</summary>
    private void BodyGone(long lasting)
    {
        if (OfStranger(lasting)) Drop(lasting);
    }

    private bool OfStranger(long lasting) => world.NpcGrown.ContainsKey(lasting) || world.Children.GetValueOrDefault(lasting)?.Npc is { Former: false };

    /// <summary>All that is kept of a stranger. One that was found grown can have a record and genes at the same time. The lists, a turn and a look that wait for it end by
    /// themselves, as for anybody who is not there.</summary>
    private void Drop(long lasting)
    {
        world.Growth.Forget(lasting);
        world.Children.Remove(lasting);
        world.Genes.Remove(lasting);
        world.NpcGrown.Remove(lasting);
        world.Seen.Remove(lasting);
        world.Touch();
    }

    /// <summary>After every load and once a game day, on the daily pass of those who left (<see cref="KeepOutside.OnPass"/>; V210, point 6), which came after npc.md 4.5 had it as the last
    /// part of step 6: <see cref="Prune"/>, also with the setting off.</summary>
    internal void PruneDaily()
    {
        if (Prune() is > 0 and var count) world.Log($"npc pruned {count}");
    }

    /// <summary>
    /// Whoever the game keeps no more is gone for good: fallen where nobody saw it, or its squad was dropped. Of a stranger everything goes. A former child is told to the family tree
    /// as dead, in the next step and by the way of the player's own whose body is gone, so that its clock stops and nobody lists it as away (V200, point 4 f); its genes stay.
    /// In the same way everybody who was born in the player's families, at any age and with or without a <see cref="Child"/> (V221, point 4): the panel lists them at any age, and a world
    /// import drops the records of the former children and keeps the family tree. Anybody else who has grown up is looked for no more: nothing tells them from others who left the player.
    /// </summary>
    /// <returns>How many strangers were taken out.</returns>
    internal int Prune()
    {
        HashSet<long> family = [.. world.People.Table.Values.Where(AwayFromFamily).Select(static person => person.Id.Lasting).OfType<long>()];
        long[] known = [.. world.Children.Values.Where(static child => child.Npc is not null).Select(static child => child.Lasting).Union(world.NpcGrown.Keys).Union(family).Order()];

        // The game's answer is a walk through everything it keeps, so it is asked only when there is somebody to ask for.
        if (known.Length == 0 || world.NpcEngine?.KeptIds() is not { } kept) return 0;

        int count = 0;
        foreach (long lasting in known)
        {
            if (kept.Contains(lasting)) continue;

            if (OfStranger(lasting))
            {
                Drop(lasting);
                count++;
                if (!family.Contains(lasting)) continue;
            }

            // Choice: a line of its own; 6.2 has one for the strangers alone.
            world.Log($"npc gone {Label(lasting)}");
            world.QueueRemoved(lasting, dead: true);
        }

        return count;
    }

    /// <summary>
    /// Whether somebody is one of the families who is neither with the player nor dead, and whom no other look of the same pass asks for: an infant
    /// (<see cref="Infant.LookForGone"/>) and a pregnant woman who left (<see cref="Outside.LookForGone"/>) have their own.
    /// Choice: one known only by a key (<c>K:</c>) is passed over, although the family tree can hold a parent for it: the game has no answer without a lasting id, and a death told to the
    /// family tree cannot be taken back.
    /// </summary>
    private bool AwayFromFamily(Person person) => !person.Dead && KeepOutside.OfFamilies(person) && person.Id.Lasting is long lasting && !world.People.WithPlayer(person.Id)
        && world.Children.GetValueOrDefault(lasting) is not { Phase: Phase.Infant } && world.Women.GetValueOrDefault(lasting) is not { Outside: true, Pregnancy: not null };

    // ---------------------------------------------------------------------------------------------------------------------------------------

    /// <summary>The share of growth for a line; "-" for one that has none: held, grown, or kept a child by a mark.</summary>
    private string ShareOf(Child? child) =>
        child is not null && world.Growth.Progress(child) is double share ? share.ToString("F3", CultureInfo.InvariantCulture) : "-";

    private void AddMovedTo(ref StateHasher hasher)
    {
        hasher.Add(_moved.Count);
        foreach ((CharacterId id, long lasting, bool joined) in _moved)
        {
            Add(ref hasher, id, lasting);
            hasher.Add(joined);
        }
    }
}
