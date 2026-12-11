using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Numerics;
using System.Text;

using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Components;

namespace CatTweaks.UI;

internal sealed partial class Menu {
    internal static void OpenUrl(string url) {
        try {
            Process.Start(new ProcessStartInfo(url) {
                UseShellExecute = true
            });
        } catch { }
    }

    internal static bool FeatureCheckbox(string id, string label, string desc, ref bool value, Action? trailing = null) {
        var changed = false;

        ImGui.PushStyleVar(ImGuiStyleVar.ItemSpacing, new Vector2(8, ImGui.GetStyle().ItemSpacing.Y));

        if (ImGui.Checkbox(id, ref value)) {
            changed = true;
        }

        ImGui.PopStyleVar();
        ImGui.SameLine();
        ImGui.TextUnformatted(label);

        if (ImGui.IsItemClicked()) {
            value = !value;
            changed = true;
        }

        ImGui.SameLine();
        ImGuiComponents.HelpMarker(desc);

        if (trailing != null) {
            ImGui.SameLine();
            trailing();
        }

        ImGui.Spacing();
        ImGui.Spacing();

        return changed;
    }

    internal static void SectionHeader(string text) {
        var width = ImGui.GetContentRegionAvail().X;
        var textWidth = ImGui.CalcTextSize(text).X;

        ImGui.SetCursorPosX(ImGui.GetCursorPosX() + (width - textWidth) * 0.5f);
        ImGui.TextColored(Theme.Accent, text);

        ImGui.Separator();
        ImGui.Spacing();
        ImGui.Spacing();
    }

    internal static void Gap() => ImGui.Dummy(new Vector2(0f, Widgets.SectionGap));

    internal static void Heading(string text) {
        ImGui.Spacing();
        ImGui.Spacing();
        ImGui.TextColored(Theme.Accent, text);
        ImGui.Separator();
        ImGui.Spacing();
    }

    internal static void Heading(string text, bool isNew) {
        ImGui.Spacing();
        ImGui.Spacing();

        var position = ImGui.GetCursorScreenPos();
        ImGui.TextColored(Theme.Accent, text);

        if (isNew) {
            ImGui.GetWindowDrawList().AddText(position with { X = position.X + ImGui.CalcTextSize(text).X + 8f }, ImGui.ColorConvertFloat4ToU32(Theme.NewTag), "NEW!");
        }

        ImGui.Separator();
        ImGui.Spacing();
    }

    internal static void AccentLabel(string text, bool isNew) {
        var position = ImGui.GetCursorScreenPos();

        ImGui.TextColored(Theme.Accent, text);

        if (isNew) {
            ImGui.GetWindowDrawList().AddText(position with { X = position.X + ImGui.CalcTextSize(text).X + 8f }, ImGui.ColorConvertFloat4ToU32(Theme.NewTag), "NEW!");
        }
    }

    internal static void Text(string text) => ImGui.TextWrapped(text);

    private static IEnumerable<string> WrapText(string text, float maxWidth) {
        var line = new StringBuilder();

        foreach (var word in text.Split(' ')) {
            var test = line.Length == 0 ? word : line + " " + word;

            if (ImGui.CalcTextSize(test).X > maxWidth && line.Length > 0) {
                yield return line.ToString();
                line.Clear();
                line.Append(word);
            } else {
                if (line.Length > 0) {
                    line.Append(' ');
                }

                line.Append(word);
            }
        }

        if (line.Length > 0) {
            yield return line.ToString();
        }
    }
}
