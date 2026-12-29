using System;
using System.Collections.Generic;
using System.IO;
using System.Numerics;

using Dalamud.Bindings.ImGui;
using Dalamud.Interface;
using Dalamud.Interface.Textures;
using Dalamud.Interface.Textures.TextureWraps;
using Dalamud.Interface.Utility.Raii;
using Dalamud.Interface.Windowing;
using Dalamud.Plugin;
using Dalamud.Plugin.Services;

using CatTweaks.Helpers;
using CatTweaks.Tweaks;

using Dalamud.Interface.Utility;

namespace CatTweaks.UI;

internal sealed partial class Menu : Window, IDisposable {
    private const string CommandsKey = "__Commands";
    private const string AboutKey = "__About";
    private const string GuideKey = "__Guide";
    private const string RepositoryKey = "__Repository";
    private const string RequirementsKey = "__Requirements";

    private readonly Config _config;
    private readonly IReadOnlyList<Tweak> _tweaks;
    private readonly Action _saveConfig;
    private readonly IDalamudPluginInterface _pluginInterface;
    private readonly ITextureProvider _textureProvider;
    private readonly Func<SupporterInfo?> _supporter;

    private string _selected;
    private float _contentBottom;
    private string? _scrollPage;
    private string? _viewedNewKey;
    private ISharedImmediateTexture? _icon;

    internal Menu(Config config, IReadOnlyList<Tweak> tweaks, Action saveConfig, IDalamudPluginInterface pluginInterface, ITextureProvider texture, Func<SupporterInfo?> supporter) : base("Cat Tweaks  |  v1.7.0.0###CatTweaksMain", ImGuiWindowFlags.NoScrollbar, forceMainWindow: false) {
        _config = config;
        _tweaks = tweaks;
        _saveConfig = saveConfig;
        _pluginInterface = pluginInterface;
        _textureProvider = texture;
        _supporter = supporter;

        _selected = AboutKey;

        var scale = ImGuiHelpers.GlobalScale;

        Size = new Vector2(820f, 540f) * scale;
        SizeCondition = ImGuiCond.FirstUseEver;

        SizeConstraints = new WindowSizeConstraints {
            MinimumSize = new Vector2(720f, 500f),
            MaximumSize = new Vector2(float.MaxValue, float.MaxValue)
        };

        AllowPinning = true;

        TitleBarButtons.Add(new TitleBarButton {
            Icon = FontAwesomeIcon.Heart,
            IconOffset = new Vector2(0, 1),
            ShowTooltip = () => {
                using var tip = ImRaii.Tooltip();
                ImGui.TextUnformatted("Support Cat Tweaks on Ko-fi");
            },
            Click = _ => OpenUrl("https://ko-fi.com/boxu_chan")
        });

        TitleBarButtons.Add(new TitleBarButton {
            Icon = FontAwesomeIcon.Star,
            IconOffset = new Vector2(0, 1),
            ShowTooltip = () => {
                using var tip = ImRaii.Tooltip();
                ImGui.TextUnformatted(_config.HideBadge ? "Show Badge" : "Hide Badge");
            },
            Click = _ => {
                _config.HideBadge = !_config.HideBadge;
                _saveConfig();
            }
        });
    }

    public override void OnClose() {
        if (_viewedNewKey != null) {
            MarkNewSeen(_viewedNewKey);
            _viewedNewKey = null;
        }
    }

    public void Dispose() {
        _repoClient?.Dispose();
        _guideIconFont?.Dispose();
    }

    internal void OpenPage(string id) {
        if (_selected == id && IsOpen) {
            IsOpen = false;
            return;
        }
        _selected = id;
        IsOpen = true;
    }

    private static void BlockMove(string id, Vector2 min, Vector2 max) {
        var saved = ImGui.GetCursorScreenPos();

        ImGui.SetCursorScreenPos(min);
        ImGui.InvisibleButton(id, new Vector2(Math.Max(1f, max.X - min.X), Math.Max(1f, max.Y - min.Y)));
        ImGui.SetItemAllowOverlap();
        ImGui.SetCursorScreenPos(saved);
    }

    public override void PreDraw() => Theme.Push();

    public override void PostDraw() => Theme.Pop();

