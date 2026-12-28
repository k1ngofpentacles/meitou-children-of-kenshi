using Meitou.Simulation;
using Meitou.Simulation.Bodies;

namespace MeitouChildrenOfKenshi;

/// <summary>
/// One character as growth reads it, at the moment it is asked (design/growth.md 3.2, 3.5, 3.8). The stats and the body parts are
/// the engine's own objects: the ramps change them.
/// </summary>
/// <param name="Lasting">Read, never given here. Null: the character was never given a lasting id.</param>
/// <param name="Dead">The tick of its death is set, or its medical state says dead, which the engine sets a tick earlier at most.</param>
/// <param name="Humanoid">No animal, a race, and a look that is not an animal's (row R1).</param>
/// <param name="Player"><c>cold.IsPlayer</c> (row R2).</param>
/// <param name="InCreation">Its faction is still in the new-game creation (row R3).</param>
/// <param name="RaceId">The string id of the race record it has now; empty without a race.</param>
/// <param name="TemplateId"><c>cold.RecordId</c>.</param>
/// <param name="Look">The numbers of its look record; null without a record. Only read.</param>
/// <param name="Head">The look record's <c>head</c>; null without one.</param>
/// <param name="Stats">Null: it has none, and the stat ramp is skipped.</param>
/// <param name="Parts">Null: it has no medical state, and the limb ramp is skipped.</param>
/// <param name="Robotic">Whether a part is robotic for its race (<c>HealthPart.IsRobotic</c>).</param>
public readonly record struct GrowthBody(
    CharacterId Id, long? Lasting, string Name, bool Dead, bool Humanoid, bool Player, bool InCreation, string RaceId, string TemplateId,
    bool Female, IReadOnlyDictionary<string, float>? Look, string? Head, CharacterStats? Stats, IReadOnlyList<HealthPart>? Parts,
    Func<HealthPart, bool> Robotic);

/// <summary>
/// What growth asks of the engine's world. <c>CokSystem</c> answers from the world it was handed; the offline program answers from a
/// list. Asked only in the serial phases of the mod's system and in <c>Ready</c>.
/// </summary>
public interface IGrowthWorld
{
    /// <summary>The world's tick, for the ten ticks after a join (row R2c) and the slow sweep.</summary>
    long Tick { get; }

    /// <summary>The character as it is now; null when the id names nobody in the world.</summary>
    GrowthBody? Body(CharacterId id);

    /// <summary>The character in the world with this lasting id; none when it is not loaded.</summary>
    CharacterId Find(long lasting);

    /// <summary>The character's lasting id, given here if it has none: making a <see cref="Child"/> gives it (3.2).</summary>
    long Lasting(CharacterId id);

    /// <summary>Adds the characters of a player's faction that are in the world, in slot order.</summary>
    void PlayerCharacters(List<CharacterId> into);

    /// <summary>What the character would pass on if it were read as a parent now (<see cref="ParentValues.Read"/>), for a family link. Null
    /// for one that is not in the world or has no look record.</summary>
    ParentValues? Parent(CharacterId id);

    // ---- the race change (3.7) ----

    /// <summary>Whether the game's data has a record of type race under this id.</summary>
    bool IsRace(string raceId);

    /// <summary>The character's look record now, for the hand-over (design/look.md 3.7): the engine's race command makes a new record
    /// and leaves this one as it was. Null without a record.</summary>
    Meitou.Data.Fcs.FcsRecord? LookRecord(CharacterId id);

    /// <summary>Whether the character record with this id names a body file (its <c>body</c> path). The record decides, also when
    /// the file is missing (design/childhood.md 4.9, step 4).</summary>
    bool HasBodyFile(string templateId);

    /// <summary>The blood it has and the most it can hold; null without a medical state or stats.</summary>
    (double Blood, double Capacity)? Blood(CharacterId id);

    void SetBlood(CharacterId id, double blood);

    /// <summary>Orders the engine's own race change for the next tick (<c>World.Defer</c>, never a queued command: such a command
    /// could be taken in a pause and drawn with the clamped look for the whole pause).</summary>
    void OrderRace(CharacterId id, string raceId);

    /// <summary>Whether the race's list of heads for this sex names the head, whatever its weight.</summary>
    bool RaceListsHead(string raceId, bool female, string head);

    /// <summary>The heads the engine would pick from for this character in that race, with their weights, in list order.</summary>
    IReadOnlyList<(string Head, double Weight)> HeadOptions(CharacterId id, string raceId);

    // ---- the hair of a freed child (3.10) ----

    /// <summary>Its head is shaven (<c>CharacterCold.Shaved</c>), which is also what cuts a Shek's horns.</summary>
    bool Shaven(CharacterId id);

    /// <summary>The character record with this id makes a shaven character: a Reaver Whelp, one of the Band of Bones.</summary>
    bool ShavenByRecord(string templateId);

    /// <summary>Orders for the next tick what the game's own editor orders when it opens on the character: the shave is gone and the look
    /// is built again from the same record.</summary>
    void OrderHair(CharacterId id);

    // ---- the slave state (3.10; cok-slave, design/conception.md 7.1) ----

    /// <summary>The slave state (0 free, 1 slave, 2 escaped, 3 former slave), the name of the character that owns it, and the game
    /// hours of its stamp; null when the id names nobody.</summary>
    (int State, string? Owner, double? Since)? Slave(CharacterId id);

    /// <summary>Sets the state. With an owner it also makes that character the owner and stamps the present hour. False when the
    /// id names nobody.</summary>
    bool SetSlave(CharacterId id, int state, CharacterId owner);

    // ---- cok-limb (design/tests.md 3.4): one body part changed by the engine's own means. Each returns the reason it could not
    // act, or null. The part is an index into the parts of Body. ----

    /// <summary>Orders the engine's own cut of this much damage on the part, for the next tick, with everything a blow's events do.</summary>
    string? WoundPart(CharacterId id, int part, double damage);

    /// <summary>Cuts an arm or a leg off, at once, leaving a stump.</summary>
    string? CutLimb(CharacterId id, int part);

    /// <summary>Fits the prosthetic with this item id on the stump, at once.</summary>
    string? FitLimb(CharacterId id, int part, string item);
}
