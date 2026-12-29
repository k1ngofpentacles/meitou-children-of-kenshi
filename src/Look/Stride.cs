using Meitou.Data.Characters;
using Meitou.Simulation;
using Meitou.Simulation.Bodies;

namespace MeitouChildrenOfKenshi;

/// <summary>
/// The stride limit (design/look.md 3.12; answer 492): a small
/// child walks and runs only as fast as its legs carry it, and has its race's whole speed once it is nearly grown.
/// <para>The engine draws a person's steps shorter by its size (<c>Height</c> + <c>Leg length</c> - 1, here the scale) and has the legs swing
/// 2 - scale times as fast as a grown one's at the same speed. The feet then cover scale x (2 - scale) of the ground the body covers: 0.69
/// for a boy of 3. That is the share of its speed a child keeps.</para>
/// <para>The slower speed alone would not end the sliding: the engine's legs follow the speed the body really has, so they would slow down
/// by the same share. So the swing is set to 1 / scale, the engine's own rule for animals. Both together leave the legs of a child at its
/// top speed swinging as fast as before, and the ground passes under it at their pace.</para>
/// <para>The speed is lowered through the engine's modifier table, not by a speed cap: a squad that moves as a group and the stats window
/// read the top speed, and neither knows of a cap. Neither the modifier nor the swing is saved; the first beat after a load sets both.</para>
/// </summary>
internal sealed class Stride(CokWorld world)
{
    /// <summary>The key of the modifiers. Keys are shared by every mod.</summary>
    internal const string Key = "MeitouChildrenOfKenshi.stride";

    /// <summary>From this share on a child has its whole speed. Below it the engine's swing and the true one differ by a hundredth or more.</summary>
    internal const double Full = 0.99;

    /// <summary>Choice: a look scaled below this is no walking child's but a mistake, and is treated as this size.</summary>
    private const double Smallest = 0.2;

    /// <summary>A new look puts the engine's own swing back (<see cref="LookWriter"/>), so the beat is short: a third of a second.</summary>
    private const int BeatTicks = 10, BeatPhase = 3;

    // Whom the limit is on, by lasting id, and the children seen in this beat.
    private readonly HashSet<long> _on = [], _seen = [];
    private World? _engine;
    private bool _told;

    internal void Bind(World engine)
    {
        _engine = engine;
        _on.Clear();
        _swung.Clear();
        _told = false;
    }

    /// <summary>The share of the ground that the feet of a body of this scale cover, as the engine draws them; 1 from a grown body's size on.</summary>
    internal static double Share(double scale)
    {
        if (!(scale < 1)) return 1;

        scale = Math.Max(scale, Smallest);
        double share = scale * (2 - scale);
        return share < Full ? share : 1;
    }

    /// <summary>How fast the legs have to swing for the feet to stand still on the ground; 0 where the engine's own swing is left alone.</summary>
    internal static double Swing(double scale) => Share(scale) < 1 ? 1 / Math.Max(scale, Smallest) : 0;

    /// <summary>
    /// Part of step 5, after the looks. Every child of the mod's that is on its feet: the player's and the met ones of the world. Not an
    /// infant, which is carried, and not one that is grown and still has a child race.
    /// </summary>
    internal void Step()
    {
        if (_engine is not { } engine || engine.Tick % BeatTicks != BeatPhase) return;

        _seen.Clear();
        foreach (Child child in world.Children.Values)
        {
            if (child.Phase is not (Phase.Held or Phase.Growing) || Body(engine, child.Lasting, out CharacterId id) is not { Appearance: { } look } cold) continue;

            double scale = CharacterShape.MovementScaleOf(look), share = Share(scale);
            if (share >= 1) continue;

            _seen.Add(child.Lasting);
            _on.Add(child.Lasting);

            // The table does nothing when the amount stands already.
            ModifierSet modifiers = engine.Modifiers.ForCharacter(id);
            float amount = (float)Math.Round(share, 3);
            modifiers.Set(Key, ModifierTarget.Of(BodyNumber.RunSpeed), ModifierOp.Multiply, amount);
            modifiers.Set(Key, ModifierTarget.Of(BodyNumber.WalkSpeed), ModifierOp.Multiply, amount);
            if (cold.Animation is { } moves) moves.Rate = (float)Swing(scale);
            if (_told) continue;

            _told = true;
            world.Log(FormattableString.Invariant($"first stride limit: {cold.Name} scale {scale:0.###} share {amount:0.###}"));
        }

        Old(engine);
        if (_on.Count == _seen.Count) return;

        foreach (long lasting in _on.Where(on => !_seen.Contains(on)).ToArray())
        {
            // One that is not in the world keeps the entry: the modifiers stay with its body until it comes back.
            if (Body(engine, lasting, out CharacterId id) is not { } cold) continue;

            ModifierSet modifiers = engine.Modifiers.ForCharacter(id);
            modifiers.Remove(Key, ModifierTarget.Of(BodyNumber.RunSpeed), ModifierOp.Multiply);
            modifiers.Remove(Key, ModifierTarget.Of(BodyNumber.WalkSpeed), ModifierOp.Multiply);
            if (cold.Animation is { } moves) moves.Rate = 0;
            _on.Remove(lasting);
        }
    }

