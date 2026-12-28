using System.Globalization;
using Meitou.Simulation;

namespace MeitouChildrenOfKenshi;

/// <summary>
/// Start families (design/childhood.md 4.8): characters of the player's who belong together by the character record they are made from,
/// as the race and family files say (<see cref="RaceRegistry.Families"/>). A group is a parent record and a child record of which a game
/// start makes any number; it is linked once, when nobody has joined or left it for five seconds. A named family is up to two parents and
/// four children, each a record of its own, who can join one after another; each child is linked as soon as a parent is there. What a link
/// gives the child is <see cref="Inheritance.AtLink"/>'s.
/// </summary>
public sealed class StartFamilies(CokWorld world)
{
    /// <summary>A group's members have to stay the same for this many ticks: 5 s of game time. In a pause no tick runs.</summary>
    public const int SettleTicks = 150;

    /// <summary>So many children of a group are linked; the others are left out for good.</summary>
    public const int GroupChildren = 3;

    /// <summary>What the panel shows for a missing child to which the family file gives no name.</summary>
    internal const string NoName = "Child";

    /// <summary>A living character of the player's whose record is in a family, as it is at this look.</summary>
    private sealed record Member(CharacterId Id, long Lasting, string Name, bool Female, string TemplateId, bool InCreation)
    {
        public string Label => unchecked((ulong)Lasting).ToString(CultureInfo.InvariantCulture);
    }

    // In memory only. By a group's label the members it was last seen with and since which tick; whether the next step looks; both steer a
    // rule and are hashed. The last is the log's alone: by character and reason what has been said.
    private readonly SortedDictionary<string, (string Signature, long Tick)> _settle = new(StringComparer.Ordinal);
    private readonly HashSet<(long, string)> _ignored = [];
    private readonly List<CharacterId> _scratch = [];
    private bool _look, _firstTold;

    /// <summary>The world became ready or was started afresh, or the marks were cleared: the next step looks, and every group waits anew.</summary>
    internal void Afresh()
    {
        _settle.Clear();
        _ignored.Clear();
        _look = true;
    }

    /// <summary>Who is with the player has changed, or the families have: the next look is due.</summary>
    internal void LookAgain() => _look = true;

    /// <summary>The families' part of step 4, after growth and Bloodlines, so that a start child is tagged or held before it is linked. It
    /// does nothing in a step in which no look is due.</summary>
    internal void Step()
    {
        if (!_look || world.Growth.Engine is not { } engine) return;

        // First of all: an error is not met again at every tick, but at the next change of the squad.
        _look = false;
        IReadOnlyList<FamilyEntry> families = world.Races.Families;
        List<Member> members = Collect(engine, families, give: true);
        if (members.Any(static member => member.InCreation) || members.Any(member => world.Growth.Waiting(member.Lasting) && IsChild(families, member)))
        {
            _look = true;
            return;
        }

        foreach (FamilyEntry family in families)
        {
            world.Guard("family " + family.Label, () =>
            {
                if (family.Kind == FamilyKind.Named) Named(family, members);
                else Group(family, members, engine.Tick);
            });
        }
    }

    private static bool IsChild(IReadOnlyList<FamilyEntry> families, Member member) => families.Any(family => family.Children.Contains(member.TemplateId));

    /// <summary>The living characters of the player's whose record is in a family, in ascending lasting id.</summary>
    /// <param name="give">Whether one without a lasting id is given one; a question that only shows something must not.</param>
    private List<Member> Collect(IGrowthWorld engine, IReadOnlyList<FamilyEntry> families, bool give)
    {
        HashSet<string> templates = [.. families.SelectMany(static family => family.Parents.Concat(family.Children))];
        var members = new List<Member>();
        _scratch.Clear();
        engine.PlayerCharacters(_scratch);
        foreach (CharacterId id in _scratch)
        {
            if (engine.Body(id) is not { Dead: false } body || !templates.Contains(body.TemplateId)) continue;

            long lasting = body.Lasting ?? (give ? engine.Lasting(id) : 0);

            // Stage 3: a child of the world that has joined is one of the player's when tracking has taken its mark off (design/npc.md).
            if (world.Children.GetValueOrDefault(lasting)?.Npc is not null) continue;

            members.Add(new Member(id, lasting, body.Name, body.Female, body.TemplateId, body.InCreation));
        }

        members.Sort(static (a, b) => a.Lasting.CompareTo(b.Lasting));
        return members;
    }

    // ---- the group form ----------------------------------------------------------------------------------------------------------------------

