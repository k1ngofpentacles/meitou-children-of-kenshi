using System.Globalization;
using Meitou.Data.Save;
using Meitou.Simulation;

namespace MeitouChildrenOfKenshi;

/// <summary>A resident character of a player's faction as the match of design/state.md 4.3, step 4, needs it: its handle in the
/// save it was made from (null when it was made from none), the string id of its template, and the lasting id it has now.</summary>
internal readonly record struct ImportedCharacter(Hand? Hand, string RecordId, long Lasting);

/// <summary>What the recovery and the import ask of the engine's world. <c>CokSystem</c> answers from the world it was handed; the
/// offline program answers from a list. Asked in <c>Ready</c> and in the serial step, where a lasting id may be given.</summary>
internal interface IImportWorld
{
    /// <summary>The full path of the folder of the save the world came from; null for a new game and when none is known.</summary>
    string? SaveFolder { get; }

    /// <summary>The resident characters of a player's faction, each with its lasting id, which is given here if it has none.</summary>
    IReadOnlyList<ImportedCharacter> PlayerCharacters();

    /// <summary>The handle a character has in the save it was made from; null when it was made from none.</summary>
    Hand? HandOf(CharacterId id);
}

/// <summary>What the match of the characters found: old id to new id for those whose id is another now, the three counts of the
/// line <c>ids after import:</c>, and the present ids of the characters that got no match (step 6b).</summary>
internal sealed record IdMatch(IReadOnlyDictionary<long, long> Map, int Kept, int Mapped, int NotFound, IReadOnlyList<long> Unmatched);

/// <summary>
/// A world import (design/state.md 4.3): the game imports a save into a new world, without the files of the code mods, so the mod
/// takes its state over from the imported save's folder itself. Otherwise the state would be lost, and the originals' keys, which are
/// out of date since the day the game left Kenshi, would be read a second time.
/// </summary>
internal static class WorldImport
{
    // The engine's class for the container is internal (ModSaveFile.cs): the bytes "MTMD", read as a little-endian number.
    private const uint Magic = 0x444D544D;
    private const int ContainerFormat = 1;

