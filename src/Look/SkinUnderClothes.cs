using System.Collections.Concurrent;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using Meitou.Content;
using Meitou.Data;
using Meitou.Data.Characters;
using Meitou.Data.Fcs;
using Meitou.Data.Ogre;
using Meitou.Data.Textures;
using Meitou.Modding;

namespace MeitouChildrenOfKenshi;

/// <summary>
/// No skin through clothes, on everybody and under any piece (answer 478; research/skin-under-any-clothes-2026-12-28.md). Kenshi's skin and the cloth over it hang on the
/// bones differently, so at each step spots of skin come through many pieces. A part of the body is not drawn under a piece when nobody would miss it there in any of the
/// game's movements, which <see cref="ClothMeasure"/> finds out from the shapes; no piece is named. So a foot stays under a sandal, a thigh under a torn or a short
/// piece, and a Shek's where the spike stands out through the cloth, as it does in the original (answer 477).
/// The answers for the game's own pieces ship with the mod (<see cref="ClothTable"/>, made by tools/cloth-table). Any other piece is measured on a thread of its own when it
/// is first worn, and the answer is kept on the disk. Until then it is drawn as the game has it, and from the next time its wearer's look is built without the skin.
/// </summary>
internal static class SkinUnderClothes
{
    /// <summary>Raised when the measure changes: answers of another one are then not found.</summary>
    private const int Measure = 2;

    internal const string FileName = "skin-under-clothes.txt";

    /// <summary>Where an answer comes from, for the test command.</summary>
    internal enum From { Waiting, Shipped, Kept, Measured, Failed }

    private sealed record Answer(BodyRegions Hidden, From From);

    private sealed record Job(string Key, GameRecord Race, bool Female, string Body, string Mesh, IReadOnlyList<string> Maps, bool BothSides, string Name);

    private sealed class Ground(string root, GameDatabase data, AssetLocator assets, string file)
    {
        public readonly string Root = root, File = file;
        public readonly GameDatabase Data = data;
        public readonly AssetLocator Assets = assets;
        public readonly CharacterRigs Rigs = CharacterRigs.For(data, assets);
    }

    private static readonly ConcurrentDictionary<string, Answer> Answers = new(StringComparer.Ordinal);
    private static readonly ConcurrentDictionary<(string Race, bool Female, string Item), Job?> Asked = new();
    private static readonly ConcurrentDictionary<string, string> Prints = new(StringComparer.OrdinalIgnoreCase);
    private static readonly BlockingCollection<Job> Queue = [];
    private static volatile Ground? _ground;
    private static Action<string> _log = static _ => { };
    private static int _worker, _told, _failed;

    /// <summary>Registers the look source. Only from <c>IMod.Initialize</c>: the engine refuses it later.</summary>
    internal static void Register(ModContext context, Action<string> log)
    {
        _log = log;
        context.AddLookExtras(static asked => Hides(asked.Race, asked.Female, asked.Worn));
    }

    /// <summary>At the end of the mod's start, when the records are all there. No look of a world is built before it.</summary>
    internal static void Start(string installRoot, GameDatabase data, string folder)
    {
        try
        {
            foreach (string line in ClothTable.Lines.Split('\n')) Take(line, From.Shipped);
            string file = Path.Combine(folder, FileName);
            if (File.Exists(file)) foreach (string line in File.ReadLines(file)) Take(line, From.Kept);
            _ground = new Ground(installRoot, data, new AssetLocator(GameInstall.Open(installRoot)), file);
        }
        catch (Exception e)
        {
            _log($"skin under clothes: off, everybody is drawn as the game has it ({e.GetType().Name}: {e.Message.ReplaceLineEndings(" ")})");
        }
    }

    private static void Take(string line, From from)
    {
        string[] words = line.Trim().Split(' ');
        if (words.Length == 2 && words[0].Length == 32 && uint.TryParse(words[1], NumberStyles.HexNumber, CultureInfo.InvariantCulture, out uint hidden))
            Answers.TryAdd(words[0], new Answer((BodyRegions)hidden & BodyRegions.All, from));
    }

