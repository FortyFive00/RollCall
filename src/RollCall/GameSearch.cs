using Dalamud.Game.ClientState.Conditions;
using Dalamud.Plugin.Services;
using FFXIVClientStructs.FFXIV.Client.Game.UI;
using FFXIVClientStructs.FFXIV.Client.UI.Agent;
using FFXIVClientStructs.FFXIV.Client.UI.Info;
using Lumina.Excel.Sheets;
using RollCall.Core;
using OnlineStatus = FFXIVClientStructs.FFXIV.Client.UI.Info.InfoProxyCommonList.CharacterData.OnlineStatus;

namespace RollCall;

/// <summary>Turns the game's character entries into plain text.</summary>
public sealed class GameNames(IDataManager data)
{
    private const OnlineStatus DutyFlags = OnlineStatus.InDuty | OnlineStatus.SharingDuty | OnlineStatus.SimilarDuty;

    /// <summary>Any of these means the person is playing. Being away, busy or in a cutscene must not hide them.</summary>
    private const OnlineStatus OnlineFlags = OnlineStatus.Online | DutyFlags | OnlineStatus.AwayFromKeyboard | OnlineStatus.Busy
        | OnlineStatus.ViewingCutscene | OnlineStatus.PvP | OnlineStatus.CameraMode | OnlineStatus.WaitingForDutyFinder;

    public PlayerInfo Describe(in InfoProxyCommonList.CharacterData c) =>
        new(c.NameString, World(c.HomeWorld), World(c.CurrentWorld), Zone(c.Location), Job(c.Job), c.FCTagString, c.Job,
            (c.State & OnlineFlags) != 0 || c.Location != 0, (c.State & DutyFlags) != 0);

    public unsafe List<PlayerInfo> DescribeAll(InfoProxyCommonList* proxy)
    {
        var result = new List<PlayerInfo>();
        // Straight from the data: GetEntry follows the order and the online filter of the game's windows.
        for (var i = 0u; proxy->CharData != null && i < proxy->EntryCount; i++)
        {
            var info = Describe(in proxy->CharData[i]);
            if (info.Name.Length > 0)
                result.Add(info);
        }

        return result;
    }

    public string World(ushort id) =>
        id is 0 or ushort.MaxValue ? "" : data.GetExcelSheet<World>().GetRowOrDefault(id)?.Name.ExtractText() ?? "";

    public string Zone(ushort id) =>
        id == 0 ? "" : data.GetExcelSheet<TerritoryType>().GetRowOrDefault(id)?.PlaceName.ValueNullable?.Name.ExtractText() ?? "";

    /// <summary>
    /// Every place the player search knows. The game sends all of them when none is picked:
    /// with an empty list the server looks nowhere and finds nobody.
    /// </summary>
    public ushort[] SearchPlaces { get; } =
        data.GetExcelSheet<PlayerSearchSubLocation>().Where(r => r.Location.RowId != 0 && r.PlaceName.RowId != 0).Select(r => (ushort)r.PlaceName.RowId).ToArray();

    /// <summary>The search counts jobs from zero, the job table from one.</summary>
    public ulong SearchJobs { get; } =
        data.GetExcelSheet<ClassJob>().Where(r => r.RowId is > 0 and <= 64 && !r.Abbreviation.IsEmpty).Aggregate(0UL, (mask, r) => mask | (1UL << (int)(r.RowId - 1)));

    public string Job(byte id) =>
        id == 0 ? "" : data.GetExcelSheet<ClassJob>().GetRowOrDefault(id)?.Abbreviation.ExtractText() ?? "";
}

/// <summary>
/// Runs the game's own player search without its window. Must be used on the game thread.
/// The filters are sent as they stand in <see cref="InfoProxySearch"/>; which neutral values work is checked at run time.
/// </summary>
public sealed unsafe class GameSearch(IClientState clientState, IPlayerState playerState, ICondition condition, GameNames names, IPluginLog log) : IPlayerSearch, ILoadedLists
{
    private const int NameBytes = 32;
    private const int MaxPlaces = 50;

    /// <summary>Where the game keeps the number of matches the server announced. Not public in ClientStructs yet.</summary>
    private const int MatchCountOffset = 0x188;

    /// <summary>
    /// The status the game's own search window sends when no status is picked, so people who are away or busy are included.
    /// With 0, the value it resets to, the server finds nobody.
    /// </summary>
    private const ulong AnyStatus = 1UL << 47;

    /// <summary>Japanese, English, German and French: what the game sends when all of them are picked.</summary>
    private const byte AllLanguages = 0b1111;

    /// <summary>Neutral filters to try. First what the game sends with nothing picked, then every bit set in case an update adds some.</summary>
    private static readonly bool[] EveryBit = [false, true];

    private static ushort LevelCap => Math.Max((ushort)100, (ushort)PlayerState.Instance()->MaxLevel);

    private SearchProgress progress = new();
    private Filters? saved;
    private int logged;
    private byte[] sentName = [];

    public bool IsReady =>
        clientState.IsLoggedIn
        && !condition[ConditionFlag.BetweenAreas]
        && !condition[ConditionFlag.BetweenAreas51]
        && InfoProxySearch.Instance() != null;

    public string OwnName => clientState.IsLoggedIn ? playerState.CharacterName : "";

    public int FilterSets => EveryBit.Length;

