using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface;

namespace RollCall.UI;

/// <summary>Controls drawn by hand, so nothing looks like stock ImGui.</summary>
public sealed class Kit(IUiAssets assets)
{
    public IUiAssets Assets => assets;

    public static void Text(string text, Vector4? color = null)
    {
        using var style = new StyleScope().Color(ImGuiCol.Text, color ?? Theme.Text);
        ImGui.TextUnformatted(text);
    }

    public static void Wrapped(string text, Vector4 color)
    {
        ImGui.PushTextWrapPos(0);
        Text(text, color);
        ImGui.PopTextWrapPos();
    }

    public static void Tooltip(string text)
    {
        if (!ImGui.IsItemHovered())
            return;
        using var style = new StyleScope().Var(ImGuiStyleVar.WindowPadding, Theme.S(11, 8));
        ImGui.BeginTooltip();
        ImGui.PushTextWrapPos(ImGui.GetFontSize() * 22);
        ImGui.TextUnformatted(text);
        ImGui.PopTextWrapPos();
        ImGui.EndTooltip();
    }

    /// <summary>Shortens text to a width, ending in dots.</summary>
    public static string Fit(string text, float width)
    {
        if (ImGui.CalcTextSize(text).X <= width)
            return text;
        var length = text.Length;
        while (length > 1 && ImGui.CalcTextSize(text[..length] + "...").X > width)
            length--;
        return text[..length].TrimEnd() + "...";
    }

    public void DrawIcon(ImDrawListPtr draw, FontAwesomeIcon icon, Vector2 center, Vector4 color)
    {
        using var font = assets.IconFont();
        var text = icon.ToIconString();
        var size = ImGui.CalcTextSize(text);
        draw.AddText(new Vector2(MathF.Round(center.X - (size.X / 2)), MathF.Round(center.Y - (size.Y / 2))), Theme.U32(color), text);
    }

    public Vector2 TitleSize(string text)
    {
        using var font = assets.TitleFont();
        return ImGui.CalcTextSize(text);
    }

    public void DrawTitle(ImDrawListPtr draw, Vector2 position, string text, Vector4 color)
    {
        using var font = assets.TitleFont();
        draw.AddText(position, Theme.U32(color), text);
    }

    /// <summary>Icon and label. Filled violet when it is the main action.</summary>
    public bool Button(string id, FontAwesomeIcon icon, string label, float width = 0, bool primary = false, bool enabled = true)
    {
        var height = Theme.S(primary ? 38 : 34);
        var textSize = ImGui.CalcTextSize(label);
        var iconSpace = Theme.S(24);
        var size = new Vector2(width > 0 ? width : textSize.X + iconSpace + Theme.S(28), height);
        var min = ImGui.GetCursorScreenPos();
        var clicked = ImGui.InvisibleButton(id, size) && enabled;
        var hovered = enabled && ImGui.IsItemHovered();
        var draw = ImGui.GetWindowDrawList();
        var fill = primary
            ? enabled ? hovered ? Theme.VioletLight : Theme.Violet : Theme.Alpha(Theme.Violet, 0.2f)
            : hovered ? Theme.Rgba(52, 52, 72) : Theme.Alpha(Theme.Raised, enabled ? 1f : 0.5f);
        var color = !enabled ? Theme.Faint : primary ? Theme.OnViolet : Theme.Text;
        draw.AddRectFilled(min, min + size, Theme.U32(fill), Theme.S(9));
        var x = min.X + ((size.X - iconSpace - textSize.X) / 2);
        DrawIcon(draw, icon, new Vector2(x + Theme.S(8), min.Y + (height / 2)), color);
        draw.AddText(new Vector2(MathF.Round(x + iconSpace), MathF.Round(min.Y + ((height - textSize.Y) / 2))), Theme.U32(color), label);
        return clicked;
    }

    public bool IconButton(string id, FontAwesomeIcon icon, string tooltip, bool enabled = true, float side = 34)
    {
        var size = new Vector2(Theme.S(side));
        var min = ImGui.GetCursorScreenPos();
        var clicked = ImGui.InvisibleButton(id, size) && enabled;
        var hovered = enabled && ImGui.IsItemHovered();
        var draw = ImGui.GetWindowDrawList();
        if (hovered)
            draw.AddRectFilled(min, min + size, Theme.U32(Theme.Raised), Theme.S(9));
        DrawIcon(draw, icon, min + (size / 2), !enabled ? Theme.Alpha(Theme.Faint, 0.5f) : hovered ? Theme.Text : Theme.Muted);
        Tooltip(tooltip);
        return clicked;
    }

