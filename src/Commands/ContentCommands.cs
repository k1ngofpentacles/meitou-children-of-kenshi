using System.Globalization;
using System.Numerics;
using Meitou.Simulation;

namespace MeitouChildrenOfKenshi;

/// <summary>
/// The commands of the quest and the spawns (design/content.md 11.1; design/tests.md 3.9; the print formats of
/// spec/content-engine.md 15). They name a character by its record, because the quest's people belong to other factions. Five show
/// something and are never locked. The six for tests are locked until <c>cok-test on</c>; <c>cok-select</c> acts at once, and the
/// other five are carried out in step 3b, which runs in a suspended world too.
/// </summary>
internal static class ContentCommands
{
    private const string Cok = "-ChildrenOfKenshi.mod";

    /// <summary>The data file whose squads <c>cok-census</c> looks at: this mod's own, into which the originals' records are merged.</summary>
    private const string OwnFile = "MeitouChildrenOfKenshi.mod";

    // The world states of spec/content-engine.md 1. A flag with a world state of its own is read through it, as the dialogue reads it.
    private const string Search = "5007992" + Cok, Found = "5007929" + Cok, AntiSlavers = "5008118" + Cok, Flotsam = "5008142" + Cok,
        ParentAlive = "5008035" + Cok, NatsukoAlive = "5008199" + Cok, LanaAlive = "5008198" + Cok, MutilatorAlive = "5007791" + Cok,
        HollowFeastEnemy = "5009796" + Cok;

    // The three "Delivered" flags have one world state together, so each is read by that state's own test, the relation of its faction.
    private const string NatsukoDelivered = "5008135" + Cok, ParentDelivered = "5008136" + Cok, LanaDelivered = "5008197" + Cok;

    internal static void Add(CommandTable table)
    {
        table.Add(new CommandSpec("cok-quest", "cok-quest", "the state of the quest of Natsuko: its seven flags, who is alive, and which Old Wreckage stands",
            CommandClass.R, Quest));
        table.Add(new CommandSpec("cok-who", "cok-who <record>",
            "every living character of a record in the loaded world: faction, squad, slave state, lost limbs, contract, place", CommandClass.R, Who));
        table.Add(new CommandSpec("cok-has", "cok-has <item>", "how many of an item your characters carry, by the item's record", CommandClass.R, Has));
        table.Add(new CommandSpec("cok-census", "cok-census",
            "holds every loaded squad of Children of Kenshi against its template: how many squads and children, and each squad with too many or too few",
            CommandClass.R, Census));
        table.Add(new CommandSpec("cok-handover", "cok-handover", "the family members on their way to a recruiter's faction, and those who have arrived",
            CommandClass.R, HandOvers));

        table.Add(new CommandSpec("cok-select", "cok-select <record|name>", "selects your character of a record, or of a name", CommandClass.T, Select));

        // Choice: the camera is not moved, though spec/content-engine.md 15 says "and centres the camera there": the engine gives a mod no
        // way to place it (a camera modifier lasts one frame). A scenario that takes a picture gives the game's own "camera focus".
        Noted(table, "cok-tp", "<record>", "puts the selected character beside the nearest living character of a record", 1, static call =>
        {
            (CharacterId selected, ContentPerson nearest) = Nearest(call, playersToo: true);
            if (Engine(call).PutBeside(selected, nearest.Id) is { } reason) call.Fail(reason);
        });
        Noted(table, "cok-talk", "<record>", "orders the selected character to talk to the nearest living character of a record", 1, static call =>
        {
            // The engine passes over a talk order to a character of the player's without a word, so such a one is not looked at.
            (CharacterId selected, ContentPerson nearest) = Nearest(call, playersToo: false);
            Engine(call).Talk(selected, nearest.Id);
        });
        // The third word is for a line that the engine would draw among equals: the Parent has "I'm free" twice, of the quest and of the
        // game's "base slave" package, which the Parent's package takes in.
        Noted(table, "cok-say", "<record> <event> [<dialogue>]",
            "fires a dialogue event, by its number, at the nearest living character of a record, with the selected character as the partner; with a "
            + "dialogue's id it is that one", 2, static call =>
        {
            int number = EventNumber(call);
            string? dialogue = call.Count > 2 ? call.Word(2) : null;
            (CharacterId selected, ContentPerson nearest) = Nearest(call, playersToo: true);
            Engine(call).Say(nearest.Id, selected, number, dialogue);
        });
        Noted(table, "cok-kill", "<record>", "kills every living character of a record in the loaded world", 1, static call =>
        {
            foreach (ContentPerson one in SomeLiving(call, Engine(call).Living(call.Word(0)))) Engine(call).Kill(one.Id);
        });
        Noted(table, "cok-lead", "<record>", "makes your character of a record the leader of its squad", 1, static call =>
        {
            if (Engine(call).Lead(Own(call).Id) is { } reason) call.Fail(reason);
        });
    }

