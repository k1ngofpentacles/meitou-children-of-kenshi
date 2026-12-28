using System.Numerics;
using Meitou.Simulation;
using Meitou.Simulation.Bodies;

namespace MeitouChildrenOfKenshi;

/// <summary>What one child got from whom, for the line <c>inherit:</c> (design/childhood.md 6.2).</summary>
internal sealed class Inherited
{
    internal const string Own = "own", Rolled = "rolled";

    /// <summary>Where each goal comes from.</summary>
    public Dictionary<string, GoalSource> Sources { get; } = new(StringComparer.Ordinal);

    /// <summary><c>mother</c>, <c>father</c> or <see cref="Own"/>. So for <see cref="Skin"/>.</summary>
    public string Hair { get; set; } = Own;

    public string Skin { get; set; } = Own;

    /// <summary>The id of the head the eye rule chose, or <see cref="Rolled"/>.</summary>
    public string Head { get; set; } = Rolled;

    /// <summary>The id of the style from the list, or <see cref="Rolled"/>.</summary>
    public string Style { get; set; } = Rolled;

    public IReadOnlyList<InheritedStat> Stats { get; set; } = [];
}

/// <summary>
/// What a child has from its parents (design/childhood.md 4.4 to 4.6 and 4.9): the parts of a birth, which <see cref="Childhood"/>
/// calls one by one, and the whole of a family link, made here (<see cref="AtLink"/>) or in Kenshi (<see cref="AtImport"/>). The
/// parents are values read before; only these two look at a living parent, because a link has no conception at which they could have
/// been read.
/// </summary>
public sealed class Inheritance(CokWorld world)
{
    private static readonly string[] HairNumbers = ["Hair Colour", "Hair Saturation", "Hair Brightness"];

    private bool _firstTold;

    /// <summary>
    /// Why these parents can pass nothing on to a child of this race; null when they can. Both have to be of races that have children
    /// together, and those children of the child's race; one known parent alone has to be of a race that has children.
    /// Choice: the father's race too has to be one that has children, as at a conception; 4.3 and 4.9 name the mother's.
    /// Choice: at a birth one known parent is asked the same as at a link; 4.3 names only the case of two.
    /// </summary>
    internal string? WhyNot(ParentValues? father, ParentValues? mother, string childRaceId)
    {
        RaceRegistry races = world.Races;
        if ((father ?? mother) is not { } one) return "no parent is known";
        if (races.ByChildRace(childRaceId) is null) return $"no race file has an entry for its race {childRaceId}";
        if (father is null || mother is null) return races.ChildrenOf(one.RaceId) is null ? $"a parent of the race {one.RaceId} has no children" : null;

        if (!races.MayPair(father.RaceId, mother.RaceId) || races.ChildrenOf(father.RaceId) is null || races.ChildrenOf(mother.RaceId) is not { } born)
            return $"these races cannot have children together ({father.RaceId}, {mother.RaceId})";
        return born.ChildRaceId == childRaceId ? null : $"it is not of the race of a child of these two ({born.ChildRaceId})";
    }

    /// <summary>The goals of body and face: with two known parents the body rule and then the face rule, with one the face rule alone,
    /// without one none.</summary>
    /// <param name="sources">Filled with where each goal comes from.</param>
    internal Dictionary<string, float> Goals(ParentValues? father, ParentValues? mother, RaceEntry childRace, bool female, DrawKey key,
        IDictionary<string, GoalSource> sources)
    {
        Dictionary<string, float> goals = father is not null && mother is not null
            ? SliderMix.Goals(father, mother, world.Races, childRace, female, world.Dice, key, sources)
            : new(StringComparer.Ordinal);
        if (father is not null || mother is not null)
            FaceRule.Apply(goals, father, mother, childRace, female, world.Host.EditorLimits, world.Settings.FaceScatter, world.Dice, key, sources);
        return goals;
    }

    // ---- a birth: the head, the colours and the hair style go into the child's own look, which is written later -------------------------

    /// <summary>The head by the eye colours of the parents; the one of <paramref name="look"/> stays when the rule gives none.</summary>
    internal void Head(Child child, NewbornLook look, ParentValues? father, ParentValues? mother, DrawKey key, Inherited got)
    {
        if (EyeRule.Head(EyeRule.Options(world.Host.Data, child.RaceKey, child.Female), father, mother, world.Dice, key) is not { } head) return;

        look.Strings["head"] = got.Head = head;
    }

