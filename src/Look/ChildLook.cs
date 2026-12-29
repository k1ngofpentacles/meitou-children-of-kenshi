namespace MeitouChildrenOfKenshi;

/// <summary>
/// What the model draws on a child at a model age (design/look.md 3.3): a pure function of the child, the age, the race entry and
/// the settings. The patch's <c>ChildModel.Draw</c>, <c>Anchor</c>, <c>Names</c> and <c>Pairs</c>, rewritten: one anchor a slider
/// from the first rule that gives one, and everything drawn together or nothing at all.
/// </summary>
internal static class ChildLook
{
    /// <summary>The paired face sliders: the modelled first, and the second that takes the negative part.</summary>
    internal static readonly IReadOnlyDictionary<string, string> Pairs = new Dictionary<string, string>(StringComparer.Ordinal)
    {
        ["overbite"] = "underbite", ["narrow_jaw"] = "wide_jaw", ["tiltup_brow"] = "tiltdown_brow", ["high_brow"] = "low_brow",
        ["narrow_cheekbones"] = "wide_cheekbones", ["up_chin"] = "down_chin",
    };

    internal const string BonePrefix = "bone_";

    private const string Stomach = "Stomach";

    /// <summary>The steps of the painted chest (value 7).</summary>
    internal const int ChestSteps = 3;

    /// <summary>A race is bone-named if its entry has the prefix, or a slider of that prefix in its growth list or preset.</summary>
    internal static bool BoneNamed(RaceEntry? entry) =>
        entry is not null && (entry.SliderPrefix == BonePrefix
            || entry.Growth.Sliders.Any(static s => s.Name.StartsWith(BonePrefix, StringComparison.Ordinal))
            || (entry.Preset?.Any(static s => s.Name.StartsWith(BonePrefix, StringComparison.Ordinal)) ?? false));

    private static bool Applies(SliderSex sex, bool female) => sex == SliderSex.Any || sex == (female ? SliderSex.Female : SliderSex.Male);

    /// <summary>
    /// Every slider the model may write for a sex and a kind of race, by the name it has in the record: the modelled body and
    /// face sliders, the second of each pair, the horns of a bone-named race, and a girl's <c>Breast size</c>. <c>Base</c> keeps the record's value of each.
    /// </summary>
    internal static IEnumerable<string> ModelNames(bool female, bool boneNamed)
    {
        string prefix = boneNamed ? BonePrefix : "";
        foreach (string key in GrowthCurve.ModelledKeys(female, boneNamed))
        {
            if (key.StartsWith(BoneFactors.Prefix, StringComparison.Ordinal)) continue;
            if (!GrowthCurve.IsFaceKey(female, boneNamed, key)) { yield return key; continue; }

            yield return prefix + key;
            if (Pairs.TryGetValue(key, out string? second)) yield return prefix + second;
        }

        if (boneNamed)
            foreach (string key in GrowthCurve.ShekKeys(female)) yield return BonePrefix + key;

        if (female) yield return GrowthCurve.BreastKey;
    }

    /// <summary>Every slider <see cref="Compute"/> can write for a child of this race: the model's, and the plain ones of the race's lists.</summary>
    internal static IEnumerable<string> WrittenNames(bool female, RaceEntry entry)
    {
        string prefix = BoneNamed(entry) ? BonePrefix : "";
        return ModelNames(female, prefix.Length > 0).Concat(PlainFace.Select(name => prefix + name))
            .Concat(entry.Growth.Sliders.Where(s => Applies(s.Sex, female)).Select(static s => s.Name))
            .Concat((entry.Preset ?? []).Where(s => Applies(s.Sex, female)).Select(static s => s.Name)).Distinct(StringComparer.Ordinal);
    }

    /// <summary>
    /// Face sliders the model has no curve for. On a boy with <see cref="NeutralFace"/> they are drawn at 0, not at the child's own value.
    /// </summary>
    private static readonly string[] PlainFace =
    [
        "tiltup_nose", "tiltdown_nose", "arch_nose", "narrow_cheekbones", "wide_cheekbones", "tiltdown_eyes", "tiltup_eyes", "shallow_eyes",
        "big_mouth", "close_eyes",
    ];

