using System.Globalization;
using HarmonyLib;
using Meitou.Simulation;
using Meitou.Simulation.Factions;
using Meitou.Simulation.Population;

namespace MeitouChildrenOfKenshi;

/// <summary>
/// The mod's own people out there are not lost while nobody is near (V210 and V211 of
/// research/decisions-sitting-dismissed-loss-2026-12-25.md; answers 274 and 275; design/conception.md 3.13). Two things take them in
/// Meitou: a squad that leaves the loaded world is dropped where its map sector is full, and hostile squads out of the loaded world
/// fight each other, the loser vanishing whole. Against the first this sets the engine's own keep mark, <c>Platoon.Persistent</c>, on the
/// squads that hold somebody of <see cref="Listed"/>; against the second it answers the engine's question about each such fight. Both
/// are one setting, <c>ProtectThoseWhoLeft</c>. The mark is not saved for most squads, so it is set after every load and once a game day.
/// The daily pass is for other units too: they hang their looks on it with <see cref="OnPass"/>. One object for each world; the engine's
/// world is given by <c>CokSystem</c>.
/// </summary>
internal sealed class KeepOutside(CokWorld cok)
{
    private World? _world;

    // The day of the last pass, and whether the protection was on in the last step. Neither is saved: a load makes a pass of its own.
    private double? _passDay;
    private bool _on;

    private readonly List<(string Part, Action Look)> _looks = [];

    // For the lines that are written once. They steer no rule, so they are neither saved nor hashed.
    private readonly HashSet<long> _travelling = [];
    private bool _markTold, _fightTold;

    internal void Bind(World world) => _world = world;

    /// <summary>
    /// Whether this person is one the mod keeps, and why; null for everybody else. The list of V210, point 3, in this one place, for the
    /// keep mark and for the fights alike. It does not ask whether the person is the player's: whoever asks looks at people out there.
    /// </summary>
    internal string? Listed(long lasting)
    {
        Person? person = cok.People.Find(lasting);
        if (person is { Dead: true }) return null;

        // 3 a: a pregnant woman who left, until her child is born or lost (design/conception.md 3.13).
        if (cok.Women.GetValueOrDefault(lasting) is { Outside: true, Pregnancy: not null }) return "expecting";

        // 3 b: an infant, as long as it is one. 3 c: its mother and father meanwhile, whoever carries it at the moment, or the baby would lie
        // alone where she was dropped. Not those of an infant that has stayed with the player.
        cok.Children.TryGetValue(lasting, out Child? child);
        if (child is { Phase: Phase.Infant }) return "infant";
        if (HasInfantOutside(lasting)) return "parent";

        // 3 d: born in the player's families, at any age and whatever the age when it left (answer 122).
        if (person is not null && OfFamilies(person)) return "family";

        // 3 e: a former child without a parent on record (a recruited orphan, Natsuko), while it is a child. A child of the world that was only
        // met has a Child too (npc.md, Npc without Former) and is not on the list (V210, point 3).
        return child is { Npc: null or { Former: true } } ? "child" : null;
    }

    /// <summary>Whether somebody was born in the player's families: a father or a mother is on record (V210, point 3 d). It holds for good, whatever the age and with or
    /// without a <see cref="Child"/>, so it also says who is looked for when gone (<see cref="NpcChildren.Prune"/>; V221, point 4).</summary>
    internal static bool OfFamilies(Person person) => person is { Father: not null } or { Mother: not null };

    private bool HasInfantOutside(long parent)
    {
        foreach (Person child in cok.People.ChildrenOf(PersonId.Of(parent)))
        {
            if (!child.Dead && child.Id.Lasting is long lasting && cok.Children.TryGetValue(lasting, out Child? its) && its.Phase == Phase.Infant && !cok.People.WithPlayer(child.Id)) return true;
        }

        return false;
    }

    /// <summary>A look other units take once a game day and after every load, behind the marks, also while the protection is off (V210,
    /// point 6: who is gone for good). Each has its own catch.</summary>
    /// <param name="part">Its name in the line of a look that threw.</param>
    internal void OnPass(string part, Action look) => _looks.Add((part, look));