    /// <summary>Hair colour and skin, each whole from one parent by its own draw (4.6). A parent who lacks them leaves the child its own.</summary>
    internal void Colours(NewbornLook look, ParentValues? father, ParentValues? mother, DrawKey key, Inherited got)
    {
        // Both draws are made first, so that a parent's missing value does not change which numbers a child uses.
        double hair = world.Dice.Next(key, DrawKind.HairParent), skin = world.Dice.Next(key, DrawKind.SkinParent);
        if (Chosen(hair, father, mother) is var (of, whose) && HairNumbers.All(name => of.Floats.ContainsKey(name) && look.Floats.ContainsKey(name)))
        {
            foreach (string name in HairNumbers) look.Floats[name] = of.Floats[name];
            got.Hair = whose;
        }

        if (Chosen(skin, father, mother) is var (from, who) && from.Skin is { } tone)
        {
            look.Vectors[Childhood.SkinTone] = tone;
            got.Skin = who;
        }
    }

    /// <summary>Whose colour the number takes: below a half the mother's, else the father's. With one known parent (answer 117) below a
    /// half that parent's, and else nobody's: the child's own roll stands for the parent nobody knows.</summary>
    private static (ParentValues Parent, string Whose)? Chosen(double u, ParentValues? father, ParentValues? mother) => (father, mother) switch
    {
        ({ } f, { } m) => u < 0.5 ? (m, "mother") : (f, "father"),
        ({ } f, null) when u < 0.5 => (f, "father"),
        (null, { } m) when u < 0.5 => (m, "mother"),
        _ => null,
    };

    /// <summary>The three numbers of a hair colour; null when one of them is missing.</summary>
    internal static (float Colour, float Saturation, float Brightness)? HairOf(NewbornLook look) =>
        look.Floats.TryGetValue(HairNumbers[0], out float colour) && look.Floats.TryGetValue(HairNumbers[1], out float saturation)
            && look.Floats.TryGetValue(HairNumbers[2], out float brightness)
            ? (colour, saturation, brightness)
            : null;

    /// <summary>Writes a hair colour into the numbers of a look record.</summary>
    internal static void PutHair(IDictionary<string, float> numbers, (float Colour, float Saturation, float Brightness) hair) =>
        (numbers[HairNumbers[0]], numbers[HairNumbers[1]], numbers[HairNumbers[2]]) = hair;

    // ---- stats, at a birth and at a link -------------------------------------------------------------------------------------------------

    /// <summary>The bonus of the 33 stats, put on what the child has now (4.6).</summary>
    internal void Stats(Child child, CharacterStats? stats, ParentValues? father, ParentValues? mother, DrawKey key, Inherited got)
    {
        if (stats is null)
        {
            Skipped(child, "its stats cannot be reached, so it keeps its own");
            return;
        }

        got.Stats = StatSplit.Bonus(father, mother, world.Dice, key);
        if (StatSplit.Give(child, stats, got.Stats)) world.Touch();
    }

    // ---- a family link, made here or in Kenshi (4.9) -------------------------------------------------------------------------------------

    /// <summary>
    /// A child is linked to its family: once in its life it gets its parents' adult face and body to grow towards, and the bonus of the
    /// stats. Its head, hair, skin and freckles stay (answers 149, 150). A child from a body file and one made on the starting child's
    /// page get the stats alone. The lineage is the caller's, and stands whatever comes of this. False when nothing was given.
    /// </summary>
    /// <param name="father">Null: not known. So for <paramref name="mother"/>. One who is not in the world counts as unknown.</param>
    public bool AtLink(long lasting, PersonId? father, PersonId? mother) =>
        Give(lasting, world.Children.GetValueOrDefault(lasting), father, mother, inKenshi: false);

    /// <summary>
    /// The same for a child whose start family was linked in Kenshi, where it got nothing (answer 118: "Yes, but keep colours
    /// (Recommended)"). The completion of an import calls it, once (design/state.md 5.7, line 5), when it has found the child growing
    /// and every parent on record with the player; whether they are is not asked again here. The parents are read at this call, as at
    /// a link, because no conception is known here either.
    /// Choice: the tests of a link that 4.9 does not name for the import are made here too. Of these only one can be met after what the
    /// caller asks: a child that is not in the world gets nothing, with a line.
    /// </summary>
    /// <param name="father">Null: not known. So for <paramref name="mother"/>. One who cannot be read counts as unknown.</param>
    public bool AtImport(Child child, PersonId? father, PersonId? mother) => Give(child.Lasting, child, father, mother, inKenshi: true);

