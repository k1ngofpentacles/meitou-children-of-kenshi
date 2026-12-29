using System.Collections;
using System.Collections.Concurrent;
using System.Diagnostics;
using System.Numerics;
using System.Reflection;
using System.Runtime.CompilerServices;
using HarmonyLib;
using Meitou.Data.Ogre;
using Meitou.Game.Rendering.Frame;
using Meitou.Game.Rendering.Gpu;

namespace MeitouChildrenOfKenshi;

/// <summary>
/// The one move of a girl's trunk (<see cref="TrunkMove"/>; until unit look-16 the chest morph alone) in the engine's GPU bake (design/look.md 1.1 and 5; moved from the patch's file of
/// the same name, as fixed on 2026-12-21). The engine bakes a look's bulges on the GPU (<c>CharacterBulgeArena</c>: one 16-byte delta per
/// vertex of each touched mesh part, cached per part and bulge set) and edits no mesh on the processor, so by itself the move would
/// never run and its marked items would be baked as real pushes. So, by Harmony on the arena:
/// <list type="number">
/// <item>where a character's meshes are loaded, each uploaded part is noted with its file, bone count and place in the file's model, and
/// a worn part whose shape the engine's armour clipping fix changes at loading (<c>FittedMesh</c>) with that fit as well;</item>
/// <item>the push of every marked item is set to 0 before the kernel runs, so the GPU bakes the rest of the set and no bump;</item>
/// <item>for each part baked with a marked set, a worker reads the mesh as the engine does and builds it twice: with the one move that
/// all marked items of the set ask for together and the other bulges after it, and with those others alone. Only the vertices that
/// differ between the two are the move's; each is packed as the kernel would pack it;</item>
/// <item>at the start of a later bake those vertices alone are written over the arena's entry, which the engine keeps until the set
/// changes.</item>
/// </list>
/// Only the morph's own vertices, because the kernel's delta for a vertex is its face morph plus the bulges, and the mesh file read here
/// carries no face morph: writing a whole part would wipe the face sliders of every marked girl. The chest has no face morph.
/// <para>
/// What a delta cannot do: move the breast bones' weights to the chest bone, so the bones' own sizes still act on the flattened chest; the
/// tie (<see cref="BoneFactors.BreastTie"/>) gives them the chest bone's size and place instead. Until a worker is done a part stands without
/// the move, with the grown woman's trunk as her bones scale it: how often and how long is counted (<see cref="CountsText"/>; design/look.md
/// 3.9 E, V190), and what became of each part is noted by the engine's entry (<see cref="AnswerOf"/>), which <see cref="LookHold"/> reads so
/// that nobody is drawn like that. The editor's sliding previews are.
/// </para>
/// <para>
/// Changed against the patch: one flag, <see cref="Available"/>, for all seven hooks and every member they read. They are looked up once,
/// at the start, and either all hooks go in or none; the patch switched each off by itself, and with only <c>RecordBakes</c> missing a
/// marked girl would have had a bump. Each hook has a catch of its own, because they run on the engine's threads.
/// </para>
/// </summary>
internal static class ChestBake
{
    /// <summary>The name <c>cok-hook-fail</c> knows the seven hooks by (design/tests.md 3.8).</summary>
    internal const string HookName = "bulges";

    /// <summary>
    /// False when one of the seven hooks or one of the members they read is not in place, or is treated as missing: no girl is then given
    /// the marked items (<see cref="TrunkMove.Available"/>): she gets the five trunk pushes and keeps a small bust with flattened paint. Choice: the hooks themselves do not
    /// ask it. A girl drawn before <c>cok-hook-fail bulges</c> has the marker until her next look, and a hook that stood aside would let
    /// the engine bake it as a bump.
    /// </summary>
    internal static bool Available => _available;

    /// <summary>For code that runs on the engine's threads and on workers: given at start, null without a game.</summary>
    internal static Action<string>? Log { get; set; }

    private static volatile bool _available;
    private static int _firstLogged, _faultLogged, _missingLogged, _sourceLogged, _faceLogged;

    #region The engine's members

    private const BindingFlags Any = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;

    private static Type? _arenaType, _contentType;
    private static FieldInfo? _jobs, _gpuBulges, _entries, _arena, _gpu;
    private static FieldInfo? _entryAlive, _assetBlending, _assetParts, _assetPartLabel, _assetPartMesh, _assetPartBody, _assetMorph, _centrePush, _axisX, _axisY, _axisZ;
    private static PropertyInfo? _jobPart, _jobDstBase, _entryOffset, _bulgeItems, _loadedGpu, _gpuParts, _arenaBuffer, _editsFit, _limbRegions, _morphWeights, _morphCut, _hairMorphs;
    private static MethodInfo? _applyFit, _applyHair, _cloneHair;

