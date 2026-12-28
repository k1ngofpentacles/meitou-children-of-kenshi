using System.Globalization;
using System.Numerics;
using Meitou.Simulation;

namespace MeitouChildrenOfKenshi;

/// <summary>
/// Unit 3 of design/npc.md: a met child ages. Every loaded one is looked at in turn, four a tick (4.4); one whose growth has come into another twentieth
/// waits, out of the player's sight if possible, for its turn; and at its turn, one a tick at most, its stats, its look or its race are
/// brought to where its birth day says it stands (4.5), however long it was away. What a child from a save lacks is put back when it is loaded.
/// </summary>
public sealed partial class NpcChildren
{
    /// <summary>How many of the loaded met children a tick looks at (4.4).</summary>
    public const int CheckPerTick = 4;

    /// <summary>How many waiting entries a turn looks at until it has handled one (4.5).</summary>
    public const int DuePerTurn = 8;

    /// <summary>A child within this distance of the player's camera, on the ground plane, waits up to a day before it changes (4.5).</summary>
    public const double UnseenDistance = 2000;

    /// <summary>The next entry of <c>_here</c> to look at.</summary>
    private int _cursor;

    /// <summary>The one rebuild or race change that was handed over and is not finished. <c>Stranger</c> is kept here because the
    /// <see cref="Child"/> can be gone when the turn has to know it (4.6).</summary>
    private (long Lasting, int Step, bool Swap, bool Stranger)? _busy;

    /// <summary>What became of the look <c>_busy</c> waits for: it stands, or it could not be made. Null: the queue has not told yet.</summary>
    private bool? _stands;

    private bool _firstStepTold;

    /// <summary>The world begins anew.</summary>
    private void ForgetTurns() => (_cursor, _busy, _stands, _firstStepTold, _firstGrownTold) = (0, null, null, false, false);

    // ---- who comes back, lines 4 to 7 of the table of 4.5 --------------------------------------------------------------------------

    /// <summary>A met child was loaded: it came back, or the world was.</summary>
    private void Return(CharacterId id, Child child, in GrowthBody body)
    {
        // What the lists still have of it from before it went away: it would stand in them twice, and wait for its place out of sight.
        Unlist(child.Lasting);
        Restore(child);                                                                                     // 4
        if (child.Phase == Phase.Grown)                                                                     // 5
        {
            bool full = IsFull(child, body);
            if (full && child.GrownBy == GrownBy.KenshiMark)
            {
                // The player wrote a line "full" for a child that arrived grown from Kenshi (V74, V197).
                child.GrownBy = GrownBy.Mark;
                world.Touch();
            }

            bool mayGoOn = child.GrownBy == GrownBy.Mark || (child.GrownBy == GrownBy.None && Growth.ChangesRace(world.Races.ByChildRace(child.RaceKey)));
            if (!full && (mayGoOn || LastLookDue(child, body)) && body.RaceId == child.RaceKey) Wait(id, child, world.Clock.Day);
        }
        else if (child.Phase is Phase.Held or Phase.Growing)                                                // 6
        {
            _here.Add((id, child.Lasting));
            if (StepDue(child)) Wait(id, child, world.Clock.Day);
        }
    }

    /// <summary>
    /// Line 4: the bone factors, layers and face skin of a drawn child, which no save of the game holds, at the age it was drawn at.
    /// Choice: asked of <c>Model.HasDrawn</c> and not of <c>Shown</c>, which line 4 names. Shown is true for one that left before its first look too, and such a look
    /// must not get factors; and nothing sets it for a held former child, which the look queue draws by itself.
    /// </summary>
    private void Restore(Child child)
    {
        if (world.Looks.PutBack(child))
            world.Log(string.Create(CultureInfo.InvariantCulture, $"npc restored {Number(child)} age={child.Model.DrawnAge:F1}"));
    }

    private bool IsFull(Child child, in GrowthBody body) =>
        world.Growth.OverrideOf(child.TemplateId.Length > 0 ? child.TemplateId : body.TemplateId) is { Full: true };

