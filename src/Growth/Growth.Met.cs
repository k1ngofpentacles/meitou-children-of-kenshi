using Meitou.Simulation;

namespace MeitouChildrenOfKenshi;

/// <summary>What the first meeting of a child of the world asks of growth (design/npc.md 4.3, steps 5 to 8), and what its turn does (4.5).</summary>
public sealed partial class Growth
{
    /// <summary>Whether a child of this race becomes one of another race at 18; false without an entry.</summary>
    internal static bool ChangesRace(RaceEntry? entry) => entry is { Growth: { SwapOnMaturity: true, AdultRaceName.Length: > 0 } };

    /// <summary>
    /// A child of the world enters growth: rows R7 to R9 of design/growth.md 3.2 for somebody whom row R2 stops everywhere else. Only
    /// <c>NpcChildren</c> calls it, after its own filter, for a character no table holds. The child stands where its look says; what was rolled for
    /// it when it was first drawn is taken over, and nothing of its look is changed. Null: no slider could be read, and nothing is written.
    /// </summary>
    /// <param name="part">Makes the part of a met child for the share of growth it stands at.</param>
    internal (Child Child, double Share)? Meet(CharacterId id, Func<double, NpcPart> part)
    {
        if (Engine is not { } engine || engine.Body(id) is not { } body || world.Races.ByChildRace(body.RaceId) is not { } entry) return null;

        Dictionary<string, float> rule = Merged(null, body);
        if (Estimate(entry.Growth, rule, body.Female) is not double t0)
        {
            Unread(body);
            return null;
        }

        Child child = Make(engine.Lasting(id), body);
        child.Npc = part(t0);
        foreach ((string name, float value) in rule) child.Rule[name] = value;
        if (t0 >= GrownAt)
        {
            GrownAtMeeting(child, body, entry);
            return (child, t0);
        }

        // Choice: Shown is true from the meeting on for a child the mod has drawn as one of the world (answer 217). 4.3 step 6 has false for all, written
        // when nobody was drawn before the meeting; 2.1 has "true once the mod has drawn this child", and line 4 of 4.5 restores only such a one after a load.
        StrangerMarks.Give(body.Look, child);
        child.Npc.Shown = world.Looks.Met(child);
        Tag(engine, child, body, entry, t0);
        return (child, t0);
    }

    /// <summary>R8 without its race change, which waits for the child's turn (npc.md 4.3 step 7, 4.5).
    /// Choice: a race that does not change its race has nothing to wait for, so its child is told of as grown here, as R8 goes on for the
    /// player's own; 4.3 step 7 speaks of the race change alone.</summary>
    private void GrownAtMeeting(Child child, GrowthBody body, RaceEntry entry)
    {
        FoundGrown(child);
        if (!ChangesRace(entry)) TellMatured(child, body.Name);
    }

    // ---- the turn of a met child (design/npc.md 4.5) ------------------------------------------------------------------------------

    /// <summary>One full update of a met child, which no due day brings (3.3). It can end with the child grown and its race change ordered,
    /// tagged anew for another race, or with no <see cref="Child"/> any more.</summary>
    internal void UpdateMet(CharacterId id, Child child)
    {
        if (Engine is { } engine && engine.Body(id) is { } body) Update(engine, child, body);
    }

    /// <summary>A met child has joined the player: it is due at once, and has its update when the ten ticks after the join are over (3.3; npc.md 4.7).</summary>
    internal void DueNow(Child child)
    {
        if (Steps(child)) DueAt(child, double.NegativeInfinity);
    }

    /// <summary>The race change of a met child that has grown up already and is still in its child race.</summary>
    internal void SwapMet(CharacterId id, Child child)
    {
        if (Engine is { } engine && engine.Body(id) is { } body && world.Races.ByChildRace(child.RaceKey) is { } entry) BeginSwap(engine, child, body, entry);
    }

    /// <summary>
    /// A former child whose mark "full" has gone grows on from where its body stands (answer 193): rows R7 to R9 of design/growth.md 3.2 for somebody
    /// whom row R2 stops, as <see cref="Run"/> goes through them for the player's own. The share it stands at; null when no slider could be read,
    /// and nothing is written then.
    /// </summary>
    internal double? GrowOn(CharacterId id, Child child)
    {
        if (Engine is not { } engine || engine.Body(id) is not { } body || world.Races.ByChildRace(body.RaceId) is not { } entry) return null;

        Dictionary<string, float> rule = Merged(child, body);
        if (Estimate(entry.Growth, rule, body.Female) is not double t0)
        {
            Unread(body);
            return null;
        }

        foreach ((string name, float value) in rule) child.Rule.TryAdd(name, value);
        if (t0 >= GrownAt)
        {
            (child.RaceKey, child.Female) = (body.RaceId, body.Female);
            GrownAtFirstSight(engine, child, body, entry);
            return t0;
        }

        // One that was drawn as a child of the world goes on towards the adult it was drawn from; what it has of its own stays (V217). Its freckles are taken by the
        // tagging, with RollSkin.
        StrangerMarks.GiveOpen(body.Look, child);
        Tag(engine, child, body, entry, t0);
        return t0;
    }
}
