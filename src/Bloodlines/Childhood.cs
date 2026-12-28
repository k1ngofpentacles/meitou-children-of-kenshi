using System.Numerics;
using Meitou.Data.Fcs;
using Meitou.Simulation;

namespace MeitouChildrenOfKenshi;

/// <summary>
/// What a birth hands to the childhood of its child (design/conception.md 3.8, step 14). The parents are the values frozen at the
/// conception; null for one who is not known. <paramref name="ChildSeed"/>, <paramref name="DrawLasting"/> and the hour of
/// <paramref name="ConceptionDay"/> are the key of all the child's draws.
/// </summary>
/// <param name="ChildSeed">The pregnancy's number.</param>
/// <param name="DrawLasting">The mother's lasting id; the child's own for one made by a command.</param>
/// <param name="ChildRaceId">The race the newborn really has.</param>
/// <param name="KeptName">The name an infant gets when it joins; null for a newborn that joins at its birth.</param>
public sealed record BirthFacts(CharacterId Child, long ChildLasting, ulong ChildSeed, long DrawLasting, double ConceptionDay,
    ParentValues? Mother, ParentValues? Father, string ChildRaceId, string TemplateId, bool Female, double BornDay, string? KeptName)
{
    /// <summary>The draw key of the birth (design/childhood.md 4): a reload before the birth changes none of its draws (answer 134).</summary>
    public DrawKey Key => new(ChildSeed, DrawLasting, (long)Math.Floor(ConceptionDay * 24));

    /// <summary>The day on which its Early Childhood began, where that is not the day of its birth: of a child born outside whose days in arms were
    /// over before it could be made (design/conception.md 3.13).</summary>
    public double? HoldDay { get; init; }
}

/// <summary>A child after the birth's half: whether its hair colour and its skin are a parent's, which no field of it tells.</summary>
internal readonly record struct Newborn(Child Child, bool Hair, bool Skin);

/// <summary>
/// The beginning of a childhood (design/childhood.md 4.2, 4.3). A birth has two halves: what is settled when the child is born
/// (<see cref="Born"/>) and what comes when it joins the squad (<see cref="Join"/>); <see cref="Begin"/> runs both at once. A newborn
/// that no birth told of is held by the net (<see cref="Track"/>), before growth looks at it.
/// </summary>
public sealed class Childhood(CokWorld world)
{
    /// <summary>The key of the skin in a look record's vectors.</summary>
    internal const string SkinTone = "Skin Tone";

    /// <summary>The rest an infant has in hand when it is born, in hours of the game's clock (V139).</summary>
    public const double RestNeed = 1;

    /// <summary>For how many hours of the game's clock <see cref="RestNeed"/> keeps an infant calm (V139): for unit I5, which counts the rest.</summary>
    public const double RestSpan = 24;

    // One for the world: it says of each wrong id in a list once that it is left out.
    private readonly NewbornHair _hair = new(world);

    // In memory only, by lasting id; all of it steers what Offered answers and is hashed. The newborn templates that were there when a
    // loaded or imported world became ready; those whose test has been made; those that have a second offer.
    private readonly SortedSet<long> _there = [], _tested = [], _again = [];

    // The facts of a birth whose infant could not be begun, until its second try is over (4.2). In memory only: after a load an infant that
    // has the bundle key gets its record anew.
    private readonly SortedDictionary<long, BirthFacts> _facts = [];
    private int _throwNext;

    // ---- a birth (4.3) ---------------------------------------------------------------------------------------------------------------------

    /// <summary>
    /// A newborn that joins the squad at its birth: both halves in one step. The look made again from the pregnancy's number is on the
    /// character already. A throw before the <see cref="Child"/> exists goes to the caller, and the net offers the newborn again in the
    /// next step; after that each part has its own guard, so that a failure in one does not cost the child the others.
    /// </summary>
    public void Begin(BirthFacts facts)
    {
        Newborn born;
        NewbornLook look;
        try
        {
            look = LookOf(world.Growth.Engine?.LookRecord(facts.Child) ?? throw new InvalidOperationException("the newborn has no look"));
            born = Born(facts, look, infant: false);
        }
        catch when (!world.Children.ContainsKey(facts.ChildLasting))
        {
            _again.Add(facts.ChildLasting);
            throw;
        }

        Join(born, look, facts.HoldDay ?? facts.BornDay);
    }

