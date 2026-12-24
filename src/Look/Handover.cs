using System.Globalization;
using Meitou.Data.Fcs;

namespace MeitouChildrenOfKenshi;

/// <summary>
/// The hand-over at 18 (design/look.md 3.7): bone factors, body maps and layers end, the face skin stays. The engine's race
/// command has just clamped every slider to the adult editor's limits in a new record; the adult look is written from the child's
/// last record and from the anchors its look was drawn from, so the clamping leaves no trace and nothing jumps at the birthday.
/// Whether the adult's mesh is as tall as the child's at equal sliders is measured by the scenarios <c>handover-height-*</c>; the
/// table of heights that 3.7 plans for a difference above 1% is not built.
/// </summary>
internal static class Handover
{
    /// <summary>
    /// Steps 1 and 2 of 3.7. The child's last record is <c>Model.Record</c>. Returns the record written, or null with the reason;
    /// nothing is changed then.
    /// </summary>
    internal static FcsRecord? Apply(CokWorld world, Child child, LookBody body, ILookWorld engine, double? breastMinimum, string? head,
        Action<FcsRecord>? edit, out string? refused)
    {
        FcsRecord? before = child.Model.Record, clamped = body.Record;
        RaceEntry? entry = world.Races.ByChildRace(child.RaceKey);

        // A child the look never met has no values of its own noted, and a slider without a target would be drawn at 100.
        if (child.Model is { HasDrawn: false, Base.Count: 0 } && before is not null) ChildLook.TakeBase(child, entry, before);

        // 1. The look at 18. Null for one found grown at first sight, which has no targets: then only the clamping is undone.
        DrawnLook? last = ChildLook.Compute(child, GrowthCurve.AdultAge, entry, world.Settings.FaceStrength, breastMinimum, []);
        var values = new Dictionary<string, float>(StringComparer.Ordinal);
        foreach ((string name, float value) in last?.Floats ?? new Dictionary<string, float>()) values[name] = value;

        // Choice: a slider with a goal that is in no list of the race and that the model does not know gets the follow's final write
        // (design/growth.md 3.7, step 2). ChildLook.Compute does not draw it, and 3.7 names its floats alone; without this line the
        // final write would reach no look.
        foreach (string name in child.Goal.Keys)
            if (!values.ContainsKey(name) && child.Rule.TryGetValue(name, out float rule)) values[name] = rule;

        // The head the engine picked stays when growth found none.
        head ??= clamped is not null && clamped.Strings.TryGetValue("head", out string? chosen) ? chosen : null;

        // 2. The side: the face skin alone, from the genes on this day, which can be long after the birthday when the race change
        // came late (design/faceskin.md 3.7). Without a skin state, also when there are no genes: what the head asks for (V39b, V113),
        // or nothing.
        SkinSide? skin = world.Genes.TryGetValue(child.Lasting, out Genes? genes) ? FaceSkin.SideFor(genes, world.Clock.Day) : null;
        LookSide side = LookSide.Empty with { Skin = skin ?? FaceSkin.SideFor(head is null ? body.Head : engine.HeadRecord(head), body.Female) };
        FcsRecord? written = engine.Write(body.Id, record =>
        {
            // Choice: 3.7 lists sliders, hair, beard, hair colours and skin tone; the whole record is put back, because race and head
            // are all that the hand-over is to change in it.
            if (before is not null && !ReferenceEquals(before, clamped))
            {
                LookWriter.Fill(record, before);
                LookWriter.DropPatchNumbers(record);
            }

            record.References["race"] = [new FcsReference(body.RaceId, 0, 0, 0)];
            if (body.Female) record.Bools.TryAdd("sex female", true);
            foreach ((string name, float value) in values) record.Floats[name] = value;
            if (head is not null) record.Strings["head"] = head;
            edit?.Invoke(record);
        }, side, out refused);
        if (written is null) return null;

        world.Log($"hand-over: '{body.Name}' Height {Height(before ?? clamped)} -> {Height(written)}, {values.Count} sliders written");
        return written;
    }

    private static string Height(FcsRecord? record) =>
        record is not null && record.Floats.TryGetValue("Height", out float value) ? value.ToString("0.###", CultureInfo.InvariantCulture) : "-";
}
