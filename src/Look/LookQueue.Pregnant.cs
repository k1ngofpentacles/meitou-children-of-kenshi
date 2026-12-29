using System.Globalization;
using Meitou.Data.Fcs;

namespace MeitouChildrenOfKenshi;

/// <summary>
/// The looks of pregnant women, and of those whose shape has not come off yet (design/look.md 3.1, 3.9 C and 4). What is drawn is
/// <see cref="PregnancyShape"/>'s; what was drawn last is <c>Cycle.ShapeStep</c> and <c>Cycle.ShapeRecord</c>. A woman with a
/// <see cref="Child"/> is drawn as that child and passed over here.
/// </summary>
internal sealed partial class LookQueue
{
    // Both in memory only, by lasting id: whom the last step found not loaded, and whose look the load path still wants built.
    private readonly HashSet<long> _womenAway = [], _womenToBuild = [];
    private bool _firstShapeTold;

    /// <summary>The next step runs the hourly tests: for a command that has moved a clock of its own.</summary>
    internal void HourAgain() => _hourSeen = double.NaN;

    /// <summary>
    /// At a conception: nothing is drawn on her yet, so the step is 0 and the first look comes with step 1. If the shape of an earlier
    /// pregnancy is still on her record, its step and her own values stay, and the look that takes it off is that of the new one.
    /// </summary>
    private void Conceived(long lasting)
    {
        if (!_world.Women.TryGetValue(lasting, out Cycle? woman)) return;

        if (woman.OwnShape.Count == 0 && woman.ShapeRecord is null) woman.ShapeStep = 0;
        if (PregnancyShape.Keep(woman)) _world.Touch();
    }

    /// <summary>The part of step 5 for these women. An end needs no event here: a woman without a pregnancy who is still drawn by this file is one to
    /// be undrawn, however the pregnancy ended, and she is asked for in the same step.</summary>
    private void Pregnant(ILookWorld engine, bool hour, HashSet<FcsRecord>? woken)
    {
        FindShaped();
        foreach (long lasting in _order)
        {
            try
            {
                Attend(lasting, _world.Women[lasting], engine, hour, woken);
            }
            catch (Exception e)
            {
                _world.Failed("a pregnant woman's look", e);
            }
        }
    }

    private void FindShaped()
    {
        _order.Clear();
        foreach ((long lasting, Cycle woman) in _world.Women)
            if (PregnancyShape.Draws(woman) && !_world.Children.ContainsKey(lasting)) _order.Add(lasting);
        _order.Sort();
    }

    private void Attend(long lasting, Cycle woman, ILookWorld engine, bool hour, HashSet<FcsRecord>? woken)
    {
        // As for a child (points 1 and 2): a dead one is left as she is, one who has just joined is left alone.
        if (_world.People.Find(lasting) is { Dead: true }) return;
        if (_world.Growth.Engine?.Find(lasting) is not { IsNone: false } id || engine.Look(id) is not { } body)
        {
            _womenAway.Add(lasting);
            return;
        }

        bool back = _womenAway.Remove(lasting);
        if (_world.Growth.JustJoined(id)) return;

        // The load path for one whom Ready did not meet: loaded or imported since, or back with another record than the last one drawn.
        if (woman.ShapeStep < 0 || (back && woman.ShapeRecord is { } last && !ReferenceEquals(body.Record, last))) RestoreShape(woman, body, engine);

        // The hourly test; a clock set back draws the smaller belly again.
        if (hour && PregnancyShape.StepOf(woman, _world.Clock.Day) != woman.ShapeStep) Request(lasting, LookReason.Changed);

        // The end. And a look the load path asked for and the queue dropped. As for a child, one that could not be built is asked for again
        // when the hour turns and not in every step.
        if (woman.Pregnancy is null) AskAgain(LookReason.Changed);
        if (_womenToBuild.Contains(lasting)) AskAgain(LookReason.Load);

        // 2. The record test: whatever another hand has changed, her shape is drawn again from her own values.
        if (woman.ShapeRecord is { } drawn && !ReferenceEquals(body.Record, drawn)) Request(lasting, LookReason.Changed);
        if (woken is not null && (IsIn(woken, body.Record) || IsIn(woken, body.OwnRecord))) Request(lasting, LookReason.Maps);

        void AskAgain(LookReason reason)
        {
            if (!_entries.ContainsKey(lasting) && (hour || !_failLogged.Contains((lasting, reason)))) Request(lasting, reason, force: reason == LookReason.Load);
        }
    }

    /// <summary>In <c>Ready</c>, after the import and the heads of the residents; also for a dead woman, whose body takes the same path.</summary>
    private void ReadyPregnant(ILookWorld engine)
    {
        FindShaped();
        foreach (long lasting in _order)
        {
            _world.Guard("a pregnant woman's look", () =>
            {
                if (_world.Growth.Engine?.Find(lasting) is { IsNone: false } id && engine.Look(id) is { } body) RestoreShape(_world.Women[lasting], body, engine);
            });
        }
    }