    public bool Start(string text, int filterSet)
    {
        var proxy = InfoProxySearch.Instance();
        var bytes = System.Text.Encoding.UTF8.GetBytes(text);
        if (proxy == null || bytes.Length is 0 or >= NameBytes)
            return false;

        saved = Filters.From(proxy);
        sentName = new byte[NameBytes];
        bytes.CopyTo(sentName, 0);
        var filters = EveryBit[filterSet]
            ? Filters.Neutral(sentName, LevelCap, ulong.MaxValue, byte.MaxValue, AnyStatus, names.SearchPlaces)
            : Filters.Neutral(sentName, LevelCap, names.SearchJobs, AllLanguages, AnyStatus, names.SearchPlaces);
        filters.WriteTo(proxy);
        // No names in the log, only what is needed to tell a wrong filter from an absent player.
        Log($"Search with filter set {filterSet}. Sent: {filters.Summary}. The game's own: {saved.Summary}.");

        // The old results have to go first, or they would be read as the answer.
        proxy->ClearData();
        // The game stores the number of matches here when the server answers.
        *MatchCount(proxy) = SearchProgress.NoAnswer;
        progress = new SearchProgress();
        return proxy->RequestData();
    }

    public SearchState Poll(DateTime now)
    {
        var proxy = InfoProxySearch.Instance();
        if (proxy == null)
            return SearchState.Waiting;
        if (!proxy->Name.SequenceEqual(sentName))
        {
            // The player started a search of their own: those filters are theirs to keep.
            saved = null;
            return SearchState.Interrupted;
        }

        var state = progress.Update(*MatchCount(proxy), (int)proxy->EntryCount, now);
        if (state != SearchState.Waiting)
            Log($"Search {state}: {*MatchCount(proxy)} announced, {proxy->EntryCount} received.");
        return state;
    }

    public List<PlayerInfo> Read()
    {
        var proxy = InfoProxySearch.Instance();
        // The search only returns people who are playing, whatever their status says.
        return proxy == null ? [] : names.DescribeAll(&proxy->InfoProxyCommonList).ConvertAll(p => p with { Online = true });
    }

    public void Release()
    {
        var proxy = InfoProxySearch.Instance();
        if (proxy != null)
            saved?.WriteTo(proxy);
        saved = null;
    }

    public bool IsFriendWindowReady
    {
        get
        {
            var agent = AgentFriendlist.Instance();
            return clientState.IsLoggedIn && agent != null && agent->IsAgentActive() && ContactLists.IsComplete((InfoProxyCommonList*)InfoProxyFriendList.Instance());
        }
    }

    /// <summary>Members of a list the game has already loaded, because its window was opened.</summary>
    public List<PlayerInfo> ReadLoaded(LoadedList list)
    {
        if (!clientState.IsLoggedIn)
            return [];
        var proxy = list switch
        {
            LoadedList.Friends => (InfoProxyCommonList*)InfoProxyFriendList.Instance(),
            LoadedList.FreeCompany => (InfoProxyCommonList*)InfoProxyFreeCompanyMember.Instance(),
            LoadedList.Linkshell => (InfoProxyCommonList*)InfoProxyLinkshellMember.Instance(),
            LoadedList.CrossWorldLinkshell => (InfoProxyCommonList*)InfoProxyCrossWorldLinkshellMember.Instance(),
            _ => (InfoProxyCommonList*)InfoProxySearch.Instance(),
        };
        return proxy == null ? [] : names.DescribeAll(proxy);
    }

    /// <summary>The first searches of a session are enough to diagnose a problem.</summary>
    private void Log(string text)
    {
        if (logged++ < 400)
            log.Information(text);
    }

    private static int* MatchCount(InfoProxySearch* proxy) => (int*)((byte*)proxy + MatchCountOffset);

    private sealed record Filters(
        byte LocationCount, ulong JobMask, ushort LevelMin, ushort LevelMax, byte Companies, byte Languages, ulong Statuses, ushort[] Locations, byte[] Name)
    {
        public string Summary => $"levels {LevelMin}-{LevelMax}, jobs {JobMask:X}, statuses {Statuses:X}, companies {Companies:X}, languages {Languages:X}, places {LocationCount}";

        public static Filters Neutral(byte[] name, ushort levelMax, ulong jobs, byte languages, ulong statuses, ushort[] places)
        {
            var slots = new ushort[MaxPlaces];
            var count = Math.Min(places.Length, MaxPlaces);
            Array.Copy(places, slots, count);
            return new Filters((byte)count, jobs, 1, levelMax, byte.MaxValue, languages, statuses, slots, name);
        }

        public static Filters From(InfoProxySearch* p) =>
            new(p->LocationCount, p->JobMask, p->LevelMin, p->LevelMax, p->GrandCompanyMask, p->LanguageMask, p->OnlineStatusMask,
                p->LocationIDs.ToArray(), p->Name.ToArray());

        public void WriteTo(InfoProxySearch* p)
        {
            p->LocationCount = LocationCount;
            p->JobMask = JobMask;
            p->LevelMin = LevelMin;
            p->LevelMax = LevelMax;
            p->GrandCompanyMask = Companies;
            p->LanguageMask = Languages;
            p->OnlineStatusMask = Statuses;
            Locations.CopyTo(p->LocationIDs);
            Name.CopyTo(p->Name);
        }
    }
}

/// <summary>Lists the game keeps in memory.</summary>
public interface ILoadedLists
{
    /// <summary>True while the game's friend window is open and its list is complete.</summary>
    bool IsFriendWindowReady { get; }

    List<PlayerInfo> ReadLoaded(LoadedList list);
}

public enum LoadedList
{
    Friends,
    FreeCompany,
    Linkshell,
    CrossWorldLinkshell,
    PlayerSearch,
}
