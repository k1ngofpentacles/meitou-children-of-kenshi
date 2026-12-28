using System.Numerics;
using Meitou.Content;
using Meitou.Data;
using Meitou.Simulation;
using Meitou.Simulation.Locks;
using Meitou.Simulation.Movement;
using Meitou.Simulation.Navigation;
using Meitou.Simulation.Population;

namespace MeitouChildrenOfKenshi;

/// <summary>
/// The place on free floor beside a bed: of a child that joins while it lies in one (design/look.md section 7, row 15),
/// and of whoever gets up from the inner place of the Couple Bed (<see cref="CoupleBed.Install"/>). The
/// engine leaves whoever gets up where he lay, unless the bed has cut the floor away there (<c>FixtureRegistry.StandBeside</c>). In the game's own
/// raised beds that place is beside the bed already, and the clip alone carries the sleeper onto the mattress; in the inner place of the Couple Bed
/// and on a Camp Bed it is inside the bed, and he stands through the mattress. The floor's mesh does not tell the two apart: whether there is floor
/// in the place hangs on the ground, which can come through the bed on a slope, and on the simulator a placed bed cuts nothing out of the mesh at all;
/// the game cuts it out when the bed is finished. So the bed's own outline is asked, which the engine reads from its collision. Whoever gets up from
/// any other bed, and is no child that joins there, gets up as the engine has it.
/// </summary>
internal sealed class BesideBed(CokWorld world)
{
    /// <summary>
    /// How far off the bed's outline whoever got up stands.
    /// Choice: a little less than the 3.4 to 4.7 that the game's own raised beds have between their outline and the place of the one who gets up.
    /// </summary>
    internal const float Clear = 3;

    /// <summary>
    /// Nobody else's place is nearer than this, a sleeper's in the same bed included, because he gets up there.
    /// Choice: half the width of a grown one and of a child, by the engine's own 4 for a grown one.
    /// </summary>
    internal const float Apart = 6;

    /// <summary>
    /// How far off the bed's outline the floor is asked for that lies at the bed (<see cref="Rim"/>). The floor's mesh has cells 2 wide in the open
    /// (<c>NavBuildSettings.CellSize</c>), so the hole that a bed cuts goes up to that far beyond it. No further than it has to be: a wall that the
    /// bed stands at must not fit in between. The wall of a house that is thin enough for it is told by <see cref="Site.InRoom"/>.
    /// </summary>
    internal const float Touch = 2;

    /// <summary>How far from where it lay a place is looked for: as far as the engine looks for one who has no floor (<c>BedFloorReach</c>).</summary>
    internal const float Reach = 40;

    private const int Step = 2;

    /// <summary>The points of a square grid within reach, the nearest first; of two that are as near always the same one.</summary>
    private static readonly Vector2[] Around =
    [
        .. from x in Enumerable.Range(-(int)Reach / Step, ((int)Reach / Step * 2) + 1)
           from z in Enumerable.Range(-(int)Reach / Step, ((int)Reach / Step * 2) + 1)
           let square = ((x * x) + (z * z)) * Step * Step
           where square <= Reach * Reach
           orderby square, x descending, z descending
           select new Vector2(x * Step, z * Step),
    ];

    private BuildingFootprints? _outlines;

    /// <summary>The line of the first that got up from a Couple Bed is out, and that of the first who found no floor. A matter of the log alone.</summary>
    private bool _upTold, _noneTold;

    /// <summary>The outline of a kind of bed; a test without the game's files gives its own. Null: by the game's collision files.</summary>
    internal Func<string, BuildingFootprint?>? OutlineOf { get; set; }

