using System.Numerics;
using Meitou.Data.Fcs;

namespace MeitouChildrenOfKenshi;

/// <summary>What a read gave: the tables, or the reason the mod must suspend itself for this save (design/state.md 4.4).</summary>
public sealed record StateReadResult(StateTables? Tables, string? Suspended, string? Detail, IReadOnlyList<string> Lines);

/// <summary>
/// Bytes to tables (design/state.md 2.2 and 4.4). It never throws and never returns half-filled tables: the tables are new, and
/// they are handed over only when every section was read. A newer layout that this build may read is read; what it does not know
/// (a section, the tail of a record, a flag) is kept for the next write.
/// </summary>
public static class StateReader
{
    /// <summary>The data is healthy and this build cannot read it. Always suspends; the player is told to update the mod.</summary>
    public const string Newer = "saved by a newer version";

    public const string Damaged = "the saved family data is damaged";

    public static StateReadResult Read(byte[] entry)
    {
        try
        {
            (StateHeader header, List<StateSection> sections) = StateStream.Split(entry);
            var notes = new StateNotes();
            var tables = new StateTables
            {
                ReadModVersion = header.ModVersion,
                ReadSavedDay = header.SavedDay,
                ReadFormat = header.Format,
            };

            var known = new Dictionary<string, StateSection>(StringComparer.Ordinal);
            string? last = null;
            foreach (StateSection section in sections)
            {
                if (StateWriter.Order.Contains(section.Name))
                {
                    if (!known.TryAdd(section.Name, section)) throw new StateDamagedException($"section {section.Name} stands twice");

                    last = section.Name;
                }
                else
                {
                    tables.Unknown.Add(new UnknownSection(section.Name, section.Payload, last));
                }
            }

            // The names first, wherever the section stands: every other section points into it.
            Parse(known, "names", tables, notes, c =>
            {
                int count = c.Count();
                for (int i = 0; i < count; i++) tables.Names.Add(c.Str());
            });
            Parse(known, "people", tables, notes, c => People(c, tables));
            Parse(known, "children", tables, notes, c => Children(c, tables));
            Parse(known, "women", tables, notes, c => Women(c, tables));
            Parse(known, "genes", tables, notes, c => GenesOf(c, tables));
            Parse(known, "npc", tables, notes, c => Npc(c, tables));
            Parse(known, "quest", tables, notes, c => Quest(c, tables));
            Parse(known, "misc", tables, notes, c => Misc(c, tables));
            Parse(known, "kept", tables, notes, c => Kept(c, tables));
            Parse(known, "aged", tables, notes, c => AgedOf(c, tables));

            var lines = new List<string>();
            if (notes.NotFiniteCount > 0)
            {
                lines.Add($"state: {notes.NotFiniteCount} number(s) that are not finite read as absent (first: {notes.FirstNotFinite})");
            }

            return new StateReadResult(tables, null, null, lines);
        }
        catch (StateNewerException e)
        {
            return new StateReadResult(null, Newer, e.Message, []);
        }
        catch (Exception e)
        {
            // Anything else is a stream this build cannot make sense of: the mod suspends and keeps the bytes.
            return new StateReadResult(null, Damaged, e is StateDamagedException ? e.Message : $"{e.GetType().Name}: {e.Message}", []);
        }
    }

    private static void Parse(Dictionary<string, StateSection> known, string name, StateTables tables, StateNotes notes,
        Action<StateCursor> body)
    {
        // A section that is missing was written by an older build: its table stays empty.
        if (!known.TryGetValue(name, out StateSection? section)) return;

        var c = new StateCursor(section.Payload, 0, section.Payload.Length, notes);
        try
        {
            body(c);
        }
        catch (StateDamagedException e)
        {
            throw new StateDamagedException($"section {name}: {e.Message}");
        }

        if (!c.AtEnd) tables.SectionTails[name] = c.Rest();
    }

    // ---- sections ----