    private static void Noted(CommandTable table, string verb, string words, string help, int count, Action<CommandCall> run) =>
        table.Add(new CommandSpec(verb, $"{verb} {words}", help, CommandClass.T, run)
        {
            StepOf = static _ => CommandStep.Step3b,
            Check = call =>
            {
                Record(call);
                if (count < 2) return;

                EventNumber(call);
                if (call.Count > 2 && !Engine(call).IsDialogue(call.Word(2))) call.Fail($"no dialogue '{call.Word(2)}'");
            },
        });

    private static IContentWorld Engine(CommandCall call) => call.World.ContentEngine ?? throw new CommandError(CommandTable.NotReadyError);

    /// <summary>The first word, which has to be a character's record.
    /// Choice: an id the data has no character of is an error and not "none here", because a slip in a scenario would otherwise
    /// pass for an empty place.</summary>
    private static string Record(CommandCall call)
    {
        string record = call.Word(0);
        return Engine(call).IsCharacter(record) ? record : throw new CommandError($"no character record '{record}'");
    }

    private static int EventNumber(CommandCall call)
    {
        long number = call.Whole(1);
        return number is > 0 and <= int.MaxValue ? (int)number : throw new CommandError($"'{call.Word(1)}' is not a dialogue event");
    }

    private static IReadOnlyList<ContentPerson> SomeLiving(CommandCall call, IReadOnlyList<ContentPerson> living, string whose = "") =>
        living.Count > 0 ? living : throw new CommandError($"no living character of record {call.Word(0)}{whose}");

    /// <summary>The player's character of the record; the first in the engine's order when there are more.</summary>
    private static ContentPerson Own(CommandCall call) =>
        SomeLiving(call, [.. Engine(call).Living(call.Word(0)).Where(static one => one.Player)], " in your squads")[0];

    /// <summary>The first selected character, and the living one of the record nearest to it by straight distance, itself left out.</summary>
    private static (CharacterId Selected, ContentPerson Nearest) Nearest(CommandCall call, bool playersToo)
    {
        IContentWorld engine = Engine(call);
        if (call.Engine is not { Selected: [var selected, ..] } || engine.PlaceOf(selected) is not { } from) throw new CommandError("no character is selected");

        IReadOnlyList<ContentPerson> living = SomeLiving(call, [.. engine.Living(call.Word(0)).Where(one => one.Id != selected && (playersToo || !one.Player))],
            playersToo ? " beside the selected one" : " outside your squads");
        return (selected, living.MinBy(one => Vector3.DistanceSquared(one.Position, from))!);
    }

    private static string Bit(bool value) => value ? "1" : "0";

    // Choice: "-" for what the data does not have (no such world state, flag faction or town), so that it is not taken for "no".
    private static string Bit(bool? value) => value is bool known ? Bit(known) : "-";

    private static string Label(CharacterId id) => string.Create(CultureInfo.InvariantCulture, $"c:{id.Slot}.{id.Generation}");

    private static string Text(string? text) => string.IsNullOrEmpty(text) ? "-" : text.ReplaceLineEndings(" ");

    private static void Quest(CommandCall call)
    {
        IContentWorld engine = Engine(call);
        bool?[] delivered = [engine.Allied(NatsukoDelivered), engine.Allied(ParentDelivered), engine.Allied(LanaDelivered)];
        (bool placed, string? version) = engine.Town(QuestLog.Wreckage);
        string State(string id) => Bit(engine.Holds(id));

        call.Line($"cok-quest: search={State(Search)} found={State(Found)} asRecruit={State(AntiSlavers)} fnRecruit={State(Flotsam)} "
            + $"delivered={delivered.Count(static one => one == true)}/3 natsukoD={Bit(delivered[0])} parentD={Bit(delivered[1])} lanaD={Bit(delivered[2])} "
            + $"parentAlive={State(ParentAlive)} natsukoAlive={State(NatsukoAlive)} lanaAlive={State(LanaAlive)} mutilatorAlive={State(MutilatorAlive)} "
            + $"hfEnemy={State(HollowFeastEnemy)} wreckage={(placed ? QuestLog.WreckageVersion(version) : "-")}");
    }

