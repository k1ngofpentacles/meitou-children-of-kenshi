using System.Collections.Concurrent;
using System.Diagnostics;
using System.Reflection;
using System.Runtime.CompilerServices;
using HarmonyLib;
using Meitou.Content;
using Meitou.Data;
using Meitou.Data.Characters;
using Meitou.Data.Fcs;
using Meitou.Data.Ogre;
using Meitou.Data.World;

namespace MeitouChildrenOfKenshi;

/// <summary>
/// The files the mod makes on a worker for the engine to draw, and the look records that wait for them (design/look.md 3.6,
/// points 4 and 5; design/faceskin.md 3.6, points 4 and 5). The body's painted maps use it, and the face skin uses the same one.
/// <para>
/// A file is known here by its full path and is in one of three states: asked for, made, or failed. Only a made file's name is
/// ever given to the engine. A failed one is never asked for again in the session. A look built while a file it needs is not
/// made keeps the game's file, and its record waits here, by weak reference, until all the files it lacks are finished one way
/// or the other; the look queue then builds that character's look anew (reason <c>Maps</c>).
/// </para>
/// <para>
/// No lost wake-up: a worker can finish a file between a look's question and its record's entry in the list. So the list is
/// looked through not only when a file has finished but also when it has a new entry, and the record is entered before the file
/// is asked for.
/// </para>
/// Safe from any thread: looks are built on several, files are finished on workers, and the queue asks from the mod's step.
/// </summary>
internal sealed class MadeFiles
{
    private enum State : byte
    {
        Asked,
        Made,
        Failed,
    }

    private sealed class Waiter(FcsRecord record)
    {
        public readonly WeakReference<FcsRecord> Record = new(record);
        public readonly HashSet<string> Files = new(StringComparer.OrdinalIgnoreCase);
    }

    private readonly ConcurrentDictionary<string, State> _files = new(StringComparer.OrdinalIgnoreCase);
    private readonly List<Waiter> _waiting = [];
    private readonly Action<Action> _run;

    // Choice: at most two files are made at a time. After a load many children can need new files at once, and a face takes up to a
    // few seconds and some hundred megabytes: a thread for every file would take all those the engine shares with the mod. The
    // design has "a worker" and no number.
    private static readonly TaskScheduler Workers = new ConcurrentExclusiveSchedulerPair(TaskScheduler.Default, maxConcurrencyLevel: 2).ConcurrentScheduler;

    // Raised by a finished file and by a new entry; the step compares it with what it saw last.
    private long _changes;
    private long _seen;
    private int _finished;

    /// <param name="run">Runs a piece of work away from the caller's thread; a test gives its own to choose the moment.</param>
    internal MadeFiles(Action<Action>? run = null) => _run = run ?? (static work => Task.Factory.StartNew(work, CancellationToken.None, TaskCreationOptions.DenyChildAttach, Workers));

    /// <summary>How many files have finished in this session, made or failed.</summary>
    internal int Finished => Volatile.Read(ref _finished);

    /// <summary>How many records wait.</summary>
    internal int Waiting
    {
        get
        {
            lock (_waiting) return _waiting.Count;
        }
    }

    /// <summary>Whether a file this record waits for is not finished yet. It takes nothing off the list: for the character screen, whose
    /// figures are no character's.</summary>
    internal bool Waits(FcsRecord record)
    {
        lock (_waiting)
        {
            foreach (Waiter w in _waiting)
                if (w.Record.TryGetTarget(out FcsRecord? r) && ReferenceEquals(r, record))
                    return w.Files.Any(file => !_files.TryGetValue(file, out State state) || state == State.Asked);
        }

        return false;
    }

    /// <summary>Whether this record is on the list for a file of this folder, finished or not: until it is taken off (<see cref="Due"/>) its look is
    /// the one that was built without that file.</summary>
    internal bool Waits(FcsRecord record, string folder)
    {
        lock (_waiting)
        {
            foreach (Waiter w in _waiting)
                if (w.Record.TryGetTarget(out FcsRecord? r) && ReferenceEquals(r, record))
                    return w.Files.Any(file => file.StartsWith(folder, StringComparison.OrdinalIgnoreCase));
        }

        return false;
    }

    /// <summary>The file is whole and in place: its name may be given to the engine.</summary>
    internal bool IsMade(string path) => _files.TryGetValue(path, out State state) && state == State.Made;

    /// <summary>The file could not be made in this session: the game's own file stays, and nobody waits for it.</summary>
    internal bool IsFailed(string path) => _files.TryGetValue(path, out State state) && state == State.Failed;

