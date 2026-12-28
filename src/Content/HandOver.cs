using System.Numerics;
using HarmonyLib;
using Meitou.Modding;
using Meitou.Simulation;
using Meitou.Simulation.Dialogue;
using Meitou.Simulation.Factions;
using Meitou.Simulation.Locks;
using Meitou.Simulation.Population;

namespace MeitouChildrenOfKenshi;

/// <summary>
/// The two effect codes of the quest's dialogue lines (design/content.md 4.2). A handler runs inside the dialogue system's step, so
/// it only records in <c>CokWorld.Quest</c>; <see cref="HandOverStep"/> moves people, in the serial step of the mod.
/// </summary>
internal static class QuestEffects
{
    /// <summary>On the recruiter's two take-in lines (data fix F10), and on the twelve lines by which a family member agrees (F9).</summary>
    internal const int TakeInCode = 417001, HandOverCode = 417002;

    internal static void Register(ModContext context)
    {
        context.AddDialogueEffect(TakeInCode, TakeIn);
        context.AddDialogueEffect(HandOverCode, HandOver);
    }

    /// <summary>The recruiter asks for names: who asks, when, and whom.</summary>
    internal static void TakeIn(DialogueAct act) => Handle(act, TakeInCode, static (cok, act, cold) =>
    {
        cok.Quest.TakeInRecruiter = Ids.Of(act.World.LastingIds.GetOrGive(act.Speaker));
        cok.Quest.TakeInDay = cok.Clock.Day;

        // For the notice about a family member who leads the squad (design/content.md 4.7), which sets it back to 0.
        cok.Quest.AskedOf = Ids.Of(act.World.LastingIds.GetOrGive(act.Target));
        cok.Touch();
        QuestLog.TakeIn(cok, cold.RecordId);
    });

    /// <summary>A family member agrees to go.</summary>
    internal static void HandOver(DialogueAct act) => Handle(act, HandOverCode, static (cok, act, cold) =>
    {
        if (!cold.IsPlayer) return;

        // The crowd may be set off again before the first request is done.
        long who = Ids.Of(act.World.LastingIds.GetOrGive(act.Speaker));
        if (cok.Quest.Pending.Any(asked => asked.Who == who)) return;

        if (cok.HandOvers.RecruiterFor(act.World, act.Speaker, out string? why) is not var (recruiter, faction))
        {
            QuestLog.Dropped(cok, cold.RecordId, why!);
            return;
        }

        cok.Quest.Pending.Add(new HandOver { Who = who, RecordId = cold.RecordId, Recruiter = recruiter, FactionId = faction, AskedDay = cok.Clock.Day });
        cok.Touch();
        if (cok.Suspended is not null) QuestLog.NotSaved(cok, cold.RecordId);
    });

    /// <summary>What both share: this world's own state, found through the mod's one system and never kept; rest in a world that was
    /// never told ready (V117); and a catch, because a throw here would reach the engine's dialogue step.</summary>
    private static void Handle(DialogueAct act, int code, Action<CokWorld, DialogueAct, CharacterCold> record)
    {
        if (act.World.SystemOf<CokSystem>()?.Cok is not { } cok) return;

        if (!cok.ReadyTold)
        {
            QuestLog.EffectIgnored(cok, code);
            return;
        }

        cok.Guard("quest effect " + code, () =>
        {
            if (act.World.Characters.TryResolveNext(act.Speaker, out int slot) && act.World.Characters.Cold(slot) is { } cold) record(cok, act, cold);
        });
    }
}

/// <summary>
/// The transfer (design/content.md 4.4): moves a family member who agreed out of the player's faction into the recruiter's squad, by
/// the engine's own three operations: the squad screen's dismissal, <c>PopulationSystem.Defect</c>, and for a squad that came out
/// of a save the engine's own <c>Rejoin</c>. Part of step 3b, also while the mod is suspended. An entry holds no stage: each step
/// looks at what the character is now and does the next thing. One object for each world; the engine's world is given by
/// <c>CokSystem</c>. Everything of the engine is written through its own setters and calls (V32 of
/// research/decisions-meitou-0.45.0-2026-12-22.md). A member who carries its own baby takes it along, and the two get a squad of their own
/// (V141, V149; V205, point 1; design/childhood.md 4.12 e10).
/// </summary>
internal sealed class HandOverStep(CokWorld cok)
{
    private const string Cok = "-ChildrenOfKenshi.mod";

