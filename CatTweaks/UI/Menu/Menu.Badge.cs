using System;
using System.IO;
using System.Numerics;

using Dalamud.Bindings.ImGui;
using Dalamud.Interface;
using Dalamud.Interface.Textures;
using Dalamud.Interface.Textures.TextureWraps;
using Dalamud.Interface.Utility.Raii;

using CatTweaks.Helpers;

namespace CatTweaks.UI;

internal sealed partial class Menu {
    private const float BadgeSize = 36f;
    private const float BadgePadRight = 20f;
    private const float BadgePadBottom = 8f;

    private bool _showBadgePopup;
    private bool _badgePopupOpen;
    private ISharedImmediateTexture? _badgeIcon;
    private ISharedImmediateTexture? _badgeGreyIcon;

    private static Vector2 CalcBadgeScreenPos(Vector2 pos, Vector2 size) => new(pos.X + size.X - BadgeSize - BadgePadRight, pos.Y + size.Y - BadgeSize - BadgePadBottom);

    private void DrawBadgeButton(Vector2 childPos, Vector2 childSize, SupporterInfo? info) {
        ImGui.SetCursorScreenPos(CalcBadgeScreenPos(childPos, childSize));
        var clicked = ImGui.InvisibleButton("##BadgeOverlay", new Vector2(BadgeSize, BadgeSize));
        var hovered = ImGui.IsItemHovered();

        if (info != null) {
            if (clicked) {
                _showBadgePopup = true;
            }

            if (hovered) {
                using var tip = ImRaii.Tooltip();
                ImGui.TextUnformatted($"Cat Tweaks Supporter  |  {info.Nickname}");
            }
        }
        else {
            if (clicked) {
                OpenUrl("https://ko-fi.com/boxu_chan");
            }

            if (hovered) {
                ImGui.SetMouseCursor(ImGuiMouseCursor.Hand);

                using var tip = ImRaii.Tooltip();
                ImGui.TextUnformatted("You aren't a Cat Tweaks Supporter!");
            }
        }
    }

    private void DrawBadgeImage(Vector2 childPos, Vector2 childSize, SupporterInfo? info) {
        var directory = _pluginInterface.AssemblyLocation.DirectoryName!;
        var isSupporter = info != null;

        if (isSupporter && _badgeIcon == null) {
            var path = Path.Combine(directory, "badge.png");

            if (File.Exists(path)) {
                try {
                    _badgeIcon = _textureProvider.GetFromFile(path);
                } catch { }
            }
        }
        else if (!isSupporter && _badgeGreyIcon == null) {
            var path = Path.Combine(directory, "badge_grey.png");

            if (File.Exists(path)) {
                try {
                    _badgeGreyIcon = _textureProvider.GetFromFile(path);
                } catch { }
            }
        }

        var screenPos = CalcBadgeScreenPos(childPos, childSize);
        IDalamudTextureWrap? wrap = null;

        if (isSupporter) {
            _badgeIcon?.TryGetWrap(out wrap, out _);
        } else {
            _badgeGreyIcon?.TryGetWrap(out wrap, out _);
        }

        var drawList = ImGui.GetWindowDrawList();
        drawList.PushClipRect(childPos, childPos + childSize, false);

        var mouse = ImGui.GetIO().MousePos;
        var hovered = mouse.X >= screenPos.X && mouse.X <= screenPos.X + BadgeSize && mouse.Y >= screenPos.Y && mouse.Y <= screenPos.Y + BadgeSize;

        if (wrap != null) {
            var end = screenPos + new Vector2(BadgeSize, BadgeSize);
            drawList.AddImage(wrap.Handle, screenPos, end, Vector2.Zero, Vector2.One, 0xFFFFFFFF);

            if (isSupporter && hovered) {
                drawList.AddImage(wrap.Handle, screenPos, end, Vector2.Zero, Vector2.One, 0x66FFFFFF);
            }
        } else {
            var starCol = isSupporter ? (hovered ? 0xFF44DDFF : 0xFF22BBEE) : 0xFF888888;
            drawList.AddText(ImGui.GetFont(), BadgeSize, screenPos, starCol, "★");
        }

        drawList.PopClipRect();
    }

    private void DrawBadgePopup() {
        var info = _supporter();

        if (info == null) {
            return;
        }

        if (_showBadgePopup) {
            ImGui.OpenPopup("##BadgePopup");
            _showBadgePopup = false;
            _badgePopupOpen = true;
        }

        ImGui.SetNextWindowSize(new Vector2(400, 0), ImGuiCond.Always);

        if (!ImGui.BeginPopupModal("##BadgePopup", ref _badgePopupOpen, ImGuiWindowFlags.NoTitleBar | ImGuiWindowFlags.NoResize)) {
            return;
        }

        ImGui.Spacing();
        ImGui.PushStyleColor(ImGuiCol.Text, new Vector4(0.90f, 0.80f, 0.30f, 1f));

        var starIcon = FontAwesomeIcon.Star.ToIconString();
        float starWidth;

        using (_pluginInterface.UiBuilder.IconFontHandle.Push()) {
            starWidth = ImGui.CalcTextSize(starIcon).X;
        }

        const string titleLabel = " Special Thanks!";
        var avail = ImGui.GetContentRegionAvail().X;

        ImGui.SetCursorPosX(ImGui.GetCursorPosX() + (avail - (starWidth + ImGui.CalcTextSize(titleLabel).X + 4f)) * 0.5f);

        using (_pluginInterface.UiBuilder.IconFontHandle.Push()) {
            ImGui.TextUnformatted(starIcon);
        }

        ImGui.SameLine(0, 4f);
        ImGui.TextUnformatted(titleLabel);
        ImGui.PopStyleColor();
        ImGui.Spacing();

        var body = $"Hi there {info.Nickname}!～\n\n\n" + "Thank you so much for all of the feedback and the support you've given me, it truly helps in making this plugin better for everyone.\n\n\n\n" + "So.. This is a lil' badge as a small token of my gratitude and appreciation, thanks lots!～";

        foreach (var paragraph in body.Split('\n')) {
            if (paragraph.Length == 0) {
                ImGui.Spacing();
                continue;
            }

            foreach (var line in WrapText(paragraph, avail)) {
                ImGui.SetCursorPosX(ImGui.GetCursorPosX() + Math.Max(0f, (avail - ImGui.CalcTextSize(line).X) * 0.5f));
                ImGui.TextUnformatted(line);
            }
        }

        if (!string.IsNullOrWhiteSpace(info.Message) && !info.Message.Trim().Equals("N/A", StringComparison.OrdinalIgnoreCase)) {
            ImGui.Spacing();
            ImGui.Spacing();
            ImGui.Separator();
            ImGui.Spacing();

            ImGui.PushStyleColor(ImGuiCol.Text, new Vector4(0.65f, 0.65f, 0.90f, 0.90f));

            foreach (var line in WrapText($"“{info.Message.Trim()}”", avail)) {
                ImGui.SetCursorPosX(ImGui.GetCursorPosX() + Math.Max(0f, (avail - ImGui.CalcTextSize(line).X) * 0.5f));
                ImGui.TextUnformatted(line);
            }

            ImGui.PopStyleColor();
        }

        ImGui.Spacing();
        ImGui.Separator();
        ImGui.Spacing();

        const float closeWidth = 150f;
        ImGui.SetCursorPosX(ImGui.GetCursorPosX() + Math.Max(0f, (avail - closeWidth) * 0.5f));

        if (ImGui.Button("Close", new Vector2(closeWidth, 0))) {
            ImGui.CloseCurrentPopup();
        }

        ImGui.EndPopup();
    }
}
