using Meitou.Data;
using Meitou.Data.Characters;
using Meitou.Data.Fcs;
using Meitou.Data.Gameplay.Bodies;
using Meitou.Data.Save;
using Meitou.Modding;
using Meitou.Simulation;
using Meitou.Simulation.Ai;
using Meitou.Simulation.Bodies;
using Meitou.Simulation.Carrying;
using Meitou.Simulation.Combat;
using Meitou.Simulation.Factions;
using Meitou.Simulation.Player;
using Meitou.Simulation.Population;
using Meitou.Simulation.Saving;
using Meitou.Simulation.Scripting;

namespace MeitouChildrenOfKenshi;

/// <summary>
/// The mod's one system (design/00-core.md, "The serial step"; design/state.md 4.1). It is registered under the name
/// <see cref="Name"/>, which keys the mod's save data and may never change, at <c>SystemAnchor.End</c>. Step 1 of the serial step
/// runs in <c>Inputs</c>, steps 2 to 7 in <c>SlowWorld</c> of the same tick; in a pause only commands are handled. It is the
/// adapter between the engine and <see cref="CokWorld"/>, which holds the rules: this class reads the engine's world, that one
/// never does. The factory makes one system and one world object for each engine world.
/// </summary>
public sealed class CokSystem : IWorldReady, IModSaveData, IStateHashed, INeedRateFilter, ICharacterDeathObserver, ICharacterRemovedObserver, IRecruitObserver,
    ICharacterLoadedObserver, IRelationChangeObserver, ITownSwitchObserver, IOffscreenFightRule, IPausedCommandHandler, ICommandWorld, IPeopleWorld, IGrowthWorld, ILookWorld,
    IImportWorld, ISnapshotSource, IInventoryAccessFilter, IOrderTaker, IChooserOwner, IGoalDesireFilter, ICarryObserver,
    ITargetScoreFilter, ICombatEngageFilter, IPartMaxFilter, IExperienceFilter
{
    /// <summary>The name of the save entry. Neither it nor the mod's id may ever change: either change orphans every save.</summary>
    public const string Name = "state";

    // The engine gives a system no world when it makes it; the first is the one Ready or a tick hands in.
    private World? _world;
    private Action<string>? _post;

    // A new game until the end of its first tick: its clock is set after Ready (StartSlaves).
    private bool _newGame;
    private readonly Func<IReadOnlyList<long>> _residents;
    private readonly Func<long, bool> _inWorld;
    private readonly Func<long, bool> _deadBody;

    // The game's data and its look builder, for the race change (design/growth.md 3.7); null without them.
    private readonly PopulationData? _data;

    public CokSystem(CokHost host, PopulationData? data = null)
    {
        _data = data;
        Cok = new CokWorld(host, () => _world?.Seed ?? 0);
        Cok.People.Engine = this;
        Cok.Growth.Engine = this;
        Cok.LookEngine = this;
        Cok.ImportEngine = this;
        Cok.ContentEngine = new ContentWorld(() => _world, data);
        Cok.FurnitureEngine = new FurnitureWorld(() => _world, data);
        Cok.SquadEngine = new SquadWorld(() => _world, data);
        Cok.HungerEngine = new HungerWorld(() => _world);
        Cok.NpcEngine = new NpcWorld(() => _world, data);
        Cok.InfantEngine = new InfantWorld(() => _world);
        Cok.ScreenEngine = new ScreenWorld(() => _world);
        _residents = () => _world is { } world ? Residents(world) : [];
        _inWorld = InWorld;
        _deadBody = DeadBody;
    }

    public CokWorld Cok { get; }

    // ---- IModSaveData: called between ticks, also for a world that was never told ready ----

    public void Read(Stream stream)
    {
        // The engine would log a throw, leave the system half filled and let the next save overwrite the data.
        byte[] entry;
        try
        {
            using var copy = new MemoryStream();
            stream.CopyTo(copy);
            entry = copy.ToArray();
        }
        catch (Exception e)
        {
            Cok.Log($"state not read: {e.GetType().Name}: {e.Message}");
            entry = [0];   // one byte is no stream of ours: the mod suspends as for damaged data and writes nothing over the entry
        }

        Cok.Read(entry);
    }

    public void Write(Stream stream)
    {
        byte[]? entry;
        try
        {
            // Built whole in memory, then copied out in one call: a throw half-way must never leave a partial entry.
            entry = Cok.WriteEntry();
        }
        catch (Exception e)
        {
            // The engine then keeps the file of the save that was loaded, which is older than the world.
            Cok.Log($"save failed: {e.GetType().Name}: {e.Message}");
            throw;
        }

        if (entry is not null) stream.Write(entry);
    }

    // ---- IStateHashed ----

    public void Hash(ref StateHasher hasher) => Cok.Hash(ref hasher);

    // ---- ISnapshotSource: at every publish, also between ticks in a pause; the stored object, so it costs nothing ----

    public object? Publish(World world) => Cok.View;

    // ---- INeedRateFilter: asked for every character at every step of its body, on any thread, and for the panel ----

    /// <summary>The pace of an infant's hunger, and that of a woman who nurses (design/childhood.md 4.12 g).</summary>
    public float Rate(World world, in NeedRateAsk ask) => ask.Kind == NeedKind.Hunger ? Cok.Hunger.Rate(ask.Character, ask.Rate) : ask.Rate;

    // ---- IPartMaxFilter, IExperienceFilter: asked for every body part at every step of a body, and for every gain, on any thread ----

    /// <summary>The health of a child's body part goes by its volume (design/growth.md 3.11).</summary>
    public float Max(World world, in PartMaxAsk ask) => Cok.Body.Max(ask);

    float IExperienceFilter.Gain(World world, in ExperienceGain gain) => Cok.Body.Gain(gain).Amount;

    /// <summary>The three stats that make muscle stop at the ceiling of the child's age.</summary>
    ExperienceGain IExperienceFilter.Adjust(World world, in ExperienceGain gain) => Cok.Body.Gain(gain);

    // ---- IInventoryAccessFilter: asked for the menu and the loot of any character, on any thread, so it reads the character alone ----

    /// <summary>The inventory of an infant is kept shut for the player's characters (design/conception.md 3.8, step 13b), by the bundle key,
    /// and so in every state of the mod; it opens when the joining takes the key off.</summary>
    public InventoryAccess Access(World world, in InventoryAccessAsk ask)
    {
        int slot = ask.Target.Slot;
        return slot >= 0 && slot < world.Characters.HighWater && world.Characters.Cold(slot) is { } cold && Bundle.IsOn(RecordOf(cold)) ? ask.Access with { Open = false } : ask.Access;
    }

    // ---- IOrderTaker: the commands of a tick, and of a paused frame, before any system sees them ----

    public IReadOnlyList<SimCommand> Take(World world, IReadOnlyList<SimCommand> commands)
    {
        Bind(world);
        try
        {
            return Cok.Carry.Take(commands);
        }
        catch (Exception e)
        {
            // The engine would stop the whole system for this world.
            Cok.Failed("the orders about an infant", e);
            return commands;
        }
    }

    // ---- IChooserOwner, IGoalDesireFilter: asked for every job and goal of everybody, on any thread ----

    public void Register(ChooserRegistry chooser)
    {
        chooser.DesireFilter(this);
        Cok.Danger.Register(chooser);
        Cok.Back.Register(chooser);
    }

    /// <summary>0: the job is passed over, and the next one of the list is tried; a goal is not wanted.</summary>
    public float Desire(World world, in GoalDesireAsk ask) => Cok.Carry.PassedOver(world, ask) || Cok.Danger.PassedOver(world, ask) || Cok.Enemies.PassedOver(world, ask) ? 0 : ask.Desire;

    // ---- ITargetScoreFilter, ICombatEngageFilter: asked for everybody an attacker weighs up or is about to fight, on any thread ----

    /// <summary>A child of the squad that runs is chosen last (design/childhood.md 4.12 o).</summary>
    public float Score(World world, in TargetScoreAsk ask) => Cok.Enemies.Score(world, ask);

    /// <summary>One that runs alone is let go.</summary>
    public bool Allows(World world, in EngageAsk ask) => Cok.Enemies.Allows(world, ask);

    // ---- IWorldReady ----

    public void Ready(World world, bool fromSave)
    {
        Bind(world);
        _newGame = world.Start.Kind == WorldStartKind.NewGame && !fromSave;
        Cok.Ready(world.Start.Kind, fromSave, world.GameHours, _inWorld, _deadBody);
        EditorLook.World = Cok;
        Cok.Host.Editor.World = Cok;
    }

    // ---- ITickSystem ----

    /// <summary>Step 1. In a pause it runs once for each batch of commands and not at all without one, so it does nothing but take
    /// the moment and the commands. A world that was never told ready rests, but its commands are still answered: those that need
    /// no world act, the others say that the world is not ready (decision V73 a 5).</summary>
    public void Inputs(World world, IReadOnlyList<SimCommand> commands)
    {
        Bind(world);
        // In a pause before the first tick the clock may not be set yet: it is asked again until that tick is over.
        if (_newGame && StartSlaves.Stamp(world) is > 0 and var put) Cok.Host.Log($"start: the escape of {put} slave(s) counts from now");
        try
        {
            Cok.Inputs(world.GameHours, commands, this);
        }
        catch (Exception e)
        {
            // Every part and every command has its own catch; this one is for what stands between them.
            Cok.Failed("step 1", e);
        }
    }

    public void SlowWorld(World world)
    {
        Bind(world);
        _newGame = false;
        if (!Cok.ReadyTold) return;

        try
        {
            Cok.Slow(world.GameHours, _post!, _residents, _inWorld, _deadBody, this);
        }
        catch (Exception e)
        {
            Cok.Failed("the step", e);
        }
    }

    /// <summary>The world of this call, and the delegates the world object is handed, made once for each engine world: a steady
    /// tick allocates nothing for them.</summary>
    private void Bind(World world)
    {
        if (ReferenceEquals(_world, world) && _post is not null) return;

        _world = world;
        _post = world.Post;
        Cok.ProfilePart = world.Profile.Part;
        Cok.HandOvers.Bind(world, _data);
        Cok.Eligibility.Bind(world, _data);
        Cok.Conception.Bind(world);
        Cok.Birth.Bind(world, _data);
        Cok.Outside.Bind(world, _data);
        Cok.Carry.Bind(world);
        Cok.Danger.Bind(world);
        Cok.Back.Bind(world, _data);
        Cok.Enemies.Bind(world, _data);
        Cok.Infant.Joining.Bind(world, _data);
        Cok.Keep.Bind(world);
        Cok.Stride.Bind(world);
        Cok.Body.Bind(world, _data);
        Cok.Aging.Bind(world, _data);
    }

    // ---- ICommandWorld: asked in Inputs and SlowWorld only, where Next is the current state (also in the paused step, which
    // begins a tick of the table before it runs the inputs) ----

    IReadOnlyList<CharacterId> ICommandWorld.Selected => _world is { } world ? world.Player.Selection : [];

    CommandTarget? ICommandWorld.Find(CharacterId id) => _world is { } world ? Target(world, id) : null;

    CommandTarget? ICommandWorld.FindLasting(long lasting) =>
        _world is { } world ? Target(world, world.LastingIds.Find(Ids.To(lasting))) : null;

    IReadOnlyList<CommandTarget> ICommandWorld.PlayerNamed(string name) => NamedIn(name, playersOnly: true);

    IReadOnlyList<CommandTarget> ICommandWorld.Named(string name) => NamedIn(name, playersOnly: false);

    private List<CommandTarget> NamedIn(string name, bool playersOnly)
    {
        var found = new List<CommandTarget>();
        if (_world is not { } world) return found;

        CharacterTable table = world.Characters;
        for (int slot = 0; slot < table.HighWater; slot++)
        {
            if (!table.Next[slot].Alive || table.Cold(slot) is not { } cold || (playersOnly && !cold.IsPlayer) || cold.Name != name) continue;

            found.Add(new CommandTarget(new CharacterId(slot, table.Next[slot].Generation), LastingOf(cold), cold.Name));
        }

        return found;
    }

    private static CommandTarget? Target(World world, CharacterId id) =>
        !id.IsNone && world.Characters.TryResolveNext(id, out int slot) && world.Characters.Cold(slot) is { } cold
            ? new CommandTarget(id, LastingOf(cold), cold.Name)
            : null;

    // Read, never given: a command that only shows something must not give a character a lasting id.
    private static long? LastingOf(CharacterCold cold) => cold.LastingId.IsNone ? null : Ids.Of(cold.LastingId);

    ParentValues? ICommandWorld.Parent(CharacterId id) =>
        _world is { } world && !id.IsNone && world.Characters.TryResolveNext(id, out int slot) && world.Characters.Cold(slot) is { } cold
            ? ParentValues.Read(Cok, cold)
            : null;

    double ICommandWorld.GameHours => _world?.GameHours ?? 0;

    /// <summary>The rule of the engine's own rename (<c>CharacterEditing.Rename</c>, which is private): trimmed, cut to the longest
    /// name, and an empty one leaves the name. Written here at once, in a serial phase, because <c>cok-name</c> acts at once
    /// (design/tests.md 2.2, rule 6). The engine's command for it, <c>EditCharacter</c>, is taken in a pause too, but queued from
    /// here it would be taken only by a later input step (the next tick, or the next paused step), so not at once.</summary>
    string? ICommandWorld.Dismiss(CharacterId id)
    {
        if (_world is not { } world || id.IsNone || !world.Characters.TryResolveNext(id, out int slot) || world.Characters.Cold(slot) is not { } cold)
            return "the character is not in the world";
        if (!cold.IsPlayer) return "the character is not the player's";

        // What a portrait dropped on DRAG HERE TO DISMISS sends, and queued as that queues it: a deferred command goes past the order taker,
        // which has a say in a dismissal (design/childhood.md 4.12 e10).
        Cok.Host.Enqueue(new DismissCommand(id) { Tick = Cok.Host.Tick });
        return null;
    }

    string? ICommandWorld.Recruit(CharacterId id)
    {
        if (_world is not { } world || id.IsNone || !world.Characters.TryResolveNext(id, out int slot) || world.Characters.Cold(slot) is not { } cold)
            return "the character is not in the world";
        if (cold.IsPlayer) return "the character is the player's already";

        // The engine's debug recruitment (the cheat "recruit"): the character joins the host player's faction and squad.
        world.Defer(new DebugRecruit(id) { Tick = world.Tick + 1 });
        return null;
    }

    string? ICommandWorld.Rename(CharacterId id, string name)
    {
        if (_world is not { } world || id.IsNone || !world.Characters.TryResolveNext(id, out int slot) || world.Characters.Cold(slot) is not { } cold)
            return null;

        name = name.Trim();
        if (name.Length > Meitou.Simulation.Editing.CharacterEditing.MaxNameLength) name = name[..Meitou.Simulation.Editing.CharacterEditing.MaxNameLength];
        if (name.Length == 0) return null;

        cold.Name = name;
        return name;
    }

    // ---- IPeopleWorld: asked in the serial phases and in Ready, where a lasting id may be given ----

    CharacterFacts? IPeopleWorld.Facts(CharacterId id)
    {
        if (_world is not { } world || id.IsNone || !world.Characters.TryResolveNext(id, out int slot) || world.Characters.Cold(slot) is not { } cold)
            return null;

        return new CharacterFacts(Ids.Of(world.LastingIds.GetOrGive(id)), cold.Name, cold.Appearance?.Female ?? false, cold.Race?.StringId);
    }

    bool IPeopleWorld.WithPlayer(long lasting)
    {
        if (_world is not { } world) return false;

        CharacterId id = world.LastingIds.Find(Ids.To(lasting));
        return !id.IsNone && world.Characters.Cold(id.Slot) is { IsPlayer: true };
    }

    string? IPeopleWorld.NameNow(long lasting)
    {
        if (_world is not { } world) return null;

        CharacterId id = world.LastingIds.Find(Ids.To(lasting));
        return id.IsNone ? null : world.Characters.Cold(id.Slot)?.Name;
    }

    // ---- IImportWorld: asked in Ready and, for the save's folder and a handle, in the serial step, where Next is the current state
    // and ids may be given ----

    string? IImportWorld.SaveFolder => _world?.Start.SaveFolder;

    IReadOnlyList<ImportedCharacter> IImportWorld.PlayerCharacters()
    {
        var characters = new List<ImportedCharacter>();
        if (_world is not { } world) return characters;

        CharacterTable table = world.Characters;
        for (int slot = 0; slot < table.HighWater; slot++)
        {
            if (!table.Next[slot].Alive || table.Cold(slot) is not { IsPlayer: true } cold) continue;

            long lasting = Ids.Of(world.LastingIds.GetOrGive(new CharacterId(slot, table.Next[slot].Generation)));
            characters.Add(new ImportedCharacter(cold.Save?.Source.Handle, cold.RecordId, lasting));
        }

        return characters;
    }

    Hand? IImportWorld.HandOf(CharacterId id) =>
        _world is { } world && !id.IsNone && world.Characters.TryResolveNext(id, out int slot) ? world.Characters.Cold(slot)?.Save?.Source.Handle : null;

    // ---- observers: they may not change the world, so they only queue (design/state.md 4.5) ----

    public void Died(World world, in CharacterDeath death)
    {
        // An off-screen death names no character; a character without a lasting id is in no table. GetOrGive is never called here:
        // it throws from a save's capture until the next tick begins.
        if (!Cok.ReadyTold || death.Victim.IsNone) return;

        long started = Cok.Perf.On ? Cok.Perf.Stamp() : 0;
        try
        {
            if (Lasting(world, death.Victim) is long lasting) Cok.QueueDeath(lasting);
            if (IsPlayers(world, death.Victim)) Cok.QueueSquad();
        }
        catch (Exception e)
        {
            Cok.Failed("a death", e);
        }

        if (started != 0) Cok.Perf.Observer(started);
    }

    public void Removed(World world, in CharacterRemoved removed)
    {
        if (!Cok.ReadyTold || removed.Character.IsNone) return;

        long started = Cok.Perf.On ? Cok.Perf.Stamp() : 0;
        try
        {
            // The notice comes before the slot is freed, so the id is still there.
            if (Lasting(world, removed.Character) is long lasting) Cok.QueueRemoved(lasting, removed.Dead);
            if (IsPlayers(world, removed.Character)) Cok.QueueSquad();
        }
        catch (Exception e)
        {
            Cok.Failed("a removal", e);
        }

        if (started != 0) Cok.Perf.Observer(started);
    }

    /// <summary>Somebody has lifted or let go of somebody, told at the end of the tick.</summary>
    public void CarryChanged(World world, in CarryChange change)
    {
        if (!Cok.ReadyTold) return;

        long started = Cok.Perf.On ? Cok.Perf.Stamp() : 0;
        try
        {
            Cok.Carry.Changed(change);
        }
        catch (Exception e)
        {
            Cok.Failed("a lift", e);
        }

        if (started != 0) Cok.Perf.Observer(started);
    }

    /// <summary>A character joined or left a player's faction. A join is noted with its tick, for the ten ticks in which growth
    /// leaves the character alone (design/growth.md 3.2, row R2c).</summary>
    public void RecruitChanged(World world, in RecruitChange change)
    {
        if (!Cok.ReadyTold || change.Character.IsNone) return;

        long started = Cok.Perf.On ? Cok.Perf.Stamp() : 0;
        try
        {
            if (change.Joined)
            {
                Cok.Growth.Joined(change.Character, change.Tick);
                Cok.Importer.Queue(change.Character);
                Cok.KeptLooks.Queue(change.Character);
            }
            else if (Lasting(world, change.Character) is long lasting) Cok.Growth.Left(lasting);

            // A met child of the world that is the player's now, or a child of the player's that is one of the world (design/npc.md 4.7).
            Cok.NpcChildren.QueueMoved(change.Character, Lasting(world, change.Character), change.Joined);

            // Joined or left: the list of women goes by what she is when the step looks.
            Cok.Conception.Queue(change.Character);

            // A parent with its infant on the arm (design/childhood.md 4.12 i).
            if (change.Joined) Cok.Carry.NoteJoined(change.Character);
            Cok.QueueSquad();

            // Under cok-trace growth: the observer that told growth of a character says so (review finding E7).
            if (Cok.Host.Trace.Contains("growth"))
                Cok.Log($"growth: {(change.Joined ? "join" : "leaving")} told c:{change.Character.Slot}.{change.Character.Generation} tick={change.Tick}");

            if (change.Joined && world.Characters.Cold(change.Character.Slot) is { } cold) QuestLog.Joined(Cok, cold.RecordId, cold.Race?.StringId);
        }
        catch (Exception e)
        {
            Cok.Failed("a join", e);
        }

        if (started != 0) Cok.Perf.Observer(started);
    }

    /// <summary>A faction relation changed: the quest's flags are relations of hidden factions towards the player's
    /// (design/content.md 11.2). The player's own row comes as the other faction's view of the player.</summary>
    public void RelationChanged(World world, in RelationChange change)
    {
        // Told for every blow, so the numbers are asked first.
        if (!Cok.ReadyTold || !QuestLog.Rises(change.Before, change.After)) return;

        long started = Cok.Perf.On ? Cok.Perf.Stamp() : 0;
        try
        {
            if (_data is { } data && data.Relations.IsHuman(change.Towards) && data.FactionRecord(change.Faction) is { } faction)
                QuestLog.RelationChanged(Cok, faction.Id, faction.BaseName, change.Before, change.After);
        }
        catch (Exception e)
        {
            Cok.Failed("a relation", e);
        }

        if (started != 0) Cok.Perf.Observer(started);
    }

    /// <summary>A town changed version, at its zone's load or off screen.</summary>
    public void TownSwitched(World world, in TownSwitch change)
    {
        if (!Cok.ReadyTold) return;

        long started = Cok.Perf.On ? Cok.Perf.Stamp() : 0;
        try
        {
            if (_data is { } data) QuestLog.TownSwitched(Cok, data.Sites[change.Site].Record.Id, change.To);
        }
        catch (Exception e)
        {
            Cok.Failed("a town", e);
        }

        if (started != 0) Cok.Perf.Observer(started);
    }

    /// <summary>Whether two hostile squads out of the loaded world fight (V211). Asked in the engine's own step, for each such pair in reach
    /// of each other, every two seconds; the engine registers it because this class is a system of the world.</summary>
    public OffscreenFightVerdict Judge(World world, Platoon first, Platoon second)
    {
        long started = Cok.Perf.On ? Cok.Perf.Stamp() : 0;
        OffscreenFightVerdict verdict;
        try
        {
            verdict = Cok.Keep.Judge(world, first, second);
        }
        catch (Exception e)
        {
            // A throw that reached the engine would switch the rule off for this world, and nobody would be protected any more.
            // Choice: the fight that could not be judged goes as Meitou has it. Left out, an error that comes every time would end every
            // fight in the world that nobody sees, strangers' too.
            Cok.Failed("a fight nobody sees", e);
            verdict = OffscreenFightVerdict.Fight;
        }

        if (started != 0) Cok.Perf.Observer(started);
        return verdict;
    }

    /// <summary>A character is in the table and ready to read: the residents after the world became ready, and everyone admitted
    /// later. Choice: only a character of a player's faction is queued here, which is row R2 asked early; the engine tells this for
    /// every character of the world, and the queue is hashed.</summary>
    public void Loaded(World world, in CharacterLoaded notice)
    {
        if (!Cok.ReadyTold || notice.Character.IsNone) return;

        long started = Cok.Perf.On ? Cok.Perf.Stamp() : 0;
        try
        {
            CharacterTable table = world.Characters;
            int slot = notice.Character.Slot;
            if (slot >= 0 && slot < table.HighWater && table.Cold(slot) is { IsPlayer: true })
            {
                Cok.Growth.Queue(notice.Character);
                Cok.Importer.Queue(notice.Character);
                Cok.KeptLooks.Queue(notice.Character);
                Cok.Conception.Queue(notice.Character);
                Cok.QueueSquad();
                if (Cok.Host.Trace.Contains("growth")) Cok.Log($"growth: loaded told c:{notice.Character.Slot}.{notice.Character.Generation}");
            }

            // Everybody, the world's people too: an adult with a grown child's head is known by the head alone (design/faceskin.md 3.7).
            Cok.Looks.NoteLoaded(notice.Character);

            // Everybody too: whether it is a child the player may meet is asked in the step (design/npc.md 4.5).
            Cok.NpcChildren.Queue(notice.Character);

            // A recruiter of the quest: whether those handed over are still there is looked at a moment later (design/content.md 4.5).
            if (slot >= 0 && slot < table.HighWater && table.Cold(slot) is { } loaded) Cok.HandOvers.Loaded(notice.Character, loaded.RecordId, world.Tick);

            // A tracked child has a new engine id, also one that is not the player's any more.
            if (Lasting(world, notice.Character) is long lasting && Cok.Children.ContainsKey(lasting))
            {
                Cok.Voices.ChildLoaded();
                Cok.Beardless.ChildLoaded();
            }
        }
        catch (Exception e)
        {
            Cok.Failed("a loaded character", e);
        }

        if (started != 0) Cok.Perf.Observer(started);
    }

    // ---- IGrowthWorld: asked in the serial phases and in Ready ----

    long IGrowthWorld.Tick => _world?.Tick ?? 0;

    GrowthBody? IGrowthWorld.Body(CharacterId id)
    {
        if (_world is not { } world || id.IsNone || !world.Characters.TryResolveNext(id, out int slot) || world.Characters.Cold(slot) is not { } cold)
            return null;

        RaceData? race = cold.Race;
        FcsRecord? record = RecordOf(cold);
        // Dead: the tick of death, or the medical state's own word, which is set first (a death is told a tick later at the latest).
        return new GrowthBody(id, LastingOf(cold), cold.Name, cold.DiedTick >= 0 || cold.Medical?.Dead == true,
            cold.Animal is null && race is not null && cold.Appearance is { Animal: null },
            cold.IsPlayer, world.Players.Of(cold.Faction)?.InCreation == true, race?.StringId ?? "", cold.RecordId,
            cold.Appearance?.Female ?? false, record?.Floats, record is not null && record.Strings.TryGetValue("head", out string? head) ? head : null,
            cold.Stats, cold.Medical?.Parts, race is { IsRobot: true } ? AllRobotic : ReplacedIsRobotic);
    }

    // What HealthPart.IsRobotic(race) tests, as two delegates made once: a call for a body allocates no closure.
    private static readonly Func<HealthPart, bool> AllRobotic = static _ => true;
    private static readonly Func<HealthPart, bool> ReplacedIsRobotic = static part => part.Limb == LimbState.Replaced;

    /// <summary>The look record as the engine's own race command reads it (<c>ScriptCommands.cs</c>, <c>SetRace</c>).</summary>
    internal static FcsRecord? RecordOf(CharacterCold cold) => cold.Appearance?.Loadout?.Appearance.Record ?? cold.Appearance?.Body?.Record;

    CharacterId IGrowthWorld.Find(long lasting) => _world is { } world ? world.LastingIds.Find(Ids.To(lasting)) : CharacterId.None;

    long IGrowthWorld.Lasting(CharacterId id) =>
        Ids.Of((_world ?? throw new InvalidOperationException("no world")).LastingIds.GetOrGive(id));

    void IGrowthWorld.PlayerCharacters(List<CharacterId> into)
    {
        if (_world is not { } world) return;

        CharacterTable table = world.Characters;
        for (int slot = 0; slot < table.HighWater; slot++)
        {
            if (table.Next[slot].Alive && table.Cold(slot) is { IsPlayer: true }) into.Add(new CharacterId(slot, table.Next[slot].Generation));
        }
    }

    ParentValues? IGrowthWorld.Parent(CharacterId id) => ((ICommandWorld)this).Parent(id);

    bool IGrowthWorld.IsRace(string raceId) => _data?.Db.Find(raceId) is { Type: FcsRecordType.Race };

    FcsRecord? IGrowthWorld.LookRecord(CharacterId id) =>
        _world is { } world && world.Characters.TryResolveNext(id, out int slot) && world.Characters.Cold(slot) is { } cold ? RecordOf(cold) : null;

    bool IGrowthWorld.HasBodyFile(string templateId) => _data?.Db.Find(templateId)?.GetPath("body") is { Length: > 0 };

    (double Blood, double Capacity)? IGrowthWorld.Blood(CharacterId id)
    {
        if (_world is not { } world || !world.Characters.TryResolveNext(id, out int slot)
            || world.Characters.Cold(slot) is not { Medical: { } medical, Stats: { } stats, Race: { } race })
            return null;

        return (medical.Blood, MedicalState.BloodCapacity(race, stats.Strength, medical.HasStatsObject, medical.ScaleK, medical.ScaleZ));
    }

    void IGrowthWorld.SetBlood(CharacterId id, double blood)
    {
        if (_world is { } world && world.Characters.TryResolveNext(id, out int slot) && world.Characters.Cold(slot)?.Medical is { } medical)
            medical.Blood = (float)blood;
    }

    void IGrowthWorld.OrderRace(CharacterId id, string raceId)
    {
        if (_world is { } world) world.Defer(new ScriptSetRace(id, raceId) { Tick = world.Tick + 1 });
    }

    bool IGrowthWorld.Shaven(CharacterId id) =>
        _world is { } world && world.Characters.TryResolveNext(id, out int slot) && world.Characters.Cold(slot) is { Shaved: true };

    bool IGrowthWorld.ShavenByRecord(string templateId) => _data?.Db.Find(templateId)?.GetBool("shaved") == true;

    void IGrowthWorld.OrderHair(CharacterId id)
    {
        if (_world is not { } world) return;

        var order = new Meitou.Simulation.Editing.InPlayEditorOpened([id]) { Tick = world.Tick + 1 };
        Cok.Edits.Own(order);
        world.Defer(order);
    }

    bool IGrowthWorld.RaceListsHead(string raceId, bool female, string head) =>
        _data?.Db.Find(raceId) is { } race && race.GetReferences(female ? "heads female" : "heads male").Any(r => r.TargetStringId == head);

    IReadOnlyList<(string Head, double Weight)> IGrowthWorld.HeadOptions(CharacterId id, string raceId)
    {
        if (_data is not { } data || data.Db.Find(raceId) is not { } race || _world is not { } world
            || !world.Characters.TryResolveNext(id, out int slot) || world.Characters.Cold(slot) is not { } cold || RecordOf(cold) is not { } record)
            return [];

        return [.. CharacterGenerator.HeadOptions(data.Db, race, record).Where(h => h.Item is not null).Select(h => (h.Item!.StringId, (double)h.Weight))];
    }

    // ---- ILookWorld: asked in the serial phases and in Ready ----

    LookBody? ILookWorld.Look(CharacterId id)
    {
        if (_world is not { } world || id.IsNone || !world.Characters.TryResolveNext(id, out int slot) || world.Characters.Cold(slot) is not { } cold)
            return null;

        FcsRecord? record = RecordOf(cold);
        FcsRecord? own = cold.OwnAppearance is { } hiddenLook ? hiddenLook.Loadout?.Appearance.Record ?? hiddenLook.Body?.Record : null;
        return new LookBody(id, LastingOf(cold), cold.Name, cold.Appearance?.Female ?? false, record,
            cold.Appearance is { } look ? LookSides.Of(look) : null, own, cold.HiddenSlots?.Count ?? 0,
            cold.Race?.StringId ?? "", cold.DiedTick >= 0 || cold.Medical?.Dead == true, cold.Appearance?.Head, cold.Appearance?.Beard,
            cold.Appearance?.Hair ?? cold.Appearance?.HiddenHair)
        {
            Shown = cold.Appearance,
            Own = cold.OwnAppearance,
        };
    }

    void ILookWorld.Loaded(List<CharacterId> into)
    {
        if (_world is not { } world) return;

        CharacterTable table = world.Characters;
        for (int slot = 0; slot < table.HighWater; slot++)
        {
            if (table.Next[slot].Alive && table.Cold(slot) is not null) into.Add(new CharacterId(slot, table.Next[slot].Generation));
        }
    }

    GameRecord? ILookWorld.HeadRecord(string id) => _data?.Db.Find(id);

    void ILookWorld.SetLayers(CharacterId id, IReadOnlyList<LayerState> layers)
    {
        if (_world is { } world && !id.IsNone && world.Characters.TryResolveNext(id, out int slot) && world.Characters.Cold(slot) is { } cold)
            LookLayers.Apply(cold, layers);
    }

    void ILookWorld.ClearLayers(CharacterId id)
    {
        if (_world is { } world && !id.IsNone && world.Characters.TryResolveNext(id, out int slot) && world.Characters.Cold(slot) is { } cold)
            LookLayers.ClearChild(cold);
    }

    void ILookWorld.SetBelly(CharacterId id, LayerState belly)
    {
        if (_world is { } world && !id.IsNone && world.Characters.TryResolveNext(id, out int slot) && world.Characters.Cold(slot) is { } cold)
            LookLayers.SetBelly(cold, belly);
    }

    IReadOnlyList<(int Bulges, float Strength)> ILookWorld.LayersOf(CharacterId id) =>
        _world is { } world && !id.IsNone && world.Characters.TryResolveNext(id, out int slot) && world.Characters.Cold(slot) is { } cold
            ? LookLayers.Read(cold)
            : [];

    double? ILookWorld.SliderMinimum(string raceId, bool female, string slider)
    {
        // As the patch's HostFace.MinimumOf read it: the row of the race's editor limits whose name is the slider's.
        if (_data is not { } data || data.Db.Find(raceId) is not { Type: FcsRecordType.Race } race) return null;

        return CharacterDraft.ReadLimits(data.Db, Cok.Host.InstallRoot, race, female)?.Ranges.FirstOrDefault(r => r.Target is null && r.Name == slider) is { } row
            ? row.Min
            : null;
    }

    FcsRecord? ILookWorld.Write(CharacterId id, Action<FcsRecord> edit, LookSide side, out string? refused)
    {
        if (_world is not { } world || _data is not { } data || id.IsNone || !world.Characters.TryResolveNext(id, out int slot)
            || world.Characters.Cold(slot) is not { } cold)
        {
            refused = "the character is not in the world";
            return null;
        }

        FcsRecord? written = LookWriter.Apply(data, cold, edit, side, out refused);

        // Whoever wrote it, the record is the last one this mod wrote for a tracked child, or for a woman whose pregnancy is drawn: its
        // own write is never taken for a player's edit (design/look.md 3.4).
        if (written is null || cold.LastingId.IsNone) return written;

        long lasting = Ids.Of(cold.LastingId);
        // Not for an infant, whose record is no look of the child model's.
        if (Cok.Children.TryGetValue(lasting, out Child? child) && child.Phase != Phase.Infant) child.Model.Record = written;
        if (Cok.Women.TryGetValue(lasting, out Cycle? woman) && woman.ShapeRecord is not null) woman.ShapeRecord = written;
        return written;
    }

    string? ILookWorld.Edit(CharacterId id, Action<FcsRecord> change)
    {
        if (_world is not { } world || id.IsNone || !world.Characters.TryResolveNext(id, out int slot) || world.Characters.Cold(slot) is not { } cold)
            return "the character is not in the world";
        if (RecordOf(cold) is not { } record) return "the character has no look";

        FcsRecord copy = CharacterDraft.Copy(record);
        change(copy);

        // The engine's own command, deferred as the race command is: a recruit's edit (free, race and sex kept), allowed on any
        // character as the developer's editor window allows it.
        world.Defer(new Meitou.Simulation.Editing.EditCharacter(id, copy, cold.Name, Meitou.Simulation.Editing.EditKind.Recruit)
            { AnyCharacter = true, Tick = world.Tick + 1 });
        return null;
    }

    string? ILookWorld.Randomise(CharacterId id, int seed)
    {
        if (_world is not { } world || _data is not { } data || id.IsNone || !world.Characters.TryResolveNext(id, out int slot)
            || world.Characters.Cold(slot) is not { } cold)
            return "the character is not in the world";
        if (cold.Appearance is not { Animal: null } look || RecordOf(cold) is not { } record) return "the character has no look";

        // A look read from a body file need not name its sex, and the engine refuses an edit that seems to change it.
        FcsRecord copy = CharacterDraft.Copy(record);
        if (look.Female) copy.Bools.TryAdd("sex female", true);
        var draft = new CharacterDraft(data.Db, Cok.Host.InstallRoot, copy, cold.Name, look.Race);
        draft.Randomise(null, seed);

        // Called and not deferred, because the command tells whether the record changed. The kind is a recruit's edit as above:
        // creation is closed once the game runs, and the engine remakes the look in the same way for every kind.
        Meitou.Simulation.Editing.CharacterEditing.Apply(world, data,
            new Meitou.Simulation.Editing.EditCharacter(id, draft.Record, cold.Name, Meitou.Simulation.Editing.EditKind.Recruit)
                { AnyCharacter = true, Tick = world.Tick });
        return null;
    }

    string? ILookWorld.HideSlot(CharacterId id, string section, bool hide)
    {
        if (_world is not { } world || id.IsNone || !world.Characters.TryResolveNext(id, out _)) return "the character is not in the world";
        if (!Meitou.Simulation.Items.InventoryCommands.IsHideableSlot(section)) return $"'{section}' is no slot that can be hidden (head, armour, shirt, legs, boots, belt, backpack_attach)";

        // The engine's own command, deferred as the race command is; seat 0 is the host's player.
        world.Defer(new Meitou.Simulation.Items.SetSlotHidden(id, section, hide) { Tick = world.Tick + 1 });
        return null;
    }

    HatHair? ILookWorld.HatHairOf(CharacterId id)
    {
        if (_world is not { } world || id.IsNone || !world.Characters.TryResolveNext(id, out int slot) || world.Characters.Cold(slot) is not { } cold)
            return null;

        CharacterAppearance? shown = cold.Appearance, own = cold.OwnAppearance;
        return new HatHair(cold.HeadgearHair, shown?.HeadgearHair ?? HeadgearHairMode.Default, shown?.Hair is not null, own?.HeadgearHair, own?.Hair is not null);
    }

    string? ILookWorld.ChooseHatHair(CharacterId id, HeadgearHairMode choice)
    {
        if (_world is not { } world || id.IsNone || !world.Characters.TryResolveNext(id, out _)) return "the character is not in the world";

        // As HideSlot above.
        world.Defer(new Meitou.Simulation.Items.SetHeadgearHair(id, choice) { Tick = world.Tick + 1 });
        return null;
    }

    (int State, string? Owner, double? Since)? IGrowthWorld.Slave(CharacterId id)
    {
        if (_world is not { } world || !world.Characters.TryResolveNext(id, out int slot) || world.Characters.Cold(slot) is not { } cold) return null;

        CharacterId owner = cold.SlaveOwnerCharacter;
        string? name = !owner.IsNone && world.Characters.TryResolveNext(owner, out int ownerSlot) ? world.Characters.Cold(ownerSlot)?.Name : null;
        return (cold.SlaveState, name, cold.SlaveState == 0 ? null : cold.SlaveSince);
    }

    bool IGrowthWorld.SetSlave(CharacterId id, int state, CharacterId owner)
    {
        if (_world is not { } world || !world.Characters.TryResolveNext(id, out int slot) || world.Characters.Cold(slot) is not { } cold) return false;

        cold.SlaveState = (byte)state;
        if (owner.IsNone) return true;

        // The engine's own call for a mod (docs/modding.md, "Slave owners"), and the hour as its lay-low rule stamps it.
        Meitou.Simulation.Locks.FixtureRegistry.SetSlaveOwner(world, cold, owner);
        cold.SlaveSince = world.GameHours;
        return true;
    }

    // ---- cok-limb: one body part changed by the engine's own means (design/tests.md 3.4) ----

    private static HealthPart? PartAt(World world, CharacterId id, int part) =>
        world.Characters.TryResolveNext(id, out int slot) && world.Characters.Cold(slot)?.Medical is { } medical && (uint)part < (uint)medical.Parts.Count
            ? medical.Parts[part]
            : null;

    string? IGrowthWorld.WoundPart(CharacterId id, int part, double damage)
    {
        if (_world is not { } world || PartAt(world, id, part) is not { } target) return "no such body part";
        if (target.Limb == LimbState.Stump) return "the part is a stump";

        // The engine's own debug cut, deferred as the race command is: it is applied in the inputs of the next tick, with what a
        // blow's events do (a knock-out, a limb cut off). It names the part by the id of its record.
        world.Defer(new DebugDamage([id], (float)damage, target.Template.StringId) { Tick = world.Tick + 1 });
        return null;
    }

    string? IGrowthWorld.CutLimb(CharacterId id, int part)
    {
        if (_world is not { } world || _data is not { } data || PartAt(world, id, part) is not { } target) return "no such body part";
        if (target.Template.LimbSlot < 0) return "not an arm or a leg";

        // Choice: a treated stump, with no blood lost, no limb dropped and no experience given, so that nothing moves while a
        // scenario measures. The engine's own cut-off (LimbSurgery.Amputate) takes these as its options.
        var how = new LimbAmputation { TreatedStump = true, BloodLoss = 0, Bleeding = 0, DropLimb = false, Experience = false };
        return LimbSurgery.Amputate(world, data, id, target.Template.LimbSlot, how) ? null : "the engine did not cut it off (a stump or a prosthetic already?)";
    }

    string? IGrowthWorld.FitLimb(CharacterId id, int part, string item)
    {
        if (_world is not { } world || _data is not { } data || PartAt(world, id, part) is not { } target) return "no such body part";
        if (target.Template.LimbSlot < 0) return "not an arm or a leg";

        // The refusal names the prosthetics the data has for this limb, so that a scenario's writer finds an id.
        if (data.Items.Limb(item) is not { } limb || limb.LimbSlot != target.Template.LimbSlot)
        {
            IEnumerable<string> fitting = data.Db.OfTypeInGameOrder(FcsRecordType.LimbReplacement)
                .Where(record => data.Items.Limb(record.StringId)?.LimbSlot == target.Template.LimbSlot).Take(8).Select(record => $"{record.StringId} '{record.Name}'");
            return $"'{item}' is no prosthetic for this part (for it: {string.Join(", ", fitting)})";
        }
        if (data.Items.Create(item) is not { } made) return $"'{item}' could not be made";

        return LimbSurgery.Fit(world, data, id, made) ? null : "the engine did not fit it (the part has to be a stump, and the character needs an inventory)";
    }

    /// <summary>
    /// <see cref="ChildrenApi"/>'s answer for a character of this system's world: nobody, and no answer, before the world is ready. The first
    /// question is logged, so that a log shows that another mod asks.
    /// </summary>
    internal (bool Child, double? AgeYears) ChildAnswer(CharacterId who)
    {
        if (who.IsNone || Cok.Growth.Engine?.Body(who) is not { } body) return default;

        if (!_childAsked)
        {
            _childAsked = true;
            Cok.Log("api: another mod asked whether a character is a child");
        }

        return Cok.ChildAnswer(body.Lasting, body.RaceId);
    }

    private bool _childAsked;

    /// <summary><see cref="ChildrenApi.IsPregnant"/>'s answer for a character of this system's world: no, before the world is ready.</summary>
    internal bool PregnantAnswer(CharacterId who)
    {
        if (who.IsNone || Cok.Growth.Engine?.Body(who) is not { Lasting: long lasting }) return false;

        if (!_pregnantAsked)
        {
            _pregnantAsked = true;
            Cok.Log("api: another mod asked whether a woman is pregnant");
        }

        return Cok.Women.TryGetValue(lasting, out Cycle? woman) && woman.Pregnancy is not null;
    }

    private bool _pregnantAsked;

    /// <summary>For <c>cok-is-child</c>: the public members found by name and called as a mod without a reference to this one calls them, so
    /// that a renamed member or a changed signature fails a scenario here and not in somebody else's mod.</summary>
    (bool Child, double? AgeYears)? ICommandWorld.AskAsAnotherMod(CharacterId id)
    {
        if (_world is not { } world) return null;

        Type api = typeof(CokSystem).Assembly.GetType("MeitouChildrenOfKenshi.ChildrenApi", throwOnError: true)!;
        object?[] arguments = [world, id];
        bool child = (bool)api.GetMethod("IsChild", [typeof(World), typeof(CharacterId)])!.Invoke(null, arguments)!;
        double? age = (double?)api.GetMethod("ChildAgeYears", [typeof(World), typeof(CharacterId)])!.Invoke(null, arguments);
        return (child, age);
    }

    // ---- what the world object asks of the engine's world ----

    private static long? Lasting(World world, CharacterId id)
    {
        CharacterTable table = world.Characters;
        if (id.Slot < 0 || id.Slot >= table.HighWater || table.Cold(id.Slot) is not { } cold || cold.LastingId.IsNone) return null;

        return Ids.Of(cold.LastingId);
    }

    private static bool IsPlayers(World world, CharacterId id)
    {
        CharacterTable table = world.Characters;
        return id.Slot >= 0 && id.Slot < table.HighWater && table.Cold(id.Slot) is { IsPlayer: true };
    }

    private bool InWorld(long lasting) => _world is { } world && !world.LastingIds.Find(Ids.To(lasting)).IsNone;

    /// <summary>A body that is in the world and dead. The engine reports no death for one that was dead when the world was loaded.</summary>
    private bool DeadBody(long lasting)
    {
        if (_world is not { } world) return false;

        CharacterId id = world.LastingIds.Find(Ids.To(lasting));
        return !id.IsNone && world.Characters.Cold(id.Slot)?.Medical?.Dead == true;
    }

    /// <summary>
    /// The lasting ids of the resident characters of a player's faction: a slot that holds a character (<c>Alive</c> says that, not
    /// that the character lives) whose <c>IsPlayer</c> is true. Called inside a tick's serial phase, where <c>Next</c> is the
    /// current state and ids may be given.
    /// </summary>
    private static IReadOnlyList<long> Residents(World world)
    {
        CharacterTable table = world.Characters;
        var ids = new List<long>();
        for (int slot = 0; slot < table.HighWater; slot++)
        {
            if (!table.Next[slot].Alive || table.Cold(slot) is not { IsPlayer: true }) continue;

            ids.Add(Ids.Of(world.LastingIds.GetOrGive(new CharacterId(slot, table.Next[slot].Generation))));
        }

        return ids;
    }
}