    /// <summary>
    /// Onto the floor beside the bed in which it woke, and out of it when it still lies there: a bed whose clip runs backwards keeps the sleeper for
    /// a while. It keeps the way it faces: a raised bed's clip has the body to the side of its place, so the engine's blend into standing moves it off
    /// the mattress and not across it.
    /// Choice: where the bed has no outline, or there is no floor beside it, nothing is done here, and it stands where the engine has everybody stand.
    /// One that has been lifted, has gone down again or has an order already is left alone too.
    /// </summary>
    /// <param name="name">The bed's id.</param>
    /// <param name="lay">Where it lay.</param>
    /// <returns>The name of the kind of bed when the child stands beside it.</returns>
    internal string? Stand(World engine, PopulationData data, CharacterId id, string name, Vector3 lay)
    {
        CharacterTable table = engine.Characters;
        if (!table.TryResolveNext(id, out int slot) || table.Cold(slot) is not { CarriedBy.IsNone: true, Medical.Incapacitated: false } cold) return null;
        if (table.Next[slot].Task != (byte)CharacterTask.Idle || engine.Fixtures.Find(name) is not { } bed || Outline(data.Db, bed.RecordId) is not { } outline) return null;
        if (cold.InSomething != HeldState.None && (cold.InSomething != HeldState.Bed || cold.InWhat != name)) return null;

        if (Spot(engine.Walkability, lay, About(engine, bed, outline), Others(table, slot, lay)) is not { } spot) return null;

        engine.Fixtures.LeaveBed(engine, id);
        table.Place(slot, spot, table.Next[slot].Yaw);
        return data.Db.Find(bed.RecordId)?.Name ?? bed.RecordId;
    }

    /// <summary>
    /// The same for whoever the engine has just let out of a bed. The place alone is written, as the engine's own <c>StandBeside</c> does, so that an
    /// order which got the sleeper up keeps its task and its path.
    /// Choice: who lay beside the bed already, as in the outer place of the Couple Bed, stands where he lay. One who is knocked out is left alone: he
    /// lies as the engine lays him. So is one who is carried by then or lies in the next bed. Without an outline or a floor it is as in <see cref="Stand"/>.
    /// </summary>
    /// <param name="bed">The bed he has left.</param>
    /// <param name="lay">Where he lay, before the engine looked for a floor.</param>
    internal void Up(World engine, CharacterId id, Fixture bed, Vector3 lay)
    {
        CharacterTable table = engine.Characters;
        if (!table.TryResolveNext(id, out int slot) || table.Cold(slot) is not { CarriedBy.IsNone: true, InSomething: HeldState.None } cold) return;
        if (cold.Medical is { Incapacitated: true } || world.Host.Data is not { } db || Outline(db, bed.RecordId) is not { } outline) return;

        Site site = About(engine, bed, outline);
        if (site.Gap(new Vector2(lay.X, lay.Z)) > 0) return;

        if (Spot(engine.Walkability, lay, site, Others(table, slot, lay)) is not { } spot)
        {
            if (!_noneTold) world.Log($"no floor beside a couple bed: {cold.Name} stands where the engine has it");
            _noneTold = true;
            return;
        }

        table.Next[slot].Position = spot;
        if (!_upTold) world.Log($"first up from a couple bed: {cold.Name} stands beside it");
        _upTold = true;
    }

    /// <summary>What is asked about the bed as it stands in the world.</summary>
    /// <param name="Gap">How far a point is off the bed's outline; 0 within it.</param>
    /// <param name="Rim">The points round the bed whose floor lies at the bed (<see cref="BesideBed.Rim"/>).</param>
    /// <param name="InRoom">Whether a point is in the house the bed is in, or as much outdoors as the bed.</param>
    internal sealed record Site(Func<Vector2, float> Gap, IReadOnlyList<Vector2> Rim, Func<Vector3, bool> InRoom);