    private ShapeLook ShapeOf(Cycle woman, in LookBody body)
    {
        // An imported woman's own values are the originals' stored ones: her record is swollen already.
        if (PregnancyShape.Keep(woman)) _world.Touch();
        ShapeLook look = PregnancyShape.Compute(woman, PregnancyShape.StepOf(woman, _world.Clock.Day, body.Dead), GrownSkin(body));
        return look with { Side = look.Side with { Old = OldOf(body) } };
    }

    /// <summary>The load path (section 4): her breasts and her belly at once, and a rebuild only when one is needed. One whose pregnancy is over
    /// always gets one, which takes the shape off, or on the body of one who died with it draws it once more as it was (V214).</summary>
    private void RestoreShape(Cycle woman, in LookBody body, ILookWorld engine)
    {
        if (body.Record is not { } record) return;

        ShapeLook look = ShapeOf(woman, body);
        LookSides.Put(record, look.Side);
        if (body.OwnRecord is { } own && !ReferenceEquals(own, record)) LookSides.Put(own, look.Side);
        engine.SetBelly(body.Id, look.Belly);
        (woman.ShapeStep, woman.ShapeRecord) = (look.Step, record);

        // The painted navel and the head's sheet are chosen when a look is built, and the engine built this one before the entry was there.
        bool rebuild = woman.Pregnancy is null || look.Side.NavelStep > 0 || FaceSkin.NamesFile(_world.Host.InstallRoot, body.Head, look.Side.Skin) || !look.Written(record);
        if (rebuild)
        {
            _womenToBuild.Add(woman.Lasting);
            Request(woman.Lasting, LookReason.Load, force: true);
        }

        // Choice: the words; design/look.md 6.2 has the line with the age of a child.
        _world.Log(string.Create(CultureInfo.InvariantCulture, $"look restored: '{body.Name}' belly {look.Step}/{PregnancyShape.Steps} rebuild={(rebuild ? "yes" : "no")}"));
    }

    /// <summary>An entry of the queue for such a woman (3.1, point 4). The last look is not kept, so the new one is held against her live
    /// record and side entry and the step drawn last.</summary>
    private bool ServeShape(Cycle woman, Entry entry, LookBody body, ILookWorld engine)
    {
        ShapeLook look = ShapeOf(woman, body);
        bool sameRecord = woman.ShapeRecord is null || ReferenceEquals(body.Record, woman.ShapeRecord);
        if (!entry.Force && sameRecord && look.Step == woman.ShapeStep && body.Record is { } stands && look.Written(stands) && look.Side.SameAs(body.Side ?? LookSide.Empty))
        {
            Drawn(woman, body, look, stands);
            Equal++;
            return false;
        }

        // Choice: the line of an edited child (3.1, "An edited record") is written for her too; no text names it for a pregnancy.
        if (!sameRecord && EditedSliders(look.Floats.Keys, body.Record!, woman.ShapeRecord!) is > 0 and int edited) _world.Log($"look edited: '{body.Name}' {edited} sliders");

        Perf perf = _world.Perf;
        long started = perf.On ? perf.Stamp() : 0, allocated = perf.On ? perf.Allocated() : 0;
        FcsRecord? written = engine.Write(body.Id, record =>
        {
            foreach ((string name, float value) in look.Floats) record.Floats[name] = value;
        }, look.Side, out string? refused);
        if (written is null)
        {
            Failures++;
            if (_failLogged.Add((woman.Lasting, entry.Reason))) _world.Log($"look failed: '{body.Name}' {refused}");
            return false;
        }

        engine.SetBelly(body.Id, look.Belly);
        if (perf.On) perf.Look(perf.Stamp() - started, perf.Allocated() - allocated);
        Drawn(woman, body, look, written);
        Applied++;
        By[entry.Reason] = By.GetValueOrDefault(entry.Reason) + 1;
        if (look.Step > 0 && !_firstShapeTold)
        {
            _firstShapeTold = true;
            _world.Log($"first pregnancy shape: '{body.Name}' belly {look.Step}/{PregnancyShape.Steps}");
        }

        return true;
    }

    /// <summary>What is remembered of a look that is on her now. Without a pregnancy it was the one that took the shape off: her record holds her
    /// own values again, and nothing of the pregnancy is left to remember. Not so of one who died with it: her body has the shape still, and
    /// the next load needs her own values and the step again (V214).</summary>
    private void Drawn(Cycle woman, in LookBody body, ShapeLook look, FcsRecord record)
    {
        _womenToBuild.Remove(woman.Lasting);
        if (woman.Pregnancy is not null || PregnancyShape.KeptByTheDead(woman, body.Dead) is not null)
        {
            (woman.ShapeStep, woman.ShapeRecord) = (look.Step, record);
            return;
        }

        woman.OwnShape.Clear();
        (woman.ShapeStep, woman.ShapeRecord, woman.DiedAtStep) = (-1, null, null);
        _world.Touch();
    }

    /// <summary>How many of the sliders the mod writes another hand has changed since (3.1, "An edited record").</summary>
    private static int EditedSliders(IEnumerable<string> names, FcsRecord live, FcsRecord wrote) =>
        names.Count(name => live.Floats.TryGetValue(name, out float now) != wrote.Floats.TryGetValue(name, out float was) || Math.Abs(now - was) > 0.001f);
}
