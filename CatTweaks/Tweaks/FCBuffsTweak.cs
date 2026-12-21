using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Numerics;
using System.Text.Json;
using System.Text.RegularExpressions;
using Action = System.Action;

using Dalamud.Bindings.ImGui;
using Dalamud.Game.Addon.Lifecycle;
using Dalamud.Game.Addon.Lifecycle.AddonArgTypes;
using Dalamud.Game.ClientState.Conditions;
using Dalamud.Interface;
using Dalamud.Interface.Components;
using Dalamud.Interface.Textures;
using Dalamud.Interface.Textures.TextureWraps;
using Dalamud.Interface.Utility.Raii;
using Dalamud.Memory;
using Dalamud.Plugin.Services;

using ECommons.DalamudServices;
using ECommons.UIHelpers.AddonMasterImplementations;

using FFXIVClientStructs.FFXIV.Client.Graphics;
using FFXIVClientStructs.FFXIV.Client.UI.Agent;
using FFXIVClientStructs.FFXIV.Client.UI.Info;
using FFXIVClientStructs.FFXIV.Component.GUI;
using Lumina.Excel.Sheets;

using CatTweaks.Helpers;
using CatTweaks.UI;
using Guide = CatTweaks.UI.Guide;

namespace CatTweaks.Tweaks;

internal sealed unsafe class FCBuffsTweak : Tweak {
    private static readonly string[] StatusAddons = ["_StatusCustom0", "_StatusCustom1", "_StatusCustom2", "_StatusCustom3", "_Status"];
    private static readonly string[] TabAddons = ["FreeCompanyAction", "FreeCompanyStatus", "FreeCompanyActivity", "FreeCompanyMember", "FreeCompanyRank", "FreeCompanyTopics"];
    private static readonly string[] Roman = ["I", "II", "III"];
    private static readonly Regex TierSuffix = new(" I{2,3}$");
    private static readonly Regex ActivatedLine = new("activated the company action [“\"](.+?)[”\"]");
    private static readonly ByteColor DefaultText = new() { R = 201, G = 255, B = 228, A = 255 };
    private static readonly ByteColor DefaultEdge = new() { R = 10, G = 95, B = 36, A = 255 };

    public sealed class FCData {
        public Dictionary<uint, long> Timers { get; set; } = new();
        public List<string> Tiers { get; set; } = new();
    }

    private sealed record ActionGroup(string Base, uint Icon, List<(uint Id, uint Icon, string Tier, string Description)> Tiers);

    private const short OffScreen = -4000;
    private const int MaxSeconds = 172800;
    private const byte MinFontSize = 8;
    private const uint TopicsTab = 0;
    private const uint ActivityTab = 3;
    private const uint ActionsTab = 4;
    private const int StepTimeout = 8000;
    private const int TabTimeout = 10000;
    private const int MenuTimeout = 4000;

    private Dictionary<uint, uint>? _iconByStatus;
    private List<ActionGroup>? _groups;
    private readonly Dictionary<uint, float> _secondsByIcon = new();
    private readonly Dictionary<uint, long> _endTimers = new();
    private readonly Dictionary<uint, long> _lastSeen = new();
    private readonly Dictionary<nint, string> _written = new();
    private readonly HashSet<uint> _current = new();
    private readonly HashSet<uint> _previous = new();
    private readonly HashSet<uint> _listed = new();
    private readonly List<string> _tiers = new();
    private readonly List<uint> _reQueue = new();

    private ulong _charId;
    private uint _zone;
    private long _stableSince = Environment.TickCount64;
    private long _loadStart;
    private int _loadAttempts;
    private long _nextLoad;
    private bool _tiersChecked;
    private int _phase;
    private bool _hidden;
    private bool _logTabOpened;
    private short _savedX;
    private short _savedY;

    private byte _fontSize = 12;
    private byte _align = 4;
    private TextFlags _flags = (TextFlags) 8;

    private int _rePhase;
    private long _reStart;
    private bool _reTried;
    private int _pickAction;
    private int _pickTier = 1;
    private bool _openPicker;

    internal FCBuffsTweak(Config config, Action save) : base(config, save) {
        Svc.Framework.Update += OnFrame;
        Svc.AddonLifecycle.RegisterListener(AddonEvent.PreDraw, StatusAddons, OnStatusDraw);
    }

    internal override string Id => "FCBuffs";
    internal override string Name => "FC Buffs";
    internal override FontAwesomeIcon Icon => FontAwesomeIcon.HourglassHalf;

    internal override bool Enabled {
        get => Config.FCBuffs.Enabled;
        set => Config.FCBuffs.Enabled = value;
    }

    private static float TileSize => ImGui.GetTextLineHeightWithSpacing() * 1.45f;
    private static float LargeTile => ImGui.GetTextLineHeightWithSpacing() * 2.1f;

    public override void Dispose() {
        Svc.Framework.Update -= OnFrame;
        Svc.AddonLifecycle.UnregisterListener(AddonEvent.PreDraw, StatusAddons, OnStatusDraw);

        CloseFCWindow();
        ClearTexts();
    }

