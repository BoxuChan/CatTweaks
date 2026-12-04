using System;
using System.Linq;
using System.Numerics;

using Dalamud.Bindings.ImGui;
using Dalamud.Interface;

using ECommons.DalamudServices;

namespace CatTweaks.UI;

internal static class Rows {
    internal readonly record struct Column(string Name, float Width) {
        internal string Title { get; } = Name.ToUpperInvariant();
    }

    internal readonly record struct Cell(float Left, float Width);

    internal readonly record struct Row(Vector2 Min, Vector2 Max, float Width);

    internal static float Rounding => ImGui.GetStyle().FrameRounding;

    internal static readonly Vector4 WhiteColour = new(0.96f, 0.94f, 1.00f, 1f);
    internal static readonly Vector4 ServerColour = new(0.56f, 0.76f, 0.98f, 1f);
    internal static readonly Vector4 LoginColour = new(0.96f, 0.80f, 0.38f, 1f);
    internal static readonly Vector4 DimColour = new(0.46f, 0.41f, 0.56f, 0.85f);

    private static readonly Vector4 BackgroundColour = new(0.15f, 0.10f, 0.23f, 0.75f);
    private static readonly Vector4 HoverBackgroundColour = new(0.24f, 0.16f, 0.36f, 0.90f);
    private static readonly Vector4 PinnedBackgroundColour = new(0.28f, 0.17f, 0.43f, 0.85f);

    internal static float RowHeight => ImGui.GetFrameHeight() + 6f;

    internal static Cell[] Header(Column[] columns, out float width) {
        width = ImGui.GetContentRegionAvail().X - 2f;

        var origin = ImGui.GetCursorScreenPos();
        var nameWidth = ImGui.CalcTextSize("Aaaaaaaaaaaaaaa Aaaaa").X + 16f;
        var stretch = Math.Max(80f, Math.Min(nameWidth, width - 24f - columns.Sum(column => column.Width)));
        var cells = new Cell[columns.Length];
        var list = ImGui.GetWindowDrawList();
        var colour = ImGui.ColorConvertFloat4ToU32(new Vector4(0.64f, 0.58f, 0.74f, 0.85f));
        var x = origin.X + 12f;

        for (var i = 0; i < columns.Length; i++) {
            var columnWidth = columns[i].Width > 0f ? columns[i].Width : stretch;
            cells[i] = new Cell(x, columnWidth);

            if (columns[i].Name.Length > 0) {
                list.AddText(ImGui.GetFont(), ImGui.GetFontSize() * 0.88f, origin with { X = x }, colour, columns[i].Title);
            }

            x += columnWidth;
        }

        ImGui.Dummy(new Vector2(width, ImGui.GetTextLineHeight() + 2f));
        return cells;
    }

    internal static Row Begin(float width, bool highlighted = false, bool enabled = true) {
        var min = ImGui.GetCursorScreenPos();
        var max = new Vector2(min.X + width, min.Y + RowHeight);
        var hover = enabled && ImGui.IsWindowHovered() && ImGui.IsMouseHoveringRect(min, max);

        var bg = hover ? HoverBackgroundColour : highlighted ? PinnedBackgroundColour : BackgroundColour;
        if (!enabled) {
            bg = bg with { W = bg.W * 0.4f };
        }

        ImGui.GetWindowDrawList().AddRectFilled(min, max, ImGui.ColorConvertFloat4ToU32(bg), Rounding);

        return new Row(min, max, width);
    }

    internal static void End(Row row) {
        ImGui.SetCursorScreenPos(row.Min);
        ImGui.Dummy(new Vector2(row.Width, RowHeight));
    }

    internal static void DrawText(Row row, Cell cell, string text, Vector4 colour, bool bold = false) {
        var size = ImGui.CalcTextSize(text);
        var pos = new Vector2(cell.Left, row.Min.Y + (RowHeight - size.Y) * 0.5f);
        var list = ImGui.GetWindowDrawList();
        var colourPacked = ImGui.ColorConvertFloat4ToU32(colour);

        list.PushClipRect(row.Min with { X = cell.Left }, row.Max with { X = cell.Left + cell.Width - 6f }, true);
        list.AddText(ImGui.GetFont(), ImGui.GetFontSize(), pos, colourPacked, text);

        if (bold) {
            list.AddText(ImGui.GetFont(), ImGui.GetFontSize(), pos + new Vector2(0.8f, 0f), colourPacked, text);
        }

        list.PopClipRect();
    }

    internal static void AddHitArea(Cell cell, Row row, string id) {
        ImGui.SetCursorScreenPos(row.Min with { X = cell.Left });
        ImGui.InvisibleButton(id, new Vector2(cell.Width, RowHeight));
    }

    internal static bool DrawIconButton(Row row, Cell cell, string id, FontAwesomeIcon icon, Vector4 colour, Vector4 hoverColour, bool enabled = true) {
        var size = RowHeight;

        ImGui.SetCursorScreenPos(row.Min with { X = cell.Left });
        var clicked = ImGui.InvisibleButton(id, new Vector2(size, size)) && enabled;
        var hovered = ImGui.IsItemHovered() && enabled;

        var text = icon.ToIconString();
        var handle = Svc.PluginInterface.UiBuilder.IconFontHandle;
        Vector2 textSize;

        using (handle.Push()) {
            textSize = ImGui.CalcTextSize(text);
        }

        var pos = new Vector2(cell.Left + (size - textSize.X) * 0.5f, row.Min.Y + (size - textSize.Y) * 0.5f);
        var shown = !enabled ? colour with { W = colour.W * 0.3f } : hovered ? hoverColour : colour;

        using (var lockedFont = handle.Lock()) {
            ImGui.GetWindowDrawList().AddText(lockedFont.ImFont, ImGui.GetFontSize(), pos, ImGui.ColorConvertFloat4ToU32(shown), text);
        }

        return clicked;
    }
}
