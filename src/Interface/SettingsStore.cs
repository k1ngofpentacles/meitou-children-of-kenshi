using Meitou.Modding;

namespace MeitouChildrenOfKenshi;

/// <summary>
/// The settings of the run of the game (design/interface.md 2.1; decision V76 d): the page object the engine writes, the values typed
/// with <c>cok-set</c> or read by an import, and the snapshot made of both, which is what the rules read. One for the run, held by
/// <see cref="CokHost"/>: a typed value therefore holds across a load and ends with the game.
/// The page is changed on the interface thread and a value is typed in the tick; both make a new snapshot under one lock, so the
/// newer snapshot is never replaced by an older one. Reading <see cref="Current"/> takes no lock.
/// </summary>
public sealed class SettingsStore(Action<string> log)
{
    private readonly Lock _gate = new();

    // The overlay: by property name, the value in the property's own type, as SettingsSnapshot.Convert returned it.
    private readonly Dictionary<string, object> _typed = new(StringComparer.Ordinal);

    // What the import of this start took, until the first frame has given it to the page. Not in the overlay: the page's value counts
    // from then on.
    private readonly Dictionary<string, object> _imported = new(StringComparer.Ordinal);
    private ModSettingsGroup? _group;
    private CokSettings _page = new();
    private ListReading _lists = ListReading.None;
    private volatile SettingsSnapshot _current = SettingsSnapshot.Default;

    /// <summary>What the page's button "Read lists.txt again" does; it is pressed on the interface thread.</summary>
    public Action? RereadLists { get; set; }

    /// <summary>The newest snapshot. Step 1 of the serial step takes it by reference.</summary>
    public SettingsSnapshot Current => _current;

    /// <summary>False until <see cref="AddPage"/> succeeded: the mod then plays with the defaults and what is typed.</summary>
    public bool HasPage { get; private set; }

    /// <summary>
    /// Gives the page object to the engine (<c>ModContext.AddSettings</c>) and builds the first snapshot right after it returns,
    /// because loading the player's saved values raises no event. If the engine refuses the page, the mod plays without one.
    /// </summary>
    public void AddPage(Func<CokSettings, ModSettingsGroup> addSettings)
    {
        try
        {
            _page.RereadLists = () => RereadLists?.Invoke();
            ModSettingsGroup group = addSettings(_page);
            group.Changed += _ => Build();
            _group = group;
            HasPage = true;
        }
        catch (Exception e)
        {
            // A page the engine refused half-way may hold some of the saved values: the defaults are a new object's.
            lock (_gate) _page = new CokSettings();
            log($"settings page missing: {e.Message.ReplaceLineEndings(" ")}; the defaults are used");
        }

        Build();
    }

    /// <summary>Lays a value over the page's until the game is closed, or until <see cref="End"/>. A typed and an imported value
    /// are the same kind of entry, so the later one counts. Returns the value now in force.</summary>
    /// <param name="value">Of the property's own type: what <see cref="SettingsSnapshot.Convert"/> returned.</param>
    public object Lay(SettingInfo info, object value)
    {
        lock (_gate)
        {
            _typed[info.Property] = value;
            return info.Get(BuildLocked());
        }
    }

    /// <summary>Ends an entry of the overlay, if there is one. Returns the page's value, which counts again.</summary>
    public object End(SettingInfo info)
    {
        lock (_gate)
        {
            _typed.Remove(info.Property);
            return info.Get(BuildLocked());
        }
    }

    /// <summary>Whether a typed or imported value lies over this property now. The import asks it before its two skips (V76 d).</summary>
    public bool Has(string property)
    {
        lock (_gate) return _typed.ContainsKey(property);
    }

    /// <summary>Whether the page holds the default of this property: the player has not chosen. True for a property the page does not
    /// have, and without a page.</summary>
    public bool PageAtDefault(string property) => _group?.Settings.FirstOrDefault(setting => setting.Key == property)?.IsDefault ?? true;

    /// <summary>The values of the import of a start with a page: in force at once, in one snapshot, until <see cref="KeepImported"/>.
    /// A typed value lies over them.</summary>
    public void LayImported(IEnumerable<(SettingInfo Info, object Value)> values)
    {
        lock (_gate)
        {
            foreach ((SettingInfo info, object value) in values) _imported[info.Property] = value;
            BuildLocked();
        }
    }

    /// <summary>Gives the waiting imported values to the page, whose event lets the engine keep them. Returns the properties the player
    /// changed on the page in the meantime: those are left alone. Host thread only, as the page is.</summary>
    public IReadOnlyList<string> KeepImported()
    {
        KeyValuePair<string, object>[] waiting;
        lock (_gate) waiting = [.. _imported];
        if (waiting.Length == 0 || _group is null) return [];

        // Outside the lock: each Set raises the page's event, which builds a snapshot and calls the engine.
        var left = new List<string>();
        foreach ((string property, object value) in waiting)
        {
            ModSetting setting = _group.Settings.First(s => s.Key == property);
            if (setting.IsDefault) setting.Set(value);
            else left.Add(property);
        }

        // Only now, so that no snapshot in between lacks a value.
        lock (_gate)
        {
            _imported.Clear();
            BuildLocked();
        }

        return left;
    }

    /// <summary>The properties that have an entry.
    /// Choice: in the order of the table of design/interface.md 3.5; no text gives the order of the line <c>typed:</c>.</summary>
    public IReadOnlyList<string> Typed
    {
        get
        {
            lock (_gate) return [.. SettingsSnapshot.All.Where(info => _typed.ContainsKey(info.Property)).Select(info => info.Property)];
        }
    }

    /// <summary>The lists of the last reading of a list file (<see cref="ListFiles"/>).</summary>
    public ListReading Lists
    {
        get
        {
            lock (_gate) return _lists;
        }
    }

    /// <summary>Takes the lists of a reading; they are in every snapshot from now on, until the next reading. A list the reading
    /// does not have is the shipped one.</summary>
    public void SetLists(ListReading lists)
    {
        lock (_gate)
        {
            _lists = lists;
            BuildLocked();
        }
    }

    private void Build()
    {
        lock (_gate) BuildLocked();
    }

    /// <summary>A new snapshot from the page and the overlay. Always a new object, also when no value differs: "an entry that is
    /// set or ended makes a new snapshot, as a change on the page does".</summary>
    private SettingsSnapshot BuildLocked()
    {
        // The lists of the list file are not part of the overlay: they hold until a list file is next read. The object of the
        // growth pace is the reading's own, so growth sees by the reference that a file was read again (design/growth.md 3.6).
        SettingsSnapshot next = SettingsSnapshot.From(_page) with
        {
            HourlyChance = _lists.HourlyChance ?? ShippedLists.HourlyChance,
            FertilityLines = _lists.FertilityLines ?? ShippedLists.FertilityLines,
            ConceptionLines = _lists.ConceptionLines ?? ShippedLists.ConceptionLines,
            ExplicitLines = _lists.ExplicitLines ?? ShippedLists.ExplicitLines,
            HungryLines = _lists.HungryLines ?? ShippedLists.HungryLines,
            GrowthPace = _lists.GrowthPace,
            NewbornHair = ShippedLists.NewbornHair.SetItems(_lists.NewbornHair),   // each heading by itself: a race and sex without one keeps the shipped list
        };
        if (_typed.Count + _imported.Count > 0)
        {
            foreach (SettingInfo info in SettingsSnapshot.All)
            {
                if (_typed.TryGetValue(info.Property, out object? value) || _imported.TryGetValue(info.Property, out value)) next = info.With(next, value);
            }
        }

        _current = next;
        return next;
    }
}