    /// <summary>The two recruiters: the record, the faction taken from the record and not from what the recruiter is in now, the flag
    /// faction that says this one wants to recruit, and the place, for the log.
    /// Choice: the place is a fixed English name, so that the line is the same in every language of the game, as the flag lines
    /// are; design/content.md 11.2 says only "town".</summary>
    private static readonly (string Record, string Faction, string Flag, string Town)[] Recruiters =
    [
        ("5008073" + Cok, "58229-Dialogue.mod", "5008117" + Cok, "Spring"),
        ("5008144" + Cok, "49377-rebirth.mod", "5008141" + Cok, "Flotsam Village"),
    ];

    /// <summary>The three of the quest who can be handed over: Natsuko, Lana and the Parent (design/content.md, section 0).</summary>
    private static readonly string[] Family = ["1535122" + Cok, "1536052" + Cok, "1535814" + Cok];

    /// <summary>The recruiter asks again and again; the notice about a leader comes once in so many days.</summary>
    private const double HintAgainAfter = 1;

    /// <summary>How long a take-in line counts, in days: about four minutes of play.</summary>
    private const double TakeInHolds = 0.1;

    /// <summary>How far away a recruiter may stand who did not say the line.</summary>
    private const float RecruiterWithin = 500;

    /// <summary>20 seconds of play, in days: so long a conversation is let finish.</summary>
    private const double LinesHeard = 0.0077;

    private const int DismissEvery = 30, LookAfter = 60;

    private World? _world;
    private PopulationData? _data;

    // Who has been waited for aloud, since the game was started or loaded. Not saved: it steers a message and a log line only, and after a
    // load the reminder comes once more.
    private readonly HashSet<long> _told = [];

    // Whose dismissal was sent in the last step and is applied before the next one. Neither saved nor hashed: a save loses the deferred command
    // too, and the hash has the tick of it.
    private readonly HashSet<long> _sent = [];

    // Recruiters that came into the world, until the look for those handed over (4.5). It only writes a line and steers no rule, so
    // it is neither saved nor hashed.
    private readonly List<(CharacterId Recruiter, int Which, long Tick)> _arrived = [];

    internal void Bind(World world, PopulationData? data) => (_world, _data) = (world, data);

    // ---- the engine's private part (design/content.md 4.8) ----

    /// <summary>The name <c>cok-hook-fail</c> knows it by (design/tests.md 3.8).</summary>
    internal const string HookName = "rejoin";

    private delegate void RejoinCall(PopulationSystem population, World world, Squad squad, Squad parent, CharacterId id, CharacterCold cold);

    // Of the run of the game, not of a world: null until Install and where the engine has no such method.
    private static RejoinCall? _rejoin;

    /// <summary>Once, at the start of the game: looks <c>Rejoin</c> up, its parameter types checked by the lookup and its form by the
    /// delegate. Without it a saved squad gets a squad beside it, and the log says so.</summary>
    internal static void Install(CokHost host)
    {
        try
        {
            _rejoin = AccessTools.Method(typeof(PopulationSystem), "Rejoin",
                [typeof(World), typeof(Squad), typeof(Squad), typeof(CharacterId), typeof(CharacterCold)])?.CreateDelegate<RejoinCall>();
        }
        catch (ArgumentException)
        {
            _rejoin = null;
        }

        if (_rejoin is null) QuestLog.NoRejoin(host);
    }

    /// <summary><c>cok-hook-fail rejoin</c>: missing until the game is closed. No line when it was missing before, which the start has
    /// said.</summary>
    internal static void TreatAsMissing(CokHost host)
    {
        if (_rejoin is null) return;

        _rejoin = null;
        QuestLog.NoRejoin(host);
    }

    // ---- which recruiter (design/content.md 4.3) ----

    /// <summary>The recruiter's lasting id (0 when unknown) and the faction to join; null with the reason when the request is to be
    /// dropped.</summary>
    internal (long Recruiter, string Faction)? RecruiterFor(World world, CharacterId speaker, out string? why)
    {
        (long recruiter, int which) = Recruiter(world, speaker);
        why = which < 0 ? "no recruiter" : null;
        if (which < 0) return null;

        string faction = Recruiters[which].Faction;
        if (FactionIndex(faction) >= 0) return (recruiter, faction);

        why = "no faction " + faction;
        return null;
    }