    internal override void DrawSettings() {
        var FC = Config.FCBuffs;

        Menu.SectionHeader("FC Buffs");
        Menu.Text("See how long your Free Company actions have left without opening the FC menu. The timer shows right under each action's icon in your status bar just like a normal buff ticking down normally would.\n\nThe game only shares these timers when your FC window is opened, so open it once after logging in, or let Cat do it for you below. Cat remembers the timers at all times, even after you log out, so it will tick down fine when you come back!");
        ImGui.Spacing();
        DrawPreview();
        ImGui.Spacing();

        var enableStart = ImGui.GetCursorScreenPos();
        var enableWidth = ImGui.GetContentRegionAvail().X;
        var enabled = FC.Enabled;

        if (Menu.FeatureCheckbox("##FCBuffsEnabled", "Enable FC Buffs", "Shows the timer left under each of your Free Company action icons in the status bar.", ref enabled)) {
            FC.Enabled = enabled;
            Save();
        }

        Guide.MarkSince("fcbuffs.enable", enableStart, enableWidth);

        using var disabled = ImRaii.Disabled(!enabled);

        if (Svc.ClientState.IsLoggedIn) {
            var player = Svc.Objects.LocalPlayer;

            Menu.Heading($"Active Actions ({_listed.Count})");

            var listStart = ImGui.GetCursorScreenPos();
            var listWidth = ImGui.GetContentRegionAvail().X;

            if (player != null && player.CurrentWorld.RowId != player.HomeWorld.RowId) {
                ImGui.TextColored(Theme.Warn, "You're visiting another world, so the FC window can't be opened here. Timers will update again once you're back home.");
                Menu.Gap();
            }

            if (_listed.Count == 0) {
                ImGui.TextColored(Theme.Muted, "No Free Company actions are active right now.");
            }

            var statusSheet = Svc.Data.GetExcelSheet<Status>()!;
            var actionSheet = Svc.Data.GetExcelSheet<CompanyAction>()!;
            var tile = new Vector2(LargeTile);
            var drawn = 0;

            foreach (var statusId in _listed) {
                var statusName = statusSheet.GetRow(statusId).Name.ExtractText();
                var name = _tiers.FirstOrDefault(tier => tier == statusName || tier.StartsWith(statusName + " ")) ?? statusName;
                var action = actionSheet.FirstOrDefault(row => row.RowId != 0 && row.Name.ExtractText() == name);
                var known = action.RowId != 0;

                ImGui.Image(IconWrap(known ? (uint) action.Icon : StatusIcons()[statusId]).Handle, tile);
                ImGui.SameLine();
                ImGui.BeginGroup();
                ImGui.TextUnformatted(name);
                ImGui.TextColored(Theme.Muted, known ? action.Description.ExtractText().Split('\n')[0] : "Open your FC window once to see this action's tier.");

                if (_endTimers.TryGetValue(statusId, out var end)) {
                    var left = TimeSpan.FromMilliseconds(Math.Max(0, end - DateTimeOffset.UtcNow.ToUnixTimeMilliseconds()));
                    ImGui.TextColored(Theme.Accent, $"{(int) left.TotalHours}h {left.Minutes:00}m {left.Seconds:00}s remaining");
                } else {
                    ImGui.TextColored(Theme.Muted, FC.AutoLoad ? "Timer not loaded yet. Cat will load it from your FC window shortly." : "Timer not loaded yet. Open your FC window once.");
                }

                ImGui.EndGroup();

                if (++drawn < _listed.Count) {
                    Menu.Gap();
                }
            }

            Guide.MarkSince("fcbuffs.list", listStart, listWidth);
            ImGui.Spacing();
        }

        Menu.Heading("Automation", !FC.SeenNew);

        var loadStart = ImGui.GetCursorScreenPos();
        var loadWidth = ImGui.GetContentRegionAvail().X;
        var autoLoad = FC.AutoLoad;

        if (Menu.FeatureCheckbox("##FCBuffsAutoLoad", "Automatically open the FC Menu", "Anytime a timer is missing or if Cat is unsure about it, Cat briefly opens your FC window out of sight to read it, then closes it again.\n\nLeave this off if you'd rather open the FC window yourself.", ref autoLoad)) {
            FC.AutoLoad = autoLoad;
            Save();
        }

        Guide.MarkSince("fcbuffs.autoload", loadStart, loadWidth);

        var reapplyStart = ImGui.GetCursorScreenPos();
        var reapplyWidth = ImGui.GetContentRegionAvail().X;
        var reapply = FC.Reapply;

        if (Menu.FeatureCheckbox("##FCBuffsReapply", "Reapply actions when they run out", "When your chosen actions run out, Cat activates them again from your FC menu.\n\nYou'll need an FC rank that's allowed to activate actions, enough FC credits, and the actions have to be unlocked.", ref reapply)) {
            FC.Reapply = reapply;
            Save();
        }

        FC.ReapplyActions ??= new();

        while (FC.ReapplyActions.Count < 2) {
            FC.ReapplyActions.Add(0);
        }

        using (ImRaii.Disabled(!reapply)) {
            ImGui.Spacing();
            DrawReapply(FC.ReapplyActions);
        }

        Guide.MarkSince("fcbuffs.reapply", reapplyStart, reapplyWidth);

        Menu.Heading("Appearance");

        var colorStart = ImGui.GetCursorScreenPos();
        var colorWidth = ImGui.GetContentRegionAvail().X;
        var custom = FC.CustomColors;

        if (Menu.FeatureCheckbox("##FCBuffsColors", "Custom Colours", "Pick your own colour for the timer's text.", ref custom)) {
            FC.CustomColors = custom;
            Save();
        }

        if (custom) {
            var fieldWidth = Math.Clamp(ImGui.GetContentRegionAvail().X - 130f, 180f, 360f);
            var hue = FC.Hue;

            ImGui.Spacing();
            ImGui.SetNextItemWidth(fieldWidth);

            if (ImGui.SliderFloat("##FCBuffsHue", ref hue, 0f, 360f, "%.0f")) {
                FC.Hue = hue;
                FC.TextColor = FromHSV(hue, 0.21f, 1f);
                FC.GlowColor = FromHSV(hue, 0.89f, 0.37f);
            }

            if (ImGui.IsItemDeactivatedAfterEdit()) {
                Save();
            }

            ImGui.SameLine();
            ImGui.TextUnformatted("Hue");
            ImGuiComponents.HelpMarker("Drag to pick a colour. The text and its glow are matched for you.\nUse the two colour boxes below if you want to fine tune them.");

            Menu.Gap();

            var textColor = FC.TextColor;
            ImGui.SetNextItemWidth(fieldWidth);

            if (ImGui.ColorEdit3("##FCBuffsText", ref textColor)) {
                FC.TextColor = textColor;
                Save();
            }

            ImGui.SameLine();
            ImGui.TextUnformatted("Text Colour");

            var glowColor = FC.GlowColor;
            ImGui.SetNextItemWidth(fieldWidth);

            if (ImGui.ColorEdit3("##FCBuffsGlow", ref glowColor)) {
                FC.GlowColor = glowColor;
                Save();
            }

            ImGui.SameLine();
            ImGui.TextUnformatted("Glow Colour");

            Menu.Gap();

            if (Widgets.IconButton("fcreset", FontAwesomeIcon.Undo, "Reset to Default", new Vector2(HalfWidth(), Widgets.ButtonHeight), Theme.Dark)) {
                FC.Hue = 145f;
                FC.TextColor = new Vector3(0.788f, 1f, 0.894f);
                FC.GlowColor = new Vector3(0.039f, 0.373f, 0.141f);
                Save();
            }
        }

        Guide.MarkSince("fcbuffs.colors", colorStart, colorWidth);
    }

