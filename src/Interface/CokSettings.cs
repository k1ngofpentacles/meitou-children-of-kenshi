using Meitou.Modding;

namespace MeitouChildrenOfKenshi;

/// <summary>
/// The page of the mod in the game's settings (design/interface.md 3.5): the object given to <c>ModContext.AddSettings</c>. The engine
/// shows the marked properties in the order in which they stand here, writes the player's values into them and keeps those per player,
/// not per save, under the property's name; a renamed property loses its saved value. It has every setting of
/// <see cref="SettingsSnapshot"/>.
/// The rules never read this object, because the page changes it outside the tick: they read a <see cref="SettingsSnapshot"/>.
/// Ranges and defaults stand here a second time, because an attribute takes constants; <see cref="SettingsSnapshot.Check"/> compares them.
/// </summary>
public sealed class CokSettings
{
    private const string Growth = "Growth", OldAge = "Old age", Childhood = "Early Childhood", Fertility = "Fertility", Pregnancy = "Pregnancy", Birth = "Birth",
        Interface = "Interface", Notices = "Notices", Voices = "Voices", Left = "Those who left", Others = "Other children";

    private const string StatHint = "Multiplies the child's own value over the time of growth. 1 changes nothing. "
        + "A race that sets its own number keeps it.";

    [Setting("Days to grow up", SubGroup = Growth, Min = 0.01, Max = 3650, Step = 0.01,
        Hint = "Game days of growing up after Early Childhood, for a race that grows at normal speed. A child born in the game has a part of "
            + "them behind it by then: at the default settings it needs about 62 of the 70. Children who are already growing keep their "
            + "progress; only the rest goes faster or slower. The days an infant is carried move with it: they are a fifth of these days "
            + "and the days of Early Childhood together. Click the number to type an exact value.")]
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

    [Setting("Health by body size", SubGroup = Growth,
        Hint = "On: a child's health, its blood and how strong it can get go by the size of its body, so small children are easily hurt. "
            + "Off: they are tougher and nothing limits their strength, as in version 1.1.0. It counts at once for the children you have; "
            + "a wound stays as bad as it is.")]
    public bool BodyBySize { get; set; } = true;

    [Setting("Aging and natural death", SubGroup = OldAge,
        Hint = "On: your grown people get older, 18 years in 120 days at the default settings, Shek more slowly. From 35 on strength and "
            + "fitness sink, after 65 sight and mind as well. Training wins all of that back at first and half of it in old age, as "
            + "cheaply as the first levels, and keeps the body younger. The blood thins, and in the end they die of old age. Who is grown already begins at 20 to 40. Skeletons do not age. Off: nobody gets older than 18, and what age has "
            + "taken of the stats comes back.")]
    public bool Aging { get; set; }

    [Setting("Age of death", SubGroup = OldAge, VisibleWhen = nameof(Aging), Min = 70, Max = 120, Step = 1,
        Hint = "In years, for somebody who does not train. Whoever wins back the levels that age takes lives longer, by 36 years at "
            + "most. With a robotic leg death comes some years sooner, with a missing leg or two robotic ones sooner still.")]
    public double DeathAge { get; set; } = 90;

    // In no group, so its row stands by itself above the groups it governs (design/interface.md 3.5, "Family features"; answer 108). While
    // it is off the page hides what means nothing without it; what acts on a pregnancy, a birth or a child under way stays.
    [Setting("Family features",
        Hint = "Off: no fertility, no new pregnancies, no Bloodline button, and no messages about pregnancies and births. What is under way "
            + "runs to its end, the family tree is kept, and children go on growing.")]
    public bool FamilyFeatures { get; set; } = true;

    [Setting("Days of Early Childhood", SubGroup = Childhood, Min = 0.01, Max = 3650, Step = 0.01,
        Hint = "Also sets the length of a pregnancy (a quarter of it) and the pause after a birth or a stillbirth. The days an infant is "
            + "carried move with it: they are a fifth of these days and the days to grow up together. Infants and children who are in Early "
            + "Childhood now keep their progress; only the rest goes faster or slower. A pregnancy or a pause that has begun keeps its last "
            + "day. Click the number to type an exact value.")]
    public double HoldDays { get; set; } = 35;

    // It names no VisibleWhen: a pregnancy that is under way when "Family features" goes off still ends in a birth, which reads this.
    // Choice: "the default settings", as the game itself calls them ("Default settings restored."): the engine takes a hint once, so the number cannot follow
    // the player's. What moves it stands in the hints of HoldDays and GrowthDays.
    [Setting("Carried babies", SubGroup = Childhood,
        Hint = "A newborn is carried and fed before it joins your squad looking 3: 21 days at the default settings, 23 for Shek. Off: a "
            + "newborn joins at its birth, looking 3, as in the original mod. A baby that is already born is carried to the end of its days.")]
    public bool CarriedInfant { get; set; } = true;

