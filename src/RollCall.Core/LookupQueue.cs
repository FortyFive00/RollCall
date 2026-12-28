namespace RollCall.Core;

public enum SearchState
{
    Waiting,
    Done,
    Refused,

    /// <summary>Another search, such as the player's own, took the place of ours.</summary>
    Interrupted,
}

/// <summary>The game's player search. One search at a time.</summary>
public interface IPlayerSearch
{
    /// <summary>False while the game cannot search, for example on a loading screen.</summary>
    bool IsReady { get; }

    bool Start(string name);

    SearchState Poll(DateTime now);

    /// <summary>Results of the finished search.</summary>
    List<PlayerInfo> Read();

    /// <summary>Stops waiting and gives the search back to the game.</summary>
    void Release();
}

/// <summary>
/// Tells when the game's paged results are complete. The server first sends the number of matches
/// (negative: refused), then the game fetches them ten at a time.
/// </summary>
public sealed class SearchProgress
{
    public const int NoAnswer = int.MinValue;
    public const int MaxResults = 200;
    private static readonly TimeSpan Settle = TimeSpan.FromSeconds(2);

    private int lastEntries;
    private DateTime? lastChange;

    public SearchState Update(int matches, int entries, DateTime now)
    {
        if (matches == NoAnswer)
            return SearchState.Waiting;
        if (matches < 0)
            return SearchState.Refused;
        if (entries >= Math.Min(matches, MaxResults))
            return SearchState.Done;

        if (entries != lastEntries || lastChange == null)
        {
            lastEntries = entries;
            lastChange = now;
        }

        // Someone can log out between the count and the pages, so the total may never be reached.
        return entries > 0 && now - lastChange >= Settle ? SearchState.Done : SearchState.Waiting;
    }
}

/// <summary>
/// Looks players up one after the other. The pause runs from one start to the next, so a slow answer costs no extra time.
/// It doubles whenever the game turns a search down and shrinks back once searches go through again.
/// </summary>
public sealed class LookupQueue(Roster roster, IPlayerSearch search)
{
    public static readonly TimeSpan Timeout = TimeSpan.FromSeconds(8);
    public const int MaxFailuresInARow = 3;
    private const int MaxSlowdown = 8;
    private const int SearchesToSpeedUp = 5;

    private readonly LinkedList<Player> queue = new();
    private Player? current;
    private string? freeSearch;
    private bool active;
    private DateTime startedAt;
    private DateTime nextAt;
    private int failures;
    private int slowdown = 1;
    private int streak;
    private Player? retried;

    public TimeSpan Delay { get; set; } = TimeSpan.FromSeconds(2);
    public TimeSpan CurrentDelay => Delay * slowdown;
    public bool IsSlowed => slowdown > 1;
    public int Total { get; private set; }

    /// <summary>Raised for every player whose details just arrived.</summary>
    public event Action<Player>? Found;

    public bool IsRunning => active || queue.Count > 0 || freeSearch != null;
    public int Remaining => queue.Count + (current != null ? 1 : 0);
    public Player? Current => current;
    public string Message { get; private set; } = "";

    public void Enqueue(IEnumerable<Player> players)
    {
        if (!IsRunning)
            Total = 0;
        var added = players.Where(p => p != current && !queue.Contains(p)).ToList();
        foreach (var player in added)
        {
            player.Reset(LookupStatus.Pending);
            queue.AddLast(player);
        }

        Total += added.Count;
        failures = 0;
        Message = "";
    }

    /// <summary>One search whose results all join the roster.</summary>
    public void SearchFor(string text)
    {
        freeSearch = text.Trim();
        failures = 0;
        Message = "";
    }

    public void Stop(string message = "")
    {
        queue.Clear();
        freeSearch = null;
        if (active)
            search.Release();
        active = false;
        current = null;
        Message = message;
    }

    public void Tick(DateTime now)
    {
        if (active)
            Continue(now);
        else if (now >= nextAt && (freeSearch != null || queue.Count > 0) && search.IsReady)
            Begin(now);
    }

    private void Begin(DateTime now)
    {
        string text;
        if (freeSearch != null)
        {
            text = freeSearch;
        }
        else
        {
            current = queue.First!.Value;
            queue.RemoveFirst();
            text = current.Name;
        }

        startedAt = now;
        active = true;
        if (!search.Start(text))
            Fail(now);
    }

    private void Continue(DateTime now)
    {
        switch (search.Poll(now))
        {
            case SearchState.Done:
                var results = search.Read();
                Accept(results, now);
                failures = 0;
                if (++streak >= SearchesToSpeedUp && slowdown > 1)
                {
                    slowdown /= 2;
                    streak = 0;
                }

                Finish(startedAt + CurrentDelay);
                break;
            case SearchState.Refused:
                Fail(now);
                break;
            case SearchState.Interrupted:
                if (current != null)
                    queue.AddFirst(current);
                search.Release();
                active = false;
                current = null;
                nextAt = now + CurrentDelay;
                break;
            case SearchState.Waiting when now - startedAt > Timeout:
                // A late answer must not be taken for the next player's, hence the longer pause.
                Fail(now, Timeout);
                break;
        }
    }

    private void Accept(List<PlayerInfo> results, DateTime now)
    {
        if (current == null)
        {
            foreach (var info in results)
                Apply(roster.Add(info.Name, info.HomeWorld), info, now);
            Message = results.Count switch
            {
                0 => "Nobody found.",
                >= SearchProgress.MaxResults => $"{results.Count} players found. The game stops there, so there may be more.",
                _ => $"{results.Count} players found.",
            };
            return;
        }

        var matches = results.Where(r => current.Matches(r.Name, r.HomeWorld)).ToList();
        if (matches.Count == 0)
        {
            current.Reset(LookupStatus.NotFound, now);
            return;
        }

        Apply(current, matches[0], now);
        // Without a world the name can belong to several people: each gets a row.
        foreach (var info in matches.Skip(1))
            Apply(roster.Add(info.Name, info.HomeWorld), info, now);
    }

    private void Apply(Player player, PlayerInfo info, DateTime now)
    {
        player.Apply(info, now);
        Found?.Invoke(player);
    }

    private void Fail(DateTime now, TimeSpan extra = default)
    {
        var player = current;
        slowdown = Math.Min(slowdown * 2, MaxSlowdown);
        streak = 0;
        Finish(now + CurrentDelay + extra);
        if (player == null)
        {
            Message = "The search did not go through. Try again in a moment.";
            return;
        }

        // One more try, unless this is already it.
        failures++;
        if (player == retried || failures >= MaxFailuresInARow)
        {
            player.Reset(LookupStatus.Failed, now);
            retried = null;
            if (failures >= MaxFailuresInARow)
                Stop("Stopped: the game did not answer several searches in a row. Try again in a few minutes.");
            return;
        }

        retried = player;
        queue.AddFirst(player);
    }

    private void Finish(DateTime next)
    {
        search.Release();
        if (current == null)
            freeSearch = null;
        current = null;
        active = false;
        nextAt = next;
    }
}