    /// <summary>
    /// A boy without parents grows towards a neutral face (answer 212): his own record is one of the originals' ready-made child faces, and
    /// with the curve added to it he would be childish twice. Not <see cref="OwnEyes"/>: the answer is about nose, mouth and brows. Girls keep their own values: the player was shown boys only.
    /// </summary>
    private static bool NeutralFace(Child c, string key) => NeutralFace(c) && !OwnEyes.Contains(key[(key.StartsWith(BonePrefix, StringComparison.Ordinal) ? BonePrefix.Length : 0)..]);

    /// <summary>The size and height of the eyes: growth has a target for them in the built-in races, and without one the own value stays.</summary>
    private static readonly string[] OwnEyes = ["big_eyes", "high_eyes"];

    private static bool NeutralFace(Child c) => !c.Female && c.Goal.Count == 0 && !c.Model.PresetSeen;

    /// <summary>The anchor of a slider by rules 1 and 2 alone: its target, else its goal.</summary>
    private static double? Aimed(Child c, string name) =>
        c.Target.TryGetValue(name, out float target) ? target : c.Goal.TryGetValue(name, out float goal) ? goal : null;

    /// <summary>
    /// The adult value a drawn value grows towards, and the rule that gave it (1 to 5); null by rule 4, when the value comes from
    /// the newborn preset and is a child's value already.
    /// </summary>
    internal static (double Value, int Rule)? Anchor(Child c, string name, bool face)
    {
        if (c.Target.TryGetValue(name, out float target)) return (target, 1);
        if (c.Goal.TryGetValue(name, out float goal)) return (goal, 2);
        // Bloodlines never inherits Stomach, so its own value is the adult value.
        if (name == Stomach) return (c.Rule.TryGetValue(name, out float rule) ? rule : c.Model.Base.TryGetValue(name, out float own) ? own : 100, 3);
        if (c.Model.PresetSeen) return null;
        if (face && NeutralFace(c, name)) return (0, 5);
        // A recruit or start child: nothing in the originals moves such a slider, so its own value is what it would have as an adult.
        return (c.Model.Base.TryGetValue(name, out float based) ? based : face ? 0 : 100, 5);
    }

    /// <summary>
    /// The anchor of a slider by the name it has in the record, as <see cref="Compute"/> uses it for a slider the model draws. For any
    /// other one it is what the rules give, and <see cref="Compute"/> does not use it: that slider is plain. In a pair of face sliders rule 5 is
    /// used only when neither has an anchor by rule 1 or 2; otherwise a missing one counts as 0 (3.3), which is no rule: 0 here.
    /// For a horn it is <see cref="HornOwn"/>.
    /// </summary>
    internal static (double Value, int Rule)? AnchorOf(Child c, string name, RaceEntry? entry)
    {
        string prefix = name.StartsWith(BonePrefix, StringComparison.Ordinal) ? BonePrefix : "", key = name[prefix.Length..];
        if (prefix.Length > 0 && GrowthCurve.FindShek(c.Female, key) is not null) return HornOwn(c, name, entry);

        bool shek = BoneNamed(entry);

        // Only the first of a pair has a row in the curve, and not for each sex: without one the two are no pair but plain sliders.
        foreach ((string first, string second) in Pairs)
        {
            if ((key != first && key != second) || !GrowthCurve.IsFaceKey(c.Female, shek, first)) continue;

            bool missing = Aimed(c, name) is null && Aimed(c, prefix + (key == first ? second : first)) is not null;
            return missing ? (0, 0) : Anchor(c, name, face: true);
        }

        return Anchor(c, name, GrowthCurve.IsFaceKey(c.Female, shek, key));
    }