    /// <summary>Steps 1 to 7. The state is in the world's tables when the answer is <see cref="WorldOrigin.Recovered"/>; with the
    /// other answer the world is either suspended or starts with empty tables.
    /// Choice: a world import whose file cannot be read has the origin <c>WorldImportWithoutState</c>, which is what a later
    /// <c>cok-state restart</c> then truly says; the table of 4.2 names no origin for it.</summary>
    internal static WorldOrigin TryRecover(CokWorld world, IImportWorld? engine, Func<long, bool> inWorld)
    {
        // 1: no folder is as no file (design/state.md 10.1), and no file is right for a Kenshi save.
        if (engine?.SaveFolder is not { Length: > 0 } folder) return WorldOrigin.WorldImportWithoutState;

        string path = Path.Combine(folder, SaveFolder.ModDataDirectory, world.Host.ModId + ".dat");
        if (!File.Exists(path)) return WorldOrigin.WorldImportWithoutState;

        // 2 and 3: a file that is there but cannot be read suspends the mod; it never falls through to the originals' keys.
        byte[] file = [];
        byte[]? entry;
        try
        {
            file = File.ReadAllBytes(path);
            entry = Entry(file, CokSystem.Name);
        }
        catch (Exception e)
        {
            // Choice: without an entry the whole file is kept in its place, or one byte when there are no bytes. 4.4 keeps "the
            // entry found in the old sidecar" and does not say what is kept when none can be found. With nothing kept, the next
            // save would hold nothing, and its load would fall through to the originals' keys. Neither is a stream of ours, so
            // that load suspends the mod again.
            world.TakeState(file.Length > 0 ? file : [0], Damaged(e));
            return WorldOrigin.WorldImportWithoutState;
        }

        // Choice: a whole file without this mod's entry, or with an entry of zero bytes, is as no file: a world that was suspended
        // with nothing to keep wrote that (4.4). 4.3 names neither.
        if (entry is not { Length: > 0 }) return WorldOrigin.WorldImportWithoutState;

        // The people of the towns do not come along: dropped first, while every id still means who it meant in the old world.
        StateReadResult read = StateReader.Read(entry);
        try
        {
            if (read.Tables is not null) DropStrangers(read.Tables);
        }
        catch (StateDamagedException e)
        {
            read = Damaged(e);
        }

        if (!world.TakeState(entry, read)) return WorldOrigin.WorldImportWithoutState;

        // 4 and 5. From here on an error leaves the entry kept, and Ready suspends the mod for it. Without the file of the ids nobody
        // has a match.
        StateTables tables = world.Tables;
        IReadOnlyList<ImportedCharacter> residents = engine.PlayerCharacters();
        IReadOnlyList<long> unmatched = [.. residents.Select(static resident => resident.Lasting)];
        if (Ids(world, Path.Combine(folder, SaveFolder.LastingIdsName)) is { } entries)
        {
            IdMatch match = Match(residents, entries, world.Host.Trace.Contains("import") ? world.Log : null);
            world.Log($"ids after import: {match.Kept} kept, {match.Mapped} mapped, {match.NotFound} not found");
            Replace(tables, match.Map);
            unmatched = match.Unmatched;
        }

        DropAbsent(tables, inWorld);                                                        // 6

        // 6b: after the replacement, because these are present ids. Seen keeps the import of the originals' keys, which Ready runs
        // next, from reading them a second time. Somebody with a match is left as the recovered Seen has it: one who was recruited
        // while the mod was off is not in it, and its keys were never read (decision V119).
        tables.Seen.UnionWith(unmatched);
        MarkUnseenByTheLook(tables);
        world.Log($"recovered: {tables.Children.Count} children, {tables.Women.Count} women, {tables.People.Count} people from "
            + Path.GetFileName(Path.TrimEndingDirectorySeparator(folder)));                 // 7
        return WorldOrigin.Recovered;
    }

    // Choice: every fault of the file has the reason "damaged", another format number of the container too: _consistency.md E12 says
    // "another format number suspends the mod", and 4.4 has no reason of its own for it.
    private static StateReadResult Damaged(Exception e) =>
        new(null, StateReader.Damaged, $"world import: {(e is StateDamagedException ? e.Message : $"{e.GetType().Name}: {e.Message}")}", []);

    /// <summary>
    /// Step 2: the entry of one system in the file of a code mod (docs/formats/save.md, "Mod data"), or null when the file has none.
    /// It throws for a file that is not one. As the engine reads it: of two entries with one name the last counts, and what stands
    /// after the last entry is not looked at.
    /// </summary>
    internal static byte[]? Entry(byte[] file, string system)
    {
        var c = new StateCursor(file, 0, file.Length, null);
        if (c.UInt32() != Magic) throw new StateDamagedException("not a file of a code mod");

        int format = c.Int32();
        if (format != ContainerFormat) throw new StateDamagedException($"format {format} of the file, this build reads {ContainerFormat}");

        byte[]? found = null;
        for (int left = c.Count(); left > 0; left--)
        {
            string name = c.Str();
            byte[] data = c.Bytes(c.Count());
            if (name == system) found = data;
        }

        return found;
    }

    /// <summary>The ids the imported save gave its characters, read by the engine's own reader. Null, with one line, when there is no
    /// file or it cannot be read: then no id is mapped.
    /// Choice: the two lines; 4.3 says only "one log line".</summary>
    private static List<SaveLastingIds.Entry>? Ids(CokWorld world, string path)
    {
        if (!File.Exists(path))
        {
            world.Log("ids after import: none mapped, the save has no character-ids.json");
            return null;
        }

        try
        {
            if (SaveLastingIds.Read(File.ReadAllBytes(path)) is { } contents) return contents.Entries;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            // Said below, as for a file with other contents.
        }

        world.Log("ids after import: none mapped, character-ids.json cannot be read");
        return null;
    }

