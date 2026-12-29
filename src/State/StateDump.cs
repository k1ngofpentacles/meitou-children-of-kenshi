using System.Globalization;
using System.Numerics;
using System.Text;
using Meitou.Data.Fcs;

namespace MeitouChildrenOfKenshi;

/// <summary>
/// The answer of <c>cok-state dump</c> (design/state.md 10.2; design/tests.md 3.3): everything the save holds about one character,
/// one saved field per line as <c>table.field = value</c>, under the field names of design/state.md 2.2 and in the order in which
/// <see cref="StateWriter"/> writes them. It reads the tables only.
/// Whoever adds a field to the writer adds it here; <c>tools/cok-offline/StateDumpProof.cs</c> fails until that is done (for the two
/// records of the quest: <c>tools/cok-offline/QuestState.cs</c>).
/// </summary>
public static class StateDump
{
    // Choice: design/tests.md 3.3 gives no text for an optional value that is absent. "none" is what cok-kept writes for it (the row
    // of cok-kept there). A text that really is "none" cannot be told from it.
    private const string None = "none";

    /// <summary>The lines of the character with this lasting id. A table that does not have it gives no line.</summary>
    public static IReadOnlyList<string> Lines(StateTables tables, long lasting)
    {
        var o = new List<string>();
        if (tables.People.TryGetValue(PersonId.Of(lasting), out Person? person)) PersonLines(o, person);
        if (tables.Children.TryGetValue(lasting, out Child? child)) ChildLines(o, child);
        if (tables.Women.TryGetValue(lasting, out Cycle? woman)) WomanLines(o, woman);
        if (tables.Genes.TryGetValue(lasting, out Genes? genes)) GenesLines(o, genes);

        // Choice: a met child of the world has its child record under children, where every child has it, and only what the section npc
        // adds under npc, in that section's place. In the save the record stands inside the section npc; design/tests.md 3.3 does not
        // say how it is named. The other way is npc.child.<field>. The day of a grown stranger is named after its table, as families is.
        // pausedDay is of no character and is not shown, as the clock's fields of misc are not.
        if (child?.Npc is NpcPart part) NpcLines(o, part);
        if (tables.NpcGrown.TryGetValue(lasting, out double grown)) Line(o, "npc.npcGrown", Number(grown));
        QuestLines(o, tables.Quest, lasting);

        // Choice: seen and families are parts of the section misc (design/state.md 2.2) and have no field name for the character's own
        // place in them. They are named after their tables, without "misc", and seen shows the id it holds. They stand where misc
        // stands in the stream, before kept.
        if (tables.Seen.Contains(lasting)) Line(o, "seen.lasting", Lasting(lasting));
        if (tables.Families.TryGetValue(lasting, out FamilyMarks? marks)) FamilyLines(o, marks);
        if (tables.Kept.TryGetValue(lasting, out KeptLook? kept)) KeptLines(o, kept);
        if (tables.Aged.TryGetValue(lasting, out Aged? aged)) AgedLines(o, aged);
        return o;
    }

    // ---- the tables ----

    private static void PersonLines(List<string> o, Person p)
    {
        const string T = "people.";
        Line(o, T + "id", Text(p.Id));
        Line(o, T + "name", Text(p.Name));
        Line(o, T + "female", Flag(p.Female));
        Line(o, T + "raceKey", Text(p.RaceKey));
        Line(o, T + "father", Text(p.Father));
        Line(o, T + "mother", Text(p.Mother));
        Line(o, T + "bornDay", Number(p.BornDay));
        Line(o, T + "dead", Flag(p.Dead));
        Line(o, T + "known", List((p.Known ?? []).OrderBy(k => k.Key).Select(k => Text(k.Key) + "=" + Number(k.Value))));
        Line(o, T + "fatherText", Text(p.FatherText));
        Line(o, T + "motherText", Text(p.MotherText));
        TailLine(o, T, p.Tail);
    }