    /// <summary>One entry of the source menu.</summary>
    public bool NavItem(string id, FontAwesomeIcon icon, string label, bool selected)
    {
        var size = new Vector2(ImGui.GetContentRegionAvail().X, Theme.S(38));
        var min = ImGui.GetCursorScreenPos();
        var clicked = ImGui.InvisibleButton(id, size);
        var hovered = ImGui.IsItemHovered();
        var draw = ImGui.GetWindowDrawList();
        if (selected)
            draw.AddRectFilled(min, min + size, Theme.U32(Theme.Alpha(Theme.Violet, 0.16f)), Theme.S(9));
        else if (hovered)
            draw.AddRectFilled(min, min + size, Theme.U32(Theme.Hover), Theme.S(9));
        DrawIcon(draw, icon, min + new Vector2(Theme.S(21), size.Y / 2), selected ? Theme.Violet : Theme.Muted);
        draw.AddText(min + new Vector2(Theme.S(42), (size.Y - ImGui.GetTextLineHeight()) / 2), Theme.U32(selected ? Theme.Text : Theme.Muted), label);
        return clicked;
    }

    /// <summary>One rounded track with equal segments. Returns the selected index.</summary>
    public static int Segments(string id, IReadOnlyList<string> labels, int selected, float width)
    {
        var height = Theme.S(34);
        var origin = ImGui.GetCursorScreenPos();
        var draw = ImGui.GetWindowDrawList();
        draw.AddRectFilled(origin, origin + new Vector2(width, height), Theme.U32(Theme.Field), Theme.S(9));
        var inset = Theme.S(3);
        // Room follows the text, so long labels are not squeezed beside short ones.
        var widths = labels.Select(l => ImGui.CalcTextSize(l).X).ToArray();
        var spare = (width - widths.Sum()) / labels.Count;
        var x = 0f;
        for (var i = 0; i < labels.Count; i++)
        {
            var segment = widths[i] + spare;
            ImGui.SetCursorScreenPos(origin + new Vector2(x, 0));
            if (ImGui.InvisibleButton($"{id}{i}", new Vector2(segment, height)))
                selected = i;
            var min = origin + new Vector2(x + inset, inset);
            var max = origin + new Vector2(x + segment - inset, height - inset);
            if (i == selected)
                draw.AddRectFilled(min, max, Theme.U32(Theme.Alpha(Theme.Violet, 0.24f)), Theme.S(7));
            else if (ImGui.IsItemHovered())
                draw.AddRectFilled(min, max, Theme.U32(Theme.Hover), Theme.S(7));
            draw.AddText(
                new Vector2(MathF.Round(origin.X + x + ((segment - widths[i]) / 2)), MathF.Round(origin.Y + ((height - ImGui.GetTextLineHeight()) / 2))),
                Theme.U32(i == selected ? Theme.Text : Theme.Muted), labels[i]);
            x += segment;
        }

        ImGui.SetCursorScreenPos(origin);
        ImGui.Dummy(new Vector2(width, height));
        return selected;
    }

    public static bool Switch(string id, string label, ref bool value)
    {
        var height = Theme.S(20);
        var width = Theme.S(36);
        var min = ImGui.GetCursorScreenPos();
        var clicked = ImGui.InvisibleButton(id, new Vector2(ImGui.GetContentRegionAvail().X, height));
        if (clicked)
            value = !value;
        var draw = ImGui.GetWindowDrawList();
        draw.AddRectFilled(min, min + new Vector2(width, height), Theme.U32(value ? Theme.Violet : Theme.Raised), height / 2);
        var knob = new Vector2(value ? min.X + width - (height / 2) : min.X + (height / 2), min.Y + (height / 2));
        draw.AddCircleFilled(knob, (height / 2) - Theme.S(3), Theme.U32(value ? Theme.OnViolet : Theme.Muted));
        draw.AddText(new Vector2(min.X + width + Theme.S(10), min.Y + ((height - ImGui.GetTextLineHeight()) / 2)), Theme.U32(Theme.Text), label);
        return clicked;
    }

    public static void Bar(ImDrawListPtr draw, Vector2 min, Vector2 size, float fraction, Vector4 color)
    {
        draw.AddRectFilled(min, min + size, Theme.U32(Theme.Field), size.Y / 2);
        var filled = Math.Clamp(fraction, 0, 1) * size.X;
        if (filled > 0.5f)
            draw.AddRectFilled(min, min + new Vector2(Math.Max(filled, size.Y), size.Y), Theme.U32(color), size.Y / 2);
    }
}