    private static float HalfWidth() => (ImGui.GetContentRegionAvail().X - 4f - ImGui.GetStyle().ItemSpacing.X) * 0.5f;

    private static string TierLabel(string name) {
        var match = TierSuffix.Match(name);
        return match.Success ? match.Value.Trim() : "I";
    }

    private static IDalamudTextureWrap IconWrap(uint icon) => Svc.Texture.GetFromGameIcon(new GameIconLookup(icon)).GetWrapOrEmpty();

    private Dictionary<uint, uint> StatusIcons() => _iconByStatus ??= Svc.Data.GetExcelSheet<Status>()!.Where(status => status.IsFcBuff && status.Icon != 0).ToDictionary(status => status.RowId, status => status.Icon);

    private List<ActionGroup> Groups() {
        return _groups ??= Svc.Data.GetExcelSheet<CompanyAction>()!
            .Where(row => row.RowId != 0 && row.Name.ExtractText().Length > 0)
            .GroupBy(row => TierSuffix.Replace(row.Name.ExtractText(), ""))
            .Select(group => {
                var rows = group.OrderBy(row => row.RowId).ToList();
                var tiers = rows.Select(row => (row.RowId, (uint) row.Icon, TierLabel(row.Name.ExtractText()), row.Description.ExtractText().Split('\n')[0])).ToList();

                return new ActionGroup(group.Key, (uint) rows[0].Icon, tiers);
            })
            .OrderBy(group => group.Base)
            .ToList();
    }

    private void DrawPreview() {
        var FC = Config.FCBuffs;
        var height = LargeTile * 0.95f;
        var statuses = Svc.Data.GetExcelSheet<Status>()!;
        var actions = Svc.Data.GetExcelSheet<CompanyAction>()!;
        var icons = StatusIcons();

        uint IconFor(uint id) => statuses.TryGetRow(id, out var row) ? row.Icon : 0;
        uint ToColor(Vector3 colour) => ImGui.ColorConvertFloat4ToU32(new Vector4(colour, 1f));

        var plainText = ToColor(new Vector3(DefaultText.R, DefaultText.G, DefaultText.B) / 255f);
        var plainEdge = ToColor(new Vector3(DefaultEdge.R, DefaultEdge.G, DefaultEdge.B) / 255f);
        var textFC = FC.CustomColors ? ToColor(FC.TextColor) : plainText;
        var edgeFC = FC.CustomColors ? ToColor(FC.GlowColor) : plainEdge;

        var chosen = (FC.ReapplyActions ?? new()).Where(id => id != 0).Select(id => {
            var name = actions.GetRow(id).Name.ExtractText();
            var matches = icons.Keys.Where(key => { var statusName = statuses.GetRow(key).Name.ExtractText(); return statusName == name || name.StartsWith(statusName + " "); }).OrderBy(key => key).ToList();
            var exact = matches.FirstOrDefault(key => statuses.GetRow(key).Name.ExtractText() == name);

            return exact != 0 ? exact : matches.FirstOrDefault();
        });

        var shown = _listed.Where(icons.ContainsKey).Concat(chosen).Concat(icons.Keys).Where(id => id != 0 && icons.ContainsKey(id)).Distinct().Take(2).OrderBy(id => id).ToList();
        var items = new List<(uint Icon, string Label, bool FC)>();
        var wellFed = IconFor(48);
        var preferredWorld = IconFor(1411);

        if (wellFed != 0) {
            items.Add((wellFed, "29m", false));
        }

        for (var i = 0; i < shown.Count; i++) {
            items.Add((icons[shown[i]], i == 0 ? "1h" : "45m", true));
        }

        if (preferredWorld != 0) {
            items.Add((preferredWorld, string.Empty, false));
        }

        ImGui.TextColored(Theme.Muted, "Preview:");

        var fontSize = ImGui.GetFontSize() * 0.9f;
        var drawList = ImGui.GetWindowDrawList();

        for (var i = 0; i < items.Count; i++) {
            if (i > 0) {
                ImGui.SameLine(0f, 3f);
            }

            var item = items[i];
            var wrap = IconWrap(item.Icon);
            var width = wrap.Height > 1 ? wrap.Width * (height / wrap.Height) : height * 0.75f;

            ImGui.BeginGroup();

            var origin = ImGui.GetCursorScreenPos();
            ImGui.Image(wrap.Handle, new Vector2(width, height));

            if (item.Label.Length > 0) {
                var pos = new Vector2(origin.X + (width - ImGui.CalcTextSize(item.Label).X * 0.9f) / 2f, origin.Y + height - 2f);
                var edge = item.FC ? edgeFC : plainEdge;

                foreach (var offset in new[] { new Vector2(-1f, 0f), new Vector2(1f, 0f), new Vector2(0f, -1f), new Vector2(0f, 1f) }) {
                    drawList.AddText(ImGui.GetFont(), fontSize, pos + offset, edge, item.Label);
                }

                drawList.AddText(ImGui.GetFont(), fontSize, pos, item.FC ? textFC : plainText, item.Label);
            }

            ImGui.Dummy(new Vector2(width, ImGui.GetTextLineHeight() * 0.9f));
            ImGui.EndGroup();
        }
    }

