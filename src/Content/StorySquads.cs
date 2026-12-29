namespace MeitouChildrenOfKenshi;

/// <summary>
/// The squads whose characters the quest of Natsuko needs as they are (design/content.md 2.1): nobody in them is met as a child who
/// ages (design/npc.md 4.2, test 7).
/// It asks about the squad's template and not about a character, so the answer is never stored: a squad split off from one of these
/// keeps the template and stays excluded, and a slave child who comes into another squad can be met.
/// </summary>
public static class StorySquads
{
    /// <summary>Natsuko, Lana and up to three ordinary slaves, some of them children.</summary>
    public const string NatsukoAndSlaves = "1535124-ChildrenOfKenshi.mod";

    /// <summary>The Mutilator and his Mouths, who hold the squad above.</summary>
    public const string Mutilator = "1536039-ChildrenOfKenshi.mod";

    /// <summary>The ordinary squads of the Hollow Feast, three of them before the search and two beside the Mutilator's after it. Not of the story: their slaves are
    /// people like any other.</summary>
    public const string Mouths = "5007998-ChildrenOfKenshi.mod";

    /// <summary>The records of the two whom the quest is about.</summary>
    public const string Natsuko = "1535122-ChildrenOfKenshi.mod", Lana = "1536052-ChildrenOfKenshi.mod";

    public static IReadOnlyList<string> All { get; } = Array.AsReadOnly([NatsukoAndSlaves, Mutilator]);

    /// <param name="templateId"><c>Squad.TemplateId</c>; null for a character without a squad, who is in no story squad.</param>
    public static bool Has(string? templateId) => templateId is NatsukoAndSlaves or Mutilator;
}