    /// <summary>A worker has been asked for the file and has not finished it.</summary>
    internal bool IsAsked(string path) => _files.TryGetValue(path, out State state) && state == State.Asked;

    /// <summary>
    /// Enters a file that lies whole in the cache folder from an earlier session (design/faceskin.md 3.9: "every file left is
    /// checked ... and entered in the table of finished files"). Not counted as finished: nobody waits at the start.
    /// </summary>
    internal void Found(string path) => _files.TryAdd(path, State.Made);

    /// <summary>
    /// The record waits for these files. Called before <see cref="Ask"/>. One entry a record: a look that is built again while it
    /// waits adds what it lacks to the entry it has.
    /// </summary>
    internal void Wait(FcsRecord record, IEnumerable<string> files)
    {
        lock (_waiting)
        {
            Waiter? waiter = null;
            foreach (Waiter w in _waiting)
                if (w.Record.TryGetTarget(out FcsRecord? r) && ReferenceEquals(r, record))
                {
                    waiter = w;
                    break;
                }

            if (waiter is null) _waiting.Add(waiter = new Waiter(record));
            foreach (string file in files) waiter.Files.Add(file);
        }

        Interlocked.Increment(ref _changes);
    }

    /// <summary>
    /// Asks for a file once in a session: <paramref name="make"/> runs on a worker and says whether the file is in place. A
    /// file already asked for, made or failed is not asked for again. A throw of <paramref name="make"/> counts as failed.
    /// </summary>
    internal void Ask(string path, Func<bool> make)
    {
        if (!_files.TryAdd(path, State.Asked)) return;

        try
        {
            _run(() => Make(path, make));
        }
        catch (Exception)
        {
            // No worker could be started: the file is failed, or its records would wait for the whole session.
            Finish(path, false);
        }
    }

    private bool Make(string path, Func<bool> make)
    {
        bool made = false;
        try
        {
            made = make();
        }
        catch (Exception)
        {
            // The maker logs its own line; here only the state matters, so that nobody waits for good.
        }

        Finish(path, made);
        return made;
    }

    private readonly ConcurrentQueue<(string Path, Func<bool> Make)> _ahead = new();
    private volatile bool _aheadOff;
    private int _aheadOpen, _aheadMade;

    /// <summary>
    /// Makes files that no look has asked for yet, in their order (V233). One that a look asks for meanwhile is not held up by them: each worker
    /// takes one file and then goes to the end of the line, behind everything that was asked for. Called once in a session.
    /// </summary>
    /// <param name="done">Told on a worker when the last one is finished: how many were made.</param>
    internal void Ahead(IEnumerable<(string Path, Func<bool> Make)> files, Action<int> done)
    {
        foreach ((string Path, Func<bool> Make) file in files) _ahead.Enqueue(file);

        // Choice: both workers, as for the files of looks; the decision says "by the same worker" and no number.
        Volatile.Write(ref _aheadOpen, AheadAtOnce);
        for (int i = 0; i < AheadAtOnce; i++) Next(done);
    }

    private const int AheadAtOnce = 2;

    /// <summary>No further file is made ahead; one that is begun is finished.</summary>
    internal void StopAhead() => _aheadOff = true;

    private void Next(Action<int> done)
    {
        try
        {
            _run(() =>
            {
                while (!_aheadOff && _ahead.TryDequeue(out (string Path, Func<bool> Make) file))
                {
                    if (!_files.TryAdd(file.Path, State.Asked)) continue;

                    if (Make(file.Path, file.Make)) Interlocked.Increment(ref _aheadMade);
                    Next(done);
                    return;
                }

                if (Interlocked.Decrement(ref _aheadOpen) == 0) done(Volatile.Read(ref _aheadMade));
            });
        }
        catch (Exception)
        {
            // No worker: what is left is made when a look asks for it.
        }
    }

    /// <summary>
    /// Makes a file here and now, on the caller's thread, if nobody has asked for it yet. One a worker is at is left to the
    /// worker: the caller asks the table afterwards, and waits for that file as for any other.
    /// </summary>
    internal void MakeNow(string path, Func<bool> make)
    {
        if (_files.TryAdd(path, State.Asked)) Make(path, make);
    }

    /// <summary>The file is finished, one way or the other.</summary>
    internal void Finish(string path, bool made)
    {
        _files[path] = made ? State.Made : State.Failed;
        Interlocked.Increment(ref _finished);
        Interlocked.Increment(ref _changes);
    }

