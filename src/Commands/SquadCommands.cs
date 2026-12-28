using System.Globalization;
using Meitou.Simulation;
using Meitou.Simulation.Factions;
using Meitou.Simulation.Population;

namespace MeitouChildrenOfKenshi;

/// <summary>A squad as <c>cok-squad</c> shows it.</summary>
/// <param name="Leader">The leader's name; null for none.</param>
/// <param name="Limits">The limits of a player's faction; null for a squad of another one, which has none of them.</param>
/// <param name="Members">In the squad's order. A name is null for one that is not in the world.</param>
internal sealed record SquadFacts(string Name, string? Leader, SquadLimits? Limits, IReadOnlyList<(string? Name, string Role)> Members);

/// <summary>How many members, led squads and counted characters a player's faction may have, and how many of the last two it has.</summary>
internal readonly record struct SquadLimits(int SizeCap, int Squads, int SquadsCap, int Heads, int HeadsCap);

/// <summary>What <c>cok-squad</c> asks of the engine's world.</summary>
internal interface ISquadWorld
{
    /// <summary>The squad of a character; null for one in none.</summary>
    SquadFacts? SquadOf(CharacterId id);
}

/// <summary>
/// <c>cok-squad</c> (design/tests.md 3.2): the squad of a character with the limits a birth and a joining ask about
/// (design/_consistency.md 11.12), and its members in order. It changes nothing and is never locked.
/// </summary>
internal static class SquadCommands
{
    internal static void Add(CommandTable table) =>
        table.Add(new CommandSpec("cok-squad", "cok-squad <who>", "the squad of a character: its size, leader and limits, and each member with its role",
            CommandClass.R, Squad));

    private static void Squad(CommandCall call)
    {
        if (call.Count > 1) call.Fail("usage: " + call.Spec?.Usage);
        CommandTarget who = call.Who(0);
        if (who.Id.IsNone) call.Fail($"{who.Label} is not in the world");
        ISquadWorld engine = call.World.SquadEngine ?? throw new CommandError(CommandTable.NotReadyError);
        if (engine.SquadOf(who.Id) is not { } squad) throw new CommandError($"{who.Name} is in no squad");

        // Choice: "-" for what a squad of no player's faction does not have.
        string Of(Func<SquadLimits, string> text) => squad.Limits is { } limits ? text(limits) : "-";
        call.Line(string.Create(CultureInfo.InvariantCulture, $"squad \"{Text(squad.Name)}\" size={squad.Members.Count} cap={Of(static l => Number(l.SizeCap))} leader={Text(squad.Leader)} ")
            + $"squads={Of(static l => Number(l.Squads))} of {Of(static l => Number(l.SquadsCap))} heads={Of(static l => Number(l.Heads))} of {Of(static l => Number(l.HeadsCap))}");

        // Choice: counted from 1, as selected:<n> is.
        for (int i = 0; i < squad.Members.Count; i++) call.Line($"member {Number(i + 1)} {Text(squad.Members[i].Name)} role={squad.Members[i].Role}");
    }

    private static string Number(int number) => number.ToString(CultureInfo.InvariantCulture);

    private static string Text(string? text) => string.IsNullOrEmpty(text) ? "-" : text.ReplaceLineEndings(" ");
}

/// <summary>The engine's side of <see cref="ISquadWorld"/>.</summary>
/// <param name="current">The world of the call that is running; null before the first.</param>
internal sealed class SquadWorld(Func<World?> current, PopulationData? data) : ISquadWorld
{
    public SquadFacts? SquadOf(CharacterId id)
    {
        if (current() is not { } world || Cold(world, id) is not { } cold || world.Squads.Find(cold.SquadId) is not { } squad) return null;

        SquadLimits? limits = null;
        if (data is not null && world.Players.Of(squad.Faction) is { } faction)
        {
            // The very calls of the engine's own tests before it recruits, so the numbers are those that decide.
            limits = new SquadLimits(SquadManagement.SquadSizeCap(world, data.Bodies.MaxSquadSize),
                SquadManagement.LedSquads(world, faction).Count, SquadManagement.MaxSquadsCap(world, data.Bodies.MaxSquads),
                SquadManagement.CappedHeads(world, faction), SquadManagement.HeadCap(world, faction, data.Bodies.MaxFactionSize));
        }

        var members = new List<(string?, string)>();
        foreach (CharacterId member in squad.Members)
        {
            CharacterCold? one = Cold(world, member);
            members.Add((one?.Name, one is null ? "-" : Role(one.Role)));
        }

        return new SquadFacts(squad.Name, Cold(world, squad.Leader)?.Name, limits, members);
    }

    /// <summary>The engine's own name of a role (<c>Leader</c>, <c>Squad1</c>, <c>Squad2</c>, <c>Slave</c>), or its number when it has none.
    /// Choice: the design writes <c>role=&lt;role&gt;</c> and not how a role is written.</summary>
    internal static string Role(int role) => ((SquadRole)role).ToString();

    private static CharacterCold? Cold(World world, CharacterId id) =>
        !id.IsNone && world.Characters.TryResolveNext(id, out int slot) ? world.Characters.Cold(slot) : null;
}