    /// <summary>Every member the chest needs, by the name the log line gives it, each with its look-up; in an order in which a later one
    /// may use what an earlier one found.</summary>
    private static readonly (string Member, Func<bool> Find)[] Wanted =
    [
        (ChestMorph.ApplyHook.Member, ChestMorph.ApplyHook.Find),
        (ChestMorph.PlaceHook.Member, ChestMorph.PlaceHook.Find),
        (MeshHook.Member, MeshHook.Find),
        (FittedHook.Member, FittedHook.Find),
        (PrepareHook.Member, PrepareHook.Find),
        (RecordHook.Member, RecordHook.Find),
        (FrameHook.Member, FrameHook.Find),
        ("CharacterBulgeArena._jobs", static () => IsList(_jobs = Field(_arenaType, "_jobs", typeof(object)))),
        ("CharacterBulgeArena._gpuBulges", static () => IsList(_gpuBulges = Field(_arenaType, "_gpuBulges", typeof(object)))),
        ("CharacterBulgeArena._entries", static () => (_entries = Field(_arenaType, "_entries", typeof(IDictionary))) is { FieldType.IsGenericType: true }),
        ("CharacterBulgeArena._arena", static () => (_arena = Field(_arenaType, "_arena", typeof(object))) is not null),
        ("CharacterBulgeArena._gpu", static () => (_gpu = Field(_arenaType, "_gpu", typeof(IGpuContext))) is not null),
        ("BakeJob.Part", static () => (_jobPart = Property(ItemOf(_jobs, 0), "Part", typeof(object))) is not null),
        ("BakeJob.DstBase", static () => (_jobDstBase = Property(ItemOf(_jobs, 0), "DstBase", typeof(uint))) is not null),
        ("Entry.VertexOffset", static () => (_entryOffset = Property(ItemOf(_entries, 1), "VertexOffset", typeof(uint))) is not null),
        ("Entry.Alive", static () => (_entryAlive = Field(ItemOf(_entries, 1), "Alive", typeof(bool))) is not null),
        ("GpuBulge.CentrePush", static () => (_centrePush = Field(ItemOf(_gpuBulges, 0), "CentrePush", typeof(Vector4))) is not null),
        ("GpuBulge.AxisX", static () => (_axisX = Field(ItemOf(_gpuBulges, 0), "AxisX", typeof(Vector4))) is not null),
        ("GpuBulge.AxisY", static () => (_axisY = Field(ItemOf(_gpuBulges, 0), "AxisY", typeof(Vector4))) is not null),
        ("GpuBulge.AxisZ", static () => (_axisZ = Field(ItemOf(_gpuBulges, 0), "AxisZ", typeof(Vector4))) is not null),
        ("BulgeSequence.Items", static () => (_bulgeItems = Property(PrepareHook.Bulges, "Items", typeof(MeshBulge[]))) is not null),
        ("CharacterAsset.Blending", static () => (_assetBlending = Field(PrepareHook.Asset, "Blending", typeof(bool))) is not null),
        ("CharacterAsset.Parts", static () => IsList(_assetParts = Field(PrepareHook.Asset, "Parts", typeof(object)))),
        ("AssetPart.Mesh", static () => (_assetPartMesh = Field(ItemOf(_assetParts, 0), "Mesh", typeof(object))) is not null),
        ("AssetPart.IsBody", static () => (_assetPartBody = Field(ItemOf(_assetParts, 0), "IsBody", typeof(bool))) is not null),
        ("CharacterAsset.Morph", static () => (_assetMorph = Field(PrepareHook.Asset, "Morph", typeof(object))) is not null),
        ("MorphSource.Weights", static () => (_morphWeights = Property(_assetMorph?.FieldType, "Weights", typeof(IReadOnlyDictionary<string, float>))) is not null),
        ("MorphSource.CutHorns", static () => (_morphCut = Property(_assetMorph?.FieldType, "CutHorns", typeof(bool))) is not null),
        ("LoadedMesh.Gpu", static () => (_loadedGpu = Property(MeshHook.Loaded, "Gpu", typeof(object))) is not null),
        ("GpuObjectMesh.Parts", static () => (_gpuParts = Property(_loadedGpu?.PropertyType, "Parts", typeof(IList))) is not null),
        ("BufferArena.Buffer", static () => (_arenaBuffer = Property(_arena?.FieldType, "Buffer", typeof(DeviceBuffer))) is not null),
        ("MeshEdits.Fit", static () => (_editsFit = Property(FittedHook.Edits, "Fit", typeof(object))) is not null),
        ("ArmourClipFix.Apply", static () => (_applyFit = FindApply()) is not null),
    ];

    /// <summary>
    /// The engine's armour fit. Up to 0.47.1 it takes the mesh and the fit; from 0.48 also the body regions of the wearer (<c>LimbHide.Regions</c>),
    /// where hidden skin pushes nothing out. Both forms are taken, so that one build serves both; with the new one the regions must be found too.
    /// </summary>
    private static MethodInfo? FindApply()
    {
        _limbRegions = null;
        if (_editsFit is null || Renderer("ArmourClipFix") is not { } fix) return null;

        foreach (MethodInfo m in AccessTools.GetDeclaredMethods(fix))
        {
            if (m.Name != "Apply" || !m.IsStatic) continue;

            ParameterInfo[] takes = m.GetParameters();
            if (takes.Length is not (2 or 3) || takes[0].ParameterType != typeof(OgreMesh) || takes[1].ParameterType != _editsFit.PropertyType) continue;
            if (takes.Length == 2) return m;

            _limbRegions = Property(FittedHook.Limbs, "Regions", takes[2].ParameterType);
            return _limbRegions is null ? null : m;
        }

        return null;
    }

    /// <summary>An internal type of the engine's character renderer. By its assembly: a search by name alone goes through the assemblies
    /// that happen to be loaded, and where nothing has used the renderer yet its own is not among them.</summary>
    internal static Type? Renderer(string name) => typeof(IGpuContext).Assembly.GetType("Meitou.Game.Rendering.Characters." + name);

    private static FieldInfo? Field(Type? type, string name, Type holds) =>
        type?.GetField(name, Any) is { } field && holds.IsAssignableFrom(field.FieldType) ? field : null;

    private static PropertyInfo? Property(Type? type, string name, Type holds) =>
        type?.GetProperty(name, Any) is { CanRead: true } property && holds.IsAssignableFrom(property.PropertyType) ? property : null;

    private static bool IsList(FieldInfo? field) => field is { FieldType.IsGenericType: true } && typeof(IList).IsAssignableFrom(field.FieldType);

    /// <summary>What a collection field holds: the type argument of that number.</summary>
    private static Type? ItemOf(FieldInfo? field, int argument) =>
        field?.FieldType.GetGenericArguments() is { } types && argument < types.Length ? types[argument] : null;

