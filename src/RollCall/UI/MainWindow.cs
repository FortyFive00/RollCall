using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.ImGuiFileDialog;
using Dalamud.Interface.Windowing;

namespace RollCall.UI;

/// <summary>A window without Dalamud's title bar: the view draws its own header, and any empty spot drags it.</summary>
public sealed class MainWindow : Window
{
    private const ImGuiWindowFlags BaseFlags = ImGuiWindowFlags.NoTitleBar | ImGuiWindowFlags.NoScrollbar | ImGuiWindowFlags.NoScrollWithMouse;

    private readonly IUiAssets assets;
    private readonly MainView view;
    private readonly FileDialogManager dialogs = new();
    private readonly WindowSizeConstraints fullLimits = new() { MinimumSize = new Vector2(980, 600), MaximumSize = new Vector2(float.MaxValue) };
    private readonly WindowSizeConstraints smallLimits = new() { MinimumSize = MainView.MinimizedSize, MaximumSize = MainView.MinimizedSize };
    private StyleScope? style;
    private Vector2 fullSize = new(1080, 700);
    private bool wasMinimized;

    public MainWindow(RollCallController controller, IUiAssets assets)
        : base("RollCall###RollCallMain", BaseFlags)
    {
        this.assets = assets;
        view = new MainView(new Kit(assets), controller, () => IsOpen = false, () =>
            dialogs.SaveFileDialog("Save spreadsheet", ".xlsx", $"RollCall {DateTime.Now:yyyy-MM-dd HHmm}", ".xlsx", (ok, path) =>
            {
                if (ok)
                    controller.SaveSpreadsheet(path);
            }));
        Size = fullSize;
        SizeCondition = ImGuiCond.FirstUseEver;
        SizeConstraints = fullLimits;
    }

    public override void PreDraw()
    {
        Theme.Scale = assets.Scale;
        style = Theme.Push();

        // Coming back from the small bar needs one forced frame at the old size; after that it can be resized again.
        SizeConstraints = view.Minimized ? smallLimits : fullLimits;
        Size = fullSize;
        SizeCondition = wasMinimized && !view.Minimized ? ImGuiCond.Always : ImGuiCond.FirstUseEver;
        wasMinimized = view.Minimized;
        Flags = view.Minimized ? BaseFlags | ImGuiWindowFlags.NoResize : BaseFlags;
    }

    public override void PostDraw()
    {
        style?.Dispose();
        style = null;
    }

    public override void Draw()
    {
        if (!view.Minimized)
            fullSize = ImGui.GetWindowSize() / Theme.Scale;
        view.Draw();
        using var padding = new StyleScope().Var(ImGuiStyleVar.WindowPadding, Theme.S(14, 12));
        dialogs.Draw();
    }
}