    /// <summary>
    /// Step 4: the id each character had. A character is found by the one entry with its handle and its template; no such entry, or
    /// several, is no mapping for it.
    /// Choice: a character whose template is another than its entry's, but whose id is the one its handle had, is counted as kept: the
    /// line answers whether ids survive (open item O1), and 4.3 defines none of its counts. The engine gives a character whose template's
    /// mod was removed the template of a stand-in and leaves it its id (SavedPopulation.cs). Nothing is noted for it, as 4.3 says.
    /// Choice: for step 6b such a character is one without a match all the same, because step 4 asks for the handle and the template.
    /// Choice: when two characters find the same entry (a save with one handle twice), the one that has the old id now keeps it, and
    /// without such a one nobody is mapped: 4.3 does not name the case, and one id cannot become two.
    /// </summary>
    internal static IdMatch Match(IReadOnlyList<ImportedCharacter> characters, IReadOnlyList<SaveLastingIds.Entry> entries, Action<string>? trace = null)
    {
        ILookup<Hand, SaveLastingIds.Entry> byHand = entries.ToLookup(entry => entry.Hand);
        var claims = new Dictionary<long, List<long>>();
        var unmatched = new List<long>();
        int kept = 0, notFound = 0;
        foreach (ImportedCharacter character in characters)
        {
            SaveLastingIds.Entry[] found = character.Hand is { IsNull: false } hand
                ? [.. byHand[hand].Where(entry => entry.Record == character.RecordId)]
                : [];
            bool sameId = found.Length == 0 && character.Hand is { IsNull: false } own
                && byHand[own].Any(entry => unchecked((long)entry.Id) == character.Lasting);

            // What open item O5 asks for: the handle the character has and the ids before and now.
            // Choice: under cok-trace import, and the line's text; 10.5 says "logging both" and gives no line.
            trace?.Invoke(string.Create(CultureInfo.InvariantCulture,
                $"world import: {character.RecordId} hand={(character.Hand is { } h ? $"{h.Type}.{h.C}.{h.Cs}.{h.I}.{h.S}" : "none")} "
                + $"id={unchecked((ulong)character.Lasting)} was={(found.Length == 1 ? found[0].Id : sameId ? unchecked((ulong)character.Lasting) : "unknown")}"));
            if (found.Length != 1)
            {
                unmatched.Add(character.Lasting);
                if (sameId) kept++;
                else notFound++;
                continue;
            }

            long old = unchecked((long)found[0].Id);
            if (!claims.TryGetValue(old, out List<long>? claimed)) claims[old] = claimed = [];
            claimed.Add(character.Lasting);
        }

        var map = new Dictionary<long, long>();
        foreach ((long old, List<long> now) in claims)
        {
            if (now.Contains(old))
            {
                kept++;
                notFound += now.Count - 1;
                unmatched.AddRange(now.Where(id => id != old));
            }
            else if (now.Count == 1) map.Add(old, now[0]);
            else
            {
                notFound += now.Count;
                unmatched.AddRange(now);
            }
        }

        return new IdMatch(map, kept, map.Count, notFound, unmatched);
    }