    private (long Recruiter, int Which) Recruiter(World world, CharacterId speaker)
    {
        // Who said the line. A negative difference: the clock was set back.
        // Choice: someone of another record who said it (another mod's line with this effect) is passed over as if nobody had; the
        // design gives a faction for the two records only.
        CharacterTable table = world.Characters;
        CharacterId said = world.LastingIds.Find(Ids.To(cok.Quest.TakeInRecruiter));
        if (cok.Clock.Day - cok.Quest.TakeInDay is >= 0 and < TakeInHolds && !said.IsNone && table.Cold(said.Slot) is { } by && !IsDead(by)
            && WhichRecruiter(by.RecordId) is >= 0 and var saidBy)
            return (cok.Quest.TakeInRecruiter, saidBy);

        // The nearest living one.
        (int nearest, int nearestIs, float squared) = (-1, -1, RecruiterWithin * RecruiterWithin);
        Vector3 at = table.Next[speaker.Slot].Position;
        for (int slot = 0; slot < table.HighWater; slot++)
        {
            if (!table.Next[slot].Alive || table.Cold(slot) is not { } cold || WhichRecruiter(cold.RecordId) is not (>= 0 and var which) || IsDead(cold)) continue;

            float away = Vector3.DistanceSquared(at, table.Next[slot].Position);
            if (away > squared || (away == squared && nearest >= 0)) continue;

            (nearest, nearestIs, squared) = (slot, which, away);
        }

        if (nearest >= 0) return (Ids.Of(world.LastingIds.GetOrGive(table.IdOf(nearest))), nearestIs);

        // Nobody is there: the one whose "wants to recruit" flag is set, the Anti-Slavers first.
        return (0, _data is { } data ? Array.FindIndex(Recruiters, r => FactionIndex(r.Flag) is >= 0 and var flag
            && data.Relations.Get(flag, data.PlayerFactionOf(world)) >= QuestLog.SetFrom) : -1);
    }

    private static int WhichRecruiter(string record)
    {
        for (int i = 0; i < Recruiters.Length; i++)
        {
            if (Recruiters[i].Record == record) return i;
        }

        return -1;
    }

    private int FactionIndex(string id) => _data?.FactionIndex(id) ?? -1;

    private static bool IsDead(CharacterCold cold) => cold.DiedTick >= 0 || cold.Medical?.Dead == true;

    // ---- the step ----

    /// <summary>Whether this member's dismissal is sent and not applied yet: it is the player's for the rest of this tick, and in the frames of a
    /// pause.</summary>
    internal bool OnItsWay(long who) => _sent.Contains(who);

    /// <summary>Once in each serial step.</summary>
    internal void Run()
    {
        _sent.Clear();
        if (_world is { } asking && cok.Quest.AskedOf != 0) cok.Guard("the notice about a leader", () => LeaderHint(asking));
        if (_world is not { } world || (cok.Quest.Pending.Count == 0 && _arrived.Count == 0) || world.SystemOf<PopulationSystem>() is not { } population) return;

        // In the order asked; a copy, because a finished entry leaves the list. Each has its own catch, so that one that throws does
        // not hold up the others.
        foreach (HandOver asked in cok.Quest.Pending.ToArray()) cok.Guard("a hand-over", () => Advance(world, population, asked));
        if (_arrived.Count > 0) LookForThem(world);
    }