    /// <summary>
    /// For the mod's step, before the queue runs: the records whose files are now all finished, each taken off the list. Null
    /// when no file has finished and no record was entered since the last call, which is nearly every tick. A record nobody
    /// holds any more is taken off without a word.
    /// </summary>
    internal HashSet<FcsRecord>? Due()
    {
        long now = Interlocked.Read(ref _changes);
        if (now == _seen) return null;

        _seen = now;
        HashSet<FcsRecord>? due = null;
        lock (_waiting)
        {
            for (int i = _waiting.Count - 1; i >= 0; i--)
            {
                Waiter w = _waiting[i];
                if (!w.Record.TryGetTarget(out FcsRecord? record))
                {
                    _waiting.RemoveAt(i);
                    continue;
                }

                bool all = true;
                foreach (string file in w.Files)
                    if (!_files.TryGetValue(file, out State state) || state == State.Asked)
                    {
                        all = false;
                        break;
                    }

                if (!all) continue;

                (due ??= new HashSet<FcsRecord>(ReferenceEqualityComparer.Instance)).Add(record);
                _waiting.RemoveAt(i);
            }
        }

        return due;
    }
}

/// <summary>
/// The body's painted maps (design/look.md 3.6): the first part of the postfix on the engine's public
/// <c>CharacterAppearance.Build</c>. For a female look whose side entry has a chest or navel step, the body's colour map, its
/// normal map and its strong and skinny normal maps, and for the chest each vest layer's two maps, are replaced by flattened
/// copies (<see cref="ChestFlatten"/>), exactly as the patch's <c>ChestFlatHook.Apply</c> did. Changed against the patch: the step
/// comes from the side table and not from a record key, the copies lie in this mod's own cache folder, a source file is
/// found by this file's own rule, and where and how far a chest is flattened comes from the model of her body (V178).
/// <para>
/// The hook knows no world and answers the same for the same arguments (3.6, "In a world that was never told ready"). It runs
/// on the engine's threads, outside the core's catch, so each part has its own: it logs once and leaves the engine's result.
/// Nothing of Kenshi's art is shipped or changed: the copies are made on the player's machine from the player's files.
/// </para>
/// </summary>
internal static class SkinMaps
{
    /// <summary>The name <c>cok-hook-fail</c> knows the body's maps by (design/look.md 5).</summary>
    internal const string HookName = "maps";

    internal const string Member = "CharacterAppearance.Build";

    // The mod's id as its folders are named (Mod.Id; that file is not part of the offline program).
    private const string ModId = "MeitouChildrenOfKenshi";

    /// <summary>The chest and the navel have this many steps; the strength is step / 3 (3.6, point 2).</summary>
    internal const int Steps = ChildLook.ChestSteps;

    private static readonly string[] Setters = ["BodyTexture", "BodyNormal", "BodyNormalStrong", "BodyNormalSkinny"];

    private static MethodInfo?[] _setters = new MethodInfo?[Setters.Length];
    private static volatile bool _available;
    private static int _missingLogged, _faultLogged, _firstLogged, _sourceLogged, _shirtLogged, _searchLogged, _unmadeLogged;
    private static string _cache = "", _modFolder = "";

    // What a path of a record names on disk, and the name of its copy: asked of the disk once in a session, so that a look
    // built later costs a table lookup. A source that changes while the game runs is seen at the next start.
    private static readonly ConcurrentDictionary<(string Root, string File), string?> Sources = new();
    private static readonly ConcurrentDictionary<(string Source, FlattenKind Kind, int Step, FlattenRegion Region), string> Targets = new();
    private static Lazy<Dictionary<string, string>>? _byName;

    // The maps of shirts that Sources does not have, with what the other mods' folders have for them; also asked once in a session.
    private static readonly ConcurrentDictionary<(string Root, string File), string?> Shirts = new();
    private static int _shirtSearch = -1;

    /// <summary>The made files and the waiting records of this session. The face skin uses the same one.
    /// It holds nothing about a world: a file on disk is finished whatever is loaded.</summary>
    internal static MadeFiles Files { get; private set; } = new();

    /// <summary>For code that runs on the engine's threads and on workers: given at start, null without a game.</summary>
    internal static Action<string>? Log { get; set; }

    /// <summary>False when the hook or one of the four setters is not in place, or the part is treated as missing: the painted
    /// bust and navel stay as the game draws them.</summary>
    internal static bool Available => _available;

    /// <summary>True once the postfix is on the engine's method, whatever <see cref="Available"/> says. The face skin's part
    /// hangs on the same postfix.</summary>
    internal static bool HookIn { get; private set; }

