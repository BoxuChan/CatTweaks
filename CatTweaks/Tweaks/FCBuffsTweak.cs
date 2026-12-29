using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using System.Text.RegularExpressions;
using Action = System.Action;

using Dalamud.Bindings.ImGui;
using Dalamud.Game.Addon.Lifecycle;
using Dalamud.Game.Addon.Lifecycle.AddonArgTypes;
using Dalamud.Game.ClientState.Conditions;
using Dalamud.Interface;
using Dalamud.Interface.Components;
using Dalamud.Interface.Utility.Raii;
using Dalamud.Memory;
using Dalamud.Plugin.Services;

using ECommons.DalamudServices;

using FFXIVClientStructs.FFXIV.Client.Graphics;
using FFXIVClientStructs.FFXIV.Client.UI.Agent;
using FFXIVClientStructs.FFXIV.Client.UI.Info;
using FFXIVClientStructs.FFXIV.Component.GUI;
using Lumina.Excel.Sheets;

using CatTweaks.Helpers;
using CatTweaks.UI;
using Guide = CatTweaks.UI.Guide;

namespace CatTweaks.Tweaks;

internal sealed unsafe partial class FCBuffsTweak : Tweak {
    private static readonly string[] StatusAddons = ["_StatusCustom0", "_StatusCustom1", "_StatusCustom2", "_StatusCustom3", "_Status"];
    private static readonly string[] TabAddons = ["FreeCompanyAction", "FreeCompanyStatus", "FreeCompanyActivity", "FreeCompanyMember", "FreeCompanyRank", "FreeCompanyTopics"];

    private static readonly string[] Roman = ["I", "II", "III"];
    private static readonly Regex TierSuffix = new(" I{2,3}$");

    private static readonly ByteColor DefaultText = new() { R = 201, G = 255, B = 228, A = 255 };
    private static readonly ByteColor DefaultEdge = new() { R = 10, G = 95, B = 36, A = 255 };

    private const uint ActivatedRow = 28;
    private const short OffScreen = -4000;
    private const int MaxSeconds = 172800;

    private const uint TopicsTab = 0;
    private const uint ActivityTab = 3;
    private const uint ActionsTab = 4;

    private const int StepTimeout = 8000;
    private const int TabTimeout = 10000;
    private const int MenuTimeout = 4000;

    private Dictionary<uint, uint>? _iconByStatus;
    private List<ActionGroup>? _groups;
    private List<string>? _actionNames;
    private string[]? _activatedParts;
    private HashSet<string>? _executeTexts;

    private readonly Dictionary<uint, float> _secondsByIcon = new();
    private readonly Dictionary<uint, long> _endTimers = new();
    private readonly Dictionary<uint, long> _lastSeen = new();
    private readonly Dictionary<nint, string> _written = new();
    private readonly HashSet<uint> _current = new();
    private readonly HashSet<uint> _previous = new();
    private readonly HashSet<uint> _listed = new();
    private readonly List<string> _tiers = new();

    private ulong _charId;
    private string _savedSettings = string.Empty;
    private long _settingsCheck;
    private List<uint>? _draft;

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

