namespace RollCall.Core;

public enum LookupStatus
{
    Pending,
    Found,

    /// <summary>The search answered, but without this player: offline, hidden, or outside the search's reach.</summary>
    NotFound,

    /// <summary>The friend list or the free company list shows them offline.</summary>
    Offline,

    /// <summary>The search itself did not answer or was refused.</summary>
    Failed,
}

/// <summary>What the game says about one player right now.</summary>
public sealed record PlayerInfo(string Name, string HomeWorld, string CurrentWorld, string Zone, string Job, string FcTag, byte JobId = 0, bool Online = true, bool InDuty = false);

/// <summary>Where a free company's house stands. Wards are per world, so the world is part of the address.</summary>
public sealed record FcHouse(string World, string District, int Ward, int Plot, string Size)
{
    public string Neighbourhood => World.Length > 0 ? $"{District}, Ward {Ward} · {World}" : $"{District}, Ward {Ward}";

    public override string ToString() => $"{District}, Ward {Ward}, Plot {Plot}";
}

public sealed record FreeCompany(string Id, string Name, string Tag, FcHouse? House);

public enum CompanyLookup
{
    Pending,
    Done,
    Failed,
}

/// <summary>One row of the roster.</summary>
public sealed class Player(string name, string homeWorld = "")
{
    private FreeCompany? listed;

    public string Name { get; } = name;
    public string HomeWorld { get; private set; } = homeWorld;

    /// <summary>
    /// The company the Lodestone lists. Dropped when the game shows another tag: the Lodestone lags behind,
    /// and the old company's house would be wrong. An empty tag proves nothing, the game can leave it out.
    /// </summary>
    public FreeCompany? Company =>
        listed != null && (FcTag.Length == 0 || listed.Tag.Length == 0 || listed.Tag == FcTag) ? listed : null;

    public CompanyLookup CompanyLookup { get; private set; }

    public string CurrentWorld { get; private set; } = "";
    public string Zone { get; private set; } = "";
    public string Job { get; private set; } = "";
    public byte JobId { get; private set; }
    public string FcTag { get; private set; } = "";
    public LookupStatus Status { get; private set; }
    public bool InDuty { get; private set; }
    public DateTime? CheckedAt { get; private set; }

    public bool Matches(string otherName, string otherWorld) =>
        Name.Equals(otherName, StringComparison.OrdinalIgnoreCase)
        && (HomeWorld.Length == 0 || otherWorld.Length == 0 || HomeWorld.Equals(otherWorld, StringComparison.OrdinalIgnoreCase));

    public void Apply(PlayerInfo info, DateTime now)
    {
        if (info.HomeWorld.Length > 0)
            HomeWorld = info.HomeWorld;
        CurrentWorld = info.CurrentWorld;
        Zone = info.Zone;
        Job = info.Job;
        JobId = info.JobId;
        FcTag = info.FcTag;
        InDuty = info.InDuty;
        Status = LookupStatus.Found;
        CheckedAt = now;
    }

    public void SetCompany(FreeCompany? company)
    {
        listed = company;
        CompanyLookup = CompanyLookup.Done;
    }

    public void CompanyFailed() => CompanyLookup = CompanyLookup.Failed;

    /// <summary>Old details are dropped, so the table never shows a stale zone as current.</summary>
    public void Reset(LookupStatus status, DateTime? now = null)
    {
        CurrentWorld = Zone = Job = FcTag = "";
        JobId = 0;
        InDuty = false;
        Status = status;
        CheckedAt = now;
    }
}

/// <summary>The players being looked at. Lives in memory only.</summary>
public sealed class Roster
{
    private readonly List<Player> players = [];

    public IReadOnlyList<Player> Players => players;

    /// <summary>Adds a player, or returns the row that already stands for them.</summary>
    public Player Add(string name, string homeWorld = "")
    {
        var existing = players.FirstOrDefault(p => p.Matches(name, homeWorld));
        if (existing != null)
            return existing;

        var player = new Player(name, homeWorld);
        players.Add(player);
        return player;
    }

    public void Remove(Player player) => players.Remove(player);

    public void Clear() => players.Clear();
}
