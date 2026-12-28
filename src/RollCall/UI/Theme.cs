using System.Numerics;
using Dalamud.Bindings.ImGui;
using RollCall.Core;

namespace RollCall.UI;

/// <summary>RollCall's look: near-black ink, soft violet accents, mint for people who are online.</summary>
public static class Theme
{
    public static readonly Vector4 Window = Rgba(15, 15, 21, 0.98f);
    public static readonly Vector4 Side = Rgba(21, 21, 30);
    public static readonly Vector4 Card = Rgba(27, 27, 38);
    public static readonly Vector4 Raised = Rgba(40, 40, 56);
    public static readonly Vector4 Line = Rgba(46, 46, 63);
    public static readonly Vector4 Field = Rgba(33, 33, 46);
    public static readonly Vector4 Hover = Rgba(255, 255, 255, 0.04f);

    public static readonly Vector4 Violet = Rgba(158, 140, 255);
    public static readonly Vector4 VioletLight = Rgba(182, 168, 255);
    public static readonly Vector4 VioletDark = Rgba(134, 114, 236);
    public static readonly Vector4 OnViolet = Rgba(18, 14, 36);
    public static readonly Vector4 Mint = Rgba(104, 219, 170);
    public static readonly Vector4 Rose = Rgba(244, 122, 138);
    public static readonly Vector4 Sand = Rgba(238, 196, 128);

    public static readonly Vector4 Text = Rgba(238, 237, 245);
    public static readonly Vector4 Muted = Rgba(163, 161, 182);
    public static readonly Vector4 Faint = Rgba(124, 122, 144);

    public static float Scale { get; set; } = 1f;

    public static float S(float value) => value * Scale;

    public static Vector2 S(float x, float y) => new(x * Scale, y * Scale);

    public static uint U32(Vector4 color) => ImGui.GetColorU32(color);

    public static Vector4 Alpha(Vector4 color, float alpha) => color with { W = alpha };

    public static Vector4 Rgba(int r, int g, int b, float a = 1f) => new(r / 255f, g / 255f, b / 255f, a);

    public static Vector4 Of(LookupStatus status) => status switch
    {
        LookupStatus.Found => Mint,
        LookupStatus.Failed => Rose,
        _ => Faint,
    };

    public static StyleScope Push() => new StyleScope()
        .Var(ImGuiStyleVar.WindowRounding, S(14))
        .Var(ImGuiStyleVar.WindowPadding, Vector2.Zero)
        .Var(ImGuiStyleVar.WindowBorderSize, 1f)
        .Var(ImGuiStyleVar.FramePadding, S(11, 7))
        .Var(ImGuiStyleVar.FrameRounding, S(8))
        .Var(ImGuiStyleVar.FrameBorderSize, 0f)
        .Var(ImGuiStyleVar.ItemSpacing, S(8, 8))
        .Var(ImGuiStyleVar.ChildRounding, S(12))
        .Var(ImGuiStyleVar.ChildBorderSize, 0f)
        .Var(ImGuiStyleVar.PopupRounding, S(10))
        .Var(ImGuiStyleVar.ScrollbarRounding, S(8))
        .Var(ImGuiStyleVar.ScrollbarSize, S(8))
        .Color(ImGuiCol.WindowBg, Window)
        .Color(ImGuiCol.ChildBg, Alpha(Card, 0f))
        .Color(ImGuiCol.PopupBg, Rgba(30, 30, 42, 0.99f))
        .Color(ImGuiCol.Border, Line)
        .Color(ImGuiCol.FrameBg, Field)
        .Color(ImGuiCol.FrameBgHovered, Rgba(39, 39, 54))
        .Color(ImGuiCol.FrameBgActive, Rgba(43, 43, 60))
        .Color(ImGuiCol.Button, Raised)
        .Color(ImGuiCol.ButtonHovered, Rgba(52, 52, 72))
        .Color(ImGuiCol.ButtonActive, Rgba(62, 62, 86))
        .Color(ImGuiCol.Header, Raised)
        .Color(ImGuiCol.HeaderHovered, Rgba(52, 52, 72))
        .Color(ImGuiCol.HeaderActive, Rgba(62, 62, 86))
        .Color(ImGuiCol.Separator, Line)
        .Color(ImGuiCol.Text, Text)
        .Color(ImGuiCol.TextDisabled, Faint)
        .Color(ImGuiCol.TextSelectedBg, Alpha(Violet, 0.35f))
        .Color(ImGuiCol.ScrollbarBg, Alpha(Card, 0f))
        .Color(ImGuiCol.ScrollbarGrab, Rgba(58, 58, 80))
        .Color(ImGuiCol.ScrollbarGrabHovered, Rgba(74, 74, 102))
        .Color(ImGuiCol.ScrollbarGrabActive, Rgba(90, 90, 124))
        .Color(ImGuiCol.ResizeGrip, Alpha(Violet, 0.15f))
        .Color(ImGuiCol.ResizeGripHovered, Alpha(Violet, 0.4f))
        .Color(ImGuiCol.ResizeGripActive, Alpha(Violet, 0.6f));
}

/// <summary>Counts pushed style values so they are always popped together.</summary>
public sealed class StyleScope : IDisposable
{
    private int colors;
    private int vars;

    public StyleScope Color(ImGuiCol index, Vector4 color)
    {
        ImGui.PushStyleColor(index, color);
        colors++;
        return this;
    }

    public StyleScope Var(ImGuiStyleVar index, float value)
    {
        ImGui.PushStyleVar(index, value);
        vars++;
        return this;
    }

    public StyleScope Var(ImGuiStyleVar index, Vector2 value)
    {
        ImGui.PushStyleVar(index, value);
        vars++;
        return this;
    }

    public void Dispose()
    {
        if (vars > 0)
            ImGui.PopStyleVar(vars);
        if (colors > 0)
            ImGui.PopStyleColor(colors);
        vars = colors = 0;
    }
}