    #endregion

    #region Start

    /// <summary>
    /// Looks every member up, puts the seven hooks in and works <see cref="Available"/> out, once. A member that is not found, or a patch
    /// that fails, never stops the mod: one line, no hook, and no girl is given the marker.
    /// </summary>
    internal static void Install(Harmony harmony, Action<string> log)
    {
        Log = log;
        try
        {
            _arenaType = Renderer("CharacterBulgeArena");
            _contentType = Renderer("CharacterContent");
            foreach ((string member, Func<bool> find) in Wanted)
                if (!find())
                {
                    Missing(member);
                    return;
                }

            // For a log line only, so none of the members the chest needs: without it the line names no part.
            _assetPartLabel = Field(ItemOf(_assetParts, 0), "Label", typeof(string));

            foreach (Type hook in new[] { typeof(ChestMorph.ApplyHook), typeof(ChestMorph.PlaceHook), typeof(MeshHook), typeof(FittedHook), typeof(PrepareHook), typeof(RecordHook), typeof(FrameHook) })
                harmony.CreateClassProcessor(hook).Patch();
            if (FittedHairHook.Find()) harmony.CreateClassProcessor(typeof(FittedHairHook)).Patch();
            _available = true;
        }
        catch (Exception e)
        {
            Missing($"the chest's hooks ({e.GetType().Name}: {e.Message.ReplaceLineEndings(" ")})");
        }
    }

    /// <summary>The line of design/look.md 5, once, and the flag.</summary>
    internal static void Missing(string member)
    {
        _available = false;
        if (Interlocked.Exchange(ref _missingLogged, 1) == 0)
            Say($"[cok] look: {member} not found; girls' chests are drawn without the morph, with a small bust");
    }

    /// <summary><c>cok-hook-fail bulges</c>: all seven hooks are treated as missing until the game is closed.</summary>
    internal static void TreatAsMissing() =>
        Missing($"{ChestMorph.ApplyHook.Member}, {ChestMorph.PlaceHook.Member}, {MeshHook.Member}, {FittedHook.Member}, {PrepareHook.Member}, {RecordHook.Member} and {FrameHook.Member}");

    /// <summary>For a test without a game: the flag alone, as if all seven hooks were in place, and each line that comes once may come again.</summary>
    internal static void AssumeAvailable(bool available)
    {
        _available = available;
        _firstLogged = _faultLogged = _missingLogged = _sourceLogged = _faceLogged = 0;
    }

