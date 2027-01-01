using Meitou.Data.Fcs;
using Meitou.Simulation;

namespace MeitouChildrenOfKenshi;

/// <summary>Why a due birth is held up (design/conception.md 2.1). The numbers are saved; a full squad has none (answer 113).</summary>
public enum Waiting : byte
{
    None = 0,

    /// <summary>The faction has no room, and she has been warned of it (<see cref="Cycle.NoRoomSince"/>).</summary>
    Faction = 1,

    /// <summary>The engine refused the spawn although there is ground, a fault. Where there is no ground the child is lost (answer 197).
    /// Of a stillbirth (<see cref="Cycle.StillbornFor"/>) it does mean the want of ground.</summary>
    Place = 2,
}

/// <summary>Why a man was refused (design/conception.md 2.4).</summary>
public enum Block
{
    None, MotherRace, FatherRace, Pair, NotHuman, FatherSex, MotherSex, Faction, MotherLook, FatherLook, Pregnant, Cooldown,
    MaxChildren, Window, Related, FactionFull, Slave, Chained, Kidnapped, Down, Hurt, HealthUnreadable, PastAge, OtherModChild,
}

/// <summary>The answer of the tests of a pair. <c>Part</c>: 0 head, 1 chest, 2 stomach, -1 none. <c>Man</c>: his lasting id, 0 none.</summary>
public readonly record struct Verdict(Block Block, bool OnFather, int Part, long Man)
{
    public static readonly Verdict Nothing = new(Block.None, false, -1, 0);
}

/// <summary>How a pregnancy ended. A stillbirth: the child was due and could not be born (answer 168); <see cref="Cycle.StillbornFor"/> has why.
/// <c>MotherGone</c>: the game does not keep a woman any more who had left the player (design/conception.md 3.13).</summary>
public enum PregnancyEnd { Birth, Miscarriage, Cancelled, MotherDied, Stillbirth, MotherGone }

/// <summary>
/// Fertility cycle, pregnancy and cooldown of one woman ever tracked, by lasting id (design/conception.md 2.1, with
/// <c>OwnShape</c> of design/look.md 2.2). It stays when she leaves the squad or dies. The type exists from stage 1, because the
/// import fills it and the save has a section for it; no rule acts on it before stage 2.
/// </summary>
public sealed class Cycle(long lasting)
{
    /// <summary>The id it is saved under. Set anew only by the replacement of ids after a world import (design/state.md 4.3, step 5).</summary>
    public long Lasting { get; internal set; } = lasting;

    // ---- saved, in the order of design/state.md 2.2 ----

    /// <summary>Fertility offset in days; null before the roll.</summary>
    public double? Offset { get; set; }

    /// <summary>The day from which she can conceive again; never cleared.</summary>
    public double? CooldownEnd { get; set; }

    /// <summary>Births so far, and children linked to her. Only ever raised.</summary>
    public int ChildCount { get; set; }

    public Pregnancy? Pregnancy { get; set; }

    public Session? Session { get; set; }

    /// <summary>The cycle number in which she said the fertility line; null: never.</summary>
    public long? AnnouncedCycle { get; set; }

    public float? RecoverFrom { get; set; }

    public double? RecoverDay { get; set; }

    public Waiting Waiting { get; set; }

    /// <summary>The cycle number for which the event was last raised; -1: never.</summary>
    public long NoticedWindow { get; set; } = -1;

    public long NoticedTrying { get; set; } = -1;

    public bool NoticedWaiting { get; set; }

    /// <summary>A copy of the pregnancy's three <c>Own</c> values under the names Stomach, Waist, Posture, a null left out. It must
    /// outlive the pregnancy until the shape has been taken off her look record, which that of a woman who died with it never is.</summary>
    public Dictionary<string, float> OwnShape { get; } = new(StringComparer.Ordinal);

    /// <summary>Stage 2: the day since which she has been warned that the faction has no room for the child she is soon to bear
    /// (design/conception.md 2.1; answer 196). Null: no warning stands.</summary>
    public double? NoRoomSince { get; set; }

    /// <summary>Stage 2: the step of the shape on her when she died, 0 to 32, pregnant or with a shape that had not come off her yet; null for
    /// everybody else. Her body keeps that shape at every load: the game's save has only the three sliders of it, and the rest is worked out
    /// from this (V214; V218, point 5).</summary>
    public int? DiedAtStep { get; set; }

