namespace MeitouChildrenOfKenshi;

/// <summary>
/// The one question about an infant whose carrier leaves the player, by a dismissal or in the quest's hand-over (design/childhood.md 4.12 e10;
/// V141, V149; answers 239 and 248). What is done by its answer stands in <see cref="InfantCarry.PartFrom"/>.
/// </summary>
public sealed class Leaving(CokWorld world)
{
    /// <summary>
    /// Whether the infant goes along with the one who leaves now; else the caller lets it go first, and it stays with the player: the leaver
    /// carries it at this moment and is its mother, or its father while its mother is dead or not one of the player's. A mother who is a captive
    /// of strangers is still the player's.
    /// Choice: a father whose child has no mother on record is its last parent too; the answers speak of a dead one and of one who is not the player's.
    /// Choice: a mother whose own dismissal stands before his in the same frame has left already; the texts ask at the moment he leaves.
    /// </summary>
    internal bool TakesAlong(Child infant, long leaver)
    {
        PeopleRegistry people = world.People;
        if (world.Carry.CarrierOf(infant) != leaver || people.Find(infant.Lasting) is not { } child) return false;

        PersonId who = PersonId.Of(leaver);
        if (child.Mother is { } mother)
        {
            if (people.Resolve(mother) == who) return true;
            if (people.Find(mother) is not { Dead: true } && people.WithPlayer(mother) && !world.Carry.LeavesNow(people.Resolve(mother))) return false;
        }

        return child.Father is { } father && people.Resolve(father) == who;
    }
}
