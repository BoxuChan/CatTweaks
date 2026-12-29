using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using System.Text;

using Dalamud.Bindings.ImGui;
using Dalamud.Interface;
using Dalamud.Interface.Textures;
using Dalamud.Interface.Textures.TextureWraps;
using Dalamud.Interface.Utility.Raii;

using ECommons.DalamudServices;
using ECommons.UIHelpers.AddonMasterImplementations;

using FFXIVClientStructs.FFXIV.Client.UI.Agent;
using FFXIVClientStructs.FFXIV.Component.GUI;
using Lumina.Excel.Sheets;
using Lumina.Text.ReadOnly;

using CatTweaks.Helpers;
using CatTweaks.UI;

namespace CatTweaks.Tweaks;

internal sealed unsafe partial class FCBuffsTweak {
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

    private List<string> GetActionNames() => _actionNames ??= Svc.Data.GetExcelSheet<CompanyAction>()!.Select(row => CleanText(row.Name.ExtractText())).Where(name => name.Length > 0).OrderByDescending(name => name.Length).ToList();

    private string[] GetActivatedParts() {
        return _activatedParts ??= Svc.Data.GetExcelSheet<FCActivity>()!.GetRow(ActivatedRow).Text
            .Where(payload => payload.Type == ReadOnlySePayloadType.Text)
            .Select(payload => Encoding.UTF8.GetString(payload.Body.Span).Replace("\u00AD", string.Empty))
            .Where(part => !string.IsNullOrWhiteSpace(part))
            .ToArray();
    }

