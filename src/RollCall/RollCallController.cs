using System.IO;
using System.Net.Http;
using RollCall.Core;

namespace RollCall;

/// <summary>Everything the window can ask for. Keeps drawing code free of game and network details.</summary>
public sealed class RollCallController : IDisposable
{
    private const int MaxMemberPages = 12;

    private readonly ILoadedLists lists;
    private readonly Func<string, CancellationToken, Task<string>> fetch;
    private readonly Action<Action> onGameThread;
    private readonly Action save;
    private readonly Action<Exception, string> logError;
    private readonly CancellationTokenSource closing = new();

    public RollCallController(
        IPlayerSearch search,
        ILoadedLists lists,
        Func<string, CancellationToken, Task<string>> fetch,
        PluginConfig config,
        Action save,
        Action<Action> onGameThread,
        Action<Exception, string> logError)
    {
        this.lists = lists;
        this.fetch = fetch;
        this.save = save;
        this.onGameThread = onGameThread;
        this.logError = logError;
        Config = config;
        Queue = new LookupQueue(Roster, search) { Delay = config.Delay };
        Companies = new CompanyFinder(fetch, onGameThread);
        Queue.Found += player => FindCompanies([player]);
    }

    public PluginConfig Config { get; }
    public Roster Roster { get; } = new();
    public LookupQueue Queue { get; }
    public CompanyFinder Companies { get; }
    public bool IsDownloading { get; private set; }
    public string Notice { get; private set; } = "";

    public string Message => Queue.Message.Length > 0 ? Queue.Message : Companies.Message.Length > 0 ? Companies.Message : Notice;

    public static bool NeedsLookup(Player p) => p.Status is LookupStatus.Pending or LookupStatus.Failed;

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

    /// <summary>Adds members of a list the game has already loaded, because its window was opened.</summary>
    public void AddLoaded(LoadedList list, string openFirst) => onGameThread(() =>
    {
        var members = lists.ReadLoaded(list);
        var before = Roster.Players.Count;
        var added = new List<Player>();
        foreach (var member in members)
        {
            var player = Roster.Add(member.Name, member.HomeWorld);
            added.Add(player);
            // Offline members come without a zone; they stay in the list to be looked up.
            if (member.Zone.Length > 0)
                player.Apply(member, DateTime.UtcNow);
        }

        Notice = members.Count == 0 ? $"Nothing to add yet. First open {openFirst} in the game." : Added(before);
        FindCompanies(added);
    });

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
        _ = LoadCompanyAsync(id, closing.Token);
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

    private void Add(List<ListedName> names, FreeCompany? company)
    {
        var before = Roster.Players.Count;
        var players = names.Select(n => Roster.Add(n.Name, n.World)).ToList();
        if (company != null)
            players.ForEach(p => p.SetCompany(company));
        else
            FindCompanies(players);
        Notice = names.Count == 0 ? "No character names found." : Added(before);
    }

    private async Task LoadCompanyAsync(string id, CancellationToken cancel)
    {
        try
        {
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
                Add(members, company);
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