    [Setting("Newborn combat stats", SubGroup = Childhood, Min = 0.01, Max = 1, Step = 0.01,
        Hint = "The part of its combat stats a newborn has. They come back during Early Childhood. 1 means no reduction.")]
    public double NewbornStatNerf { get; set; } = 0.5;

    [Setting("How they recover", SubGroup = Childhood)]
    public Curve NewbornStatCurve { get; set; } = Curve.Linear;

    [Setting("Variation of inherited faces", SubGroup = Childhood, Min = 0, Max = 1.5, Step = 0.05,
        Hint = "How far a child strays from what its parents' faces predict. 1 is as much as in real families; 0 gives the expected face "
            + "every time. It counts for children born from now on.")]
    public double FaceScatter { get; set; } = 0.4;

    [Setting("Show fertility details", SubGroup = Fertility, VisibleWhen = nameof(FamilyFeatures),
        Hint = "On: the Bloodline panel shows tonight's chance, and messages tell when a woman is fertile and when a couple is trying. Off: "
            + "they stay hidden. The chances are the same.")]
    public bool ShowFertility { get; set; } = true;

    [Setting("Couples conceive by themselves", SubGroup = Fertility, VisibleWhen = nameof(FamilyFeatures),
        Hint = "On: a couple that shares a bed can conceive. Off: nobody conceives; pregnancies already begun go on.")]
    public bool AutomaticPregnancy { get; set; } = true;

    [Setting("Fertility cycle, days", SubGroup = Fertility, VisibleWhen = nameof(FamilyFeatures), Min = 0.01, Max = 365, Step = 0.01,
        Hint = "Click the number to type an exact value.")]
    public double CycleDays { get; set; } = 20;

    [Setting("Fertile window, days", SubGroup = Fertility, VisibleWhen = nameof(FamilyFeatures), Min = 0.01, Max = 365, Step = 0.01,
        Hint = "How many days of each cycle a woman is fertile. As long as the cycle or longer: always. Click the number to type an exact value.")]
    public double WindowDays { get; set; } = 4;

    [Setting("Children per mother", SubGroup = Fertility, VisibleWhen = nameof(FamilyFeatures), Min = 1, Max = 12, Step = 1,
        Hint = "4 in the original. A mother who has this many cannot conceive again.")]
    public int MaxChildren { get; set; } = 4;

    [Setting("Generations that count as related", SubGroup = Fertility, VisibleWhen = nameof(FamilyFeatures), Min = 1, Max = 4, Step = 1,
        Hint = "How far back a common ancestor keeps two people from having a child together. 4 in the original. Parents and their children, "
            + "and brothers and sisters, are always refused.")]
    public int KinGenerations { get; set; } = 4;

    [Setting("Miscarriage below this health", SubGroup = Fertility, Min = 0, Max = 1, Step = 0.01,
        Hint = "A pregnancy is lost when both chest and stomach fall below this part of their full health. 0 switches it off; a stillbirth "
            + "can still happen.")]
    public double MiscarriageThreshold { get; set; } = 0.35;

    [Setting("Pregnancy slows the mother", SubGroup = Pregnancy, Header = true)]
    public bool SlowEnabled { get; set; } = true;

    [Setting("Slowdown starts at this part of the term", SubGroup = Pregnancy, VisibleWhen = nameof(SlowEnabled), Min = 0, Max = 0.99, Step = 0.01,
        Hint = "0 slows her from the first day, 0.67 in the last third. "
            + "From that day on she also runs from enemies by herself.")]
    public double SlowStart { get; set; } = 2.0 / 3;

    [Setting("Slowest speed", SubGroup = Pregnancy, VisibleWhen = nameof(SlowEnabled), Min = 0.1, Max = 1, Step = 0.01,
        Hint = "How much is left, just before the birth, of what her speed has above a walk. 1: she runs as usual. 0.1: hardly faster than "
            + "a walk.")]
    public double SlowMin { get; set; } = 0.3;

    [Setting("Hours to recover", SubGroup = Pregnancy, VisibleWhen = nameof(SlowEnabled), Min = 0.01, Max = 720, Step = 0.01,
        Hint = "Game hours after the birth, a miscarriage or a stillbirth until she runs at full speed again. Click the number to type an exact value.")]
    public double SlowRecovery { get; set; } = 6;

    [Setting("Birth harms mother and child", SubGroup = Birth, Header = true)]
    public bool BirthEffects { get; set; } = true;

    [Setting("Mother's blood after birth", SubGroup = Birth, VisibleWhen = nameof(BirthEffects), Min = 0.1, Max = 1, Step = 0.01,
        Hint = "Her blood is lowered to this part of the maximum, after a stillbirth too. 1 changes nothing.")]
    public double BirthBlood { get; set; } = 0.35;

