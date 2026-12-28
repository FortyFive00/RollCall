using Dalamud.Game.Command;
using Dalamud.Interface.Windowing;
using Dalamud.Plugin;
using Dalamud.Plugin.Services;
using RollCall.UI;

namespace RollCall;

public sealed class Plugin : IDalamudPlugin
{
    private const string Command = "/rollcall";

    private readonly IDalamudPluginInterface pluginInterface;
    private readonly ICommandManager commands;
    private readonly IFramework framework;
    private readonly WindowSystem windows = new("RollCall");
    private readonly LodestoneClient lodestone = new();
    private readonly RollCallController controller;
    private readonly DalamudUiAssets assets;
    private readonly MainWindow window;

    public Plugin(
        IDalamudPluginInterface pluginInterface,
        ICommandManager commands,
        IFramework framework,
        IClientState clientState,
        IPlayerState playerState,
        ICondition condition,
        IDutyState dutyState,
        IObjectTable objects,
        IDataManager data,
        ITextureProvider textures,
        IPluginLog log)
    {
        this.pluginInterface = pluginInterface;
        this.commands = commands;
        this.framework = framework;

        var config = pluginInterface.GetPluginConfig() as PluginConfig ?? new PluginConfig();
        var names = new GameNames(data);
        var search = new GameSearch(clientState, playerState, condition, names, log);
        controller = new RollCallController(
            search,
            search,
            new ContactLists(names),
            new DutyReader(clientState, condition, dutyState, objects, names),
            lodestone.GetAsync,
            config,
            () => pluginInterface.SavePluginConfig(config),
            action => framework.RunOnFrameworkThread(action),
            (e, message) => log.Warning(e, message));
        assets = new DalamudUiAssets(pluginInterface.UiBuilder, textures);
        window = new MainWindow(controller, assets);
        windows.AddWindow(window);

        pluginInterface.UiBuilder.Draw += windows.Draw;
        pluginInterface.UiBuilder.OpenMainUi += window.Toggle;
        commands.AddHandler(Command, new CommandInfo((_, _) => window.Toggle()) { HelpMessage = "Open RollCall." });
        framework.Update += OnUpdate;
    }

    public void Dispose()
    {
        framework.Update -= OnUpdate;
        commands.RemoveHandler(Command);
        pluginInterface.UiBuilder.Draw -= windows.Draw;
        pluginInterface.UiBuilder.OpenMainUi -= window.Toggle;
        windows.RemoveAllWindows();
        controller.Dispose();
        lodestone.Dispose();
        assets.Dispose();
        // The game's own search filters have to be put back, which only the game thread may do.
        if (framework.IsInFrameworkUpdateThread)
            controller.Queue.Stop();
        else
            framework.RunOnFrameworkThread(() => controller.Queue.Stop()).Wait(TimeSpan.FromSeconds(2));
    }

    private void OnUpdate(IFramework _) => controller.Tick(DateTime.UtcNow);
}
