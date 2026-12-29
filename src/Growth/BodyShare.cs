using Meitou.Data.Characters;
using Meitou.Data.Gameplay.Bodies;
using Meitou.Simulation;
using Meitou.Simulation.Bodies;

namespace MeitouChildrenOfKenshi;

/// <summary>
/// How much of a grown body a child's body is, part by part (design/growth.md 3.11; answers 494 and 496): numbers only. The shares are the volumes of the bodies as
/// the mod draws them, at the build of a character of 20 strength, against the same person at 18; muscle adds what the engine's bulk adds to the drawn part.
/// </summary>
internal static class BodyShare
{
    /// <summary>One people and sex: <paramref name="Share"/> by part and year, 0 to 18, and the two numbers of what muscle adds to each part.</summary>
    internal sealed record Table(string People, bool Female, float[][] Share, (float A, float B)[] Gain);

    internal const int Head = 0, Chest = 1, Stomach = 2, Arm = 3, Leg = 4, Whole = 5;

    /// <summary>The blood every body has whatever its size (answer 496): the engine's fixed limit of blood loss trauma, which a small body could else never get over.</summary>
    internal const double BloodFloor = 25;

    /// <summary>The adult Scorchlander, whose slighter limbs have a table of their own. Any other people without the Shek's meshes has the Greenlander's.</summary>
    private const string Scorchlander = "18019-gamedata.base";

    internal static Table Of(bool female, bool shek, string? adultRace)
    {
        string people = shek ? "Shek" : adultRace == Scorchlander ? "Scorchlander" : "Greenlander";
        return BodyShareData.Tables.First(t => t.People == people && t.Female == female);
    }

    /// <summary>The share of the grown volume at an age, in straight lines between the years.</summary>
    internal static double Share(Table table, int part, double age)
    {
        float[] line = table.Share[part];
        double at = Math.Clamp(age, 0, line.Length - 1);
        int low = Math.Min((int)at, line.Length - 2);
        return line[low] + (line[low + 1] - line[low]) * (at - low);
    }

    /// <summary>What muscle adds, as a factor. Below 0, a body weaker than the one of the tables, nothing is taken off: muscle only adds.</summary>
    internal static double Gain(Table table, int part, double muscle)
    {
        double m = Math.Max(muscle, 0);
        return 1 + table.Gain[part].A * m + table.Gain[part].B * m * m;
    }

    /// <summary>The part of a grown one's health that this part has: its volume with its muscle, never more than the whole.</summary>
    internal static double Health(Table table, int part, double age, double muscle) => Math.Min(Share(table, part, age) * Gain(table, part, muscle), 1);

    /// <summary>
    /// The two terms that make a child race's blood what answer 496 says: the floor and, on top, the body's share of what a grown one of the same strength has above
    /// it. The engine puts <c>min + (max - min) x strength / 100</c> through one factor and one amount, and both ends come out right with these.
    /// </summary>
    internal static (double Factor, double Amount) Blood(double share, double childMin, double childMax, double adultMin, double adultMax)
    {
        double factor = childMax > childMin ? share * (adultMax - adultMin) / (childMax - childMin) : 1;
        return (factor, BloodFloor + share * (adultMin - BloodFloor) - factor * childMin);
    }

    /// <summary>The row of the tables for a body part; -1 for a part they do not know.</summary>
    internal static int PartOf(BodyPartTemplate part) => part.Type switch
    {
        BodyPartType.Head => Head,
        BodyPartType.Arm => Arm,
        BodyPartType.Leg => Leg,
        // The game's two torso parts: the belly can be cut through, the chest cannot. Their names are translated and tell nothing.
        BodyPartType.Torso => part.Severance ? Stomach : Chest,
        _ => -1,
    };
}
