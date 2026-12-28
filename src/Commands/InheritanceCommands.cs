using System.Globalization;
using Meitou.Simulation;

namespace MeitouChildrenOfKenshi;

/// <summary>
/// The commands of inheritance (design/childhood.md 6.1; design/tests.md 3.11). <c>cok-parent</c>, <c>cok-mix</c> and
/// <c>cok-statsplit</c> show what parents would pass on and change nothing. <c>cok-link</c> stands for the originals' own console
/// function <c>LinkParent</c>, is never locked, and is carried out in step 4. <c>cok-net</c> is for tests.
/// </summary>
internal static class InheritanceCommands
{
    /// <summary>What stands for a parent who is not known, and for a value that is not there.</summary>
    private const string None = "-";

    internal static void Add(CommandTable table)
    {
        table.Add(new CommandSpec("cok-parent", "cok-parent <who>",
            "shows what a character would pass on to a child now: the look kept for that, and its stats as they are",
            CommandClass.R, Parent));

        table.Add(new CommandSpec("cok-mix", "cok-mix <father|-> <mother|-> <boy|girl> [body]",
            "shows the face and body a child of these two would grow towards, rolled now, and where each slider comes from; - for a parent nobody knows; "
            + "body: without the sliders of the face",
            CommandClass.R, Mix));

        table.Add(new CommandSpec("cok-statsplit", "cok-statsplit <father> <mother>",
            "shows which stats a child of these two would get from whom, rolled now",
            CommandClass.R, StatSplitOf));

        table.Add(new CommandSpec("cok-link", "cok-link <child> <father|-> <mother|->",
            "sets a child's parents in the family tree and lets it inherit from them, once in its life; - leaves that side as it is",
            CommandClass.P, Link)
        {
            StepOf = static _ => CommandStep.Step4,
            Check = static call =>
            {
                call.Word(2);
                if (call.Count > 3) call.Fail("usage: " + call.Spec?.Usage);
            },
        });

        // Choice: a switch of its own, after cok-strangers. The design's scenarios spawn a growing child from a newborn template, which from
        // now on is held; without the switch each of them would test Early Childhood as well.
        table.Add(new CommandSpec("cok-net", "cok-net <on|off>",
            "holds a newborn that appears without a birth in Early Childhood, or lets it grow at once, until the game is closed, for a test",
            CommandClass.T, Net)
        {
            NeedsWorld = static _ => false,
        });
    }

    // ---- cok-parent ------------------------------------------------------------------------------------------------------------------------

    /// <summary>Choice: the form of the lines; design/tests.md 3.11 has "one line per value" and no words.</summary>
    private static void Parent(CommandCall call)
    {
        if (call.Count > 1) call.Fail("usage: " + call.Spec?.Usage);

        CommandTarget who = call.Who(0);
        ParentValues parent = Read(call, who);
        call.Line($"parent '{who.Name}' race={parent.RaceId} sex={(parent.Female ? "woman" : "man")}");
        call.Line($"head = {parent.Head ?? None}");
        call.Line($"skin = {(parent.Skin is { } skin ? $"{N(skin.X)} {N(skin.Y)} {N(skin.Z)}" : None)}");
        call.Line($"freckles = {(parent.Freckles is { } level ? N(level) : None)}");
        call.Line($"pattern = {parent.Pattern}");
        call.Line($"beard-shift = {parent.BeardShift}");
        call.Line($"grown-eye = {parent.GrownEye}");
        foreach ((string name, float value) in parent.Floats.OrderBy(static entry => entry.Key, StringComparer.Ordinal)) call.Line($"slider {name} = {N(value)}");
        for (int i = 0; i < StatNames.Count; i++) call.Line($"stat {StatNames.All[i]} = {(float.IsNaN(parent.Stats[i]) ? None : N(parent.Stats[i]))}");
    }

    // ---- cok-mix, cok-statsplit --------------------------------------------------------------------------------------------------------------