    private void Group(FamilyEntry family, List<Member> members, long tick)
    {
        List<Member> adults = Of(family.Parents, members), children = Of(family.Children, members);
        List<Member> all = [.. adults, .. children];

        // One marked member closes the group, until every marked one has left.
        if (all.Any(IsDone))
        {
            foreach (Member late in all.Where(member => !IsDone(member))) Ignore(family, late, "group already linked");
            return;
        }

        if (adults.Count == 0 || children.Count == 0)
        {
            _settle.Remove(family.Label);
            return;
        }

        string signature = string.Join(',', adults.Select(static adult => "p" + adult.Label).Concat(children.Select(static child => "c" + child.Label)));
        if (!_settle.TryGetValue(family.Label, out (string Signature, long Tick) seen) || seen.Signature != signature)
            _settle[family.Label] = seen = (signature, tick);
        if (tick - seen.Tick < SettleTicks)
        {
            _look = true;
            return;
        }

        Member first = adults[0];
        Member? second = adults.Find(adult => adult.Female != first.Female);
        foreach (Member child in children.Take(GroupChildren)) Link(family, child, first, second);

        foreach (Member member in all) MarksOf(member).Done = true;
        world.Touch();
        foreach (Member left in children.Skip(GroupChildren).Concat(adults.Where(adult => adult != first && adult != second)))
            Ignore(family, left, "more than the allowed parents or children");
    }

    private static List<Member> Of(IReadOnlyList<string> templates, List<Member> members) => members.FindAll(member => templates.Contains(member.TemplateId));

    private bool IsDone(Member member) => world.Families.GetValueOrDefault(member.Lasting)?.Done == true;

    // ---- the named form ----------------------------------------------------------------------------------------------------------------------

    private void Named(FamilyEntry family, List<Member> members)
    {
        // Before any link, and for a second character of a parent's record too: each of them has had these children with it.
        List<string> here = [.. family.Children.Where(template => members.Exists(member => member.TemplateId == template))];
        foreach (Member parent in here.Count > 0 ? Of(family.Parents, members) : [])
        {
            FamilyMarks marks = MarksOf(parent);
            foreach (string template in here)
            {
                if (marks.LinkedKids.Add(template)) world.Touch();
            }
        }

        List<Member> parents = [.. family.Parents.Select(template => First(family, template, members)).OfType<Member>()];
        if (parents.Count == 0) return;

        Member first = parents[0];
        Member? second = parents.Find(parent => parent.Female != first.Female);
        foreach (Member other in parents.Where(parent => parent != first && parent != second)) Ignore(family, other, "same sex as the first parent");

        List<PersonId> present = [PersonId.Of(first.Lasting)];
        if (second is not null) present.Add(PersonId.Of(second.Lasting));
        foreach (string template in family.Children)
        {
            if (First(family, template, members) is not { } child) continue;

            // A save from Kenshi can name a parent by a key that has turned out to be somebody here.
            List<PersonId> linked = [.. (world.Families.GetValueOrDefault(child.Lasting)?.LinkedParents ?? []).Select(world.People.Resolve)];
            if (linked.Count > 0 && !(linked.TrueForAll(present.Contains) && present.Exists(parent => !linked.Contains(parent)))) continue;

            Link(family, child, first, second);
            SortedSet<PersonId> kept = MarksOf(child).LinkedParents;
            kept.Clear();
            kept.UnionWith(present);
            world.Touch();
        }
    }

    /// <summary>The first character of a record; any further one is told of and has no part in the family.</summary>
    private Member? First(FamilyEntry family, string template, List<Member> members)
    {
        Member? first = null;
        foreach (Member member in members)
        {
            if (member.TemplateId != template) continue;

            if (first is null) first = member;
            else Ignore(family, member, "another character with the same template");
        }

        return first;
    }

    // ---- a link --------------------------------------------------------------------------------------------------------------------------------

    /// <summary>
    /// The lineage, with the child counted for its mother, and then what the child gets. A refusal is told and not tried again: the caller marks
    /// the child in every case.
    /// Choice: so it is with an error in the inheritance. The design says it of a refusal alone; a second try would give nothing, because the
    /// child counts as having inherited before anything that can fail.
    /// </summary>
    private void Link(FamilyEntry family, Member child, Member first, Member? second)
    {
        (Member? father, Member? mother) = first.Female ? (second, first) : (first, second);
        PersonId kid = world.People.Touch(child.Id).Id;
        PersonId? his = father is null ? null : world.People.Touch(father.Id).Id, hers = mother is null ? null : world.People.Touch(mother.Id).Id;

        // Choice: a refusal has the form of the line for one who is ignored; the design gives it no words of its own.
        if (world.People.Link(kid, his, hers, count: true).Refusal is { } refusal)
        {
            Ignore(family, child, refusal);
            return;
        }

        world.Log($"family {family.Label}: {child.Name} linked: father {father?.Name ?? "none"}, mother {mother?.Name ?? "none"}");
        if (!_firstTold)
        {
            _firstTold = true;
            world.Log($"first family link: {child.Name}");
        }

        world.Guard("the inheritance at a family link", () => world.Inheritance.AtLink(child.Lasting, his, hers));
    }

