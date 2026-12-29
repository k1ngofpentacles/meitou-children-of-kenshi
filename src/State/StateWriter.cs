using System.Numerics;
using System.Text;
using Meitou.Data.Fcs;

namespace MeitouChildrenOfKenshi;

/// <summary>Test faults for one write (design/state.md 10.2: <c>cok-state newer</c>, <c>cok-state corrupt</c>).</summary>
public sealed record StateWriteFaults(bool Newer = false, bool CorruptChildren = false);

/// <summary>
/// Tables to bytes (design/state.md 2.2, with the fields of decisions V73, V74, V78 b, V90 and V123). The sections are filled first,
/// collecting names, and the name table is then put in front. It reads the tables only and changes nothing: the state hash calls it too.
/// Numbers are ordered ascending as the <c>int64</c> they are written as, texts ordinal.
/// </summary>
public static class StateWriter
{
    /// <summary>The order of the sections this build writes.</summary>
    public static readonly IReadOnlyList<string> Order = ["names", "people", "children", "women", "genes", "npc", "quest", "misc", "kept", "aged"];

    public static byte[] Write(StateTables tables, string modVersion, double savedDay, StateWriteFaults? faults = null)
    {
        var names = new NameTable(tables.Names);
        var payloads = new Dictionary<string, byte[]>(StringComparer.Ordinal)
        {
            ["people"] = Section(tables, "people", w => People(w, tables)),
            ["children"] = Section(tables, "children", w => Children(w, tables, names)),
            ["women"] = Section(tables, "women", w => Women(w, tables, names)),
            ["genes"] = Section(tables, "genes", w => GenesOf(w, tables, names)),
            ["npc"] = Section(tables, "npc", w => Npc(w, tables, names)),
            ["quest"] = Section(tables, "quest", w => Quest(w, tables)),
            ["misc"] = Section(tables, "misc", w => Misc(w, tables)),
            ["kept"] = Section(tables, "kept", w => Kept(w, tables, names)),
            ["aged"] = Section(tables, "aged", w => AgedOf(w, tables, names)),
        };

        // Last, when every section has named what it uses.
        payloads["names"] = Section(tables, "names", w =>
        {
            w.Write(names.All.Count);
            foreach (string name in names.All) w.Write(name);
        });

        var sections = new List<StateSection>();
        sections.AddRange(tables.Unknown.Where(u => u.After is null).Select(u => new StateSection(u.Name, u.Payload)));
        foreach (string name in Order)
        {
            sections.Add(new StateSection(name, payloads[name]));
            sections.AddRange(tables.Unknown.Where(u => u.After == name).Select(u => new StateSection(u.Name, u.Payload)));
        }

        var header = new StateHeader(StateStream.Format, faults?.Newer == true ? ushort.MaxValue : StateStream.MinReader, modVersion,
            savedDay);
        return StateStream.Join(header, sections, faults?.CorruptChildren == true ? "children" : null);
    }

    private static byte[] Section(StateTables tables, string name, Action<BinaryWriter> body)
    {
        using var stream = new MemoryStream();
        using var w = new BinaryWriter(stream, Encoding.UTF8);
        body(w);
        if (tables.SectionTails.TryGetValue(name, out byte[]? tail)) w.Write(tail);
        w.Flush();
        return stream.ToArray();
    }

    // ---- sections ----

    private static void People(BinaryWriter w, StateTables t)
    {
        w.Write(t.People.Count);
        foreach (Person p in t.People.Values)
        {
            Rec(w, p.Tail, r =>
            {
                Id(r, p.Id);
                r.Write(p.Name);
                Opt(r, p.Female);
                Opt(r, p.RaceKey);
                Opt(r, p.Father);
                Opt(r, p.Mother);
                Opt(r, p.BornDay);
                r.Write(p.Dead);
                r.Write(p.Known?.Count ?? 0);
                foreach ((PersonId who, int depth) in (p.Known ?? []).OrderBy(k => k.Key))
                {
                    Id(r, who);
                    r.Write(depth);
                }

                Opt(r, p.FatherText);
                Opt(r, p.MotherText);
            });
        }

        w.Write(t.Aliases.Count);
        foreach ((string key, PersonId who) in t.Aliases)
        {
            w.Write(key);
            Id(w, who);
        }
    }

