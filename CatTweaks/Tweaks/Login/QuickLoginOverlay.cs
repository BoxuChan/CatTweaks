using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Numerics;

using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Utility.Raii;
using Dalamud.Interface.Windowing;
using Dalamud.Interface.ManagedFontAtlas;
using Dalamud.Interface.Utility;

using ECommons.DalamudServices;

using CatTweaks.Helpers;
using CatTweaks.UI;

namespace CatTweaks.Tweaks.Login;

internal sealed class QuickLoginOverlay : Window {
    private const float ButtonWidth = 200f;

    private const ImGuiWindowFlags BaseFlags = ImGuiWindowFlags.AlwaysAutoResize | ImGuiWindowFlags.NoCollapse | ImGuiWindowFlags.NoTitleBar | ImGuiWindowFlags.NoFocusOnAppearing | ImGuiWindowFlags.NoSavedSettings | ImGuiWindowFlags.NoScrollbar | ImGuiWindowFlags.NoNav;

    private readonly QuickLoginSettings _settings;
    private readonly CharacterRegistry _registry;
    private readonly LoginEngine _engine;
    private readonly Func<bool> _isOverlayActive;
    private readonly Action _save;
    private readonly Action _openSettings;
    private Vector2 _lastAnchor;
    private bool _hasAnchor;

    private const float TitleSize = 18f;
    private IFontHandle? _titleFont;

    private bool _applySavedPosition = true;
    private bool _resetPosition;
    private bool _userDragged;

    internal QuickLoginOverlay(QuickLoginSettings settings, CharacterRegistry reg, LoginEngine engine, Func<bool> active, Action save, Action openUi) : base("Cat Tweaks QuickLogin##CatTweaksQuickLogin", BaseFlags | ImGuiWindowFlags.NoMove, true) {
        _settings = settings;
        _registry = reg;
        _engine = engine;
        _isOverlayActive = active;
        _save = save;
        _openSettings = openUi;

        RespectCloseHotkey = false;
        BgAlpha = 0.92f;
        IsOpen = true;
    }

    private bool _focusOnce;

    public override bool DrawConditions() {
        var shown = (_isOverlayActive() || _engine.PendingVisit != null) && LobbyScreens.IsOnTitleOrLoginScreens();

        if (!shown) {
            _focusOnce = false;
        }

        return shown;
    }

    internal void RequestResetPosition() => _resetPosition = true;
    private Vector2 DefaultPosition() => _lastAnchor with { Y = _lastAnchor.Y - 40f * ImGuiHelpers.GlobalScale };

    public override void PreDraw() {
        if (!_focusOnce && !ImGui.IsAnyItemActive() && !ImGui.GetIO().WantTextInput) {
            ImGui.SetNextWindowFocus();
            _focusOnce = true;
        }

        Flags = _settings.OverlayMovable ? BaseFlags : BaseFlags | ImGuiWindowFlags.NoMove;

        ImGui.PushStyleVar(ImGuiStyleVar.WindowRounding, 10f);
        ImGui.PushStyleVar(ImGuiStyleVar.WindowBorderSize, 1.5f);
        ImGui.PushStyleVar(ImGuiStyleVar.WindowPadding, new Vector2(12f, 10f));
        ImGui.PushStyleVar(ImGuiStyleVar.ItemSpacing, new Vector2(6f, 5f));
        ImGui.PushStyleVar(ImGuiStyleVar.FramePadding, Widgets.RowSpacing);
        Theme.Push();
        Theme.PushRounding();
        ImGui.PushStyleColor(ImGuiCol.Border, Theme.Accent);
        ImGui.PushStyleColor(ImGuiCol.WindowBg, new Vector4(0.08f, 0.06f, 0.12f, 0.97f));

        if (TryGetTitleAnchor(out var anchor)) {
            _lastAnchor = anchor;
            _hasAnchor = true;
        } else if (!_hasAnchor) {
            var displaySize = ImGui.GetIO().DisplaySize;
            _lastAnchor = new Vector2(displaySize.X * 0.5f, displaySize.Y * 0.72f);
        }

        if (_resetPosition) {
            _resetPosition = false;
            _applySavedPosition = true;
            ImGui.SetNextWindowPos(DefaultPosition(), ImGuiCond.Always, new Vector2(0.5f, 0f));

            return;
        }

        if (_settings.OverlayHasPos) {
            if (_applySavedPosition) {
                _applySavedPosition = false;
                var display = ImGui.GetIO().DisplaySize;
                var x = Math.Clamp(_settings.OverlayX, 0f, Math.Max(0f, display.X - 80f));
                var y = Math.Clamp(_settings.OverlayY, 0f, Math.Max(0f, display.Y - 40f));
                ImGui.SetNextWindowPos(new Vector2(x, y), ImGuiCond.Always, Vector2.Zero);
            }

            return;
        }

        if (!_userDragged) {
            ImGui.SetNextWindowPos(DefaultPosition(), ImGuiCond.Always, new Vector2(0.5f, 0f));
        }
    }