    /// <summary>
    /// The grown value of a Shek child's horn slider and the rule that gave it (V237, point 4), or null when nobody knows it and the slider is plain. Its
    /// target, else its goal, as any other. Without either:
    /// a slider that the race's growth list moves has none, because its rule value and the record's are a child's and the horn would grow twice;
    /// for a child with newborn values it is where the preset leaves the slider (rule 4), and else its rule value, which nothing moves;
    /// for a recruit or start child its own value, 0 when its record has none (rule 5).
    /// Not the 0 of a boy without parents (<see cref="NeutralFace(Child, string)"/>): answer 212 is about nose, mouth and brows.
    /// </summary>
    internal static (double Value, int Rule)? HornOwn(Child c, string name, RaceEntry? entry)
    {
        if (c.Target.TryGetValue(name, out float target)) return (target, 1);
        if (c.Goal.TryGetValue(name, out float goal)) return (goal, 2);
        if (entry?.Grows(name, c.Female) == true) return null;
        if (!c.Model.PresetSeen) return (c.Model.Base.GetValueOrDefault(name), 5);
        if (entry?.Preset?.LastOrDefault(p => p.Name == name && Applies(p.Sex, c.Female)) is { } preset) return (PresetRule.Landing(preset, null), 4);
        return c.Rule.TryGetValue(name, out float rule) ? (rule, 4) : null;
    }

    /// <summary>
    /// The numbers of a wrapped newborn: its body has the sizes of the tables and not its own. Nobody sees that body, but the cloth hangs on its bones and was
    /// made for these sizes, and so was the hold (V247 B and C). Its own would show there out of all proportion: a leg's length goes by Height and Leg length
    /// together less 100, 14 for a newborn boy, and a child who is to be a little shorter than most has half of it and a cloth 8 cm too short.
    /// </summary>
    internal static Dictionary<string, float> Wrapped(IReadOnlyDictionary<string, float> floats, bool female, bool shek, double q)
    {
        var wrapped = new Dictionary<string, float>(floats, StringComparer.Ordinal);
        foreach (string key in GrowthCurve.ModelledKeys(female, shek))
        {
            if (!GrowthCurve.IsFaceKey(female, shek, key) && wrapped.ContainsKey(key)) wrapped[key] = (float)GrowthCurve.Drawn(female, shek, key, 100, q);
        }

        return wrapped;
    }

