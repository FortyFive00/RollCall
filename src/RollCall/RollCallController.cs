using System.IO;
using System.Net.Http;
using RollCall.Core;

namespace RollCall;

/// <summary>Everything the window can ask for. Keeps drawing code free of game and network details.</summary>
public sealed class RollCallController : IDisposable
{
    private const int MaxMemberPages = 12;
    private static readonly TimeSpan ReadInterval = TimeSpan.FromSeconds(1);

    private readonly ILoadedLists lists;
    private readonly IDutyReader dutyReader;
    private readonly DutyCollector duty;
    private DateTime nextRead;
    private bool friendsCopied;
    private readonly Func<string, CancellationToken, Task<string>> fetch;
    private readonly Action<Action> onGameThread;
    private readonly Action save;
    private readonly Action<Exception, string> logError;
    private readonly CancellationTokenSource closing = new();

    public RollCallController(
        IPlayerSearch search,
        ILoadedLists lists,
        IContactLists contacts,
        IDutyReader dutyReader,
        Func<string, CancellationToken, Task<string>> fetch,
        PluginConfig config,
        Action save,
        Action<Action> onGameThread,
        Action<Exception, string> logError)
    {
        this.lists = lists;
        this.dutyReader = dutyReader;
        duty = new DutyCollector(Roster);
        this.fetch = fetch;
        this.save = save;
        this.onGameThread = onGameThread;
        this.logError = logError;
        Config = config;
        Queue = new LookupQueue(Roster, search, new ContactBook(contacts)) { Delay = config.Delay };
        Companies = new CompanyFinder(fetch, onGameThread);
        Queue.Found += player => FindCompanies([player]);
    }

    public PluginConfig Config { get; }

    /// <summary>Whether the game's friend window can be copied now.</summary>
    public bool IsFriendWindowOpen { get; private set; }

    /// <summary>Set while the friends section is on screen: only then is the friend window copied.</summary>
    public bool WatchFriends { get; set; }

    /// <summary>The duty the player is in, or null.</summary>
    public DutySnapshot? Duty => duty.Current;

    public Roster Roster { get; } = new();
    public LookupQueue Queue { get; }
    public CompanyFinder Companies { get; }
    public bool IsDownloading { get; private set; }
    public string Notice { get; private set; } = "";

    public string Message => Queue.Message.Length > 0 ? Queue.Message : Companies.Message.Length > 0 ? Companies.Message : Notice;

    public static bool NeedsLookup(Player p) => p.Status is LookupStatus.Pending or LookupStatus.Failed;

    /// <summary>Runs every frame on the game thread.</summary>
    public void Tick(DateTime now)
    {
        Queue.Tick(now);
        if (now < nextRead)
            return;
        nextRead = now + ReadInterval;
        FollowFriendWindow();
        var before = Roster.Players.Count;
        var added = duty.Update(dutyReader.Read(), Config.CollectDuty, now);
        if (added.Count == 0)
            return;
        Notice = Added(before);
        FindCompanies(added);
    }

    public void AddDuty() => onGameThread(() =>
    {
        var before = Roster.Players.Count;
        var added = duty.AddAll(DateTime.UtcNow);
        Notice = added.Count == 0 ? "You are not in a duty." : Added(before);
        FindCompanies(added);
    });

    public void SaveConfig()
    {
        Queue.Delay = Config.Delay;
        save();
        if (Config.FindHouses)
            FindCompanies(Roster.Players);
        else
            Companies.Stop();
    }

    public void LookUp(Func<Player, bool> which)
    {
        Notice = "";
        Queue.Enqueue(Roster.Players.Where(which).ToList());
        FindCompanies(Roster.Players);
    }

    public void SearchFor(string text)
    {
        Notice = "";
        Queue.SearchFor(text);
    }

    public void Stop() => onGameThread(() =>
    {
        Queue.Stop("Stopped.");
        Companies.Stop();
    });

    public void Clear() => onGameThread(() =>
    {
        Queue.Stop();
        Companies.Stop();
        Roster.Clear();
        Notice = "";
    });

    public void Remove(Player player) => Roster.Remove(player);

    /// <summary>Returns false when the text holds no names.</summary>
    public bool AddNames(string text)
    {
        var names = NameListParser.Parse(text);
        Add(names, null);
        return names.Count > 0;
    }

    /// <summary>
    /// Copies a list the game has already loaded, because its window was opened. The list says who is online, so nobody is searched.
    /// </summary>
    public void AddLoaded(LoadedList list, string openFirst) => onGameThread(() =>
    {
        if (Copy(lists.ReadLoaded(list), true) == 0)
            Notice = $"Nothing to add yet. First open {openFirst} in the game.";
    });

    /// <summary>Copies the friend window again, rows removed since included.</summary>
    public void AddFriends() => onGameThread(() => friendsCopied = false);