    private static void ChildLines(List<string> o, Child c)
    {
        const string T = "children.";
        Line(o, T + "lasting", Lasting(c.Lasting));
        Line(o, T + "phase", c.Phase.ToString());
        Line(o, T + "templateId", Text(c.TemplateId));
        Line(o, T + "raceKey", Text(c.RaceKey));
        Line(o, T + "female", Flag(c.Female));
        Line(o, T + "holdBornDay", Number(c.HoldBornDay));
        Line(o, T + "growthBornDay", Number(c.GrowthBornDay));
        Line(o, T + "lastGrowthDay", Number(c.LastGrowthDay));
        Line(o, T + "daysInForce", Number(c.DaysInForce));
        Line(o, T + "growthDaysOverride", Number(c.GrowthDaysOverride));
        Line(o, T + "rollKind", c.RollKind?.ToString() ?? None);
        Line(o, T + "rollEntity", Lasting(c.RollEntity));   // always somebody's lasting id (design/state.md 7.2)
        Line(o, T + "rollIndex", Number(c.RollIndex));
        Line(o, T + "rule", Map(c.Rule));
        Line(o, T + "start", Map(c.Start));
        Line(o, T + "target", Map(c.Target));
        Line(o, T + "goal", Map(c.Goal));
        Line(o, T + "stats", Map(c.Stats));
        Line(o, T + "holdDaysInForce", Number(c.HoldDaysInForce));
        Line(o, T + "lastHoldDay", Number(c.LastHoldDay));
        Line(o, T + "holdDaysOverride", Number(c.HoldDaysOverride));
        Line(o, T + "holdStatMult", Number(c.HoldStatMult));
        Line(o, T + "releaseDay", Number(c.ReleaseDay));
        Line(o, T + "followStartProgress", Number(c.FollowStartProgress));
        Line(o, T + "lastFollowDay", Number(c.LastFollowDay));
        Line(o, T + "followFrom", Map(c.FollowFrom));
        Line(o, T + "statBonus", Map(c.StatBonus));
        Line(o, T + "hair", Three(c.Hair));
        Line(o, T + "skin", Three(c.Skin));
        Line(o, T + "flags", List(StateWriter.FlagNames(c).Select(Text)));

        const string M = T + "model.";
        ChildModelState m = c.Model;
        Line(o, M + "age", Number(m.Age));
        Line(o, M + "heldSeen", Flag(m.HeldSeen));
        Line(o, M + "growthR", Number(m.GrowthR));
        Line(o, M + "t0", Number(m.T0));
        Line(o, M + "hasDrawn", Flag(m.HasDrawn));
        Line(o, M + "base", Map(m.Base));
        Line(o, M + "a0", Number(m.A0));
        Line(o, M + "p0", Number(m.P0));
        Line(o, M + "holdR", Number(m.HoldR));
        Line(o, M + "drawnAge", Number(m.DrawnAge));
        Line(o, M + "presetSeen", Flag(m.PresetSeen));
        TailLine(o, M, m.Tail);

        FaceSkin(o, T, c);
        Line(o, T + "grownBy", c.GrownBy.ToString());
        Line(o, T + "adultHeadRoll", Number(c.AdultHeadRoll));
        Line(o, T + "grownEye", Number(c.GrownEye));
        Line(o, T + "bornHair", Three(c.BornHair));
        Line(o, T + "infantDay", Number(c.InfantDay));
        Line(o, T + "infantDaysInForce", Number(c.InfantDaysInForce));
        Line(o, T + "infantRest", Number(c.InfantRest));

        Line(o, T + "infantName", Text(c.InfantName));
        Line(o, T + "rangedOffFor", c.RangedOffFor is long carrier ? Lasting(carrier) : None);
        TailLine(o, T, c.Tail);
    }