    /// <summary>A child with <see cref="Child.Npc"/> set is not among them: it is written in <c>npc</c>, so that none is written twice
    /// (design/npc.md 2.2).</summary>
    private static void Children(BinaryWriter w, StateTables t, NameTable names)
    {
        Child[] own = [.. t.Children.Values.Where(c => c.Npc is null).OrderBy(c => c.Lasting)];
        w.Write(own.Length);
        foreach (Child c in own) ChildRecord(w, c, names);
    }

    /// <summary>The child record of design/state.md 2.2, the same in the sections <c>children</c> and <c>npc</c>.</summary>
    private static void ChildRecord(BinaryWriter w, Child c, NameTable names) => Rec(w, c.Tail, r =>
    {
        r.Write(c.Lasting);
        r.Write((byte)c.Phase);
        r.Write(c.TemplateId);
        r.Write(c.RaceKey);
        r.Write(c.Female);
        Opt(r, c.HoldBornDay);
        Opt(r, c.GrowthBornDay);
        Opt(r, c.LastGrowthDay);
        r.Write(c.DaysInForce);
        Opt(r, c.GrowthDaysOverride);
        Opt(r, (int?)c.RollKind);
        r.Write(c.RollEntity);
        r.Write(c.RollIndex);
        NMap(r, names, c.Rule);
        NMap(r, names, c.Start);
        NMap(r, names, c.Target);
        NMap(r, names, c.Goal);
        NMap(r, names, c.Stats);
        r.Write(c.HoldDaysInForce);
        Opt(r, c.LastHoldDay);
        Opt(r, c.HoldDaysOverride);
        Opt(r, c.HoldStatMult);
        Opt(r, c.ReleaseDay);
        Opt(r, c.FollowStartProgress);
        Opt(r, c.LastFollowDay);
        NMap(r, names, c.FollowFrom);
        NMap(r, names, c.StatBonus);
        Opt3(r, c.Hair);
        Opt3(r, c.Skin);
        Set(r, FlagNames(c));
        Rec(r, c.Model.Tail, m =>
        {
            m.Write(c.Model.Age);
            m.Write(c.Model.HeldSeen);
            Opt(m, c.Model.GrowthR);
            Opt(m, c.Model.T0);
            m.Write(c.Model.HasDrawn);
            NMap(m, names, c.Model.Base);
            m.Write(c.Model.A0);
            m.Write(c.Model.P0);
            Opt(m, c.Model.HoldR);
            m.Write(c.Model.DrawnAge);
            m.Write(c.Model.PresetSeen);
        });
        FaceSkin(r, c);
        r.Write((byte)c.GrownBy);
        Opt(r, c.AdultHeadRoll);
        r.Write(c.GrownEye);
        Opt3(r, c.BornHair);
        Opt(r, c.InfantDay);
        r.Write(c.InfantDaysInForce);
        r.Write(c.InfantRest);
        // The place of the kept look of builds that were never released; without one it was the same byte.
        Opt(r, c.InfantName);
        Opt(r, c.RangedOffFor);
    });

    /// <summary>The names of the flags that are true, with those of a newer build that this one keeps.</summary>
    internal static SortedSet<string> FlagNames(Child c)
    {
        var set = new SortedSet<string>(c.UnknownFlags, StringComparer.Ordinal);
        foreach (ChildFlags flag in Enum.GetValues<ChildFlags>())
        {
            if (flag != ChildFlags.None && c.Has(flag)) set.Add(flag.ToString());
        }

        return set;
    }

