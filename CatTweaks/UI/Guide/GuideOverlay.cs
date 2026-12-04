using System;
using System.Numerics;

using Dalamud.Bindings.ImGui;
using Dalamud.Interface;
using Dalamud.Interface.Windowing;

namespace CatTweaks.UI;

internal sealed class GuideOverlay : Window {
    private const float CardWidth = 340f;

    internal GuideOverlay() : base("Cat Tweaks Guide###CatTweaksGuide", ImGuiWindowFlags.NoTitleBar | ImGuiWindowFlags.NoResize | ImGuiWindowFlags.NoMove | ImGuiWindowFlags.NoCollapse | ImGuiWindowFlags.NoScrollbar | ImGuiWindowFlags.AlwaysAutoResize | ImGuiWindowFlags.NoSavedSettings, true) {
        RespectCloseHotkey = false;
        IsOpen = true;
    }

    public override bool DrawConditions() => Guide.Active && (Guide.Current.Key.Length == 0 || Guide.TryGetTarget(out _, out _));

    public override void PreDraw() {
        ImGui.PushStyleVar(ImGuiStyleVar.WindowBorderSize, 1.5f);
        ImGui.PushStyleVar(ImGuiStyleVar.WindowPadding, new Vector2(18f, 16f));
        Theme.Push();
        ImGui.PushStyleColor(ImGuiCol.Border, Theme.Accent);

        var display = ImGui.GetIO().DisplaySize;
        Vector2 pos;
        Vector2 pivot;

        if (Guide.TryGetTarget(out var min, out var max)) {
            var (bMin, bMax) = Guide.Bounds;
            var y = Math.Clamp((min.Y + max.Y) * 0.5f, 150f, Math.Max(150f, display.Y - 150f));

            if (bMax.X + CardWidth + 40f < display.X) {
                pos = new Vector2(bMax.X + 14f, y);
                pivot = new Vector2(0f, 0.5f);
            } else if (bMin.X - CardWidth - 40f > 0f) {
                pos = new Vector2(bMin.X - 14f, y);
                pivot = new Vector2(1f, 0.5f);
            } else {
                var below = max.Y + 220f < display.Y;
                pos = new Vector2(Math.Clamp(min.X, 10f, Math.Max(10f, display.X - CardWidth - 40f)), below ? max.Y + 16f : min.Y - 16f);
                pivot = below ? Vector2.Zero : new Vector2(0f, 1f);
            }
        } else {
            pos = display * 0.5f;
            pivot = new Vector2(0.5f, 0.5f);
        }

        ImGui.SetNextWindowPos(pos, ImGuiCond.Always, pivot);
        ImGui.SetNextWindowFocus();
    }

    public override void PostDraw() {
        ImGui.PopStyleColor();
        Theme.Pop();
        ImGui.PopStyleVar(2);
    }

    public override void Draw() {
        if (Guide.TryGetTarget(out var min, out var max)) {
            var list = ImGui.GetForegroundDrawList();
            var pulse = 4f + 3f * (float)Math.Sin(ImGui.GetTime() * 4.0);
            var pad = new Vector2(pulse, pulse);
            var accent = Theme.Accent;

            list.AddRect(min - pad, max + pad, ImGui.ColorConvertFloat4ToU32(accent), ImGui.GetStyle().FrameRounding, ImDrawFlags.None, 3f);
            list.AddRect(min - pad - new Vector2(4f, 4f), max + pad + new Vector2(4f, 4f), ImGui.ColorConvertFloat4ToU32(accent with { W = 0.35f }), ImGui.GetStyle().FrameRounding, ImDrawFlags.None, 2f);
        }

        var step = Guide.Current;

        ImGui.PushTextWrapPos(ImGui.GetCursorPosX() + CardWidth - 36f);
        ImGui.TextColored(Theme.Accent, step.Title);
        ImGui.Spacing();
        ImGui.TextUnformatted(step.Body);
        ImGui.PopTextWrapPos();

        ImGui.Spacing();

        var drawList = ImGui.GetWindowDrawList();
        var cursorPos = ImGui.GetCursorScreenPos();

        for (var i = 0; i < Guide.Steps.Length; i++) {
            var isCurrent = i == Guide.Index;
            drawList.AddCircleFilled(new Vector2(cursorPos.X + 6f + i * 14f, cursorPos.Y + 7f), isCurrent ? 5f : 3.5f, ImGui.ColorConvertFloat4ToU32(isCurrent ? Theme.Accent : Theme.Muted), 12);
        }

        ImGui.Dummy(new Vector2(Guide.Steps.Length * 14f, 14f));
        ImGui.Spacing();

        var last = Guide.Index == Guide.Steps.Length - 1;
        var buttonHeight = ImGui.GetFrameHeight() * 1.25f;

        if (Guide.Index > 0) {
            if (Widgets.IconButton("tb", FontAwesomeIcon.ArrowLeft, "Back", new Vector2(90f, buttonHeight), Theme.Dark)) {
                Guide.Back();
            }

            ImGui.SameLine();
        }

        if (Widgets.IconButton("tn", last ? FontAwesomeIcon.Check : FontAwesomeIcon.ArrowRight, last ? "Finish" : "Next", new Vector2(110f, buttonHeight), Theme.Primary)) {
            Guide.Next();
        }

        if (!last) {
            ImGui.SameLine();

            if (Widgets.IconButton("ts", FontAwesomeIcon.Times, "Skip", new Vector2(90f, buttonHeight), Theme.Dark)) {
                Guide.Stop();
            }
        }
    }
}