    /// <summary>Stage 3: she is pregnant and not the player's any more (design/conception.md 3.13; the class of that name).
    /// Choice: it goes with the pregnancy, whatever ended it, and not only when she is the player's again: without one it would say nothing.</summary>
    public bool Outside { get; set; }

    public byte[] Tail { get; set; } = [];

    // ---- not saved ----

    /// <summary>The slow factor computed last.</summary>
    public double SlowNow { get; set; } = 1;

    /// <summary>Belly step last applied, 0 to 32; -1 until the load path has run.
    /// Choice: -1 for every new object. design/look.md 2.2 gives 0 at a conception and -1 after a load, and no value for a woman
    /// first tracked; -1 means "not known, work it out", which is right for her too.</summary>
    public int ShapeStep { get; set; } = -1;

    /// <summary>The record object last written, compared by reference.</summary>
    public FcsRecord? ShapeRecord { get; set; }

    /// <summary>The last reason a man lying in her bed was refused, for the panel.</summary>
    public Verdict Refusal { get; set; } = Verdict.Nothing;

    /// <summary>The speed cap set last. The engine does not save caps, so the first beat after a load sets it again.</summary>
    public float CapSet { get; set; } = float.NaN;

    public long KinMan { get; set; }

    public long KinHour { get; set; }

    public int KinDepth { get; set; }

    public bool KinRelated { get; set; }

    public bool BirthWarned { get; set; }

    public bool OwnSquad { get; set; }

    /// <summary>Stage 2: what her last stillbirth was for, <see cref="Waiting.Faction"/> or <see cref="Waiting.Place"/>. Set before
    /// <c>PregnancyEnded</c> is raised, which has no argument for it; the notice names the cause (decision V110).</summary>
    public Waiting StillbornFor { get; set; }

    /// <summary>Her id in this world while she is active, else none.</summary>
    public CharacterId Id { get; set; } = CharacterId.None;
}

/// <summary>A pregnancy (design/conception.md 2.2), with the pregnancy's number of decision V73 b. All saved.</summary>
public sealed class Pregnancy
{
    public double ConceptionDay { get; set; }

    public double DueDay { get; set; }

    /// <summary>Null only for an imported pregnancy whose father key is missing.</summary>
    public PersonId? Father { get; set; }

    /// <summary>What is frozen of him at the conception.</summary>
    public ParentValues FatherValues { get; set; } = new();

    /// <summary>Her own sliders at conception; null when her look record had no such number.</summary>
    public float? OwnStomach { get; set; }

    public float? OwnWaist { get; set; }

    public float? OwnPosture { get; set; }

    /// <summary>What is frozen of her (answer 127). Null only for an imported pregnancy whose mother has not been read yet: step 2
    /// of the step that first handles her fills it (V73 a 4).</summary>
    public ParentValues? MotherValues { get; set; }

    /// <summary>The one number everything of the child is drawn from, so that a reload during the pregnancy changes nothing of it
    /// (answer 134; V73 b). Null only for an imported pregnancy, until the same step 2.</summary>
    public ulong? ChildSeed { get; set; }

    public byte[] Tail { get; set; } = [];
}

/// <summary>The shared hours of a pair (design/conception.md 2.2). Saved, and it goes on after a load (answer 111).</summary>
public sealed class Session(PersonId father)
{
    /// <summary>The hour from which shared time counts. A pause moves it forward.</summary>
    public double StartHour { get; set; }

    /// <summary><c>floor(hour)</c> when the session was made; never moves. It numbers the draws.</summary>
    public long FirstHour { get; set; }

    /// <summary>Hours already drawn.</summary>
    public int Rolled { get; set; }

    /// <summary>The man at the last successful check.</summary>
    public PersonId Father { get; set; } = father;

    /// <summary>The hour of the first check that found no eligible man; null while they are together.</summary>
    public double? PausedAt { get; set; }

    public byte[] Tail { get; set; } = [];

    /// <summary>Not saved: his lasting id, 0 after a load.</summary>
    public long FatherLasting { get; set; }

    /// <summary>Not saved: the hour of the last check, NaN after a load, so that the first check never takes the clock for set back.
    /// It steers a rule, so the conception area adds it to the state hash.</summary>
    public double LastHour { get; set; } = double.NaN;
}
