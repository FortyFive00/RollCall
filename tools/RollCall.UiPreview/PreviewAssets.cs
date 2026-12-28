using System.Runtime.InteropServices;
using Dalamud.Bindings.ImGui;
using Lumina;
using Lumina.Data.Files;
using RollCall.UI;

namespace RollCall.UiPreview;

/// <summary>Fonts from Dalamud's own assets (Noto Sans, Font Awesome) plus Arial Narrow for the game's Trump Gothic.</summary>
internal sealed unsafe class PreviewAssets : IUiAssets
{
    private static readonly ushort[] IconRanges = [0xE000, 0xF8FF, 0];

    private readonly GameData game;
    private readonly Dictionary<ulong, CpuTexture> textures;
    private readonly Dictionary<uint, ImTextureID?> icons = [];
    private readonly ImFontPtr iconFont;
    private readonly ImFontPtr titleFont;
    private readonly GCHandle iconRanges;
    private ulong nextHandle = 1000;

    public PreviewAssets(ImGuiIOPtr io, GameData game, Dictionary<ulong, CpuTexture> textures)
    {
        this.game = game;
        this.textures = textures;
        var assetsDir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "XIVLauncher", "dalamudAssets", "dev", "UIRes");
        var fonts = io.Fonts;
        fonts.AddFontFromFileTTF(Path.Combine(assetsDir, "NotoSansCJKjp-Medium.otf"), 17f, default, fonts.GetGlyphRangesDefault());
        iconRanges = GCHandle.Alloc(IconRanges, GCHandleType.Pinned);
        iconFont = fonts.AddFontFromFileTTF(Path.Combine(assetsDir, "FontAwesomeFreeSolid.otf"), 15f, default, (ushort*)iconRanges.AddrOfPinnedObject());
        titleFont = fonts.AddFontFromFileTTF(@"C:\Windows\Fonts\ARIALN.TTF", 23f, default, fonts.GetGlyphRangesDefault());
        fonts.Build();

        for (var i = 0; i < fonts.Textures.Size; i++)
        {
            byte* pixels;
            int w, h, bpp;
            fonts.GetTexDataAsRGBA32(i, &pixels, &w, &h, &bpp);
            var data = new byte[w * h * 4];
            Marshal.Copy((nint)pixels, data, 0, data.Length);
            var handle = (ulong)(i + 1);
            textures[handle] = new CpuTexture(w, h, data);
            fonts.SetTexID(i, new ImTextureID(handle));
        }
    }

    public float Scale => 1f;

    public ImTextureID? GetGameIcon(uint iconId)
    {
        if (icons.TryGetValue(iconId, out var cached))
            return cached;

        ImTextureID? result = null;
        var folder = iconId / 1000 * 1000;
        var tex = game.GetFile<TexFile>($"ui/icon/{folder:D6}/{iconId:D6}_hr1.tex") ?? game.GetFile<TexFile>($"ui/icon/{folder:D6}/{iconId:D6}.tex");
        if (tex is not null)
        {
            var bgra = tex.ImageData;
            var rgba = new byte[bgra.Length];
            for (var i = 0; i < bgra.Length; i += 4)
            {
                rgba[i] = bgra[i + 2];
                rgba[i + 1] = bgra[i + 1];
                rgba[i + 2] = bgra[i];
                rgba[i + 3] = bgra[i + 3];
            }

            var handle = nextHandle++;
            textures[handle] = new CpuTexture(tex.Header.Width, tex.Header.Height, rgba);
            result = new ImTextureID(handle);
        }

        icons[iconId] = result;
        return result;
    }

    public IDisposable IconFont() => Push(iconFont);

    public IDisposable TitleFont() => Push(titleFont);

    private static IDisposable Push(ImFontPtr font)
    {
        ImGui.PushFont(font);
        return new Popper();
    }

    private sealed class Popper : IDisposable
    {
        public void Dispose() => ImGui.PopFont();
    }
}