    /// <summary>
    /// With the test commands unlocked (<c>cok-test on</c>) a copy that is lacking is made inside the build that asks for it, on
    /// that build's thread, so the look has its maps at once and no second look follows.
    /// Choice: the design makes copies on a worker and builds the look anew when they are finished (3.6, points 4 and 5). When
    /// that second look comes depends on the machine's speed and on what an earlier run left in the cache folder (cold: one more
    /// look, a second or two later; warm: none), so a scenario with a girl could not count looks: look-start-child failed on
    /// that at the first run with this unit (2026-12-23, sim host, whose cache is new after every build). A scenario pays the
    /// wait instead; a player, who never unlocks the test commands, gets the worker. The other possibility was a step in every
    /// scenario with a girl that waits for the worker's lines, and a cache emptied before each. look-skinmaps tests the worker's
    /// way by drawing its girl before it unlocks the tests. For a decision sitting (the choices file).
    /// </summary>
    internal static bool InPlace
    {
        get => _inPlace;
        set
        {
            _inPlace = value;

            // What a scenario finds made must not depend on how far the files made ahead have come.
            if (value) Files.StopAhead();
        }
    }

    private static volatile bool _inPlace;

    /// <summary>How many looks have had a map replaced, for a test.</summary>
    internal static int Swapped => Volatile.Read(ref _swapped);

    private static int _swapped;

    /// <summary>The strength of a step: 3 is 1, 2 is 0.667, 1 is 0.333.</summary>
    internal static float Strength(int step) => Math.Clamp(step, 0, Steps) / (float)Steps;

    #region Start

    /// <summary>
    /// Puts the postfix on <c>CharacterAppearance.Build</c> and looks the four setters up, once (design/look.md 5: "check all four
    /// once at start"). A member that is not found, or a patch that fails, never stops the mod: one line, and the painted maps stay.
    /// </summary>
    internal static void Install(Harmony harmony, Action<string> log, string modFolder)
    {
        Log = log;
        _modFolder = modFolder;
        try
        {
            if (!BuildHook.Find())
            {
                Missing(Member + " with 4 arguments");
                return;
            }

            for (int i = 0; i < Setters.Length; i++)
                if ((_setters[i] = AccessTools.PropertySetter(typeof(CharacterAppearance), Setters[i])) is null)
                {
                    // The hook still goes in below for the face skin's part, which needs other setters.
                    Missing("the setter of CharacterAppearance." + Setters[i]);
                    break;
                }

            harmony.CreateClassProcessor(typeof(BuildHook)).Patch();
            HookIn = true;
            if (_missingLogged != 0) return;

            _cache = LoadCaches.Folder(ModId, "skin-maps");
            Open(_cache, Files);
            _available = true;
        }
        catch (Exception e)
        {
            Missing($"{Member} ({e.GetType().Name}: {e.Message.ReplaceLineEndings(" ")})");
        }
    }

    /// <summary>The cache folder at the start: what no look asks for any more goes, what is whole goes into the table.</summary>
    internal static void Open(string folder, MadeFiles files)
    {
        int outdated = DropOutdated(folder);
        if (outdated > 0) Say($"[cok] skin maps: {outdated} of an earlier version deleted");
        int found = FindMade(folder, files);
        if (found > 0) Say($"[cok] skin maps: {found} made earlier");
    }

    /// <summary>
    /// Deletes the copies of a chest an earlier version of the mod made: no look asks for their names again, and each is over 5 MB.
    /// Choice: the design has this rule for the face's files (design/faceskin.md 3.9: "files with another algorithm version are deleted") and
    /// none for the body's, whose arithmetic had not changed before unit look-21. The other possibility is to leave them for good.
    /// </summary>
    internal static int DropOutdated(string folder)
    {
        if (!Directory.Exists(folder)) return 0;

        int dropped = 0;
        foreach (string path in Directory.EnumerateFiles(folder, "*.dds").Where(static p => ChestFlatten.IsOutdated(Path.GetFileName(p))).ToArray())
            try
            {
                File.Delete(path);
                dropped++;
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                // Somebody holds it: it costs its bytes until the next start.
            }

        return dropped;
    }

