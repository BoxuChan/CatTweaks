using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;

using Dalamud.Bindings.ImGui;
using Dalamud.Interface;
using Dalamud.Interface.Utility.Raii;
using Dalamud.Interface.Windowing;

namespace CatTweaks.UI;

internal static class Toast {
    internal sealed record Card(string Id, string Title, string Text, (string Label, Action Click)[] Buttons) {
        internal long ClosedAt;
        internal long ExpiresAt;
        internal bool Example;
    }

    internal static readonly List<Card> Cards = new();

    internal static void Show(string id, string title, string text, params (string Label, Action Click)[] buttons) {
        Dismiss(id);
        Cards.Add(new Card(id, title, text, buttons));
    }

    internal static void Preview(string id, string title, string text, params string[] buttons) {
        var card = Cards.Find(existing => existing.Id == id);

        if (card == null) {
            card = new Card(id, title, text, buttons.Select(label => (label, (Action) (() => { }))).ToArray()) { Example = true };
            Cards.Add(card);
        }

        card.ExpiresAt = Environment.TickCount64 + 300;
    }

    internal static void Dismiss(string id) => Cards.RemoveAll(card => card.Id == id);

    internal static bool ResetRequested;
    internal const long FadeTime = 120;

    internal static float Alpha(Card card) {
        var now = Environment.TickCount64;
        return card.ClosedAt == 0 ? 1f : 1f - Math.Clamp((now - card.ClosedAt) / (float) FadeTime, 0f, 1f);
    }
}

internal sealed class ToastOverlay : Window {
    private const float CardWidth = 230f;
    private const ImGuiWindowFlags BaseFlags = ImGuiWindowFlags.NoTitleBar | ImGuiWindowFlags.NoResize | ImGuiWindowFlags.NoCollapse | ImGuiWindowFlags.NoScrollbar | ImGuiWindowFlags.AlwaysAutoResize | ImGuiWindowFlags.NoSavedSettings | ImGuiWindowFlags.NoFocusOnAppearing;

    private readonly Config _config;
    private readonly Action _save;
    private bool _applySavedPosition = true;
    private bool _userDragged;

    internal ToastOverlay(Config config, Action save) : base("Cat Tweaks Toast###CatTweaksToast", BaseFlags, true) {
        _config = config;
        _save = save;
        RespectCloseHotkey = false;
        IsOpen = true;
    }

    public override bool DrawConditions() {
        if (Toast.Cards.Count == 0) {
            _applySavedPosition = true;
            return false;
        }

        return true;
    }

    public override void PreDraw() {
        Flags = _config.ToastMovable ? BaseFlags : BaseFlags | ImGuiWindowFlags.NoMove;

        ImGui.PushStyleVar(ImGuiStyleVar.WindowRounding, 10f);
        ImGui.PushStyleVar(ImGuiStyleVar.WindowBorderSize, 1.5f);
        ImGui.PushStyleVar(ImGuiStyleVar.WindowPadding, new Vector2(12f, 10f));
        ImGui.PushStyleVar(ImGuiStyleVar.ItemSpacing, new Vector2(6f, 5f));
        ImGui.PushStyleVar(ImGuiStyleVar.Alpha, Toast.Cards.Max(card => Toast.Alpha(card)));
        Theme.Push();
        ImGui.PushStyleColor(ImGuiCol.Border, Theme.Accent);

        var display = ImGui.GetIO().DisplaySize;

        if (Toast.ResetRequested) {
            Toast.ResetRequested = false;
            _applySavedPosition = true;
            _config.ToastHasPos = false;
        }

        if (_config.ToastHasPos) {
            if (_applySavedPosition || !_config.ToastMovable) {
                _applySavedPosition = false;
                ImGui.SetNextWindowPos(new Vector2(Math.Clamp(_config.ToastX, 0f, Math.Max(0f, display.X - 80f)), Math.Clamp(_config.ToastY, 0f, Math.Max(0f, display.Y - 40f))), ImGuiCond.Always, Vector2.Zero);
            }

            return;
        }

        if (!_userDragged) {
            ImGui.SetNextWindowPos(new Vector2(display.X - 24f, 90f), ImGuiCond.Always, new Vector2(1f, 0f));
        }
    }

    public override void PostDraw() {
        ImGui.PopStyleColor();
        Theme.Pop();
        ImGui.PopStyleVar(5);
    }

    public override void Draw() {
        DrawCards();
        TrackPosition();
    }

    private void TrackPosition() {
        if (!_config.ToastMovable) {
            _userDragged = false;
            return;
        }

        if (ImGui.IsMouseDragging(ImGuiMouseButton.Left)) {
            if (ImGui.IsWindowHovered(ImGuiHoveredFlags.RootAndChildWindows)) {
                _userDragged = true;
            }

            return;
        }

        if (!_userDragged) {
            return;
        }

        _userDragged = false;

        var windowPos = ImGui.GetWindowPos();
        _config.ToastX = windowPos.X;
        _config.ToastY = windowPos.Y;
        _config.ToastHasPos = true;
        _save();
    }

    private void DrawCards() {
        var buttonSize = new Vector2((CardWidth - ImGui.GetStyle().ItemSpacing.X * 2f) / 3f, ImGui.GetFrameHeight() * 1.25f);
        var icons = new[] { FontAwesomeIcon.Check, FontAwesomeIcon.Clock, FontAwesomeIcon.Times };

        Toast.Cards.RemoveAll(card => card.ClosedAt != 0 && Environment.TickCount64 - card.ClosedAt > Toast.FadeTime || card.ExpiresAt != 0 && Environment.TickCount64 > card.ExpiresAt);

        foreach (var card in Toast.Cards.ToList()) {
            ImGui.PushID(card.Id);
            ImGui.PushTextWrapPos(ImGui.GetCursorPosX() + CardWidth);
            ImGui.TextColored(Theme.Accent, card.Title);
            ImGui.Separator();
            ImGui.TextUnformatted(card.Text);
            ImGui.PopTextWrapPos();
            ImGui.Spacing();

            ImGui.SetWindowFontScale(0.85f);

            using (ImRaii.Disabled(card.ClosedAt != 0)) {
                for (var i = 0; i < card.Buttons.Length; i++) {
                    if (i > 0) {
                        ImGui.SameLine();
                    }

                    if (Widgets.IconButton("toast" + i, icons[Math.Min(i, icons.Length - 1)], string.Empty, buttonSize, i == 0 ? Theme.Primary : Theme.Dark)) {
                        card.ClosedAt = card.Example ? 0 : Environment.TickCount64;
                        card.Buttons[i].Click();
                    }

                    if (ImGui.IsItemHovered(ImGuiHoveredFlags.AllowWhenDisabled)) {
                        ImGui.SetTooltip(card.Buttons[i].Label);
                    }
                }
            }

            ImGui.SetWindowFontScale(1f);
            ImGui.PopID();
        }
    }
}