    /// <summary>
    /// The birth of an infant (4.12 c; V230 C): the mark first of all, so that it is known for one whatever fails after it, then the birth's half, its first look,
    /// drawn at the age 0 with all it has from its parents, and the knock-out. A throw before the
    /// <see cref="Child"/> exists goes to the caller; the facts are kept, and the net begins the infant once more in the next step.
    /// </summary>
    public void BeginInfant(BirthFacts facts)
    {
        try
        {
            StartInfant(facts);
        }
        catch when (!world.Children.ContainsKey(facts.ChildLasting))
        {
            _facts[facts.ChildLasting] = facts;
            throw;
        }
    }

    private void StartInfant(BirthFacts facts)
    {
        if (_throwNext > 0)
        {
            _throwNext--;
            throw new CokTestThrow("the test throw of cok-throw infant-begin");
        }

        IGrowthWorld engine = world.Growth.Engine ?? throw new InvalidOperationException("there is no engine");

        // 1. A second try can find the key there already.
        // Choice: a refusal counts as a throw, because without the key nothing keeps the infant asleep.
        if (!world.Infant.HasKey(facts.Child) && !world.Infant.Write(facts.Child, static record => record.Floats[Bundle.Key] = 1, out string? refused))
            throw new InvalidOperationException("its mark was not written: " + refused);

        // 2, 3
        NewbornLook look = LookOf(engine.LookRecord(facts.Child) ?? throw new InvalidOperationException("the infant has no look"));
        Newborn born = default;
        try
        {
            born = Born(facts, look, infant: true);
        }
        catch (Exception e) when (world.Children.ContainsKey(facts.ChildLasting))
        {
            // It is an infant by now, and what follows makes it one to look at and keeps it asleep.
            world.Failed("the birth of an infant", e);
        }

        // 4, 5
        Child child = world.Children[facts.ChildLasting];
        FirstLook(born with { Child = child }, look);
        world.InfantEngine?.KnockOut(facts.Child, Infant.Knockout);
        world.Infant.Tell(child);
    }

    /// <summary><c>cok-throw infant-begin</c>: the next beginning of an infant throws; given twice, the next two.</summary>
    internal void ThrowNextInfant() => _throwNext++;

    /// <summary>
    /// The birth's half, steps 1 to 5 and the targets of step 6: the record, and everything that is drawn from the pregnancy's number.
    /// Head, hair colour, skin and hair style go into <paramref name="look"/>, and from there into the look record with the first look.
    /// </summary>
    internal Newborn Born(BirthFacts facts, NewbornLook look, bool infant)
    {
        Child child = Make(facts, look, infant);                                                                        // 1
        DrawKey key = facts.Key;
        Inheritance rule = world.Inheritance;
        (ParentValues? father, ParentValues? mother) = (facts.Father, facts.Mother);
        if ((father is not null || mother is not null) && rule.WhyNot(father, mother, child.RaceKey) is { } reason)
        {
            rule.Skipped(child, reason);
            (father, mother) = (null, null);
        }

        bool inherits = father is not null || mother is not null;
        var got = new Inherited();
        if (inherits)
        {
            world.Guard("the goals of a newborn", () =>                                                                 // 2
            {
                foreach ((string name, float goal) in rule.Goals(father, mother, world.Races.ByChildRace(child.RaceKey)!, child.Female, key, got.Sources))
                    child.Goal[name] = goal;
            });
            world.Guard("the head of a newborn", () => rule.Head(child, look, father, mother, key, got));               // 3
            world.Guard("the colours of a newborn", () => rule.Colours(look, father, mother, key, got));
        }

        // 3b: without a parent it is a founder's roll, by the same key and never by the child's id (V195 a). It sets the grown eye too.
        world.Guard("the skin state of a newborn", () =>
        {
            FaceSkin.Inherit(child, look.Strings.GetValueOrDefault("head"), FaceCurves.ComplexionOf(look.Floats, SkinOf(look)), father, mother, world.Dice, key);
            world.Growth.SkinGiven(child, world.NameOf(child.Lasting));
        });
        world.Guard("the hair style of a newborn", () =>                                                                // 3c
        {
            if (_hair.Pick(child.RaceKey, child.Female, key) is { } style) look.Strings["hair style"] = got.Style = style;
        });
        if (inherits)
        {
            // 4: before the hold lowers them, so that the bonus is lowered with the rest.
            world.Guard("the stats of a newborn", () => rule.Stats(child, world.Growth.Engine?.Body(facts.Child)?.Stats, father, mother, key, got));
            child.Set(ChildFlags.Inherited, true);                                                                      // 5
            rule.Tell(child, father, mother, got);
        }

        world.Guard("the adult targets of a newborn", () =>                                                             // 6, its first call
        {
            (child.RollKind, child.RollEntity, child.RollIndex) = (DrawKind.TargetRollBorn, key.Entity, key.Index);
            world.Growth.PlanTargets(child, key);
        });
        world.Touch();
        return new Newborn(child, got.Hair != Inherited.Own, got.Skin != Inherited.Own);
    }