    private void PushScrollbarStyle() {
        ImGui.PushStyleVar(ImGuiStyleVar.ScrollbarSize, 14f);
        ImGui.PushStyleColor(ImGuiCol.ScrollbarBg, new Vector4(0.08f, 0.06f, 0.12f, 0.90f));
        ImGui.PushStyleColor(ImGuiCol.ScrollbarGrab, Theme.Primary);
        ImGui.PushStyleColor(ImGuiCol.ScrollbarGrabHovered, Theme.PrimaryHover);
        ImGui.PushStyleColor(ImGuiCol.ScrollbarGrabActive, Theme.PrimaryHover);
    }

    private static void PopScrollbarStyle() {
        ImGui.PopStyleColor(4);
        ImGui.PopStyleVar();
    }

    public override void Draw() {
        Guide.Bounds = (ImGui.GetWindowPos(), ImGui.GetWindowPos() + ImGui.GetWindowSize());

        if (Guide.PageToSelect != null) {
            _selected = Guide.PageToSelect;
            Guide.PageToSelect = null;
        }

        if (_viewedNewKey != null && _viewedNewKey != _selected) {
            MarkNewSeen(_viewedNewKey);
            _viewedNewKey = null;
        }

        if (IsNewUnseen(_selected)) {
            _viewedNewKey = _selected;
        }

        var style = ImGui.GetStyle();
        var footerHeight = ImGui.GetTextLineHeight() + style.ItemSpacing.Y * 2f;
        var topHeight = ImGui.GetContentRegionAvail().Y - footerHeight;

        var origin = ImGui.GetCursorScreenPos();
        var windowMax = ImGui.GetWindowPos() + ImGui.GetWindowSize();
        BlockMove("##NoMoveRoot", origin with { X = origin.X + 200f + style.CellPadding.X * 2f }, windowMax with { Y = origin.Y + topHeight });

        if (!ImGui.BeginTable("##Layout", 2)) {
            return;
        }

        Vector2 childPos = default;
        Vector2 childSize = default;

        try {
            ImGui.TableSetupColumn("##Menu", ImGuiTableColumnFlags.WidthFixed, 200f);
            ImGui.TableSetupColumn("##Content", ImGuiTableColumnFlags.WidthStretch);
            ImGui.TableNextColumn();

            var beforePowerY = ImGui.GetCursorPosY();
            DrawPowerButton();
            ImGui.Spacing();
            ImGui.Separator();
            ImGui.Spacing();
            var topUsed = ImGui.GetCursorPosY() - beforePowerY;

            PushScrollbarStyle();

            if (ImGui.BeginChild("##Categories", new Vector2(0, topHeight - topUsed), false, ImGuiWindowFlags.NoTitleBar | ImGuiWindowFlags.NoResize)) {
                foreach (var tweak in _tweaks) {
                    NavItem(tweak);
                }

                ImGui.Spacing();
                ImGui.Separator();
                ImGui.Spacing();

                IconNavItem("Commands", CommandsKey, FontAwesomeIcon.Terminal);
                IconNavItem("About", AboutKey, FontAwesomeIcon.InfoCircle);
                IconNavItem("Repository", RepositoryKey, FontAwesomeIcon.Cubes);

                ImGui.Spacing();
                ImGui.Separator();
                ImGui.Spacing();

                IconNavItem("Guide", GuideKey, FontAwesomeIcon.Compass);
                IconNavItem("Requirements", RequirementsKey, FontAwesomeIcon.PuzzlePiece);
            }

            ImGui.EndChild();
            PopScrollbarStyle();
            ImGui.TableNextColumn();
            PushScrollbarStyle();

            var flags = ImGuiWindowFlags.NoTitleBar | ImGuiWindowFlags.NoResize | ImGuiWindowFlags.AlwaysVerticalScrollbar | ImGuiWindowFlags.NoMove;

            if (ImGui.BeginChild("##Content", new Vector2(0, topHeight), false, flags)) {
                childPos = ImGui.GetWindowPos();
                childSize = ImGui.GetWindowSize();

                if (_scrollPage != _selected) {
                    _scrollPage = _selected;
                    _contentBottom = 0f;

                    ImGui.SetScrollY(0f);
                } else if (_contentBottom > 0f) {
                    var maxScroll = Math.Max(0f, _contentBottom - childSize.Y);

                    if (ImGui.GetScrollY() > maxScroll + 1f) {
                        ImGui.SetScrollY(maxScroll);
                    }
                }

                var blockHeight = Math.Min(childSize.Y, Math.Max(1f, Math.Max(_contentBottom, childSize.Y) - ImGui.GetScrollY()));
                BlockMove("##NoMoveContent", childPos, childPos + new Vector2(Math.Max(1f, childSize.X - 14f), blockHeight));

                ImGui.SetCursorPos(ImGui.GetCursorPos() + new Vector2(10f, 8f));
                ImGui.PushItemWidth(ImGui.GetContentRegionAvail().X - 20f);
                ImGui.BeginGroup();
                ImGui.PushTextWrapPos(ImGui.GetCursorPosX() + ImGui.GetContentRegionAvail().X - 10f);

                var disabled = !_config.IsEnabled && _selected != CommandsKey && _selected != AboutKey && _selected != RepositoryKey && _selected != GuideKey && _selected != RequirementsKey;

                if (disabled) {
                    ImGui.BeginDisabled();
                }

                switch (_selected) {
                    case CommandsKey:
                        DrawCommands();
                        break;

                    case AboutKey:
                        DrawAbout();
                        break;

                    case RepositoryKey:
                        DrawRepository();
                        break;

                    case GuideKey:
                        DrawGuide();
                        break;

                    case RequirementsKey:
                        DrawRequirements();
                        break;

                    default:
                        foreach (var tweak in _tweaks) {
                            if (tweak.Id == _selected) {
                                tweak.DrawSettings();
                                break;
                            }
                        }

                        break;
                }

                if (disabled) {
                    ImGui.EndDisabled();
                }

                var contentEnd = ImGui.GetCursorScreenPos();
                if (childSize != default && !_config.HideBadge) {
                    DrawBadgeButton(childPos, childSize, _supporter());
                    ImGui.SetCursorScreenPos(contentEnd);
                }

                Gap();
                Gap();
                _contentBottom = ImGui.GetCursorPosY();
                ImGui.EndGroup();
                ImGui.PopTextWrapPos();
                ImGui.PopItemWidth();
            }

            if (childSize != default && !_config.HideBadge) {
                DrawBadgeImage(childPos, childSize, _supporter());
            }

            ImGui.EndChild();
            PopScrollbarStyle();
        } catch (Exception e) {
            ImGui.TextColored(new Vector4(1, 0.3f, 0.3f, 1), $"UI Error: {e.Message}");
        }

        ImGui.EndTable();

        var footerText = "© Boxu - 2026 | Dalamud 15.0.0 (Patch 7.58)";
        var footerAvail = ImGui.GetContentRegionAvail().X;
        var footerY = ImGui.GetCursorPosY();

        ImGui.SetCursorPos(new Vector2(ImGui.GetCursorPosX() + footerAvail - ImGui.CalcTextSize(footerText).X - 4f, footerY));
        using (ImRaii.PushColor(ImGuiCol.Text, Theme.Muted)) {
            ImGui.TextUnformatted(footerText);
        }

        DrawBadgePopup();
    }

