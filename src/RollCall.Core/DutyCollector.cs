namespace RollCall.Core;

/// <summary>The duty the player is in and everyone the game shows there.</summary>
public sealed record DutySnapshot(string Name, List<PlayerInfo> Players);

/// <summary>Collects the people met in a duty. Their details come from the game itself, so no search is needed.</summary>
public sealed class DutyCollector(Roster roster)
{
    private readonly HashSet<string> seen = new(StringComparer.OrdinalIgnoreCase);

    public DutySnapshot? Current { get; private set; }

    /// <summary>
    /// Takes the latest state. With <paramref name="add"/>, new people join the roster and are returned.
    /// Each is added once per duty, so a row the user removes stays removed.
    /// </summary>
    public List<Player> Update(DutySnapshot? snapshot, bool add, DateTime now)
    {
        Current = snapshot;
        var added = new List<Player>();
        if (snapshot == null)
        {
            seen.Clear();
            return added;
        }

        if (!add)
            return added;
        foreach (var info in snapshot.Players)
        {
            if (seen.Add($"{info.Name}@{info.HomeWorld}"))
            {
                added.Add(Put(info, now));
                continue;
            }

            // The party list knows no company tag. It follows once the character itself is in view.
            var known = roster.Players.FirstOrDefault(p => p.Matches(info.Name, info.HomeWorld));
            if (known is { Status: LookupStatus.Found, FcTag: "" } && info.FcTag.Length > 0)
                known.Apply(info, now);
        }

        return added;
    }

    /// <summary>Adds everyone in the duty now, removed rows included.</summary>
    public List<Player> AddAll(DateTime now)
    {
        var players = Current?.Players ?? [];
        foreach (var info in players)
            seen.Add($"{info.Name}@{info.HomeWorld}");
        return players.Select(info => Put(info, now)).ToList();
    }

    private Player Put(PlayerInfo info, DateTime now)
    {
        var player = roster.Add(info.Name, info.HomeWorld);
        player.Apply(info, now);
        return player;
    }
}