    /// <summary>
    /// The joining's half, the hold of step 6 and the first look of step 7. For an infant <paramref name="look"/> is the one it was carried with, and both marks
    /// of <paramref name="born"/> are set: its colours are then taken from there, whoever they come from. For one whose record was lost it is the look
    /// rolled for it then, and neither mark is set.
    /// </summary>
    internal void Join(Newborn born, NewbornLook look, double day)
    {
        Child child = born.Child;
        child.Set(ChildFlags.Preset, true);
        world.Touch();
        world.Guard("the hold of a newborn", () => world.Hold.Begin(child, day, joining: true));

        // Choice: when the hold of an infant was refused or threw, which has its own line, it is a held child all the same; the hold's next step gives it
        // its first day. Before its first look: left an infant it would be drawn as one, with the mark that keeps it asleep, and join anew in every step.
        if (child.Phase == Phase.Infant) (child.Phase, child.HoldBornDay) = (Phase.Held, null);
        FirstLook(born, look);
    }

    /// <summary>
    /// The first look of a newborn, or of an infant that joins, in the step itself, with the head, the hair and the skin of <paramref name="look"/>.
    /// Choice: V230 F leaves open what a refused write does at the birth of an infant: the same as at that of a newborn that joins at once.
    /// </summary>
    private void FirstLook(Newborn born, NewbornLook look)
    {
        Child child = born.Child;
        bool drawn = false;
        world.Guard("the first look of a newborn", () => drawn = world.Looks.ApplyNow(child.Lasting, LookReason.Born, look.Strings.GetValueOrDefault("head"), record =>
        {
            if (Inheritance.HairOf(look) is { } hair) Inheritance.PutHair(record.Floats, hair);
            if (look.Strings.TryGetValue("hair style", out string? style)) record.Strings["hair style"] = style;
            if (SkinOf(look) is { } skin) record.Vector3S[SkinTone] = skin;
        }));
        if (drawn)
        {
            if (born.Hair) child.Hair = Inheritance.HairOf(look);
            if (born.Skin) child.Skin = SkinOf(look);
            world.Touch();
            return;
        }

        // Choice: the words of the line; 4.3 says "one line is logged".
        world.Log($"first look of a newborn not written: {Label(child.Lasting)} keeps the head, hair and skin it was rolled with");
        world.Looks.Request(child.Lasting, LookReason.Entered);
    }

    private Child Make(BirthFacts facts, NewbornLook look, bool infant)
    {
        var child = new Child(facts.ChildLasting)
        {
            Phase = infant ? Phase.Infant : Phase.Held, RaceKey = facts.ChildRaceId, TemplateId = facts.TemplateId, Female = facts.Female,
            AdultHeadRoll = world.Dice.Next(facts.Key, DrawKind.AdultHead),
        };
        foreach ((string name, float value) in look.Floats)
        {
            if (!LegacyKeys.IsLegacy(name)) child.Rule[name] = value;
        }

        if (infant) (child.InfantDay, child.InfantDaysInForce, child.InfantRest, child.InfantName) = (facts.BornDay, InfantDays(child), RestNeed, facts.KeptName);
        else child.Set(ChildFlags.Preset, true);

        world.Children.Add(child.Lasting, child);
        world.Touch();
        return child;
    }

    /// <summary>The length of an infant's stage, a fifth of Early Childhood and growth together (4.12 a). A pace "full" is no multiplier and
    /// counts as 1.
    /// Choice: with the race file away growth has no length for a child that has not grown yet, only 0; the setting's own is taken then,
    /// for a record that is made anew in such a game (V98 keeps the length of one that is there).</summary>
    internal double InfantDays(Child child) =>
        (world.Settings.HoldDays + (world.Growth.EffectiveDays(child) is > 0 and var growth ? growth : world.Settings.GrowthDays)) / 5;