    /// <summary>
    /// Asked on any thread whenever a look is built. A slot the player has hidden is not among what is worn, so the bare skin shows then.
    /// </summary>
    internal static LookExtras? Hides(GameRecord race, bool female, IReadOnlyList<GameRecord> worn)
    {
        if (_ground is not { } ground) return null;

        BodyRegions hidden = BodyRegions.None;
        foreach (GameRecord item in worn) hidden |= Of(ground, race, female, item).Hidden;
        if (hidden == BodyRegions.None) return null;

        if (Interlocked.Exchange(ref _told, 1) == 0) _log("first skin not drawn under clothes");
        return new LookExtras { HiddenRegions = hidden };
    }

    private static readonly Answer Nothing = new(BodyRegions.None, From.Failed), Later = new(BodyRegions.None, From.Waiting);

    private static Answer Of(Ground ground, GameRecord race, bool female, GameRecord item)
    {
        Job? job;
        try
        {
            job = Asked.GetOrAdd((race.StringId, female, item.StringId), _ => JobFor(ground, race, female, item));
        }
        catch (Exception e)
        {
            Fail(item.Name, e);
            Asked[(race.StringId, female, item.StringId)] = null;
            return Nothing;
        }

        if (job is null) return Nothing;
        if (Answers.TryGetValue(job.Key, out Answer? answer)) return answer;

        // Once: the next to ask finds the one that waits.
        if (Answers.TryAdd(job.Key, Later)) Enqueue(job);
        return Later;
    }

    /// <summary>What there is to measure, and the name its answer goes by: the contents of the files, so that a piece another mod has painted or shaped anew has its own.</summary>
    private static Job? JobFor(Ground ground, GameRecord race, bool female, GameRecord item)
    {
        bool hers = female && item.GetPath("mesh female").Length > 0;
        string? body = Mesh(ground, race.GetPath(female ? "female mesh" : "male mesh")), mesh = Mesh(ground, item.GetPath(hers ? "mesh female" : "mesh"));
        if (body is null || mesh is null) return null;

        // Which of its materials a worn piece has is not told, so what is a hole in one of them counts as one. An emissive material (4) cuts none.
        GameRecord[] materials = [.. item.GetReferences("material").Concat(item.GetReferences("material female")).Select(r => ground.Data.Find(r.TargetStringId)).OfType<GameRecord>()];
        string[] maps = [.. materials.Where(static m => m.GetInt("material type") != 4).Select(static m => m.GetPath("normal map")).Where(static p => p.Length > 0)
            .Select(p => ground.Assets.Find(Path.GetFileName(p.Replace('\\', '/')))).OfType<string>().Distinct(StringComparer.OrdinalIgnoreCase)];
        bool bothSides = materials.Length > 0 && materials.All(static m => m.GetInt("material type") == 2);
        string worn = string.Join(' ', maps.Select(Print).Order(StringComparer.Ordinal).Prepend(Print(mesh)).Append(bothSides ? "2" : "1"));
        return new Job(Hash($"{Measure} {Print(body)} {(female ? 'f' : 'm')}") + Hash(worn), race, female, body, mesh, maps, bothSides, item.Name);
    }

    private static string? Mesh(Ground ground, string path) => path.Length == 0 ? null : ground.Assets.FindMesh(path);

    /// <summary>A file's size and sixteen samples spread over it: a look is waiting, and the maps have many megabytes.</summary>
    private static string Print(string path) => Prints.GetOrAdd(path, static p =>
    {
        using FileStream file = new(p, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, 1);
        const int pieces = 16, size = 256;
        var bytes = new byte[8 + pieces * size];
        BitConverter.TryWriteBytes(bytes, file.Length);
        for (int i = 0; i < pieces; i++)
        {
            file.Position = Math.Max(0, file.Length - size) * i / (pieces - 1);
            file.ReadAtLeast(bytes.AsSpan(8 + i * size, size), size, throwOnEndOfStream: false);
        }
        return Convert.ToHexStringLower(SHA256.HashData(bytes))[..16];
    });

