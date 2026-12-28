using Meitou.Data;
using Meitou.Data.Characters;
using Meitou.Data.Fcs;
using Meitou.Modding;

namespace MeitouChildrenOfKenshi;

/// <summary>
/// What a carried infant is drawn in, by the third of its carried days its mark says (<see cref="Bundle"/>). A newborn is wrapped: a cloth of the mod's own on the
/// child's skeleton (V247 A; src/Look/gen/make_wrap.py), with the body below the neck not drawn. The two older ones wear clothes of the game (answer 407): a plain
/// shirt with a rag loincloth, then with ragged short trousers. None of it is an item: an item on an infant can be taken by looters, slavers and the police,
/// whom the mod's shut inventory does not bind (V247 A 2). So the engine is handed all of it while it builds the look, and the inventory stays empty.
/// </summary>
internal static class InfantClothes
{
    /// <summary>The game's "Cloth Shirt", "Rag Loincloth" and "Halfpants (ragged)".</summary>
    internal const string Shirt = "1168-gamedata.base", Loincloth = "2308-clothes_v1.mod", Halfpants = "551-gamedata.base";

    internal const string File = "cok_wrap";

    private static readonly GameRecord Item = GameRecord.Synthetic("MeitouChildrenOfKenshi:wrap", FcsRecordType.Item, "baby wrap");
    private static readonly GameRecord Cloth = GameRecord.Local(Spec(), "");

    private static Action<string>? _log;
    private static int _firstLogged;

    private static FcsRecord Spec()
    {
        var spec = new FcsRecord { RecordType = FcsRecordType.MaterialSpecsClothing, Name = "baby wrap", StringId = "MeitouChildrenOfKenshi:wrap-cloth" };
        spec.Filenames["texture map"] = File + ".png";
        return spec;
    }

    /// <summary>Registers the look source that hides what the cloth covers. Only from <c>IMod.Initialize</c>: the engine refuses it later.</summary>
    internal static void Register(ModContext context, Action<string> log)
    {
        _log = log;
        context.AddLookExtras(static asked => Hides(asked.Look));
    }

    private static bool Wrapped(FcsRecord? look) => Bundle.IsOn(look) && Bundle.Drawn(look!) == 1;

    /// <summary>Asked on any thread whenever a look is built: the answer is the record's alone.</summary>
    /// <remarks>The neck stays with the head: without it one looked between the head and the cloth's edge through to the carrier's shirt (the game, 2026-12-27).</remarks>
    internal static LookExtras? Hides(FcsRecord look) => Wrapped(look) ? new LookExtras { HiddenRegions = BodyRegions.All & ~(BodyRegions.Head | BodyRegions.Neck) } : null;

    /// <summary>Before a look is built: what an older infant wears, after everything else that is worn, as the engine takes such a list.</summary>
    internal static CharacterOptions? Dressed(CharacterOptions? options)
    {
        if (options?.Loadout?.Appearance?.Record is not { } look || !Bundle.IsOn(look) || Bundle.Drawn(look) == 1) return options;

        return options with { Equip = [.. options.Equip, Shirt, Bundle.Drawn(look) == 2 ? Loincloth : Halfpants] };
    }

    /// <summary>After it is built: the newborn's cloth, one part more on its skeleton.</summary>
    internal static void Wrap(CharacterAppearance look)
    {
        if (look.Animal is not null || !Wrapped(look.Body?.Record)) return;

        look.Parts.Add(new CharacterPart { Record = Item, Mesh = $"{File}_{(look.Female ? "f" : "m")}.mesh", Field = "mesh", Mode = AttachMode.SharedSkeleton, Material = Cloth });
        if (Interlocked.Exchange(ref _firstLogged, 1) == 0) _log?.Invoke("first wrapped newborn");
    }

    /// <summary>Whether a mesh file is the cloth's. The engine lays every push of a look (a belly, a girth) over all that hangs on the skeleton; the cloth has its shape
    /// from its own maker, so <see cref="ChestBake"/> takes them off it again.</summary>
    internal static bool IsCloth(string path) => Path.GetFileName(path).StartsWith(File + "_", StringComparison.OrdinalIgnoreCase);
}