    public override void PostDraw() {
        ImGui.PopStyleColor(2);
        Theme.PopRounding();
        Theme.Pop();
        ImGui.PopStyleVar(5);
    }

    private static unsafe bool TryGetTitleAnchor(out Vector2 anchor) {
        anchor = default;

        if (!AddonHelpers.Ready("_TitleMenu", out var addon)) {
            return false;
        }

        var top = float.MaxValue;
        var centerSum = 0f;
        var count = 0;
        var scale = addon->Scale <= 0f ? 1f : addon->Scale;

        for (uint id = 4; id <= 9; id++) {
            var button = addon->GetComponentButtonById(id);

            if (button == null || button->OwnerNode == null) {
                continue;
            }

            ref var node = ref button->OwnerNode->AtkResNode;

            if (!node.IsVisible()) {
                continue;
            }

            top = Math.Min(top, node.ScreenY);
            centerSum += node.ScreenX + node.Width * scale * 0.5f;
            count++;
        }

        if (count == 0) {
            return false;
        }

        anchor = new Vector2(centerSum / count, top - 10f);
        return true;
    }

    public override void Draw() {
        DrawContent();
        TrackPosition();
    }

    private void TrackPosition() {
        if (!_settings.OverlayMovable) {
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

        if (_settings.OverlayHasPos && Math.Abs(windowPos.X - _settings.OverlayX) < 0.5f && Math.Abs(windowPos.Y - _settings.OverlayY) < 0.5f) {
            return;
        }

        _settings.OverlayX = windowPos.X;
        _settings.OverlayY = windowPos.Y;
        _settings.OverlayHasPos = true;
        _save();
    }

    private void DrawContent() {
        var onChars = LobbyScreens.IsInCharSelect() && !_engine.IsBusy;
        var rows = BuildRowData(onChars ? LobbyScreens.ConnectedWorlds() : null);
        var byRegion = _settings.Layout == LoginLayout.ByRegion;
        var tagWidth = byRegion && rows.Count > 0 ? rows.Select(row => ImGui.CalcTextSize(row.Tag).X).Max() + 16f : 0f;
        var contentWidth = Math.Max(Math.Max(tagWidth + ButtonWidth, TitleWidth()), 250f);

        ImGui.Dummy(new Vector2(contentWidth, 0f));
        ImGui.SetCursorPosY(ImGui.GetStyle().WindowPadding.Y);

        DrawHeader(contentWidth);

        if (_engine.PendingVisit != null) {
            DrawVisitChoice(_engine.PendingVisit, contentWidth);
            return;
        }

        if (_engine.IsBusy) {
            DrawCentredText(string.IsNullOrEmpty(_engine.StatusText) ? "Quick Login is running..." : _engine.StatusText, contentWidth, Rows.WhiteColour);
            DrawCentredText("Hold Shift or press the button to cancel.", contentWidth, Theme.Muted);
            ImGui.Spacing();

            if (ImGui.Button("Stop", new Vector2(contentWidth, 0))) {
                _engine.Cancel();
            }

            return;
        }

        if (rows.Count == 0) {
            if (onChars) {
                DrawCentredText("No pinned characters on this datacenter.", contentWidth, Theme.Warn);
            } else {
                DrawCentredText("No pinned characters yet", contentWidth, Theme.Warn);
                DrawCentredText("Click the title above to open Quick Login and pin some.", contentWidth, Theme.Muted);
            }
        } else {
            for (var i = 0; i < rows.Count; i++) {
                ImGui.PushID($"row{i}");
                DrawRow(rows[i], i, rows.Count, contentWidth, tagWidth);
                ImGui.PopID();
            }
        }

        if (!string.IsNullOrEmpty(_engine.StatusText)) {
            ImGui.Spacing();
            ImGui.Separator();
            ImGui.Spacing();

            DrawCentredText(_engine.StatusText, contentWidth, _engine.StatusText.StartsWith("Scan Finished", StringComparison.Ordinal) ? Theme.Good : Theme.Warn);
        }

        if (onChars) {
            ImGui.Spacing();
            ImGui.Separator();
            ImGui.Spacing();

            if (ImGui.Button("Back to title screen", new Vector2(contentWidth, 0))) {
                _engine.ReturnToTitle();
            }
        }
    }

    private void DrawVisitChoice(CharRef target, float width) {
        var home = WorldInfo.GetWorldName(target.HomeWorld);
        var visit = _engine.VisitWorldName(target);

        DrawCentredText($"{target.Name} is currently visiting {visit}.", width, Rows.WhiteColour);
        ImGui.Spacing();

        if (ImGui.Button($"Log on {visit}##visitstay", new Vector2(width, 0f))) {
            _engine.ResolveVisit(false);
        }

        if (ImGui.Button($"Return to {home} ({WorldInfo.GetDataCenter(target.HomeWorld).nameDC})##visithome", new Vector2(width, 0f))) {
            _engine.ResolveVisit(true);
        }

        ImGui.Spacing();

        if (ImGui.Button("Cancel##visitcancel", new Vector2(width, 0f))) {
            _engine.ResolveVisit(null);
        }
    }

    private static void DrawCentredText(string text, float width, Vector4 colour) {
        var startX = ImGui.GetCursorPosX();

        void Line(string lineText) {
            ImGui.SetCursorPosX(startX + Math.Max(0f, (width - ImGui.CalcTextSize(lineText).X) * 0.5f));
            ImGui.TextColored(colour, lineText);
        }

        foreach (var paragraph in text.Split('\n')) {
            var line = string.Empty;

            foreach (var word in paragraph.Split(' ')) {
                var test = line.Length == 0 ? word : line + " " + word;

                if (line.Length > 0 && ImGui.CalcTextSize(test).X > width) {
                    Line(line);
                    line = word;
                }else {
                    line = test;
                }
            }

            Line(line);
        }
    }

    private List<(string Tag, string Id, List<CharRef> Chars)> BuildRowData(HashSet<ushort>? worlds) {
        var rows = new List<(string Tag, string Id, List<CharRef> Chars)>();

        switch (_settings.Layout) {
            case LoginLayout.CustomOrder:
                if (_settings.PinnedCustom.Count > 0) {
                    rows.Add((string.Empty, "all", _settings.PinnedCustom));
                }

                break;

            case LoginLayout.CustomGroups:
                for (var i = 0; i < _settings.Groups.Count; i++) {
                    if (_settings.Groups[i].Members.Count > 0) {
                        rows.Add((_settings.Groups[i].Name, $"g{i}", _settings.Groups[i].Members));
                    }
                }

                break;

            default:
                foreach (var region in WorldInfo.RegionOrder) {
                    var list = _registry.PinnedFor(region);

                    if (list.Count > 0) {
                        rows.Add(($"[{region}]", region.ToString(), list));
                    }
                }

                break;
        }

        if (worlds != null && worlds.Count > 0) {
            rows = rows.Select(row => row with { Chars = row.Chars.Where(character => worlds.Contains(character.HomeWorld)).ToList() }).Where(row => row.Chars.Count > 0).ToList();
        }

        return rows;
    }

    private string BoldFontPath => Path.Combine(Svc.PluginInterface.AssemblyLocation.DirectoryName!, "Assets", "YourFont-Bold.ttf");

    private IFontHandle TitleFont => _titleFont ??= Svc.PluginInterface.UiBuilder.FontAtlas.NewDelegateFontHandle(fontArgs =>
        fontArgs.OnPreBuild(toolkit => {
            if (File.Exists(BoldFontPath)) {
                toolkit.AddFontFromFile(BoldFontPath, new SafeFontConfig { SizePx = TitleSize });
            } else {
                toolkit.AddDalamudDefaultFont(TitleSize);
            }
        })
    );

    internal void DisposeFonts() => _titleFont?.Dispose();

    private Vector2 MeasureTitle(string title) {
        if (!TitleFont.Available) {
            return ImGui.CalcTextSize(title);
        }

        using (TitleFont.Push()) {
            return ImGui.CalcTextSize(title);
        }
    }

    private float TitleWidth() => MeasureTitle("Cat Tweaks - QuickLogin").X + 40f + (_settings.SeenNew ? 0f : ImGui.CalcTextSize("NEW!").X + 8f);

    private void DrawHeader(float width) {
        const string title = "Cat Tweaks • Quick Login";

        var textSize = MeasureTitle(title);
        var height = MathF.Round(textSize.Y);
        var origin = new Vector2(MathF.Round(ImGui.GetCursorScreenPos().X), MathF.Round(ImGui.GetCursorScreenPos().Y));
        var hovered = ImGui.IsWindowHovered() && ImGui.IsMouseHoveringRect(origin, origin + new Vector2(width, height));
        var colour = ImGui.ColorConvertFloat4ToU32(hovered ? Rows.WhiteColour : Theme.Accent);
        var position = origin with { X = MathF.Round(origin.X + Math.Max(0f, (width - textSize.X) * 0.5f)) };
        var list = ImGui.GetWindowDrawList();

        if (TitleFont.Available) {
            using (TitleFont.Push()) {
                list.AddText(ImGui.GetFont(), ImGui.GetFontSize(), position, colour, title);
            }
        } else {
            list.AddText(position, colour, title);
        }

        ImGui.SetCursorScreenPos(origin);

        if (ImGui.InvisibleButton("##header", new Vector2(width, height))) {
            _openSettings();
        }

        if (ImGui.IsItemHovered()) {
            ImGui.SetTooltip("Open Quick Login Settings");
        }

        if (!_settings.SeenNew) {
            const string newTag = "NEW!";

            var newTagSize = ImGui.CalcTextSize(newTag);
            var newTagMin = new Vector2(position.X + textSize.X + 8f, origin.Y + Math.Max(0f, (height - newTagSize.Y) * 0.5f));

            list.AddText(newTagMin, ImGui.ColorConvertFloat4ToU32(Theme.NewTag), newTag);

            if (ImGui.IsWindowHovered() && ImGui.IsMouseHoveringRect(newTagMin, newTagMin + newTagSize)) {
                ImGui.SetTooltip("New features! Open Quick Login Settings to try Visiting Another World, the Service Account picker and the maintenance option.");
            }
        }

        ImGui.Spacing();
        ImGui.Separator();
        ImGui.Spacing();
    }

    private void DrawRow((string Tag, string Id, List<CharRef> Chars) row, int index, int count, float contentWidth, float tagWidth) {
        var layout = _settings.Layout;
        var byRegion = layout == LoginLayout.ByRegion;
        var frameHeight = ImGui.GetFrameHeight();
        var width = byRegion ? contentWidth - tagWidth : contentWidth;

        if (layout == LoginLayout.CustomGroups) {
            var tag = string.IsNullOrWhiteSpace(row.Tag) ? "Unnamed Group" : row.Tag;
            var tagTextWidth = ImGui.CalcTextSize(tag).X;

            ImGui.SetCursorPosX(ImGui.GetCursorPosX() + Math.Max(0f, (contentWidth - tagTextWidth) * 0.5f));
            ImGui.TextColored(Theme.Accent, tag);
        }

        var startX = ImGui.GetCursorPosX();

        if (_settings.UseDropdown && row.Chars.Count > 1) {
            var startY = ImGui.GetCursorPosY();

            if (byRegion) {
                ImGui.SetCursorPos(new Vector2(startX + 2f, startY + (frameHeight - ImGui.GetTextLineHeight()) * 0.5f));
                ImGui.TextColored(Theme.Muted, row.Tag);
                ImGui.SetCursorPos(new Vector2(startX + tagWidth, startY));
            }

            ImGui.SetNextItemWidth(width);

            using var combo = ImRaii.Combo("##combo", "Select a character...");

            if (combo) {
                foreach (var chara in row.Chars) {
                    if (ImGui.Selectable(chara.Label)) {
                        _engine.StartLogin(chara, _settings.VisitBehaviour);
                    }
                }
            }
        } else {
            for (var i = 0; i < row.Chars.Count; i++) {
                var startY = ImGui.GetCursorPosY();

                if (byRegion) {
                    if (i == 0) {
                        ImGui.SetCursorPos(new Vector2(startX + 2f, startY + (frameHeight - ImGui.GetTextLineHeight()) * 0.5f));
                        ImGui.TextColored(Theme.Muted, row.Tag);
                    }

                    ImGui.SetCursorPos(new Vector2(startX + tagWidth, startY));
                }

                if (ImGui.Button($"{row.Chars[i].Label}##btn{i}", new Vector2(width, 0f))) {
                    _engine.StartLogin(row.Chars[i], _settings.VisitBehaviour);
                }
            }
        }

        if (index < count - 1) {
            ImGui.Spacing();
            ImGui.Dummy(new Vector2(0f, 0f));
        }
    }
}