    private static void WomanLines(List<string> o, Cycle c)
    {
        const string T = "women.";
        Line(o, T + "lasting", Lasting(c.Lasting));
        Line(o, T + "offset", Number(c.Offset));
        Line(o, T + "cooldownEnd", Number(c.CooldownEnd));
        Line(o, T + "childCount", Number(c.ChildCount));

        // Choice: an absent record (pregnancy, session, motherValues; "opt rec" in design/state.md 2.2) is one line "none"; one that
        // is there is shown by its fields alone.
        const string P = T + "pregnancy";
        if (c.Pregnancy is Pregnancy p)
        {
            Line(o, P + ".conceptionDay", Number(p.ConceptionDay));
            Line(o, P + ".dueDay", Number(p.DueDay));
            Line(o, P + ".father", Text(p.Father));
            ParentLines(o, P + ".fatherValues.", p.FatherValues);
            Line(o, P + ".ownStomach", Number(p.OwnStomach));
            Line(o, P + ".ownWaist", Number(p.OwnWaist));
            Line(o, P + ".ownPosture", Number(p.OwnPosture));
            if (p.MotherValues is not null) ParentLines(o, P + ".motherValues.", p.MotherValues);
            else Line(o, P + ".motherValues", None);
            Line(o, P + ".childSeed", Number(p.ChildSeed));
            TailLine(o, P + ".", p.Tail);
        }
        else
        {
            Line(o, P, None);
        }

        const string S = T + "session";
        if (c.Session is Session s)
        {
            Line(o, S + ".startHour", Number(s.StartHour));
            Line(o, S + ".firstHour", Number(s.FirstHour));
            Line(o, S + ".rolled", Number(s.Rolled));
            Line(o, S + ".father", Text(s.Father));
            Line(o, S + ".pausedAt", Number(s.PausedAt));
            TailLine(o, S + ".", s.Tail);
        }
        else
        {
            Line(o, S, None);
        }

        Line(o, T + "announcedCycle", Number(c.AnnouncedCycle));
        Line(o, T + "recoverFrom", Number(c.RecoverFrom));
        Line(o, T + "recoverDay", Number(c.RecoverDay));
        Line(o, T + "waiting", c.Waiting.ToString());
        Line(o, T + "noticedWindow", Number(c.NoticedWindow));
        Line(o, T + "noticedTrying", Number(c.NoticedTrying));
        Line(o, T + "noticedWaiting", Flag(c.NoticedWaiting));
        Line(o, T + "ownShape", Map(c.OwnShape));
        Line(o, T + "noRoomSince", Number(c.NoRoomSince));
        Line(o, T + "diedAtStep", Number(c.DiedAtStep));
        Line(o, T + "outside", Flag(c.Outside));
        TailLine(o, T, c.Tail);
    }

    private static void ParentLines(List<string> o, string at, ParentValues v)
    {
        Line(o, at + "who", Text(v.Who));
        Line(o, at + "name", Text(v.Name));
        Line(o, at + "raceId", Text(v.RaceId));
        Line(o, at + "female", Flag(v.Female));
        Line(o, at + "floats", Map(v.Floats));
        Line(o, at + "skin", Three(v.Skin));
        Line(o, at + "head", Text(v.Head));

        // The save has 33 bare numbers. They get their names here, and stay in the order of the save.
        Line(o, at + "stats", List(StatNames.All.Select((name, i) => name + "=" + Number(v.Stats[i]))));
        FaceSkin(o, at, v);
        Line(o, at + "grownEye", Number(v.GrownEye));
        TailLine(o, at, v.Tail);
    }

    private static void GenesLines(List<string> o, Genes g)
    {
        const string T = "genes.";
        Line(o, T + "lasting", Lasting(g.Lasting));
        Line(o, T + "targets", Map(g.Targets));
        Line(o, T + "hair", Three(g.Hair));
        Line(o, T + "skin", Three(g.Skin));
        Line(o, T + "statBonus", Map(g.StatBonus));
        FaceSkin(o, T, g);
        Line(o, T + "female", Flag(g.Female));
        Line(o, T + "maturedDay", Number(g.MaturedDay));
        Line(o, T + "yearDays", Number(g.YearDays));
        Line(o, T + "grownEye", Number(g.GrownEye));
        TailLine(o, T, g.Tail);
    }

