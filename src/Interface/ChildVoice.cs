using System.Collections.Frozen;
using System.Reflection;
using HarmonyLib;
using Meitou.Game.Audio;
using Meitou.Simulation;

namespace MeitouChildrenOfKenshi;

/// <summary>
/// Which children cry out when hit (design/interface.md 3.9): the tracked children whose model age has reached the setting "Silent
/// until age", never an infant, and whether the setting is on at all. Immutable: the host reads it on its own thread.
/// </summary>
public sealed record ChildVoices(FrozenSet<CharacterId> OldEnough, bool On)
{
    /// <summary>Nobody is silent.
    /// Choice: the voices of a <see cref="CokView"/> that is published for its panel alone, in a suspended world or before the first step:
    /// the panel then has something to say and the voices rest, and the design's record always has them.</summary>
    internal static readonly ChildVoices Rest = new([], false);
}

/// <summary>
/// The one object the mod's system publishes with each snapshot (design/interface.md 4), replaced only when a member is. <c>Panel</c> is null
/// while the Bloodline panel is closed. <c>ScreenDue</c> is the child for whom the free screen is to open now (3.12 B); null for nobody.
/// </summary>
public sealed record CokView(PanelView? Panel, ChildVoices Voices, CharacterId? ScreenDue = null);

/// <summary>
/// The world's side of the voices: step 7 of the serial step looks whether <see cref="ChildVoices"/> still holds. A steady tick
/// compares three values and allocates nothing.
/// </summary>
public sealed class VoiceFeed(CokWorld world)
{
    private ChildVoices? _voices;
    private SettingsSnapshot? _settings;
    private ulong _revision;
    private bool _loaded;

    /// <summary>The voices as the last step left them; null before the first and while the mod is suspended.</summary>
    internal ChildVoices? Now => _voices;

    /// <summary>A tracked child came into the world again, under a new engine id: nothing saved changes with that.</summary>
    public void ChildLoaded() => _loaded = true;

    /// <summary>
    /// The voices as they stand after this step; null while the mod is suspended.
    /// Choice: what asks for another look is the world's revision, which every change of a child raises (a tagging, a maturity, an
    /// age that rose or was set, a leaving, a restart), and not the single events the design lists, of which some do not exist.
    /// Choice: a suspended mod silences nobody and all children cry out as the game has them, as everything else of the mod rests.
    /// </summary>
    public ChildVoices? Step()
    {
        if (world.Suspended is not null) return _voices = null;
        if (_voices is not null && !_loaded && _revision == world.Revision && ReferenceEquals(_settings, world.Settings)) return _voices;

        // Counted first, so that a look that changes nothing makes no new set: the revision rises more often than a child passes the limit.
        int limit = world.Settings.SilentUntilAge, count = 0;
        bool same = _voices is not null && _voices.On == world.Settings.SilentChildHits;
        foreach (Child child in world.Children.Values)
        {
            if (!OldEnough(child, limit, out CharacterId id)) continue;

            count++;
            same = same && _voices!.OldEnough.Contains(id);
        }

        if (!same || count != _voices!.OldEnough.Count)
        {
            var ids = new HashSet<CharacterId>();
            foreach (Child child in world.Children.Values)
            {
                if (OldEnough(child, limit, out CharacterId id)) ids.Add(id);
            }

            _voices = new ChildVoices(ids.ToFrozenSet(), world.Settings.SilentChildHits);
        }

        (_revision, _settings, _loaded) = (world.Revision, world.Settings, false);
        return _voices;
    }

    private bool OldEnough(Child child, int limit, out CharacterId id)
    {
        id = CharacterId.None;

        // By the phase and not by the age (V121, IN-46): an infant never cries out as an adult does, whatever the limit is.
        if (child.Phase == Phase.Infant || child.Model.Age < limit) return false;

        // One that is not in the world now has no engine id; it is asked again when it is loaded.
        id = world.Growth.Engine?.Find(child.Lasting) ?? CharacterId.None;
        return !id.IsNone;
    }
}

/// <summary>
/// Young children make no sound when hit (design/interface.md 3.9, answer 81): the game has no child voices, and an adult's cry
/// from a small child is wrong. Prefixes on the engine's <c>CharacterSounds.Hit</c> and <c>BoltHit</c> note who was hit, and one on
/// its private <c>PainVoice</c> leaves the cry out. The blow itself, footsteps and every other voice stay. One object for the run
/// of the game, held by <see cref="CokHost"/>; everything here but <see cref="TreatAsMissing"/> runs on the host's thread.
/// </summary>
public sealed class ChildVoice(CokHost host)
{
    private readonly CokHost _host = host;

    /// <summary>The name <c>cok-hook-fail</c> knows the three hooks by (design/tests.md 3.8).</summary>
    internal const string HookName = "voice";

    private const string Instead = "children cry out as adults do";

    // Harmony calls static methods: the one static reference to the host's object (design/interface.md 5, "Statics").
    private static ChildVoice? _installed;

    // Whom the running Hit or BoltHit is about: its cry is posted inside that same call.
    private static ulong _key;

    private volatile bool _available;
    private bool _told;

    /// <summary>
    /// The snapshot on screen, set by the frame callback, which runs before the next frame plays the sounds.
    /// Choice: the design says "the current snapshot" and not how a hook on the sound object reaches it; the engine gives it to a
    /// mod's code only through its frame, which may not be kept.
    /// </summary>
    internal WorldSnapshot? Shown { get; set; }

    /// <summary>False when a hook is not in place, has thrown, or is treated as missing: nobody is silent.</summary>
    internal bool Available => _available;

