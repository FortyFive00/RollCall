using Dalamud.Bindings.ImGui;
using Dalamud.Interface;
using Dalamud.Interface.GameFonts;
using Dalamud.Interface.ManagedFontAtlas;
using Dalamud.Interface.Textures;
using Dalamud.Interface.Utility;
using Dalamud.Plugin.Services;

namespace RollCall.UI;

/// <summary>Fonts and icons. The offline preview supplies its own, so the real window can be drawn without the game.</summary>
public interface IUiAssets
{
    float Scale { get; }

    ImTextureID? GetGameIcon(uint iconId);

    IDisposable IconFont();

    IDisposable TitleFont();
}

public sealed class DalamudUiAssets(IUiBuilder uiBuilder, ITextureProvider textures) : IUiAssets, IDisposable
{
    private readonly IFontHandle title = uiBuilder.FontAtlas.NewGameFontHandle(new GameFontStyle(GameFontFamilyAndSize.TrumpGothic23));

    public float Scale => ImGuiHelpers.GlobalScale;

    public ImTextureID? GetGameIcon(uint iconId) => textures.GetFromGameIcon(new GameIconLookup(iconId)).GetWrapOrDefault()?.Handle;

    public IDisposable IconFont() => uiBuilder.IconFontHandle.Push();

    public IDisposable TitleFont() => title.Push();

    public void Dispose() => title.Dispose();
}