    private void DrawPowerButton() {
        var path = Path.Combine(_pluginInterface.AssemblyLocation.DirectoryName!, "icon.png");

        if (_icon == null && File.Exists(path)) {
            try {
                _icon = _textureProvider.GetFromFile(path);
            } catch { }
        }

        IDalamudTextureWrap? icon = null;
        _icon?.TryGetWrap(out icon, out _);

        const float button = 120f;
        var width = ImGui.GetContentRegionAvail().X;

        ImGui.Spacing();
        ImGui.Spacing();
        ImGui.SetCursorPosX((width - button) * 0.5f);

        var tint = _config.IsEnabled ? new Vector4(1f, 1f, 1f, 1f) : new Vector4(0.30f, 0.30f, 0.30f, 0.80f);
        var border = _config.IsEnabled ? new Vector4(0.62f, 0.42f, 0.88f, 0.90f) : new Vector4(0.22f, 0.22f, 0.22f, 0.60f);

        bool clicked;

        using (ImRaii.PushColor(ImGuiCol.Button, Vector4.Zero).Push(ImGuiCol.ButtonHovered, new Vector4(0.30f, 0.18f, 0.45f, 0.80f)).Push(ImGuiCol.ButtonActive, new Vector4(0.22f, 0.12f, 0.36f, 1.00f)).Push(ImGuiCol.Border, border))
        using (ImRaii.PushStyle(ImGuiStyleVar.FrameBorderSize, 2f)) {
            clicked = icon != null ? ImGui.ImageButton(icon.Handle, new Vector2(button, button), Vector2.Zero, Vector2.One, 2, new Vector4(0f, 0f, 0f, 0f), tint) : ImGui.Button(_config.IsEnabled ? "ON" : "OFF", new Vector2(button, button));
        }

        Guide.Mark("power");

        if (clicked) {
            _config.IsEnabled = !_config.IsEnabled;
            _saveConfig();
        }

        if (ImGui.IsItemHovered()) {
            using var tip = ImRaii.Tooltip();
            ImGui.TextUnformatted(_config.IsEnabled ? "[ENABLED] — Click to Disable Cat Tweaks" : "[DISABLED] — Click to Enable Cat Tweaks");
        }
    }