    private static void Mix(CommandCall call)
    {
        if (call.Word(2) is not ("boy" or "girl") || call.Count > 4 || call.WordOr(3) is not (null or "body")) call.Fail("usage: " + call.Spec?.Usage);

        (ParentValues? father, ParentValues? mother, DrawKey key) = Couple(call);
        CokWorld world = call.World;
        if ((mother ?? father) is not { } one) throw new CommandError("no parent is known");

        // The child race of the mother; of the father where she is not known.
        RaceEntry race = father is not null && mother is not null
            ? SliderMix.ChildRace(father, mother, world.Races)
            : world.Races.ChildrenOf(one.RaceId) ?? throw new CommandError($"a parent of the race {one.RaceId} has no children");

        bool female = call.Word(2) == "girl";
        var sources = new Dictionary<string, GoalSource>(StringComparer.Ordinal);
        Dictionary<string, float> goals = world.Inheritance.Goals(father, mother, race, female, key, sources);
        foreach (string name in SliderMix.Names(race, female))
        {
            if (goals.TryGetValue(name, out float goal) && !(call.Count > 3 && sources[name] == GoalSource.Face))
                call.Line($"mix {name} = {N(goal)} {sources[name].ToString().ToLowerInvariant()}");
        }
    }

    private static void StatSplitOf(CommandCall call)
    {
        if (call.Count > 2) call.Fail("usage: " + call.Spec?.Usage);

        (ParentValues? father, ParentValues? mother, DrawKey key) = Couple(call);
        foreach (InheritedStat stat in StatSplit.Bonus(father, mother, call.World.Dice, key))
            call.Line($"stat {stat.Name} +{N(stat.Bonus)} {(stat.FromMother ? "M" : "F")}");
    }

    /// <summary>The first two words: the father, then the mother, <c>-</c> for one nobody knows. The draws have no child to go by, so
    /// their key is the first parent named and the hour (design/childhood.md 4).
    /// Choice: 0 for a parent without a lasting id, because a command that only shows gives nobody one.</summary>
    private static (ParentValues? Father, ParentValues? Mother, DrawKey Key) Couple(CommandCall call)
    {
        long? entity = null;
        ParentValues? One(int word, bool female)
        {
            if (call.Word(word) == None) return null;

            CommandTarget who = call.Who(word);
            entity ??= who.Lasting ?? 0;
            ParentValues parent = Read(call, who);
            return parent.Female == female ? parent : throw new CommandError("the father comes first, then the mother");
        }

        ParentValues? father = One(0, female: false), mother = One(1, female: true);
        return (father, mother, new DrawKey(null, entity ?? 0, (long)Math.Floor(call.World.Clock.Hour)));
    }

    private static ParentValues Read(CommandCall call, CommandTarget who) =>
        call.Engine?.Parent(who.Id) ?? throw new CommandError($"{who.Name} has no look to read, or is not in the world");

    // ---- cok-link ----------------------------------------------------------------------------------------------------------------------------

    /// <summary>The lineage first, without counting a child for the mother, then what the child gets. What came of it stands in the lines
    /// <c>inherit:</c> or <c>inherit skipped:</c>; a child that has inherited before gets its lineage and no line.</summary>
    private static void Link(CommandCall call)
    {
        PeopleRegistry people = call.World.People;
        CommandTarget child = call.Who(0);
        if (child.Id.IsNone) call.Fail($"{child.Label} is not in the world");

        PersonId? father = Person(1), mother = Person(2);
        PersonId id = people.Touch(child.Id).Id;
        if (people.Link(id, father, mother, count: false).Refusal is { } refusal) call.Fail(refusal);

        call.World.Inheritance.AtLink(id.Lasting!.Value, father, mother);

        // One who is not in the world any more is named by the lasting id the family tree knows.
        PersonId? Person(int word)
        {
            if (call.Word(word) == None) return null;

            CommandTarget who = call.Who(word);
            return who.Id.IsNone ? PersonId.Of(who.Lasting!.Value) : people.Touch(who.Id).Id;
        }
    }

    // ---- cok-net -----------------------------------------------------------------------------------------------------------------------------

    private static void Net(CommandCall call)
    {
        string word = call.Word(0);
        if (word is not ("on" or "off")) call.Fail("usage: " + call.Spec?.Usage);
        call.Host.NetOff = word == "off";
        call.Line($"net {word}");
    }

    private static string N(double value) => value.ToString("F4", CultureInfo.InvariantCulture);
}
