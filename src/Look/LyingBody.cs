using System.Collections;
using System.Numerics;
using System.Reflection;
using Meitou.Data.Characters;
using Meitou.Simulation;
using Meitou.Simulation.Ragdolls;

namespace MeitouChildrenOfKenshi;

/// <summary>
/// A body that lies on the ground takes the measures of a look that was written while it lay there (design/look.md section 7, row 15). The engine
/// makes such a body once, with the pose setup of the look the character has then, or had when it was carried before (<c>RagdollSystem.Ragdoll.Setup</c>),
/// and keeps that one until the character is up again; the renderer lowers what it draws by the look the character has now
/// (<c>CharacterRigs.GroundOffset</c>). A bundle is lowered by 4.0 and a child of 3 by 5.8, so a child that joined where it lay was drawn 1.9 too
/// low, half in the ground, which faded over the 0.75 seconds in which the engine blends a lying body into the one that gets up.
/// Not mended, both by reading only (check-claims, 2026-12-26): the host blends from the bones of the tick before, so within the one tick of the
/// joining the body still comes up from below; and from 23 to 31 December the host draws the old look until the new one is ready, for that long too high.
/// </summary>
internal static class LyingBody
{
    private const BindingFlags Any = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;

    private static readonly FieldInfo? Bodies = typeof(RagdollSystem).GetField("_ragdolls", Any);
    private static readonly FieldInfo? Rigs = typeof(RagdollSystem).GetField("_rigs", Any);
    private static readonly Type? Body = Bodies is { FieldType: { IsGenericType: true } bodies } ? bodies.GetGenericArguments()[^1] : null;
    private static readonly FieldInfo? Setup = Body?.GetField("Setup", Any);
    private static readonly FieldInfo? Published = Body?.GetField("Published", Any);

    /// <summary>The first engine member that is not there or not what it was; null when all are.</summary>
    internal static string? Missing =>
        Bodies is null || !typeof(IDictionary).IsAssignableFrom(Bodies.FieldType) ? "RagdollSystem._ragdolls"
        : Rigs?.FieldType != typeof(CharacterRigs) ? "RagdollSystem._rigs"
        : Setup?.FieldType != typeof(CharacterPoseSetup) ? "RagdollSystem.Ragdoll.Setup"
        : Published?.FieldType != typeof(BonePose) ? "RagdollSystem.Ragdoll.Published"
        : null;

    /// <summary>A line at the start only when a member is missing: without them nothing but the picture of that moment is wrong.</summary>
    internal static void Check(Action<string> log)
    {
        if (Missing is { } name) log($"[cok] lying body: {name} not found; a child that joins where it lies is drawn too low until it gets up");
    }

    /// <summary>
    /// The size a body draws each of these bones at, by its sliders, this mod's factors and the muscle and hunger its stats give it, in the bone's axes; 1 for
    /// a bone it lacks, and null where the engine does not tell. The muscle is no part of a pose setup: the renderer lays it on (<c>ApplyBuild</c>), and on a
    /// strong man it makes the upper arm half as thick again.
    /// </summary>
    internal static Vector3[]? SizesOf(World world, CharacterAppearance look, BodyBuild? build, string[] bones)
    {
        if (Missing is not null || world.SystemOf<RagdollSystem>() is not { } system) return null;

        var rigs = (CharacterRigs)Rigs!.GetValue(system)!;
        if (rigs.For(look) is not { Shape: { } plain } setup) return null;

        BodyShapeData shape = build is { } worn && rigs.Reshape(look, worn) is { Shape: { } whole } ? whole : plain;
        return [.. bones.Select(bone => setup.Rig.Handle(bone) is int at ? shape.BoneSize[at] : Vector3.One)];
    }

    /// <summary>
    /// Gives the lying body of a character, when it has one, the pose setup of the look it has now. Its bones and their places stay as they lie.
    /// A look with another skeleton is left to the engine: the body's bones are counted by the one it was made with.
    /// </summary>
    /// <returns>Whether a body has taken new measures.</returns>
    internal static bool TakeLook(World world, CharacterId id)
    {
        if (Missing is not null || world.SystemOf<RagdollSystem>() is not { } system) return false;
        if (!world.Characters.TryResolveNext(id, out int slot) || world.Characters.Cold(slot)?.Appearance is not { } look) return false;
        if (((IDictionary)Bodies!.GetValue(system)!)[id] is not { } body || ((CharacterRigs)Rigs!.GetValue(system)!).For(look) is not { } setup) return false;
        if (Setup!.GetValue(body) is not CharacterPoseSetup old || ReferenceEquals(old, setup) || !ReferenceEquals(old.Rig, setup.Rig)) return false;

        Setup.SetValue(body, setup);

        // The bones of this tick were made before the mod's step, by the old measures. A new object, because the last picture may still read this one.
        if (Published!.GetValue(body) is BonePose bones) Published.SetValue(body, Raised(bones, setup.GroundOffset - old.GroundOffset));
        return true;
    }

    /// <summary>The same bones for a body that is drawn that much lower: their places are told from where it is drawn.</summary>
    private static BonePose Raised(BonePose bones, float by)
    {
        var raised = new BonePose(bones.Set.Length) { Weight = bones.Weight };
        bones.Set.CopyTo(raised.Set, 0);
        bones.Rotation.CopyTo(raised.Rotation, 0);
        for (int i = 0; i < raised.Position.Length; i++) raised.Position[i] = bones.Position[i] + new Vector3(0, by, 0);
        return raised;
    }
}