    private static void NpcLines(List<string> o, NpcPart n)
    {
        const string T = "npc.";
        Line(o, T + "metDay", Number(n.MetDay));
        Line(o, T + "appliedStep", Number(n.AppliedStep));
        Line(o, T + "former", Flag(n.Former));
        Line(o, T + "shown", Flag(n.Shown));
        Line(o, T + "pace", Number(n.Pace));
        Line(o, T + "awaySince", Number(n.AwaySince));
        TailLine(o, T, n.Tail);
    }

    /// <summary>What the section quest (design/content.md 2.1) holds about this character.
    /// Choice: the quest is no table with a character as its key, and design/tests.md 3.3 does not say what of it belongs to one
    /// character. Shown are the requests and the finished transfers of which the character is the <c>who</c>, each by its fields
    /// in the order of the save, and the two take-in fields for the recruiter they name. A character that stands in several
    /// finished transfers gets the fields of each, one after the other. The lists as a whole are for <c>cok-handover</c>
    /// (design/content.md 11.1).</summary>
    private static void QuestLines(List<string> o, QuestState q, long lasting)
    {
        const string T = "quest.";
        if (lasting != 0 && q.TakeInRecruiter == lasting)
        {
            Line(o, T + "takeInRecruiter", Lasting(q.TakeInRecruiter));
            Line(o, T + "takeInDay", Number(q.TakeInDay));
        }

        const string P = T + "pending.";
        foreach (HandOver asked in q.Pending)
        {
            if (asked.Who != lasting) continue;

            Line(o, P + "who", Lasting(asked.Who));
            Line(o, P + "recordId", Text(asked.RecordId));
            Line(o, P + "recruiter", Lasting(asked.Recruiter));
            Line(o, P + "factionId", Text(asked.FactionId));
            Line(o, P + "askedDay", Number(asked.AskedDay));
            TailLine(o, P, asked.Tail);
        }

        const string D = T + "done.";
        foreach (HandOverDone done in q.Done)
        {
            if (done.Who != lasting) continue;

            Line(o, D + "who", Lasting(done.Who));
            Line(o, D + "recordId", Text(done.RecordId));
            Line(o, D + "factionId", Text(done.FactionId));
            Line(o, D + "day", Number(done.Day));
            Line(o, D + "inRecruiterSquad", Flag(done.InRecruiterSquad));
            TailLine(o, D, done.Tail);
        }
    }

    private static void FamilyLines(List<string> o, FamilyMarks f)
    {
        const string T = "families.";
        Line(o, T + "done", Flag(f.Done));
        Line(o, T + "linkedParents", List(f.LinkedParents.Select(p => Text(p))));
        Line(o, T + "linkedKids", List(f.LinkedKids.Select(Text)));
        TailLine(o, T, f.Tail);
    }

    private static void KeptLines(List<string> o, KeptLook k)
    {
        const string T = "kept.";
        Line(o, T + "lasting", Lasting(k.Lasting));
        Line(o, T + "floats", Map(k.Floats));
        Line(o, T + "skin", Three(k.Skin));
        Line(o, T + "head", Text(k.Head));
        FaceSkin(o, T, k);
        Line(o, T + "takenDay", Number(k.TakenDay));
        TailLine(o, T, k.Tail);
    }

    private static void AgedLines(List<string> o, Aged a)
    {
        const string T = "aged.";
        Line(o, T + "lasting", Lasting(a.Lasting));
        Line(o, T + "years", Number(a.Years));
        Line(o, T + "body", Number(a.Body));
        Line(o, T + "heart", Number(a.Heart));
        Line(o, T + "thinned", Number(a.Thinned));
        Line(o, T + "inForce", Flag(a.InForce));
        Line(o, T + "full", Map(a.Full));
        Line(o, T + "bestAge", Map(a.BestAge));
        Line(o, T + "low", Map(a.Low));
        Line(o, T + "cause", a.Cause.ToString());
        Line(o, T + "away", Flag(a.Away));
        Line(o, T + "now", Map(a.Now));
        Line(o, T + "pace", Number(a.Pace));
        Line(o, T + "legLost", Flag(a.LegLost));
        Line(o, T + "race", Text(a.Race));
        TailLine(o, T, a.Tail);
    }