    /// <summary>In <c>Ready</c>, before the engine's first step of the population: straight after a load every squad out there is stored
    /// and none has the mark.</summary>
    internal void Ready()
    {
        if (_world is not { } world) return;

        _on = cok.Settings.ProtectThoseWhoLeft;
        cok.Log($"keep: the rule for fights nobody sees is registered, protection {(_on ? "on" : "off")}");
        Pass(world);
    }

    /// <summary>Part of step 3, in every tick.</summary>
    internal void Step()
    {
        if (_world is not { } world) return;

        // Choice: switched on, the protection holds from the next step and does not wait for the daily pass. Switched off, no squad gets
        // the mark any more and the fights go as Meitou has them, at once; a mark that is set stays until the next load, because the mod
        // never takes one off: it cannot tell its own from the engine's (V210, point 2).
        bool on = cok.Settings.ProtectThoseWhoLeft, switchedOn = on && !_on;
        _on = on;

        // Set back, the clock would make the next pass late by as much.
        if (_passDay is not { } last || cok.Clock.Day - last is < 0 or >= 1) Pass(world);
        else if (switchedOn) Mark(world);
    }

    private void Pass(World world)
    {
        // First of all, so that a pass that throws is not made again in every tick.
        _passDay = cok.Clock.Day;
        if (_on) cok.Guard("keeping those who left", () => Mark(world));
        foreach ((string part, Action look) in _looks) cok.Guard(part, look);
    }

    /// <summary>
    /// The mark on every squad without a home town that holds somebody of the list. A town's own squad is kept by the engine whatever the
    /// settings and is left alone; for one that travels nothing is done but a line (V210, point 2).
    /// </summary>
    private void Mark(World world)
    {
        foreach (Platoon platoon in world.Platoons.All)
        {
            if (platoon.Persistent || platoon.Pinned || Holds(world, platoon) is not { } who) continue;

            if (platoon.Origin >= 0)
            {
                if (_travelling.Add(who)) cok.Log($"keep: {cok.NameOf(who)} is in a town's squad that travels and is not kept, squad {platoon.Id}");
                continue;
            }

            platoon.Persistent = true;
            if (_markTold) continue;

            _markTold = true;
            cok.Log($"first kept: {cok.NameOf(who)} ({Listed(who)}), squad {platoon.Id}");
        }
    }

    /// <summary>The first of the list in a squad, in the loaded world or out of it; null when it holds nobody. A pure read.</summary>
    private long? Holds(World world, Platoon platoon)
    {
        foreach (long member in Members(world, platoon))
        {
            if (Listed(member) is not null) return member;
        }

        return null;
    }

    /// <summary>The living members that have a lasting id and are not the player's. Out of the loaded world they stand in the save's record of
    /// the squad, or in what the engine stored of it; nobody without a lasting id is in any table of the mod.</summary>
    private static IEnumerable<long> Members(World world, Platoon platoon)
    {
        if (world.Squads.Find(platoon.SquadId) is { } squad)
        {
            foreach (CharacterId id in squad.Members)
            {
                if (world.Characters.TryResolveNext(id, out int slot) && world.Characters.Cold(slot) is { IsPlayer: false, LastingId.IsNone: false } cold)
                    yield return Ids.Of(cold.LastingId);
            }
        }

        foreach (StoredMember member in platoon.Stored?.Members ?? [])
        {
            if (!member.Cold.LastingId.IsNone) yield return Ids.Of(member.Cold.LastingId);
        }

        foreach (Meitou.Simulation.Saving.SavedMember member in platoon.Saved?.Members ?? [])
        {
            // No id for one that left this squad, or that is in the world.
            LastingId id = member.Dead ? LastingId.None : world.LastingIds.IdOf(member);
            if (!id.IsNone) yield return Ids.Of(id);
        }
    }