    private static void People(StateCursor c, StateTables t)
    {
        int count = c.Count();
        for (int i = 0; i < count; i++)
        {
            StateCursor r = c.Rec();
            var p = new Person(new PersonId(r.Str()));
            p.Name = r.Str(p.Name);
            p.Female = r.OptBool();
            p.RaceKey = r.OptStr();
            p.Father = OptId(r);
            p.Mother = OptId(r);
            p.BornDay = r.OptDouble("people.bornDay");
            p.Dead = r.Bool(false);
            if (!r.AtEnd)
            {
                int known = r.Count();
                if (known > 0) p.Known = [];
                for (int k = 0; k < known; k++) Add(p.Known!, new PersonId(r.Str()), r.Int32(), "people.known");
            }

            p.FatherText = r.OptStr();
            p.MotherText = r.OptStr();
            p.Tail = r.Rest();
            Add(t.People, p.Id, p, "people");
        }

        if (c.AtEnd) return;

        int aliases = c.Count();
        for (int i = 0; i < aliases; i++) Add(t.Aliases, c.Str(), new PersonId(c.Str()), "aliases");
    }

    private static void Children(StateCursor c, StateTables t)
    {
        int count = c.Count();
        for (int i = 0; i < count; i++)
        {
            Child child = ChildRecord(c.Rec(), t);
            Add(t.Children, child.Lasting, child, "children");
        }
    }

    /// <summary>The child record of design/state.md 2.2, the same in the sections <c>children</c> and <c>npc</c>.</summary>
    private static Child ChildRecord(StateCursor r, StateTables t)
    {
        var child = new Child(r.Int64());
        child.Phase = Member<Phase>(r.Byte((byte)child.Phase), "phase");
        child.TemplateId = r.Str(child.TemplateId);
        child.RaceKey = r.Str(child.RaceKey);
        child.Female = r.Bool(false);
        child.HoldBornDay = r.OptDouble("children.holdBornDay");
        child.GrowthBornDay = r.OptDouble("children.growthBornDay");
        child.LastGrowthDay = r.OptDouble("children.lastGrowthDay");
        child.DaysInForce = r.Double(child.DaysInForce, "children.daysInForce");
        child.GrowthDaysOverride = r.OptDouble("children.growthDaysOverride");
        child.RollKind = r.OptInt32() is int kind ? Member<DrawKind>(kind, "rollKind") : null;
        child.RollEntity = r.Int64(child.RollEntity);
        child.RollIndex = r.Int64(child.RollIndex);
        NMap(r, t, child.Rule, "children.rule");
        NMap(r, t, child.Start, "children.start");
        NMap(r, t, child.Target, "children.target");
        NMap(r, t, child.Goal, "children.goal");
        NMap(r, t, child.Stats, "children.stats");
        child.HoldDaysInForce = r.Double(child.HoldDaysInForce, "children.holdDaysInForce");
        child.LastHoldDay = r.OptDouble("children.lastHoldDay");
        child.HoldDaysOverride = r.OptDouble("children.holdDaysOverride");
        child.HoldStatMult = r.OptSingle("children.holdStatMult");
        child.ReleaseDay = r.OptDouble("children.releaseDay");
        child.FollowStartProgress = r.OptSingle("children.followStartProgress");
        child.LastFollowDay = r.OptDouble("children.lastFollowDay");
        NMap(r, t, child.FollowFrom, "children.followFrom");
        NMap(r, t, child.StatBonus, "children.statBonus");
        child.Hair = r.Opt3("children.hair");
        child.Skin = Vec(r.Opt3("children.skin"));
        if (!r.AtEnd)
        {
            int flags = r.Count();
            var seen = new HashSet<string>(StringComparer.Ordinal);
            for (int f = 0; f < flags; f++)
            {
                string name = r.Str();
                if (!seen.Add(name)) throw new StateDamagedException($"the flag {name} stands twice");

                // Only a single member by its own name is a flag of this build; a number or a list of names is not.
                if (Enum.TryParse(name, false, out ChildFlags flag) && flag != ChildFlags.None && flag.ToString() == name
                    && Enum.IsDefined(flag))
                {
                    child.Flags |= flag;
                }
                else
                {
                    child.UnknownFlags.Add(name);
                }
            }
        }

        if (r.RecOrNone() is StateCursor m)
        {
            ChildModelState model = child.Model;
            model.Age = m.Double(model.Age, "children.model.age");
            model.HeldSeen = m.Bool(false);
            model.GrowthR = m.OptDouble("children.model.growthR");
            model.T0 = m.OptDouble("children.model.t0");
            model.HasDrawn = m.Bool(false);
            NMap(m, t, model.Base, "children.model.base");
            model.A0 = m.Double(model.A0, "children.model.a0");
            model.P0 = m.Double(model.P0, "children.model.p0");
            model.HoldR = m.OptDouble("children.model.holdR");
            model.DrawnAge = m.Double(model.DrawnAge, "children.model.drawnAge");
            model.PresetSeen = m.Bool(false);
            model.Tail = m.Rest();
        }

        FaceSkin(r, child, "children.freckles");
        child.GrownBy = Member<GrownBy>(r.Byte(0), "grownBy");
        child.AdultHeadRoll = r.OptDouble("children.adultHeadRoll");
        child.GrownEye = r.Byte(0);
        child.BornHair = r.Opt3("children.bornHair");
        child.InfantDay = r.OptDouble("children.infantDay");
        child.InfantDaysInForce = r.Double(0, "children.infantDaysInForce");
        child.InfantRest = r.Double(0, "children.infantRest");
        child.InfantName = r.OptStr();
        child.RangedOffFor = r.OptInt64();
        child.Tail = r.Rest();
        return child;
    }

