using System.Globalization;
using System.Numerics;
using System.Runtime.InteropServices;
using HarmonyLib;
using Meitou.Data;
using Meitou.Data.Characters;
using Meitou.Simulation;
using Meitou.Simulation.Locks;
using Meitou.Simulation.Movement;
using Meitou.Simulation.Ragdolls;

namespace MeitouChildrenOfKenshi;

/// <summary>
/// <c>cok-drawn</c>: how high above the ground a character's body is drawn, by the sums the renderer makes (<c>CharacterRenderer.Lowering</c> and
/// <c>PoseScratch</c>), so that the simulator, which draws nothing, can tell a body in the ground from one that lies on it (design/look.md section 7,
/// row 15). The simulation's own place says nothing of it: that of a child half in the sand is right.
/// </summary>
internal static class DrawnPlace
{
    private static readonly AccessTools.FieldRef<RagdollSystem, CharacterRigs>? Rigs =
        AccessTools.Field(typeof(RagdollSystem), "_rigs") is { } field ? AccessTools.FieldRefAccess<RagdollSystem, CharacterRigs>(field) : null;

    private static readonly (string Word, string Bone)[] Bones =
        [("root", "Bip01"), ("head", "Bip01 Head"), ("left-foot", "Bip01 L Foot"), ("right-foot", "Bip01 R Foot"), ("left-hand", "Bip01 L Hand"), ("right-hand", "Bip01 R Hand")];

    internal static string Line(World world, CharacterId who)
    {
        if (!world.Characters.TryResolveNext(who, out int slot) || world.Characters.Cold(slot) is not { Appearance: { } look } cold) throw new CommandError("it has no body");
        if (world.SystemOf<RagdollSystem>() is not { } ragdolls || Rigs is null || Rigs(ragdolls).For(look) is not { } setup) throw new CommandError(TestFurniture.NotAvailable);

        CharacterHot hot = world.Characters.Next[slot];
        BonePose? limp = ragdolls.Publish(who);
        bool bed = cold.InSomething == HeldState.Bed;
        float lowering = bed ? -CharacterShape.FeetLiftOf(look.Parts) : setup.GroundOffset;
        PoseScratch pose = setup.Rig.Rent();
        try
        {
            pose.PoseDerived(setup.Shape, CollectionsMarshal.AsSpan(Layers(world, Rigs(ragdolls), setup, cold)), limp, default, bed);
            Matrix4x4 placed = SimRotation.AroundY(hot.Yaw) * Matrix4x4.CreateTranslation(hot.Position - new Vector3(0, lowering, 0));
            float ground = world.Walkability.GroundHeight(hot.Position.X, hot.Position.Z, hot.Position.Y);
            string bones = string.Concat(Bones.Select(bone => setup.Rig.Handle(bone.Bone) is int handle
                ? $" {bone.Word}={Number(Vector3.Transform(pose.DerivedPosition[handle], placed).Y - ground)}" : ""));
            Vector3 hips = setup.Rig.Handle("Bip01") is int root ? Vector3.Transform(pose.DerivedPosition[root], placed) : hot.Position;
            return $"place={Number(hot.Position.Y - ground)} lowered={Number(lowering)} in-bed={(bed ? "yes" : "no")} limp={(limp is null ? "-" : Number(limp.Weight))}{bones} pace={Number(cold.Animation?.Rate ?? 0)} own-pace={Number(world.SystemOf<CokSystem>()?.Cok.Stride.Expected(who) ?? 0)} hips-at={Number(hips.X)} {Number(hips.Z)}";
        }
        finally
        {
            setup.Rig.Return(pose);
        }
    }

    private static List<ActiveLayer> Layers(World world, CharacterRigs rigs, CharacterPoseSetup setup, CharacterCold cold)
    {
        var layers = new List<ActiveLayer>();
        foreach ((LayerDef def, float time) in setup.Fixed) layers.Add(new ActiveLayer(def, time, 1));
        if (cold.Animation is not { } animation || world.Systems.OfType<IAnimationSource>().FirstOrDefault() is not { } source) return layers;

        foreach (AnimationLayer layer in source.Publish(animation, []))
        {
            if (setup.Rig.Layer(rigs.Database, layer.Name, layer.RecordId, setup.Animal) is { } def)
                layers.Add(new ActiveLayer(def, MathF.Max(layer.Time, 0), layer.Weight) { Loops = layer.Loops });
        }

        return layers;
    }

    private static string Number(float value) => value.ToString("0.00", CultureInfo.InvariantCulture);
}
