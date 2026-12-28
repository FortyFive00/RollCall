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
    public GroupBy GroupBy { get; set; } = GroupBy.None;

    public TimeSpan Delay => TimeSpan.FromSeconds(Speed switch
    {
        SearchSpeed.Careful => 4,
        SearchSpeed.Fastest => 1,
        _ => 2,
    });
}