    /// <summary>The section <c>npc</c> (design/npc.md 2.2). A save without it never comes here: nobody met, nobody grown, no pause. A child
    /// that stands here and in <c>children</c> too is the same key twice.</summary>
    private static void Npc(StateCursor c, StateTables t)
    {
        StateCursor r = c.Rec();
        t.PausedDay = r.OptDouble("npc.pausedDay");
        if (!r.AtEnd)
        {
            int met = r.Count();
            for (int i = 0; i < met; i++)
            {
                StateCursor x = r.Rec();
                Child child = ChildRecord(x.Rec(), t);
                var part = new NpcPart();
                part.MetDay = x.Double(part.MetDay, "npc.metDay");
                part.AppliedStep = x.Int32(part.AppliedStep);
                part.Former = x.Bool(false);
                part.Shown = x.Bool(false);
                part.Pace = x.Double(part.Pace, "npc.pace");
                part.AwaySince = x.OptDouble("npc.awaySince");
                part.Tail = x.Rest();
                child.Npc = part;
                Add(t.Children, child.Lasting, child, "npc");
            }
        }

        if (!r.AtEnd)
        {
            int grown = r.Count();
            for (int i = 0; i < grown; i++)
            {
                long lasting = r.Int64();
                double day = r.Double();
                if (!double.IsFinite(day))
                {
                    // Choice: a day that is not finite is read as 0 and its entry stays. design/state.md 4.4 reads such a field as absent,
                    // and the maps of sliders then have no entry; here that the entry is there is what a rule asks (it names the Genes
                    // that go with the stranger), and the day alone is the field that cannot be read.
                    r.Note("npc.npcGrown");
                    day = 0;
                }

                Add(t.NpcGrown, lasting, day, "npcGrown");
            }
        }

        t.NpcTail = r.Rest();
    }

