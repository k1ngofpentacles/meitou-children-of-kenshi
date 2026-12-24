using Meitou.Simulation;

namespace MeitouChildrenOfKenshi;

/// <summary>
/// One transfer of a family member to a faction that was asked for and is not finished (design/content.md 2.1). It holds no stage on
/// purpose: each step looks at what the character is now and does the next thing, so a save taken in the middle goes on correctly.
/// </summary>
public sealed class HandOver
{
    /// <summary>The lasting id of the family member.</summary>
    public long Who { get; set; }

    /// <summary>The string id of the family member's template.</summary>
    public string RecordId { get; set; } = "";

    /// <summary>The lasting id of the recruiter; 0 when unknown.</summary>
    public long Recruiter { get; set; }

    public string FactionId { get; set; } = "";

    /// <summary><c>Clock.Day</c> when it was asked for.</summary>
    public double AskedDay { get; set; }

    /// <summary>Not saved: the tick the last dismiss command was sent for; -1 for none, which is also what a load leaves. It decides
    /// whether a command is sent, so it is in the state hash at each call (<see cref="QuestState.AddTo"/>).</summary>
    public long LastCommandTick { get; set; } = -1;

    /// <summary>Bytes of this record that a newer build wrote after the fields this build knows. Written back after them.</summary>
    public byte[] Tail { get; set; } = [];
}

/// <summary>One finished transfer (design/content.md 2.1).</summary>
public sealed class HandOverDone
{
    public long Who { get; set; }

    public string RecordId { get; set; } = "";

    public string FactionId { get; set; } = "";

    /// <summary><c>Clock.Day</c> when it was finished.</summary>
    public double Day { get; set; }

    public bool InRecruiterSquad { get; set; }

    public byte[] Tail { get; set; } = [];
}

/// <summary>
/// What the quest's hand-over keeps (design/content.md 2.1): <c>CokWorld.Quest</c>, saved in the section <c>quest</c> of the save
/// stream (design/state.md 2.2), which <see cref="StateWriter"/> and <see cref="StateReader"/> lay out. Whoever changes a saved
/// field raises the world's <c>Revision</c> (<c>CokWorld.Touch</c>), as for every table; the fields that are not saved need no such
/// call.
/// While the mod is suspended it is not written, and it is the one part of the state a rule goes on with: it is empty then when the
/// data could not be read, and as read when <c>Ready</c> failed after a good read. <c>cok-state restart</c> keeps it as it stands.
/// </summary>
public sealed class QuestState
{
    // Not saved: the "first" log lines this world has written already. It steers no rule, so the state hash leaves it out.
    private readonly HashSet<string> _first = new(StringComparer.Ordinal);

    /// <summary>The lasting id of the recruiter who last said a take-in line; 0 for none.</summary>
    public long TakeInRecruiter { get; set; }

    /// <summary><c>Clock.Day</c> when that was said.</summary>
    public double TakeInDay { get; set; }

    /// <summary>Transfers asked for and not finished, in the order asked. The order is saved as it stands.</summary>
    public List<HandOver> Pending { get; } = [];

    /// <summary>Finished transfers, in the order they were finished.</summary>
    public List<HandOverDone> Done { get; } = [];

    // ---- not saved: the notice about a family member who leads the squad (design/content.md 4.7) ----

    /// <summary>Not saved: the lasting id of the character a take-in line was just said to; 0 for none.</summary>
    public long AskedOf { get; set; }

    /// <summary>Not saved: the lasting id of the leader the last notice named; 0 for none.</summary>
    public long HintLeader { get; set; }

    /// <summary>Not saved: <c>Clock.Day</c> of that notice.</summary>
    public double HintDay { get; set; }

    /// <summary>Whether a "first" log line of this name is still to be written in this world: true once for each name.
    /// Choice: design/content.md 2.1 names "the set of "first" log lines already written" among what is not saved, and says
    /// neither how the hand-over reaches it nor how long it lives. Here the set is private to the quest, asked and filled in this
    /// one call, once for each name and world; and it stays across <c>cok-state restart</c> with the quest, which that command
    /// keeps as it stands, so a first line is not written again after one. The other way: the restart empties the set, and each
    /// first line is written once more after it.</summary>
    public bool First(string name) => _first.Add(name);

    /// <summary>
    /// The area's part of the state hash, added at each call (design/state.md 2.3): the fields that decide whether a dismiss command
    /// or a notice is sent and are not in the saved bytes.
    /// </summary>
    /// <param name="saved">Add the saved fields too. For a suspended world: the content step goes on with them there, and the bytes
    /// that are hashed then are the ones that were read, which do not hold what it changes.</param>
    public void AddTo(ref StateHasher hasher, bool saved)
    {
        hasher.Add(AskedOf);
        hasher.Add(HintLeader);
        hasher.Add(HintDay);
        hasher.Add(Pending.Count);
        foreach (HandOver asked in Pending) hasher.Add(asked.LastCommandTick);
        if (!saved) return;

        hasher.Add(TakeInRecruiter);
        hasher.Add(TakeInDay);
        foreach (HandOver asked in Pending)
        {
            hasher.Add(asked.Who);
            hasher.Add(Rng.StableHash(asked.RecordId));
            hasher.Add(asked.Recruiter);
            hasher.Add(Rng.StableHash(asked.FactionId));
            hasher.Add(asked.AskedDay);
        }

        hasher.Add(Done.Count);
        foreach (HandOverDone done in Done)
        {
            hasher.Add(done.Who);
            hasher.Add(Rng.StableHash(done.RecordId));
            hasher.Add(Rng.StableHash(done.FactionId));
            hasher.Add(done.Day);
            hasher.Add(done.InRecruiterSquad);
        }
    }

    /// <summary>
    /// A world import gave characters other lasting ids: the quest is kept and "its ids are replaced like the others"
    /// (design/state.md 4.3, steps 5 and 6). Every id is asked once, by its old value, so the replacement is simultaneous.
    /// Choice: an id that now means someone else (its old owner did not come along) is 0 where 0 has a meaning, for the two
    /// recruiters; an entry whose own character has such an id is dropped, as a table's entry under such a key is. The design
    /// names that case for a person and for a kept look only.
    /// </summary>
    /// <param name="key">The id a character of the old world has now; null when its old id now means someone else.</param>
    internal void Replace(Func<long, long?> key)
    {
        // 0 is "none" and never a character's id.
        long Now(long old) => old == 0 ? 0 : key(old) ?? 0;

        TakeInRecruiter = Now(TakeInRecruiter);
        Pending.RemoveAll(asked => key(asked.Who) is null);
        foreach (HandOver asked in Pending) (asked.Who, asked.Recruiter) = (key(asked.Who)!.Value, Now(asked.Recruiter));
        Done.RemoveAll(done => key(done.Who) is null);
        foreach (HandOverDone done in Done) done.Who = key(done.Who)!.Value;
    }
}