    /// <summary>
    /// The rule for a character of this race: silent when the setting is on, the race is a registered child race and the character is
    /// not among those old enough. A child the mod does not track is in no set and so counts as young. The hook and <c>cok-voice</c> both ask here.
    /// </summary>
    internal bool Silent(ChildVoices? voices, string? raceId, CharacterId id) =>
        _available && voices is { On: true } && raceId is not null && _host.Races.ByChildRace(raceId) is not null && !voices.OldEnough.Contains(id);

    /// <summary>The character of a sound key: the slot in the high 32 bits, the generation in the low ones (<c>CharacterAudio.SoundKey</c>).</summary>
    internal static CharacterId IdOf(ulong key) => new((int)(key >> 32), (int)(uint)key);

    private bool SilentHit(ulong key)
    {
        if (!_available || Shown is not { } shown || shown.Extra<CokView>()?.Voices is not { On: true } voices) return false;

        CharacterId id = IdOf(key);
        for (int i = 0; i < shown.Characters.Count; i++)
        {
            CharacterSnapshot character = shown.Characters[i];
            if (character.Id != id) continue;
            if (!Silent(voices, character.Appearance?.Race.StringId, id)) return false;

            if (!_told) _host.Log($"first silent child hit: {character.Name}");
            _told = true;
            return true;
        }

        return false;
    }

    #region Start

    /// <summary>
    /// Looks the three methods and the key format up, then puts the prefixes on: all or none, because a cry without its key could be
    /// anybody's. One line says how it went; nothing here stops the mod.
    /// Choice: a line of its own; that of design/interface.md 5 has the stats window, the voices and the limited editor in one.
    /// </summary>
    internal void Install(Harmony harmony) =>
        Install(harmony, typeof(CharacterSounds), typeof(CharacterSounds).Assembly.GetType("Meitou.Game.Audio.CharacterAudio"));

    /// <summary>With the two engine classes handed in, so that a test can hand in ones that lack a member.</summary>
    internal void Install(Harmony harmony, Type sounds, Type? audio)
    {
        MethodInfo? pain = Method(sounds, "PainVoice"), hit = Method(sounds, "Hit"), bolt = Method(sounds, "BoltHit");
        var missing = new List<string>();
        if (pain is null || pain.ReturnType != typeof(void) || pain.GetParameters().Length != 1) missing.Add("CharacterSounds.PainVoice");
        if (!TakesKey(hit)) missing.Add("CharacterSounds.Hit");
        if (!TakesKey(bolt)) missing.Add("CharacterSounds.BoltHit");
        if (!KeyFormatHolds(audio)) missing.Add("CharacterAudio.SoundKey");

        if (missing.Count == 0)
        {
            try
            {
                // PainVoice first: a patched method is never inlined, so the copies of its two callers made next call the patched one.
                harmony.Patch(pain, prefix: new HarmonyMethod(typeof(ChildVoice), nameof(BeforePainVoice)));
                harmony.Patch(hit, prefix: new HarmonyMethod(typeof(ChildVoice), nameof(BeforeHit)));
                harmony.Patch(bolt, prefix: new HarmonyMethod(typeof(ChildVoice), nameof(BeforeHit)));
            }
            catch (Exception e)
            {
                missing.Add($"CharacterSounds ({e.GetType().Name}: {e.Message.ReplaceLineEndings(" ")})");
            }
        }

        _installed = this;
        _available = missing.Count == 0;
        _host.Log(_available ? "interface: child voices ok" : MissingLine(string.Join(", ", missing)));
    }

    private static string MissingLine(string names) => $"interface: child voices missing {names}; {Instead}";

    private static MethodInfo? Method(Type sounds, string name)
    {
        try
        {
            return AccessTools.Method(sounds, name);
        }
        catch (AmbiguousMatchException)
        {
            return null;   // two of the name: which one the game calls is not known
        }
    }

    private static bool TakesKey(MethodInfo? method) =>
        method is not null && method.GetParameters() is [{ } first, ..] && first.ParameterType == typeof(ulong);

    /// <summary>Asks the engine's own function once, with a character it cannot confuse: slot 7, generation 3.</summary>
    private static bool KeyFormatHolds(Type? audio)
    {
        try
        {
            MethodInfo? format = audio is null ? null : AccessTools.Method(audio, "SoundKey", [typeof(CharacterId)]);
            return format?.Invoke(null, [new CharacterId(7, 3)]) is (7UL << 32 | 3);
        }
        catch (Exception)
        {
            return false;
        }
    }

    /// <summary><c>cok-hook-fail voice</c>: the hooks are treated as missing until the game is closed. One line; none when they were
    /// missing before, which the start has said.</summary>
    internal void TreatAsMissing()
    {
        if (!_available) return;

        _available = false;
        _host.Log(MissingLine("CharacterSounds.Hit, CharacterSounds.BoltHit, CharacterSounds.PainVoice"));
    }

    #endregion

    #region The prefixes

    private static void BeforeHit(ulong __0) => _key = __0;

    /// <summary>False leaves the cry out. A throw here would reach the game's sound loop: it switches the feature off instead.</summary>
    private static bool BeforePainVoice()
    {
        if (_installed is not { } voice) return true;

        try
        {
            return !voice.SilentHit(_key);
        }
        catch (Exception e)
        {
            if (voice._available)
            {
                voice._available = false;
                voice._host.Log($"interface: child voices failed: {e.GetType().Name}: {e.Message.ReplaceLineEndings(" ")}; {Instead}");
            }

            return true;
        }
    }

    #endregion
}