    /// <summary>
    /// Step 5: one simultaneous replacement of every lasting id, never pair by pair, because an old id can also be someone else's new
    /// one. <c>RollEntity</c> is not replaced: it is only a number that went into a hash.
    /// Choice: a character that was not found is no part of it, so what stands under the id it has now stays there ("no mapping for
    /// this character"). The engine gives such a character either the id the save had for it or one above every id of the save.
    /// Choice: ids inside bytes that this build keeps without understanding them stay as they are.
    /// The quest's ids are replaced like the others (step 6); <see cref="QuestState.Replace"/> says what becomes of one that now
    /// means someone else.
    /// </summary>
    internal static void Replace(StateTables tables, IReadOnlyDictionary<long, long> map)
    {
        // Persons who did not come along and whose id is now someone else's: they go on under a key of their own.
        // Choice: a number is put behind the key when an earlier world import has left the same one anywhere, be it only as a name
        // without a person: the two would become one.
        var absent = new Dictionary<long, PersonId>();
        HashSet<PersonId>? named = null;
        foreach (long taken in map.Values.Where(id => !map.ContainsKey(id)))
        {
            named ??= Named(tables);
            string key = "old:" + unchecked((ulong)taken).ToString(CultureInfo.InvariantCulture);
            PersonId id = PersonId.Foreign(key);
            for (int n = 2; named.Contains(id); n++) id = PersonId.Foreign(string.Create(CultureInfo.InvariantCulture, $"{key}:{n}"));
            absent.Add(taken, id);
        }

        // Null: the key now means someone else. 4.3 says this of a kept look.
        // Choice: so it is with Genes and Seen of such an absent person too. Neither can be kept under a key that is no lasting id, and
        // under the old one they would be the other character's.
        long? Key(long old) => map.TryGetValue(old, out long now) ? now : absent.ContainsKey(old) ? null : old;

        PersonId Who(PersonId id) => id.Lasting is not long old ? id
            : map.TryGetValue(old, out long now) ? PersonId.Of(now)
            : absent.GetValueOrDefault(old, id);

        PersonId? WhoOrNone(PersonId? id) => id is PersonId known ? Who(known) : null;

        Rekey(tables.Children, Key, static (child, id) => child.Lasting = id);
        Rekey(tables.Women, Key, static (cycle, id) => cycle.Lasting = id);
        Rekey(tables.Genes, Key, static (genes, id) => genes.Lasting = id);
        Rekey(tables.Kept, Key, static (kept, id) => kept.Lasting = id);
        Rekey(tables.Families, Key, static (_, _) => { });

        long[] seen = [.. tables.Seen];
        tables.Seen.Clear();
        tables.Seen.UnionWith(seen.Select(Key).OfType<long>());
        tables.Quest.Replace(Key);

        Person[] people = [.. tables.People.Values];
        tables.People.Clear();
        foreach (Person person in people)
        {
            person.Id = Who(person.Id);
            person.Father = WhoOrNone(person.Father);
            person.Mother = WhoOrNone(person.Mother);
            person.Known = person.Known?.ToDictionary(known => Who(known.Key), known => known.Value);
            tables.People.Add(person.Id, person);
        }

        KeyValuePair<string, PersonId>[] aliases = [.. tables.Aliases];
        tables.Aliases.Clear();
        foreach ((string key, PersonId who) in aliases) tables.Aliases.Add(Who(new PersonId(key)).Text, Who(who));

        foreach (Cycle woman in tables.Women.Values)
        {
            if (woman.Session is { } session) session.Father = Who(session.Father);
            if (woman.Pregnancy is not { } pregnancy) continue;

            pregnancy.Father = WhoOrNone(pregnancy.Father);
            pregnancy.FatherValues.Who = WhoOrNone(pregnancy.FatherValues.Who);
            if (pregnancy.MotherValues is { } mother) mother.Who = WhoOrNone(mother.Who);
        }

        foreach (FamilyMarks marks in tables.Families.Values)
        {
            PersonId[] parents = [.. marks.LinkedParents];
            marks.LinkedParents.Clear();
            marks.LinkedParents.UnionWith(parents.Select(Who));
        }
    }

    /// <summary>Every person the tables name, in each place that <see cref="Replace"/> goes through.</summary>
    private static HashSet<PersonId> Named(StateTables tables)
    {
        var named = new HashSet<PersonId>(tables.People.Keys);
        void Add(PersonId? id)
        {
            if (id is PersonId known) named.Add(known);
        }

        foreach (Person person in tables.People.Values)
        {
            Add(person.Father);
            Add(person.Mother);
            if (person.Known is { } known) named.UnionWith(known.Keys);
        }

        foreach ((string key, PersonId who) in tables.Aliases)
        {
            named.Add(new PersonId(key));
            named.Add(who);
        }

        foreach (Cycle woman in tables.Women.Values)
        {
            Add(woman.Session?.Father);
            Add(woman.Pregnancy?.Father);
            Add(woman.Pregnancy?.FatherValues.Who);
            Add(woman.Pregnancy?.MotherValues?.Who);
        }

        foreach (FamilyMarks marks in tables.Families.Values) named.UnionWith(marks.LinkedParents);
        return named;
    }