    private static (bool Clicked, bool Hovered) Cell(string id, uint icon, bool selected, bool dim, float size = 0f, bool card = true) {
        var pad = card ? 4f : 0f;
        var tile = size > 0f ? size : TileSize;
        var cell = new Vector2(tile + pad * 2f);
        var screen = ImGui.GetCursorScreenPos();
        var list = ImGui.GetWindowDrawList();
        var rounding = card ? 8f : 5f;

        if (card) {
            list.AddRectFilled(screen, screen + cell, ImGui.GetColorU32(selected ? Theme.Accent with { W = 0.30f } : Theme.Dark), rounding);
        }

        if (icon != 0) {
            ImGui.SetCursorScreenPos(screen + new Vector2(pad));
            ImGui.Image(IconWrap(icon).Handle, new Vector2(tile));
            ImGui.SetCursorScreenPos(screen);
        }

        var clicked = ImGui.InvisibleButton(id, cell);
        var hovered = ImGui.IsItemHovered();

        if (icon == 0) {
            list.AddText(screen + (cell - ImGui.CalcTextSize("+")) / 2f, ImGui.GetColorU32(Theme.Muted), "+");
        }

        if (dim) {
            list.AddRectFilled(screen, screen + cell, ImGui.GetColorU32(new Vector4(0.08f, 0.06f, 0.12f, 0.75f)), rounding);
        }

        if (selected) {
            list.AddRect(screen, screen + cell, ImGui.GetColorU32(Theme.Accent), rounding, ImDrawFlags.None, 2.5f);
        } else if (hovered && !dim) {
            list.AddRect(screen, screen + cell, ImGui.GetColorU32(Theme.PrimaryHover), rounding, ImDrawFlags.None, 2f);
        } else if (icon == 0) {
            list.AddRect(screen, screen + cell, ImGui.GetColorU32(Theme.Muted with { W = 0.55f }), rounding, ImDrawFlags.None, 1.5f);
        }

        return (clicked, hovered);
    }

    private void DrawReapply(List<uint> actions) {
        var actionSheet = Svc.Data.GetExcelSheet<CompanyAction>()!;
        if (actions[0] != 0 && actions[1] != 0 && Groups().FirstOrDefault(entry => entry.Tiers.Any(tier => tier.Id == actions[0]))?.Tiers.Any(tier => tier.Id == actions[1]) == true) {
            actions[1] = 0;
            Save();
        }

        for (var slot = 0; slot < 2; slot++) {
            var id = actions[slot];
            var row = id == 0 ? default : actionSheet.GetRow(id);

            if (slot > 0) {
                ImGui.SameLine(0f, 24f);
            }

            ImGui.BeginGroup();
            ImGui.PushID(slot);

            var (clicked, hovered) = Cell("##action", id == 0 ? 0 : (uint) row.Icon, false, false, LargeTile, false);

            if (clicked) {
                _pickAction = slot;
                _pickTier = id == 0 ? _pickTier : Math.Max(1, Array.IndexOf(Roman, TierLabel(row.Name.ExtractText())) + 1);
                _openPicker = true;
            }

            if (hovered) {
                ImGui.SetTooltip(id == 0 ? "Nothing here yet. Click to choose an action." : $"{row.Name.ExtractText()}\n{row.Description.ExtractText().Split('\n')[0]}\n\nClick to change it.");
            }

            ImGui.TextColored(id == 0 ? Theme.Muted : Theme.Accent, $"Action {slot + 1}");
            ImGui.TextUnformatted(id == 0 ? "Empty" : row.Name.ExtractText());

            ImGui.PopID();
            ImGui.EndGroup();
        }

        if (_openPicker) {
            _openPicker = false;
            ImGui.OpenPopup("##FCReapplyPicker");
        }

        DrawPicker(actions);

        Menu.Gap();

        var failed = _reTried && _rePhase == 0 && _current.Count == 0;
        using (ImRaii.Disabled(!failed)) {
            if (Widgets.IconButton("fcretry", FontAwesomeIcon.Redo, "Try Again", new Vector2(HalfWidth(), Widgets.ButtonHeight), Theme.Dark)) {
                _reTried = false;
            }
        }

        if (ImGui.IsItemHovered(ImGuiHoveredFlags.AllowWhenDisabled)) {
            ImGui.SetTooltip(failed ? "Have Cat give it another go right now." : "Only works after a failed attempt. Cat also tries on its own whenever your actions run out.");
        }

        ImGui.Spacing();
        ImGui.AlignTextToFramePadding();
        ImGui.TextColored(Theme.Muted, "Status:");
        ImGui.SameLine();

        if (_rePhase != 0) {
            ImGui.TextColored(Theme.Muted, "Working on it...");
        } else if (failed) {
            ImGui.TextColored(Theme.Warn, "Couldn't turn them back on. Check your FC rank, credits and what you have unlocked.");
        } else if (!Config.FCBuffs.Reapply) {
            ImGui.TextColored(Theme.Muted, "This module has been turned off.");
        } else {
            ImGui.TextColored(Theme.Good, "Module is ready. Cat will reapply them whenever needed.");
        }
    }

