using System.Numerics;
using Meitou.Data.Characters;

namespace MeitouChildrenOfKenshi;

/// <summary>
/// The body's sculpt (design/look.md 3.5; moved from the patch's <c>BodySculpt</c>, its CHILD-MODEL.md section 20): a table of named look
/// bulges per sex, each on a bone with an offset in the MODEL's axes (+Y up, +Z forward, +X the character's left) from the bone's bind
/// position, a radius, a push, a direction, an age curve of its own and a modulation by the child's inherited adult look. One look layer
/// per age curve, because a layer has one strength (<see cref="LookLayers"/>). Pure; nothing of it is saved.
/// </summary>
internal static class BodySculpt
{
    /// <param name="Sex">0 both, 1 boys, 2 girls.</param>
    /// <param name="Line">An item of the one move of a girl's trunk (<see cref="TrunkMove"/>): its push is not multiplied by the table's gain,
    /// and its radius and stretch are its mark's, one for each mesh family (V166).</param>
    /// <param name="When">"hooks": given only while the move's hooks are in place, "no hooks": only while one is missing (V170); "": always.</param>
    internal sealed record Item(string Name, int Sex, string Bone, Vector3 Offset, float Radius, float Push, Vector3 Direction, Vector3 Stretch,
        string Curve, (string Key, float Gain)[] Mod, float Lo, float Hi, bool Line, string When);

    /// <summary>Age curve ids: Stat = 1 - stature curve, Neu = 1 - neural, PubDown = 1 - pubertal, PubUp = pubertal with its fade, Lin =
    /// linear to 0 at 12, BustDown = 1 - the bust's clock. Neu and Lin have no items today and so no layer; their formulas are
    /// kept for later tables.</summary>
    internal static readonly string[] Curves = ["Stat", "Neu", "PubDown", "PubUp", "Lin", "BustDown"];

    /// <summary>The table, the pairs written out as a left and a right item. The data is <c>gen/look.json</c>, drawn and measured on the
    /// bench, written by <c>gen/gen_look_cs.py</c>.</summary>
    internal static readonly IReadOnlyList<Item> Table = Build();

    private static List<Item> Build()
    {
        var table = new List<Item>();
        foreach (var d in BodySculptData.Items)
        {
            if (!d.Pair)
            {
                table.Add(new Item(d.Name, d.Sex, d.Bone, d.Offset, d.Radius, d.Push, d.Direction, d.Stretch, d.Curve, d.Mod, d.Lo, d.Hi, d.Line, d.When));
                continue;
            }

            table.Add(new Item(d.Name + " L", d.Sex, d.Bone.Replace("{s}", "L"), d.Offset, d.Radius, d.Push, d.Direction, d.Stretch, d.Curve, d.Mod, d.Lo, d.Hi, d.Line, d.When));
            table.Add(new Item(d.Name + " R", d.Sex, d.Bone.Replace("{s}", "R"), new Vector3(-d.Offset.X, d.Offset.Y, d.Offset.Z), d.Radius, d.Push,
                new Vector3(-d.Direction.X, d.Direction.Y, d.Direction.Z), d.Stretch, d.Curve, d.Mod, d.Lo, d.Hi, d.Line, d.When));
        }

        return table;
    }

    /// <summary>
    /// A layer's strength at model age <paramref name="q"/>; 0 for a curve nobody knows. <c>PubUp</c> alone differs from the patch: it
    /// fades out from 16 to 18 (design/look.md 3.5 and 3.9, row D-1; judgement, not data), so that every strength is 0 at maturity.
    /// </summary>
    internal static double Strength(string curve, bool female, double q) => curve switch
    {
        "Stat" => 1 - GrowthCurve.Stature(female, q),
        "Neu" => 1 - GrowthCurve.Neural(female, q),
        "PubDown" => 1 - GrowthCurve.Pubertal(female, q),
        "PubUp" => GrowthCurve.Pubertal(female, q) * (1 - Math.Clamp((q - 16) / 2, 0, 1)),
        "Lin" => Math.Clamp((12 - q) / 9, 0, 1),
        "BustDown" => ChestMorph.Strength(q),
        _ => 0,
    };

    /// <summary>
    /// The item's push for a child: base x gain (none for a line) x the clamped modulation by the child's inherited adult values. A value is the target,
    /// else the goal, else 100: the further anchor rules of design/look.md 3.3 are not used here, so <c>Stomach</c>, which has neither,
    /// never modulates a bulge.
    /// </summary>
    internal static float PushOf(Item item, Child child)
    {
        float m = 1;
        foreach ((string key, float gain) in item.Mod)
        {
            double a = child.Target.TryGetValue(key, out float target) ? target : child.Goal.TryGetValue(key, out float goal) ? goal : 100;
            m += gain * (float)((a - 100) / 15);
        }

        return item.Push * (item.Line ? 1 : BodySculptData.Gain) * Math.Clamp(m, item.Lo, item.Hi);
    }

    /// <summary>The bulges of one curve's layer for a child, in the table's order; empty when the curve has none for the sex.</summary>
    /// <param name="hooks">Whether the one move's hooks are in place (<see cref="TrunkMove.Available"/>): which of the two trunk sets she gets.</param>
    /// <param name="shek">The child's mesh family, whose marks the items of the move carry.</param>
    internal static IReadOnlyList<LookBulge> For(string curve, bool female, Child child, bool hooks, bool shek)
    {
        var list = new List<LookBulge>();
        foreach (Item item in Table)
        {
            if (item.Curve != curve || (item.Sex != 0 && item.Sex != (female ? 2 : 1)) || item.When == (hooks ? "no hooks" : "hooks")) continue;

            if (item.Line)
            {
                TrunkMove.Part part = TrunkMove.PartOf(item.Name, shek);
                list.Add(new LookBulge(item.Bone, item.Offset, part.Radius, PushOf(item, child)) { Stretch = part.Stretch });
                continue;
            }

            list.Add(new LookBulge(item.Bone, item.Offset, item.Radius, PushOf(item, child)) { Direction = item.Direction, Stretch = item.Stretch });
        }

        return list;
    }
}