    private static void Women(StateCursor c, StateTables t)
    {
        int count = c.Count();
        for (int i = 0; i < count; i++)
        {
            StateCursor r = c.Rec();
            var cycle = new Cycle(r.Int64())
            {
                Offset = r.OptDouble("women.offset"),
                CooldownEnd = r.OptDouble("women.cooldownEnd"),
                ChildCount = r.Int32(0),
            };

            if (r.OptRec() is StateCursor p)
            {
                var pregnancy = new Pregnancy();
                pregnancy.ConceptionDay = p.Double(0, "women.pregnancy.conceptionDay");
                pregnancy.DueDay = p.Double(0, "women.pregnancy.dueDay");
                pregnancy.Father = OptId(p);
                if (p.RecOrNone() is StateCursor father) pregnancy.FatherValues = Parent(father, t);
                pregnancy.OwnStomach = p.OptSingle("women.pregnancy.ownStomach");
                pregnancy.OwnWaist = p.OptSingle("women.pregnancy.ownWaist");
                pregnancy.OwnPosture = p.OptSingle("women.pregnancy.ownPosture");
                if (p.OptRec() is StateCursor mother) pregnancy.MotherValues = Parent(mother, t);
                pregnancy.ChildSeed = p.OptUInt64();
                pregnancy.Tail = p.Rest();
                cycle.Pregnancy = pregnancy;
            }

            if (r.OptRec() is StateCursor s)
            {
                double startHour = s.Double(0, "women.session.startHour");
                long firstHour = s.Int64(0);
                int rolled = s.Int32(0);

                // A session is its man: without him there is none.
                if (s.AtEnd) throw new StateDamagedException("a session without its man");

                cycle.Session = new Session(new PersonId(s.Str()))
                {
                    StartHour = startHour,
                    FirstHour = firstHour,
                    Rolled = rolled,
                    PausedAt = s.OptDouble("women.session.pausedAt"),
                    Tail = s.Rest(),
                };
            }

            cycle.AnnouncedCycle = r.OptInt64();
            cycle.RecoverFrom = r.OptSingle("women.recoverFrom");
            cycle.RecoverDay = r.OptDouble("women.recoverDay");
            cycle.Waiting = Member<Waiting>(r.Byte(0), "waiting");
            cycle.NoticedWindow = r.Int64(cycle.NoticedWindow);
            cycle.NoticedTrying = r.Int64(cycle.NoticedTrying);
            cycle.NoticedWaiting = r.Bool(false);
            NMap(r, t, cycle.OwnShape, "women.ownShape");
            cycle.NoRoomSince = r.OptDouble("women.noRoomSince");
            cycle.DiedAtStep = r.OptInt32();
            cycle.Outside = r.Bool(false);
            cycle.Tail = r.Rest();
            Add(t.Women, cycle.Lasting, cycle, "women");
        }
    }

    private static ParentValues Parent(StateCursor r, StateTables t)
    {
        var v = new ParentValues { Who = OptId(r) };
        v.Name = r.Str(v.Name);
        v.RaceId = r.Str(v.RaceId);
        v.Female = r.Bool(false);
        NMap(r, t, v.Floats, "parentValues.floats");
        v.Skin = Vec(r.Opt3("parentValues.skin"));
        v.Head = r.OptStr();

        // NaN is allowed here and only here: a stat that could not be read.
        for (int i = 0; i < StatNames.Count && !r.AtEnd; i++)
        {
            float stat = r.RawSingle();
            if (float.IsInfinity(stat))
            {
                // Infinite is not "could not be read": it is read as absent, which for a stat is NaN, and noted.
                r.Note("parentValues.stats." + StatNames.All[i]);
                stat = float.NaN;
            }

            v.Stats[i] = stat;
        }
        FaceSkin(r, v, "parentValues.freckles");
        v.GrownEye = r.Byte(0);
        v.Tail = r.Rest();
        return v;
    }

    private static void GenesOf(StateCursor c, StateTables t)
    {
        int count = c.Count();
        for (int i = 0; i < count; i++)
        {
            StateCursor r = c.Rec();
            var g = new Genes(r.Int64());
            NMap(r, t, g.Targets, "genes.targets");
            g.Hair = r.Opt3("genes.hair");
            g.Skin = Vec(r.Opt3("genes.skin"));
            NMap(r, t, g.StatBonus, "genes.statBonus");
            FaceSkin(r, g, "genes.freckles");
            g.Female = r.Bool(false);
            g.MaturedDay = r.Double(0, "genes.maturedDay");
            g.YearDays = r.Double(0, "genes.yearDays");
            g.GrownEye = r.Byte(0);
            g.Tail = r.Rest();
            Add(t.Genes, g.Lasting, g, "genes");
        }
    }