    internal static Site About(World engine, Fixture bed, BuildingFootprint outline)
    {
        Quaternion turn = bed.Rotation ?? SimRotation.AroundAxis(Vector3.UnitY, bed.Yaw);

        // The engine's own question for work at a wall (SightMap.InRoomOfSite, #2038 and #2156). A bed that came with a town's house is no site of its
        // own: there the floor round the bed alone decides.
        return new Site(point => outline.Gap(bed.Position, turn, point), Rim(outline.Place(bed.Position, turn)),
            engine.Buildings.Find(bed.Building) is { } site ? at => engine.Sight.InRoomOfSite(site, engine.Sight.PlaceAt(at)) : static _ => true);
    }

    /// <summary>Points all round a bed, <see cref="Touch"/> off its outline and no more than two units from one to the next.</summary>
    /// <param name="hull">The outline as it stands in the world, counter-clockwise, as the engine has it.</param>
    internal static List<Vector2> Rim(Vector2[] hull)
    {
        var rim = new List<Vector2>();
        for (int i = 0; i < hull.Length; i++)
        {
            Vector2 along = hull[(i + 1) % hull.Length] - hull[i];
            int steps = (int)MathF.Ceiling(along.Length() / Step);
            for (int step = 0; step <= steps && steps > 0; step++) rim.Add(hull[i] + (along * step / steps) + (Vector2.Normalize(new Vector2(along.Y, -along.X)) * Touch));
        }

        return rim;
    }

    /// <summary>
    /// The floor nearest to where it lay that is clear of the bed, with nobody near, and to which the floor runs on unbroken from the bed: not behind a
    /// wall, on a table or a storey below. Is there none without somebody near, then one with; null when there is no floor at all.
    /// </summary>
    /// <param name="others">Where the others stand, and where the sleepers would.</param>
    internal static Vector3? Spot(IWalkability walk, Vector3 lay, Site bed, IReadOnlyList<Vector2> others)
    {
        // Not the floor nearest to where it lay: when the bed has cut that away and stands at a wall, the nearest is the ground behind the wall.
        List<Vector3> floors = [.. bed.Rim.Select(FloorAt).OfType<Vector3>()];
        if (floors.Count == 0) return null;

        Vector3? crowded = null;
        foreach (Vector2 step in Around)
        {
            var point = new Vector2(lay.X + step.X, lay.Z + step.Y);
            if (bed.Gap(point) < Clear) continue;

            bool near = others.Any(other => Vector2.DistanceSquared(other, point) < Apart * Apart);
            if (near && crowded is not null) continue;
            if (FloorAt(point) is not { } spot || !floors.Exists(floor => walk.LineOfSight(spot, floor))) continue;
            if (!near) return spot;

            crowded = spot;
        }

        return crowded;

        Vector3? FloorAt(Vector2 point) => walk.IsOnSurface(point.X, point.Y, lay.Y) && walk.TryStand(point.X, point.Y, lay.Y, out float y)
            && MathF.Abs(y - lay.Y) <= MovementSystem.FloorSlack && new Vector3(point.X, y, point.Y) is var at && bed.InRoom(at) ? at : null;
    }

    private static List<Vector2> Others(CharacterTable table, int slot, Vector3 lay)
    {
        var others = new List<Vector2>();
        for (int i = 0; i < table.HighWater; i++)
        {
            if (i == slot || table.Cold(i) is not { CarriedBy.IsNone: true }) continue;

            Vector3 at = table.Next[i].Position;
            if (Vector3.Distance(at, lay) < Reach + Apart) others.Add(new Vector2(at.X, at.Z));
        }

        return others;
    }

    /// <summary>The outline of a kind of bed; null for one without collision, and where the game's folder was not found.</summary>
    private BuildingFootprint? Outline(GameDatabase data, string record)
    {
        if (OutlineOf is { } given) return given(record);
        if (_outlines is null && GameInstall.IsValid(world.Host.InstallRoot)) _outlines = new BuildingFootprints(GameInstall.Open(world.Host.InstallRoot), data, null);

        // Read now and not on the engine's worker: a place that hung on how soon a file is read would not be the same each time.
        return _outlines?.Wait(record);
    }
}
