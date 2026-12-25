using Meitou.Modding;
using Meitou.Simulation;

namespace MeitouChildrenOfKenshi;

/// <summary>
/// MeitouChildrenOfKenshi: Children of Kenshi and Children of Kenshi - Bloodlines as native code (the brief is PORT.md). It makes
/// the one host object of the run and registers the one system, which makes a world object for each engine world.
/// </summary>
public sealed class Mod : IMod
{
    public const string Id = "MeitouChildrenOfKenshi";

    /// <summary>The stage this build plays: 1 on the branch work; the branch stage2 sets it to 2 with the birth unit. A race file's
    /// fault that stops only births brings the notice from stage 2 on (V111).</summary>
    public const int Stage = 1;

    /// <summary>The Meitou version the mod was tested with. It runs on a newer one too, and says so (answer 105).</summary>
    public const string TestedEngine = "0.47.1";

    /// <summary>The running Meitou version when it is newer than <see cref="TestedEngine"/>, for the notice of design/interface.md 3.8;
    /// null when there is nothing to say. Of the run of the game, not of a world.</summary>
    public static string? UntestedEngine { get; private set; }

    public void Initialize(ModContext context)
    {
        var host = new CokHost(context.Id, context.Manifest.Version?.ToString() ?? "?", context.RngPurpose, context.Log,
            () => context.Tick, context.Enqueue)
        {
            Tr = context.Tr,
            Stage = Stage,
        };

        // The mod's texts in the game's language (design/interface.md 3.10): before the page, whose labels are shown through them.
        // Choice: this line in the log; the design gives none. English has no catalogue of its own: "none" is right there.
        bool translated = context.AddTranslations(Id);
        host.Log($"interface: language {context.Language}, catalogue {(translated ? "read" : "none")}");

        // The page, and the first snapshot right after it: before any world is made, so the first world takes the player's values.
        host.Settings.AddPage(page => context.AddSettings(page));

        // lists.txt in the mod's folder of the engine's data folder (design/interface.md 3.6): read after the page, before any
        // world is made; the page's button asks for another reading, which the next frame callback does, with its notice.
        host.Lists.OwnPath = Path.Combine(Meitou.Content.DataFolder.Folder(Id), ListFile.FileName);
        host.Lists.IsTemplate = id => context.Data.Find(id) is { Type: Meitou.Data.Fcs.FcsRecordType.Character };
        host.Lists.ReadOwn();
        host.Settings.RereadLists = host.Lists.AskReread;
        context.AddFrame(frame =>
        {
            // The whole body in a try: a throw would remove the callback for good.
            try
            {
                if (host.Lists.OnFrame() is { } notice) frame.Notify(notice.Text, notice.Error);
            }
            catch (Exception e)
            {
                host.Log($"lists: reading again failed: {e.GetType().Name}: {e.Message.ReplaceLineEndings(" ")}");
            }
        });

        // The one-time import of the settings file of the originals (design/interface.md 3.7): after the page and the lists, before any
        // world is made. The first frame gives what it took to the page, which keeps it.
        host.Config.MarkPath = Meitou.Content.DataFolder.Folder(Id, ConfigImport.MarkFile);
        host.Config.Start(Environment.GetEnvironmentVariable(ConfigImport.FolderVariable), ConfigImport.OnDisk(host.Log));
        context.AddFrame(_ =>
        {
            try
            {
                host.Config.OnFrame();
            }
            catch (Exception e)
            {
                host.Log($"config: the imported values could not be kept: {e.GetType().Name}: {e.Message.ReplaceLineEndings(" ")}");
            }
        });

        // The originals' numbers stay in every look record, and the engine would carry each as a pose weight of the look
        // (design/state.md 5.6). The renderer skips a weight the body mesh has no pose for, and no mesh found has one of these
        // names, so this changes no shape: it keeps the numbers out of the look's weights, and so out of the text under which
        // looks share their morphs.
        context.AddLookExtras(LegacyKeys.Extras);

        // The two hooks on the engine's shape maths (design/look.md 5). A missing member logs its line and leaves children to
        // the sliders alone; it never stops the mod.
        BoneFactors.Install(context.Harmony, context.Log);
        // The postfix on the engine's look builder: the body's painted maps (design/look.md 3.6). It also fills the table of made
        // files from the cache folder, before any look is built.
        SkinMaps.Install(context.Harmony, context.Log, context.Folder);
        // The second part of the same postfix: the head's sheet and the freckles (design/faceskin.md 3.6), and its cache folder.
        FaceSkin.Install();
        // The seven hooks of the girls' chest on the bulge code and the renderer (design/look.md 5), all or none.
        ChestBake.Install(context.Harmony, context.Log);
        // Before the first world is made: its people are rolled then.
        ChildHair.Install(context.Harmony, context.Log);
        // The character screen's figures (answer 223): two hooks on the engine's previews.
        EditorLook.Install(context.Harmony, context.Log);
        // The postfix on the engine's Christmas wardrobe: no beard on a child unless the player ticks it (answer 211).
        host.Christmas.Install(context.Harmony);
        LookLayers.Register(context);
        host.Data = context.Data;

        // The prefixes on the engine's sounds of a hit (design/interface.md 3.9). They ask the snapshot at each hit, so they can go in
        // before there is a world.
        host.Voice.Install(context.Harmony);
        context.AddFrame(frame => host.Voice.Shown = frame.Snapshot);
        host.InstallRoot = Meitou.Content.GameInstall.Locate()?.Root ?? "";

        // The races and families, once, before any world is made and before the engine starts its own Lua host
        // (design/registry.md 2.1). Load never throws: a failure leaves the registry empty and says so in the log.
        host.Registry = new RegistryLoader(context.Name, context.Folder, context.Log,
            id => context.Data.Find(id) is { } record ? new DataRecord(record.Type, record.GetBool("single gender")) : null,
            () => RegistryLoader.EnabledMods(context.Log));
        host.Registry.Load();

        // The name keys the save entry (design/state.md 2.2): it may never change.
        context.AddSystem(CokSystem.Name, _ => new CokSystem(host, context.Population), SystemAnchor.End);

        // The quest's hand-over: the two effects of its dialogue lines, and the engine's private Rejoin (design/content.md 4.2, 4.8).
        QuestEffects.Register(context);
        HandOverStep.Install(host);

        AllCommands.Add(host);
        foreach (CommandSpec spec in host.Commands.Specs) AddToConsole(context, spec);

        // Choice: the untested-engine line and the guard come last, with the loaded line, which is last so that it also says that
        // everything above went through. The design does not say where in Initialize they stand (design/data.md 6 and 7.2). The
        // cost: when a call above throws, neither the untested-engine line nor the conflict lines nor the notice come.
        UntestedEngine = RunningEngine.Untested(RunningEngine.Tag, TestedEngine, context.LogError);
        host.UntestedEngine = UntestedEngine;
        var guard = new CoexistenceGuard(context);
        host.Guard = guard;
        guard.Report(context);
        host.Log($"loaded: {host.Version}, Meitou {RunningEngine.Shown(RunningEngine.Tag)}, originals: {guard.Summary}");
    }

    /// <summary>
    /// A console callback runs on the host's thread while a tick may be in flight, so it only takes the tag off and queues the
    /// one command type (design/tests.md 2.1 and 2.2). The answer comes in the log, from step 1 of the mod's system.
    /// </summary>
    private static void AddToConsole(ModContext context, CommandSpec spec) =>
        context.AddConsoleCommand(spec.Verb, spec.Usage, spec.Help, command =>
        {
            command.Enqueue(CommandTable.Make(spec.Verb, command.Arguments, command.Tick));
            return CommandTable.ConsoleReply;
        });
}