    /// <summary>
    /// The look at drawn age <paramref name="q"/>, or null by the gate: growth has not given the child its targets, and nothing
    /// of the model is drawn, no factor, no layer. <paramref name="breastMinimum"/> is the editor's lower limit of
    /// <c>Breast size</c> for the child's race, null when there is none; <paramref name="layers"/> the layers of 3.5.
    /// Values are not clamped to editor limits, a face weight only to its key's own (<see cref="GrowthCurve.Held"/>). <paramref name="sampled"/> gets the names whose value was taken from <c>Rule</c>.
    /// With <paramref name="grown"/> (<see cref="FaceSkin.GrownOf"/>) the face skin is that of these genes on <paramref name="day"/>,
    /// without it the child's own at <paramref name="q"/>.
    /// </summary>
    internal static DrawnLook? Compute(Child c, double q, RaceEntry? entry, double faceStrength, double? breastMinimum, IReadOnlyList<LayerState> layers,
        ISet<string>? sampled = null, Genes? grown = null, double day = 0)
    {
        if (c.Target.Count == 0) return null;

        bool female = c.Female, shek = BoneNamed(entry);
        string prefix = shek ? BonePrefix : "";
        var floats = new Dictionary<string, float>(StringComparer.Ordinal);

        foreach (string key in GrowthCurve.ModelledKeys(female, shek))
        {
            if (key.StartsWith(BoneFactors.Prefix, StringComparison.Ordinal)) continue;

            if (!GrowthCurve.IsFaceKey(female, shek, key))
            {
                // 2. Body: anchor x table / 100.
                if (Anchor(c, key, face: false) is { } body)
                {
                    floats[key] = (float)GrowthCurve.Drawn(female, shek, key, body.Value, q);
                    if (body.Rule == 3 && c.Rule.ContainsKey(key)) sampled?.Add(key);
                }

                continue;
            }

            string name = prefix + key;
            double added = faceStrength * GrowthCurve.Value(female, shek, key, q);
            if (!Pairs.TryGetValue(key, out string? other))
            {
                // 3. Face, single: anchor + strength x table, held at the key's limits.
                if (Anchor(c, name, face: true) is { } single) floats[name] = (float)GrowthCurve.Held(female, shek, key, single.Value, single.Value + added);
                continue;
            }

            // 4. Face, paired: one axis in two sliders. Rule 5 only when neither has a target or goal; otherwise a missing one
            // counts as 0, as in the patch. With neither an anchor at all, both are plain.
            string second = prefix + other;
            double? first = Aimed(c, name), partner = Aimed(c, second);
            if (first is null && partner is null)
            {
                if (c.Model.PresetSeen) continue;

                bool neutral = NeutralFace(c);
                first = neutral ? 0 : c.Model.Base.GetValueOrDefault(name);
                partner = neutral ? 0 : c.Model.Base.GetValueOrDefault(second);
            }

            if (GrowthCurve.Find(female, shek, key)!.Signed)
            {
                floats[name] = (float)((first ?? 0) + added);
                floats[second] = (float)(partner ?? 0);
                continue;
            }

            double own = (first ?? 0) - (partner ?? 0), v = GrowthCurve.Held(female, shek, key, own, own + added);
            floats[name] = (float)Math.Max(v, 0);
            floats[second] = (float)Math.Max(-v, 0);
        }

        // The horns of a child on the Shek heads (V237): their own rows, no pairs. One without a grown value is plain.
        if (prefix.Length > 0)
            foreach (string key in GrowthCurve.ShekKeys(female))
                if (HornOwn(c, prefix + key, entry) is { } horn) floats[prefix + key] = (float)GrowthCurve.ShekDrawn(female, key, horn.Value, q, faceStrength);

        // 5. A girl's Breast size by its own rule: the editor's minimum until puberty. No limit or no anchor: plain.
        if (female && breastMinimum is double minimum && Anchor(c, GrowthCurve.BreastKey, face: false) is { } breast)
            floats[GrowthCurve.BreastKey] = (float)GrowthCurve.Breast(minimum, breast.Value, q);

        // The rest of a neutral face: before the plain sliders, which would draw the ready-made child face again.
        if (NeutralFace(c))
        {
            foreach (string key in PlainFace)
                if (!floats.ContainsKey(prefix + key) && c.Rule.ContainsKey(prefix + key) && Aimed(c, prefix + key) is null) floats[prefix + key] = 0;
        }

        // 1. Plain sliders: every name of the race's growth list or preset for the sex that has a rule value and that the model
        // did not draw above (not modelled, or without an anchor) is drawn at its rule value.
        if (entry is not null)
        {
            foreach (GrowthSlider slider in entry.Growth.Sliders)
                if (Applies(slider.Sex, female) && !floats.ContainsKey(slider.Name) && c.Rule.TryGetValue(slider.Name, out float rule)) Plain(slider.Name, rule);
            foreach (PresetEntry preset in entry.Preset ?? [])
                if (Applies(preset.Sex, female) && !floats.ContainsKey(preset.Name) && c.Rule.TryGetValue(preset.Name, out float rule)) Plain(preset.Name, rule);
        }

        void Plain(string name, float rule)
        {
            floats[name] = rule;
            sampled?.Add(name);
        }

        // 6 and 7. Bone factors; the step of the painted chest, girls only; the navel has none. 9, the face skin
        // (design/faceskin.md 3.6), is computed with the rest of the look. 10, the hair by the drawn age, whatever set that age (V230 D 1).
        int chest = female ? (int)Math.Round(ChestMorph.Strength(q) * ChestSteps) : 0;
        var side = new LookSide(BoneFactors.For(female, shek, q), chest, 0, grown is null ? FaceSkin.SideFor(c, q) : FaceSkin.SideFor(grown, day)) { Shek = chest > 0 && shek, Hair = AgeHair.At(q), MuscleAge = grown is null && q < GrowthCurve.AdultAge && BoneFactors.Available ? (float)q : null };
        return new DrawnLook(q, floats, side, layers);
    }