    private void DrawPicker(List<uint> actions) {
        bool open;
        using (ImRaii.PushStyle(ImGuiStyleVar.WindowPadding, new Vector2(16f, 14f))) {
            open = ImGui.BeginPopup("##FCReapplyPicker");
        }

        if (!open) {
            return;
        }

        using (ImRaii.PushStyle(ImGuiStyleVar.ItemSpacing, new Vector2(8f, 8f))) {
            const int columns = 6;
            const float gap = 8f;

            var groups = Groups();
            var cell = TileSize + 8f;
            var gridWidth = columns * cell + (columns - 1) * gap;
            var current = actions[_pickAction];
            var otherAction = 1 - _pickAction;
            var other = actions[otherAction];
            var takenBase = other == 0 ? null : groups.FirstOrDefault(entry => entry.Tiers.Any(tier => tier.Id == other))?.Base;

            ImGui.TextColored(Theme.Accent, $"Action {_pickAction + 1}");
            ImGui.SameLine();
            ImGui.TextColored(Theme.Muted, "•   Please pick a tier, then an action.");

            var tierWidth = (gridWidth - gap * 2f) / 3f;
            var tierHeight = ImGui.GetFrameHeight() * 1.4f;

            for (var tier = 1; tier <= 3; tier++) {
                if (tier > 1) {
                    ImGui.SameLine();
                }

                var active = _pickTier == tier;

                using (ImRaii.PushColor(ImGuiCol.Button, active ? Theme.Primary : Theme.Dark).Push(ImGuiCol.ButtonHovered, active ? Theme.Primary : Theme.PrimaryHover)) {
                    if (ImGui.Button($"Tier {Roman[tier - 1]}##tier{tier}", new Vector2(tierWidth, tierHeight))) {
                        _pickTier = tier;
                    }
                }
            }

            var label = Roman[_pickTier - 1];

            for (var i = 0; i < groups.Count; i++) {
                var group = groups[i];
                var match = group.Tiers.FirstOrDefault(tier => tier.Tier == label);
                var has = match.Id != 0;
                var taken = takenBase != null && group.Base == takenBase;

                if (i % columns != 0) {
                    ImGui.SameLine();
                }

                ImGui.PushID(i);

                var (clicked, hovered) = Cell("##pick", has ? match.Icon : group.Icon, has && match.Id == current, !has || taken);

                if (hovered) {
                    ImGui.SetTooltip(taken ? $"{group.Base} is already set as Action {otherAction + 1}." : has ? $"{group.Base} {match.Tier}\n{match.Description}" : $"{group.Base} doesn't come in Tier {label}.");
                }

                if (clicked && has && !taken) {
                    actions[_pickAction] = match.Id;
                    Save();
                    ImGui.CloseCurrentPopup();
                }

                ImGui.PopID();
            }

            ImGui.Separator();

            if (current == 0) {
                ImGui.TextColored(Theme.Muted, "No action has been picked yet.");
            } else {
                ImGui.TextColored(Theme.Muted, "Picked:");
                ImGui.SameLine();
                ImGui.TextColored(Theme.Accent, Svc.Data.GetExcelSheet<CompanyAction>()!.GetRow(current).Name.ExtractText());
            }

            ImGui.TextColored(Theme.Muted, "The greyed out actions are those that don't\ncome in this tier or are already assigned.");

            using (ImRaii.Disabled(current == 0)) {
                if (Widgets.IconButton("fcclear", FontAwesomeIcon.Times, "Clear Action", new Vector2(gridWidth, tierHeight), Theme.Dark)) {
                    actions[_pickAction] = 0;
                    Save();
                    ImGui.CloseCurrentPopup();
                }
            }
        }

        ImGui.EndPopup();
    }

    private static Vector3 FromHSV(float hue, float sat, float val) {
        var chroma = val * sat;
        var sector = hue % 360f / 60f;
        var mid = chroma * (1f - MathF.Abs(sector % 2f - 1f));

        var (r, g, b) = (int) sector switch {
            0 => (chroma, mid, 0f),
            1 => (mid, chroma, 0f),
            2 => (0f, chroma, mid),
            3 => (0f, mid, chroma),
            4 => (mid, 0f, chroma),
            _ => (chroma, 0f, mid)
        };

        var floor = val - chroma;
        return new Vector3(r + floor, g + floor, b + floor);
    }

    private static uint IconOf(AtkComponentBase* component) {
        if (component->GetComponentType() == ComponentType.Icon) {
            return ((AtkComponentIcon*) component)->IconId;
        }

        if (component->UldManager.NodeList == null) {
            return 0;
        }

        uint FromImage(AtkResNode* node) {
            var image = (AtkImageNode*) node;
            if (node->Type != NodeType.Image || image->PartsList == null || image->PartId >= image->PartsList->PartCount) {
                return 0;
            }

            var asset = image->PartsList->Parts[image->PartId].UldAsset;
            if (asset == null || asset->AtkTexture.TextureType != TextureType.Resource || asset->AtkTexture.Resource == null) {
                return 0;
            }

            var resource = asset->AtkTexture.Resource;
            if (resource->IconId != 0 && resource->IconId != uint.MaxValue) {
                return resource->IconId;
            }

            if (resource->TexFileResourceHandle == null) {
                return 0;
            }

            var match = Regex.Match(resource->TexFileResourceHandle->FileName.ToString(), @"/(\d+)[^/]*$");
            return match.Success && uint.TryParse(match.Groups[1].Value, out var id) ? id : 0;
        }

        for (var i = 0; i < component->UldManager.NodeListCount; i++) {
            var child = component->UldManager.NodeList[i];
            if (child == null) {
                continue;
            }

            var icon = FromImage(child);
            if (icon == 0 && (int) child->Type >= 1000) {
                var inner = ((AtkComponentNode*) child)->Component;
                icon = inner != null && inner->GetComponentType() == ComponentType.Icon ? ((AtkComponentIcon*) inner)->IconId : 0;
            }

            if (icon != 0) {
                return icon;
            }
        }

        return 0;
    }