    private HashSet<string> GetExecuteTexts() {
        if (_executeTexts != null) {
            return _executeTexts;
        }

        var local = Svc.Data.GetExcelSheet<Addon>()!;

        return _executeTexts = Svc.Data.GetExcelSheet<Addon>(Dalamud.Game.ClientLanguage.English)!
            .Where(row => row.Text.ExtractText() == "Execute")
            .Select(row => CleanText(local.GetRow(row.RowId).Text.ExtractText()))
            .Where(text => text.Length > 0)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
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

        for (var slot = GetActiveLimit(); _rank != 0 && slot < 2; slot++) {
            var confirmed = Config.FCBuffs.ReapplyActions;
            if (actions[slot] != 0 || (confirmed.Count > slot && confirmed[slot] != 0)) {
                actions[slot] = 0;

                if (confirmed.Count > slot) {
                    confirmed[slot] = 0;
                }

                Save();
            }
        }

        if (actions[0] != 0 && actions[1] != 0 && Groups().FirstOrDefault(entry => entry.Tiers.Any(tier => tier.Id == actions[0]))?.Tiers.Any(tier => tier.Id == actions[1]) == true) {
            actions[1] = 0;
            Save();
        }

        var rowStart = ImGui.GetCursorPosX();
        var halfRow = ImGui.GetContentRegionAvail().X * 0.8f / 2f;

        for (var slot = 0; slot < 2; slot++) {
            var id = actions[slot];
            var row = id == 0 ? default : actionSheet.GetRow(id);

            if (slot > 0) {
                ImGui.SameLine(rowStart + halfRow);
            }

            ImGui.BeginGroup();
            ImGui.PushID(slot);

            var cellX = ImGui.GetCursorPosX();
            var locked = slot >= GetActiveLimit() || (slot == 1 && actions[0] == 0);

            ImGui.SetCursorPosX(cellX + (halfRow - LargeTile) / 2f);
            var (clicked, hovered) = Cell("##action", id == 0 ? 0 : (uint) row.Icon, false, locked, LargeTile, false);

            if (clicked && !locked) {
                _pickAction = slot;
                _pickTier = id == 0 ? _pickTier : Math.Max(1, Array.IndexOf(Roman, TierLabel(row.Name.ExtractText())) + 1);
                _openPicker = true;
            }

            if (hovered) {
                WrappedTooltip(locked ? (slot >= GetActiveLimit() ? $"Your FC needs to be rank {RankForActive(slot + 1)} to have {(slot == 0 ? "an action" : "two actions")} active." : "Choose Action 1 first.") : id == 0 ? "Nothing here yet. Click to choose an action." : $"{row.Name.ExtractText()}\n{row.Description.ExtractText().Split('\n')[0]}\n\nClick to change it.");
            }

            var title = $"Action {slot + 1}";
            var name = id == 0 ? "Empty" : row.Name.ExtractText();

            ImGui.SetCursorPosX(cellX + (halfRow - ImGui.CalcTextSize(title).X) / 2f);
            ImGui.TextColored(id == 0 ? Theme.Muted : Theme.Accent, title);

            ImGui.SetCursorPosX(cellX + Math.Max(6f, (halfRow - ImGui.CalcTextSize(name).X) / 2f));
            ImGui.PushTextWrapPos(cellX + halfRow - 6f);
            ImGui.TextUnformatted(name);
            ImGui.PopTextWrapPos();

            ImGui.PopID();
            ImGui.EndGroup();
        }

        if (_openPicker) {
            _openPicker = false;
            ImGui.OpenPopup("##FCReapplyPicker");
        }

        DrawPicker(actions);

        Menu.Gap();

        var pending = !actions.SequenceEqual(Config.FCBuffs.ReapplyActions);
        var buttonWidth = HalfWidth();

        using (ImRaii.Disabled(!pending)) {
            if (Widgets.IconButton("fcconfirm", FontAwesomeIcon.Check, "Confirm Actions", new Vector2(buttonWidth, Widgets.ButtonHeight), pending ? Theme.Primary : Theme.Dark)) {
                Config.FCBuffs.ReapplyActions = new(actions);
                _reTried = false;
                _executeDenied = false;
                Save();
            }
        }

        if (ImGui.IsItemHovered(ImGuiHoveredFlags.AllowWhenDisabled)) {
            WrappedTooltip(pending ? "Save these actions. Cat only starts reapplying them once you confirm." : "Your chosen actions are already confirmed.");
        }

        var failed = _reTried && _rePhase == 0 && _current.Count == 0;

        if (failed) {
            ImGui.SameLine();

            if (Widgets.IconButton("fcretry", FontAwesomeIcon.Redo, "Try Again", new Vector2(buttonWidth, Widgets.ButtonHeight), Theme.Dark)) {
                _reTried = false;
                _executeDenied = false;
            }

            if (ImGui.IsItemHovered()) {
                WrappedTooltip("Have Cat give it another go right now.");
            }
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
        } else if (pending) {
            ImGui.TextColored(Theme.Warn, "You have unconfirmed changes. Press Confirm to let Cat use them.");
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
                    WrappedTooltip(taken ? $"{group.Base} is already set as Action {otherAction + 1}." : has ? $"{group.Base} {match.Tier}\n{match.Description}" : $"{group.Base} doesn't come in Tier {label}.");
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

                    if (_pickAction == 0 && actions[1] != 0) {
                        actions[0] = actions[1];
                        actions[1] = 0;
                    }

                    Save();
                    ImGui.CloseCurrentPopup();
                }
            }
        }

        ImGui.EndPopup();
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
                        if (textNode == null || textNode->Type != NodeType.Text || GetNodeText(textNode) != CleanText(name)) {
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
            var wanted = Config.FCBuffs.ReapplyActions.Where(id => id != 0).Distinct().Take(GetActiveLimit()).ToList();
            if (_phase != 0 || agent == null || !idle || _executeDenied || _reTried || _current.Count > 0 || wanted.Count == 0 || AddonHelpers.TryGet("FreeCompany", out _)) {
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
                var label = CleanText(entry.Text);

                if (!GetExecuteTexts().Any(execute => label.StartsWith(execute, StringComparison.OrdinalIgnoreCase))) {
                    continue;
                }

                if (!entry.Enabled) {
                    Svc.Chat.PrintError($"[Cat Tweaks] FC Buffs: Couldn't activate {name}. Your FC rank isn't allowed to execute company actions. Ask your FC Leader to turn on \"Execute\" for your rank under Rank Settings.");
                    _executeDenied = true;
                    CloseFCWindow();
                    _rePhase = 0;
                    _reQueue.Clear();
                    return;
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

                if (_current.Count >= GetActiveLimit()) {
                    _reQueue.Clear();
                }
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
}
