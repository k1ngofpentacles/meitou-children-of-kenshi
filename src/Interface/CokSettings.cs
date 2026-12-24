using Meitou.Modding;

namespace MeitouChildrenOfKenshi;

/// <summary>
/// The page of the mod in the game's settings (design/interface.md 3.5): the object given to <c>ModContext.AddSettings</c>. The engine
/// shows the marked properties in the order in which they stand here, writes the player's values into them and keeps those per player,
/// not per save, under the property's name; a renamed property loses its saved value. It has the settings of stage 1 only. The others
/// are in <see cref="SettingsSnapshot"/> at the originals' defaults and come to the page with their stage.
/// The rules never read this object, because the page changes it outside the tick: they read a <see cref="SettingsSnapshot"/>.
/// Ranges and defaults stand here a second time, because an attribute takes constants; <see cref="SettingsSnapshot.Check"/> compares them.
/// </summary>
public sealed class CokSettings
{
    private const string Growth = "Growth", Interface = "Interface", Notices = "Notices", Voices = "Voices";

    private const string StatHint = "Multiplies the child's own value over the time of growth. 1 changes nothing. "
        + "A race that sets its own number keeps it.";

    [Setting("Days to grow up", SubGroup = Growth, Min = 0.01, Max = 3650, Step = 0.01,
        Hint = "Game days from the end of Early Childhood to adulthood, for a race that grows at normal speed. Children who are already "
            + "growing keep their progress; only the rest goes faster or slower. Click the number to type an exact value.")]
    public double GrowthDays { get; set; } = 70;

    [Setting("Limb health at adulthood", SubGroup = Growth, Min = 0.01, Max = 5, Step = 0.01, Hint = StatHint)]
    public double StatLimbs { get; set; } = 1.4286;

    [Setting("Athletics at adulthood", SubGroup = Growth, Min = 0.01, Max = 5, Step = 0.01, Hint = StatHint)]
    public double StatAthletics { get; set; } = 1.09;

    [Setting("Swimming at adulthood", SubGroup = Growth, Min = 0.01, Max = 5, Step = 0.01, Hint = StatHint)]
    public double StatSwimming { get; set; } = 1.09;

    [Setting("Strength at adulthood", SubGroup = Growth, Min = 0.01, Max = 5, Step = 0.01, Hint = StatHint)]
    public double StatStrength { get; set; } = 1.09;

    [Setting("Dexterity at adulthood", SubGroup = Growth, Min = 0.01, Max = 5, Step = 0.01, Hint = StatHint)]
    public double StatDexterity { get; set; } = 0.91;

    [Setting("Perception at adulthood", SubGroup = Growth, Min = 0.01, Max = 5, Step = 0.01, Hint = StatHint)]
    public double StatPerception { get; set; } = 0.91;

    [Setting("How young children's faces look", SubGroup = Growth, Min = 0, Max = 1.5, Step = 0.05,
        Hint = "How strongly a child's face shows its age. 0 gives the adult face at every age.")]
    public double FaceStrength { get; set; } = 1;

    // The hint of stage 1: from stage 2 on it names the other lists too. The store gives the action.
    [Setting("Lists", SubGroup = Interface, Button = "Read lists.txt again",
        Hint = "The growth pace of single characters is in lists.txt in the folder MeitouChildrenOfKenshi of Meitou's data folder.")]
    public Action RereadLists { get; set; } = static () => { };

    // The hint of stage 1: from stage 2 on it also names a mother's new squad.
    [Setting("Notices for family events", SubGroup = Notices, Header = true,
        Hint = "Messages about your families. Off: none of them. Problems and the quest are always told.")]
    public bool EventNotices { get; set; } = true;

    [Setting("Coming of age", SubGroup = Notices, VisibleWhen = nameof(EventNotices))]
    public bool NoticeMatured { get; set; } = true;

    [Setting("Young children make no sound when hit", SubGroup = Voices, Header = true)]
    public bool SilentChildHits { get; set; } = true;

    [Setting("Silent until age", SubGroup = Voices, VisibleWhen = nameof(SilentChildHits), Min = 3, Max = 18, Step = 1,
        Hint = "The age a child looks, 3 to 18. 18: silent until adulthood.")]
    public int SilentUntilAge { get; set; } = 13;
}