    /// <summary>For a child born outside so late that it is growing by now (design/conception.md 3.13): its turn comes as that of one that is back, not
    /// only when it is out of sight.</summary>
    internal void CaughtUp(CharacterId id, Child child)
    {
        if (child.Npc is not null && StepDue(child)) Wait(id, child, world.Clock.Day);
    }

    // ---- the lists -----------------------------------------------------------------------------------------------------------------

    /// <summary>The child waits for its turn; from this day on it is handled in view too.</summary>
    private void Wait(CharacterId id, Child child, double until)
    {
        child.Npc!.WaitUntil = until;
        _due.Enqueue((id, child.Lasting));
    }

    /// <summary>The child leaves both lists.</summary>
    private void Unlist(long lasting)
    {
        for (int i = _here.Count - 1; i >= 0; i--)
        {
            if (_here[i].Lasting == lasting) _here.RemoveAt(i);
        }

        LeaveDue(lasting);
    }

    private void LeaveDue(long lasting)
    {
        for (int i = _due.Count; i > 0; i--)
        {
            if (_due.Dequeue() is var entry && entry.Lasting != lasting) _due.Enqueue(entry);
        }

        if (world.Children.GetValueOrDefault(lasting)?.Npc is { } part) part.WaitUntil = double.NaN;
    }

    // ---- while it is loaded (4.4) ----------------------------------------------------------------------------------------------------

    /// <summary>Up to four of the loaded children, from the cursor on, none of them twice.</summary>
    private void CheckHere(IGrowthWorld growth)
    {
        if (_cursor >= _here.Count) _cursor = 0;
        int start = _cursor;
        bool round = false;
        for (int left = Math.Min(CheckPerTick, _here.Count); left > 0; left--)
        {
            if (_cursor >= _here.Count) (_cursor, round) = (0, true);
            (CharacterId id, long lasting) = _here[_cursor];
            bool stays = false;
            try
            {
                stays = Check(growth, id, lasting);
            }
            catch (Exception e)
            {
                world.Failed("a met child of the world", e);
                LeaveDue(lasting);
            }

            if (stays)
            {
                _cursor++;
                continue;
            }

            // The last one takes its place. Behind the start of a round that began anew stand those already looked at in this tick.
            int last = _here.Count - 1;
            _here[_cursor] = _here[last];
            _here.RemoveAt(last);
            if (round && last >= start) _cursor++;
        }
    }

    /// <summary>One child: whether it stays on the list. One whose step is due is put among those that wait; nothing is computed yet.</summary>
    private bool Check(IGrowthWorld growth, CharacterId id, long lasting)
    {
        if (growth.Body(id) is not { Player: false, Dead: false } || !world.Children.TryGetValue(lasting, out Child? child)           // 1
            || child is { Npc: null } or { Phase: Phase.Grown })
            return false;

        if (StepDue(child)) Wait(id, child, world.Clock.Day + 1);                                           // 7
        return true;
    }

    /// <summary>
    /// Points 2 to 6 of 4.4: whether the child has come to a step that is not applied yet and is not waiting for it.
    /// Choice: with the setting off for a former child too. 4.4 names the stranger alone; 4.8 has "no step is applied" and "A former child
    /// stops changing", and the page of the settings "Off: they stay as they are".
    /// </summary>
    private bool StepDue(Child child) =>
        world.Settings.NpcChildren                                                                          // 2
        && child.Phase == Phase.Growing                                                                     // 3
        && world.Growth.Progress(child) is double t                                                         // 4
        && double.IsNaN(child.Npc!.WaitUntil) && _busy?.Lasting != child.Lasting                            // 5
        && (t >= 1 || StepOf(t) > child.Npc.AppliedStep);                                                   // 6

    // ---- the turn (4.5) --------------------------------------------------------------------------------------------------------------