    private void Stored(bool write) {
        if (_charId == 0) {
            return;
        }

        var root = Svc.PluginInterface.GetPluginConfigDirectory();
        var path = Path.Combine(root, "fcbuffs", "buffsStorage.json");

        try {
            Directory.CreateDirectory(Path.Combine(root, "fcbuffs"));

            var oldPath = Path.Combine(root, "buffsStorage.json");
            if (!File.Exists(path) && File.Exists(oldPath)) {
                File.Copy(oldPath, path);
            }

            var all = File.Exists(path) ? JsonSerializer.Deserialize<Dictionary<ulong, FCData>>(File.ReadAllText(path)) ?? new() : new();

            if (!write) {
                if (all.TryGetValue(_charId, out var mine)) {
                    foreach (var (statusId, end) in mine.Timers) {
                        _endTimers[statusId] = end;
                    }

                    _tiers.AddRange(mine.Tiers);
                }

                return;
            }

            all[_charId] = new FCData { Timers = new(_endTimers), Tiers = new(_tiers) };
            File.WriteAllText(path, JsonSerializer.Serialize(all));
        } catch (Exception e) {
            Svc.Log.Warning(e, "[Cat Tweaks] FC Buffs: Couldn't access buffsStorage.json.");
        }
    }

    private void ClearTexts() {
        _secondsByIcon.Clear();

        foreach (var name in StatusAddons) {
            if (AddonHelpers.TryGet(name, out var addon)) {
                Refresh(addon);
            }
        }

        _written.Clear();
    }

    private static void HideTabs() {
        foreach (var tab in TabAddons) {
            if (AddonHelpers.TryGet(tab, out var window) && window->IsVisible && window->X != OffScreen) {
                window->SetPosition(OffScreen, OffScreen);
            }
        }
    }

    private void CloseFCWindow() {
        if (_phase != 1 && _rePhase == 0) {
            return;
        }

        if (_phase == 1) {
            _phase = 0;
        }

        if (_rePhase != 0 && AddonHelpers.TryGet("ContextMenu", out var menu)) {
            menu->Close(true);
        }

        foreach (var tab in TabAddons) {
            if (AddonHelpers.TryGet(tab, out var tabWindow)) {
                tabWindow->Close(true);
            }
        }

        if (AddonHelpers.TryGet("FreeCompany", out var window)) {
            if (_hidden) {
                window->SetPosition(_savedX, _savedY);
            }

            window->Close(true);
        }
    }

    private void OnFrame(IFramework framework) {
        var player = Svc.Objects.LocalPlayer;
        if (!Active || player == null) {
            _stableSince = Environment.TickCount64;
            CloseFCWindow();
            _rePhase = 0;

            if (_written.Count > 0) {
                ClearTexts();
            }

            return;
        }

        var icons = StatusIcons();
        var agent = AgentFreeCompany.Instance();
        var tick = Environment.TickCount64;
        var now = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        var charId = Svc.PlayerState.ContentId;
        var zone = Svc.ClientState.TerritoryType;
        var inDuty = Svc.Condition[ConditionFlag.BoundByDuty] || Svc.Condition[ConditionFlag.BoundByDuty56] || Svc.Condition[ConditionFlag.BoundByDuty95];

        if (charId != _charId) {
            _charId = charId;
            _stableSince = tick;
            _phase = 0;
            _loadAttempts = 0;
            _nextLoad = 0;
            _tiersChecked = false;
            _reTried = false;

            _lastSeen.Clear();
            _previous.Clear();
            _listed.Clear();
            _tiers.Clear();
            _endTimers.Clear();
            Stored(false);
        }

        var pvp = PvPCheck.Active();

        if (zone != _zone || Svc.Condition[ConditionFlag.BetweenAreas] || Svc.Condition[ConditionFlag.BetweenAreas51]) {
            _zone = zone;
            _stableSince = tick;
        }

        var stable = tick - _stableSince > 10000;
        var settled = stable && !inDuty && !pvp;
        var changed = false;
        var slot = 0;

        _secondsByIcon.Clear();
        _current.Clear();

        foreach (var status in player.StatusList) {
            var id = status.StatusId;
            if (!icons.TryGetValue(id, out var icon)) {
                continue;
            }

            _current.Add(id);

            var appeared = !_previous.Contains(id) && settled;
            if (appeared && _lastSeen.TryGetValue(id, out var seenAt) && tick - seenAt > 5000) {
                changed |= _endTimers.Remove(id);
            }

            if (appeared && !_endTimers.ContainsKey(id)) {
                _loadAttempts = 0;
                _nextLoad = 0;
            }

            _lastSeen[id] = tick;

            if (_endTimers.TryGetValue(id, out var end) && end <= now) {
                _endTimers.Remove(id);
                changed = true;
            }

            var reported = slot < 3 && agent != null ? agent->ActionTimeRemaining[slot] : 0;
            if (reported is > 0 and <= MaxSeconds) {
                var newEnd = now + reported * 1000L;

                if (!_endTimers.TryGetValue(id, out end) || Math.Abs(end - newEnd) > 3000) {
                    _endTimers[id] = newEnd;
                    changed = true;
                }
            }

            slot++;

            _secondsByIcon[icon] = _endTimers.TryGetValue(id, out end) ? Math.Max(0, (end - now) / 1000f) : -1f;
        }

        if (_endTimers.Values.Any(end => end <= now)) {
            foreach (var id in _endTimers.Where(pair => pair.Value <= now).Select(pair => pair.Key).ToList()) {
                _endTimers.Remove(id);
                changed = true;
            }
        }

        if (settled) {
            foreach (var id in _endTimers.Keys.Where(key => !_current.Contains(key) && _lastSeen.TryGetValue(key, out var gone) && tick - gone > 5000).ToList()) {
                _endTimers.Remove(id);
                changed = true;
            }

            if (!Svc.Condition[ConditionFlag.BetweenAreas]) {
                _listed.Clear();
            }
        }

        _previous.Clear();
        _previous.UnionWith(_current);
        _listed.UnionWith(_current);

        if (changed) {
            Stored(true);
        }

        if (AddonHelpers.TryGet("FreeCompany", out _)) {
            var log = AtkStage.Instance()->GetStringArrayData(StringArrayType.FreeCompanyActivity);

            if (log != null && log->StringArray != null) {
                var handled = new HashSet<string>();
                var tiersChanged = false;

                for (var i = 0; i < log->Size; i++) {
                    var line = log->StringArray[i].Value;

                    if (line == null) {
                        continue;
                    }

                    var match = ActivatedLine.Match(MemoryHelper.ReadSeStringNullTerminated((nint) line).TextValue);

                    if (!match.Success) {
                        continue;
                    }

                    var name = match.Groups[1].Value.TrimEnd('.', ' ');
                    var baseName = TierSuffix.Replace(name, "");

                    if (!handled.Add(baseName) || _tiers.Contains(name)) {
                        continue;
                    }

                    _tiers.RemoveAll(old => TierSuffix.Replace(old, "") == baseName);
                    _tiers.Add(name);
                    tiersChanged = true;
                }

                if (tiersChanged) {
                    Stored(true);
                }
            }
        }

        var company = InfoProxyFreeCompany.Instance();
        var idle = stable && !inDuty && !pvp && company != null && company->Id != 0 && player.CurrentWorld.RowId == player.HomeWorld.RowId && !Svc.Condition[ConditionFlag.InCombat] && !Svc.Condition[ConditionFlag.BetweenAreas] && !Svc.Condition[ConditionFlag.BetweenAreas51];

        if (Config.FCBuffs.AutoLoad) {
            AutoLoad(agent, idle, tick);
        }

        if (Config.FCBuffs.Reapply) {
            Reapply(agent, idle, tick);
        }
    }

