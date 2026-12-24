using Meitou.Simulation;

namespace MeitouChildrenOfKenshi;

/// <summary>What the family tree keeps of a character as it is now: its lasting id, name, sex and the string id of its race record.</summary>
public readonly record struct CharacterFacts(long Lasting, string Name, bool Female, string? RaceKey);

/// <summary>
/// What the people registry asks of the engine's world. <c>CokSystem</c> answers from the world it was handed; the offline program
/// answers from a list. Asked only in the serial phases of the mod's system and in <c>Ready</c>.
/// </summary>
public interface IPeopleWorld
{
    /// <summary>The character as it is now, with its lasting id, which is given here if it has none. Null when the id names nobody.</summary>
    CharacterFacts? Facts(CharacterId id);

    /// <summary>Whether the lasting id resolves to a character of a player's faction now.</summary>
    bool WithPlayer(long lasting);

    /// <summary>The name the character with this lasting id has in the world now; null when none is in the world. It only reads.</summary>
    string? NameNow(long lasting);
}

/// <summary>
/// Every person the mod knows (design/state.md 6; design/00-core.md, "Identity"): lineage, names, sex and race, for the living, the
/// dead and those who left. A person is never removed. This is the stage-1 part without foreign keys: finding, with the aliases a
/// later unit makes, the refreshing of a person from its character, the children of a parent, who is with the player, and death.
/// Linking and relatedness (<c>Link</c>, <c>Born</c>, <c>Ancestors</c>, <c>Related</c>) are stage 2.
/// The tables themselves are the world's saved ones, so a load or a restart that replaces them is seen here without a call.
/// </summary>
public sealed class PeopleRegistry(CokWorld world)
{
    private static readonly IReadOnlyList<Person> Nobody = [];

    // parent -> children, derived from Father and Mother of every person. Rebuilt at Ready, and when the saved tables were replaced.
    private readonly Dictionary<PersonId, List<Person>> _children = [];
    private StateTables? _indexed;

    /// <summary>Set once by the system; null without a game.</summary>
    public IPeopleWorld? Engine { get; set; }

    /// <summary>The saved table, in the ordinal order of the id's text.</summary>
    public SortedDictionary<PersonId, Person> Table => world.Tables.People;

    /// <summary>Foreign keys that turned out to be somebody known: <c>K:text</c> to <c>L:lasting id</c> (6.3). Never removed.</summary>
    public SortedDictionary<string, PersonId> Aliases => world.Tables.Aliases;

    public int Count => Table.Count;

    /// <summary>The id with its alias in its place, if it has one.</summary>
    public PersonId Resolve(PersonId id) => Aliases.TryGetValue(id.Text, out PersonId known) ? known : id;

    /// <summary>The person, after replacing the id by its alias. It changes nothing.</summary>
    public Person? Find(PersonId id) => Table.GetValueOrDefault(Resolve(id));

    public Person? Find(long lasting) => Table.GetValueOrDefault(PersonId.Of(lasting));

    /// <summary>
    /// The person of a character, made if there is none, with name, sex and race as the character has them now. Called for a tracked
    /// character at first sight, on a rename, on a race change and when it becomes a parent. It gives the character its lasting id
    /// if it has none, so it is for the serial step and <c>Ready</c> only.
    /// </summary>
    public Person Touch(CharacterId character)
    {
        CharacterFacts facts = Engine?.Facts(character)
            ?? throw new InvalidOperationException($"no character c:{character.Slot}.{character.Generation} to make a person of");
        PersonId id = PersonId.Of(facts.Lasting);
        bool made = !Table.TryGetValue(id, out Person? person);
        if (person is null)
        {
            person = new Person(id);
            Table.Add(id, person);
        }

        bool renamed = !made && person.Name != facts.Name;
        if (made || renamed || person.Female != facts.Female || person.RaceKey != facts.RaceKey)
        {
            (person.Name, person.Female, person.RaceKey) = (facts.Name, facts.Female, facts.RaceKey);
            world.Touch();
        }

        // 6.5: the engine tells nobody of a rename; whoever notices it calls Touch, and Touch tells the others.
        if (renamed) world.Events.RaiseRenamed(facts.Lasting);
        return person;
    }

    /// <summary>
    /// The children on record of a parent, by day of birth (those without one last), then by the text of the id. A parent recorded
    /// under a foreign key is found under the person the key turned out to be.
    /// </summary>
    public IReadOnlyList<Person> ChildrenOf(PersonId parent)
    {
        if (!ReferenceEquals(_indexed, world.Tables)) Reindex();

        return _children.TryGetValue(Resolve(parent), out List<Person>? children) ? children : Nobody;
    }

    /// <summary>Builds the index of <see cref="ChildrenOf"/> anew: at <c>Ready</c>, and after a change of a parent, a day of birth
    /// or an alias, which the units that make such changes (the link, the import) follow with this call.</summary>
    public void Reindex()
    {
        _children.Clear();
        _indexed = world.Tables;
        foreach (Person child in Table.Values)
        {
            PersonId? father = child.Father is PersonId f ? Resolve(f) : null;
            PersonId? mother = child.Mother is PersonId m ? Resolve(m) : null;
            if (father is PersonId one) Under(one).Add(child);
            if (mother is PersonId two && mother != father) Under(two).Add(child);
        }

        foreach (List<Person> children in _children.Values)
        {
            children.Sort(static (a, b) =>
            {
                int byDay = (a.BornDay ?? double.PositiveInfinity).CompareTo(b.BornDay ?? double.PositiveInfinity);
                return byDay != 0 ? byDay : a.Id.CompareTo(b.Id);
            });
        }

        List<Person> Under(PersonId parent)
        {
            if (!_children.TryGetValue(parent, out List<Person>? list)) _children[parent] = list = [];
            return list;
        }
    }

    /// <summary>Whether the person is with the player now: its lasting id resolves to a character of a player's faction. A person
    /// known only by a key is with nobody.</summary>
    public bool WithPlayer(PersonId id) => Resolve(id).Lasting is long lasting && Engine?.WithPlayer(lasting) == true;

    /// <summary>
    /// The name a text shows (6.5): "Texts that name a loaded person use <c>cold.Name</c> directly, so nobody sees the delay, not even
    /// in a pause; <c>Person.Name</c> is for those who are not loaded or dead." So the name the character has in the world now, and
    /// the stored one for a dead person and for one whose body is not in the world. Empty when there is neither.
    /// Choice: a character in the world that has no person is named by its name there too.
    /// </summary>
    public string NameOf(long lasting)
    {
        Person? person = Find(lasting);
        return person is not { Dead: true } && Engine?.NameNow(lasting) is { } now ? now : person?.Name ?? "";
    }

    /// <summary>As <see cref="NameOf(long)"/>, for a person; one known only by a key has the stored name.</summary>
    public string NameOf(Person person) =>
        !person.Dead && person.Id.Lasting is long lasting && Engine?.NameNow(lasting) is { } now ? now : person.Name;

    /// <summary>Sets <c>Dead</c>; called in the serial step for a death the observer queued (4.5). Nothing for an id without a person.</summary>
    public void MarkDead(PersonId id)
    {
        if (Find(id) is not { Dead: false } person) return;

        person.Dead = true;
        world.Touch();
    }

    /// <summary>The foreign keys that point at this person, in ordinal order.</summary>
    public IEnumerable<string> AliasesOf(PersonId id) => Aliases.Where(alias => alias.Value == id).Select(alias => alias.Key);
}
