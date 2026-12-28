using System.Numerics;
using Meitou.Data.Characters;
using Meitou.Data.Fcs;
using Meitou.Simulation;
using Meitou.Simulation.Carrying;
using Meitou.Simulation.Movement;

namespace MeitouChildrenOfKenshi;

/// <summary>What the rules of a carried infant ask of the engine's world (design/childhood.md 4.12). Asked only in the serial phases.</summary>
internal interface IInfantWorld
{
    /// <summary>Adds every character that is loaded and whose look record has the bundle key, the world's and the dead too, in slot order.</summary>
    void Bundled(List<CharacterId> into);

    /// <summary>For how many seconds more the character is knocked out; 0 for one that is awake or not in the world.</summary>
    float KnockedOutFor(CharacterId id);

    /// <summary>Knocks the character out; a longer running knock-out is kept, and a dead one gets none.</summary>
    void KnockOut(CharacterId id, float seconds);

    /// <summary>Whether it stands alone in a squad of the player's that the player does not lead, as an infant does from its spawn on.</summary>
    bool AloneUnled(CharacterId id);

    /// <summary>Adds those of <paramref name="infants"/> whom a person carries, a stranger too, each with who carries it. One that an animal
    /// carries is left to the game's own way (V121, IN-40).</summary>
    void Carried(IReadOnlyList<CharacterId> infants, List<(CharacterId Infant, CharacterId Carrier)> into);

    /// <summary>Whether somebody carries it, whoever that is: it lies neither on the ground nor in a bed.</summary>
    bool InArms(CharacterId id);

    /// <summary>Hangs a carried body at this place of its carrier's upper arm, in place of the game's own, which the engine writes in every tick
    /// before this mod's step. For the picture alone. False when the engine has given it no place on that arm.</summary>
    bool Hang(CharacterId infant, CarryOnBone place);

    /// <summary>The look record of a character; null for one that is not in the world or has none.</summary>
    FcsRecord? Look(CharacterId id);

    /// <summary>Whether a carrier's task takes her right hand now, so that the hold leaves that arm to the game's clip.</summary>
    bool RightHandBusy(CharacterId carrier);

    /// <summary>The sizes a carrier's bones are drawn at under a child on the hip (<see cref="LyingBody.SizesOf"/>).</summary>
    HipCarry.Build BuildOf(CharacterId carrier);
}

internal sealed class InfantWorld(Func<World?> current) : IInfantWorld
{
    public void Bundled(List<CharacterId> into)
    {
        if (current() is not { } world) return;

        CharacterTable table = world.Characters;
        for (int slot = 0; slot < table.HighWater; slot++)
        {
            if (table.Next[slot].Alive && table.Cold(slot) is { } cold && Bundle.IsOn(CokSystem.RecordOf(cold)))
                into.Add(new CharacterId(slot, table.Next[slot].Generation));
        }
    }

    public float KnockedOutFor(CharacterId id) => Cold(id)?.Medical is { Unconscious: true } medical ? medical.KoTimer : 0;

    public void KnockOut(CharacterId id, float seconds) => Cold(id)?.Medical?.KnockOut(seconds);

    public bool AloneUnled(CharacterId id) =>
        Cold(id) is { IsPlayer: true } cold && current()!.Squads.Find(cold.SquadId) is { Independent: true, Members.Count: 1 };

    public void Carried(IReadOnlyList<CharacterId> infants, List<(CharacterId Infant, CharacterId Carrier)> into)
    {
        foreach (CharacterId id in infants)
        {
            if (Cold(id)?.CarriedBy is { IsNone: false } carrier && Cold(carrier) is { Animal: null }) into.Add((id, carrier));
        }
    }

    public bool InArms(CharacterId id) => Cold(id)?.CarriedBy is { IsNone: false };

    public bool Hang(CharacterId infant, CarryOnBone place)
    {
        if (Cold(infant) is not { CarryAttach: { OnBone: not null } attach } cold) return false;

        cold.CarryAttach = attach with { OnBone = place };
        return true;
    }

    // The build of who was asked about last, one for each carrier: it is asked in every step and changes with a look or a stat alone.
    private readonly Dictionary<CharacterId, (CharacterAppearance Look, BodyBuild? Worn, HipCarry.Build Build)> _builds = [];

    public HipCarry.Build BuildOf(CharacterId carrier)
    {
        if (current() is not { } world || Cold(carrier) is not { Appearance: { } look } cold) return HipCarry.Build.Bare;

        BodyBuild? worn = cold.ShapedBuild;
        if (_builds.TryGetValue(carrier, out var known) && ReferenceEquals(known.Look, look) && (worn is { } now && known.Worn is { } then ? now.Near(then) : worn is null && known.Worn is null)) return known.Build;

        HipCarry.Build build = LyingBody.SizesOf(world, look, worn, HipCarry.Bones) is { } sizes ? new HipCarry.Build(sizes) : HipCarry.Build.Bare;
        if (_builds.Count > 64) _builds.Clear();
        _builds[carrier] = (look, worn, build);
        return build;
    }

    public FcsRecord? Look(CharacterId id) => Cold(id) is { } cold ? CokSystem.RecordOf(cold) : null;

    // Choice: the tasks for which the engine plays a clip of work (AnimationSystem.HeldClip, Meitou 0.52.0), each only while it works, by the public
    // members that method reads: a machine, building and dismantling, prospecting, first aid while kneeling, looting, a turret, bashing and picking a
    // lock; and whoever stands with the clip of an action, as the AI's workers at a machine do, slaves too, and captors at a captive. Sitting, sleeping and
    // a clip another mod plays do not count: no text says whether they should.
    public bool RightHandBusy(CharacterId carrier)
    {
        if (current() is not { } world || carrier.IsNone || !world.Characters.TryResolveNext(carrier, out int slot) || world.Characters.Cold(slot) is not { } cold) return false;

        long last = world.Tick - 1;
        if (cold.BashSwing >= 0 && cold.BashSwing >= last || cold.PickWork.Tick >= 0 && cold.PickWork.Tick >= last) return true;

        return (CharacterTask)world.Characters.Next[slot].Task switch
        {
            CharacterTask.Operate => cold.Operating,
            CharacterTask.Build or CharacterTask.DeliverMaterials or CharacterTask.Dismantle => cold.BuildWorkTick >= 0 && cold.BuildWorkTick >= last,
            CharacterTask.Prospect => true,
            CharacterTask.Treat => cold.TreatKneels,
            CharacterTask.Loot => (!cold.IsPlayer || cold.Foraging) && cold.LiftTime >= 0,
            CharacterTask.Idle => cold.Gunning is not null || cold.ActionClip is not null,
            _ => false,
        };
    }

    private CharacterCold? Cold(CharacterId id) =>
        current() is { } world && !id.IsNone && world.Characters.TryResolveNext(id, out int slot) ? world.Characters.Cold(slot) : null;
}