    private static string Hash(string text) => Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(text)))[..16];

    private static void Enqueue(Job job)
    {
        Queue.Add(job);
        if (Interlocked.Exchange(ref _worker, 1) == 0)
            new Thread(Work) { IsBackground = true, Priority = ThreadPriority.Lowest, Name = "cok clothes" }.Start();
    }

    private static void Work()
    {
        foreach (Job job in Queue.GetConsumingEnumerable())
        {
            Answer answer;
            try
            {
                answer = new Answer(MeasureNow(_ground!, job), From.Measured);
            }
            catch (Exception e)
            {
                Fail(job.Name, e);
                Answers[job.Key] = Nothing;
                continue;
            }

            Answers[job.Key] = answer;
            _log($"skin under clothes: '{job.Name}' measured, not drawn under it: {answer.Hidden}");
            try
            {
                File.AppendAllText(_ground!.File, Line(job.Key, answer.Hidden) + "\n");
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                // It is measured again at the next start.
            }
        }
    }

    internal static string Line(string key, BodyRegions hidden) => FormattableString.Invariant($"{key} {(uint)hidden:x5}");

    private static BodyRegions MeasureNow(Ground ground, Job job)
    {
        CharacterAppearance bare = CharacterAppearance.Build(ground.Data, ground.Root, job.Race.StringId, new CharacterOptions { Female = job.Female, Naked = true });
        if (bare.Animal is not null || ground.Rigs.For(bare)?.Rig is not { } rig) return BodyRegions.None;

        ClothMeasure.Shape body = ClothMeasure.Read(OgreMeshReader.ReadFile(job.Body));
        return ClothMeasure.Hidden(rig, ground.Data, job.Female, body, [Load(job)], 1)[0];
    }

    private static ClothMeasure.Piece Load(Job job) =>
        new(ClothMeasure.Read(OgreMeshReader.ReadFile(job.Mesh)), [.. job.Maps.Select(static m => TextureLoader.LoadFile(m, false).Levels[0]).Where(ClothMeasure.HasHoles)], job.BothSides);

    private static void Fail(string name, Exception e)
    {
        if (Interlocked.Increment(ref _failed) <= 5) _log($"skin under clothes: '{name}' stays as the game has it ({e.GetType().Name}: {e.Message.ReplaceLineEndings(" ")})");
    }

    /// <summary>For the test command: what each worn piece hides and where the answer is from. With <paramref name="again"/> it is measured now, whatever is known.</summary>
    internal static IEnumerable<string> Explain(GameRecord race, bool female, IEnumerable<GameRecord> worn, bool again)
    {
        if (_ground is not { } ground) yield break;
        foreach (GameRecord item in worn)
        {
            Answer known = Of(ground, race, female, item);
            string now = again && JobFor(ground, race, female, item) is { } job ? $" measured={MeasureNow(ground, job).ToString().Replace(", ", "+")}" : "";
            yield return $"'{item.Name}' hides={known.Hidden.ToString().Replace(", ", "+")} from={known.From}{now}";
        }
    }

    /// <summary>For tools/cloth-table: the lines of the shipped table, for these bodies and every wearable piece.</summary>
    internal static IEnumerable<string> Table(string installRoot, GameDatabase data, IEnumerable<(GameRecord Race, bool Female)> bodies, int threads, Action<string> say)
    {
        var ground = new Ground(installRoot, data, new AssetLocator(GameInstall.Open(installRoot)), "");
        foreach ((GameRecord race, bool female) in bodies)
        {
            Job[] jobs = [.. data.OfType(FcsRecordType.Armour).Select(i => JobFor(ground, race, female, i)).OfType<Job>().DistinctBy(static j => j.Key)];
            CharacterAppearance bare = CharacterAppearance.Build(data, installRoot, race.StringId, new CharacterOptions { Female = female, Naked = true });
            ClothMeasure.Shape body = ClothMeasure.Read(OgreMeshReader.ReadFile(jobs[0].Body));
            BodyRegions[] hidden = ClothMeasure.Hidden(ground.Rigs.For(bare)!.Rig, data, female, body, [.. jobs.Select(Load)], threads);
            for (int i = 0; i < jobs.Length; i++)
            {
                say($"{Path.GetFileName(jobs[i].Body)}\t{jobs[i].Name}\t{hidden[i]}");
                yield return Line(jobs[i].Key, hidden[i]);
            }
        }
    }
}
