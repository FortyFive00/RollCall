using Dalamud.Game.ClientState.Conditions;
using Dalamud.Plugin.Services;
using FFXIVClientStructs.FFXIV.Client.Game.UI;
using FFXIVClientStructs.FFXIV.Client.UI.Info;
using Lumina.Excel.Sheets;
using RollCall.Core;

namespace RollCall;

/// <summary>Turns the game's character entries into plain text.</summary>
public sealed class GameNames(IDataManager data)
{
    public PlayerInfo Describe(in InfoProxyCommonList.CharacterData c) =>
        new(c.NameString, World(c.HomeWorld), World(c.CurrentWorld), Zone(c.Location), Job(c.Job), c.FCTagString, c.Job);

    private string World(ushort id) =>
        id is 0 or ushort.MaxValue ? "" : data.GetExcelSheet<World>().GetRowOrDefault(id)?.Name.ExtractText() ?? "";

    private string Zone(ushort id) =>
        id == 0 ? "" : data.GetExcelSheet<TerritoryType>().GetRowOrDefault(id)?.PlaceName.ValueNullable?.Name.ExtractText() ?? "";

    private string Job(byte id) =>
        id == 0 ? "" : data.GetExcelSheet<ClassJob>().GetRowOrDefault(id)?.Abbreviation.ExtractText() ?? "";
}

/// <summary>
/// Runs the game's own player search without its window. Must be used on the game thread.
/// The filters are sent as they stand in <see cref="InfoProxySearch"/>; the neutral values are the ones its constructor sets, except for the level.
/// </summary>
public sealed unsafe class GameSearch(IClientState clientState, ICondition condition, GameNames names) : IPlayerSearch, ILoadedLists
{
    private const int NameBytes = 32;

    /// <summary>Where the game keeps the number of matches the server announced. Not public in ClientStructs yet.</summary>
    private const int MatchCountOffset = 0x188;

    /// <summary>The constructor's own limit is 99, below today's level cap, so it would leave most players out.</summary>
    private static ushort MaxLevel => Math.Max((ushort)100, (ushort)PlayerState.Instance()->MaxLevel);

    private SearchProgress progress = new();
    private Filters? saved;
    private byte[] sentName = [];

    public bool IsReady =>
        clientState.IsLoggedIn
        && !condition[ConditionFlag.BetweenAreas]
        && !condition[ConditionFlag.BetweenAreas51]
        && InfoProxySearch.Instance() != null;

    public bool Start(string name)
    {
        var proxy = InfoProxySearch.Instance();
        var bytes = System.Text.Encoding.UTF8.GetBytes(name);
        if (proxy == null || bytes.Length is 0 or >= NameBytes)
            return false;

        saved = Filters.From(proxy);
        sentName = new byte[NameBytes];
        bytes.CopyTo(sentName, 0);
        Filters.Neutral(sentName).WriteTo(proxy);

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

        return progress.Update(*MatchCount(proxy), (int)proxy->EntryCount, now);
    }

    public List<PlayerInfo> Read()
    {
        var proxy = InfoProxySearch.Instance();
        return proxy == null ? [] : ReadAll(&proxy->InfoProxyCommonList);
    }

    public void Release()
    {
        var proxy = InfoProxySearch.Instance();
        if (proxy != null)
            saved?.WriteTo(proxy);
        saved = null;
    }

    /// <summary>Members of a list the game has already loaded, because its window was opened.</summary>
    public List<PlayerInfo> ReadLoaded(LoadedList list)
    {
        if (!clientState.IsLoggedIn)
            return [];
        var proxy = list switch
        {
            LoadedList.FreeCompany => (InfoProxyCommonList*)InfoProxyFreeCompanyMember.Instance(),
            LoadedList.Linkshell => (InfoProxyCommonList*)InfoProxyLinkshellMember.Instance(),
            LoadedList.CrossWorldLinkshell => (InfoProxyCommonList*)InfoProxyCrossWorldLinkshellMember.Instance(),
            _ => (InfoProxyCommonList*)InfoProxySearch.Instance(),
        };
        return proxy == null ? [] : ReadAll(proxy);
    }

    private static int* MatchCount(InfoProxySearch* proxy) => (int*)((byte*)proxy + MatchCountOffset);

    private List<PlayerInfo> ReadAll(InfoProxyCommonList* proxy)
    {
        var result = new List<PlayerInfo>();
        for (var i = 0u; i < proxy->EntryCount; i++)
        {
            var entry = proxy->GetEntry(i);
            if (entry == null)
                continue;
            var info = names.Describe(in *entry);
            if (info.Name.Length > 0)
                result.Add(info);
        }

        return result;
    }

    private sealed record Filters(
        byte LocationCount, ulong JobMask, ushort LevelMin, ushort LevelMax, byte Companies, byte Languages, ulong Statuses, ushort[] Locations, byte[] Name)
    {
        public static Filters Neutral(byte[] name) =>
            new(0, ulong.MaxValue, 1, MaxLevel, byte.MaxValue, byte.MaxValue, 0, new ushort[50], name);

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
    List<PlayerInfo> ReadLoaded(LoadedList list);
}

public enum LoadedList
{
    FreeCompany,
    Linkshell,
    CrossWorldLinkshell,
    PlayerSearch,
}