    /// <summary>
    /// Enters every whole .dds of a cache folder in the table, so that a second start builds none and a load costs one look and
    /// not two. A file that is not whole (cut short by a crash or by a test) is deleted here, before any look is built: its name
    /// has not been given to the engine in this session, and the worker makes it again when a look asks.
    /// Choice: design/look.md 3.6 has the body's maps "exactly as" the patch, which asked the disk in the hook; faceskin.md 3.9
    /// fills the table from the folder at the start for the face skin. The same is done here for the body's maps: one table, and
    /// no disk access where looks are built.
    /// </summary>
    internal static int FindMade(string folder, MadeFiles files)
    {
        if (!Directory.Exists(folder)) return 0;

        int found = 0;
        foreach (string path in Directory.EnumerateFiles(folder, "*.dds"))
        {
            if (Dxt5.IsWholeFile(path))
            {
                files.Found(Path.GetFullPath(path));
                found++;
                continue;
            }

            try
            {
                File.Delete(path);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                // It stays; it is not in the table, and the worker's attempt to make it fails with its own line.
            }
        }

        return found;
    }

    /// <summary>The line of design/look.md 5, once, and the flag.</summary>
    internal static void Missing(string member)
    {
        _available = false;
        if (Interlocked.Exchange(ref _missingLogged, 1) == 0)
            Say($"[cok] look: {member} not found; the painted bust and navel stay as the game draws them");
    }

    /// <summary><c>cok-hook-fail maps</c>: this part of the postfix is treated as missing until the game is closed.</summary>
    internal static void TreatAsMissing() => Missing(Member);

    /// <summary>For a test without a game: a fresh table, the flag, and where copies go and sources are looked for.</summary>
    internal static void ForTest(MadeFiles files, bool available, string cache, string modFolder)
    {
        Files = files;
        _inPlace = false;
        _available = available;
        _cache = cache;
        _modFolder = modFolder;
        Sources.Clear();
        Shirts.Clear();
        Targets.Clear();
        _byName = null;
        _missingLogged = _faultLogged = _firstLogged = _sourceLogged = _shirtLogged = _searchLogged = _unmadeLogged = 0;
        Judged.Clear();
        _shirtSearch = -1;
        for (int i = 0; i < Setters.Length; i++) _setters[i] ??= AccessTools.PropertySetter(typeof(CharacterAppearance), Setters[i]);
    }

    private static void Say(string line)
    {
        try
        {
            Log?.Invoke(line);
        }
        catch (Exception)
        {
            // Nothing can be said about a logger that cannot log.
        }
    }

    #endregion

    #region The postfix

    [HarmonyPatch]
    internal static class BuildHook
    {
        private static MethodBase? _target;
        private static int _clothesLogged;

        internal static bool Find()
        {
            _target = AccessTools.Method(typeof(CharacterAppearance), "Build",
                [typeof(GameDatabase), typeof(string), typeof(string), typeof(CharacterOptions)]);
            return _target is not null && ((MethodInfo)_target).ReturnType == typeof(CharacterAppearance);
        }

        private static bool Prepare() => _target is not null;

        private static MethodBase TargetMethod() => _target!;

        // A fault here leaves the options as the engine gave them.
        private static void Prefix(ref CharacterOptions? options)
        {
            try
            {
                options = InfantClothes.Dressed(options);
            }
            catch (Exception e)
            {
                Clothes(e);
            }
        }

        private static void Clothes(Exception e)
        {
            if (Interlocked.Exchange(ref _clothesLogged, 1) == 0) Say($"[cok] look failed: an infant's clothes: {e.GetType().Name}: {e.Message.ReplaceLineEndings(" ")}");
        }

        // Each part has its own catch, so that a fault in one does not take the other away (design/look.md 3.6).
        private static void Postfix(string installRoot, CharacterAppearance __result)
        {
            if (__result is null) return;

            try
            {
                InfantClothes.Wrap(__result);
            }
            catch (Exception e)
            {
                Clothes(e);
            }

            if (_available)
            {
                try
                {
                    Body(installRoot, __result);
                }
                catch (Exception e)
                {
                    if (Interlocked.Exchange(ref _faultLogged, 1) == 0)
                        Say($"[cok] look failed: skin maps: {e.GetType().Name}: {e.Message.ReplaceLineEndings(" ")}");
                }
            }

            // The head's sheet and the freckles, for both sexes (design/faceskin.md 3.6).
            if (FaceSkin.Available || FaceSkin.OverlayAvailable)
            {
                try
                {
                    FaceSkin.Face(installRoot, __result);
                }
                catch (Exception e)
                {
                    FaceSkin.Fault(e);
                }
            }
        }
    }