    /// <summary>
    /// The notice of design/content.md 4.7 (answer 104, "As the original, with hint"): the recruiter asked, and a member of the family leads
    /// the squad of the one it spoke to. The original cannot take in a leader, and the mod never changes who leads; it only says so.
    /// </summary>
    private void LeaderHint(World world)
    {
        long askedOf = cok.Quest.AskedOf;
        cok.Quest.AskedOf = 0;

        // 1
        CharacterTable table = world.Characters;
        CharacterId asked = world.LastingIds.Find(Ids.To(askedOf));
        if (asked.IsNone || table.Cold(asked.Slot) is not { IsPlayer: true } cold || world.Squads.Find(cold.SquadId) is not { } squad) return;

        // 2. Whoever leads, not the Parent alone: Natsuko or Lana in first place are held back in the same way.
        CharacterId id = squad.Leader;
        if (!table.TryResolveNext(id, out int slot) || table.Cold(slot) is not { } leader || IsDead(leader) || !Family.Contains(leader.RecordId)) return;

        // 3. A negative difference: the clock was set back.
        long who = Ids.Of(world.LastingIds.GetOrGive(id));
        if (cok.Quest.HintLeader == who && cok.Clock.Day - cok.Quest.HintDay is >= 0 and < HintAgainAfter) return;

        // 4
        cok.Notice(NoticeKind.Story, Notices.LeaderHint, leader.Name);
        (cok.Quest.HintLeader, cok.Quest.HintDay) = (who, cok.Clock.Day);
        QuestLog.Hint(cok, leader.RecordId);
    }

    /// <summary>One entry: the first row of the table of design/content.md 4.4 that matches.</summary>
    private void Advance(World world, PopulationSystem population, HandOver asked)
    {
        if (cok.Clock.Day < asked.AskedDay)
        {
            // The clock was set back.
            asked.AskedDay = cok.Clock.Day;
            cok.Touch();
        }

        double age = cok.Clock.Day - asked.AskedDay;
        CharacterId id = world.LastingIds.Find(Ids.To(asked.Who));

        // 1 and 2
        if (id.IsNone || world.Characters.Cold(id.Slot) is not { } cold)
        {
            if (world.Uniques.StateOf(asked.RecordId) == UniqueState.Dead) Drop(asked, "dead");
            return;
        }

        if (IsDead(cold))
        {
            Drop(asked, "dead");
            return;
        }

        // Choice: a faction that is gone (the save was made with other mods) drops the entry here as it does when it is asked for; the
        // design names the case for the request only (4.3).
        int faction = FactionIndex(asked.FactionId);
        if (faction < 0)
        {
            Drop(asked, "no faction " + asked.FactionId);
            return;
        }

        // 3: its lines are heard to the end. 4: held by someone or something, an NPC in the middle of the transfer too.
        (string Log, string? Notice)? wait = cold.IsPlayer && age < LinesHeard && world.SystemOf<DialogueSystem>()?.IsInConversation(id) == true ? ("in a conversation", null)
            : !cold.CarriedBy.IsNone ? ("carried", Notices.WaitsCarried)
            : cold.InSomething == HeldState.Bed ? ("in a bed", Notices.WaitsInBed)
            : cold.InSomething != HeldState.None ? ("locked up", Notices.WaitsLockedUp)
            : null;

        if (wait is null && !cold.IsPlayer)
        {
            Join(world, population, asked, id, cold, faction);
            return;
        }

        if (wait is null && !cok.Carry.OthersStay(id, cold.Faction, out _))
        {
            // 5. The mod's own count: the game takes an infant for somebody, and it is nobody who could be left alone (V141, point 3).
            Remove(asked);
            cok.Notice(NoticeKind.Story, Notices.Stays, cold.Name);
            QuestLog.Refused(cok, asked.RecordId, "last character");
            return;
        }

        // 6
        if (wait is null)
        {
            Dismiss(world, asked, id, cold);
            return;
        }

        // Answer 244 ("Tell me, keep waiting"): it waits without end, and says once who it is and what holds them. Until then a day ended it.
        // Choice: not before the lines' 20 seconds are over, so that somebody who is put down or gets up at once goes without a message. One
        // who is no longer the player's waits without a word.
        if (!cold.IsPlayer || age < LinesHeard || !_told.Add(asked.Who)) return;

        QuestLog.Waits(cok, asked.RecordId, wait.Value.Log);
        if (wait.Value.Notice is { } text) cok.Notice(NoticeKind.Story, text, cold.Name);
    }

