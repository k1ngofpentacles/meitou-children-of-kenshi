using System.Collections.Immutable;
using Meitou.Data;

namespace MeitouChildrenOfKenshi;

/// <summary>
/// A newborn's hair style (design/childhood.md 4.6; answer 116): one from the short list for its race and sex, which stands in the
/// list file. This names the style and writes nothing; the birth puts it into the look.
/// </summary>
public sealed class NewbornHair(CokWorld world)
{
    // Choice: "logged once" is once per world and heading, so a load says it again, and an id that is wrong under both headings of a
    // race is said for each of the two lines the player has to correct.
    private readonly HashSet<string> _told = new(StringComparer.Ordinal);

    /// <summary>The id of the style; null for "leave the style", which is the answer without a list, with an empty one, and when the
    /// race has none of its styles.</summary>
    public string? Pick(string childRaceId, bool female, DrawKey key)
    {
        // A race without a heading takes the shipped list, when there is one: SettingsStore has put it into the snapshot.
        if (!world.Settings.NewbornHair.TryGetValue((childRaceId, female), out ImmutableArray<string> listed)) return null;

        HashSet<string> own = StylesOf(world.Host.Data, childRaceId);
        var styles = new List<string>();

        // Choice: an id written twice under a heading counts once, because each style has the same chance and 4.6 knows no weights.
        foreach (string id in listed.Distinct(StringComparer.Ordinal))
        {
            if (own.Contains(id)) styles.Add(id);
            else Tell(ListFile.HairHeading(childRaceId, female), id);
        }

        if (styles.Count == 0) return null;

        return styles[Math.Min((int)(world.Dice.Next(key, DrawKind.NewbornHair) * styles.Count), styles.Count - 1)];
    }

    /// <summary>The hair styles the engine's own roll picks from (<c>CharacterGenerator.RollHair</c>): beards stand in the same list.</summary>
    private static HashSet<string> StylesOf(GameDatabase? data, string raceId) =>
        data?.Find(raceId) is { } race
            ? race.GetReferences("hairs").Select(static hair => hair.TargetStringId).Where(id => ChildHair.IsHair(data, id)).ToHashSet(StringComparer.Ordinal)
            : [];

    /// <summary>Choice: the words; the design asks for a line and gives none. They follow those of the growth pace's line.</summary>
    private void Tell(string heading, string id)
    {
        if (_told.Add(heading + "|" + id)) world.Log($"lists: {heading}: '{id}' is not one of the race's hair styles; left out");
    }
}