    private static void Rekey<T>(Dictionary<long, T> table, Func<long, long?> key, Action<T, long> renumber)
    {
        KeyValuePair<long, T>[] all = [.. table];
        table.Clear();
        foreach ((long old, T value) in all)
        {
            if (key(old) is not long now) continue;

            renumber(value, now);
            table.Add(now, value);
        }
    }

    /// <summary>
    /// Step 6, for the people of the towns: every child with <c>Npc</c> set and all of <c>NpcGrown</c> go, with the <c>Genes</c> it
    /// names; <c>PausedDay</c> stays.
    /// Choice: until stage 3 is built this build has the section <c>npc</c> only as bytes, written by a later build. The section is
    /// rewritten here by the layout of design/npc.md 2.2, with both lists empty and what a still later build put at its end kept.
    /// </summary>
    internal static void DropStrangers(StateTables tables)
    {
        int at = tables.Unknown.FindIndex(section => section.Name == "npc");
        if (at < 0) return;

        UnknownSection old = tables.Unknown[at];
        var outer = new StateCursor(old.Payload, 0, old.Payload.Length, null);
        StateCursor c = outer.Rec();
        double? pausedDay = c.OptDouble("npc.pausedDay");
        for (int left = c.AtEnd ? 0 : c.Count(); left > 0; left--) c.Rec();
        for (int left = c.AtEnd ? 0 : c.Count(); left > 0; left--)
        {
            tables.Genes.Remove(c.Int64());
            c.Double();
        }

        using var stream = new MemoryStream();
        using var w = new BinaryWriter(stream);
        w.Write(0);                                                                         // the record's length, set below
        w.Write(pausedDay.HasValue);
        if (pausedDay is double day) w.Write(day);
        w.Write(0);
        w.Write(0);
        w.Write(c.Rest());
        int length = (int)stream.Length - sizeof(int);
        w.Write(outer.Rest());
        w.Seek(0, SeekOrigin.Begin);
        w.Write(length);
        w.Flush();
        tables.Unknown[at] = old with { Payload = stream.ToArray() };
    }

    /// <summary>Step 6, for those who did not come along: their entries of <c>Children</c>, <c>Women</c> and <c>Families</c> go.
    /// <c>People</c>, <c>Genes</c>, <c>Kept</c>, <c>Seen</c> and the quest stay.</summary>
    internal static void DropAbsent(StateTables tables, Func<long, bool> inWorld)
    {
        foreach (long id in tables.Children.Keys.Where(id => !inWorld(id)).ToList()) tables.Children.Remove(id);
        foreach (long id in tables.Women.Keys.Where(id => !inWorld(id)).ToList()) tables.Women.Remove(id);
        foreach (long id in tables.Families.Keys.Where(id => !inWorld(id)).ToList()) tables.Families.Remove(id);
    }

    /// <summary>
    /// The model's mark of an imported child, for the recovered children the model has not seen yet. The mark is not saved, so a child
    /// from a Kenshi save that was saved again before its first look has lost it; what the model has seen is in the saved record.
    /// Choice: the unit's packet asks for the mark here, while design/state.md 5.4 gives <c>PresetSeen</c> to the import of the
    /// originals' keys. So it is set only where the saved record cannot say it. It acts on a newborn template of a race with a preset
    /// alone (<see cref="ModelAge.Enter"/>), and a child born here in this mod got the same newborn values, so it is right for both.
    /// </summary>
    private static void MarkUnseenByTheLook(StateTables tables)
    {
        foreach (Child child in tables.Children.Values)
            if (child.Model is { HasDrawn: false, Base.Count: 0 } model) model.FromImport = true;
    }
}