    /// <summary>A whole look as a copy, because a record is never edited in place: the tables that are filled when a newborn's look is put
    /// on. The originals' own numbers are left out (design/state.md 5.6), and so is the mark of an infant.</summary>
    internal static NewbornLook LookOf(FcsRecord record)
    {
        var look = new NewbornLook();
        foreach ((string name, float value) in record.Floats)
        {
            if (name != Bundle.Key && !LegacyKeys.IsLegacy(name)) look.Floats[name] = value;
        }

        foreach ((string name, string value) in record.Strings) look.Strings[name] = value;
        foreach ((string name, bool value) in record.Bools) look.Bools[name] = value;
        foreach ((string name, Vector3 value) in record.Vector3S) look.Vectors[name] = value;
        foreach ((string name, List<FcsReference> value) in record.References) look.References[name] = [.. value];
        return look;
    }

    private static Vector3? SkinOf(NewbornLook look) => look.Vectors.TryGetValue(SkinTone, out Vector3 skin) ? skin : null;

    // ---- a newborn nobody reported (4.2) -----------------------------------------------------------------------------------------------------

    /// <summary>
    /// Whether Bloodlines has had its turn with this newborn, so that growth may tag it (row R2b of design/growth.md 3.2, which asks only
    /// for a newborn template). True for everybody who has a <see cref="Child"/> or <see cref="Genes"/>; for others once their test has
    /// been made, and while the net is off.
    /// Choice: the id may be null, for a character that was never given a lasting id; the design writes <c>Offered(long lasting)</c>,
    /// and a question that only reads must not give an id. Such a one has not been tested.
    /// </summary>
    public bool Offered(long? lasting) => world.Host.NetOff
        || (lasting is long id && (world.Children.ContainsKey(id) || world.Genes.ContainsKey(id) || _tested.Contains(id)));

    /// <summary>
    /// The world became ready, or was started afresh. In a loaded or imported one the newborn templates that are there now are noted: one
    /// without a record has lost its data, and growth is to estimate its age. In a new game nothing can have been lost.
    /// </summary>
    internal void Ready(bool loaded)
    {
        _there.Clear();
        _tested.Clear();
        _again.Clear();
        _facts.Clear();
        if (!loaded || world.Growth.Engine is not { } engine) return;

        var here = new List<CharacterId>();
        if (world.LookEngine is { } all) all.Loaded(here);
        else engine.PlayerCharacters(here);
        foreach (CharacterId id in here)
        {
            if (engine.Body(id) is { } body && world.Races.ByNewbornTemplate(body.TemplateId) is not null) _there.Add(engine.Lasting(id));
        }
    }

    /// <summary><c>cok-forget</c>: the character is one the mod has never seen, so its test is made anew. That it was there when the world
    /// became ready stays true.</summary>
    internal void Forget(long lasting)
    {
        _tested.Remove(lasting);
        _again.Remove(lasting);
        _facts.Remove(lasting);
        world.Infant.Joining.Forget(lasting);
    }

    /// <summary>
    /// The net, before growth's part of the step: every character that waits to be considered by growth and is made from a newborn
    /// template is tested once, and held from now on when nobody told of its birth. The first question is whether it is an infant, which is
    /// begun again and never held.
    /// </summary>
    internal void Track()
    {
        IReadOnlyList<CharacterId> waiting = world.Growth.Queued;
        if (waiting.Count == 0 || world.Growth.Engine is not { } engine) return;

        for (int i = 0; i < waiting.Count; i++)
        {
            CharacterId id = waiting[i];
            if (engine.Body(id) is not { Dead: false, Humanoid: true, Player: true, InCreation: false } body
                || world.Races.ByNewbornTemplate(body.TemplateId) is null || Offered(body.Lasting))
                continue;

            // The import looks first: a newborn from a Kenshi save gets its record from the originals' keys.
            if (body.Lasting is not long lasting || !world.Seen.Contains(lasting))
            {
                world.Importer.Queue(id);
                continue;
            }

            // Not after the ten ticks below: nobody edits an infant.
            if (IsInfant(id, body, lasting)) continue;

            // Choice: the test waits for the ten ticks after a join, in which every part of the mod leaves a character alone, because the
            // editor at recruiting may still change what is copied here. A second offer does not wait: that newborn was not recruited.
            bool second = _again.Contains(lasting);
            if (!second && world.Growth.JustJoined(id)) continue;

            try
            {
                if (IsUnreported(id, body, lasting)) Catch(engine, id, body);
                _again.Remove(lasting);
                _tested.Add(lasting);
            }
            catch (Exception e) when (!second)
            {
                world.Failed("a newborn nobody reported", e);
                _again.Add(lasting);
            }
            catch (Exception e)
            {
                // Choice: the words of the line; 4.2 says "one line is logged and growth takes the child".
                world.Log($"newborn given up: {Label(lasting)}: {e.GetType().Name}: {e.Message.ReplaceLineEndings(" ")}; growth takes it");
                _again.Remove(lasting);
                _tested.Add(lasting);
            }
        }
    }