    /// <summary>From the look queue, in step 5: it is done with a look. Read by the turn, in step 6 of the same tick.</summary>
    internal void LookDone(long lasting, LookReason reason, bool applied)
    {
        // Of a former child held in Early Childhood too, whose looks the queue asks for by itself (4.7).
        if (applied && world.Children.GetValueOrDefault(lasting)?.Npc is { Shown: false } part)
        {
            part.Shown = true;
            world.Touch();
        }

        if (_busy is { Swap: false } busy && busy.Lasting == lasting) _stands = applied || world.Looks.WasSame;
    }

    /// <summary>At most one rebuild or race change is under way at a time, and the player's own children go first.</summary>
    private void TakeTurn(IGrowthWorld growth, INpcWorld engine)
    {
        if (_busy is { } busy)                                                                              // 1
        {
            if (!Finished(growth, busy)) return;

            (_busy, _stands) = (null, null);
        }

        // With the setting off what was begun is finished, and nothing is begun (4.8).
        if (!world.Settings.NpcChildren || !world.Looks.IsEmpty) return;                                    // 2

        for (int left = Math.Min(DuePerTurn, _due.Count); left > 0; left--)                                 // 3
        {
            (CharacterId id, long lasting) = _due.Dequeue();
            if (world.Children.GetValueOrDefault(lasting) is not { Npc: { } part } child) continue;

            // Whose it is is asked of the world: one that joined the player in this very tick has its part until the next.
            if (growth.Body(id) is not { Player: false, Dead: false } body)
            {
                part.WaitUntil = double.NaN;
                continue;
            }

            if (InHandOver(lasting) || InSight(engine, id, part))
            {
                _due.Enqueue((id, lasting));
                continue;
            }

            part.WaitUntil = double.NaN;
            try
            {
                Handle(id, child, body);
            }
            catch (Exception e)
            {
                // Not tried again until it is loaded anew: one broken record must not fail every few ticks (5).
                world.Failed("a step of a child of the world", e);
                Unlist(lasting);
                (_busy, _stands) = (null, null);
            }

            return;
        }
    }

    /// <summary>Step 1: whether what was handed over is over, and what follows from it.</summary>
    private bool Finished(IGrowthWorld growth, (long Lasting, int Step, bool Swap, bool Stranger) busy)
    {
        Child? child = world.Children.GetValueOrDefault(busy.Lasting);
        if (busy.Swap)
        {
            // Under way until growth has finished it, given it up, or found the character dead or gone; also while finishing it throws (growth.md 3.7).
            if (world.Growth.SwapUnderWay(busy.Lasting)) return false;

            // Finished on the body: the genes of a stranger are found again by this entry when the body is gone (4.6). One that lives has it from
            // CameOfAge already; one that died in the tick of its race change never came of age, and gets it here, without a name and a line.
            if (busy.Stranger && child is null && growth.Find(busy.Lasting) is { IsNone: false } id && growth.Body(id) is { } body
                && world.Races.ByChildRace(body.RaceId) is null && world.NpcGrown.TryAdd(busy.Lasting, world.Clock.Day))
                world.Touch();
            return true;
        }

        if (_stands is not bool stands)
        {
            // Nobody will tell of an entry that is no longer there: its look was written or taken back outside the queue. The child
            // stays on the list and comes up again if a step is still due.
            return world.Looks.Waiting(busy.Lasting) is null;
        }

        if (child?.Npc is not { } part) return true;
        if (!stands)
        {
            // Tried again when it is next loaded.
            Unlist(busy.Lasting);
            return true;
        }

        (part.AppliedStep, part.Shown) = (busy.Step, true);
        world.Touch();
        world.Log(string.Create(CultureInfo.InvariantCulture,
            $"npc step {Number(child)} step={busy.Step} t={world.Growth.Progress(child) ?? 1:F3} age={child.Model.Age:F1}"));
        if (!_firstStepTold)
        {
            _firstStepTold = true;
            world.Log("first npc-step: " + world.NameOf(busy.Lasting));
        }

        return true;
    }

    /// <summary>The quest is handing the child over: no race change may fall into the middle of it (4.2).</summary>
    private bool InHandOver(long lasting)
    {
        foreach (HandOver asked in world.Quest.Pending)
        {
            if (asked.Who == lasting) return true;
        }

        return false;
    }