    /// <summary>The section <c>quest</c> (design/content.md 2.1). A save without it never comes here and has an empty quest.
    /// Choice: the two numbers and the two counts stand in the section itself and not in a record, and design/state.md 2.2 gives
    /// its rule for a missing field ("the value a new object has") for records. They are read by the same rule: a section that
    /// ends at the border of one of them leaves the rest as a new quest has it.
    /// Choice: both lists are read as lists, each record as it stands: the same <c>who</c> twice among the requests, or among the
    /// finished transfers, is no damage. <c>who</c> is the field a record cannot be read without; the design does not say whether
    /// it is a key in the sense of design/state.md 4.4 ("the same key twice"). Handler 417002 adds nobody who "is already in
    /// <c>Pending</c>" (content.md 4.2), so this build writes no character twice among the requests. The other way: twice in
    /// <c>Pending</c> is "the same key twice" and suspends the mod, while <c>Done</c> may hold a character twice.</summary>
    private static void Quest(StateCursor c, StateTables t)
    {
        QuestState q = t.Quest;
        q.TakeInRecruiter = c.Int64(0);
        q.TakeInDay = c.Double(0, "quest.takeInDay");
        if (c.AtEnd) return;

        int pending = c.Count();
        for (int i = 0; i < pending; i++)
        {
            StateCursor r = c.Rec();
            var asked = new HandOver { Who = r.Int64() };
            asked.RecordId = r.Str(asked.RecordId);
            asked.Recruiter = r.Int64(0);
            asked.FactionId = r.Str(asked.FactionId);
            asked.AskedDay = r.Double(0, "quest.pending.askedDay");
            asked.Tail = r.Rest();
            q.Pending.Add(asked);
        }

        if (c.AtEnd) return;

        int finished = c.Count();
        for (int i = 0; i < finished; i++)
        {
            StateCursor r = c.Rec();
            var done = new HandOverDone { Who = r.Int64() };
            done.RecordId = r.Str(done.RecordId);
            done.FactionId = r.Str(done.FactionId);
            done.Day = r.Double(0, "quest.done.day");
            done.InRecruiterSquad = r.Bool(false);
            done.Tail = r.Rest();
            q.Done.Add(done);
        }
    }

    private static void Misc(StateCursor c, StateTables t)
    {
        StateCursor r = c.Rec();
        if (!r.AtEnd)
        {
            int seen = r.Count();
            for (int i = 0; i < seen; i++)
            {
                if (!t.Seen.Add(r.Int64())) throw new StateDamagedException("seen: the same key twice");
            }
        }

        t.LastDay = r.OptDouble("misc.lastDay");
        t.LastHour = r.OptDouble("misc.lastHour");
        if (!r.AtEnd)
        {
            int families = r.Count();
            for (int i = 0; i < families; i++)
            {
                long lasting = r.Int64();
                StateCursor f = r.Rec();
                var marks = new FamilyMarks { Done = f.Bool(false) };
                if (!f.AtEnd)
                {
                    int parents = f.Count();
                    for (int p = 0; p < parents; p++)
                    {
                        if (!marks.LinkedParents.Add(new PersonId(f.Str()))) throw new StateDamagedException("linkedParents: the same key twice");
                    }
                }

                if (!f.AtEnd)
                {
                    int kids = f.Count();
                    for (int k = 0; k < kids; k++)
                    {
                        if (!marks.LinkedKids.Add(f.Str())) throw new StateDamagedException("linkedKids: the same key twice");
                    }
                }

                marks.Tail = f.Rest();
                Add(t.Families, lasting, marks, "families");
            }
        }

        t.TestOffsetDays = r.Double(0, "misc.testOffsetDays");
        t.MiscTail = r.Rest();
    }

