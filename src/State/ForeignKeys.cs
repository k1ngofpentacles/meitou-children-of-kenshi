using System.Globalization;
using System.Text.RegularExpressions;
using Meitou.Data.Fcs;
using Meitou.Data.Save;

namespace MeitouChildrenOfKenshi;

/// <summary>One character of an import's batch as the match of foreign keys needs it: its lasting id, its handle in the save it was
/// made from (null when it was made from none), and the foreign keys its look record names (<see cref="ForeignKeys.KeysOf"/>).</summary>
internal readonly record struct ForeignCharacter(long Lasting, Hand? Hand, IReadOnlyCollection<PersonId> Keys);

/// <summary>The three counts of the line <c>import:</c>: parents set by handle and by name, and recorded parents of the batch who are
/// nobody known.</summary>
internal readonly record struct ParentCounts(int ByHandle, int ByName, int Unidentified);

/// <summary>
/// The keys by which the originals named a person in a Kenshi save (design/state.md 6.2 and 6.3): reading them, finding out who is
/// behind them, and setting the parents of imported children. Functions over a batch of characters, for the passes 2 and 4 of the
/// import (5.2); every character of the batch has its <see cref="Person"/> already (pass 1). They draw nothing, and the same tables
/// and batch always give the same result.
/// </summary>
internal static partial class ForeignKeys
{
    /// <summary>The deepest ancestor the originals recorded.</summary>
    private const int MaxDepth = 4;

    [GeneratedRegex(@"([^;|]+)\|([0-9]+)")]
    private static partial Regex Entry();

    // Choice: a minus directly after a digit parts two numbers ("12-34") and is no sign. The design says "with a leading minus sign,
    // if any" and that the comparison does not depend on the format; read as a sign there, no text of the form a-b-c could match.
    [GeneratedRegex(@"(?:(?<![0-9])-)?[0-9]+")]
    private static partial Regex Digits();

    [GeneratedRegex(@"\A[0-9]+:[0-9]+\z")]
    private static partial Regex SlotAndGeneration();

    /// <summary>
    /// The person id of a key as it stands in the text; null for one of blanks only. <paramref name="luaHost"/>: the save was written
    /// while the engine's Lua host ran the originals, so a key of the form <c>slot:generation</c> is new in every world, would make
    /// false relatives, and counts as none (5.5).
    /// </summary>
    internal static PersonId? Key(string? text, bool luaHost) =>
        string.IsNullOrWhiteSpace(text) || (luaHost && SlotAndGeneration().IsMatch(text)) ? null : PersonId.Foreign(text);

    /// <summary>An ancestry string, <c>key|depth;key|depth</c>: the smallest depth of each key, only depths 1 to 4 (6.2). Null when it
    /// names nobody.</summary>
    internal static Dictionary<PersonId, int>? Ancestry(string? text, bool luaHost)
    {
        Dictionary<PersonId, int>? known = null;
        foreach (Match entry in Entry().Matches(text ?? ""))
        {
            if (Key(entry.Groups[1].Value, luaHost) is not { } key) continue;
            if (!int.TryParse(entry.Groups[2].ValueSpan, NumberStyles.None, CultureInfo.InvariantCulture, out int depth) || depth is < 1 or > MaxDepth) continue;

            known ??= [];
            known[key] = Math.Min(depth, known.GetValueOrDefault(key, MaxDepth));
        }

        return known;
    }

    /// <summary>Every foreign key a look record names, in the four texts of 5.4 that hold any: the ancestry, the father of a pregnancy
    /// and his ancestry, and the parents of a start family.</summary>
    internal static IReadOnlyCollection<PersonId> KeysOf(FcsRecord look, bool luaHost)
    {
        var keys = new SortedSet<PersonId>();
        foreach (string text in new[] { "CKBloodlinesAncestry", "CKBloodlinesFatherAncestry" })
        {
            if (Ancestry(LegacyKeys.Text(look, text), luaHost) is { } known) keys.UnionWith(known.Keys);
        }

        if (Key(LegacyKeys.Text(look, "CKBloodlinesFatherKey"), luaHost) is { } father) keys.Add(father);
        foreach (string piece in (LegacyKeys.Text(look, "CKStartFamilyLinked") ?? "").Split(';'))
        {
            if (Key(piece, luaHost) is { } parent) keys.Add(parent);
        }

        return keys;
    }

