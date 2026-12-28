namespace RollCall.Core;

/// <summary>The player's friends and free company members, as the game's own lists show them.</summary>
public interface IContactLists
{
    /// <summary>Asks the game to load the lists anew.</summary>
    void RequestContacts();

    /// <summary>True once every requested list has arrived.</summary>
    bool ContactsArrived { get; }

    /// <summary>Everyone in the lists that have arrived, offline people included.</summary>
    List<PlayerInfo> ReadContacts();
}

/// <summary>
/// Keeps those lists fresh. They know who is online in a duty or on another world, where the player search may not reach,
/// and one request covers everybody.
/// </summary>
public sealed class ContactBook(IContactLists lists)
{
    private static readonly TimeSpan MaxAge = TimeSpan.FromSeconds(30);
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(6);

    private ILookup<string, PlayerInfo> people = Array.Empty<PlayerInfo>().ToLookup(p => p.Name);
    private DateTime? loadedAt;
    private DateTime? requestedAt;

    public bool IsLoading => requestedAt != null;

    /// <summary>Returns true when the lists can be used. Until then, call again.</summary>
    public bool Prepare(DateTime now)
    {
        if (requestedAt is { } since)
        {
            if (!lists.ContactsArrived && now - since < Timeout)
                return false;
            // After the timeout, whatever did arrive still counts.
            people = lists.ReadContacts().ToLookup(p => p.Name, StringComparer.OrdinalIgnoreCase);
            requestedAt = null;
            loadedAt = now;
            return true;
        }

        if (now - loadedAt < MaxAge)
            return true;
        lists.RequestContacts();
        requestedAt = now;
        return false;
    }

    public PlayerInfo? Find(Player player)
    {
        var matches = people[player.Name].Where(p => player.Matches(p.Name, p.HomeWorld)).ToList();
        // A friend can also be in the free company: the list that sees them online is right.
        return matches.Find(p => p.Online) ?? matches.FirstOrDefault();
    }

    public void Cancel() => requestedAt = null;
}