    /// <summary>"Out of sight if possible": the child stands near the camera, and its day of waiting is not over. A clock set back ends the wait too.</summary>
    private bool InSight(INpcWorld engine, CharacterId id, NpcPart part)
    {
        double day = world.Clock.Day;
        return day < part.WaitUntil && day >= part.WaitUntil - 1 && engine.View is { } eye && engine.Place(id) is { } at
            && Math.Pow((double)eye.X - at.X, 2) + Math.Pow((double)eye.Y - at.Y, 2) <= UnseenDistance * UnseenDistance;
    }

    /// <summary>One child's turn: points 1 to 4 of step 3.</summary>
    private void Handle(CharacterId id, Child child, in GrowthBody body)
    {
        long lasting = child.Lasting;
        bool stranger = !child.Npc!.Former;
        if (child.Phase == Phase.Grown && body.RaceId == child.RaceKey)                                     // 1
        {
            // It stays a child while a mark "full" stands, and by the one that came with a Kenshi save (4.7; answer 194).
            if (child.GrownBy == GrownBy.KenshiMark || IsFull(child, body)) return;

            if (child.GrownBy == GrownBy.Mark) GrowOn(id, child, body, stranger);
            else if (Growth.ChangesRace(world.Races.ByChildRace(child.RaceKey)))
            {
                world.Growth.SwapMet(id, child);
                _busy = (lasting, StepsPerGrowth - 1, true, stranger);
            }
            else LastLook(child, body, stranger);

            return;
        }

        if (world.Growth.Progress(child) is not double now) return;                                         // 2

        // Choice: no step is due any more, because the clock was set back while it waited: nothing. 4.5 says only that its wait ends then; its numbers would
        // go back to the earlier share, where rule 15 has "the look and ramps stay until the clock has caught up".
        if (now < 1 && StepOf(now) <= child.Npc.AppliedStep) return;

        // 3 and 4. The update can end it: come of age, tagged anew for another race, or, in a race that does not grow, without a Child.
        world.Growth.UpdateMet(id, child);
        if (!world.Children.ContainsKey(lasting))
        {
            Unlist(lasting);
            return;
        }

        if (child.Phase == Phase.Grown)
        {
            if (child.GrownBy == GrownBy.None && Growth.ChangesRace(world.Races.ByChildRace(child.RaceKey))) _busy = (lasting, StepsPerGrowth - 1, true, stranger);
            else LastLook(child, body, stranger);
            return;
        }

        if (world.Growth.Progress(child) is not double t) return;

        if (child.Npc!.Former) world.Follow.Step(child, world.Clock.Day);

        // The look for the present share, not one for each step missed. The child is as old only when that look stands (look.md 3.1, point 7).
        double age = ModelAge.Growing(child.Model, ModelAge.R(world.Hold.Length(child), world.Growth.EffectiveDays(child)), t);
        world.Touch();
        world.Looks.Request(lasting, LookReason.Npc, age: age);
        _busy = (lasting, StepOf(t), false, stranger);
    }

    /// <summary>The mark "full" of a former child has gone: it grows on from where it stands (answer 193), and keeps its look until its next step.</summary>
    private void GrowOn(CharacterId id, Child child, in GrowthBody body, bool stranger)
    {
        // Without an estimate nothing changes, and it is tried again when it is next loaded.
        if (world.Growth.GrowOn(id, child) is not double t0) return;

        if (child.Phase == Phase.Growing)
        {
            child.Npc!.AppliedStep = StepOf(t0);
            _here.Add((id, child.Lasting));
            world.Touch();
        }
        else if (Growth.ChangesRace(world.Races.ByChildRace(child.RaceKey))) _busy = (child.Lasting, StepsPerGrowth - 1, true, stranger);
        else LastLook(child, body, stranger);
    }

    // ---- cok-npc t (6.1) -------------------------------------------------------------------------------------------------------------

