using Meitou.Data.Fcs;

namespace MeitouChildrenOfKenshi;

/// <summary>
/// What the mod keeps in the look record of a child of the world, who has no <see cref="Child"/> (answer 217: a child looks the same in and
/// out of the squad). The drawing writes sliders into that record, and the engine saves it with the character; so the numbers it had before,
/// the targets and the skin state stand beside them, and the child is the same after a load and when it joins. The names begin with
/// <see cref="Prefix"/>, are no slider, and are answered with 0 where the engine asks for poses (<see cref="LegacyKeys.Extras(FcsRecord)"/>).
/// </summary>
internal static class StrangerMarks
{
    internal const string Prefix = "MeitouCoK";

    // The number a slider had; that it had none; an adult target; the skin state.
    private const string Own = Prefix + "o_", None = Prefix + "x_", Aim = Prefix + "t_", Level = Prefix + "s_level", Pattern = Prefix + "s_pattern",
        Shift = Prefix + "s_shift";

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

        child.Freckles = look[Level];
        child.Pattern = (byte)look.GetValueOrDefault(Pattern);
        child.BeardShift = (sbyte)look.GetValueOrDefault(Shift);
        return true;
    }

    /// <summary>Before the drawn numbers go in. A record that has marks keeps them: they are of its first drawing.</summary>
    internal static void Put(FcsRecord record, IEnumerable<string> drawn, Child child)
    {
        if (Has(record.Floats)) return;

        foreach (string name in drawn)
        {
            if (record.Floats.TryGetValue(name, out float value)) record.Floats[Own + name] = value;
            else record.Floats[None + name] = 1;
        }

        foreach ((string name, float value) in child.Target) record.Floats[Aim + name] = value;
        record.Floats[Level] = child.Freckles ?? 0;
        record.Floats[Pattern] = child.Pattern;
        record.Floats[Shift] = child.BeardShift;
    }
}