    private static void Kept(StateCursor c, StateTables t)
    {
        int count = c.Count();
        for (int i = 0; i < count; i++)
        {
            StateCursor r = c.Rec();
            var k = new KeptLook(r.Int64());
            NMap(r, t, k.Floats, "kept.floats");
            k.Skin = Vec(r.Opt3("kept.skin"));
            k.Head = r.OptStr();
            FaceSkin(r, k, "kept.freckles");
            k.TakenDay = r.Double(0, "kept.takenDay");
            k.Tail = r.Rest();
            Add(t.Kept, k.Lasting, k, "kept");
        }
    }

    private static void AgedOf(StateCursor c, StateTables t)
    {
        t.AgedTo = c.OptDouble("aged.agedTo");
        int count = c.Count();
        for (int i = 0; i < count; i++)
        {
            StateCursor r = c.Rec();
            var a = new Aged(r.Int64());
            a.Years = r.Double(0, "aged.years");
            a.Body = r.Double(0, "aged.body");
            a.Heart = r.Double(0, "aged.heart");
            a.Thinned = r.Double(0, "aged.thinned");
            a.InForce = r.Bool(false);
            NMap(r, t, a.Full, "aged.full");
            NMap(r, t, a.BestAge, "aged.bestAge");
            NMap(r, t, a.Low, "aged.low");

            // Choice: a cause this build has no word for is told as a death in sleep: the person is dead of age all the same.
            if (r.Str("") is { Length: > 0 } cause) a.Cause = Enum.TryParse(cause, out NaturalCause known) && Enum.IsDefined(known) ? known : NaturalCause.Asleep;
            a.Away = r.Bool(false);
            NMap(r, t, a.Now, "aged.now");
            a.Pace = r.Double(1, "aged.pace");
            a.LegLost = r.Bool(false);
            a.Race = r.Str("");
            a.Tail = r.Rest();
            Add(t.Aged, a.Lasting, a, "aged");
        }
    }

    // ---- the encodings of design/state.md 2.2 ----

    private static PersonId? OptId(StateCursor r) => r.OptStr() is string text ? new PersonId(text) : null;

    private static Vector3? Vec((float X, float Y, float Z)? value) => value is (float x, float y, float z) ? new Vector3(x, y, z) : null;

    private static void FaceSkin(StateCursor r, ISkinState skin, string what)
    {
        skin.Freckles = r.OptSingle(what);
        skin.Pattern = r.Byte(0);
        skin.BeardShift = unchecked((sbyte)r.Byte(0));
    }

    private static void NMap(StateCursor r, StateTables t, Dictionary<string, float> map, string what)
    {
        if (r.AtEnd) return;

        int count = r.Count();
        var seen = new HashSet<int>();
        for (int i = 0; i < count; i++)
        {
            int index = r.Int32();
            if (index < 0 || index >= t.Names.Count) throw new StateDamagedException($"{what}: name index {index} outside the table of {t.Names.Count}");

            float value = r.RawSingle();
            string name = t.Names[index];
            if (!seen.Add(index) || map.ContainsKey(name)) throw new StateDamagedException($"{what}: the same key twice ({name})");

            // A number that is not finite is read as absent: the name gets no entry.
            if (float.IsFinite(value)) map[name] = value;
            else r.Note(what + "." + name);
        }
    }

    private static void Map<T>(StateCursor r, Dictionary<string, T> map, Func<StateCursor, T> value, string what)
    {
        if (r.AtEnd) return;

        for (int left = r.Count(); left > 0; left--) Add(map, r.Str(), value(r), what);
    }

    private static T Member<T>(int value, string what) where T : struct, Enum
    {
        var member = (T)Enum.ToObject(typeof(T), value);
        if (!Enum.IsDefined(member)) throw new StateDamagedException($"{what}: {value} is outside its values");

        return member;
    }

    private static void Add<TKey, TValue>(IDictionary<TKey, TValue> table, TKey key, TValue value, string what)
    {
        if (!table.TryAdd(key, value)) throw new StateDamagedException($"{what}: the same key twice ({key})");
    }
}
