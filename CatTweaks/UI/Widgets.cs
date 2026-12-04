using System;
using System.Collections.Generic;
using System.Numerics;

using Dalamud.Bindings.ImGui;
using Dalamud.Interface;
using Dalamud.Interface.Utility.Raii;

using ECommons.DalamudServices;

namespace CatTweaks.UI;

internal static class Widgets {
    internal const float SectionGap = 14f;
    internal static readonly Vector2 RowSpacing = new(8f, 4f);
    internal static float ButtonHeight => ImGui.GetFrameHeight() * 1.7f;

    internal static IDisposable Roomy(float x = 10f, float y = 6f) => ImRaii.PushStyle(ImGuiStyleVar.FramePadding, new Vector2(x, y));

    internal static bool IconButton(string id, FontAwesomeIcon icon, string label, Vector2 size, Vector4? colour = null) {
        var pos = ImGui.GetCursorScreenPos();

        if (size.X <= 0f) {
            size.X = ImGui.GetContentRegionAvail().X;
        }

        if (size.Y <= 0f) {
            size.Y = ButtonHeight;
        }

        var colors = 0;

        if (colour.HasValue) {
            var baseColour = colour.Value;
            ImGui.PushStyleColor(ImGuiCol.Button, baseColour);
            ImGui.PushStyleColor(ImGuiCol.ButtonHovered, baseColour + new Vector4(0.11f, 0.08f, 0.14f, 0f));
            ImGui.PushStyleColor(ImGuiCol.ButtonActive, baseColour - new Vector4(0.08f, 0.06f, 0.10f, 0f));
            colors = 3;
        }

        var clicked = ImGui.Button($"##{id}", size);


        if (colors > 0) {
            ImGui.PopStyleColor(colors);
        }

        var iconText = icon.ToIconString();
        var handle = Svc.PluginInterface.UiBuilder.IconFontHandle;

        float iconWidth;

        using (handle.Push()) {
            iconWidth = ImGui.CalcTextSize(iconText).X;
        }

        var textWidth = label.Length > 0 ? ImGui.CalcTextSize(label).X : 0f;
        var gap = label.Length > 0 ? 8f : 0f;
        var x = pos.X + (size.X - (iconWidth + gap + textWidth)) * 0.5f;
        var y = pos.Y + (size.Y - ImGui.GetTextLineHeight()) * 0.5f;
        var list = ImGui.GetWindowDrawList();
        var col = ImGui.GetColorU32(ImGuiCol.Text);

        using (var lockedFont = handle.Lock()) {
            list.AddText(lockedFont.ImFont, ImGui.GetFontSize(), new Vector2(x, y), col, iconText);
        }

        if (textWidth > 0f) {
            list.AddText(ImGui.GetFont(), ImGui.GetFontSize(), new Vector2(x + iconWidth + gap, y), col, label);
        }

        return clicked;
    }

    internal static int ModernCombo(string id, string preview, IReadOnlyList<string> items, float width = -1f) {
        var picked = -1;

        using var style = ImRaii.PushStyle(ImGuiStyleVar.FramePadding, new Vector2(12f, 7f)).Push(ImGuiStyleVar.WindowPadding, new Vector2(8f, 8f)).Push(ImGuiStyleVar.ItemSpacing, RowSpacing);

        ImGui.SetNextItemWidth(width);

        using var combo = ImRaii.Combo(id, preview);

        if (!combo) {
            return picked;
        }

        var height = ImGui.GetTextLineHeight() + 12f;

        for (var i = 0; i < items.Count; i++) {
            ImGui.PushID(i);

            if (ImGui.Selectable("##item", false, ImGuiSelectableFlags.None, new Vector2(0f, height))) {
                picked = i;
            }

            var min = ImGui.GetItemRectMin();
            ImGui.GetWindowDrawList().AddText(new Vector2(min.X + 12f, min.Y + (height - ImGui.GetTextLineHeight()) * 0.5f), ImGui.GetColorU32(ImGuiCol.Text), items[i]);
            ImGui.PopID();
        }

        return picked;
    }
}