    /// <summary>All numbers in a key's text, modulo 2^32: what does not depend on how Kenshi writes a handle.</summary>
    internal static HashSet<uint> Numbers(string text)
    {
        var numbers = new HashSet<uint>();
        foreach (Match run in Digits().Matches(text))
        {
            uint value = 0;
            foreach (char c in run.Value)
            {
                if (c != '-') value = unchecked((value * 10) + (uint)(c - '0'));
            }

            numbers.Add(run.Value[0] == '-' ? unchecked(0u - value) : value);
        }

        return numbers;
    }

    /// <summary>
    /// Pass 2, "By handle" (6.3, step 2): each key without an alias, of the batch or of a person already on record, becomes the alias
    /// of the one character of the batch whose handle's numbers are all in its text. None or several: no alias. An alias is never
    /// changed. Returns how many were made.
    /// </summary>
    internal static int Identify(CokWorld world, IReadOnlyList<ForeignCharacter> batch)
    {
        SortedDictionary<string, PersonId> aliases = world.Tables.Aliases;
        var keys = new SortedSet<PersonId>(batch.SelectMany(static c => c.Keys).Where(Open));
        bool asked = keys.Count > 0;

        // A parent found later: those on record from an earlier batch are tried against the new one.
        foreach (Person person in world.Tables.People.Values)
        {
            if (Open(person.Id)) keys.Add(person.Id);
            if (person.Known is { } known) keys.UnionWith(known.Keys.Where(Open));
        }

        // By the serial, which is random: 0 is what a handle without one has.
        ILookup<uint, ForeignCharacter> bySerial = batch.Where(static c => c.Hand is { S: not 0, IsNull: false }).ToLookup(static c => unchecked((uint)c.Hand!.Value.S));
        if (bySerial.Count == 0)
        {
            if (asked) world.Log("import: no character has a handle of the save, parents are looked for by name only");
            return 0;
        }

        int made = 0;
        foreach (PersonId key in keys)
        {
            HashSet<uint> numbers = Numbers(key.Text[2..]);
            ForeignCharacter[] found =
            [
                .. numbers.SelectMany(n => bySerial[n])
                    .Where(c => numbers.Contains(unchecked((uint)c.Hand!.Value.Cs)) && numbers.Contains(unchecked((uint)c.Hand!.Value.I))),
            ];
            if (found.Length != 1) continue;

            aliases.Add(key.Text, PersonId.Of(found[0].Lasting));
            made++;
        }

        if (made > 0) Changed(world);
        return made;

        bool Open(PersonId id) => IsForeign(id) && !aliases.ContainsKey(id.Text);
    }

