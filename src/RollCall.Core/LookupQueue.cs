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

    /// <summary>The player's own character: always online, which makes it the best way to try the search out.</summary>
    string OwnName { get; }

    /// <summary>How many sets of neutral filters there are to try, the widest first.</summary>
    int FilterSets { get; }

    /// <param name="text">A first or last name in the form <see cref="SearchText"/> gives it.</param>
    bool Start(string text, int filterSet);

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
public sealed class LookupQueue(Roster roster, IPlayerSearch search, ContactBook? contacts = null)
{
    public static readonly TimeSpan Timeout = TimeSpan.FromSeconds(8);
    public const int MaxFailuresInARow = 3;
    private const int MaxSlowdown = 8;
    private const int SearchesToSpeedUp = 5;

    private readonly LinkedList<Player> queue = new();
    private Player? current;
    private string? freeSearch;
    private bool active;
    private bool checking;
    private int filterSet;
    private string checkedFor = "";
    private bool unsure;
    private DateTime startedAt;
    private DateTime nextAt;
    private int failures;
    private int slowdown = 1;
    private int streak;
    private Player? retried;
    private Player? byFirstName;
    private bool askContacts;

    public TimeSpan Delay { get; set; } = TimeSpan.FromSeconds(2);
    public TimeSpan CurrentDelay => Delay * slowdown;
    public bool IsSlowed => slowdown > 1;

    /// <summary>True while the search is being tried out on the player's own character.</summary>
    public bool IsChecking => checking;

    /// <summary>True while the friend list and the free company list are being loaded.</summary>
    public bool IsReadingContacts => contacts is { IsLoading: true };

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
        {
            Total = 0;
            // Unsure last time, for example inside a duty: check again.
            if (unsure)
                checkedFor = "";
            unsure = false;
        }

        var added = players.Where(p => p != current && !queue.Contains(p)).ToList();
        foreach (var player in added)
        {
            player.Reset(LookupStatus.Pending);
            queue.AddLast(player);
        }

        Total += added.Count;
        askContacts |= added.Count > 0;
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
        checking = false;
        askContacts = false;
        contacts?.Cancel();
        current = null;
        Message = message;
    }

    public void Tick(DateTime now)
    {
        if (active)
            Continue(now);
        else if (askContacts && queue.Count > 0 && contacts != null)
            AskContacts(now);
        else if (now >= nextAt && (freeSearch != null || queue.Count > 0) && search.IsReady)
            Begin(now);
    }

    /// <summary>Settles everyone the friend and free company lists know, so that only the others need a search.</summary>
    private void AskContacts(DateTime now)
    {
        if (!search.IsReady || !contacts!.Prepare(now))
            return;
        askContacts = false;
        foreach (var player in queue.ToList())
        {
            if (contacts.Find(player) is not { } info)
                continue;
            queue.Remove(player);
            if (info.Online)
                Apply(player, info, now);
            else
                player.Reset(LookupStatus.Offline, now);
        }
    }

    private void Begin(DateTime now)
    {
        string text;
        if (search.OwnName.Length > 0 && checkedFor != search.OwnName)
        {
            if (!checking)
                filterSet = 0;
            checking = true;
            text = SearchText.Best(search.OwnName);
        }
        else if (freeSearch != null)
        {
            text = SearchText.Best(freeSearch);
        }
        else
        {
            current = queue.First!.Value;
            queue.RemoveFirst();
            text = current == byFirstName ? SearchText.FirstName(current.Name) : SearchText.Best(current.Name);
        }

        startedAt = now;
        active = true;
        if (!search.Start(text, filterSet))
            Fail(now);
    }

    private void Continue(DateTime now)
    {
        var state = search.Poll(now);
        if (checking && state != SearchState.Interrupted)
        {
            Check(state, now);
            return;
        }

        switch (state)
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

    /// <summary>
    /// Nobody documents which filter values the server takes as "no limit", and an update can change them.
    /// So the first search of a session looks for the player's own last name, and the filters that find anyone are kept.
    /// </summary>
    private void Check(SearchState state, DateTime now)
    {
        if (state == SearchState.Waiting && now - startedAt <= Timeout)
            return;
        if (state != SearchState.Done)
        {
            // Turned down or unanswered: that says nothing about the filters, so the same ones are tried again.
            search.Release();
            active = false;
            slowdown = Math.Min(slowdown * 2, MaxSlowdown);
            streak = 0;
            nextAt = now + CurrentDelay + (state == SearchState.Waiting ? Timeout : TimeSpan.Zero);
            if (++failures >= MaxFailuresInARow)
                Stop("The game is not answering searches right now. Try again in a few minutes.");
            return;
        }

        failures = 0;
        var found = search.Read().Count > 0;
        search.Release();
        active = false;
        nextAt = startedAt + CurrentDelay;
        if (found)
        {
            checking = false;
            checkedFor = search.OwnName;
        }
        else if (++filterSet >= search.FilterSets)
        {
            // The game may simply leave the player out. Go on, trying every filter on the others instead.
            checking = false;
            checkedFor = search.OwnName;
            unsure = true;
            filterSet = 0;
        }
    }

    private void Accept(List<PlayerInfo> results, DateTime now)
    {
        if (results.Count > 0)
            unsure = false;
        if (current == null)
        {
            // With a full name, only the last name was sent.
            var wanted = freeSearch ?? "";
            if (SearchText.LastName(wanted).Length > 0)
                results = results.Where(r => r.Name.StartsWith(SearchText.FirstName(wanted), StringComparison.OrdinalIgnoreCase)).ToList();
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
            if (results.Count >= SearchProgress.MaxResults && byFirstName != current && SearchText.LastName(current.Name).Length > 0)
            {
                // The game stops at 200 people, and this one may be past that. The first name may be rarer.
                byFirstName = current;
                queue.AddFirst(current);
                return;
            }

            if (unsure && ++filterSet < search.FilterSets)
            {
                queue.AddFirst(current);
                return;
            }

            if (unsure)
            {
                filterSet = 0;
                Message = "The game's search could not find you either, so \"Not found\" may be wrong. It may not work inside a duty.";
            }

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