    /// <summary>
    /// Points 1 to 4 of design/look.md 3.6 for one look. Every name is worked out before anything is set, so that a throw
    /// there leaves the game's maps.
    /// </summary>
    internal static void Body(string installRoot, CharacterAppearance c)
    {
        // 1. Not female, or an animal, or no side entry, or both steps 0.
        if (!c.Female || c.Animal is not null || c.Body?.Record is not { } record || LookSides.Of(record) is not { } side) return;

        // 2. A girl's chest, or a pregnant woman's navel: one region a look; no child is pregnant.
        bool chest = side.ChestStep > 0;
        FlattenRegion region = !chest ? FlattenRegion.Navel : side.Shek ? FlattenRegion.ChestShek : FlattenRegion.Chest;
        int step = Math.Min(chest ? side.ChestStep : side.NavelStep, Steps);
        if (step <= 0) return;

        // What the look names, each with the file it is made from and the name of its copy. One entry a copy: a race may name
        // one file for two maps.
        var wanted = new List<(string Target, string Source, FlattenKind Kind)>();

        int Want(string? file, FlattenKind kind, bool shirt = false)
        {
            if (string.IsNullOrEmpty(file) || (shirt ? ShirtSource(installRoot, file) : Source(installRoot, file)) is not { } source) return -1;

            string target = Target(source, kind, step, region);
            int at = wanted.FindIndex(w => string.Equals(w.Target, target, StringComparison.OrdinalIgnoreCase));
            if (at >= 0) return at;

            wanted.Add((target, source, kind));
            return wanted.Count - 1;
        }

        // 3. The body: colour, normal, and the strong and skinny normals. The vest layers: the coverage is the normal map's
        // alpha, which the copy keeps byte for byte. A shirt has no navel painted on it.
        int[] body =
        [
            Want(c.BodyTexture, FlattenKind.Diffuse), Want(c.BodyNormal, FlattenKind.BodyNormal),
            Want(c.BodyNormalStrong, FlattenKind.BodyNormal), Want(c.BodyNormalSkinny, FlattenKind.BodyNormal),
        ];
        var vests = new List<(int Index, int Diffuse, int Normal)>();
        for (int i = 0; chest && i < c.BodyLayers.Count; i++)
            vests.Add((i, Want(c.BodyLayers[i].Diffuse, FlattenKind.Diffuse, shirt: true), Want(c.BodyLayers[i].Normal, FlattenKind.VestNormal, shirt: true)));

        float strength = Strength(step);
        bool Unknown((string Target, string Source, FlattenKind Kind) w) => !Files.IsMade(w.Target) && !Files.IsFailed(w.Target);

        // Under the test lock the copies that are lacking are made here, side by side (see InPlace).
        if (_inPlace && wanted.Exists(Unknown))
            Parallel.ForEach(wanted.Where(Unknown).ToArray(), w => Files.MakeNow(w.Target, () => Make(w.Target, w.Source, w.Kind, strength, region)));

        string? Made(int want) => want >= 0 && Files.IsMade(wanted[want].Target) ? wanted[want].Target : null;

        bool any = false;
        for (int i = 0; i < body.Length; i++)
            if (Made(body[i]) is { } path)
            {
                _setters[i]!.Invoke(c, [path]);
                any = true;
            }

        foreach ((int index, int diffuse, int normal) in vests)
        {
            BodyLayer layer = c.BodyLayers[index];
            if (Made(diffuse) is null && Made(normal) is null) continue;

            c.BodyLayers[index] = layer with { Diffuse = Made(diffuse) ?? layer.Diffuse, Normal = Made(normal) ?? layer.Normal };
            any = true;

            string? brought = Made(diffuse) is not null ? OfAnotherMod(installRoot, layer.Diffuse) : null;
            brought ??= Made(normal) is not null ? OfAnotherMod(installRoot, layer.Normal) : null;
            if (brought is not null && Interlocked.Exchange(ref _shirtLogged, 1) == 0)
                Say($"[cok] first skin map of another mod's shirt: {brought}, chest step {step}; the first search in the mods' folders took {_shirtSearch} ms");
        }

        if (any) Interlocked.Increment(ref _swapped);
        if (chest && wanted.Find(static w => Files.IsFailed(w.Target)) is { Source: { } unmade } && Interlocked.Exchange(ref _unmadeLogged, 1) == 0)
            Say($"[cok] skin maps: no copy of {Path.GetFileName(unmade)} could be made; a girl is drawn with the game's own");

        // 4. A copy not ready leaves the game's file in place. The record goes on the list first and the files are asked for
        // second, or a file finished in between would wake nobody (design/faceskin.md 3.6, point 5).
        if (wanted.Exists(Unknown))
        {
            (string Target, string Source, FlattenKind Kind)[] lacking = wanted.Where(Unknown).ToArray();
            Files.Wait(record, lacking.Select(static w => w.Target));
            foreach ((string target, string source, FlattenKind kind) in lacking)
                Files.Ask(target, () => Make(target, source, kind, strength, region));
        }
        else if (any && Interlocked.Exchange(ref _firstLogged, 1) == 0)
        {
            Say($"[cok] first skin map: {(chest ? "chest" : "navel")} step {step}");
        }
    }