    private static void OpenTab(AtkUnitBase* window, uint tab) {
        var values = stackalloc AtkValue[2];

        values[0].SetInt(0);
        values[1].SetUInt(tab);
        window->FireCallback(2, values);
    }

    private static bool FindRow(AtkUldManager* uld, string name, int depth, out AtkResNode* listNode, out AtkComponentList* list, out int index) {
        listNode = null;
        list = null;
        index = -1;

        if (uld == null || uld->NodeList == null || depth > 3) {
            return false;
        }

        for (var i = 0; i < uld->NodeListCount; i++) {
            var node = uld->NodeList[i];
            if (node == null || (int) node->Type < 1000) {
                continue;
            }

            var component = ((AtkComponentNode*) node)->Component;
            if (component == null) {
                continue;
            }

            if (component->GetComponentType() == ComponentType.List) {
                var candidate = (AtkComponentList*) component;

                for (var row = 0; row < candidate->GetItemCount(); row++) {
                    var renderer = (AtkComponentBase*) candidate->GetItemRenderer(row);
                    if (renderer == null || renderer->UldManager.NodeList == null) {
                        continue;
                    }

                    for (var n = 0; n < renderer->UldManager.NodeListCount; n++) {
                        var textNode = renderer->UldManager.NodeList[n];
                        if (textNode == null || textNode->Type != NodeType.Text || ((AtkTextNode*) textNode)->NodeText.ToString().Trim() != name) {
                            continue;
                        }

                        listNode = node;
                        list = candidate;
                        index = row;

                        return true;
                    }
                }
            }

            if (FindRow(&component->UldManager, name, depth + 1, out listNode, out list, out index)) {
                return true;
            }
        }

        return false;
    }

    private static bool OpenContextMenu(AtkUnitBase* tab, string name) {
        if (!FindRow(&tab->UldManager, name, 0, out var listNode, out var list, out var index)) {
            return false;
        }

        AtkEvent* click = null;

        for (var ev = listNode->AtkEventManager.Event; ev != null; ev = ev->NextEvent) {
            if (ev->State.EventType == AtkEventType.ListItemClick) {
                click = ev;
                break;
            }
        }

        if (click == null) {
            return false;
        }

        var evt = new AtkEvent { Listener = (AtkEventListener*) tab, Target = &AtkStage.Instance()->AtkEventTarget };
        var data = new AtkEventData();

        data.ListItemData.ListItemRenderer = list->GetItemRenderer(index);
        data.ListItemData.SelectedIndex = index;
        data.ListItemData.MouseButtonId = 1;

        tab->ReceiveEvent(AtkEventType.ListItemClick, (int) click->Param, &evt, &data);

        return true;
    }

    private void Reapply(AgentFreeCompany* agent, bool idle, long tick) {
        if (_current.Count > 0) {
            _reTried = false;
        }

        if (_rePhase == 0) {
            var wanted = Config.FCBuffs.ReapplyActions.Where(id => id != 0).Distinct().ToList();
            if (_phase != 0 || agent == null || !idle || _reTried || _current.Count > 0 || wanted.Count == 0 || AddonHelpers.TryGet("FreeCompany", out _)) {
                return;
            }

            _reTried = true;
            _reQueue.Clear();
            _reQueue.AddRange(wanted);
            _hidden = false;
            _reStart = tick;
            _rePhase = 1;
            agent->Show();

            return;
        }

        var name = _reQueue.Count > 0 ? Svc.Data.GetExcelSheet<CompanyAction>()!.GetRow(_reQueue[0]).Name.ExtractText() : string.Empty;
        var timeout = _rePhase switch { 2 => TabTimeout, 3 => MenuTimeout, _ => StepTimeout };
        var failed = _reQueue.Count > 0 && (!idle || tick - _reStart > timeout);

        if (_reQueue.Count == 0 || failed) {
            if (failed) {
                Svc.Chat.PrintError($"[Cat Tweaks] FC Buffs: Couldn't activate {name}. Check your FC rank, credits and unlocked actions.");
            }

            CloseFCWindow();
            _rePhase = 0;
            _reQueue.Clear();

            return;
        }

        if (_rePhase == 1) {
            if (!AddonHelpers.TryGet("FreeCompany", out var window) || !window->IsVisible) {
                return;
            }

            _savedX = window->X;
            _savedY = window->Y;
            _hidden = true;
            window->SetPosition(OffScreen, OffScreen);
            OpenTab(window, ActionsTab);

            _reStart = tick;
            _rePhase = 2;

            return;
        }

        HideTabs();

        if (_rePhase == 2) {
            if (tick - _reStart < 600 || !AddonHelpers.Ready("FreeCompanyAction", out var tab)) {
                return;
            }

            if (OpenContextMenu(tab, name)) {
                _reStart = tick;
                _rePhase = 3;
            }
        } else if (_rePhase == 3) {
            if (!AddonHelpers.Ready("ContextMenu", out var menu)) {
                return;
            }

            foreach (var entry in new AddonMaster.ContextMenu(menu).Entries) {
                if (!entry.Text.StartsWith("Execute", StringComparison.OrdinalIgnoreCase)) {
                    continue;
                }

                if (entry.Select()) {
                    _reStart = tick;
                    _rePhase = 4;
                }

                return;
            }
        } else {
            if (AddonHelpers.Ready("SelectYesno", out var confirm)) {
                new AddonMaster.SelectYesno(confirm).Yes();
            }

            var statuses = Svc.Data.GetExcelSheet<Status>()!;
            var baseName = TierSuffix.Replace(name, "");

            if (_current.Any(id => TierSuffix.Replace(statuses.GetRow(id).Name.ExtractText(), "") == baseName)) {
                _reQueue.RemoveAt(0);
                _reStart = tick;
                _rePhase = 2;
            }
        }
    }