    private readonly List<uint> _reQueue = new();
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
        StopRestock();
        ClearTexts();
    }

    internal override void DrawSettings() {
        var FC = Config.FCBuffs;

        Menu.SectionHeader("FC Buffs");
        Menu.Text("This tweak was built so that you never have to babysit your Free Company actions. The time left shows right under each action's icon in your status bar just like a normal buff would, and Cat can turn your chosen actions back on when they run out, or even go to your GC and buy more with your FC credits when you're running low on them.\n\nThe game only shares the data when your FC window is opened, so open it once after logging in, or let Cat do it for you below. Cat remembers the timers and the data at all times, even after you log out, so it will tick down fine when you come back!");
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

        ImGui.Spacing();
        DrawHeader();
        ImGui.Spacing();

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
                var statusName = CleanText(statusSheet.GetRow(statusId).Name.ExtractText());
                var name = _tiers.FirstOrDefault(tier => tier == statusName || tier.StartsWith(statusName + " ")) ?? statusName;
                var action = actionSheet.FirstOrDefault(row => row.RowId != 0 && CleanText(row.Name.ExtractText()) == name);
                var known = action.RowId != 0;

                var entryStart = ImGui.GetCursorScreenPos();

                ImGui.SetCursorScreenPos(entryStart with { X = entryStart.X + tile.X + 24f });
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

                var entryHeight = Math.Max(tile.Y, ImGui.GetItemRectMax().Y - entryStart.Y);
                var lineX = entryStart.X + tile.X + 12f;

                ImGui.SetCursorScreenPos(entryStart with { Y = entryStart.Y + (entryHeight - tile.Y) * 0.5f });
                ImGui.Image(IconWrap(known ? (uint) action.Icon : StatusIcons()[statusId]).Handle, tile);
                ImGui.GetWindowDrawList().AddLine(new Vector2(lineX, entryStart.Y + 2f), new Vector2(lineX, entryStart.Y + entryHeight - 2f), ImGui.GetColorU32(ImGuiCol.Border), 1f);
                ImGui.SetCursorScreenPos(entryStart);
                ImGui.Dummy(tile with { Y = entryHeight });

                if (++drawn < _listed.Count) {
                    Menu.Gap();
                }
            }

            Guide.MarkSince("fcbuffs.list", listStart, listWidth);
            ImGui.Spacing();
        }

        Menu.Heading("Automation");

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
            DrawReapply(_draft ??= new(FC.ReapplyActions));
        }

        Guide.MarkSince("fcbuffs.reapply", reapplyStart, reapplyWidth);

        Menu.Gap();
        ImGui.Separator();
        Menu.Gap();

        DrawRestock();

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

    private void ClearTexts() {
        _secondsByIcon.Clear();

        foreach (var name in StatusAddons) {
            if (AddonHelpers.TryGet(name, out var addon)) {
                Refresh(addon);
            }
        }

        _written.Clear();
    }

    private void OnFrame(IFramework framework) {
        var player = Svc.Objects.LocalPlayer;
        if (!Active || player == null) {
            _stableSince = Environment.TickCount64;
            CloseFCWindow();
            StopRestock();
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
            CharacterSettings(true);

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
            ResetRestock();
            Stored(false);

            CharacterSettings(false);
            CharacterSettings(true);
            _draft = null;
        }

        if (tick - _settingsCheck >= 1000) {
            _settingsCheck = tick;
            CharacterSettings(true);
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

                    var text = MemoryHelper.ReadSeStringNullTerminated((nint) line).TextValue.Replace("\u00AD", string.Empty);
                    var parts = GetActivatedParts();

                    if (parts.Length == 0 || !parts.All(part => text.Contains(part, StringComparison.Ordinal))) {
                        continue;
                    }

                    var name = GetActionNames().FirstOrDefault(action => text.Contains(action, StringComparison.Ordinal));

                    if (name == null) {
                        continue;
                    }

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

        TrackGrandCompany();
        TrackName();

        var company = InfoProxyFreeCompany.Instance();
        var idle = stable && !inDuty && !pvp && company != null && company->Id != 0 && player.CurrentWorld.RowId == player.HomeWorld.RowId && !Svc.Condition[ConditionFlag.InCombat] && !Svc.Condition[ConditionFlag.BetweenAreas] && !Svc.Condition[ConditionFlag.BetweenAreas51];

        if (Config.FCBuffs.AutoLoad) {
            AutoLoad(agent, idle && _step == RestockStep.Idle, tick);
        }

        if (Config.FCBuffs.Reapply) {
            Reapply(agent, idle && _step == RestockStep.Idle, tick);
        }

        if (Config.FCBuffs.Restock || _step != RestockStep.Idle) {
            RunRestock(agent, idle, tick);
        }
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

                timer->ToggleVisibility(true);
                text->SetText(seconds < 0f ? "??" : seconds >= 3600f ? $"{(int) (seconds / 3600f)}h" : seconds >= 60f ? $"{(int) (seconds / 60f)}\uE028" : $"{(int) seconds}");

                _written[(nint) timer] = text->NodeText.ToString();
            } else if (_written.Remove((nint) timer, out var written)) {
                if (text->NodeText.ToString() == written) {
                    timer->ToggleVisibility(false);
                    text->SetText("");
                }
            }
        }
    }
}