    /// <summary>
    /// The net's question about an infant and its second call (4.2; V94): the birth whose <see cref="BeginInfant"/> threw is tried once more
    /// with its facts, and then the last resort.
    /// Choice: one without such facts that has the bundle key was loaded after <c>cok-state restart</c> or an import without the mod's data,
    /// or its birth was cut off by a load: its record is made anew, as <c>Ready</c> does for those that are there. Without the key too only
    /// the last resort is left. The design has a line for neither.
    /// </summary>
    /// <returns>False: it is no infant, and the net goes on with it.</returns>
    private bool IsInfant(CharacterId id, in GrowthBody body, long lasting)
    {
        try
        {
            if (!world.Infant.Is(id)) return false;
        }
        catch (Exception e)
        {
            // Not known is no: the net's own test follows, as for any other newborn.
            world.Failed("the question about an infant", e);
            return false;
        }

        _tested.Add(lasting);
        _facts.Remove(lasting, out BirthFacts? facts);
        try
        {
            if (facts is not null) StartInfant(facts);
            else if (world.Infant.HasKey(id)) world.Infant.MakeAnew(world.Growth.Engine!, id, body);
            else world.Infant.LastResort(id, body, facts: null, "nothing is known of its birth");
        }
        catch (Exception e) when (!world.Children.ContainsKey(lasting))
        {
            world.Infant.LastResort(id, body, facts, $"{e.GetType().Name}: {e.Message.ReplaceLineEndings(" ")}");
        }
        catch (Exception e)
        {
            world.Failed("the birth of an infant", e);
        }

        return true;
    }

    private bool IsUnreported(CharacterId id, in GrowthBody body, long lasting) =>
        world.Races.ByChildRace(body.RaceId) is not null && !_there.Contains(lasting)
        && !(world.LookEngine?.Look(id)?.Record is { } record && LegacyKeys.Any(record));

    /// <summary>It inherits nothing now; a family link during its hold can still give it goals and stats.</summary>
    private void Catch(IGrowthWorld engine, CharacterId id, GrowthBody body)
    {
        Child child = world.Growth.MakeNewborn(engine, id, body);
        world.Guard("the skin state of a newborn", () => world.Growth.RollSkin(engine, child, body));

        // Without a kind growth takes the child and the present hour, once in its life.
        world.Guard("the adult targets of a newborn", () => world.Growth.PlanTargets(child, new DrawKey(null, child.Lasting, child.RollIndex)));
        world.Guard("the hold of a newborn", () => world.Hold.Begin(child, world.Clock.Day));
        world.Looks.Request(child.Lasting, LookReason.Entered);
    }

    /// <summary>What steers the next step here and is not in the save (2.3). Who still waits for its test is in growth's queue.</summary>
    internal void AddTo(ref StateHasher hasher)
    {
        hasher.Add(world.Host.NetOff);
        foreach (SortedSet<long> set in (SortedSet<long>[])[_there, _tested, _again])
        {
            hasher.Add(set.Count);
            foreach (long lasting in set) hasher.Add(lasting);
        }

        hasher.Add(_facts.Count);
        foreach (long lasting in _facts.Keys) hasher.Add(lasting);
        hasher.Add(_throwNext);
    }

    private string Label(long lasting) => $"{world.NameOf(lasting)} #{unchecked((ulong)lasting)}";
}