    /// <summary>The full path of the copy of a source file for a step.</summary>
    private static string Target(string source, FlattenKind kind, int step, FlattenRegion region) => Targets.GetOrAdd((source, kind, step, region),
        static (key, cache) => Path.Combine(cache, ChestFlatten.CacheName(key.Source, key.Kind, Strength(key.Step), key.Region)), _cache);

    // Whether a look lacks a copy, settled when it is first asked about: it stays what it is, and another look takes its place.
    private static readonly ConditionalWeakTable<CharacterAppearance, object> Judged = new();
    private static readonly object LacksOne = new(), LacksNone = new();

    /// <summary>
    /// Whether this is a girl's look that was built while a copy of her body's or her shirt's maps was not made yet, so that the grown woman's paint is
    /// on it (V233). Asked by her record: the look the engine draws is a copy of the built one (<c>WithSimulationBulges</c>), and both have that.
    /// Choice: her face files do not count. The decision is about the painted chest, and calls only the flattened files copies.
    /// </summary>
    internal static bool Lacks(CharacterAppearance look) => _available && look.Female && ReferenceEquals(Judged.GetValue(look, static l =>
        l.Body?.Record is { } record && LookSides.Of(record) is { ChestStep: > 0 } && Files.Waits(record, _cache) ? LacksOne : LacksNone), LacksOne);

    /// <summary>
    /// The copies any girl of these peoples needs whatever she wears, at every step of the chest, the youngest girls' first (V233, point 3). A shirt's are
    /// made when a girl first wears it. A map that is not found is passed over without a word: the first look that names it says so.
    /// </summary>
    internal static IEnumerable<(string Path, Func<bool> Make)> Ahead(string installRoot, IReadOnlyList<(GameRecord Race, bool Shek)> races)
    {
        if (!_available) yield break;

        for (int s = Steps; s > 0; s--)
            foreach ((GameRecord race, bool shek) in races)
                foreach ((string field, FlattenKind kind) in BodyFields)
                {
                    if (race.GetPath(field) is not { Length: > 0 } file || Source(installRoot, file, quiet: true) is not { } source) continue;

                    (int step, FlattenRegion region) = (s, shek ? FlattenRegion.ChestShek : FlattenRegion.Chest);
                    string target = Target(source, kind, step, region);
                    yield return (target, () => Make(target, source, kind, Strength(step), region));
                }
    }

    /// <summary>Where a race names its women's body maps (<c>CharacterAppearance.Build</c>), in the order of <see cref="Setters"/>.</summary>
    private static readonly (string Field, FlattenKind Kind)[] BodyFields =
    [
        ("body texture female", FlattenKind.Diffuse), ("nm female", FlattenKind.BodyNormal), ("nm female strong", FlattenKind.BodyNormal), ("nm female skinny", FlattenKind.BodyNormal),
    ];

    /// <summary>On a worker: the copy in place, whole. A file of that name that is not whole was not given to the engine (the
    /// table is filled from whole files only), so it may be replaced.</summary>
    private static bool Make(string target, string source, FlattenKind kind, float strength, FlattenRegion region)
    {
        if (File.Exists(target))
        {
            if (Dxt5.IsWholeFile(target)) return true;
            File.Delete(target);
        }

        return ChestFlatten.Build(source, kind, strength, Path.GetDirectoryName(target)!, static s => Say("[cok] " + s), region) is not null
            && Dxt5.IsWholeFile(target);
    }

    #endregion

    #region Source files

    /// <summary>
    /// The file a record's path names (design/look.md 3.6): under the install, then in this mod's folder, then by bare name in
    /// both. The engine does this through its asset locator, which a code mod is not handed; this is the mod's own copy of the
    /// rule for the files involved. Null when nothing is found: the game's map stays, and one line says so once.
    /// The folders of other mods are not searched here: a body's or a head's own map that another mod replaces is not followed.
    /// </summary>
    /// <param name="quiet">Say nothing when it is not found: the face skin asks for files whose absence has its own rule.</param>
    internal static string? Source(string installRoot, string file, bool quiet = false)
    {
        string? source = Sources.GetOrAdd((installRoot, file), Find);
        if (source is null && !quiet) NotFound(file);
        return source;
    }

