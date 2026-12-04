using System.Collections.Generic;
using System.Numerics;

using Dalamud.Bindings.ImGui;
using Dalamud.Interface;

namespace CatTweaks.UI;

internal sealed class ReorderScope<T> where T : class {
    private const float Size = 28f;

    private static T? _draggedItem;
    private static IList<T>? _draggedList;
    private static string _draggedLabel = string.Empty;
    private static Vector2 _grabOffset;
    private static bool _orderChanged;

    private readonly IList<T> _list;
    private readonly List<float> _itemCenters = new();
    private float _width;

    internal ReorderScope(IList<T> list) {
        _list = list;

        if (_draggedItem != null && !ImGui.IsMouseDown(ImGuiMouseButton.Left) && !ReferenceEquals(_draggedList, list)) {
            _draggedItem = null;
        }
    }

    internal bool IsDragging => _draggedItem != null;

    internal bool IsBeingDragged(int i) => _draggedItem != null && ReferenceEquals(_draggedList, _list) && ReferenceEquals(_draggedItem, _list[i]);

    internal bool Controls(Rows.Row row, int i, string label) {
        var removeButtonX = row.Max.X - 8f - Size * 2f;
        var shift = ImGui.GetIO().KeyShift;
        var removed = false;

        _itemCenters.Add((row.Min.Y + row.Max.Y) * 0.5f);
        _width = row.Max.X - row.Min.X;

        if (Rows.DrawIconButton(row, new Rows.Cell(removeButtonX, Size), "x", FontAwesomeIcon.Times, Rows.DimColour, new Vector4(0.95f, 0.35f, 0.40f, 1f), shift)) {
            removed = true;
        }

        if (ImGui.IsItemHovered()) {
            ImGui.SetTooltip(shift ? "Remove" : "Hold Shift and Click to remove");
        }

        var gripX = removeButtonX + Size;
        ImGui.SetCursorScreenPos(row.Min with { X = gripX });
        ImGui.InvisibleButton("grip", new Vector2(Size, Rows.RowHeight));

        var active = ImGui.IsItemActive();
        var hovered = ImGui.IsItemHovered();

        if (hovered || active) {
            ImGui.SetMouseCursor(ImGuiMouseCursor.ResizeAll);
        }

        if (hovered && !active && _draggedItem == null) {
            ImGui.SetTooltip("Drag to Reorder");
        }

        if (active && _draggedItem == null && ImGui.IsMouseDragging(ImGuiMouseButton.Left, 3f)) {
            _draggedItem = _list[i];
            _draggedList = _list;
            _draggedLabel = label;
            _grabOffset = ImGui.GetMousePos() - row.Min;
        }

        DrawGrip(ImGui.GetWindowDrawList(), new Vector2(gripX + Size * 0.5f, (row.Min.Y + row.Max.Y) * 0.5f), ImGui.ColorConvertFloat4ToU32(active || hovered ? Theme.Accent : Rows.DimColour));

        if (IsBeingDragged(i)) {
            ImGui.GetWindowDrawList().AddRectFilled(row.Min, row.Max, ImGui.ColorConvertFloat4ToU32(new Vector4(0.05f, 0.03f, 0.09f, 0.65f)), Rows.Rounding);
        }

        return removed;
    }

    internal bool Finish() {
        var changed = false;

        if (_draggedItem != null && ReferenceEquals(_draggedList, _list)) {
            var from = ImGui.IsMouseDown(ImGuiMouseButton.Left) ? _list.IndexOf(_draggedItem) : -1;

            if (from >= 0) {
                var mouse = ImGui.GetMousePos();
                var targetIndex = 0;

                for (var k = 0; k < _itemCenters.Count; k++) {
                    if (k != from && _itemCenters[k] < mouse.Y) {
                        targetIndex++;
                    }
                }

                if (targetIndex != from && targetIndex < _list.Count) {
                    _list.RemoveAt(from);
                    _list.Insert(targetIndex, _draggedItem);
                    _orderChanged = true;
                }

                DrawGhost(mouse);
            } else {
                _draggedItem = null;
                _draggedList = null;
                changed |= _orderChanged;
                _orderChanged = false;
            }
        }

        return changed;
    }

    private void DrawGhost(Vector2 mouse) {
        var drawList = ImGui.GetForegroundDrawList();
        var min = mouse - _grabOffset;
        var max = min + new Vector2(_width, Rows.RowHeight);

        drawList.AddRectFilled(min, max, ImGui.ColorConvertFloat4ToU32(new Vector4(0.30f, 0.20f, 0.45f, 0.93f)), Rows.Rounding);
        drawList.AddRect(min, max, ImGui.ColorConvertFloat4ToU32(Theme.Accent), Rows.Rounding, ImDrawFlags.None, 1.5f);
        drawList.AddText(ImGui.GetFont(), ImGui.GetFontSize(), new Vector2(min.X + 14f, min.Y + (Rows.RowHeight - ImGui.GetTextLineHeight()) * 0.5f), ImGui.ColorConvertFloat4ToU32(Rows.WhiteColour), _draggedLabel);

        DrawGrip(drawList, new Vector2(max.X - 8f - Size * 0.5f, (min.Y + max.Y) * 0.5f), ImGui.ColorConvertFloat4ToU32(Theme.Accent));
    }

    private static void DrawGrip(ImDrawListPtr drawList, Vector2 centre, uint color) {
        for (var offsetX = -1; offsetX <= 1; offsetX += 2) {
            for (var offsetY = -1; offsetY <= 1; offsetY++) {
                drawList.AddCircleFilled(centre + new Vector2(offsetX * 2.8f, offsetY * 4.6f), 1.7f, color, 8);
            }
        }
    }
}
