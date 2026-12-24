using System.Collections;
using System.Collections.Concurrent;
using System.Numerics;
using System.Reflection;
using System.Runtime.CompilerServices;
using HarmonyLib;
using Meitou.Data.Ogre;
using Meitou.Game.Rendering.Frame;
using Meitou.Game.Rendering.Gpu;

namespace MeitouChildrenOfKenshi;

/// <summary>
/// The girls' chest morph (<see cref="ChestMorph"/>) in the engine's GPU bake (design/look.md 1.1 and 5; moved from the patch's file of
/// the same name, as fixed on 2026-12-21). The engine bakes a look's bulges on the GPU (<c>CharacterBulgeArena</c>: one 16-byte delta per
/// vertex of each touched mesh part, cached per part and bulge set) and edits no mesh on the processor, so by itself the morph would
/// never run and its marked bulge would be baked as a real push. So, by Harmony on the arena:
/// <list type="number">
/// <item>where a character's meshes are loaded, each uploaded part is noted with its file, bone count and place in the file's model, and
/// a worn part whose shape the engine's armour clipping fix changes at loading (<c>FittedMesh</c>) with that fit as well;</item>
/// <item>the marked bulge's push is set to 0 before the kernel runs, so the GPU bakes the rest of the set and no bump;</item>
/// <item>for each part baked with a marked set, a worker reads the mesh as the engine does and builds it twice: with every bulge of
/// the set (the marked one is the morph, by <see cref="ChestMorph.ApplyHook"/>) and with every bulge but the marked one. Only the
/// vertices that differ between the two are the morph's; each is packed as the kernel would pack it;</item>
/// <item>at the start of a later bake those vertices alone are written over the arena's entry, which the engine keeps until the set
/// changes.</item>
/// </list>
/// Only the morph's own vertices, because the kernel's delta for a vertex is its face morph plus the bulges, and the mesh file read here
/// carries no face morph: writing a whole part would wipe the face sliders of every marked girl. The chest has no face morph.
/// <para>
/// What a delta cannot do: move the breast bones' weights to the chest bone, so the bones' own sizes still act on the flattened chest.
/// Until a worker is done (a fraction of a second) the girl is drawn without the morph, and so are the editor's sliding previews.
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
    /// the marker (<see cref="LookLayers.For"/>), and she keeps a small bust with flattened paint. Choice: the hooks themselves do not
    /// ask it. A girl drawn before <c>cok-hook-fail bulges</c> has the marker until her next look, and a hook that stood aside would let
    /// the engine bake it as a bump.
    /// </summary>
    internal static bool Available => _available;

    /// <summary>For code that runs on the engine's threads and on workers: given at start, null without a game.</summary>
    internal static Action<string>? Log { get; set; }

    private static volatile bool _available;
    private static int _firstLogged, _faultLogged, _missingLogged, _sourceLogged;

    #region The engine's members

    private const BindingFlags Any = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;

    private static Type? _arenaType, _contentType;
    private static FieldInfo? _jobs, _gpuBulges, _entries, _arena, _gpu;
    private static FieldInfo? _entryAlive, _assetBlending, _assetParts, _assetPartLabel, _assetPartMesh, _centrePush, _axisX, _axisY, _axisZ;
    private static PropertyInfo? _jobPart, _jobDstBase, _entryOffset, _bulgeItems, _loadedGpu, _gpuParts, _arenaBuffer, _editsFit;
    private static MethodInfo? _applyFit;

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
        ("LoadedMesh.Gpu", static () => (_loadedGpu = Property(MeshHook.Loaded, "Gpu", typeof(object))) is not null),
        ("GpuObjectMesh.Parts", static () => (_gpuParts = Property(_loadedGpu?.PropertyType, "Parts", typeof(IList))) is not null),
        ("BufferArena.Buffer", static () => (_arenaBuffer = Property(_arena?.FieldType, "Buffer", typeof(DeviceBuffer))) is not null),
        ("MeshEdits.Fit", static () => (_editsFit = Property(FittedHook.Edits, "Fit", typeof(object))) is not null),
        ("ArmourClipFix.Apply", static () => (_applyFit = _editsFit is null || Renderer("ArmourClipFix") is not { } fix ? null
            : AccessTools.Method(fix, "Apply", [typeof(OgreMesh), _editsFit.PropertyType])) is { IsStatic: true }),
    ];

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

            // For a log line only, so none of the members the chest needs: without them the line names no part.
            _assetParts = Field(PrepareHook.Asset, "Parts", typeof(IList));
            _assetPartLabel = Field(ItemOf(_assetParts, 0), "Label", typeof(string));
            _assetPartMesh = Field(ItemOf(_assetParts, 0), "Mesh", typeof(object));

            foreach (Type hook in new[] { typeof(ChestMorph.ApplyHook), typeof(ChestMorph.PlaceHook), typeof(MeshHook), typeof(FittedHook), typeof(PrepareHook), typeof(RecordHook), typeof(FrameHook) })
                harmony.CreateClassProcessor(hook).Patch();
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
        _firstLogged = _faultLogged = _missingLogged = _sourceLogged = 0;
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
    /// (<c>ArmourClipFix.Spec</c>) the engine changed the file's mesh by before it uploaded it, null for none.</summary>
    internal sealed record Source(string Path, int? BoneCount, int Index, object? Fit = null);

    /// <summary>By the engine's uploaded part (<c>GpuObjectPart</c>), weakly, so a dropped mesh takes its note with it.</summary>
    private static readonly ConditionalWeakTable<object, Source> Sources = new();

    /// <summary>Notes each part of a loaded mesh (the result of <c>CharacterContent.Mesh</c> or <c>FittedMesh</c>) with its file and its fit.</summary>
    internal static void Note(string path, int? boneCount, object? loaded, object? fit = null)
    {
        if (loaded is null || _loadedGpu!.GetValue(loaded) is not { } gpu || _gpuParts!.GetValue(gpu) is not IList parts) return;

        for (int i = 0; i < parts.Count; i++)
            if (parts[i] is { } part) Sources.AddOrUpdate(part, new Source(path, boneCount, i, fit));
    }

    /// <summary>
    /// The engine's own fit on a mesh just read. Choice: the worker repeats it, so that the morph starts from the shape that is drawn. A
    /// chest garment that is pushed clear of the grown bust has a bust of another shape than its file, and the way from the file's shape
    /// to the flat one, added to the fitted one, would leave the push standing.
    /// </summary>
    private static void Fit(OgreMesh mesh, object fit) => _applyFit!.Invoke(null, BindingFlags.DoNotWrapExceptions, null, [mesh, fit], null);

    /// <summary>What the engine calls a part of an asset ("Armour 'Rag Loincloth' .mesh female"), for a log line.</summary>
    private static string NameOf(object asset, object part)
    {
        if (_assetPartLabel is not null && _assetPartMesh is not null && _assetParts?.GetValue(asset) is IList worn)
            foreach (object? one in worn)
                if (_assetPartMesh.GetValue(one) is { } mesh && _gpuParts!.GetValue(mesh) is IList parts && parts.Contains(part))
                    return _assetPartLabel.GetValue(one) as string ?? "without a name";
        return "not found in the look";
    }

    #endregion

    #region Jobs

    /// <summary>What a worker has made, to write at the next bake: the arena, the entry's first vertex, and runs of neighbouring vertices
    /// (first vertex in the part, their deltas).</summary>
    private static readonly ConcurrentQueue<(object Arena, uint DstBase, (int Start, byte[] Bytes)[] Runs)> Ready = new();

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
        for (int j = firstJob; j < jobs.Count; j++)
        {
            object? job = jobs[j], part = _jobPart!.GetValue(job);
            if (part is null || _jobDstBase!.GetValue(job) is not uint dstBase) continue;
            if (!Sources.TryGetValue(part, out Source? source))
            {
                if (Interlocked.Exchange(ref _sourceLogged, 1) == 0) Say($"[cok] chest morph: a marked part has no noted mesh file ({NameOf(asset, part)}); it is drawn without the morph");
                continue;
            }

            var copy = (MeshBulge[])items.Clone();
            _ = Task.Run(() => Make(arena, dstBase, source, copy));
            started++;
        }

        return started;
    }

    private static bool IsMarker(MeshBulge b) => b.Stretch == ChestMorph.Mark;

    /// <summary>On a worker: the deltas of one part under a marked set, queued for the next bake.</summary>
    private static void Make(object arena, uint dstBase, Source source, MeshBulge[] items)
    {
        try
        {
            if (Deltas(() => OgreMeshReader.ReadFile(source.Path), source, items) is { Length: > 0 } runs) Ready.Enqueue((arena, dstBase, runs));
        }
        catch (Exception e)
        {
            Fault(Path.GetFileName(source.Path), e);
        }
    }

    /// <summary>
    /// The mesh read, fitted (a worn part the armour clipping fix changes) and welded as the engine prepares it (<c>CharacterContent.PrepareMesh</c>) and built three ways: untouched, with the
    /// set's bulges but the marked one (what the kernel bakes), and with all of them (the marked one is the morph). A vertex the last two
    /// disagree on is the morph's: its change from the untouched mesh is packed as the kernel packs it (position delta bits, octahedral
    /// normal). Returns the runs of such vertices; none when the morph touches nothing of this part (a head, hair, horns).
    /// </summary>
    /// <param name="read">Reads the source's file anew at each call: the build changes what it is given.</param>
    internal static (int Start, byte[] Bytes)[]? Deltas(Func<OgreMesh> read, Source source, MeshBulge[] items)
    {
        Model Built(Func<MeshBulge, bool> take)
        {
            OgreMesh mesh = read();
            if (source.Fit is { } fit) Fit(mesh, fit);
            if (MeshWeld.Enabled) OgreMeshWeld.Apply(mesh);
            foreach (MeshBulge bulge in items)
                if (take(bulge)) OgreMeshBulge.Apply(mesh, bulge);
            return Model.Build(mesh, source.BoneCount, gameBinormals: true);
        }

        Model before = Built(static _ => false);
        Model others = Built(static b => !IsMarker(b));
        Model after = Built(static _ => true);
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

        Vector3 m = ChestMorph.Mark;
        return MathF.Abs(ly / lx - m.X / m.Y) < 1e-3f && MathF.Abs(lz / lx - m.X / m.Z) < 1e-3f;
    }

    /// <summary>At the start of a bake: writes every finished range over its entry, if the entry still holds that place.</summary>
    internal static void Upload(object arena)
    {
        if (Ready.IsEmpty) return;
        if (_arena!.GetValue(arena) is not { } bufferArena || _arenaBuffer!.GetValue(bufferArena) is not DeviceBuffer buffer) return;
        if (_gpu!.GetValue(arena) is not IGpuContext gpu) return;

        var later = new List<(object, uint, (int, byte[])[])>();
        while (Ready.TryDequeue(out var done))
        {
            if (!ReferenceEquals(done.Arena, arena) || !Alive(arena, done.DstBase)) continue;

            try
            {
                using var batch = gpu.Uploads.Begin();
                foreach ((int start, byte[] bytes) in done.Runs) batch.Write(buffer, (done.DstBase + (ulong)start) * EntryBytes, bytes);
            }
            catch (InvalidOperationException)
            {
                later.Add(done);
            }
        }

        foreach (var item in later) Ready.Enqueue(item);
    }

    /// <summary>Whether a live entry of the arena still starts at <paramref name="dstBase"/>.</summary>
    internal static bool Alive(object arena, uint dstBase)
    {
        if (_entries!.GetValue(arena) is not IDictionary entries) return false;

        foreach (object? entry in entries.Values)
            if (_entryOffset!.GetValue(entry) is uint offset && offset == dstBase && _entryAlive!.GetValue(entry) is true) return true;
        return false;
    }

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

        internal static bool Find()
        {
            _target = _contentType is null ? null : AccessTools.GetDeclaredMethods(_contentType).FirstOrDefault(static m =>
                m.Name == "FittedMesh" && m.ReturnType == MeshHook.Loaded
                && m.GetParameters() is [{ ParameterType: var p0 }, { ParameterType: var p1 }, ..] && p0 == typeof(string) && p1 == typeof(int?));
            return Edits is not null;
        }

        private static bool Prepare() => _target is not null;

        private static MethodBase TargetMethod() => _target!;

        private static void Postfix(string path, int? boneCount, object? fit, object? __result)
        {
            try
            {
                Note(path, boneCount, __result, fit is null ? null : _editsFit!.GetValue(fit));
            }
            catch (Exception e)
            {
                Fault(Member, e);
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

    /// <summary>Writes the finished ranges before a bake.</summary>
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
    }

    #endregion
}