    private static void NotFound(string file)
    {
        if (Interlocked.Exchange(ref _sourceLogged, 1) == 0) Say($"[cok] skin maps: '{file}' not found on disk; the game's map stays");
    }

    /// <summary>
    /// The file of a shirt's map (a vest layer's): as <see cref="Source"/>, and only where that finds nothing, in the folders of the enabled
    /// mods. A shirt of a Workshop mod names its maps <c>./mods/&lt;name&gt;/...</c>, a folder that is there only for a mod installed by hand.
    /// The file is read and never written; its copy lies in this mod's cache folder like every other.
    /// </summary>
    internal static string? ShirtSource(string installRoot, string file)
    {
        if (Source(installRoot, file, quiet: true) is { } source) return source;

        string? brought = Shirts.GetOrAdd((installRoot, file), static key => InOtherMods(key.Root, key.File));
        if (brought is null) NotFound(file);
        return brought;
    }

    /// <summary>The file of a shirt's map when it was found in a mod's folder, else null.</summary>
    private static string? OfAnotherMod(string installRoot, string? file) =>
        file is not null && Shirts.TryGetValue((installRoot, file), out string? brought) ? brought : null;

    private static string? InOtherMods(string installRoot, string file)
    {
        var watch = Stopwatch.StartNew();
        string? found = null;
        try
        {
            found = AsTheEngineDraws(installRoot, file);
        }
        catch (Exception e)
        {
            // Whatever it is, also a member that a release of Meitou took away: the shirt keeps its map, and the body's maps are not lost with it.
            if (Interlocked.Exchange(ref _searchLogged, 1) == 0)
                Say($"[cok] skin maps: the other mods could not be searched: {e.GetType().Name}: {e.Message.ReplaceLineEndings(" ")}");
        }

        Interlocked.CompareExchange(ref _shirtSearch, (int)watch.ElapsedMilliseconds, -1);
        return found;
    }

    /// <summary>
    /// The engine's own search, so that among several mods the file it draws is the one that is copied: the bare name, the last mod of the list
    /// first within a resource group, then the file an enabled mod rebinds that one to (AssetLocator.Search and Rebound).
    /// Choice: the engine's index of the enabled mods' files is asked, and the folders of <c>RegistryLoader.EnabledMods</c> are not listed here.
    /// The engine makes that index once at its start and shares it (GameResources.For), so nothing is listed again where looks are built, and
    /// its order need not be written a second time. The other possibility is a list of this mod's own, made at the first such shirt.
    /// </summary>
    // Not inlined: a member that is missing then throws at the call, inside the catch above.
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static string? AsTheEngineDraws(string installRoot, string file)
    {
        var engine = new AssetLocator(GameInstall.Open(installRoot));

        // Asked first, because the engine's search would go on through the whole data folder, which Source has done.
        return engine.Configured.Contains(Path.GetFileName(file.Replace('\\', '/'))) ? engine.Find(file) : null;
    }

    private static string? Find((string Root, string File) key)
    {
        string path = key.File.Replace('\\', '/');
        string? found = null;
        try
        {
            string underInstall = Path.GetFullPath(Path.Combine(key.Root, path));
            if (File.Exists(underInstall)) return underInstall;

            if (_modFolder.Length > 0)
            {
                // A record of this mod names its files as ./mods/<Id>/...; what follows the marker lies in the mod's folder,
                // wherever that is installed.
                const string marker = "mods/" + ModId + "/";
                int at = path.IndexOf(marker, StringComparison.OrdinalIgnoreCase);
                string own = Path.GetFullPath(Path.Combine(_modFolder, at >= 0 ? path[(at + marker.Length)..] : path.TrimStart('.', '/')));
                if (File.Exists(own)) return own;
            }

            Lazy<Dictionary<string, string>> byName = LazyInitializer.EnsureInitialized(ref _byName, () => new(() => ByName(key.Root)))!;
            byName.Value.TryGetValue(Path.GetFileName(path), out found);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            found = null;
        }

        return found;
    }

    private static Dictionary<string, string> ByName(string installRoot)
    {
        var byName = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        // The install first: on a name both have, the game's file is the one a record without a folder means.
        foreach (string folder in new[] { Path.Combine(installRoot, "data"), _modFolder })
        {
            if (folder.Length == 0 || !Directory.Exists(folder)) continue;

            foreach (string path in Directory.EnumerateFiles(folder, "*.dds", SearchOption.AllDirectories))
                byName.TryAdd(Path.GetFileName(path), Path.GetFullPath(path));
        }

        return byName;
    }

    #endregion
}
