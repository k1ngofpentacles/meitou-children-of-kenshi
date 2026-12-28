using System.Globalization;
using Meitou.Data.Fcs;
using Meitou.Simulation;

namespace MeitouChildrenOfKenshi;

/// <summary>
/// Unit 4c of growth (design/growth.md 3.2; design/faceskin.md 3.1, 3.5): the skin state of a child without parents in this mod,
/// rolled once in its life. <c>Tag</c> and "finish now" roll it in passing; an imported child that is already held or growing passes
/// neither, so it is noted and gets its roll in the first step that may read its look.
/// </summary>
public sealed partial class Growth
{
    // In memory only (2.1): the lasting ids of the held and growing children without a skin state. Noted again after a load.
    private readonly SortedSet<long> _skinless = [];
    private bool _firstSkinTold;

    /// <summary>How many children wait for their skin state.</summary>
    public int SkinsToRoll => _skinless.Count;

    /// <summary>A grown child is never noted: it keeps the face it has (answer 96).</summary>
    private void NoteSkin(Child child)
    {
        if (child is { Phase: Phase.Held or Phase.Growing, Freckles: null }) _skinless.Add(child.Lasting);
    }

    private void NoteSkins()
    {
        _skinless.Clear();
        foreach (Child child in world.Children.Values) NoteSkin(child);
    }

    /// <summary>Growth's part of step 4 for the noted children, in ascending order of lasting id. One that is not loaded stays noted,
    /// and so does one that has just joined: the editor at recruiting may still change the hair and skin the roll reads.</summary>
    private void RollSkins(IGrowthWorld engine)
    {
        foreach (long lasting in _skinless.ToList())
        {
            if (!world.Children.TryGetValue(lasting, out Child? child) || child is not { Phase: Phase.Held or Phase.Growing, Freckles: null })
            {
                _skinless.Remove(lasting);
                continue;
            }

            if (engine.Find(lasting) is not { IsNone: false } id || JustJoined(id) || engine.Body(id) is not { } body) continue;

            _skinless.Remove(lasting);
            world.Guard("the skin state of a child", () =>
            {
                RollSkin(engine, child, body);

                // "A changed skin state" is a reason for a look (design/look.md 3.1 point 3). A child that was never drawn has its
                // first look before it.
                if (child.Model.HasDrawn) world.Looks.Request(lasting, LookReason.Changed);
            });
        }
    }

    /// <summary>
    /// The founder's roll from the hair and skin of the child's look as it is now, or the fixed values of a child made from a body
    /// file. A state that is there is never rolled over, whoever set it, and one that was drawn as a child of the world keeps the state of that drawing
    /// (V225, point 8): it joined without having been met, was released and is tagged later, or a mark kept it a child until now.
    /// </summary>
    internal void RollSkin(IGrowthWorld engine, Child child, in GrowthBody body)
    {
        if (child.Freckles is not null) return;

        FcsRecord? record = engine.LookRecord(body.Id);
        if (StrangerMarks.GiveSkin(record?.Floats ?? body.Look, child))
        {
            SkinGiven(child, body.Name);
            return;
        }

        if (engine.HasBodyFile(body.TemplateId))
        {
            FaceCurves.GiveBodyFileState(world.Dice, child.Lasting, body.Female, child);
        }
        else
        {
            System.Numerics.Vector3? skin = record is not null && record.Vector3S.TryGetValue("Skin Tone", out var tone) ? tone : null;
            FaceCurves.RollFounder(world.Dice, child.Lasting, record?.Floats ?? body.Look ?? child.Rule, skin, child);
        }

        SkinGiven(child, body.Name);
    }

    /// <summary>A child has got its skin state, here or at its birth: it waits for none any more, and the first one is told.</summary>
    internal void SkinGiven(Child child, string name)
    {
        _skinless.Remove(child.Lasting);
        world.Touch();
        if (_firstSkinTold) return;

        // Choice: the text of the line; no design file has one for the roll.
        _firstSkinTold = true;
        world.Log(string.Create(CultureInfo.InvariantCulture, $"first skin state: {name} level={child.Freckles:0.###} pattern={child.Pattern} shift={child.BeardShift}"));
    }

    private void AddSkinsTo(ref StateHasher hasher)
    {
        hasher.Add(_skinless.Count);
        foreach (long lasting in _skinless) hasher.Add(lasting);
    }
}
