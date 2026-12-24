using System.Numerics;
using Meitou.Data.Characters;

namespace MeitouChildrenOfKenshi;

/// <summary>
/// The layer <c>Head</c> (design/look.md 3.5; moved from the patch's <c>ChildBulges</c>, regions "The shapes" and "Strengths"): the
/// shape of a small child's head that the sliders cannot reach. Sizes are in the bind pose's units (the mesh as drawn at 100 on every
/// slider: stature 19.2 units), so they follow the bone scales of the child. Pure: who has the layer is the affair of
/// <see cref="LookLayers"/>.
/// </summary>
internal static class HeadShapes
{
    /// <summary>
    /// The bone the head bulges sit on. Its bind position is the neck joint at the base of the head (y 17.4 in the mesh's units, where
    /// the head's vertices span y 17.0 to 19.5, x -1.0 to 0.9 and z -1.0 to 1.4: read from human_male.mesh and human_female.mesh with
    /// the patch's research/fit/ogre.py, the vertices whose strongest bone is Bip01 Head). Offsets below are in that bone's local units
    /// (+Y up, +Z forward): the chin is about y -0.4, the crown +2.1, the cheeks y 0.3 to 0.9.
    /// </summary>
    private const string HeadBone = "Bip01 Head";

    /// <summary>
    /// The face recipe F (the patch's PORT.md answer 40; its pictures research/pictures-model/facevar-*.png, the boy's cheek reworked in
    /// facevar-boy-3-rework.png), at age 3: braincase (rounder, fuller back of the skull), forehead, two cheeks, and for girls a chin
    /// pull (a negative push draws the chin in and up). Pushes differ by sex because the boy's face took less before the cheek made a
    /// crease. These are looked-at values, not data.
    /// </summary>
    private static readonly (float Cheek, float CheekRadius, float Forehead, float Braincase, float Chin) RecipeBoy = (0.14f, 1.0f, 0.15f, 0.25f, 0f);
    private static readonly (float Cheek, float CheekRadius, float Forehead, float Braincase, float Chin) RecipeGirl = (0.30f, 0.8f, 0.22f, 0.35f, -0.15f);

    /// <summary>
    /// The layer's bulges at model age <paramref name="q"/>: 7 for a boy, 5 for a girl. The layer's strength is the skull's
    /// (<see cref="Strength"/>); the cheeks fade on their own line (<see cref="CheekStrength"/>, linear to 0 at 12), so their push
    /// carries the ratio of the two (<see cref="CheekTenths"/>).
    /// </summary>
    internal static IReadOnlyList<LookBulge> For(bool female, double q)
    {
        var r = female ? RecipeGirl : RecipeBoy;
        float cheek = r.Cheek * (CheekTenths(female, q) / 10f);
        var list = new List<LookBulge>
        {
            new(HeadBone, new Vector3(0.55f, 0.4f, 0.55f), r.CheekRadius, cheek) { Direction = new Vector3(0.5f, -0.2f, 1) },
            new(HeadBone, new Vector3(-0.55f, 0.4f, 0.55f), r.CheekRadius, cheek) { Direction = new Vector3(-0.5f, -0.2f, 1) },
            new(HeadBone, new Vector3(0, 1.75f, 0.45f), 0.9f, r.Forehead) { Direction = new Vector3(0, 0.3f, 1) },
            new(HeadBone, new Vector3(0, 1.5f, -0.35f), 1.4f, r.Braincase) { Direction = new Vector3(0, 1, -0.3f) },
        };
        if (!female)
        {
            // The boy's brow ridge and nose bridge pressed back (the patch's PORT.md answer 41; looked at in the game, its scenario face2
            // variant F): the adult male's ridge sets the eyes deep, which no child has.
            list.Add(new LookBulge(HeadBone, new Vector3(0.33f, 1.12f, 0.8f), 0.5f, -0.07f) { Direction = new Vector3(0, 0, 1) });
            list.Add(new LookBulge(HeadBone, new Vector3(-0.33f, 1.12f, 0.8f), 0.5f, -0.07f) { Direction = new Vector3(0, 0, 1) });
            list.Add(new LookBulge(HeadBone, new Vector3(0, 0.95f, 0.9f), 0.4f, -0.05f) { Direction = new Vector3(0, 0, 1) });
        }

        if (r.Chin != 0) list.Add(new LookBulge(HeadBone, new Vector3(0, -0.15f, 0.8f), 0.6f, r.Chin) { Direction = new Vector3(0, -0.4f, 1) });
        return list;
    }

    /// <summary>
    /// The layer's strength: 1 at age 3, 0 at 18, <c>1 - Neural(q)</c>. NOT FROM DATA beyond the 8% at age 3 (the patch's
    /// research/model.md records no other age): the neural curve is the head's own growth curve in the fit, so the shortfall is taken to
    /// fade at its pace.
    /// </summary>
    internal static double Strength(bool female, double q) => 1 - GrowthCurve.Neural(female, q);

    /// <summary>The cheeks' strength: 1 at age 3, linear to 0 at 12 (the instruction of the face pass; not from data).</summary>
    internal static double CheekStrength(double q) => Math.Clamp((12 - q) / 9, 0, 1);

    /// <summary>The cheeks' strength relative to the layer's (the skull's), in tenths, 0 to 20: what the cheek push carries. In
    /// steps, so that the bulge list, and with it the engine's built look, does not change at every age.</summary>
    internal static int CheekTenths(bool female, double q)
    {
        double skull = Strength(female, q);
        return skull < 0.02 ? 0 : (int)Math.Round(Math.Clamp(CheekStrength(q) / skull, 0, 2) * 10);
    }
}