    /// <summary>Row 6. Nothing but the unlocking when a dismissal was sent a moment ago.</summary>
    private void Dismiss(World world, HandOver asked, CharacterId id, CharacterCold cold)
    {
        // Defect refuses a slave; the call breaks the shackles' lock too.
        if (cold.SlaveState != 0 || LockSystem.WornShackles(cold) is not null) FixtureRegistry.FreeSlave(world, id.Slot, cold);
        if (asked.LastCommandTick >= 0 && world.Tick - asked.LastCommandTick < DismissEvery) return;

        // The order taker, which sees to the infant of somebody the player dismisses, never sees a deferred command. An infant that goes along
        // leaves first; any other lies at the member's feet from here on.
        CharacterId infant = cok.Carry.PartFrom(id.Slot, cold);
        if (!infant.IsNone) world.Defer(new DismissCommand(infant) { Tick = world.Tick + 1 });

        // Applied in the inputs of the next tick; step 3b of that same tick goes on with Join.
        world.Defer(new DismissCommand(id) { Tick = world.Tick + 1 });
        asked.LastCommandTick = world.Tick;
        _sent.Add(asked.Who);
    }

    /// <summary>Rows 7 to 9, for one who is an NPC already.</summary>
    private void Join(World world, PopulationSystem population, HandOver asked, CharacterId id, CharacterCold cold, int faction)
    {
        // A member who carries its own infant away gets a squad of its own, never the recruiter's: there the child would lose the line by which it
        // is asked back, and Rejoin would have to move an infant (V205, point 1).
        CharacterId infant = cok.Carry.OwnOutside(cold);
        Squad? recruiters = infant.IsNone ? RecruiterSquad(world, asked, faction) : null;
        if (cold.Faction != faction)
        {
            // 7. The recruiter's squad; where that is refused (it came out of a save) the squad beside it, which there is only when
            // Rejoin was missing for an earlier member; else a squad of its own.
            if (cold.SlaveState != 0) FixtureRegistry.FreeSlave(world, id.Slot, cold);
            int left = cold.SquadId;
            if (!(recruiters is not null && population.Defect(world, id, faction, recruiters.Id))
                && !(recruiters is not null && HandedOverTo(world, faction, inRecruiterSquad: false) is { } beside && population.Defect(world, id, faction, beside.Id))
                && !population.Defect(world, id, faction))
                return;

            ClearAway(world, left);
        }

        if (!infant.IsNone) Follow(world, population, infant, faction, cold.SquadId);

        if (recruiters is not null && cold.SquadId != recruiters.Id)
        {
            // 8
            if (world.Squads.Find(cold.SquadId) is not { } own) return;

            if (_rejoin is not null)
            {
                _rejoin(population, world, own, recruiters, id, cold);
                ClearAway(world, own.Id);
            }
            else
            {
                // The stopgap of 4.8: a squad beside the recruiter's, at the same home.
                own.HomeBuilding = recruiters.HomeBuilding;
                own.HomeCentre = recruiters.HomeCentre;
                own.HomeRadius = recruiters.HomeRadius;
            }
        }

        // 9
        cok.Quest.Pending.Remove(asked);
        cok.Quest.Done.Add(new HandOverDone
        {
            Who = asked.Who, RecordId = asked.RecordId, FactionId = asked.FactionId, Day = cok.Clock.Day,
            InRecruiterSquad = recruiters is not null && cold.SquadId == recruiters.Id,
        });
        cok.Touch();
        QuestLog.HandedOver(cok, asked.RecordId, asked.FactionId);
        cok.Events.RaiseHandedOver(asked.Who, asked.FactionId);
    }

    /// <summary>
    /// The infant follows its parent into the squad the parent got, by its own <c>Defect</c>, still on its arm.
    /// Choice: one that is a slave is freed first, as the member is in row 7; else the game refuses it. And where the game refuses that squad, one of
    /// its own in the same faction, so that the two are not of two factions; no text names either case.
    /// </summary>
    /// <param name="squad">-1: a squad of its own at once. A child that is born to a mother out there follows her in the same way
    /// (design/conception.md 3.13).</param>
    internal static void Follow(World world, PopulationSystem population, CharacterId infant, int faction, int squad)
    {
        if (world.Characters.Cold(infant.Slot) is not { } cold || cold.Faction == faction) return;

        if (cold.SlaveState != 0) FixtureRegistry.FreeSlave(world, infant.Slot, cold);
        int left = cold.SquadId;
        if (population.Defect(world, infant, faction, squad) || population.Defect(world, infant, faction)) ClearAway(world, left);
    }

