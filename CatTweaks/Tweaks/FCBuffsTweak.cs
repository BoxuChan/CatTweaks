using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Numerics;
using System.Text.Json;
using System.Text.RegularExpressions;

using Dalamud.Bindings.ImGui;
using Dalamud.Game.Addon.Lifecycle;
using Dalamud.Game.Addon.Lifecycle.AddonArgTypes;
using Dalamud.Game.ClientState.Conditions;
using Dalamud.Interface;
using Dalamud.Interface.Components;
using Dalamud.Interface.Textures;
using Dalamud.Interface.Utility.Raii;
using Dalamud.Memory;

using ECommons.DalamudServices;

using FFXIVClientStructs.FFXIV.Client.Graphics;
using FFXIVClientStructs.FFXIV.Client.UI.Agent;
using FFXIVClientStructs.FFXIV.Component.GUI;

using CatTweaks.Helpers;
using CatTweaks.UI;

namespace CatTweaks.Tweaks;

internal sealed unsafe class FCBuffsTweak : Tweak {
    private static readonly string[] StatusAddons = ["_StatusCustom0", "_StatusCustom1", "_StatusCustom2", "_StatusCustom3", "_Status"];
    private static readonly Regex TierSuffix = new(" I{2,3}$");
    private static readonly Regex ActivatedLine = new("activated the company action [“\"](.+?)[”\"]");
    private static readonly ByteColor DefaultText = new() { R = 201, G = 255, B = 228, A = 255 };
    private static readonly ByteColor DefaultEdge = new() { R = 10, G = 95, B = 36, A = 255 };

    public sealed class FCData {
        public Dictionary<uint, long> Timers { get; set; } = new();
        public List<string> Tiers { get; set; } = new();
    }

    private const short OffScreen = -4000;
    private const int MaxSeconds = 172800;

    private Dictionary<uint, uint>? _iconByStatus;
    private readonly Dictionary<uint, float> _secondsByIcon = new();
    private readonly Dictionary<uint, long> _endTimers = new();
    private readonly Dictionary<nint, string> _written = new();
    private readonly HashSet<uint> _current = new();
    private readonly HashSet<uint> _previous = new();
    private readonly HashSet<uint> _listed = new();
    private readonly List<string> _tiers = new();

    private ulong _charId;
    private uint _zone;
    private uint _blockedZone;
    private long _stableSince = Environment.TickCount64;
    private long _loadStart;
    private int _phase;
    private bool _hidden;
    private bool _logTabOpened;
    private short _savedX;
    private short _savedY;

    private byte _fontSize = 12;
    private byte _align = 4;
    private TextFlags _flags = (TextFlags) 8;

    internal FCBuffsTweak(Config config, Action save) : base(config, save) {
        Svc.PluginInterface.UiBuilder.Draw += OnDraw;
        Svc.AddonLifecycle.RegisterListener(AddonEvent.PreDraw, StatusAddons, OnStatusDraw);
    }

    internal override string Id => "FCBuffs";
    internal override string Name => "FC Buffs";
    internal override FontAwesomeIcon Icon => FontAwesomeIcon.HourglassHalf;

    internal override bool Enabled {
        get => Config.FCBuffs.Enabled;
        set => Config.FCBuffs.Enabled = value;
    }

    public override void Dispose() {
        Svc.PluginInterface.UiBuilder.Draw -= OnDraw;
        Svc.AddonLifecycle.UnregisterListener(AddonEvent.PreDraw, StatusAddons, OnStatusDraw);
        CloseFCWindow();
        ClearTexts();
    }

    internal override void DrawSettings() {
        var FC = Config.FCBuffs;

        Menu.SectionHeader("FC Buffs");
        Menu.Text("See how long your Free Company actions have left without opening the FC menu. The timer shows right under each action's icon in your status bar just like a normal buff ticking down normally would.\n\nThe game only shares these timers when your FC window is opened, so open it once after logging in, or let Cat do it for you below. Cat remembers the timers at all times, even after you log out, so it will tick down fine when you come back!");
        Menu.Gap();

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
            }

