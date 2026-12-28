namespace RollCall.Core;

/// <summary>
/// Finds each player's free company and its house on the Lodestone, which also knows offline players.
/// Runs beside the in-game searches. Each company page is read once.
/// </summary>
/// <param name="fetch">Gets a Lodestone page by its path; spacing requests out is its job.</param>
/// <param name="post">Runs an action on the thread that owns the players.</param>
public sealed class CompanyFinder(Func<string, CancellationToken, Task<string>> fetch, Action<Action> post)
{
    private const int MaxFailuresInARow = 3;

    private readonly Lock gate = new();
    private readonly Queue<Player> queue = new();
    private readonly Dictionary<string, FreeCompany> known = [];
    private CancellationTokenSource? running;
    private bool busy;

    public string Message { get; private set; } = "";
    public Task Completion { get; private set; } = Task.CompletedTask;

    public int Remaining
    {
        get
        {
            lock (gate)
                return queue.Count + (busy ? 1 : 0);
        }
    }

    /// <summary>Players without a known world are skipped: a name alone could be anyone.</summary>
    public void Enqueue(IEnumerable<Player> players)
    {
        lock (gate)
        {
            foreach (var player in players)
            {
                if (player.CompanyLookup != CompanyLookup.Done && player.HomeWorld.Length > 0 && !queue.Contains(player))
                    queue.Enqueue(player);
            }

            if (queue.Count == 0 || running != null)
                return;
            Message = "";
            running = new CancellationTokenSource();
            var token = running.Token;
            Completion = Task.Run(() => RunAsync(token), token);
        }
    }

    public void Stop()
    {
        lock (gate)
        {
            queue.Clear();
            running?.Cancel();
            running = null;
            busy = false;
        }
    }

    public async Task<FreeCompany> GetCompanyAsync(string id, CancellationToken cancel)
    {
        lock (gate)
        {
            if (known.TryGetValue(id, out var company))
                return company;
        }

        var loaded = LodestoneParser.ParseCompany(id, await fetch($"freecompany/{id}/", cancel).ConfigureAwait(false));
        lock (gate)
            known[id] = loaded;
        return loaded;
    }

    /// <summary>Whether the Lodestone lists the character, and their company if they have one.</summary>
    public async Task<(bool Listed, FreeCompany? Company)> FindAsync(string name, string world, CancellationToken cancel)
    {
        var path = $"character/?q={Uri.EscapeDataString(name)}&worldname={Uri.EscapeDataString(world)}";
        var id = LodestoneParser.ParseCompanyIdOf(await fetch(path, cancel).ConfigureAwait(false), name, world);
        return (id != null, string.IsNullOrEmpty(id) ? null : await GetCompanyAsync(id, cancel).ConfigureAwait(false));
    }

    private async Task RunAsync(CancellationToken cancel)
    {
        var failures = 0;
        while (true)
        {
            Player player;
            lock (gate)
            {
                if (cancel.IsCancellationRequested)
                    return;
                if (queue.Count == 0 || failures >= MaxFailuresInARow)
                {
                    if (failures >= MaxFailuresInARow)
                        Message = "The Lodestone is not answering, so some FC houses are missing.";
                    queue.Clear();
                    running = null;
                    busy = false;
                    return;
                }

                player = queue.Dequeue();
                busy = true;
            }

            if (player.CompanyLookup == CompanyLookup.Done)
                continue;
            try
            {
                var (listed, company) = await FindAsync(player.Name, player.HomeWorld, cancel).ConfigureAwait(false);
                failures = 0;
                if (!listed)
                    post(player.CompanyFailed);
                else
                    post(() => player.SetCompany(company));
            }
            catch (Exception) when (cancel.IsCancellationRequested)
            {
                return;
            }
            catch (Exception e) when (e is HttpRequestException or TaskCanceledException)
            {
                failures++;
                post(player.CompanyFailed);
            }
        }
    }
}