    private FamilyMarks MarksOf(Member member)
    {
        if (!world.Families.TryGetValue(member.Lasting, out FamilyMarks? marks)) world.Families[member.Lasting] = marks = new FamilyMarks();
        return marks;
    }

    private void Ignore(FamilyEntry family, Member member, string reason)
    {
        if (_ignored.Add((member.Lasting, reason))) world.Log($"family {family.Label}: ignored {member.Name} #{member.Label}: {reason}");
    }

    // ---- what others ask ---------------------------------------------------------------------------------------------------------------------

    /// <summary>
    /// The children this character still misses, for the panel: of each named family that lists its record as a parent's the children it never
    /// had with it and who are not with the player now, by the name the family file gives. One that has died before it joined stays (answer
    /// 121). It only reads.
    /// </summary>
    public IReadOnlyList<string> StillMissing(PersonId person)
    {
        if (world.Growth.Engine is not { } engine || world.People.Resolve(person).Lasting is not long lasting
            || engine.Find(lasting) is not { IsNone: false } id || engine.Body(id) is not { } body)
            return [];

        var missing = new List<string>();
        List<Member>? members = null;
        FamilyMarks? marks = world.Families.GetValueOrDefault(lasting);
        foreach (FamilyEntry family in world.Races.Families)
        {
            if (family.Kind != FamilyKind.Named || !family.Parents.Contains(body.TemplateId)) continue;

            members ??= Collect(engine, world.Races.Families, give: false);
            for (int i = 0; i < family.Children.Count; i++)
            {
                string template = family.Children[i];
                if (marks?.LinkedKids.Contains(template) != true && !members.Exists(member => member.TemplateId == template)) missing.Add(family.ChildNames[i] ?? NoName);
            }
        }

        return missing;
    }

    /// <summary>
    /// <c>cok-family</c>: a line for each family, with who of it is with the player.
    /// Choice: the form of the line, after what the original's Status() told; design/tests.md 3.11 has "one line per family". The children
    /// each parent still misses stand in it, because a scenario has to read them and there is no panel yet.
    /// </summary>
    internal IEnumerable<string> Status()
    {
        if (world.Growth.Engine is not { } engine) yield break;

        IReadOnlyList<FamilyEntry> families = world.Races.Families;
        List<Member> members = Collect(engine, families, give: false);
        foreach (FamilyEntry family in families)
        {
            List<Member> parents = Of(family.Parents, members), children = Of(family.Children, members);
            if (family.Kind == FamilyKind.Named)
            {
                string missing = string.Join("; ", parents.Select(parent => $"{parent.Name}: {(StillMissing(PersonId.Of(parent.Lasting)) is { Count: > 0 } names ? string.Join(", ", names) : "-")}"));
                yield return $"family '{family.Label}' named parents={Listed(family.Parents, parents)} children={Listed(family.Children, children)} "
                    + $"linked={children.Count(child => world.Families.GetValueOrDefault(child.Lasting)?.LinkedParents.Count > 0)} missing={(missing.Length > 0 ? missing : "-")}";
                continue;
            }

            bool closed = parents.Concat(children).Any(IsDone);
            string settling = !closed && _settle.TryGetValue(family.Label, out (string Signature, long Tick) seen) ? (engine.Tick - seen.Tick).ToString(CultureInfo.InvariantCulture) : "-";
            yield return $"family '{family.Label}' group parents={parents.Count} children={children.Count} closed={(closed ? 1 : 0)} settle={settling}";
        }

        // How many of the listed records have somebody with the player.
        static string Listed(IReadOnlyList<string> templates, List<Member> there) =>
            $"{templates.Count(template => there.Exists(member => member.TemplateId == template))}/{templates.Count}";
    }

    /// <summary><c>cok-family clear</c>: the marks of everybody who is with the player, dead or alive, so that their families are linked again. The
    /// lineage stays, and no mother is counted a child twice. Returns how many had marks.</summary>
    internal int Clear()
    {
        Afresh();
        if (world.Growth.Engine is not { } engine) return 0;

        _scratch.Clear();
        engine.PlayerCharacters(_scratch);
        int cleared = _scratch.Count(id => engine.Body(id)?.Lasting is long lasting && world.Families.Remove(lasting));
        if (cleared > 0) world.Touch();
        return cleared;
    }

    /// <summary>What steers the next step here and is not in the save (design/childhood.md 2.3).</summary>
    internal void AddTo(ref StateHasher hasher)
    {
        hasher.Add(_look);
        hasher.Add(_settle.Count);
        foreach ((string signature, long tick) in _settle.Values)
        {
            // The members tell the group as well: no record is in two families.
            hasher.Add(Rng.StableHash(signature));
            hasher.Add(tick);
        }
    }
}