    /// <summary>One line for each, the count in every one of them, so that one pattern can ask for both; one line with n=0 for none.</summary>
    private static void Who(CommandCall call)
    {
        string record = Record(call);
        IReadOnlyList<ContentPerson> living = Engine(call).Living(record);
        if (living.Count == 0) call.Line($"cok-who: {record} n=0");
        foreach (ContentPerson one in living)
        {
            call.Line(string.Create(CultureInfo.InvariantCulture,
                $"cok-who: {record} n={living.Count} id={Label(one.Id)} name={Text(one.Name)} faction={Text(one.FactionId)} squadTemplate={Text(one.SquadTemplate)} "
                + $"player={Bit(one.Player)} leader={Bit(one.Leader)} slave={one.Slave} caged={Bit(one.Caged)} shackled={Bit(one.Shackled)} "
                + $"missing={Text(string.Join(',', one.Missing))} contract={Text(one.Contract)} pos={one.Position.X:F1},{one.Position.Z:F1} town={Text(one.Town)} "
                + $"squad={(one.Squad >= 0 ? one.Squad : "-")} indoors={Bit(one.Indoors)}"));
        }
    }

    private static void Has(CommandCall call)
    {
        string item = call.Word(0);
        if (!Engine(call).IsRecord(item)) throw new CommandError($"no item record '{item}'");

        call.Line(string.Create(CultureInfo.InvariantCulture, $"cok-has: {item} n={Engine(call).Carried(item)}"));
    }

    private static void Census(CommandCall call)
    {
        IReadOnlyList<CensusSquad> squads = Engine(call).SquadsOf(OwnFile);
        var faults = new List<string>();
        foreach (CensusSquad squad in squads)
        {
            faults.AddRange(squad.Bounds.Faults([.. squad.Members.Select(static member => member.RecordId)], squad.Made).Select(fault => string.Create(
                CultureInfo.InvariantCulture, $"cok-census: violation squad={squad.Id} template={squad.TemplateId} '{Text(squad.TemplateName)}' made={squad.Made}: {fault}")));
        }

        int children = squads.Sum(squad => squad.Members.Count(member => member.RaceId is { } race && call.World.Races.ByChildRace(race) is not null));
        call.Line(string.Create(CultureInfo.InvariantCulture, $"cok-census: squads={squads.Count} children={children} violations={faults.Count}"));
        foreach (string fault in faults) call.Line(fault);
    }

    private static void HandOvers(CommandCall call)
    {
        QuestState quest = call.World.Quest;
        call.Line(string.Create(CultureInfo.InvariantCulture, $"cok-handover: pending={quest.Pending.Count} done={quest.Done.Count}"));

        // Choice: the entries that are not finished come first and are marked, with inSquad=0: nobody is in the recruiter's squad before
        // the transfer is finished (design/content.md 4.4, row 9).
        foreach (HandOver asked in quest.Pending) call.Line($"cok-handover: pending {asked.RecordId} faction={Text(asked.FactionId)} inSquad=0");
        foreach (HandOverDone done in quest.Done) call.Line($"cok-handover: done {done.RecordId} faction={Text(done.FactionId)} inSquad={Bit(done.InRecruiterSquad)}");
    }

    private static void Select(CommandCall call)
    {
        CharacterId id;
        string? name;

        // Choice: the name of somebody in your squads is taken too, where design/tests.md 2.3 has the record alone. Two children of one
        // template have one record, and the engine's number of a character can be another in the next run of the same test (c:101.0, then
        // c:111.0, both on 0.51.0), so a test that dresses one of two children can only name it.
        if (!Engine(call).IsCharacter(call.Word(0)) && call.Engine?.PlayerNamed(call.Word(0)) is { Count: > 0 })
        {
            CommandTarget named = call.Who(0);
            (id, name) = (named.Id, named.Name);
        }
        else
        {
            Record(call);
            ContentPerson own = Own(call);
            (id, name) = (own.Id, own.Name);
        }

        Engine(call).Select(id);
        call.Line($"cok-select: {call.Word(0)} id={Label(id)} name={Text(name)}");
    }
}