    /// <summary>
    /// Pass 4 (6.3, "By name" and the paragraph after it): the parents of the batch's children, and of those on record who still have
    /// an unidentified parent. For each child first the depth-1 keys with an alias, then the stored names, then a person of its own
    /// for the one parent who is left. <c>Known</c> and the stored names stay as they are. A parent who is somebody known is never
    /// replaced; one known only by a key is, when somebody of the batch turns out to be that parent.
    /// </summary>
    internal static ParentCounts SetParents(CokWorld world, IReadOnlyList<ForeignCharacter> batch)
    {
        PeopleRegistry people = world.People;
        HashSet<PersonId> imported = [.. batch.Select(static c => PersonId.Of(c.Lasting))];

        // Choice: "an adult race" is the adult race of an entry of the registry, as the import's table has it (5.3): with a race file
        // missing it is not known whether the character is a child, and no parent is better than a wrong one.
        ILookup<(string Name, bool Female), PersonId> adults = imported.Select(people.Find)
            .Where(p => p is { Female: not null, RaceKey: { } race } && world.Races.ByAdultRace(race) is not null)
            .ToLookup(static p => (p!.Name, p.Female!.Value), static p => p!.Id);

        int byHandle = 0, byName = 0, unidentified = 0;
        bool changed = false;
        foreach (Person child in people.Table.Values.ToArray())
        {
            bool isNew = imported.Contains(child.Id);
            PersonId[] parents = [.. (child.Known ?? []).Where(static k => k.Value == 1 && IsForeign(k.Key)).Select(static k => k.Key).Order()];
            if (!isNew && parents.Length == 0) continue;

            (PersonId? Father, PersonId? Mother) before = (child.Father, child.Mother);

            // A key that stood for one parent by the names alone, and is now known to be somebody of the other sex.
            if (child.Father is { } f && IsForeign(f) && people.Find(f) is { Id.Lasting: not null, Female: true }) child.Father = null;
            if (child.Mother is { } m && IsForeign(m) && people.Find(m) is { Id.Lasting: not null, Female: false }) child.Mother = null;

            foreach (PersonId key in parents)
            {
                // Choice: of two keys whose persons have the same sex the first in ordinal order counts; the design names no order.
                if (people.Find(key) is { Id.Lasting: not null, Female: { } female } parent && parent != child && Free(child, female))
                {
                    Set(child, female, parent.Id);
                    byHandle++;
                }
            }

            PersonId[] left = [.. parents.Where(key => people.Resolve(key) == key)];

            // By name: for one on record from before only while a key of his is unidentified, as the design has it.
            foreach (bool female in new[] { false, true })
            {
                if ((!isNew && left.Length == 0) || !Free(child, female) || NameOf(child, female) is not { } name) continue;

                PersonId[] found = [.. adults[(name, female)].Where(id => id != child.Id)];
                if (found.Length != 1) continue;

                Set(child, female, found[0]);
                byName++;
            }

            // The one who is left, dead or departed: known by a key and a name.
            if (left.Length == 1 && (child.Father is null) != (child.Mother is null) && NameOf(child, child.Mother is null) is { } gone)
            {
                if (!people.Table.TryGetValue(left[0], out Person? person)) people.Table.Add(left[0], person = new Person(left[0]));

                // Another child, or the pregnancy he is the father of, may have made and named him.
                if (person.Name.Length == 0) person.Name = gone;
                Set(child, child.Mother is null, left[0]);
            }

            changed |= before != (child.Father, child.Mother);

            // Choice: the parents on record are the depth-1 keys or the stored names, whichever are more, at most two; those who are
            // not somebody seen in this game count as unidentified, one with a person of its own for the key too. Only the batch's
            // children count, so that nobody is counted again at every later import.
            if (isNew)
            {
                int recorded = Math.Min(2, Math.Max(parents.Length, (child.FatherText is null ? 0 : 1) + (child.MotherText is null ? 0 : 1)));
                unidentified += Math.Max(0, recorded - (Free(child, false) ? 0 : 1) - (Free(child, true) ? 0 : 1));
            }
        }

        if (changed) Changed(world);
        return new ParentCounts(byHandle, byName, unidentified);
    }

    private static bool IsForeign(PersonId id) => id.Text.StartsWith("K:", StringComparison.Ordinal);

    /// <summary>Whether that parent is still to be found: nobody, or known only by a key.
    /// Choice: the second is open to a match by name too, or a mother who left and is recruited again would be found by her handle
    /// alone, where the design has "matched by the same steps".</summary>
    private static bool Free(Person child, bool female) => (female ? child.Mother : child.Father) is not { } id || IsForeign(id);

    private static string? NameOf(Person child, bool female) => (female ? child.MotherText : child.FatherText) is { Length: > 0 } name ? name : null;

    private static void Set(Person child, bool female, PersonId parent)
    {
        if (female) child.Mother = parent;
        else child.Father = parent;
    }

    private static void Changed(CokWorld world)
    {
        world.People.Reindex();
        world.Touch();
    }
}