    /// <summary>Row 8 for a child born out there: into its mother's squad, which is of its own faction already, also when that came out of a save.
    /// Without <c>Rejoin</c> it keeps the squad it has.</summary>
    internal static void IntoSquad(World world, PopulationSystem population, CharacterId id, CharacterCold cold, Squad squad)
    {
        if (_rejoin is null || world.Squads.Find(cold.SquadId) is not { } own) return;

        _rejoin(population, world, own, squad, id, cold);
        ClearAway(world, own.Id);
    }

    /// <summary>The recruiter's squad; when the recruiter does not live any more, the one that a family member handed over before is in.
    /// Choice: the second way also when the recruiter is unknown or out of the world; the design says "if the recruiter has
    /// died".</summary>
    private Squad? RecruiterSquad(World world, HandOver asked, int faction)
    {
        CharacterId recruiter = world.LastingIds.Find(Ids.To(asked.Recruiter));
        if (!recruiter.IsNone && world.Characters.Cold(recruiter.Slot) is { } cold && !IsDead(cold)) return SquadOf(world, asked.Recruiter, faction);

        return HandedOverTo(world, faction, inRecruiterSquad: true);
    }

    /// <summary>The squad of this faction that an earlier member of the family is in: the recruiter's, or without <c>Rejoin</c> the one
    /// beside it. Never that of a member who has gone with its child: it is the family's own.</summary>
    private Squad? HandedOverTo(World world, int faction, bool inRecruiterSquad)
    {
        foreach (HandOverDone done in cok.Quest.Done)
        {
            if (done.InRecruiterSquad == inRecruiterSquad && SquadOf(world, done.Who, faction) is { } squad && (inRecruiterSquad || !HoldsChildOf(world, squad, done.Who))) return squad;
        }

        return null;
    }

    private bool HoldsChildOf(World world, Squad squad, long parent) =>
        cok.People.ChildrenOf(PersonId.Of(parent)).Any(child => child.Id.Lasting is long lasting && squad.Members.Contains(world.LastingIds.Find(Ids.To(lasting))));

    private static Squad? SquadOf(World world, long lasting, int faction)
    {
        CharacterId id = world.LastingIds.Find(Ids.To(lasting));
        return !id.IsNone && world.Characters.Cold(id.Slot) is { } cold && world.Squads.Find(cold.SquadId) is { Dead: false } squad && squad.Faction == faction
            ? squad
            : null;
    }

    /// <summary>The engine leaves a squad standing that a defector was the last of. One with a platoon it takes away itself, and removing
    /// the squad alone would go behind its back.</summary>
    internal static void ClearAway(World world, int squad)
    {
        if (world.Squads.Find(squad) is { Members.Count: 0, PlatoonId: < 0 }) world.Squads.Remove(squad);
    }

    private void Drop(HandOver asked, string reason)
    {
        Remove(asked);
        QuestLog.Dropped(cok, asked.RecordId, reason);
    }

    private void Remove(HandOver asked)
    {
        cok.Quest.Pending.Remove(asked);
        _told.Remove(asked.Who);
        cok.Touch();
    }

    // ---- whether they are still there (design/content.md 4.5): a line for us, not a repair ----

    /// <summary>A character came into the world: a recruiter's squad is there again. From the loaded observer, which only queues.</summary>
    internal void Loaded(CharacterId id, string recordId, long tick)
    {
        if (WhichRecruiter(recordId) is >= 0 and var which) _arrived.Add((id, which, tick));
    }

    private void LookForThem(World world)
    {
        foreach ((CharacterId recruiter, int which, long tick) in _arrived.ToArray())
        {
            if (world.Tick - tick < LookAfter) continue;

            _arrived.Remove((recruiter, which, tick));

            // The town was left again in the meantime: then nobody of it is there.
            if (!world.Characters.TryResolveNext(recruiter, out _)) continue;

            foreach (HandOverDone done in cok.Quest.Done)
            {
                if (done.FactionId == Recruiters[which].Faction && world.Uniques.StateOf(done.RecordId) != UniqueState.Dead
                    && world.LastingIds.Find(Ids.To(done.Who)).IsNone)
                    QuestLog.NotFound(cok, done.RecordId, Recruiters[which].Town);
            }
        }
    }
}