            if (_listed.Count == 0) {
                ImGui.TextColored(Theme.Muted, "No Free Company actions are active right now.");
            }

            var statusSheet = Svc.Data.GetExcelSheet<Lumina.Excel.Sheets.Status>()!;
            var actionSheet = Svc.Data.GetExcelSheet<Lumina.Excel.Sheets.CompanyAction>()!;
            var iconSize = ImGui.GetTextLineHeightWithSpacing() * 2f;

            foreach (var statusId in _listed) {
                var statusName = statusSheet.GetRow(statusId).Name.ExtractText();
                var name = _tiers.FirstOrDefault(tier => tier == statusName || tier.StartsWith(statusName + " ")) ?? statusName;
                var action = actionSheet.FirstOrDefault(row => row.RowId != 0 && row.Name.ExtractText() == name);
                var known = action.RowId != 0;
                var icon = Svc.Texture.GetFromGameIcon(new GameIconLookup(known ? (uint) action.Icon : _iconByStatus![statusId])).GetWrapOrEmpty();

                ImGui.Image(icon.Handle, new Vector2(known ? iconSize : iconSize * 0.75f, iconSize));
                ImGui.SameLine();
                ImGui.BeginGroup();
                ImGui.TextUnformatted(name);
                ImGui.TextColored(Theme.Muted, known ? action.Description.ExtractText().Split('\n')[0] : "Open your FC window once to see this action's tier.");

                if (_endTimers.TryGetValue(statusId, out var end)) {
                    var left = TimeSpan.FromMilliseconds(Math.Max(0, end - DateTimeOffset.UtcNow.ToUnixTimeMilliseconds()));
                    ImGui.TextColored(Theme.Accent, $"{(int) left.TotalHours}h {left.Minutes:00}m {left.Seconds:00}s remaining");
                } else {
                    ImGui.TextColored(Theme.Muted, "Timer not loaded yet. Open your FC window once.");
                }

                ImGui.EndGroup();
            }