    private void AutoLoad(AgentFreeCompany* agent, bool idle, long tick) {
        var needTimes = _current.Any(id => !_endTimers.ContainsKey(id));
        var needTiers = _current.Count > 0 && _tiers.Count == 0 && !_tiersChecked;

        if (_phase == 1) {
            if (AddonHelpers.TryGet("FreeCompany", out var window) && window->IsVisible) {
                if (!_hidden) {
                    _savedX = window->X;
                    _savedY = window->Y;
                    _hidden = true;

                    OpenTab(window, TopicsTab);
                }

                if (window->X != OffScreen) {
                    window->SetPosition(OffScreen, OffScreen);
                }

                HideTabs();

                if (needTiers && !_logTabOpened && (!needTimes || tick - _loadStart > 1500)) {
                    _logTabOpened = true;
                    OpenTab(window, ActivityTab);
                }
            }

            var opened = _hidden;
            var done = !needTimes && !needTiers;

            if (done || !idle || tick - _loadStart > 5000) {
                CloseFCWindow();

                if (done) {
                    _loadAttempts = 0;
                } else {
                    _nextLoad = tick + (idle ? 30000 : 5000);
                }

                if (opened) {
                    _tiersChecked = true;
                }
            }

            return;
        }

        if (_phase != 0 || _rePhase != 0 || agent == null || _current.Count == 0 || !idle || (!needTimes && !needTiers) || tick < _nextLoad || _loadAttempts >= 4 || AddonHelpers.TryGet("FreeCompany", out _)) {
            return;
        }

        _phase = 1;
        _loadAttempts++;
        _hidden = false;
        _logTabOpened = false;
        _loadStart = tick;
        agent->Show();
    }

    private void OnStatusDraw(AddonEvent type, AddonArgs args) {
        if (Active) {
            Refresh((AtkUnitBase*) args.Addon.Address);
        }
    }

    private void Refresh(AtkUnitBase* addon) {
        if (addon == null || addon->UldManager.NodeList == null || (_secondsByIcon.Count == 0 && _written.Count == 0)) {
            return;
        }

        var FC = Config.FCBuffs;

        ByteColor Pack(Vector3 colour) => new() { R = (byte) Math.Round(Math.Clamp(colour.X, 0f, 1f) * 255f), G = (byte) Math.Round(Math.Clamp(colour.Y, 0f, 1f) * 255f), B = (byte) Math.Round(Math.Clamp(colour.Z, 0f, 1f) * 255f), A = 255 };

        var textColor = FC.CustomColors ? Pack(FC.TextColor) : DefaultText;
        var edgeColor = FC.CustomColors ? Pack(FC.GlowColor) : DefaultEdge;

        for (var i = 0; i < addon->UldManager.NodeListCount; i++) {
            var entry = addon->UldManager.NodeList[i];
            if (entry == null || (int) entry->Type < 1000) {
                continue;
            }

            var component = ((AtkComponentNode*) entry)->Component;
            if (component == null || component->UldManager.NodeList == null) {
                continue;
            }

            AtkResNode* timer = null;
            for (var j = 0; j < component->UldManager.NodeListCount && timer == null; j++) {
                var child = component->UldManager.NodeList[j];

                if (child != null && child->Type == NodeType.Text && child->NodeId == 2) {
                    timer = child;
                }
            }

            if (timer == null) {
                continue;
            }

            var text = (AtkTextNode*) timer;

            if (entry->IsVisible() && _secondsByIcon.TryGetValue(IconOf(component), out var seconds)) {
                text->TextColor = textColor;
                text->EdgeColor = edgeColor;
                text->FontSize = _fontSize;
                text->AlignmentFontType = _align;
                text->TextFlags = _flags;

                timer->ToggleVisibility(true);
                text->SetText(seconds < 0f ? "?" : seconds >= 3600f ? $"{(int) (seconds / 3600f)}h" : seconds >= 60f ? $"{(int) (seconds / 60f)}m" : $"{(int) seconds}");

                if (entry->Width != 0) {
                    ushort width = 0;
                    ushort height = 0;

                    text->GetTextDrawSize(&width, &height);

                    while (width > entry->Width && text->FontSize > MinFontSize) {
                        text->FontSize--;
                        text->GetTextDrawSize(&width, &height);
                    }
                }

                _written[(nint) timer] = text->NodeText.ToString();
            } else if (_written.Remove((nint) timer, out var written)) {
                text->FontSize = _fontSize;

                if (text->NodeText.ToString() == written) {
                    timer->ToggleVisibility(false);
                    text->SetText("");
                }
            } else if (entry->IsVisible() && timer->IsVisible()) {
                _fontSize = text->FontSize;
                _align = text->AlignmentFontType;
                _flags = text->TextFlags;
            }
        }
    }
}