    private static void Women(BinaryWriter w, StateTables t, NameTable names)
    {
        w.Write(t.Women.Count);
        foreach (Cycle c in t.Women.Values.OrderBy(c => c.Lasting))
        {
            Rec(w, c.Tail, r =>
            {
                r.Write(c.Lasting);
                Opt(r, c.Offset);
                Opt(r, c.CooldownEnd);
                r.Write(c.ChildCount);
                r.Write(c.Pregnancy is not null);
                if (c.Pregnancy is Pregnancy p)
                {
                    Rec(r, p.Tail, x =>
                    {
                        x.Write(p.ConceptionDay);
                        x.Write(p.DueDay);
                        Opt(x, p.Father);
                        Parent(x, names, p.FatherValues);
                        Opt(x, p.OwnStomach);
                        Opt(x, p.OwnWaist);
                        Opt(x, p.OwnPosture);
                        x.Write(p.MotherValues is not null);
                        if (p.MotherValues is not null) Parent(x, names, p.MotherValues);
                        Opt(x, p.ChildSeed);
                    });
                }

                r.Write(c.Session is not null);
                if (c.Session is Session s)
                {
                    Rec(r, s.Tail, x =>
                    {
                        x.Write(s.StartHour);
                        x.Write(s.FirstHour);
                        x.Write(s.Rolled);
                        Id(x, s.Father);
                        Opt(x, s.PausedAt);
                    });
                }

                Opt(r, c.AnnouncedCycle);
                Opt(r, c.RecoverFrom);
                Opt(r, c.RecoverDay);
                r.Write((byte)c.Waiting);
                r.Write(c.NoticedWindow);
                r.Write(c.NoticedTrying);
                r.Write(c.NoticedWaiting);
                NMap(r, names, c.OwnShape);
                Opt(r, c.NoRoomSince);
                Opt(r, c.DiedAtStep);
                r.Write(c.Outside);
            });
        }
    }

    private static void Parent(BinaryWriter w, NameTable names, ParentValues v) => Rec(w, v.Tail, r =>
    {
        Opt(r, v.Who);
        r.Write(v.Name);
        r.Write(v.RaceId);
        r.Write(v.Female);
        NMap(r, names, v.Floats);
        Opt3(r, v.Skin);
        Opt(r, v.Head);
        for (int i = 0; i < StatNames.Count; i++) r.Write(v.Stats[i]);
        FaceSkin(r, v);
        r.Write(v.GrownEye);
    });

    private static void GenesOf(BinaryWriter w, StateTables t, NameTable names)
    {
        w.Write(t.Genes.Count);
        foreach (Genes g in t.Genes.Values.OrderBy(g => g.Lasting))
        {
            Rec(w, g.Tail, r =>
            {
                r.Write(g.Lasting);
                NMap(r, names, g.Targets);
                Opt3(r, g.Hair);
                Opt3(r, g.Skin);
                NMap(r, names, g.StatBonus);
                FaceSkin(r, g);
                r.Write(g.Female);
                r.Write(g.MaturedDay);
                r.Write(g.YearDays);
                r.Write(g.GrownEye);
            });
        }
    }

    /// <summary>The section <c>npc</c> (design/npc.md 2.2): one record with the day of the pause, the met children of the world and the
    /// strangers that have come of age.
    /// Choice: it is always written, as <c>quest</c> is; without any of the three it is one record of nine zero bytes. design/state.md
    /// 2.2 has "Before that stage the section is not written" and no text says what a build of the stage writes when there is nothing.
    /// The other way is to write it only when it holds something.</summary>
    private static void Npc(BinaryWriter w, StateTables t, NameTable names) => Rec(w, t.NpcTail, r =>
    {
        Opt(r, t.PausedDay);
        Child[] met = [.. t.Children.Values.Where(c => c.Npc is not null).OrderBy(c => c.Lasting)];
        r.Write(met.Length);
        foreach (Child c in met)
        {
            NpcPart part = c.Npc!;
            Rec(r, part.Tail, x =>
            {
                ChildRecord(x, c, names);
                x.Write(part.MetDay);
                x.Write(part.AppliedStep);
                x.Write(part.Former);
                x.Write(part.Shown);
                x.Write(part.Pace);
                Opt(x, part.AwaySince);
            });
        }

        r.Write(t.NpcGrown.Count);
        foreach ((long lasting, double day) in t.NpcGrown.OrderBy(g => g.Key))
        {
            r.Write(lasting);
            r.Write(day);
        }
    });

