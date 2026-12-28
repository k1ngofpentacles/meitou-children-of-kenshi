using Meitou.Data.Fcs;

namespace MeitouChildrenOfKenshi;

/// <summary>
/// What the mod keeps in the look record of a child of the world, who has no <see cref="Child"/> (answer 217: a child looks the same in and
/// out of the squad). The drawing writes sliders into that record, and the engine saves it with the character; so the numbers it had before,
/// the targets and the skin state stand beside them, and the child is the same after a load and when it joins. The names begin with
/// <see cref="Prefix"/>, are no slider, and are answered with 0 where the engine asks for poses (<see cref="LegacyKeys.Extras(FcsRecord)"/>).
/// A child of a Kenshi save is drawn by the originals' keys beside them (design/npc.md 4.3), and its marks say so: the targets among them are then
/// those of the keys, and what the keys leave open as it was rolled round their goals, or as an earlier drawing without them had it.
/// </summary>
internal static class StrangerMarks
{
    internal const string Prefix = "MeitouCoK";

    // The number a slider had; that it had none; an adult target; the skin state; that the drawing went by the originals' keys.
    private const string Own = Prefix + "o_", None = Prefix + "x_", Aim = Prefix + "t_", Level = Prefix + "s_level", Pattern = Prefix + "s_pattern",
        Shift = Prefix + "s_shift", Keyed = Prefix + "s_keys";

    internal static bool Has(IReadOnlyDictionary<string, float>? look) => look is not null && look.ContainsKey(Level);

    /// <summary>Puts the numbers from before the drawing over those of the record.</summary>
    internal static void Undo(IReadOnlyDictionary<string, float>? look, IDictionary<string, float> numbers)
    {
        if (look is null || !Has(look)) return;

        foreach ((string name, float value) in look)
        {
            if (name.StartsWith(Own, StringComparison.Ordinal)) numbers[name[Own.Length..]] = value;
            else if (name.StartsWith(None, StringComparison.Ordinal)) numbers.Remove(name[None.Length..]);
        }
    }

    /// <summary>Gives a child the targets and the skin state the record holds. False when it holds none.</summary>
    internal static bool Give(IReadOnlyDictionary<string, float>? look, Child child)
    {
        if (look is null || !Has(look)) return false;

        foreach ((string name, float value) in look)
        {
            if (name.StartsWith(Aim, StringComparison.Ordinal)) child.Target[name[Aim.Length..]] = value;
        }

        return GiveSkin(look, child);
    }

    /// <summary>
    /// Gives a child that has values of its own the targets it has none for, as the record holds them: they are of the adult the player has seen it on the way to
    /// (V217, V225). A drawing that did not go by the keys of a Kenshi save, as the versions 0.1.x made them, rolled a random adult and not one round the goals
    /// the child has from its parents: it gives none for a slider with a goal, and that one is rolled round it.
    /// </summary>
    internal static void GiveOpen(IReadOnlyDictionary<string, float>? look, Child child)
    {
        if (look is null || !Has(look)) return;

        bool keyed = look.ContainsKey(Keyed);
        foreach ((string name, float value) in look)
        {
            if (!name.StartsWith(Aim, StringComparison.Ordinal)) continue;

            string slider = name[Aim.Length..];
            if (keyed || !child.Goal.ContainsKey(slider)) child.Target.TryAdd(slider, value);
        }
    }

    /// <summary>The skin state alone, for a child that has targets of its own. False when the record holds none.</summary>
    internal static bool GiveSkin(IReadOnlyDictionary<string, float>? look, Child child)
    {
        if (look is null || !Has(look)) return false;

        child.Freckles = look[Level];
        child.Pattern = (byte)look.GetValueOrDefault(Pattern);
        child.BeardShift = (sbyte)look.GetValueOrDefault(Shift);
        return true;
    }

    /// <summary>Before the drawn numbers go in. A record that has marks keeps them: they are of its first drawing. For a child that is drawn by the
    /// originals' keys (<see cref="ChildModelState.FromImport"/>) its own numbers are put back first and the marks are made anew: they can be of a drawing without the keys.</summary>
    internal static void Put(FcsRecord record, IEnumerable<string> drawn, Child child)
    {
        bool keyed = child.Model.FromImport;
        if (Has(record.Floats))
        {
            if (!keyed) return;

            var marked = new Dictionary<string, float>(record.Floats, StringComparer.Ordinal);
            Undo(marked, record.Floats);
            foreach (string name in marked.Keys)
            {
                if (name.StartsWith(Prefix, StringComparison.Ordinal)) record.Floats.Remove(name);
            }
        }

        foreach (string name in drawn)
        {
            if (record.Floats.TryGetValue(name, out float value)) record.Floats[Own + name] = value;
            else record.Floats[None + name] = 1;
        }

        foreach ((string name, float value) in child.Target) record.Floats[Aim + name] = value;
        record.Floats[Level] = child.Freckles ?? 0;
        record.Floats[Pattern] = child.Pattern;
        record.Floats[Shift] = child.BeardShift;
        if (keyed) record.Floats[Keyed] = 1;
    }
}