    /// <summary>"When it is made" (2.1): the record's value of each slider the model may write.</summary>
    internal static void TakeBase(Child c, RaceEntry? entry, Meitou.Data.Fcs.FcsRecord record)
    {
        foreach (string name in ModelNames(c.Female, BoneNamed(entry)))
            if (record.Floats.TryGetValue(name, out float value)) c.Model.Base[name] = value;
        // A child of the world that was drawn before it joined: what it had before that.
        if (!StrangerMarks.Has(record.Floats)) return;

        var before = new Dictionary<string, float>(c.Model.Base, StringComparer.Ordinal);
        StrangerMarks.Undo(record.Floats, before);
        foreach (string name in ModelNames(c.Female, BoneNamed(entry)))
        {
            if (before.TryGetValue(name, out float own)) c.Model.Base[name] = own;
            else c.Model.Base.Remove(name);
        }
    }

    /// <summary>
    /// The face sliders the model draws since the faces by age (2026-12-26), a girl's and a boy's. Every build before that left them to the record
    /// and noted nothing of them, so in its saves <c>Base</c> has none of them.
    /// </summary>
    private static readonly string[] LaterGirl = ["wide_nose", "narrow_cheekbones", "wide_cheekbones", "up_chin", "down_chin"],
        LaterBoy = ["narrow_cheekbones", "wide_cheekbones", "close_eyes"];

    /// <summary>The brow's tilt of a girl, which came with the heads by the tables (V244, answers 385 and 386). Not of a Shek girl: she has no such row.</summary>
    private static readonly string[] LaterBrow = ["tiltup_brow", "tiltdown_brow"];

    /// <summary>The bridge of a girl's nose, which came with the mend of her nose (V244, answer 438); a Shek girl has it too.</summary>
    private static readonly string[] LaterBridge = ["arch_nose"];

    /// <summary>
    /// A child that a build before the faces by age has noted: its own values of the sliders that came with them, without which they would count as 0,
    /// also at 18. True when one was added. To be asked before the first look after a load is computed.
    /// Choice: <see cref="Child.Rule"/> is the source and not the record. It took every number of the record when the child was tagged, and nothing in
    /// the originals moves such a slider; the record of a boy without parents has the 0 of the neutral face there, and that of a save which a trial
    /// build has already been at has the drawn value. One that <c>Base</c> has any of is passed over: a build that knows them noted it, and one that is
    /// missing beside it was not in the record. The horns (V237) came after the faces, so they are asked for by themselves; of them only those that growth
    /// does not move, as the rule value of the others is a child's.
    /// </summary>
    internal static bool TakeLater(Child c, RaceEntry? entry)
    {
        // Not noted at all yet: that is TakeBase's. And a child with newborn values has no own ones (anchor rule 4).
        if (c.Model.PresetSeen || (!c.Model.HasDrawn && c.Model.Base.Count == 0)) return false;

        string prefix = BoneNamed(entry) ? BonePrefix : "";
        bool faces = TakeLater(c, [.. (c.Female ? LaterGirl : LaterBoy).Select(key => prefix + key)]);
        bool horns = prefix.Length > 0 && TakeLater(c, [.. GrowthCurve.ShekKeys(c.Female).Select(key => prefix + key).Where(name => entry?.Grows(name, c.Female) != true)]);
        bool brow = c.Female && prefix.Length == 0 && TakeLater(c, LaterBrow);
        bool bridge = c.Female && TakeLater(c, [.. LaterBridge.Select(key => prefix + key)]);
        return faces || horns || brow || bridge;
    }

    /// <summary>The sliders that came with one build, all or none of them.</summary>
    private static bool TakeLater(Child c, string[] names)
    {
        if (names.Any(c.Model.Base.ContainsKey)) return false;

        bool added = false;
        foreach (string name in names)
        {
            if (!c.Rule.TryGetValue(name, out float own)) continue;

            c.Model.Base[name] = own;
            added = true;
        }

        return added;
    }

    /// <summary>
    /// What a child that leaves the model is written with (3.1, "A child that stops being tracked"): the rule value of every
    /// slider of the last drawn look that has one.
    /// </summary>
    internal static Dictionary<string, float> Leaving(Child c, DrawnLook? drawn)
    {
        var floats = new Dictionary<string, float>(StringComparer.Ordinal);
        if (drawn is null) return floats;

        foreach (string name in drawn.Floats.Keys)
            if (c.Rule.TryGetValue(name, out float rule)) floats[name] = rule;
        return floats;
    }
}
