using Meitou.Data;
using Meitou.Data.Characters;
using Meitou.Data.Fcs;
using Meitou.Data.Save;
using Meitou.Simulation;
using Meitou.Simulation.Population;
using Meitou.Simulation.Saving;

namespace MeitouChildrenOfKenshi;

/// <summary>
/// The one path by which any area of the mod writes a look (design/look.md 3.4): a copy of the character's record is edited, gets
/// its side entry, and is built into a new look by the public calls the engine's own <c>CharacterAssembly.ApplyLook</c> makes.
/// Serial step only. A loaded record is never edited in place: the renderer may be reading it.
/// </summary>
internal static class LookWriter
{
    /// <summary>The prefix of the earlier patch's numbers in a look record; the side table replaced them.</summary>
    private const string PatchPrefix = "MeitouBL_";

    /// <summary>
    /// Puts an edited copy of the record on the character, with <paramref name="side"/> as its side entry (also when it is
    /// empty). Returns the record object that was written, which the caller keeps as the last one written, or null with the
    /// reason when nothing was changed.
    /// Choice: the design's signature is <c>bool Apply(World, CharacterId, CharacterCold, Action&lt;FcsRecord&gt;, LookSide)</c>; the
    /// steps need the game's data and not the world or the id, and the caller needs the record (3.4, "stores the new record as
    /// the last one written") and the reason (6.2, <c>look failed: '&lt;name&gt;' &lt;reason&gt;</c>).
    /// </summary>
    internal static FcsRecord? Apply(PopulationData data, CharacterCold cold, Action<FcsRecord> edit, LookSide side, out string? refused)
    {
        // 1. Only a humanoid with a record.
        if (cold.Animal is not null || cold.Appearance is not { Animal: null } look) { refused = "the character has no look of its own kind"; return null; }
        if ((look.Loadout?.Appearance.Record ?? look.Body?.Record) is not { } source) { refused = "the look has no record"; return null; }
        if (data.Appearances is not { } looks) { refused = "the game's data builds no looks"; return null; }

        // 2. A copy, always.
        FcsRecord record = CharacterDraft.Copy(source);

        // 3. A look read from a body file need not name the race or sex it was built with, and the rebuild reads both from the
        // record. Such a look has no loadout either, without which a save does not keep it: the rebuild below gives it one.
        if (CharacterDraft.RaceOf(data.Db, record) is null && cold.Race is { } race) record.References["race"] = [new FcsReference(race.StringId, 0, 0, 0)];
        if (look.Female) record.Bools.TryAdd("sex female", true);

        // 4. The patch's numbers go; then the edit; nothing that is no number may reach the engine's shape maths.
        DropPatchNumbers(record);
        edit(record);
        foreach ((string name, float value) in record.Floats)
            if (!float.IsFinite(value)) { refused = $"the value of '{name}' is not a number"; return null; }
        foreach ((string name, System.Numerics.Vector3 value) in record.Vector3S)
            if (!float.IsFinite(value.X + value.Y + value.Z)) { refused = $"the value of '{name}' is not a number"; return null; }

        // 5. Before the build: the hooks read the entry inside it. On a failed build the record is dropped, and its entry with it.
        LookSides.Put(record, side);

        // 6. What the character wears and its limbs, as the engine's own rebuild reads them.
        List<SaveItem> items = cold.Inventory is { } inventory ? SavedKit.FromInventory(inventory) : [];
        int seed = look.Loadout?.Seed ?? 0;
        GameRecord? faction = (uint)cold.Faction < (uint)data.Factions.Count ? data.Db.Find(data.FactionRecord(cold.Faction).Id) : null;
        if (Build(data, looks, cold, record, items, seed, faction, null, HeadgearHairMode.Default) is not { } shown) { refused = "the look could not be built"; return null; }

        // 7. The look its owner sees, from the same record: without the hidden slots and with the player's choice for the hair under
        // headgear, when there is either. The one above has neither, as the engine's own ApplyLook builds the two.
        CharacterAppearance? own = null;
        if ((cold.HiddenSlots is { Count: > 0 } || cold.HeadgearHair != HeadgearHairMode.Default)
            && (own = Build(data, looks, cold, record, items, seed, faction, cold.HiddenSlots, cold.HeadgearHair)) is null)
        {
            // Choice: one text for both reasons; "without the hidden slots" would be untrue of a hair choice alone.
            refused = "the look its owner sees could not be built";
            return null;
        }

        // 8. LookEdited only so that the engine's save keeps the look; no rule of this mod reads the mark (V21).
        (cold.Appearance, cold.OwnAppearance, cold.LookEdited) = (shown, own, true);

        // 9. The engine takes the pace at which a person moves its limbs from the look once (CharacterAnimation.Rate, 0 until then) and keeps it until a load:
        // a child that has grown, or was a baby a moment ago, would move at the pace of the body it had.
        if (cold.Animation is { } moves) moves.Rate = 0;
        refused = null;
        return record;
    }

    /// <summary>Takes the earlier patch's numbers off a record. Also for an edit that fills the record from another one.</summary>
    internal static void DropPatchNumbers(FcsRecord record)
    {
        foreach (string name in record.Floats.Keys.Where(static k => k.StartsWith(PatchPrefix, StringComparison.Ordinal)).ToArray()) record.Floats.Remove(name);
    }

    private static CharacterAppearance? Build(PopulationData data, IAppearanceSource looks, CharacterCold cold, FcsRecord record,
        List<SaveItem> items, int seed, GameRecord? faction, IReadOnlySet<string>? hidden, HeadgearHairMode headgearHair)
    {
        if (SavedKit.LoadoutOf(record, items, data.Db, seed, faction, hidden) is not { } kit) return null;

        SavedKit.SetLimbs(kit, cold.Medical, data.Db, hidden);
        return looks.Create(cold.RecordId, kit, cold.Shaved, headgearHair);
    }

    /// <summary>
    /// Makes <paramref name="target"/> hold what <paramref name="source"/> holds and nothing else of a look: numbers, texts,
    /// vectors, flags and references are emptied and filled again (3.4, "A newborn's look made again"; the hand-over writes the
    /// record as it was before the engine's race command clamped it).
    /// </summary>
    internal static void Fill(FcsRecord target, FcsRecord source)
    {
        target.Bools.Clear();
        target.Floats.Clear();
        target.Ints.Clear();
        target.Vector3S.Clear();
        target.Vector4S.Clear();
        target.Strings.Clear();
        target.Filenames.Clear();
        target.References.Clear();
        foreach ((string k, bool v) in source.Bools) target.Bools[k] = v;
        foreach ((string k, float v) in source.Floats) target.Floats[k] = v;
        foreach ((string k, int v) in source.Ints) target.Ints[k] = v;
        foreach (var (k, v) in source.Vector3S) target.Vector3S[k] = v;
        foreach (var (k, v) in source.Vector4S) target.Vector4S[k] = v;
        foreach ((string k, string v) in source.Strings) target.Strings[k] = v;
        foreach (var (k, v) in source.Filenames) target.Filenames[k] = v;
        foreach (var (k, v) in source.References) target.References[k] = [.. v];
    }
}