    /// <summary>The hooks run on the engine's threads, outside the core's catch: the first fault is logged, and the engine goes on.</summary>
    internal static void Fault(string where, Exception e)
    {
        if (Interlocked.Exchange(ref _faultLogged, 1) == 0)
            Say($"[cok] look failed: chest morph in {where}: {e.GetType().Name}: {e.Message.ReplaceLineEndings(" ")}");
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

    #region Sources

    /// <summary>Where an uploaded part came from: the mesh file, its bone count, its index among the model's parts, and the armour fit
    /// (<c>ArmourClipFix.Spec</c>) the engine changed the file's mesh by before it uploaded it, null for none, with the wearer's body regions
    /// (<c>BodyRegionMap</c>, from 0.48; null before). <c>Still</c>: a part the trunk's move leaves alone, hair bent
    /// to a hat (<see cref="FittedHairHook"/>), with what it was bent by (<c>HairFit.Spec</c>).</summary>
    internal sealed record Source(string Path, int? BoneCount, int Index, object? Fit = null, object? Regions = null, bool Still = false, object? Hair = null);

    /// <summary>The face a look has: its body's mesh file and the weights of the poses on it. What the head's rule needs, for the body and for all that sits on the head.</summary>
    internal sealed record Face(string Body, IReadOnlyDictionary<string, float> Weights, bool CutHorns);

    /// <summary>By the engine's uploaded part (<c>GpuObjectPart</c>), weakly, so a dropped mesh takes its note with it.</summary>
    private static readonly ConditionalWeakTable<object, Source> Sources = new();

    /// <summary>Notes each part of a loaded mesh (the result of <c>CharacterContent.Mesh</c> or <c>FittedMesh</c>) with its file and its fit.</summary>
    internal static void Note(string path, int? boneCount, object? loaded, object? fit = null, object? regions = null, bool still = false, object? hair = null)
    {
        if (loaded is null || _loadedGpu!.GetValue(loaded) is not { } gpu || _gpuParts!.GetValue(gpu) is not IList parts) return;

        for (int i = 0; i < parts.Count; i++)
            if (parts[i] is { } part) Sources.AddOrUpdate(part, new Source(path, boneCount, i, fit, regions, still, hair));
    }

    /// <summary>
    /// The engine's own fit on a mesh just read. Choice: the worker repeats it, so that the morph starts from the shape that is drawn. A
    /// chest garment that is pushed clear of the grown bust has a bust of another shape than its file, and the way from the file's shape
    /// to the flat one, added to the fitted one, would leave the push standing.
    /// </summary>
    private static void Fit(OgreMesh mesh, object fit, object? regions) =>
        _applyFit!.Invoke(null, BindingFlags.DoNotWrapExceptions, null, _limbRegions is null ? [mesh, fit] : [mesh, fit, regions], null);

    /// <summary>
    /// The engine's own bending of hair to a hat, on the hair as read. It bends by the wearer's head, which it keeps for all by the face weights in twentieths:
    /// they are given here as it makes them itself (<c>HairFit.ComputeHeadMorphs</c>), or a head without this face would stand in its store under this face's name.
    /// </summary>
    private static void Bend(OgreMesh mesh, object spec, Face face)
    {
        object whole = _cloneHair!.Invoke(spec, null)!;
        var poses = new Dictionary<string, float>(StringComparer.Ordinal);
        foreach ((string name, float weight) in face.Weights)
            if (float.IsFinite(weight) && (int)Math.Clamp(MathF.Round(weight * 20f), -100_000f, 100_000f) is int steps and not 0) poses[name] = steps * 0.05f;
        _hairMorphs!.SetValue(whole, poses.Count == 0 ? null : poses);
        _applyHair!.Invoke(null, BindingFlags.DoNotWrapExceptions, null, [mesh, whole], null);
    }

    /// <summary>The face of an asset; null for one without a noted body.</summary>
    private static Face? FaceOf(object asset)
    {
        if (_assetParts!.GetValue(asset) is not IList parts) return null;

        foreach (object? part in parts)
            if (_assetPartBody!.GetValue(part) is true && _assetPartMesh!.GetValue(part) is { } mesh && _gpuParts!.GetValue(mesh) is IList { Count: > 0 } pieces && Sources.TryGetValue(pieces[0]!, out Source? body))
                return _assetMorph!.GetValue(asset) is { } morph
                    ? new Face(body.Path, new Dictionary<string, float>((IReadOnlyDictionary<string, float>)_morphWeights!.GetValue(morph)!, StringComparer.Ordinal), _morphCut!.GetValue(morph) is true)
                    : new Face(body.Path, new Dictionary<string, float>(), false);
        return null;
    }

    /// <summary>What the engine calls a part of an asset ("Armour 'Rag Loincloth' .mesh female"), for a log line.</summary>
    private static string NameOf(object asset, object part)
    {
        if (_assetPartLabel is not null && _assetParts!.GetValue(asset) is IList worn)
            foreach (object? one in worn)
                if (_assetPartMesh!.GetValue(one) is { } mesh && _gpuParts!.GetValue(mesh) is IList parts && parts.Contains(part))
                    return _assetPartLabel.GetValue(one) as string ?? "without a name";
        return "not found in the look";
    }

    #endregion

    #region Jobs

    /// <summary>What a worker has made, to write at the next bake: the arena, the entry's first vertex, and runs of neighbouring vertices
    /// (first vertex in the part, their deltas).</summary>
    private static readonly ConcurrentQueue<Finished> Ready = new();

    /// <summary>One worker's result. By the entry and not by its place alone: a dropped entry's place may be another part's by now (V209, 7).</summary>
    internal sealed record Finished(object Arena, object? Entry, uint DstBase, (int Start, byte[] Bytes)[] Runs, Started At);

    /// <summary>What became of the correction of one baked part.</summary>
    internal enum Answer
    {
        NotAsked,
        UnderWay,
        Written,

        /// <summary>The move touches nothing of the part.</summary>
        Nothing,
        Failed,
        NoFile,

        /// <summary>Hair under a hat (<see cref="FittedHairHook"/>).</summary>
        LeftAlone,
    }

    private sealed class Noted
    {
        public volatile Answer Answer;
    }

    /// <summary>
    /// By the engine's entry, which it makes for one mesh part, one set of face weights and one set of bulges and never fills again; weakly, so
    /// the note goes with the entry. Choice: no store of our own and no limit for one (V209, 4 e): the entries are the engine's, at most 64 MB.
    /// </summary>
    private static readonly ConditionalWeakTable<object, Noted> Answers = new();

    internal static Answer AnswerOf(object entry) => Answers.TryGetValue(entry, out Noted? noted) ? noted.Answer : Answer.NotAsked;

    internal static void Tell(object? entry, Answer answer)
    {
        if (entry is not null) Answers.GetOrCreateValue(entry).Answer = answer;
    }

    /// <summary>When a job was started: the clock's ticks, and the renderer update.</summary>
    internal readonly record struct Started(long Ticks, long Update);

    // ---- what cok-look-stats shows of the jobs, counted since the world was made (V190). Written by the engine's threads and by workers.

    private static readonly Lock Counting = new();
    private static long _started, _written, _waiting, _none, _lost, _failed, _updates, _longestUpdates;
    private static double _longestMs;

    /// <summary>A new world counts from here; a job that is still under way counts as started in it.</summary>
    internal static void CountAnew()
    {
        lock (Counting) (_started, _written, _none, _lost, _failed, _longestMs, _longestUpdates) = (_waiting, 0, 0, 0, 0, 0, 0);
        LookHold.CountAnew();
    }

    /// <summary>The longest time begins anew, the counts go on.</summary>
    internal static void ForgetLongest()
    {
        lock (Counting) (_longestMs, _longestUpdates) = (0, 0);
    }

    /// <summary>
    /// <c>morph=&lt;started&gt;/&lt;written&gt;/&lt;waiting&gt;</c>, and what became of the others. none: nothing to write; lost: the entry was gone; failed: a
    /// fault, vertex counts that differ, or a part without a noted file, for which no job starts. Choice: the longest time is that of one
    /// job, the one that took most milliseconds, with the renderer updates that same job took.
    /// </summary>
    internal static string CountsText()
    {
        lock (Counting)
            return FormattableString.Invariant($"morph={_started}/{_written}/{_waiting} morph-none={_none} morph-lost={_lost} morph-failed={_failed} morph-longest={_longestMs:0.0}ms/{_longestUpdates} {LookHold.CountsText()}");
    }

    internal static Started Begin()
    {
        lock (Counting)
        {
            _started++;
            _waiting++;
            return new Started(Stopwatch.GetTimestamp(), _updates);
        }
    }

    /// <summary>A job is over: one of the four counts goes up.</summary>
    private static void End(ref long count)
    {
        lock (Counting)
        {
            count++;
            _waiting--;
        }
    }

    private static void EndWritten(Started at)
    {
        lock (Counting)
        {
            _written++;
            _waiting--;
            double ms = Stopwatch.GetElapsedTime(at.Ticks).TotalMilliseconds;
            if (ms > _longestMs) (_longestMs, _longestUpdates) = (ms, _updates - at.Update);
        }
    }

    /// <summary>The kernel's "normal unchanged" word, and the word it writes instead when a real normal packs to it.</summary>
    private const uint NormalUnchanged = 0x80008000u, NormalNudged = 0x80018001u;

    /// <summary>Bytes per vertex delta in the arena.</summary>
    private const uint EntryBytes = 16;

    private static int JobCount(object arena) => _jobs!.GetValue(arena) is IList jobs ? jobs.Count : 0;

    /// <summary>For the jobs one <c>PrepareAsset</c> added with a marked set: starts a worker for each. Returns how many.</summary>
    internal static int Queue(object arena, object asset, object bulges, int firstJob)
    {
        if (_assetBlending!.GetValue(asset) is true) return 0;
        if (_bulgeItems!.GetValue(bulges) is not MeshBulge[] items || !items.Any(IsMarker)) return 0;
        if (_jobs!.GetValue(arena) is not IList jobs) return 0;

        int started = 0;
        // A human child's look asks for the shape by age as well, which needs the face; without one (no noted body) the head is left as it is.
        bool shaped = GrowthShape.Asked(items) is not null;
        Face? face = shaped && jobs.Count > firstJob ? FaceOf(asset) : null;
        for (int j = firstJob; j < jobs.Count; j++)
        {
            object? job = jobs[j], part = _jobPart!.GetValue(job);
            if (part is null || _jobDstBase!.GetValue(job) is not uint dstBase) continue;

            object? entry = EntryAt(arena, dstBase);
            if (!Sources.TryGetValue(part, out Source? source))
            {
                if (Interlocked.Exchange(ref _sourceLogged, 1) == 0) Say($"[cok] chest morph: a marked part has no noted mesh file ({NameOf(asset, part)}); it is drawn without the morph");
                lock (Counting) _failed++;
                Tell(entry, Answer.NoFile);
                continue;
            }

            if (source.Still && (face is null || source.Hair is null))
            {
                Tell(entry, Answer.LeftAlone);
                continue;
            }

            var copy = (MeshBulge[])items.Clone();
            Started at = Begin();
            Tell(entry, Answer.UnderWay);
            _ = Task.Run(() => Make(arena, entry, dstBase, source, copy, face, at));
            started++;
        }

        return started;
    }

    private static bool IsMarker(MeshBulge b) => IsMarked(b.Stretch);

    /// <summary>A stretch no real bulge has: an item of the trunk's move or of the shape by age.</summary>
    internal static bool IsMarked(Vector3 stretch) => TrunkMove.IsMarked(stretch) || GrowthShape.IsMine(stretch);

    /// <summary>On a worker: the deltas of one part under a marked set, queued for the next bake.</summary>
    private static void Make(object arena, object? entry, uint dstBase, Source source, MeshBulge[] items, Face? face, Started at)
    {
        try
        {
            switch (Deltas(() => OgreMeshReader.ReadFile(source.Path), source, items, face))
            {
                case null: End(ref _failed); Tell(entry, Answer.Failed); break;
                case []: End(ref _none); Tell(entry, Answer.Nothing); break;
                case { } runs: Ready.Enqueue(new Finished(arena, entry, dstBase, runs, at)); break;
            }
        }
        catch (Exception e)
        {
            End(ref _failed);
            Tell(entry, Answer.Failed);
            Fault(Path.GetFileName(source.Path), e);
        }
    }

    /// <summary>
    /// The mesh read, fitted (a worn part the armour clipping fix changes) and welded as the engine prepares it (<c>CharacterContent.PrepareMesh</c>) and built three ways: untouched, with the
    /// set's bulges but the marked ones (what the kernel bakes), and with the one move of all marked items first and those bulges after it
    /// (V166, point 2: before every unmarked bulge, whatever layer an item stands in). A vertex the last two disagree on is the move's: its change from the untouched mesh is packed as the kernel packs it (position delta bits, octahedral
    /// normal). Returns the runs of such vertices; none when the morph touches nothing of this part (a head, hair, horns).
    /// </summary>
    /// <param name="read">Reads the source's file anew at each call: the build changes what it is given.</param>
    /// <param name="face">The look's face. With the shape by age in the set (<see cref="GrowthShape"/>) the head moves too, so what the kernel bakes there is made here as
    /// well: the face's poses first, then the bulges.</param>
    internal static (int Start, byte[] Bytes)[]? Deltas(Func<OgreMesh> read, Source source, MeshBulge[] items, Face? face = null)
    {
        MeshBulge[] marked = [.. items.Where(IsMarker)], plain = [.. items.Where(static b => !IsMarker(b))];
        var shape = GrowthShape.Asked(marked);
        bool body = shape is not null && face is not null && string.Equals(face.Body, source.Path, StringComparison.OrdinalIgnoreCase);
        Model Built(MeshBulge[] move, MeshBulge[] others, bool posed)
        {
            OgreMesh mesh = read();
            if (source.Fit is { } fit) Fit(mesh, fit, source.Regions);
            if (MeshWeld.Enabled) OgreMeshWeld.Apply(mesh);
            if (source.Hair is { } spec && face is not null) Bend(mesh, spec, face);
            if (posed && body) HeadRule.Pose(mesh, face!.Weights, face.CutHorns);
            if (move.Length > 0 && shape is { } asked)
            {
                Shape(mesh, asked.Family, asked.Age, move, others, face, body);
            }
            else
            {
                TrunkMove.Apply(mesh, move);
                foreach (MeshBulge bulge in others) OgreMeshBulge.Apply(mesh, bulge);
            }

            return Model.Build(mesh, source.BoneCount, gameBinormals: true);
        }

        Model before = Built([], [], posed: false);
        Model others = Built([], plain, posed: true);
        // The cloth of a wrapped newborn keeps its own shape: what the kernel bakes into it is taken back.
        Model after = InfantClothes.IsCloth(source.Path) ? before : Built(marked, plain, posed: true);
        if (source.Index >= before.Parts.Count || source.Index >= others.Parts.Count || source.Index >= after.Parts.Count) return null;

        var a = before.Parts[source.Index].Vertices;
        var o = others.Parts[source.Index].Vertices;
        var b = after.Parts[source.Index].Vertices;
        if (a.Length != b.Length || a.Length != o.Length) return null;

        var runs = new List<(int Start, byte[] Bytes)>();
        var run = new List<byte>();
        int runStart = -1, moved = 0;
        void Close()
        {
            if (runStart >= 0) runs.Add((runStart, run.ToArray()));
            run.Clear();
            runStart = -1;
        }

        Span<byte> entry = stackalloc byte[(int)EntryBytes];
        for (int v = 0; v < a.Length; v++)
        {
            if (b[v].Position == o[v].Position && b[v].Normal == o[v].Normal)
            {
                Close();
                continue;
            }

            Vector3 delta = b[v].Position - a[v].Position;
            uint normal = b[v].Normal.LengthSquared() > 1e-12f ? PackNormal(Vector3.Normalize(b[v].Normal)) : NormalUnchanged;
            BitConverter.TryWriteBytes(entry, delta.X);
            BitConverter.TryWriteBytes(entry[4..], delta.Y);
            BitConverter.TryWriteBytes(entry[8..], delta.Z);
            BitConverter.TryWriteBytes(entry[12..], normal);
            if (runStart < 0) runStart = v;
            run.AddRange(entry);
            moved++;
        }

        Close();
        if (moved > 0 && Interlocked.Exchange(ref _firstLogged, 1) == 0)
            Say($"[cok] first chest morph: {Path.GetFileName(source.Path)} part {source.Index}, {moved} of {a.Length} vertices in {runs.Count} runs");
        return [.. runs];
    }

    /// <summary>
    /// A child's part in the bench's order (<c>runs/_sitting-carry/model/keyed.py</c>): the head's bulges, a girl's trunk move, the shape by age, the faces of the youngest (<see cref="FaceMove"/>), and then every other
    /// push. Choice: a bulge on the head that is not the mod's own (the engine's, another mod's) comes with the other pushes.
    /// </summary>
    internal static void Shape(OgreMesh mesh, GrowthShape.Family family, float age, MeshBulge[] marked, MeshBulge[] plain, Face? face, bool body)
    {
        ChestMorph.Bones bones = ChestMorph.BonesOf(marked);
        MeshBulge[] onHead = [.. plain.Where(b => HeadShapes.IsOne(b, bones.Head))], trunk = [.. marked.Where(static b => TrunkMove.IsMarked(b.Stretch))];
        HeadRule.Head? head = face is null ? null : HeadRule.HeadOf(face.Body, family);
        HeadRule.Setup? rule = head is null ? null : new HeadRule.Setup(family.Head, age, HeadRule.MarksOf(head, face!.Weights, face.CutHorns, onHead), HeadRule.EyesOf(head, face.Weights, face.CutHorns, onHead));

        Vector3[]? rest = body || head?.Face is null || FaceMove.Share(age) <= 0 ? null : FaceMove.PlacesOf(mesh);
        foreach (MeshBulge bulge in onHead) OgreMeshBulge.Apply(mesh, bulge);
        TrunkMove.Apply(mesh, trunk);
        GrowthShape.Apply(mesh, new GrowthShape.Setup(family, age, rule, trunk.Length > 0 ? TrunkMove.For(trunk) : null), bones, body ? head : null);
        if (head?.Face is { } skin && FaceMove.Apply(mesh, skin, age, bones, rest) is var moved and > 0 && Interlocked.Exchange(ref _faceLogged, 1) == 0)
            Say($"[cok] first young face: {family.Name}, {age:0.##} years, {moved} points of {(body ? "the body" : "what is worn")}");
        foreach (MeshBulge bulge in plain)
            if (Array.IndexOf(onHead, bulge) < 0) OgreMeshBulge.Apply(mesh, bulge);
    }

    /// <summary>The kernel's <c>packSnorm2x16(octEncode(n))</c>.</summary>
    internal static uint PackNormal(Vector3 n)
    {
        n /= MathF.Abs(n.X) + MathF.Abs(n.Y) + MathF.Abs(n.Z);
        float x = n.X, y = n.Y;
        if (n.Z < 0)
        {
            x = (1 - MathF.Abs(n.Y)) * (n.X >= 0 ? 1 : -1);
            y = (1 - MathF.Abs(n.X)) * (n.Y >= 0 ? 1 : -1);
        }

        static uint Snorm(float f) => (ushort)(short)MathF.Round(Math.Clamp(f, -1f, 1f) * 32767f);
        uint packed = Snorm(x) | Snorm(y) << 16;
        return packed == NormalUnchanged ? NormalNudged : packed;
    }

    #endregion

    #region Kernel and upload

    /// <summary>Before the kernel runs: every marked bulge pushes nothing, so the GPU bakes the rest of its set and no bump.</summary>
    internal static void Neutralise(object arena)
    {
        if (_gpuBulges!.GetValue(arena) is not IList bulges) return;

        for (int i = 0; i < bulges.Count; i++)
        {
            object packed = bulges[i]!;
            if (!MarkerAxes((Vector4)_axisX!.GetValue(packed)!, (Vector4)_axisY!.GetValue(packed)!, (Vector4)_axisZ!.GetValue(packed)!)) continue;

            _centrePush!.SetValue(packed, (Vector4)_centrePush.GetValue(packed)! with { W = 0 });
            bulges[i] = packed;
        }
    }

    /// <summary>
    /// The marked bulge's packed axes: each is the bulge's axis divided by radius x stretch, so their lengths stand as 1 / stretch
    /// whatever the radius and the turn.
    /// </summary>
    private static bool MarkerAxes(Vector4 x, Vector4 y, Vector4 z)
    {
        float lx = new Vector3(x.X, x.Y, x.Z).Length(), ly = new Vector3(y.X, y.Y, y.Z).Length(), lz = new Vector3(z.X, z.Y, z.Z).Length();
        if (lx <= 0) return false;

        foreach (Vector3 m in TrunkMove.Marks.Concat(GrowthShape.Marks))
            if (MathF.Abs(ly / lx - m.X / m.Y) < 1e-3f && MathF.Abs(lz / lx - m.X / m.Z) < 1e-3f) return true;
        return false;
    }

    /// <summary>At the start of a bake, one a renderer update: writes every finished range over its entry, if the entry still holds that place.</summary>
    internal static void Upload(object arena)
    {
        lock (Counting) _updates++;
        if (Ready.IsEmpty) return;
        if (_arena!.GetValue(arena) is not { } bufferArena || _arenaBuffer!.GetValue(bufferArena) is not DeviceBuffer buffer) return;
        if (_gpu!.GetValue(arena) is not IGpuContext gpu) return;

        var later = new List<Finished>();
        while (Ready.TryDequeue(out Finished? done))
        {
            if (!ReferenceEquals(done.Arena, arena) || done.Entry is null || !IsAlive(done.Entry))
            {
                End(ref _lost);
                continue;
            }

            try
            {
                using var batch = gpu.Uploads.Begin();
                foreach ((int start, byte[] bytes) in done.Runs) batch.Write(buffer, (done.DstBase + (ulong)start) * EntryBytes, bytes);
                EndWritten(done.At);
                Tell(done.Entry, Answer.Written);
            }
            catch (InvalidOperationException)
            {
                later.Add(done);
            }
            catch (Exception e)
            {
                // Caught here and not at the hook, so that the results behind it are still written.
                End(ref _failed);
                Tell(done.Entry, Answer.Failed);
                Fault("the upload", e);
            }
        }

        foreach (Finished item in later) Ready.Enqueue(item);
    }

    /// <summary>The live entry of the arena that starts at <paramref name="dstBase"/>, or null.</summary>
    internal static object? EntryAt(object arena, uint dstBase)
    {
        if (_entries!.GetValue(arena) is not IDictionary entries) return null;

        foreach (object? entry in entries.Values)
            if (_entryOffset!.GetValue(entry) is uint offset && offset == dstBase && IsAlive(entry!)) return entry;
        return null;
    }

    /// <summary>Whether the engine still keeps an entry. It is of one arena, one part and one set for all its life.</summary>
    internal static bool IsAlive(object entry) => _entryAlive!.GetValue(entry) is true;

    #endregion

    #region The hooks on the renderer

    /// <summary>Notes the file of each part of a character mesh as it is loaded.</summary>
    [HarmonyPatch]
    internal static class MeshHook
    {
        internal const string Member = "CharacterContent.Mesh";

        private static MethodBase? _target;

        /// <summary>The engine's type of a loaded mesh.</summary>
        internal static Type? Loaded => (_target as MethodInfo)?.ReturnType;

        internal static bool Find()
        {
            _target = _contentType is null ? null : AccessTools.GetDeclaredMethods(_contentType).FirstOrDefault(static m =>
                m.Name == "Mesh" && m.GetParameters() is [{ ParameterType: var p0 }, { ParameterType: var p1 }, ..] && p0 == typeof(string) && p1 == typeof(int?));
            return _target is not null;
        }

        private static bool Prepare() => _target is not null;

        private static MethodBase TargetMethod() => _target!;

        private static void Postfix(string path, int? boneCount, bool icon, object? __result)
        {
            if (icon) return;

            try
            {
                Note(path, boneCount, __result);
            }
            catch (Exception e)
            {
                Fault(Member, e);
            }
        }
    }

    /// <summary>
    /// The same for a worn part that the armour clipping fix changes at loading: the engine uploads it through a door of its own. Two
    /// cases of it matter here: a leg item under a body-slot coat, which has nothing at the chest, and a female slot that names the male
    /// mesh file, which may be a chest garment.
    /// </summary>
    [HarmonyPatch]
    internal static class FittedHook
    {
        internal const string Member = "CharacterContent.FittedMesh";

        private static MethodBase? _target;

        /// <summary>The engine's type of what a mesh is changed by when it loads (<c>MeshEdits</c>).</summary>
        internal static Type? Edits => _target?.GetParameters().FirstOrDefault(static p => p.Name == "fit")?.ParameterType;

        /// <summary>The engine's type of what a wearer's body is marked by (<c>LimbHide</c>).</summary>
        internal static Type? Limbs => _target?.GetParameters().FirstOrDefault(static p => p.Name == "limbs")?.ParameterType;

        internal static bool Find()
        {
            _target = _contentType is null ? null : AccessTools.GetDeclaredMethods(_contentType).FirstOrDefault(static m =>
                m.Name == "FittedMesh" && m.ReturnType == MeshHook.Loaded
                && m.GetParameters() is [{ ParameterType: var p0 }, { ParameterType: var p1 }, ..] && p0 == typeof(string) && p1 == typeof(int?));
            return Edits is not null;
        }

        private static bool Prepare() => _target is not null;

        private static MethodBase TargetMethod() => _target!;

        private static void Postfix(string path, int? boneCount, object? limbs, object? fit, object? __result)
        {
            try
            {
                Note(path, boneCount, __result, fit is null ? null : _editsFit!.GetValue(fit), limbs is null ? null : _limbRegions?.GetValue(limbs));
            }
            catch (Exception e)
            {
                Fault(Member, e);
            }
        }
    }

    /// <summary>
    /// From Meitou 0.48 hair under a hat is a mesh of its own, bent to the hat (<c>CharacterContent.FittedHairMesh</c>). Not one of the seven:
    /// an engine without it has no such hair. Its vertices are no longer the file's: a human child's, whose head the shape by age moves, is bent again here
    /// (<see cref="Bend"/>). Choice: without that shape, and where the engine's bending is not found, such hair is drawn without the morph, as before.
    /// </summary>
    [HarmonyPatch]
    internal static class FittedHairHook
    {
        private static MethodBase? _target;

        internal static bool Find() => (_target = _contentType is null ? null : AccessTools.GetDeclaredMethods(_contentType).FirstOrDefault(static m =>
            m.Name == "FittedHairMesh" && m.ReturnType == MeshHook.Loaded
            && m.GetParameters() is [{ ParameterType: var p0 }, { ParameterType: var p1 }, ..] && p0 == typeof(string) && p1 == typeof(int?))) is not null && FindBending();

        /// <summary>The engine's bending of hair, for <see cref="Bend"/>: all of its members or none. True in either case: the hook itself does without.</summary>
        private static bool FindBending()
        {
            Type? spec = _target!.GetParameters().FirstOrDefault(static p => p.Name == "hairFit")?.ParameterType;
            _applyHair = spec is null || Renderer("HairFit") is not { } fit ? null : AccessTools.GetDeclaredMethods(fit).FirstOrDefault(m => m is { Name: "Apply", IsStatic: true } && m.GetParameters() is [{ ParameterType: var p0 }, { ParameterType: var p1 }] && p0 == typeof(OgreMesh) && p1 == spec);
            _cloneHair = spec?.GetMethod("<Clone>$", Any);
            _hairMorphs = Property(spec, "HeadMorphs", typeof(IReadOnlyDictionary<string, float>));
            if (_cloneHair is null || _hairMorphs is not { CanWrite: true }) _applyHair = null;
            return true;
        }

        private static bool Prepare() => _target is not null;

        private static MethodBase TargetMethod() => _target!;

        private static void Postfix(object[] __args, object? __result)
        {
            try
            {
                object? hair = _applyHair is null ? null : __args[Array.FindIndex(_target!.GetParameters(), static p => p.Name == "hairFit")];
                Note((string)__args[0], (int?)__args[1], __result, still: true, hair: hair);
            }
            catch (Exception e)
            {
                Fault("CharacterContent.FittedHairMesh", e);
            }
        }
    }

    /// <summary>Starts the workers for the jobs a marked set adds.</summary>
    [HarmonyPatch]
    internal static class PrepareHook
    {
        internal const string Member = "CharacterBulgeArena.PrepareAsset";

        private static MethodBase? _target;

        /// <summary>The engine's types of a character's asset and of a placed bulge set.</summary>
        internal static Type? Asset => ParameterOf("asset");

        internal static Type? Bulges => ParameterOf("bulges");

        private static Type? ParameterOf(string name) => _target?.GetParameters().FirstOrDefault(p => p.Name == name)?.ParameterType;

        internal static bool Find()
        {
            _target = _arenaType is null ? null : AccessTools.Method(_arenaType, "PrepareAsset");
            return Asset is not null && Bulges is not null;
        }

        private static bool Prepare() => _target is not null;

        private static MethodBase TargetMethod() => _target!;

        private static void Prefix(object __instance, out int __state)
        {
            // After a fault here the postfix finds no job to take.
            __state = int.MaxValue;
            try
            {
                __state = JobCount(__instance);
            }
            catch (Exception e)
            {
                Fault(Member, e);
            }
        }

        private static void Postfix(object __instance, object asset, object bulges, int __state)
        {
            try
            {
                Queue(__instance, asset, bulges, __state);
            }
            catch (Exception e)
            {
                Fault(Member, e);
            }
        }
    }

    /// <summary>The marked bulge pushes nothing in the kernel.</summary>
    [HarmonyPatch]
    internal static class RecordHook
    {
        internal const string Member = "CharacterBulgeArena.RecordBakes";

        private static MethodBase? _target;

        internal static bool Find() => (_target = _arenaType is null ? null : AccessTools.Method(_arenaType, "RecordBakes")) is not null;

        private static bool Prepare() => _target is not null;

        private static MethodBase TargetMethod() => _target!;

        private static void Prefix(object __instance)
        {
            try
            {
                Neutralise(__instance);
            }
            catch (Exception e)
            {
                Fault(Member, e);
            }
        }
    }

    /// <summary>Writes the finished ranges before a bake; after it, counts who is drawn without them.</summary>
    [HarmonyPatch]
    internal static class FrameHook
    {
        internal const string Member = "CharacterBulgeArena.BakeFrame";

        private static MethodBase? _target;

        internal static bool Find() => (_target = _arenaType is null ? null : AccessTools.Method(_arenaType, "BakeFrame")) is not null;

        private static bool Prepare() => _target is not null;

        private static MethodBase TargetMethod() => _target!;

        private static void Prefix(object __instance)
        {
            try
            {
                Upload(__instance);
            }
            catch (Exception e)
            {
                Fault(Member, e);
            }
        }

        private static void Postfix()
        {
            try
            {
                LookHold.Count();
            }
            catch (Exception e)
            {
                Fault(Member, e);
            }
        }
    }

    #endregion
}
