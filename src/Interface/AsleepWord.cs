using Meitou.Game.Ui;
using Meitou.Localisation;
using Meitou.Modding;
using Meitou.Simulation;

namespace MeitouChildrenOfKenshi;

/// <summary>
/// An infant is knocked out for all of its carried days (design/childhood.md 4.12 d), and the game's own panel would call it unconscious. While
/// the character the HUD shows is an infant it says <c>Asleep</c> there instead (design/interface.md 3.3.2; V144, n3), by the engine's public source of
/// shown texts alone; the timer behind the word stays. The infant is known by its look record, so also while the mod rests for a save.
/// The game asks for one message wherever it needs the word: for as long as an infant is shown, somebody else who is down is asleep too in the list of
/// the squads. On the host's thread, but for <see cref="Answer"/>, which any thread may ask.
/// </summary>
internal sealed class AsleepWord(CokHost host) : IUiExtension
{
    /// <summary>A message id of the mod's catalogues.</summary>
    internal const string Asleep = "Asleep";

    private UiRegistration? _registration;
    private volatile string? _word;
    private string _shown = "";
    private bool _told, _failed;

    public string Id => host.ModId + ".asleep";

    public void Register(UiRegistration registration)
    {
        _registration = registration;
        registration.AddText(Answer);
    }

    /// <summary>The engine asks once for each text and keeps the answer until it is told to ask again.</summary>
    internal string? Answer(ShownTextContext asked) => asked is { Kind: ShownTextKind.Message, Key: GameWords.Unconscious } ? _word : null;

    /// <summary>Each frame of a world on screen (<c>ModContext.AddFrame</c>). Nothing leaves it: a throw would remove the callback for good.</summary>
    internal void OnFrame(ModFrame frame)
    {
        try
        {
            Step(frame.Shown, frame.Snapshot);
        }
        catch (Exception e)
        {
            if (!_failed) host.Log($"interface: the word for a sleeping infant failed: {e.GetType().Name}: {e.Message.ReplaceLineEndings(" ")}");
            _failed = true;
        }
    }

    /// <summary>
    /// Choice: the engine is told to ask again when the answer changes, and not each time another character is shown, as V144 words it: between two who
    /// are both infants, or both none, no text changes, and every text of the game would be asked for anew. An infant that joins while it is shown is
    /// noticed too.
    /// </summary>
    internal void Step(CharacterId? shown, WorldSnapshot snapshot)
    {
        CharacterSnapshot? who = null;
        for (int i = 0; shown is { } id && who is null && i < snapshot.Characters.Count; i++)
        {
            if (snapshot.Characters[i].Id == id) who = snapshot.Characters[i];
        }

        _shown = who?.Name ?? "";
        bool infant = who?.Appearance is { } look && Bundle.IsOn(look.Loadout?.Appearance.Record ?? look.Body?.Record);
        if (infant == _word is not null) return;

        _word = infant ? host.Tr(Asleep, []) : null;
        _registration?.RefreshText();
        if (!infant || _told) return;

        _told = true;
        host.Log($"first infant on the game's panel: {_shown}");
    }

    /// <summary><c>cok-hud-word</c>: whom the game's panel shows, and what it is given for the word, asked as the panel asks.</summary>
    internal string Describe() => $"hud-word {(_shown.Length > 0 ? _shown : "nobody")}: {Loc.Tr(GameWords.Unconscious)}";
}