    private static void FaceSkin(List<string> o, string at, ISkinState skin)
    {
        Line(o, at + "freckles", Number(skin.Freckles));
        Line(o, at + "pattern", Number(skin.Pattern));
        Line(o, at + "beardShift", Number(skin.BeardShift));
    }

    /// <summary>Choice: design/state.md 2.2 saves the bytes a newer build left at the end of a record but lists no field for them.
    /// They are shown in hexadecimal after the record's own fields, and only when there are any.</summary>
    private static void TailLine(List<string> o, string at, byte[] tail)
    {
        if (tail.Length > 0) Line(o, at + "tail", Convert.ToHexString(tail));
    }

    // ---- the values ----

    private static void Line(List<string> o, string field, string value) => o.Add(field + " = " + value);

    /// <summary>The shortest text that reads back as the same number: what .NET writes when no format is given.</summary>
    private static string Number<T>(T value) where T : struct, IFormattable => value.ToString(null, CultureInfo.InvariantCulture);

    private static string Number<T>(T? value) where T : struct, IFormattable => value is T v ? Number(v) : None;

    /// <summary>Unsigned, as in <see cref="PersonId"/> and in <c>#id</c>, so that the ids of a dump can be compared with each other.</summary>
    private static string Lasting(long lasting) => Number(unchecked((ulong)lasting));

    /// <summary>Choice: yes and no, as the other commands of design/tests.md 3 write a yes-or-no value; 3.3 does not say.</summary>
    private static string Flag(bool value) => value ? "yes" : "no";

    private static string Flag(bool? value) => value is bool v ? Flag(v) : None;

    private static string Text(PersonId id) => Text(id.Text);

    private static string Text(PersonId? id) => id is PersonId v ? Text(v) : None;

    /// <summary>A text as it is, but on one line: a line break in a name would read as another field.</summary>
    private static string Text(string? value)
    {
        if (value is null) return None;
        if (!value.Any(Breaks)) return value;

        var text = new StringBuilder();
        foreach (char c in value)
        {
            if (Breaks(c)) text.Append(CultureInfo.InvariantCulture, $"\\u{(int)c:X4}");
            else text.Append(c);
        }

        return text.ToString();
    }

    private static bool Breaks(char c) => char.IsControl(c) || c is '\u2028' or '\u2029';

    /// <summary>Three numbers as <c>x,y,z</c>, the form of <c>cok-kept</c>.</summary>
    private static string Three((float A, float B, float C)? value) =>
        value is (float a, float b, float c) ? $"{Number(a)},{Number(b)},{Number(c)}" : None;

    private static string Three(Vector3? value) => Three(value is Vector3 v ? (v.X, v.Y, v.Z) : ((float, float, float)?)null);

    /// <summary>Sorted by the ordinal order of the names, as the save has them.</summary>
    private static string Map(Dictionary<string, float> map) => Map(map, Number);

    private static string Map<T>(Dictionary<string, T> map, Func<T, string> value) =>
        List(map.OrderBy(e => e.Key, StringComparer.Ordinal).Select(e => Text(e.Key) + "=" + value(e.Value)));

    /// <summary>Choice: the references under one key as <c>target(v0,v1,v2)</c>, in their order, with a blank between them; no text of
    /// the design gives a form for them.</summary>
    private static string References(List<FcsReference> references) =>
        string.Join(' ', references.Select(r => $"{Text(r.TargetStringId)}({Number(r.Value0)},{Number(r.Value1)},{Number(r.Value2)})"));

    /// <summary>Choice: design/tests.md 3.3 asks for one line per saved field, and a map or a set is one field. So it is one line,
    /// <c>[name=value, name=value]</c> or <c>[item, item]</c>, and <c>[]</c> when it is empty.</summary>
    private static string List(IEnumerable<string> items) => "[" + string.Join(", ", items) + "]";
}
