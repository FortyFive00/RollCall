using Dalamud.Configuration;
using RollCall.Core;

namespace RollCall;

public enum SearchSpeed
{
    Careful,
    Fast,
    Fastest,
}

public sealed class PluginConfig : IPluginConfiguration
{
    public int Version { get; set; } = 2;
    public SearchSpeed Speed { get; set; } = SearchSpeed.Fast;
    public bool FindHouses { get; set; } = true;
    public bool CollectDuty { get; set; } = true;
    public GroupBy GroupBy { get; set; } = GroupBy.None;

    /// <summary>The server turns down a search sent about two seconds after the last one.</summary>
    public TimeSpan Delay => TimeSpan.FromSeconds(Speed switch
    {
        SearchSpeed.Careful => 5,
        SearchSpeed.Fastest => 3,
        _ => 4,
    });
}
