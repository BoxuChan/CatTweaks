using System.Numerics;

using Dalamud.Bindings.ImGui;

namespace CatTweaks.UI;

internal static class Theme {
    internal static readonly Vector4 Accent = new(0.80f, 0.64f, 0.98f, 1f);
    internal static readonly Vector4 Primary = new(0.42f, 0.25f, 0.62f, 1f);
    internal static readonly Vector4 PrimaryHover = new(0.53f, 0.33f, 0.76f, 1f);
    internal static readonly Vector4 Muted = new(0.64f, 0.58f, 0.74f, 1f);
    internal static readonly Vector4 Good = new(0.35f, 0.85f, 0.55f, 1f);
    internal static readonly Vector4 Warn = new(0.95f, 0.80f, 0.40f, 1f);
    internal static readonly Vector4 Dark = new(0.16f, 0.11f, 0.24f, 0.90f);
    internal static readonly Vector4 Danger = new(0.62f, 0.20f, 0.26f, 0.90f);
    internal static readonly Vector4 NewTag = new(1f, 0.55f, 0.30f, 1f);

    private static readonly (ImGuiCol Col, Vector4 Color)[] Colours = {
        (ImGuiCol.Text, new Vector4(0.94f, 0.92f, 0.98f, 1f)),
        (ImGuiCol.TextDisabled, new Vector4(0.58f, 0.52f, 0.68f, 1f)),
        (ImGuiCol.WindowBg, new Vector4(0.08f, 0.06f, 0.12f, 1f)),
        (ImGuiCol.ChildBg, new Vector4(0.06f, 0.045f, 0.10f, 1f)),
        (ImGuiCol.PopupBg, new Vector4(0.10f, 0.07f, 0.16f, 0.98f)),
        (ImGuiCol.Border, new Vector4(0.45f, 0.30f, 0.65f, 0.70f)),
        (ImGuiCol.FrameBg, new Vector4(0.16f, 0.11f, 0.24f, 0.90f)),
        (ImGuiCol.FrameBgHovered, new Vector4(0.24f, 0.16f, 0.36f, 0.90f)),
        (ImGuiCol.FrameBgActive, new Vector4(0.30f, 0.20f, 0.44f, 0.95f)),
        (ImGuiCol.TitleBg, new Vector4(0.14f, 0.09f, 0.22f, 1f)),
        (ImGuiCol.TitleBgActive, new Vector4(0.26f, 0.15f, 0.40f, 1f)),
        (ImGuiCol.TitleBgCollapsed, new Vector4(0.12f, 0.08f, 0.18f, 1f)),
        (ImGuiCol.Button, new Vector4(0.42f, 0.25f, 0.62f, 0.85f)),
        (ImGuiCol.ButtonHovered, new Vector4(0.53f, 0.33f, 0.76f, 0.95f)),
        (ImGuiCol.ButtonActive, new Vector4(0.34f, 0.19f, 0.52f, 1f)),
        (ImGuiCol.Header, new Vector4(0.36f, 0.21f, 0.54f, 0.55f)),
        (ImGuiCol.HeaderHovered, new Vector4(0.48f, 0.30f, 0.70f, 0.75f)),
        (ImGuiCol.HeaderActive, new Vector4(0.40f, 0.24f, 0.60f, 0.95f)),
        (ImGuiCol.Separator, new Vector4(0.45f, 0.30f, 0.65f, 0.45f)),
        (ImGuiCol.CheckMark, new Vector4(0.82f, 0.66f, 1.00f, 1f)),
        (ImGuiCol.SliderGrab, new Vector4(0.55f, 0.35f, 0.80f, 1f)),
        (ImGuiCol.SliderGrabActive, new Vector4(0.68f, 0.46f, 0.92f, 1f)),
        (ImGuiCol.ScrollbarBg, new Vector4(0.08f, 0.06f, 0.12f, 0.90f)),
        (ImGuiCol.ScrollbarGrab, new Vector4(0.36f, 0.21f, 0.54f, 0.90f)),
        (ImGuiCol.ScrollbarGrabHovered, new Vector4(0.46f, 0.28f, 0.68f, 0.95f)),
        (ImGuiCol.ScrollbarGrabActive, new Vector4(0.54f, 0.34f, 0.78f, 1f)),
        (ImGuiCol.ResizeGrip, new Vector4(0.42f, 0.25f, 0.62f, 0.50f)),
        (ImGuiCol.ResizeGripHovered, new Vector4(0.53f, 0.33f, 0.76f, 0.80f)),
        (ImGuiCol.ResizeGripActive, new Vector4(0.60f, 0.40f, 0.86f, 1f))
    };

    internal static void Push() {
        foreach (var (col, color) in Colours) {
            ImGui.PushStyleColor(col, color);
        }
    }

    internal static void PushRounding() {
        ImGui.PushStyleVar(ImGuiStyleVar.WindowRounding, 8f);
        ImGui.PushStyleVar(ImGuiStyleVar.ChildRounding, 6f);
        ImGui.PushStyleVar(ImGuiStyleVar.FrameRounding, 5f);
        ImGui.PushStyleVar(ImGuiStyleVar.PopupRounding, 6f);
        ImGui.PushStyleVar(ImGuiStyleVar.GrabRounding, 5f);
    }

    internal static void PopRounding() => ImGui.PopStyleVar(5);

    internal static void Pop() {
        ImGui.PopStyleColor(Colours.Length);
    }
}