    /// <summary>Both kinds of link: the same tests, and the same gifts by the same draw key. Only the line tells them apart.</summary>
    private bool Give(long lasting, Child? found, PersonId? father, PersonId? mother, bool inKenshi)
    {
        if (found?.Has(ChildFlags.Inherited) == true) return false;                                                     // 1, without a line

        ParentValues? his = Read(father), hers = Read(mother);
        GrowthBody? body = BodyOf(lasting);
        if ((WhyNoLink(found, body, his, hers) ?? WhyNot(his, hers, found!.RaceKey)) is { } reason)                      // 1, 2
        {
            Skipped(lasting, reason);
            return false;
        }

        Child child = found!;
        child.Set(ChildFlags.Inherited, true);                                                                          // 3
        world.Touch();
        var got = new Inherited();
        var key = new DrawKey(null, lasting, 0);
        bool statsAlone = child.Has(ChildFlags.PageLook) || world.Growth.Engine!.HasBodyFile(body!.Value.TemplateId);     // 4
        Dictionary<string, float> goals = statsAlone
            ? new(StringComparer.Ordinal)
            : Goals(his, hers, world.Races.ByChildRace(child.RaceKey)!, child.Female, key, got.Sources);                // 5
        Stats(child, body!.Value.Stats, his, hers, key, got);                                                           // 7
        if (!statsAlone)
        {
            // The next hourly step of a hold then writes what a child born to these parents has at that share of it.
            if (child.Phase == Phase.Held) child.LastHoldDay = null;
            world.Growth.SetGoals(child, goals);                                                                        // 8
            world.Follow.Arm(child);                                                                                    // 9
        }

        Tell(child, his, hers, got, inKenshi);
        return true;
    }

    private static string? WhyNoLink(Child? child, GrowthBody? body, ParentValues? father, ParentValues? mother)
    {
        if (father is null && mother is null) return "no parent is known";
        if (child is null) return "no child of the mod's";
        if (child.Phase == Phase.Infant) return "it is an infant";
        if (child.Phase == Phase.Grown) return "it is grown";
        if (child is { Phase: Phase.Growing, GrowthBornDay: null }) return "it has no place in growth now";
        if (child.Goal.Count > 0 && !child.Has(ChildFlags.PageLook)) return "it has goals already";

        // Choice: a child that is not in the world gets nothing and may inherit at a later link; its stats could not be reached.
        return body is null ? "it is not in the world" : null;
    }

    /// <summary>A parent as it would be read now (design/childhood.md 2.2); null for one who is not known or not in the world.</summary>
    private ParentValues? Read(PersonId? person) =>
        person is { } id && world.People.Resolve(id).Lasting is long lasting && world.Growth.Engine is { } engine
            && engine.Find(lasting) is { IsNone: false } character
            ? engine.Parent(character)
            : null;

    private GrowthBody? BodyOf(long lasting) =>
        world.Growth.Engine is { } engine && engine.Find(lasting) is { IsNone: false } id ? engine.Body(id) : null;

    // ---- the lines (6.2) -----------------------------------------------------------------------------------------------------------------

    /// <param name="inKenshi">The family was linked in Kenshi, and the child inherits after the import.</param>
    internal void Tell(Child child, ParentValues? father, ParentValues? mother, Inherited got, bool inKenshi = false)
    {
        int Of(GoalSource source) => got.Sources.Values.Count(one => one == source);
        int mothers = got.Stats.Count(static stat => stat.FromMother);
        world.Log($"inherit: {Label(child.Lasting)} {(child.Female ? "girl" : "boy")} from {father?.Name ?? "unknown"} and {mother?.Name ?? "unknown"}{(inKenshi ? " linked in Kenshi" : "")}"
            + $" | {got.Sources.Count} goals ({Of(GoalSource.Mix)} mixed, {Of(GoalSource.Keep)} kept, {Of(GoalSource.Base)} base, {Of(GoalSource.Face)} face)"
            + $" | hair {got.Hair} | skin {got.Skin} | head {got.Head} | style {got.Style}"
            + $" | stats {got.Stats.Count} ({mothers} mother, {got.Stats.Count - mothers} father)");
        if (_firstTold) return;

        _firstTold = true;
        world.Log($"first inheritance: {world.NameOf(child.Lasting)}");
    }

    internal void Skipped(Child child, string reason) => Skipped(child.Lasting, reason);

    private void Skipped(long lasting, string reason) => world.Log($"inherit skipped: {Label(lasting)}: {reason}");

    private string Label(long lasting) => $"{world.NameOf(lasting)} #{unchecked((ulong)lasting)}";
}
