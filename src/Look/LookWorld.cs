using Meitou.Data.Characters;
using Meitou.Data.Fcs;
using Meitou.Simulation;

namespace MeitouChildrenOfKenshi;

/// <summary>
/// One character's look as the look area reads it, at the moment it is asked.
/// </summary>
/// <param name="Lasting">Read, never given here.</param>
/// <param name="Record">The live record object of the shown look (the loadout's, else the body's); null without one. Compared by
/// reference with <c>Child.Model.Record</c>; its numbers are only read.</param>
/// <param name="Side">The side entry of that record; null without one.</param>
/// <param name="OwnRecord">The record of the look its owner sees: without the hidden slots, and with the player's choice for the hair
/// under headgear; null when there is neither.</param>
/// <param name="Hidden">How many equipment slots are hidden.</param>
/// <param name="RaceId">The string id of the race it has now; empty without one.</param>
/// <param name="Hair">The hair the shown look was built with, also when a hat hides it; null without one.</param>
/// <param name="Dead">Its medical state says dead, or the tick of its death is set.</param>
internal readonly record struct LookBody(
    CharacterId Id, long? Lasting, string Name, bool Female, FcsRecord? Record, LookSide? Side, FcsRecord? OwnRecord, int Hidden,
    string RaceId, bool Dead, Meitou.Data.GameRecord? Head = null, Meitou.Data.GameRecord? Beard = null, Meitou.Data.GameRecord? Hair = null)
{
    /// <summary>The look that is shown; null when the character has none.</summary>
    internal Meitou.Data.Characters.CharacterAppearance? Shown { get; init; }

    /// <summary>The look its owner sees where they hid an equipment slot or chose the hair under a hat; null where they did not.</summary>
    internal Meitou.Data.Characters.CharacterAppearance? Own { get; init; }

    /// <summary>The names of what is painted on the body of the shown look (a shirt) and what hangs on its skeleton: worn things, hair, and what <see cref="InfantClothes"/>
    /// adds. Worked out when it is asked for, because a look is asked of the engine for every child in every step.</summary>
    internal IEnumerable<string> Parts => Shown is null ? [] : Shown.BodyLayers.Select(static layer => layer.Record.Name)
        .Union(Shown.Parts.Where(static part => part.Mode == Meitou.Data.Characters.AttachMode.SharedSkeleton).Select(static part => part.Record.Name));
}

/// <summary>
/// What the look area asks of the engine's world. <c>CokSystem</c> answers from the world it was handed; the offline program
/// answers from a list. Asked only in the serial phases of the mod's system and in <c>Ready</c>.
/// </summary>
internal interface ILookWorld
{
    /// <summary>The character's look now; null when the id names nobody in the world.</summary>
    LookBody? Look(CharacterId id);

    /// <summary>Adds every character that is loaded now, the player's and the world's. Gives nobody a lasting id.</summary>
    void Loaded(List<CharacterId> into);

    /// <summary>The head record of the game's data with this id; null when there is none.</summary>
    Meitou.Data.GameRecord? HeadRecord(string id);

    /// <summary>
    /// <c>LookWriter.Apply</c> (design/look.md 3.4): a copy of the record is edited, gets the side entry and is built into the
    /// character's look. Returns the record written, or null and the reason; nothing is changed then.
    /// </summary>
    FcsRecord? Write(CharacterId id, Action<FcsRecord> edit, LookSide side, out string? refused);

    /// <summary>Sets every layer of the character: one that draws gets its bulges and strength, any other is cleared (3.5).</summary>
    void SetLayers(CharacterId id, IReadOnlyList<LayerState> layers);

    /// <summary>Clears every child layer of the character.</summary>
    void ClearLayers(CharacterId id);

    /// <summary>Sets the pregnancy's layer, which the two above leave alone; a state that draws nothing clears it (3.9 C).</summary>
    void SetBelly(CharacterId id, LayerState belly);

    /// <summary>What the engine holds for the character now, one entry a layer in the order of <c>LookLayers</c>: how many
    /// bulges and which strength.</summary>
    IReadOnlyList<(int Bulges, float Strength)> LayersOf(CharacterId id);

    /// <summary>The character editor's lower limit of a slider for a race and sex; null when the race or the row is not known.</summary>
    double? SliderMinimum(string raceId, bool female, string slider);

    /// <summary>Orders the engine's own edit of the character's look for the next tick, with a changed copy of the record it has
    /// now: what the character editor's CONFIRM sends. The engine makes a new record of it, without a side entry, as it does for a
    /// player's edit; the mod is told nothing. Returns the reason it could not, or null.</summary>
    string? Edit(CharacterId id, Action<FcsRecord> change);

    /// <summary>The engine's own edit at once and not in the next tick (<c>cok-edit</c>): the look the editor's RANDOMISE ALL gives with
    /// this seed goes through what its CONFIRM calls. Returns the reason it could not be asked, or null. An edit the engine then
    /// refuses gives no reason: the character keeps its record.</summary>
    string? Randomise(CharacterId id, int seed);

    /// <summary>Orders the engine's own command that hides or shows an equipment slot, for the next tick. Returns the reason it
    /// could not, or null.</summary>
    string? HideSlot(CharacterId id, string section, bool hide);

    /// <summary>What the player chose for the hair under the character's headgear, and what the looks the engine holds now have of
    /// it; null when the id names nobody in the world.</summary>
    HatHair? HatHairOf(CharacterId id);

    /// <summary>Orders the engine's own command behind the inventory's button that shows or hides the hair under headgear, for the
    /// next tick. Returns the reason it could not, or null.</summary>
    string? ChooseHatHair(CharacterId id, HeadgearHairMode choice);
}

/// <summary>The hair under one character's headgear, at the moment it is asked.</summary>
/// <param name="Choice">The player's choice, which the engine keeps and saves with the character.</param>
/// <param name="Shown">The choice the look for everybody was built with: the engine builds that one without it.</param>
/// <param name="ShownHair">That look draws hair.</param>
/// <param name="Own">The choice the look its owner sees was built with; null without such a look.</param>
/// <param name="OwnHair">That look draws hair.</param>
internal readonly record struct HatHair(HeadgearHairMode Choice, HeadgearHairMode Shown, bool ShownHair, HeadgearHairMode? Own, bool OwnHair);