    /// <summary>The section <c>quest</c> (design/content.md 2.1). Both lists in the order they have, not sorted: the order of the
    /// requests is part of what is saved.
    /// Choice: the section is always written, as every section this build knows is; a quest that holds nothing is two zeros and
    /// two empty lists. design/state.md 2.2 has "not written before that area is built" and content.md 2.1 "A save without the
    /// section gives an empty <c>QuestState</c>": neither says what a build that has the area writes for an empty quest. The other
    /// way is to write the section only when the quest holds something.</summary>
    private static void Quest(BinaryWriter w, StateTables t)
    {
        QuestState q = t.Quest;
        w.Write(q.TakeInRecruiter);
        w.Write(q.TakeInDay);
        w.Write(q.Pending.Count);
        foreach (HandOver asked in q.Pending)
        {
            Rec(w, asked.Tail, r =>
            {
                r.Write(asked.Who);
                r.Write(asked.RecordId);
                r.Write(asked.Recruiter);
                r.Write(asked.FactionId);
                r.Write(asked.AskedDay);
            });
        }

        w.Write(q.Done.Count);
        foreach (HandOverDone done in q.Done)
        {
            Rec(w, done.Tail, r =>
            {
                r.Write(done.Who);
                r.Write(done.RecordId);
                r.Write(done.FactionId);
                r.Write(done.Day);
                r.Write(done.InRecruiterSquad);
            });
        }
    }

    private static void Misc(BinaryWriter w, StateTables t) => Rec(w, t.MiscTail, r =>
    {
        r.Write(t.Seen.Count);
        foreach (long lasting in t.Seen) r.Write(lasting);
        Opt(r, t.LastDay);
        Opt(r, t.LastHour);
        r.Write(t.Families.Count);
        foreach ((long lasting, FamilyMarks marks) in t.Families.OrderBy(f => f.Key))
        {
            r.Write(lasting);
            Rec(r, marks.Tail, x =>
            {
                x.Write(marks.Done);
                x.Write(marks.LinkedParents.Count);
                foreach (PersonId parent in marks.LinkedParents) Id(x, parent);
                Set(x, marks.LinkedKids);
            });
        }

        r.Write(t.TestOffsetDays);
    });

    private static void Kept(BinaryWriter w, StateTables t, NameTable names)
    {
        w.Write(t.Kept.Count);
        foreach (KeptLook k in t.Kept.Values.OrderBy(k => k.Lasting))
        {
            Rec(w, k.Tail, r =>
            {
                r.Write(k.Lasting);
                NMap(r, names, k.Floats);
                Opt3(r, k.Skin);
                Opt(r, k.Head);
                FaceSkin(r, k);
                r.Write(k.TakenDay);
            });
        }
    }

    /// <summary>Those who have aged (design/aging.md 8). An older build keeps the section as bytes.</summary>
    private static void AgedOf(BinaryWriter w, StateTables t, NameTable names)
    {
        Opt(w, t.AgedTo);
        w.Write(t.Aged.Count);
        foreach (Aged a in t.Aged.Values.OrderBy(a => a.Lasting))
        {
            Rec(w, a.Tail, r =>
            {
                r.Write(a.Lasting);
                r.Write(a.Years);
                r.Write(a.Body);
                r.Write(a.Heart);
                r.Write(a.Thinned);
                r.Write(a.InForce);
                NMap(r, names, a.Full);
                NMap(r, names, a.BestAge);
                NMap(r, names, a.Low);
                r.Write(a.Cause.ToString());
                r.Write(a.Away);
                NMap(r, names, a.Now);
                r.Write(a.Pace);
                r.Write(a.LegLost);
                r.Write(a.Race);
            });
        }
    }

    // ---- the encodings of design/state.md 2.2 ----

