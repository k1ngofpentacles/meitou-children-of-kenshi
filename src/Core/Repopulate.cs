using System.Reflection;
using Meitou.Simulation;

namespace MeitouChildrenOfKenshi;

/// <summary>
/// What Repopulate The Wasteland (mod id <c>repopulate.the.wasteland</c>) says about a character, asked through its API for other mods
/// (<c>RepopulateTheWasteland.RepopulateApi</c>) by reflection, so that this mod needs no reference to it and runs the same without it. The two
/// mods run side by side: each keeps its own pregnancies and children, and neither gives the other's children or pregnant women a child.
/// RTW already leaves this mod's children and pregnant women alone through <see cref="ChildrenApi"/>.
/// <para>Only the delegates are static, never anything of a world: each call hands its world on. Call from a serial step, as RTW asks.</para>
/// </summary>
internal static class Repopulate
{
    /// <summary>The full name of RTW's API class.</summary>
    internal const string ApiType = "RepopulateTheWasteland.RepopulateApi";

    private static Answers? s_answers;
    private static bool s_looked;

    /// <summary>The members found on RTW's API; a member it does not have (an older RTW) is null and answers no.</summary>
    internal sealed record Answers(Func<World, CharacterId, bool>? IsChild, Func<World, CharacterId, bool>? IsPregnant);

    /// <summary>Whether RTW runs in this game.</summary>
    internal static bool Loaded => Find() is not null;

    /// <summary>Whether RTW keeps this character as a child: one it bore or had registered, not grown yet. False without RTW.</summary>
    internal static bool IsChild(World world, CharacterId who) => Ask(Find()?.IsChild, world, who);

    /// <summary>Whether RTW has this woman pregnant. False without RTW, and with an RTW that cannot say.</summary>
    internal static bool IsPregnant(World world, CharacterId who) => Ask(Find()?.IsPregnant, world, who);

    /// <summary>The members of <paramref name="api"/> this mod asks: public, static, <c>(World, CharacterId) -> bool</c>.</summary>
    internal static Answers Read(Type api) => new(Member(api, "IsChild"), Member(api, "IsPregnant"));

    private static bool Ask(Func<World, CharacterId, bool>? member, World world, CharacterId who)
    {
        if (member is null || who.IsNone) return false;

        try
        {
            return member(world, who);
        }
        catch (Exception)
        {
            // A changed or failing API answers no: this mod then goes by its own rules alone, as without RTW.
            return false;
        }
    }

    private static Answers? Find()
    {
        if (s_looked) return s_answers;

        foreach (Assembly assembly in AppDomain.CurrentDomain.GetAssemblies())
        {
            if (assembly.GetType(ApiType, throwOnError: false) is not { } type) continue;

            s_answers = Read(type);
            break;
        }

        s_looked = true;
        return s_answers;
    }

    private static Func<World, CharacterId, bool>? Member(Type api, string name)
    {
        MethodInfo? method = api.GetMethod(name, BindingFlags.Public | BindingFlags.Static, [typeof(World), typeof(CharacterId)]);
        return method?.ReturnType == typeof(bool) ? method.CreateDelegate<Func<World, CharacterId, bool>>() : null;
    }

    /// <summary>The self-check (<c>cok-self-check rtw</c>): the members are found on a stand-in with RTW's signatures, and one that lacks a
    /// member or has another signature gives null for it.</summary>
    internal static IEnumerable<string> Check()
    {
        Answers full = Read(typeof(StandIn));
        if (full.IsChild is null) yield return "IsChild not found on the stand-in";
        if (full.IsPregnant is null) yield return "IsPregnant not found on the stand-in";
        if (full.IsChild is not null && full.IsChild(null!, CharacterId.None) != true) yield return "IsChild of the stand-in not called";

        Answers old = Read(typeof(OlderStandIn));
        if (old.IsChild is null) yield return "IsChild not found on the older stand-in";
        if (old.IsPregnant is not null) yield return "IsPregnant with another signature was taken";
        if (Ask(old.IsPregnant, null!, new CharacterId(1, 1))) yield return "a missing IsPregnant answered yes";
        if (Ask(Throwing.IsChild, null!, new CharacterId(1, 1))) yield return "a throwing member answered yes";
    }

    private static class StandIn
    {
        public static bool IsChild(World world, CharacterId who) => true;

        public static bool IsPregnant(World world, CharacterId who) => true;
    }

    private static class OlderStandIn
    {
        public static bool IsChild(World world, CharacterId who) => false;

        public static int IsPregnant(World world, CharacterId who) => 1;
    }

    private static class Throwing
    {
        internal static readonly Func<World, CharacterId, bool> IsChild = static (_, _) => throw new InvalidOperationException("test");
    }
}
