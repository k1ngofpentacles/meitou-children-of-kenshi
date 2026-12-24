using System.Globalization;
using Meitou.Simulation;
using Meitou.Simulation.Bodies;

namespace MeitouChildrenOfKenshi;

/// <summary>
/// The rule half of <c>cok-limb</c> (design/tests.md 3.4): one body part is wounded, cut off or given a prosthetic through the
/// engine's own means, so that a scenario can take a wound, a stump and a prosthetic through growth and the race change
/// (design/growth.md 8.3, <c>growth-limbs</c>; answer 101). It changes nothing of the mod's own state.
/// </summary>
public sealed partial class Growth
{
    // cok-limb wound: the engine's cut lands in the inputs of the next tick, so the answer line waits for it, as cok-race's does.
    private readonly List<(CommandCall Call, CharacterId Id, int Part, long Tick)> _limbAsked = [];

    /// <summary>The name of a body part as <c>cok-growth</c> and <c>cok-limb</c> print it: the game's name, else the record's id.</summary>
    public static string PartName(HealthPart part) => part.Template.Name.Length > 0 ? part.Template.Name : part.Template.StringId;

    /// <summary>
    /// The index of the body part a word names; -1 when none does.
    /// Choice: the word is the part's name as <c>cok-growth</c> prints it, with its blanks left out or written as <c>-</c> or
    /// <c>_</c> and capitals ignored (a console word has no blank); or the id of the part's record; or its place in the list of
    /// <c>cok-growth</c>, 1 for the first. design/tests.md 3.4 writes only <c>&lt;part&gt;</c>.
    /// </summary>
    public static int PartNamed(IReadOnlyList<HealthPart> parts, string word)
    {
        if (int.TryParse(word, NumberStyles.None, CultureInfo.InvariantCulture, out int place)) return place >= 1 && place <= parts.Count ? place - 1 : -1;

        string wanted = Plain(word);
        for (int i = 0; i < parts.Count; i++)
        {
            if (parts[i].Template.StringId == word || (wanted.Length > 0 && Plain(parts[i].Template.Name) == wanted)) return i;
        }

        return -1;

        static string Plain(string text) => string.Concat(text.Where(char.IsLetterOrDigit)).ToLowerInvariant();
    }

    /// <summary>The answer line of <c>cok-limb</c> for one part. Choice: a crushed limb, which the engine keeps as a state of its
    /// own, is written <c>crushed</c>; the design's line names own, stump and prosthetic.</summary>
    public static string LimbLine(GrowthBody body, int index)
    {
        HealthPart part = body.Parts![index];
        string state = part.Limb switch
        {
            LimbState.Stump => "stump",
            LimbState.Replaced => "prosthetic",
            LimbState.Crushed => "crushed",
            _ => "own",
        };
        return string.Create(CultureInfo.InvariantCulture, $"limb {body.Name} {PartName(part)} flesh={part.Flesh:F4} max={part.StoredMaxHp:F4} state={state}");
    }

    /// <summary>
    /// <c>cok-limb &lt;who&gt; &lt;part&gt; wound &lt;damage&gt; | stump | prosthetic &lt;item&gt;</c>, carried out in step 4. A stump and a
    /// prosthetic are made at once and the line follows; a wound is the engine's own cut, which lands one tick later, and its line
    /// is written in the step after. Returns the reason it could not act, or null.
    /// </summary>
    public string? CommandLimb(CommandCall call, CharacterId id, string partWord, string act, double damage, string? item)
    {
        if (Engine is not { } engine || engine.Body(id) is not { } body) return "not in the world";
        if (body.Parts is not { } parts) return "it has no body parts";

        int index = PartNamed(parts, partWord);
        if (index < 0) return $"no body part '{partWord}' (parts: {string.Join(", ", parts.Select(PartName))})";

        string? reason;
        switch (act)
        {
            case "wound":
                // Choice: the text. The engine's hit does nothing to a dead body, so the order would be answered as if it had acted;
                // a stump and a prosthetic it does make on one.
                if (body.Dead) return "the character is dead";

                reason = engine.WoundPart(id, index, damage);
                if (reason is null) _limbAsked.Add((call, id, index, engine.Tick));
                return reason;
            case "stump":
                reason = engine.CutLimb(id, index);
                break;
            default:
                reason = engine.FitLimb(id, index, item ?? "");
                break;
        }

        if (reason is not null) return reason;

        // The engine acted at once: the part as it is now.
        if (engine.Body(id) is { Parts: { } now } after && index < now.Count) call.Line(LimbLine(after, index));
        return null;
    }

    private void TellLimbs(IGrowthWorld engine)
    {
        for (int i = 0; i < _limbAsked.Count; i++)
        {
            (CommandCall call, CharacterId id, int part, long tick) = _limbAsked[i];
            if (engine.Tick <= tick) continue;

            _limbAsked.RemoveAt(i--);
            if (engine.Body(id) is { Parts: { } parts } body && part < parts.Count) call.Line(LimbLine(body, part));
            else call.Error("not in the world one tick after the order");
        }
    }
}