    /// <summary>While the game's friend window is open, its people are copied once and their status is kept current.</summary>
    private void FollowFriendWindow()
    {
        IsFriendWindowOpen = lists.IsFriendWindowReady;
        if (!IsFriendWindowOpen)
        {
            friendsCopied = false;
            return;
        }

        if (!WatchFriends)
            return;
        // Set again with every drawn frame of the friends section.
        WatchFriends = false;
        var friends = lists.ReadLoaded(LoadedList.Friends);
        Copy(friends, !friendsCopied);
        if (!friendsCopied && friends.Count > 0)
        {
            friendsCopied = true;
            Config.GroupBy = GroupBy.Status;
        }
    }

    /// <summary>Returns how many people the list holds. Without <paramref name="add"/>, only rows already there are updated.</summary>
    private int Copy(List<PlayerInfo> members, bool add)
    {
        var before = Roster.Players.Count;
        var now = DateTime.UtcNow;
        var copied = new List<Player>();
        foreach (var member in members)
        {
            var player = add ? Roster.Add(member.Name, member.HomeWorld) : Roster.Players.FirstOrDefault(p => p.Matches(member.Name, member.HomeWorld));
            if (player == null)
                continue;
            copied.Add(player);
            if (member.Online)
                player.Apply(member, now);
            else
                player.Reset(LookupStatus.Offline, now);
        }

        if (add)
        {
            Notice = Added(before);
            FindCompanies(copied);
        }

        return members.Count;
    }

    public void AddFreeCompany(string link)
    {
        var id = LodestoneParser.ParseId(link);
        if (id == null)
        {
            Notice = "That is not a free company link.";
            return;
        }

        IsDownloading = true;
        Notice = "";
        _ = LoadCompanyAsync(_ => Task.FromResult<string?>(id), false, closing.Token);
    }

    /// <summary>Adds everyone else in this player's free company and looks them up.</summary>
    public void AddCompanyOf(Player player)
    {
        if (IsDownloading)
            return;
        if (player.Company == null && player.HomeWorld.Length == 0)
        {
            Notice = "Look this player up first, or add their world.";
            return;
        }

        IsDownloading = true;
        Notice = "Loading the free company...";
        var (name, world, known) = (player.Name, player.HomeWorld, player.Company?.Id);
        _ = LoadCompanyAsync(
            async cancel => known ?? (await Companies.FindAsync(name, world, cancel).ConfigureAwait(false)).Company?.Id,
            true,
            closing.Token);
    }

    public string CopyText()
    {
        Notice = "Copied. Paste it into Excel or Google Sheets.";
        return Export.ToTabSeparated(Roster.Players);
    }

    public void SaveSpreadsheet(string path)
    {
        try
        {
            using var file = File.Create(path);
            Export.WriteXlsx(file, Roster.Players);
            Notice = $"Saved to {path}";
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            logError(e, "The spreadsheet could not be saved.");
            Notice = "Could not save there. If the file is open in Excel, close it first.";
        }
    }

    public void Dispose()
    {
        closing.Cancel();
        Companies.Stop();
    }

    private void FindCompanies(IEnumerable<Player> players)
    {
        if (Config.FindHouses)
            Companies.Enqueue(players);
    }

    private string Added(int before)
    {
        var count = Roster.Players.Count - before;
        return count switch
        {
            0 => "Everyone there is already in the list.",
            1 => "1 player added.",
            _ => $"{count} players added.",
        };
    }

    private List<Player> Add(List<ListedName> names, FreeCompany? company)
    {
        var before = Roster.Players.Count;
        var players = names.Select(n => Roster.Add(n.Name, n.World)).ToList();
        if (company != null)
            players.ForEach(p => p.SetCompany(company));
        else
            FindCompanies(players);
        Notice = names.Count == 0 ? "No character names found." : Added(before);
        return players;
    }

    private async Task LoadCompanyAsync(Func<CancellationToken, Task<string?>> findId, bool lookUp, CancellationToken cancel)
    {
        try
        {
            var id = await findId(cancel).ConfigureAwait(false);
            if (id == null)
            {
                onGameThread(() =>
                {
                    IsDownloading = false;
                    Notice = "The Lodestone lists no free company for this player.";
                });
                return;
            }

            var company = await Companies.GetCompanyAsync(id, cancel).ConfigureAwait(false);
            var members = new List<ListedName>();
            var pages = 1;
            for (var page = 1; page <= Math.Min(pages, MaxMemberPages); page++)
            {
                var loaded = LodestoneParser.ParsePage(await fetch($"freecompany/{id}/member/?page={page}", cancel).ConfigureAwait(false));
                pages = loaded.PageCount;
                members.AddRange(loaded.Members);
            }

            onGameThread(() =>
            {
                IsDownloading = false;
                var added = Add(members, company);
                if (lookUp)
                    Queue.Enqueue(added.Where(NeedsLookup).ToList());
            });
        }
        catch (Exception) when (cancel.IsCancellationRequested)
        {
        }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException)
        {
            logError(e, "The Lodestone member list could not be loaded.");
            onGameThread(() =>
            {
                IsDownloading = false;
                Notice = "The Lodestone did not answer. Check the link or try again later.";
            });
        }
    }
}