    /// <summary>
    /// The engine asks about two hostile squads out of the loaded world that are about to fight. No fight when either holds somebody of the
    /// list: each of the two looks for a fight in its own turn, so the same pair comes both ways round. Whoever shares such a squad is out
    /// of the fight with them. It changes nothing in the world, or the engine would switch it off.
    /// </summary>
    internal OffscreenFightVerdict Judge(World world, Platoon first, Platoon second)
    {
        if (!cok.ReadyTold || cok.Suspended is not null || !cok.Settings.ProtectThoseWhoLeft) return OffscreenFightVerdict.Fight;
        if ((Holds(world, first) ?? Holds(world, second)) is not { } who) return OffscreenFightVerdict.Fight;

        if (!_fightTold)
        {
            _fightTold = true;
            cok.Log($"first fight nobody sees left out: {cok.NameOf(who)} ({Listed(who)}), squads {first.Id} and {second.Id}");
        }

        return OffscreenFightVerdict.Skip;
    }

    /// <summary>What steers the next step and is not in the save.</summary>
    internal void AddTo(ref StateHasher hasher)
    {
        hasher.Add(_passDay ?? -1);
        hasher.Add(_on);
    }

    // ---- what cok-keep shows ----

    /// <summary>The line about the whole.</summary>
    internal string Summary() => string.Create(CultureInfo.InvariantCulture,
        $"keep protection={(cok.Settings.ProtectThoseWhoLeft ? "on" : "off")} pass={_passDay?.ToString("F3", CultureInfo.InvariantCulture) ?? "-"} listed={Away().Count()}");

    /// <summary>Everybody of the list who is not with the player, by lasting id.</summary>
    internal IEnumerable<long> Away() => cok.People.Table.Values.Select(static person => person.Id.Lasting).OfType<long>().Concat(cok.Children.Keys)
        .Distinct().Order().Where(lasting => Listed(lasting) is not null && !cok.People.WithPlayer(PersonId.Of(lasting)));

    /// <summary>The persons of a name, also those who are not the player's any more and not in the loaded world.</summary>
    internal IEnumerable<long> Named(string name) =>
        cok.People.Table.Values.Where(person => cok.People.NameOf(person) == name).Select(static person => person.Id.Lasting).OfType<long>();

    /// <summary>
    /// One person's line: whether it is on the list, where it is, and its squad out there. <c>room</c> is whether the map sector the squad
    /// stands in would keep one more squad that has no mark.
    /// </summary>
    internal string Line(long lasting)
    {
        string about = $"keep #{unchecked((ulong)lasting)} '{cok.NameOf(lasting)}' listed={Listed(lasting) ?? "no"}";
        if (_world is not { } world) return about;

        bool here = !world.LastingIds.Find(Ids.To(lasting)).IsNone;
        if (cok.People.WithPlayer(PersonId.Of(lasting))) return about + " place=player";

        Platoon? platoon = null;
        foreach (Platoon one in world.Platoons.All)
        {
            if (!Members(world, one).Contains(lasting)) continue;

            platoon = one;
            break;
        }

        string place = here ? "world" : platoon is not null ? "stored" : "nowhere";
        if (platoon is null) return $"{about} place={place} squad=none";

        string town = platoon.Origin < 0 ? "no" : platoon.Pinned ? "own" : "travels";
        return string.Create(CultureInfo.InvariantCulture,
            $"{about} place={place} squad={platoon.Id} town={town} mark={(platoon.Persistent ? "yes" : "no")} room={Room(world, platoon)} at={platoon.Position.X:F0},{platoon.Position.Y:F0}");
    }

    /// <summary>The engine's own answer, by reflection because it is private: for this command alone, no rule reads it.</summary>
    private static string Room(World world, Platoon platoon)
    {
        if (world.SystemOf<PopulationSystem>() is not { } population) return "?";

        try
        {
            object? sector = AccessTools.Method(typeof(PopulationSystem), "SectorOf", [typeof(Platoon)])?.Invoke(population, [platoon]);
            if (sector is not int at) return "?";
            if (at < 0) return "none";

            return AccessTools.Method(typeof(PopulationSystem), "SectorKeepsAnother", [typeof(World), typeof(int)])?.Invoke(population, [world, at])
                is bool room ? (room ? "yes" : "no") : "?";
        }
        catch (System.Reflection.TargetInvocationException)
        {
            return "?";
        }
    }
}
