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
    /// face sliders, the second of each pair, and a girl's <c>Breast size</c>. <c>Base</c> keeps the record's value of each.
    /// </summary>
    internal static IEnumerable<string> ModelNames(bool female, bool boneNamed)
    {
        string prefix = boneNamed ? BonePrefix : "";
        foreach (string key in GrowthCurve.ModelledKeys(female))
        {
            if (key.StartsWith(BoneFactors.Prefix, StringComparison.Ordinal)) continue;
            if (!GrowthCurve.IsFaceKey(female, key)) { yield return key; continue; }

            yield return prefix + key;
            if (Pairs.TryGetValue(key, out string? second)) yield return prefix + second;
        }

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
    /// </summary>
    internal static (double Value, int Rule)? AnchorOf(Child c, string name)
    {
        string prefix = name.StartsWith(BonePrefix, StringComparison.Ordinal) ? BonePrefix : "", key = name[prefix.Length..];

        // Only the first of a pair has a row in the curve, and not for each sex: without one the two are no pair but plain sliders.
        foreach ((string first, string second) in Pairs)
        {
            if ((key != first && key != second) || !GrowthCurve.IsFaceKey(c.Female, first)) continue;

            bool missing = Aimed(c, name) is null && Aimed(c, prefix + (key == first ? second : first)) is not null;
            return missing ? (0, 0) : Anchor(c, name, face: true);
        }

        return Anchor(c, name, GrowthCurve.IsFaceKey(c.Female, key));
    }

    /// <summary>
    /// The look at drawn age <paramref name="q"/>, or null by the gate: growth has not given the child its targets, and nothing
    /// of the model is drawn, no factor, no layer. <paramref name="breastMinimum"/> is the editor's lower limit of
    /// <c>Breast size</c> for the child's race, null when there is none; <paramref name="layers"/> the layers of 3.5.
    /// Values are not clamped to editor limits. <paramref name="sampled"/> gets the names whose value was taken from <c>Rule</c>.
    /// With <paramref name="grown"/> (<see cref="FaceSkin.GrownOf"/>) the face skin is that of these genes on <paramref name="day"/>,
    /// without it the child's own at <paramref name="q"/>.
    /// </summary>
    internal static DrawnLook? Compute(Child c, double q, RaceEntry? entry, double faceStrength, double? breastMinimum, IReadOnlyList<LayerState> layers,
        ISet<string>? sampled = null, Genes? grown = null, double day = 0)
    {
        if (c.Target.Count == 0) return null;

        bool female = c.Female;
        string prefix = BoneNamed(entry) ? BonePrefix : "";
        var floats = new Dictionary<string, float>(StringComparer.Ordinal);

        foreach (string key in GrowthCurve.ModelledKeys(female))
        {
            if (key.StartsWith(BoneFactors.Prefix, StringComparison.Ordinal)) continue;

            if (!GrowthCurve.IsFaceKey(female, key))
            {
                // 2. Body: anchor x table / 100.
                if (Anchor(c, key, face: false) is { } body)
                {
                    floats[key] = (float)GrowthCurve.Drawn(female, key, body.Value, q);
                    if (body.Rule == 3 && c.Rule.ContainsKey(key)) sampled?.Add(key);
                }

                continue;
            }

            string name = prefix + key;
            double added = faceStrength * GrowthCurve.Value(female, key, q);
            if (!Pairs.TryGetValue(key, out string? other))
            {
                // 3. Face, single: anchor + strength x table.
                if (Anchor(c, name, face: true) is { } single) floats[name] = (float)(single.Value + added);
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

            double v = (first ?? 0) - (partner ?? 0) + added;
            floats[name] = (float)Math.Max(v, 0);
            floats[second] = (float)Math.Max(-v, 0);
        }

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
        // (design/faceskin.md 3.6), is computed with the rest of the look.
        int chest = female ? (int)Math.Round(ChestMorph.Strength(q) * ChestSteps) : 0;
        var side = new LookSide(BoneFactors.For(female, q), chest, 0, grown is null ? FaceSkin.SideFor(c, q) : FaceSkin.SideFor(grown, day));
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