    [Setting("Mother unconscious, seconds", SubGroup = Birth, VisibleWhen = nameof(BirthEffects), Min = 0, Max = 100000, Step = 1,
        Hint = "After a stillbirth too. Click the number to type an exact value.")]
    public double MotherKnockoutSeconds { get; set; }

    [Setting("Newborn unconscious, seconds", SubGroup = Birth, VisibleWhen = nameof(BirthEffects), Min = 0, Max = 100000, Step = 1,
        Hint = "Only for a newborn that joins your squad at its birth: with \"Carried babies\" off, or "
            + "in a race whose infants cannot be carried. A carried infant sleeps until it joins. Click the number to type an exact value.")]
    public double NewbornKnockoutSeconds { get; set; } = 120;

    [Setting("Bloodline button", SubGroup = Interface, VisibleWhen = nameof(FamilyFeatures))]
    public bool BloodlineButton { get; set; } = true;

    // The store gives the action.
    [Setting("Lists", SubGroup = Interface, Button = "Read lists.txt again",
        Hint = "The growth pace of single characters, hourly chances, spoken lines and newborn hair styles are in lists.txt in the folder "
            + "MeitouChildrenOfKenshi of Meitou's data folder.")]
    public Action RereadLists { get; set; } = static () => { };

    [Setting("Notices for family events", SubGroup = Notices, Header = true,
        Hint = "Messages about your families. Off: none of them, not even a stillbirth or the warning that your faction has no room for a "
            + "child. Technical problems, the quest and a mother's new squad are always told.")]
    public bool EventNotices { get; set; } = true;

    [Setting("Coming of age", SubGroup = Notices, VisibleWhen = nameof(EventNotices))]
    public bool NoticeMatured { get; set; } = true;

    /// <summary>What the notices about pregnancies and births need: the page can ask one property only, and they need both switches.</summary>
    public bool FamilyNoticesShown => EventNotices && FamilyFeatures;

    [Setting("Conception", SubGroup = Notices, VisibleWhen = nameof(FamilyNoticesShown))]
    public bool NoticeConceived { get; set; } = true;

    [Setting("A pregnancy is lost", SubGroup = Notices, VisibleWhen = nameof(FamilyNoticesShown))]
    public bool NoticeMiscarried { get; set; } = true;

    [Setting("Birth", SubGroup = Notices, VisibleWhen = nameof(FamilyNoticesShown))]
    public bool NoticeBorn { get; set; } = true;

    [Setting("A birth held up", SubGroup = Notices, VisibleWhen = nameof(FamilyNoticesShown))]
    public bool NoticeBirthWaits { get; set; } = true;

    // An infant's joining and its death are no family kinds: they go on with "Family features" off, as the carried days do.
    [Setting("An infant joins a squad", SubGroup = Notices, VisibleWhen = nameof(EventNotices))]
    public bool NoticeJoined { get; set; } = true;

    [Setting("Death of an infant", SubGroup = Notices, VisibleWhen = nameof(EventNotices))]
    public bool NoticeInfantDied { get; set; } = true;

    [Setting("End of Early Childhood", SubGroup = Notices, VisibleWhen = nameof(EventNotices))]
    public bool NoticeReleased { get; set; } = true;

    [Setting("Young children make no sound when hit", SubGroup = Voices, Header = true)]
    public bool SilentChildHits { get; set; } = true;

    [Setting("Silent until age", SubGroup = Voices, VisibleWhen = nameof(SilentChildHits), Min = 3, Max = 18, Step = 1,
        Hint = "The age a child looks, 3 to 18. 18: silent until adulthood.")]
    public int SilentUntilAge { get; set; } = 13;

    // Answer 275: "Build both, but make protection togglable". One switch for the keep mark and for the fights (State/KeepOutside.cs).
    // Choice: its name, its group, the label and the hint; no text gives them.
    [Setting("Protect those who left you", SubGroup = Left,
        Hint = "Everyone born in your squad, and children you took in, who are no longer with you. On: they are not lost while nobody is near. "
            + "The game does not remove their squads, and no fight you cannot see takes them. They can still die where your people are. "
            + "Off: as Meitou does it with everybody. Squads already kept stay kept until a save is loaded.")]
    public bool ProtectThoseWhoLeft { get; set; } = true;

    // Shown with "Family features" off too: that one says "children go on growing", and those of the world are not the player's family.
    [Setting("Children you have met grow up", SubGroup = Others,
        Hint = "Children in the world age from the first time one of your characters comes near them. Off: they stay as they are.")]
    public bool NpcChildren { get; set; } = true;
}
