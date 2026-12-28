using Meitou.Simulation;

namespace MeitouChildrenOfKenshi;

/// <summary>
/// Unit 4 of design/npc.md: a met child comes of age (4.6). The race change is growth's, ordered at the child's turn; here is what follows from it: the
/// lists let go of the child, a stranger is entered among the grown ones and gets a personal name in place of its template's, and one whose
/// race does not change is drawn once more, at 18. The stranger that dies in the tick of its race change is the turn's (<c>Finished</c>).
/// </summary>
public sealed partial class NpcChildren
{
    private bool _firstGrownTold;

    /// <summary>
    /// Somebody who never was a child of the player's.
    /// Choice: whose it is now is asked of the world, as the look queue does (<c>LookQueue.OfTheWorld</c>): one that has joined the player keeps its part until
    /// the next tick takes it away (4.7), and must not be handled as one of the world in between.
    /// </summary>
    internal bool IsStranger(Child child) => child.Npc is { Former: false } && !IsPlayers(child);

    private bool IsPlayers(Child child) =>
        world.Growth.Engine is { } growth && growth.Find(child.Lasting) is { IsNone: false } id && growth.Body(id) is { Player: true };

    /// <summary>The handler of <c>Matured</c>, in growth's step or in a turn. The <see cref="Child"/> is still there; growth removes it afterwards, unless
    /// its race does not change.</summary>
    internal void CameOfAge(Child child)
    {
        if (child.Npc is null || IsPlayers(child)) return;

        long lasting = child.Lasting;
        bool stranger = IsStranger(child);
        Unlist(lasting);
        if (stranger)
        {
            world.NpcGrown[lasting] = world.Clock.Day;
            world.Touch();
        }

        // Growth tells of a dead one too, when finishing its race change has thrown three times (growth.md 3.7). It gets what 4.6 gives a stranger that
        // dies in the tick of its race change: the entry, and neither a name nor the line.
        if (world.Growth.Engine is not { } growth || growth.Find(lasting) is not { IsNone: false } id || growth.Body(id) is not { Dead: false } body) return;

        // Guarded by itself: a throw would keep the other handlers of the event from running, and growth from removing the child.
        if (stranger) world.Guard("the name of a child of the world that came of age", () => GiveName(id, lasting, body));

        // Choice: the race it has now, so the child race of one that stays in it; 6.2 has "race=<adult id>".
        world.Log($"npc matured {Label(child)} race={body.RaceId}");
        if (_firstGrownTold) return;

        _firstGrownTold = true;
        world.Log("first npc-matured: " + world.NameOf(lasting));
    }

    /// <summary>
    /// A personal name for one that still has its template's, such as "Nomad Child" (answer 124). Only where the template is a child's: not "named", and every race
    /// it lists grows. The game keeps the name in its save.
    /// Choice: a template that lists no race gets none, though "every race" holds of an empty list: its people take a race of their faction's, so nothing says that it is
    /// a child's template.
    /// Choice: the record's name in the language the game runs in, or the one it had before the translation: the save keeps the name a character was made with, also
    /// when the player changes the language afterwards.
    /// </summary>
    private void GiveName(CharacterId id, long lasting, in GrowthBody body)
    {
        if (world.NpcEngine is not { } engine || engine.Template(body.TemplateId) is not { Named: false, Races.Count: > 0 } template) return;

        foreach (string race in template.Races)
        {
            if (world.Races.ByChildRace(race) is null) return;
        }

        if (body.Name != template.Name && body.Name != template.BaseName) return;

        ulong roll = (ulong)(world.Dice.Draw(lasting, DrawKind.NpcName, 0) * (1UL << 53));
        if (engine.RandomName(body.Female, roll) is { Length: > 0 } name) engine.Rename(id, name);
    }

    // ---- a race that does not change its race (growth.md 3.7 step 5) ------------------------------------------------------------------

    /// <summary>
    /// Whether a grown child that stays in its child race still lacks its look at 18 (look.md 3.7, last paragraphs): not one that a mark keeps a child, not one without
    /// targets, which the model does not draw, and not while its race entry is gone. That its race does not change is the caller's to know.
    /// </summary>
    private bool LastLookDue(Child child, in GrowthBody body) =>
        child is { Phase: Phase.Grown, GrownBy: GrownBy.None, Target.Count: > 0 } && child.Model.DrawnAge < ModelAge.Adult
        && !IsFull(child, body) && world.Races.ByChildRace(child.RaceKey) is not null;

    /// <summary>
    /// The one look at 18.
    /// Choice: it is under way as a step's look is, and writes the line of a step (19, t=1.000): so it is applied before the next child has its turn, and one that failed,
    /// or that a save cut off, is asked for again when the child is next loaded. 4.6 says only "Request one last look at age 18".
    /// </summary>
    private void LastLook(Child child, in GrowthBody body, bool stranger)
    {
        if (!LastLookDue(child, body)) return;

        world.Looks.Request(child.Lasting, LookReason.Npc, age: ModelAge.Adult);
        _busy = (child.Lasting, StepsPerGrowth - 1, false, stranger);
    }
}