    /// <summary>Sets the birth day so that the child stands at this share of its growth now. The reason it could not, or null.</summary>
    internal string? SetShare(long? lasting, double share)
    {
        if (lasting is not long known || world.Children.GetValueOrDefault(known) is not { Npc: not null } child) return "no met child of the world";
        if (world.Growth.Progress(child) is null) return "it is not growing";

        child.GrowthBornDay = GrowthMath.BornDay(world.Growth.DayFor(child), share, child.DaysInForce);
        world.Touch();
        return null;
    }

    /// <summary>The lasting id as a command takes it.</summary>
    private static string Number(Child child) => Number(child.Lasting);

    private static string Number(long lasting) => $"#{unchecked((ulong)lasting)}";

    // ---- the state hash (2.1), and the self-check ----------------------------------------------------------------------------------

    private void AddTurnsTo(ref StateHasher hasher)
    {
        hasher.Add(_cursor);
        hasher.Add(_busy is not null);
        if (_busy is { } busy)
        {
            hasher.Add(busy.Lasting);
            hasher.Add(busy.Step);
            hasher.Add(busy.Swap);
            hasher.Add(busy.Stranger);
        }

        // Told and read within one tick, unless that tick's step 6 threw.
        hasher.Add(_stands is bool stands ? stands ? 2 : 1 : 0);
    }

    /// <summary>The check <c>npc</c> (design/tests.md 4.2, the table of design/npc.md 6.3): a Greenlander met on day 10 at 0.21 of 70 days, and
    /// away from day 12 to day 32, or paused from day 20 to day 40.</summary>
    internal static IEnumerable<string> Check()
    {
        var bad = new List<string>();
        void Is(string what, double got, double expected)
        {
            if (!(Math.Abs(got - expected) <= 0.0005)) bad.Add(string.Create(CultureInfo.InvariantCulture, $"{what}: {got}, expected {expected}"));
        }

        double born = GrowthMath.BornDay(10, 0.21, 70);
        Is("birth day", born, -4.7);
        Is("grown on day", born + 70, 65.3);
        Is("the step at the meeting", StepOf(GrowthMath.Progress(10, born, 70)), 4);
        Is("the step just before day 12.8", StepOf(GrowthMath.Progress(12.7999, born, 70)), 4);
        Is("the step just after day 12.8", StepOf(GrowthMath.Progress(12.8001, born, 70)), 5);
        double t = GrowthMath.Progress(12.8, born, 70);
        Is("the share then", t, 0.25);
        Is("the model age then", ModelAge.Grown(ModelAge.R(35, 70), 0, t), 10.5);
        Is("strength then", GrowthMath.Lerp(1, 1.09, t), 1.0225);
        Is("limbs then", GrowthMath.Lerp(1, 1.4286, t), 1.1072);
        foreach ((double draw, double pace, double back, double share) in new[] { (0.9, 1.2, -8.7, 0.5814), (0, 0.75, 0.3, 0.4529), (0.5, 1, -4.7, 0.5243) })
        {
            string at = string.Create(CultureInfo.InvariantCulture, $" at the pace {pace}");
            Is("the pace of the draw" + at, PaceOf(draw), pace);
            Is("the share while away" + at, GrowthMath.Progress(PacedDay(32, 12, PaceOf(draw)), born, 70), share);
            double after = BornAfter(born, 32, 12, PaceOf(draw));
            Is("birth day after the return" + at, after, back);
            Is("the share after the return" + at, GrowthMath.Progress(32, after, 70), share);
        }

        // The setting off for 20 days: one that stays, and one that has been away since day 12.
        double moved = AfterPause(born, 20, 40), away = AwayAfterPause(12, 20, 40);
        Is("birth day after the pause", moved, 15.3);
        Is("the share after the pause", GrowthMath.Progress(40, moved, 70), GrowthMath.Progress(20, born, 70));
        Is("away since, after the pause", away, 32);
        Is("the share of one that is away, after the pause", GrowthMath.Progress(PacedDay(40, away, 1.2), moved, 70), GrowthMath.Progress(PacedDay(20, 12, 1.2), born, 70));
        return bad;
    }
}