    // The old whose legs are set to a pace of their own.
    private readonly HashSet<CharacterId> _swung = [];

    /// <summary>
    /// The old take shorter steps (<see cref="Stoop"/>) and keep their speed, so their legs swing faster by as much, or the feet would slide. The speed itself is left
    /// alone (answer 527, "Quicker steps"); lost athletics slow them already.
    /// </summary>
    private void Old(World engine)
    {
        Dictionary<CharacterId, Bearing> bearings = world.Host.Stoop.Bearings;
        if (bearings.Count == 0 && _swung.Count == 0) return;

        foreach (CharacterId id in _swung.Where(id => !bearings.TryGetValue(id, out Bearing now) || now.LegsWalk >= Full).ToArray())
        {
            if (engine.Characters.TryResolveNext(id, out int slot) && engine.Characters.Cold(slot)?.Animation is { } moves) moves.Rate = 0;
            _swung.Remove(id);
        }

        foreach ((CharacterId id, Bearing bearing) in bearings)
        {
            if (bearing.LegsWalk >= Full || !engine.Characters.TryResolveNext(id, out int slot) || engine.Characters.Cold(slot) is not { Appearance: { } look, Animation: { } moves }) continue;

            moves.Rate = OldSwing(bearing, look, engine.Characters.Next[slot]);
            _swung.Add(id);
        }
    }

    /// <summary>The engine's own swing over the share of a step they take, which is another one walking than running.</summary>
    private static float OldSwing(in Bearing bearing, CharacterAppearance look, in CharacterHot hot)
    {
        double speed = Math.Sqrt(hot.Velocity.X * hot.Velocity.X + hot.Velocity.Z * hot.Velocity.Z), walk = Math.Max(hot.WalkSpeed, 1);
        double running = Math.Clamp((speed - walk) / walk, 0, 1);
        return (float)((2 - CharacterShape.MovementScaleOf(look)) / Math.Max(bearing.LegsWalk + (bearing.LegsRun - bearing.LegsWalk) * running, 0.1));
    }

    /// <summary>The swing the legs of this character should have now: the limit's while it is on, else the engine's own. For <c>cok-drawn</c>.</summary>
    internal float Expected(CharacterId id)
    {
        if (_engine is not { } engine || !engine.Characters.TryResolveNext(id, out int slot) || engine.Characters.Cold(slot) is not { Appearance: { } look } cold) return 0;

        double scale = CharacterShape.MovementScaleOf(look);
        if (_swung.Contains(id) && world.Host.Stoop.Bearings.TryGetValue(id, out Bearing bearing)) return OldSwing(bearing, look, engine.Characters.Next[slot]);

        return !cold.LastingId.IsNone && _on.Contains(Ids.Of(cold.LastingId)) ? (float)Swing(scale) : (float)(2 - scale);
    }

    /// <summary><c>cok-stride</c>: what the limit makes of a character, beside what the engine has for it now.</summary>
    internal string? Line(CharacterId id)
    {
        if (_engine is not { } engine || !engine.Characters.TryResolveNext(id, out int slot) || engine.Characters.Cold(slot) is not { Appearance: { } look } cold) return null;

        double scale = CharacterShape.MovementScaleOf(look);
        bool limited = !cold.LastingId.IsNone && _on.Contains(Ids.Of(cold.LastingId));
        CharacterHot hot = engine.Characters.Next[slot];
        double moving = Math.Sqrt(hot.Velocity.X * hot.Velocity.X + hot.Velocity.Z * hot.Velocity.Z);
        return FormattableString.Invariant(
            $"scale={scale:0.0000} share={(limited ? Share(scale) : 1):0.0000} run={hot.MaxSpeed:0.000} walk={hot.WalkSpeed:0.000} swing={cold.Animation?.Rate ?? 0:0.0000} moving={moving:0.000}");
    }

    private static CharacterCold? Body(World engine, long lasting, out CharacterId id)
    {
        id = engine.LastingIds.Find(Ids.To(lasting));
        return !id.IsNone && engine.Characters.TryResolveNext(id, out int slot) && engine.Characters.Cold(slot) is { Stats: not null } cold ? cold : null;
    }
}
