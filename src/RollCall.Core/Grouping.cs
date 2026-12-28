namespace RollCall.Core;

public enum GroupBy
{
    None,
    FreeCompany,
    Zone,
    CurrentWorld,
    Job,
    FcHouse,
    Status,
}

public sealed record PlayerGroup(string Name, List<Player> Players);

public static class Grouping
{
    private const string Offline = "Offline";

    public static List<PlayerGroup> Build(IEnumerable<Player> players, GroupBy by) =>
        players.GroupBy(p => Key(p, by))
            .OrderBy(g => g.Key.StartsWith('('))
            .ThenBy(g => by == GroupBy.Status && g.Key == Offline)
            .ThenByDescending(g => g.Count())
            .ThenBy(g => g.Key, StringComparer.OrdinalIgnoreCase)
            .Select(g => new PlayerGroup(g.Key, g.ToList()))
            .ToList();

    /// <summary>Tags are not unique, so a tag alone is always shown with its world.</summary>
    public static string FreeCompany(Player p) =>
        p.Company is { Name.Length: > 0 } company ? company.Name
        : p.FcTag.Length == 0 ? ""
        : p.HomeWorld.Length > 0 ? $"«{p.FcTag}» {p.HomeWorld}" : $"«{p.FcTag}»";

    private static string Key(Player p, GroupBy by)
    {
        var value = by switch
        {
            GroupBy.FreeCompany => FreeCompany(p),
            GroupBy.FcHouse => p.Company?.House?.Neighbourhood ?? "",
            GroupBy.Zone => p.Zone,
            GroupBy.CurrentWorld => p.CurrentWorld,
            GroupBy.Job => p.Job,
            GroupBy.Status => p.Status switch { LookupStatus.Found => "Online", LookupStatus.Offline => Offline, _ => "" },
            _ => "All players",
        };
        if (value.Length > 0)
            return value;
        if (by == GroupBy.FcHouse)
        {
            return p.Company != null ? "(FC without a house)"
                : p.CompanyLookup == CompanyLookup.Done && p.FcTag.Length == 0 ? "(no free company)"
                : "(house not known)";
        }

        if (by == GroupBy.FreeCompany && p.CompanyLookup == CompanyLookup.Done)
            return "(no free company)";
        return p.Status switch
        {
            LookupStatus.Found => by == GroupBy.FreeCompany ? "(no free company)" : "(unknown)",
            LookupStatus.Pending => "(not looked up yet)",
            LookupStatus.Offline => "(offline)",
            LookupStatus.Failed => "(search failed)",
            _ => "(not found)",
        };
    }
}