    private void NavItem(Tweak tweak) => DrawNav(tweak.Name, tweak.Id, FontAwesomeIcon.Circle, TweakColour(tweak), !_config.IsEnabled || tweak.WorkInProgress);

    private Vector4 TweakColour(Tweak tweak) => !_config.IsEnabled ? new Vector4(0.5f, 0.5f, 0.5f, 0.4f) : tweak.WorkInProgress ? new Vector4(0.30f, 0.42f, 0.65f, 0.65f) : tweak.Enabled ? new Vector4(0.20f, 0.80f, 0.20f, 1.0f) : new Vector4(0.70f, 0.20f, 0.20f, 1.0f);

    private void IconNavItem(string label, string key, FontAwesomeIcon icon) {
        DrawNav(label, key, icon, new Vector4(0.70f, 0.70f, 0.70f, 1.0f), false);
    }

    private bool IsNewUnseen(string key) => key switch {
        "QuickLogin" => !_config.QuickLogin.SeenNew,
        "AutoLogin" => !_config.AutoLogin.SeenNew,
        "FCBuffs" => !_config.FCBuffs.SeenNew,
        RequirementsKey => !_config.SeenRequirements,
        _ => false
    };

    private void MarkNewSeen(string key) {
        if (key == "QuickLogin" && !_config.QuickLogin.SeenNew) {
            _config.QuickLogin.SeenNew = true;
            _saveConfig();
        } else if (key == "AutoLogin" && !_config.AutoLogin.SeenNew) {
            _config.AutoLogin.SeenNew = true;
            _saveConfig();
        } else if (key == "FCBuffs" && !_config.FCBuffs.SeenNew) {
            _config.FCBuffs.SeenNew = true;
            _saveConfig();
        } else if (key == RequirementsKey && !_config.SeenRequirements) {
            _config.SeenRequirements = true;
            _saveConfig();
        }
    }

    private void DrawNav(string label, string key, FontAwesomeIcon fontAwesomeIcon, Vector4 iconColor, bool greyOut) {
        var height = ImGui.GetTextLineHeight() + ImGui.GetStyle().ItemSpacing.Y * 3f;
        var cursor = ImGui.GetCursorScreenPos();
        var icon = fontAwesomeIcon.ToIconString();

        float width;

        using (_pluginInterface.UiBuilder.IconFontHandle.Push()) {
            width = ImGui.CalcTextSize(icon).X;
        }

        if (ImGui.Selectable($"##{key}", _selected == key, ImGuiSelectableFlags.None, new Vector2(0, height))) {
            _selected = key;
        }

        var drawList = ImGui.GetWindowDrawList();
        var iconX = cursor.X + ImGui.GetStyle().FramePadding.X + 8f;
        var y = cursor.Y + (height - ImGui.GetTextLineHeight()) * 0.5f;
        var textColor = greyOut ? ImGui.ColorConvertFloat4ToU32(new Vector4(0.5f, 0.5f, 0.5f, 0.6f)) : ImGui.GetColorU32(ImGuiCol.Text);

        using (var iconFont = _pluginInterface.UiBuilder.IconFontHandle.Lock()) {
            drawList.AddText(iconFont.ImFont, ImGui.GetFontSize(), new Vector2(iconX, y), ImGui.ColorConvertFloat4ToU32(iconColor), icon);
        }

        drawList.AddText(ImGui.GetFont(), ImGui.GetFontSize(), new Vector2(iconX + width + 8f, y), textColor, label);

        if (IsNewUnseen(key)) {
            const string newTag = "NEW!";

            var tagX = cursor.X + ImGui.GetContentRegionAvail().X - ImGui.CalcTextSize(newTag).X - 8f;
            drawList.AddText(ImGui.GetFont(), ImGui.GetFontSize(), new Vector2(tagX, y), ImGui.ColorConvertFloat4ToU32(greyOut ? Theme.NewTag with { W = 0.55f } : Theme.NewTag), newTag);
        }
    }
}