            Guide.MarkSince("fcbuffs.list", listStart, listWidth);
            ImGui.Spacing();
        }

        Menu.Heading("How should timers be refreshed?");

        var loadStart = ImGui.GetCursorScreenPos();
        var loadWidth = ImGui.GetContentRegionAvail().X;
        var autoLoad = FC.AutoLoad;

        if (Menu.FeatureCheckbox("##FCBuffsAutoLoad", "Automatically open the FC Menu", "Once per login, if a timer is missing, Cat briefly opens your FC window out of sight to read it, then closes it again.\n\nLeave this off if you'd rather open the FC window yourself.", ref autoLoad)) {
            FC.AutoLoad = autoLoad;
            Save();
        }

        Guide.MarkSince("fcbuffs.autoload", loadStart, loadWidth);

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
            if (Widgets.IconButton("fcreset", FontAwesomeIcon.Undo, "Reset to Default", new Vector2(220f, Widgets.ButtonHeight), Theme.Dark)) {
                FC.Hue = 145f;
                FC.TextColor = new Vector3(0.788f, 1f, 0.894f);
                FC.GlowColor = new Vector3(0.039f, 0.373f, 0.141f);
                Save();
            }
        }

        Guide.MarkSince("fcbuffs.colors", colorStart, colorWidth);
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

        var path = Path.Combine(Svc.PluginInterface.GetPluginConfigDirectory(), "buffsStorage.json");

        try {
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

    private void CloseFCWindow() {
        if (_phase != 1) {
            return;
        }

        _phase = 2;

        if (AddonHelpers.TryGet("FreeCompany", out var window)) {
            if (_hidden) {
                window->SetPosition(_savedX, _savedY);
            }

            window->Close(true);
        }
    }

    private void OnDraw() {
        var player = Svc.Objects.LocalPlayer;

        if (!Active || player == null) {
            _stableSince = Environment.TickCount64;
            CloseFCWindow();

            if (_written.Count > 0) {
                ClearTexts();
            }

            return;
        }

        _iconByStatus ??= Svc.Data.GetExcelSheet<Lumina.Excel.Sheets.Status>()!.Where(status => status.IsFcBuff && status.Icon != 0).ToDictionary(status => status.RowId, status => status.Icon);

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
            _previous.Clear();
            _listed.Clear();
            _tiers.Clear();
            _endTimers.Clear();

            Stored(false);
        }

        if (inDuty || zone != _zone) {
            _zone = zone;
            _stableSince = tick;
        }

        var stable = tick - _stableSince > 10000;
        var changed = false;
        var slot = 0;

        _secondsByIcon.Clear();
        _current.Clear();

        foreach (var status in player.StatusList) {
            var id = status.StatusId;
            if (!_iconByStatus.TryGetValue(id, out var icon)) {
                continue;
            }

            _current.Add(id);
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
            } else if (stable && !_endTimers.ContainsKey(id) && !_previous.Contains(id)) {
                _endTimers[id] = now + 24 * 3600 * 1000L;
                changed = true;
            }

            slot++;

            if (_endTimers.TryGetValue(id, out end)) {
                _secondsByIcon[icon] = Math.Max(0, (end - now) / 1000f);
            }
        }

        if (stable) {
            foreach (var id in _endTimers.Keys.Where(key => !_current.Contains(key)).ToList()) {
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

        if (Config.FCBuffs.AutoLoad) {
            AutoLoad(agent, stable && !inDuty, tick);
        }
    }

    private void AutoLoad(AgentFreeCompany* agent, bool calm, long tick) {
        var hasTimes = false;

        for (var i = 0; i < 3 && agent != null; i++) {
            hasTimes |= agent->ActionTimeRemaining[i] is > 0 and <= MaxSeconds;
        }

        var complete = hasTimes && _tiers.Count > 0;

        void OpenTab(AtkUnitBase* window, uint tab) {
            var values = stackalloc AtkValue[2];

            values[0].SetInt(0);
            values[1].SetUInt(tab);
            window->FireCallback(2, values);
        }

        if (_phase == 1) {
            if (AddonHelpers.TryGet("FreeCompany", out var window) && window->IsVisible) {
                if (!_hidden) {
                    _savedX = window->X;
                    _savedY = window->Y;
                    _hidden = true;

                    OpenTab(window, 0);
                }

                if (window->X != OffScreen) {
                    window->SetPosition(OffScreen, OffScreen);
                }

                if (!_logTabOpened && _tiers.Count == 0 && tick - _loadStart > 1000) {
                    _logTabOpened = true;
                    OpenTab(window, 3);
                }
            }

            if (complete || tick - _loadStart > 3000) {
                var opened = _hidden;
                CloseFCWindow();

                if (!opened) {
                    _phase = 0;
                    _blockedZone = _zone;
                }
            }

            return;
        }

        var needsLoad = _current.Any(id => !_endTimers.ContainsKey(id)) || (_current.Count > 0 && _tiers.Count == 0);
        var player = Svc.Objects.LocalPlayer;

        if (_phase != 0 || agent == null || !needsLoad || !calm || complete || player == null || AddonHelpers.TryGet("FreeCompany", out _)) {
            return;
        }

        if (Svc.Condition[ConditionFlag.InCombat] || Svc.Condition[ConditionFlag.BetweenAreas] || Svc.Condition[ConditionFlag.BetweenAreas51]) {
            return;
        }

        if (_zone == _blockedZone || player.CurrentWorld.RowId != player.HomeWorld.RowId) {
            return;
        }

        _phase = 1;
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
                text->SetText(seconds >= 3600f ? $"{(int) (seconds / 3600f)}h" : seconds >= 60f ? $"{(int) (seconds / 60f)}m" : $"{(int) seconds}");
                _written[(nint) timer] = text->NodeText.ToString();

            } else if (_written.Remove((nint) timer, out var written)) {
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