    /// <summary><c>rec</c>: the byte length, then the fields, then what a newer build had after them.</summary>
    private static void Rec(BinaryWriter w, byte[] tail, Action<BinaryWriter> fields)
    {
        using var stream = new MemoryStream();
        using var r = new BinaryWriter(stream, Encoding.UTF8);
        fields(r);
        r.Write(tail);
        r.Flush();
        w.Write((int)stream.Length);
        w.Write(stream.GetBuffer(), 0, (int)stream.Length);
    }

    private static void Id(BinaryWriter w, PersonId id) => w.Write(id.Text);

    private static void Opt(BinaryWriter w, double? value)
    {
        w.Write(value.HasValue);
        if (value.HasValue) w.Write(value.Value);
    }

    private static void Opt(BinaryWriter w, float? value)
    {
        w.Write(value.HasValue);
        if (value.HasValue) w.Write(value.Value);
    }

    private static void Opt(BinaryWriter w, long? value)
    {
        w.Write(value.HasValue);
        if (value.HasValue) w.Write(value.Value);
    }

    private static void Opt(BinaryWriter w, ulong? value)
    {
        w.Write(value.HasValue);
        if (value.HasValue) w.Write(value.Value);
    }

    private static void Opt(BinaryWriter w, int? value)
    {
        w.Write(value.HasValue);
        if (value.HasValue) w.Write(value.Value);
    }

    private static void Opt(BinaryWriter w, bool? value)
    {
        w.Write(value.HasValue);
        if (value.HasValue) w.Write(value.Value);
    }

    private static void Opt(BinaryWriter w, string? value)
    {
        w.Write(value is not null);
        if (value is not null) w.Write(value);
    }

    private static void Opt(BinaryWriter w, PersonId? value)
    {
        w.Write(value.HasValue);
        if (value.HasValue) Id(w, value.Value);
    }

    private static void Opt3(BinaryWriter w, (float A, float B, float C)? value)
    {
        w.Write(value.HasValue);
        if (value is not (float a, float b, float c)) return;

        w.Write(a);
        w.Write(b);
        w.Write(c);
    }

    private static void Opt3(BinaryWriter w, Vector3? value) =>
        Opt3(w, value is Vector3 v ? (v.X, v.Y, v.Z) : ((float, float, float)?)null);

    private static void FaceSkin(BinaryWriter w, ISkinState skin)
    {
        Opt(w, skin.Freckles);
        w.Write(skin.Pattern);
        w.Write(skin.BeardShift);
    }

    private static void Set(BinaryWriter w, SortedSet<string> items)
    {
        w.Write(items.Count);
        foreach (string item in items) w.Write(item);
    }

    /// <summary><c>map str V</c>: sorted by key, ordinal.</summary>
    private static void Map<T>(BinaryWriter w, Dictionary<string, T> map, Action<BinaryWriter, T> value)
    {
        w.Write(map.Count);
        foreach ((string key, T item) in map.OrderBy(e => e.Key, StringComparer.Ordinal))
        {
            w.Write(key);
            value(w, item);
        }
    }

    /// <summary><c>nmap</c>: sorted by the ordinal order of the text, not by the index.</summary>
    private static void NMap(BinaryWriter w, NameTable names, Dictionary<string, float> map)
    {
        w.Write(map.Count);
        foreach ((string name, float value) in map.OrderBy(e => e.Key, StringComparer.Ordinal))
        {
            w.Write(names.Of(name));
            w.Write(value);
        }
    }

    /// <summary>The name table of one write: the loaded table in its order, new names appended as the sections first use them.</summary>
    private sealed class NameTable
    {
        private readonly List<string> _all;
        private readonly Dictionary<string, int> _index = new(StringComparer.Ordinal);

        public NameTable(IReadOnlyList<string> loaded)
        {
            _all = [.. loaded];
            for (int i = 0; i < _all.Count; i++) _index.TryAdd(_all[i], i);
        }

        public IReadOnlyList<string> All => _all;

        public int Of(string name)
        {
            if (_index.TryGetValue(name, out int index)) return index;

            _all.Add(name);
            _index[name] = _all.Count - 1;
            return _all.Count - 1;
        }
    }
}
