using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using System.Text.RegularExpressions;
using System.Threading.Tasks;

using Dalamud.Bindings.ImGui;
using Dalamud.Game.Addon.Lifecycle;
using Dalamud.Game.Addon.Lifecycle.AddonArgTypes;
using Dalamud.Game.ClientState.Conditions;
using Dalamud.Game.ClientState.Objects.Enums;
using Dalamud.Game.ClientState.Objects.Types;
using Dalamud.Interface;
using Dalamud.Interface.Utility.Raii;

using ECommons;
using ECommons.DalamudServices;
using ECommons.ExcelServices.Sheets;
using ECommons.GameFunctions;
using ECommons.UIHelpers.AddonMasterImplementations;

using FFXIVClientStructs.FFXIV.Client.Game.Control;
using FFXIVClientStructs.FFXIV.Client.Game.UI;
using FFXIVClientStructs.FFXIV.Client.UI.Agent;
using FFXIVClientStructs.FFXIV.Client.UI.Info;
using FFXIVClientStructs.FFXIV.Component.GUI;

using CatTweaks.Helpers;
using CatTweaks.UI;

namespace CatTweaks.Tweaks;

internal sealed unsafe partial class FCBuffsTweak {
    private enum RestockStep { Idle, OpenWindow, ReadStock, Travel, Walk, Interact, Menu, Shop }

    private static readonly string[] GrandCompanies = ["", "The Maelstrom", "The Order of the Twin Adder", "The Immortal Flames"];
    private static readonly uint[] GrandCompanyCities = [0, 128, 132, 130];

    private const int TravelTimeout = 120000;
    private const int WalkTimeout = 60000;
    private const int BuyTimeout = 3000;
    private const int RestockCooldown = 900000;
    private const int FailCooldown = 600000;

    private readonly Dictionary<uint, int> _stock = new();
    private readonly List<(uint Id, int Amount)> _toBuy = new();
    private readonly List<string> _purchases = new();

    // Dialogue Sheet Entries for the OIC Quartermaster (Spend company credits (actions))
    private const string ActionsMenuSheet = "custom/001/ComDefFreeCompanyReward_00100";
    private const string ActionsMenuKey = "TEXT_COMDEFFREECOMPANYREWARD_00100_TALK_ACTOR_A1";

    private static HashSet<uint>? _quartermasterIds;

    private byte _grandCompany;
    private byte _rank;
    private byte _standing;
    private uint _credits;
    private bool _creditsKnown;
    private bool _executeDenied;
    private long _scrolledAt;
    private readonly Dictionary<(nint List, int Row), string> _rowsSeen = new();
    private int _restockTier = 1;
    private RestockStep _step;
    private long _restockStart;
    private long _nextRestock;
    private long _lastAction;
    private long _buyAt;
    private bool _stockChecked;
    private bool _stockDirty;
    private bool _afterBuying;
    private bool _commandRequested;
    private bool _restockWaiting;
    private long _remindAt;
    private bool _stockHidden;
    private bool _travelStarted;
    private short _stockX;
    private short _stockY;
    private int _bought;

    private static bool TryCallIpc(Action call) {
        try {
            call();
            return true;
        } catch {
            return false;
        }
    }

    private static bool IsPluginLoaded(string internalName) => Svc.PluginInterface.InstalledPlugins.Any(plugin => plugin.InternalName == internalName && plugin.IsLoaded);

    private static bool IsLifestreamBusy() {
        try {
            if (Svc.PluginInterface.TryGetData<bool[]>("Lifestream.PathIsRunning", out var walking) && walking[0]) {
                return true;
            }

            return Svc.PluginInterface.GetIpcSubscriber<bool>("Lifestream.IsBusy").InvokeFunc();
        } catch {
            return false;
        }
    }

    private static bool IsPathRunning() {
        try {
            if (IsPluginLoaded("vnavmesh") && !Svc.PluginInterface.GetIpcSubscriber<bool>("vnavmesh.Nav.IsReady").InvokeFunc()) {
                return true;
            }

            return Svc.PluginInterface.GetIpcSubscriber<bool>(IsPluginLoaded("vnavmesh") ? "vnavmesh.Path.IsRunning" : "MappingTheRealm.IsMoving").InvokeFunc();
        } catch {
            return false;
        }
    }

    private static IGameObject? FindQuartermaster() {
        _quartermasterIds ??= Svc.Data.GetExcelSheet<Lumina.Excel.Sheets.ENpcResident>(Dalamud.Game.ClientLanguage.English)!.Where(row => row.Singular.ExtractText().Equals("OIC Quartermaster", StringComparison.OrdinalIgnoreCase)).Select(row => row.RowId).ToHashSet();

        return Svc.Objects.FirstOrDefault(obj => obj.ObjectKind == ObjectKind.EventNpc && obj.IsTargetable && _quartermasterIds.Contains(obj.BaseId));
    }

    private static string CleanText(string text) => text.Replace("\u00AD", string.Empty).Trim();

    private static string GetNodeText(AtkResNode* node) => CleanText(((AtkTextNode*) node)->NodeText.GetText());

    private static string GetActionsMenuText() => CleanText(Svc.Data.GetExcelSheet<QuestDialogueText>(name: ActionsMenuSheet)!.FirstOrDefault(row => row.Key.ExtractText() == ActionsMenuKey).Value.ExtractText());

    private void ResetRestock() {
        StopRestock();

        _grandCompany = 0;
        _rank = 0;
        _standing = 0;
        _standingCheck = 0;
        _nameFC = "";
        _tagFC = "";
        _nameCheck = 0;
        _credits = 0;
        _creditsKnown = false;
        _executeDenied = false;
        _stock.Clear();
        _toBuy.Clear();
        _stockChecked = false;
        _stockDirty = false;
        _afterBuying = false;
        _commandRequested = false;
        _restockWaiting = false;
        _remindAt = 0;
        Toast.Dismiss(RestockToast);
        _nextRestock = 0;
    }

    private void HideForRead(AtkUnitBase* addon, bool main) {
        if (addon == null) {
            return;
        }

        if (main && !_stockHidden) {
            _stockX = addon->X;
            _stockY = addon->Y;
            _stockHidden = true;
        }

        addon->SetPosition(OffScreen, OffScreen);
    }

    private void OnReadDraw(AddonEvent type, AddonArgs args) => HideForRead((AtkUnitBase*) args.Addon.Address, args.AddonName == "FreeCompany");

    private void StopRestock() {
        if (_step == RestockStep.Idle) {
            return;
        }

        var reading = _step is RestockStep.OpenWindow or RestockStep.ReadStock;
        var shopping = _step is RestockStep.Interact or RestockStep.Menu or RestockStep.Shop;
        var onFoot = _step is RestockStep.Travel or RestockStep.Walk;

        _step = RestockStep.Idle;
        _stockDirty = true;

        if (reading) {
            Svc.AddonLifecycle.UnregisterListener(OnReadDraw);

            foreach (var tab in TabAddons) {
                if (AddonHelpers.TryGet(tab, out var tabWindow)) {
                    tabWindow->Close(true);
                }
            }

            if (AddonHelpers.TryGet("FreeCompany", out var window)) {
                if (_stockHidden) {
                    window->SetPosition(_stockX, _stockY);
                }

                window->Close(true);
            }
        }

        if (shopping) {
            foreach (var name in new[] { "SelectYesno", "FreeCompanyExchange", "SelectString" }) {
                if (AddonHelpers.TryGet(name, out var addon)) {
                    addon->Close(true);
                }
            }
        }

        if (onFoot) {
            StopWalking();
        }
    }

    private static void StopWalking() {
        TryCallIpc(() => Svc.PluginInterface.GetIpcSubscriber<object>("vnavmesh.Path.Stop").InvokeAction());
        TryCallIpc(() => Svc.PluginInterface.GetIpcSubscriber<object>("MappingTheRealm.Stop").InvokeAction());
    }

    private const string RestockToast = "FCBuffsRestock";

    private void ShowRestockToast() {
        Toast.Show(RestockToast, "Restock FC Actions", "Your FC actions are running low. Restock them now?",
            ("Go Now", RestockNow),
            ("Remind Me Later", () => _remindAt = Environment.TickCount64 + Math.Max(1, Config.FCBuffs.RestockRemindMinutes) * 60000L),
            ("No", () => { }));
    }

    internal void RestockNow() {
        var settings = Config.FCBuffs;
        if (!settings.Restock || !settings.RestockConfirmed || settings.RestockActions.Count == 0) {
            Svc.Chat.PrintError("[Cat Tweaks] FC Buffs: Turn on Restock, add your actions and press Confirm Actions first.");
            return;
        }

        _commandRequested = true;
        _remindAt = 0;
        _stockDirty = true;
        _nextRestock = 0;
    }

    private void FailRestock(long tick, string reason) {
        Svc.Chat.PrintError($"[Cat Tweaks] FC Buffs: Couldn't restock. {reason}");
        StopRestock();

        _afterBuying = false;
        _nextRestock = tick + FailCooldown;
    }

    private void TrackGrandCompany() {
        var proxy = InfoProxyFreeCompany.Instance();
        if (proxy == null || proxy->Id == 0 || !AddonHelpers.TryGet("FreeCompany", out _)) {
            return;
        }

        var changed = false;
        var company = (byte) proxy->GrandCompany;
        if (company is >= 1 and <= 3 && company != _grandCompany) {
            _grandCompany = company;
            changed = true;
        }

        if (proxy->Rank != 0 && proxy->Rank != _rank) {
            _rank = proxy->Rank;
            changed = true;
        }

        if (ReadCredits() is { } credits && (credits != _credits || !_creditsKnown)) {
            _credits = credits;
            _creditsKnown = true;
            changed = true;
        }

        if (changed) {
            Stored(true);
        }
    }


    private static void CollectTexts(AtkUldManager* uld, List<(string Text, float X, float Y)> found, int depth) {
        if (uld == null || uld->NodeList == null || depth > 4) {
            return;
        }

        for (var i = 0; i < uld->NodeListCount; i++) {
            var node = uld->NodeList[i];

            if (node == null || !node->IsVisible()) {
                continue;
            }

            if (node->Type is NodeType.Text or NodeType.Counter) {
                var text = node->Type == NodeType.Text ? GetNodeText(node) : CleanText(((AtkCounterNode*) node)->NodeText.ToString());
                if (text.Length > 0) {
                    found.Add((text, node->ScreenX, node->ScreenY));
                }
            } else if ((int) node->Type >= 1000 && ((AtkComponentNode*) node)->Component != null) {
                CollectTexts(&((AtkComponentNode*) node)->Component->UldManager, found, depth + 1);
            }
        }
    }

    private static long ParseNumber(string text) {
        var digits = new string(text.Where(char.IsAsciiDigit).ToArray());

        return !text.Any(char.IsLetter) && long.TryParse(digits, out var value) ? value : -1;
    }

    private uint? ReadCredits() {
        if (_rank == 0) {
            return null;
        }

        try {
            foreach (var name in TabAddons.Prepend("FreeCompany")) {
                if (!AddonHelpers.Ready(name, out var addon)) {
                    continue;
                }

                var texts = new List<(string Text, float X, float Y)>();
                CollectTexts(&addon->UldManager, texts, 0);

                foreach (var rank in texts.Where(node => node.Text.EndsWith(_rank.ToString()) && new string(node.Text.Where(char.IsAsciiDigit).ToArray()) == _rank.ToString())) {
                    var right = texts.Where(node => node.X > rank.X && Math.Abs(node.Y - rank.Y) <= 14f && ParseNumber(node.Text) >= 0).OrderBy(node => node.X).ToList();

                    if (right.Count > 0 && ParseNumber(right[0].Text) <= uint.MaxValue) {
                        return (uint) ParseNumber(right[0].Text);
                    }
                }
            }
        } catch (Exception e) {
            Svc.Log.Warning(e, "[Cat Tweaks] FC Buffs: Couldn't read the FC credits.");
        }

        return null;
    }

    private int GetStockLimit() {
        var row = _rank == 0 ? null : Svc.Data.GetExcelSheet<Lumina.Excel.Sheets.FCRank>()!.GetRowOrDefault(_rank);

        return row is { FCActionStockNum: > 0 } rank ? rank.FCActionStockNum : 15;
    }

    private int GetActiveLimit() {
        var row = _rank == 0 ? null : Svc.Data.GetExcelSheet<Lumina.Excel.Sheets.FCRank>()!.GetRowOrDefault(_rank);

        return row is { } rank ? rank.FCActionActiveNum : 2;
    }

    private static void WrappedTooltip(string text) {
        ImGui.BeginTooltip();
        ImGui.PushTextWrapPos(ImGui.GetFontSize() * 22f);
        ImGui.TextUnformatted(text);
        ImGui.PopTextWrapPos();
        ImGui.EndTooltip();
    }

    private long PriceOf(Lumina.Excel.Sheets.CompanyAction action) => (long) action.Cost * (Svc.Data.GetExcelSheet<Lumina.Excel.Sheets.FCReputation>()!.GetRowOrDefault(_standing) is { } reputation ? reputation.DiscountRate : 100) / 100;

    private static uint RankForActive(int count) => Svc.Data.GetExcelSheet<Lumina.Excel.Sheets.FCRank>()!.FirstOrDefault(row => row.FCActionActiveNum >= count).RowId;

    private bool FitRestock() {
        var left = GetStockLimit();
        var changed = false;

        foreach (var entry in Config.FCBuffs.RestockActions) {
            var fitted = Math.Clamp(entry.Amount, 0, left);

            if (fitted != entry.Amount) {
                entry.Amount = fitted;
                changed = true;
            }

            left -= fitted;
        }

        return changed;
    }

    private static void FindLists(AtkUldManager* uld, List<nint> found, int depth) {
        if (uld == null || uld->NodeList == null || depth > 3) {
            return;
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
                found.Add((nint) component);
            }

            FindLists(&component->UldManager, found, depth + 1);
        }
    }

    private bool ReadActionRows(AtkUnitBase* tab, Dictionary<string, int> counts, long tick) {
        var lists = new List<nint>();
        FindLists(&tab->UldManager, lists, 0);

        if (lists.Count == 0) {
            return false;
        }

        if (lists.Count > 1) {
            var inactive = lists.MaxBy(address => ((AtkComponentList*) address)->OwnerNode->ScreenY);
            lists.RemoveAll(address => address != inactive);
        }

        var complete = true;

        foreach (var address in lists) {
            var list = (AtkComponentList*) address;
            var firstMissing = -1;

            for (var row = 0; row < list->GetItemCount(); row++) {
                if (_rowsSeen.ContainsKey((address, row))) {
                    continue;
                }

                var renderer = list->IsItemVisible(row) ? (AtkComponentBase*) list->GetItemRenderer(row) : null;
                var texts = new List<string>();

                if (renderer != null && renderer->UldManager.NodeList != null) {
                    for (var n = 0; n < renderer->UldManager.NodeListCount; n++) {
                        var textNode = renderer->UldManager.NodeList[n];

                        if (textNode != null && textNode->Type == NodeType.Text && GetNodeText(textNode).Length > 0) {
                            texts.Add(GetNodeText(textNode));
                        }
                    }
                }

                if (texts.Count > 0 || tick - _restockStart > 4000) {
                    _rowsSeen[(address, row)] = texts.FirstOrDefault(counts.ContainsKey) ?? string.Empty;
                } else if (firstMissing < 0) {
                    firstMissing = row;
                }
            }

            if (firstMissing >= 0) {
                complete = false;

                if (tick - _scrolledAt > 250) {
                    list->ScrollToItem((short) firstMissing);
                    _scrolledAt = tick;
                }
            }
        }

        if (!complete) {
            return false;
        }

        foreach (var name in _rowsSeen.Values.Where(name => name.Length > 0)) {
            counts[name]++;
        }

        return true;
    }

    private int ReadShownStock(AtkUnitBase* tab) {
        var texts = new List<(string Text, float X, float Y)>();
        CollectTexts(&tab->UldManager, texts, 0);

        var shown = texts.Select(node => Regex.Match(node.Text, @"^(\d{1,3})\s*/\s*(\d{1,3})$")).Where(match => match.Success && int.Parse(match.Groups[2].Value) == GetStockLimit()).Select(match => int.Parse(match.Groups[1].Value)).Distinct().ToList();

        return shown.Count == 1 ? shown[0] : -1;
    }

    private void RunRestock(AgentFreeCompany* agent, bool idle, long tick) {
        var settings = Config.FCBuffs;
        var entries = settings.RestockActions.Where(entry => entry.Id != 0).ToList();

        if (_rePhase != 0) {
            _stockDirty = true;
        }

        var unsafeNow = Svc.Condition[ConditionFlag.InCombat] || Svc.Condition[ConditionFlag.BoundByDuty] || Svc.Condition[ConditionFlag.BoundByDuty56] || Svc.Condition[ConditionFlag.BoundByDuty95] || PvPCheck.Active() || Svc.Objects.LocalPlayer is { } self && self.CurrentWorld.RowId != self.HomeWorld.RowId;

        if (_step != RestockStep.Idle && (!settings.Restock || unsafeNow || (!settings.RestockConfirmed && _step >= RestockStep.Travel))) {
            StopRestock();
            return;
        }

        if (_remindAt != 0 && tick >= _remindAt) {
            _remindAt = 0;

            if (_restockWaiting && settings.RestockToast && !settings.RestockAutomatically) {
                ShowRestockToast();
            }
        }

        var elapsed = tick - _restockStart;
        var actions = Svc.Data.GetExcelSheet<Lumina.Excel.Sheets.CompanyAction>()!;

        switch (_step) {
            case RestockStep.Idle:
                if (!idle || _phase != 0 || _rePhase != 0 || agent == null || tick < _nextRestock || entries.Count == 0 || (_stockChecked && !_stockDirty) || AddonHelpers.TryGet("FreeCompany", out _)) {
                    return;
                }

                _stockHidden = false;
                _restockStart = tick;
                _step = RestockStep.OpenWindow;
                Svc.AddonLifecycle.RegisterListener(AddonEvent.PreDraw, [.. TabAddons, "FreeCompany"], OnReadDraw);
                agent->Show();
                return;

            case RestockStep.OpenWindow:
                if (elapsed > StepTimeout) {
                    FailRestock(tick, "Your FC window didn't open.");
                    return;
                }

                if (!AddonHelpers.TryGet("FreeCompany", out var window) || !window->IsVisible) {
                    return;
                }

                HideForRead(window, true);
                OpenTab(window, ActionsTab);

                _rowsSeen.Clear();
                _scrolledAt = 0;
                _restockStart = tick;
                _step = RestockStep.ReadStock;
                return;

            case RestockStep.ReadStock:
                HideTabs();

                if (elapsed > TabTimeout) {
                    FailRestock(tick, "Your FC action list didn't load.");
                    return;
                }

                if (elapsed < 600 || !AddonHelpers.Ready("FreeCompanyAction", out var tab)) {
                    return;
                }

                var counts = GetActionNames().Distinct().ToDictionary(label => label, _ => 0);
                var shown = -1;
                bool done;

                try {
                    done = ReadActionRows(tab, counts, tick);
                    shown = done ? ReadShownStock(tab) : -1;
                } catch (Exception e) {
                    Svc.Log.Warning(e, "[Cat Tweaks] FC Buffs: Couldn't read the FC action list.");
                    FailRestock(tick, "Cat couldn't read your FC's action list. Open the Actions tab of your FC window once and press \"Check stock now\".");
                    return;
                }

                if (!done) {
                    return;
                }

                if (shown >= 0 && shown != counts.Values.Sum()) {
                    FailRestock(tick, $"Cat counted {counts.Values.Sum()} inactive actions but your FC window shows {shown}. Open the Actions tab of your FC window and press \"Check stock now\" to try again.");
                    return;
                }

                if (FitRestock()) {
                    Save();
                }

                var total = counts.Values.Sum();
                var room = Math.Max(0, GetStockLimit() - total);
                if (ReadCredits() is { } freshCredits) {
                    _credits = freshCredits;
                    _creditsKnown = true;
                }

                var credits = (long) _credits;
                var creditsKnown = _creditsKnown;
                var problems = new List<string>();

                _toBuy.Clear();

                foreach (var entry in entries) {
                    var row = actions.GetRow(entry.Id);
                    var label = row.Name.ExtractText();
                    var have = counts[CleanText(label)];
                    _stock[entry.Id] = have;

                    var missing = Math.Min(entry.Amount, GetStockLimit()) - have;
                    if (have > entry.MinStock || missing <= 0) {
                        continue;
                    }

                    if (!row.Purchasable) {
                        problems.Add($"{label} can't be bought with FC credits. Take it off the list.");
                        continue;
                    }

                    if (_rank != 0 && row.FCRank.RowId > _rank) {
                        problems.Add($"{label} needs FC rank {row.FCRank.RowId} but your FC is rank {_rank}. Take it off the list until your FC ranks up.");
                        continue;
                    }

                    if (room <= 0) {
                        problems.Add($"Your FC already holds {total} of the {GetStockLimit()} inactive actions its rank allows, so there's no space for {label}. Activate or discard some actions, or lower \"Buy to\" on the other actions.");
                        continue;
                    }

                    var cost = Math.Max(1L, PriceOf(row));
                    var buy = Math.Min(Math.Min(missing, room), !creditsKnown ? int.MaxValue : (int) Math.Min(int.MaxValue, credits / cost));

                    if (buy <= 0) {
                        problems.Add($"Your FC has {credits:N0} credits but {label} costs {cost:N0} each. Earn more credits or take it off the list.");
                        continue;
                    }

                    if (buy < Math.Min(missing, room)) {
                        problems.Add($"Your FC can only afford {buy} of the {Math.Min(missing, room)} {label} it needs ({credits:N0} credits, {cost:N0} each). Cat will buy what it can.");
                    }

                    _toBuy.Add((entry.Id, buy));
                    room -= buy;
                    credits -= buy * cost;
                }

                foreach (var problem in problems) {
                    Svc.Chat.PrintError($"[Cat Tweaks] FC Buffs: Can't restock. {problem}");
                }

                Stored(true);
                StopRestock();

                _stockChecked = true;
                _stockDirty = false;

                if (_afterBuying) {
                    _afterBuying = false;
                    _nextRestock = tick + RestockCooldown;
                    return;
                }

                if (_toBuy.Count == 0 || !settings.RestockConfirmed) {
                    if (_commandRequested && _toBuy.Count == 0) {
                        Svc.Chat.Print("[Cat Tweaks] FC Buffs: Nothing needs restocking right now.");
                    }

                    _commandRequested = false;
                    _restockWaiting = false;
                    Toast.Dismiss(RestockToast);
                    return;
                }

                if (!settings.RestockAutomatically && !_commandRequested) {
                    if (!_restockWaiting) {
                        _restockWaiting = true;

                        Svc.Chat.Print("[Cat Tweaks] FC Buffs: Your actions are running low. Type /cat restock when you want Cat to restock them.");

                        if (settings.RestockToast) {
                            ShowRestockToast();
                        }
                    }

                    return;
                }

                _commandRequested = false;
                _restockWaiting = false;
                Toast.Dismiss(RestockToast);
                _purchases.Clear();
                _travelStarted = false;
                _restockStart = tick;
                _step = RestockStep.Travel;
                return;

            case RestockStep.Travel:
                var own = PlayerState.Instance()->GrandCompany;
                var company = _grandCompany != 0 ? _grandCompany : own;

                if (company is < 1 or > 3) {
                    FailRestock(tick, "Cat doesn't know your Grand Company yet. Open your FC window once.");
                    return;
                }

                if (!_travelStarted && Svc.ClientState.TerritoryType == GrandCompanyCities[company] && FindQuartermaster() != null) {
                    _restockStart = tick;
                    _lastAction = 0;
                    _step = RestockStep.Walk;
                    return;
                }

                if (!_travelStarted) {
                    if (!TryCallIpc(() => Svc.PluginInterface.GetIpcSubscriber<string, object>("Lifestream.ExecuteCommand").InvokeAction("fcgc"))) {
                        FailRestock(tick, "Lifestream is needed to travel to your Grand Company.");
                        return;
                    }

                    _travelStarted = true;
                    _restockStart = tick;
                    return;
                }

                if (elapsed > TravelTimeout) {
                    FailRestock(tick, "Travelling to your Grand Company took too long.");
                    return;
                }

                if (!Svc.Condition[ConditionFlag.BetweenAreas] && !Svc.Condition[ConditionFlag.Casting] && Svc.ClientState.TerritoryType == GrandCompanyCities[company] && FindQuartermaster() != null) {
                    TryCallIpc(() => Svc.PluginInterface.GetIpcSubscriber<object>("Lifestream.Abort").InvokeAction());

                    _lastAction = 0;
                    _restockStart = tick;
                    _step = RestockStep.Walk;
                    return;
                }

                if (elapsed > 3000 && !Svc.Condition[ConditionFlag.BetweenAreas] && !IsLifestreamBusy() && Svc.ClientState.TerritoryType == GrandCompanyCities[company]) {
                    _lastAction = 0;
                    _restockStart = tick;
                    _step = RestockStep.Walk;
                }

                return;

            case RestockStep.Walk:
                var npc = FindQuartermaster();
                var me = Svc.Objects.LocalPlayer;

                if (npc == null || me == null) {
                    if (elapsed > 20000) {
                        FailRestock(tick, "Couldn't find the OIC Quartermaster.");
                    }

                    return;
                }

                if (Vector3.Distance(me.Position, npc.Position) <= 4f) {
                    StopWalking();

                    _lastAction = 0;
                    _restockStart = tick;
                    _step = RestockStep.Interact;
                    return;
                }

                if (elapsed > WalkTimeout) {
                    FailRestock(tick, "Walking to the OIC Quartermaster took too long.");
                    return;
                }

                if (tick - _lastAction > 3000 && !IsPathRunning() && !IsLifestreamBusy()) {
                    _lastAction = tick;

                    var walking = IsPluginLoaded("vnavmesh") ? TryCallIpc(() => Svc.PluginInterface.GetIpcSubscriber<Vector3, bool, bool>("vnavmesh.SimpleMove.PathfindAndMoveTo").InvokeFunc(npc.Position, false)) : IsPluginLoaded("MappingTheRealm") && TryCallIpc(() => Svc.PluginInterface.GetIpcSubscriber<Vector3, bool, Task>("MappingTheRealm.MoveTo").InvokeFunc(npc.Position, false));
                    if (!walking) {
                        FailRestock(tick, "Cat needs vnavmesh or Mapping the Realm to walk to the OIC Quartermaster.");
                    }
                }

                return;

            case RestockStep.Interact:
                if (elapsed > 15000) {
                    FailRestock(tick, "The OIC Quartermaster didn't respond.");
                    return;
                }

                if (AddonHelpers.Ready("Talk", out var talk)) {
                    new AddonMaster.Talk(talk).Click();
                    return;
                }

                if (AddonHelpers.Ready("SelectString", out _) || AddonHelpers.Ready("FreeCompanyExchange", out _)) {
                    _restockStart = tick;
                    _step = RestockStep.Menu;
                    return;
                }

                if (tick - _lastAction > 1500 && FindQuartermaster() is { } target) {
                    _lastAction = tick;
                    Svc.Targets.Target = target;
                    TargetSystem.Instance()->InteractWithObject(target.Struct(), false);
                }

                return;

            case RestockStep.Menu:
                if (elapsed > StepTimeout) {
                    FailRestock(tick, "Couldn't open the company actions shop.");
                    return;
                }

                if (AddonHelpers.Ready("FreeCompanyExchange", out _)) {
                    _bought = 0;
                    _buyAt = 0;
                    _lastAction = tick;
                    _restockStart = tick;
                    _step = RestockStep.Shop;
                    return;
                }

                if (!AddonHelpers.Ready("SelectString", out var menu)) {
                    return;
                }

                var wanted = GetActionsMenuText();

                var master = new AddonMaster.SelectString(menu);

                foreach (var entry in master.Entries) {
                    if (wanted.Length > 0 && CleanText(entry.Text).Equals(wanted, StringComparison.OrdinalIgnoreCase)) {
                        if (entry.Index < master.ListItems.Count && !master.ListItems[entry.Index].Value->IsEnabled) {
                            FailRestock(tick, "Your FC rank isn't allowed to spend company credits. Ask your FC Leader to turn on \"Company Credits\" for your rank under Rank Settings.");
                            return;
                        }

                        entry.Select();
                        return;
                    }
                }

                return;

            case RestockStep.Shop:
                if (_buyAt != 0 && AddonHelpers.Ready("SelectYesno", out var confirm)) {
                    new AddonMaster.SelectYesno(confirm).Yes();
                    _bought++;
                    _buyAt = 0;
                    _lastAction = tick;
                    return;
                }

                if (!AddonHelpers.Ready("FreeCompanyExchange", out var shopWindow)) {
                    if (elapsed > StepTimeout * 2) {
                        FailRestock(tick, "The company actions shop closed unexpectedly.");
                    }

                    return;
                }

                var shop = new AddonMaster.FreeCompanyExchange(shopWindow);

                if (!shop.IsReady || tick - _lastAction < 900) {
                    return;
                }

                if (_toBuy.Count == 0) {
                    if (_purchases.Count > 0) {
                        Svc.Chat.Print($"[Cat Tweaks] FC Buffs: Restocked {string.Join(", ", _purchases)}.");
                    }

                    StopRestock();
                    _stockDirty = true;
                    _afterBuying = true;
                    _standingCheck = 0;
                    _nextRestock = tick + 2000;
                    return;
                }

                var (id, amount) = _toBuy[0];
                var actionName = actions.GetRow(id).Name.ExtractText();

                if (_bought >= amount) {
                    _purchases.Add($"{_bought}x {actionName}");
                    _toBuy.RemoveAt(0);
                    _bought = 0;
                    return;
                }

                var offer = shop.Entries.FirstOrDefault(item => item.Action.RowId == id);

                if (offer == null || (_buyAt != 0 && tick - _buyAt > BuyTimeout)) {
                    Svc.Chat.PrintError($"[Cat Tweaks] FC Buffs: Couldn't buy {actionName}. Check that your rank may spend company credits, that your FC has the credits and rank for it and that its inactive list isn't full.");
                    _toBuy.RemoveAt(0);
                    _bought = 0;
                    _buyAt = 0;
                    return;
                }

                if (_buyAt == 0) {
                    _buyAt = tick;
                    offer.Buy();
                }

                return;
        }
    }

    private bool DrawRestockRow(RestockEntry entry, Lumina.Excel.Sheets.CompanyAction action) {
        var start = ImGui.GetCursorPos();
        var width = ImGui.GetContentRegionAvail().X - 4f;
        var spacing = ImGui.GetStyle().ItemSpacing;
        var height = ImGui.GetFrameHeight() * 2f + spacing.Y;
        var remove = Rows.RowHeight;
        var field = ImGui.GetTextLineHeight() * 3f;
        var fieldX = start.X + width - remove - spacing.X * 2f - field;
        var labelX = fieldX - spacing.X - ImGui.CalcTextSize("Restock at").X;
        var textY = start.Y + (height - ImGui.GetTextLineHeight() * 2f - spacing.Y) * 0.5f;

        ImGui.Image(IconWrap((uint) action.Icon).Handle, new Vector2(height));
        var hovered = ImGui.IsItemHovered();

        ImGui.SetCursorPos(new Vector2(start.X + height + spacing.X, textY));
        ImGui.BeginGroup();
        ImGui.TextUnformatted(action.Name.ExtractText());
        ImGui.TextColored(Theme.Muted, _stock.TryGetValue(entry.Id, out var have) ? $"{have} in stock" : "Stock not checked yet");
        ImGui.EndGroup();

        if (hovered || ImGui.IsItemHovered()) {
            WrappedTooltip($"{action.Description.ExtractText().Split('\n')[0]}\n\nOne costs {PriceOf(action):N0} credits, buying {entry.Amount} costs {PriceOf(action) * entry.Amount:N0}.");
        }

        var minimum = entry.MinStock;

        ImGui.SetCursorPos(new Vector2(labelX, start.Y));
        ImGui.AlignTextToFramePadding();
        ImGui.TextColored(Theme.Muted, "Restock at");
        ImGui.SetCursorPos(new Vector2(fieldX, start.Y));
        ImGui.SetNextItemWidth(field);

        if (ImGui.InputInt("##min", ref minimum, 0, 0)) {
            entry.MinStock = Math.Clamp(minimum, 0, GetStockLimit());
            Config.FCBuffs.RestockConfirmed = false;
            _stockChecked = false;
            Save();
        }

        if (ImGui.IsItemHovered()) {
            WrappedTooltip("Cat goes shopping once you're down to this many or fewer.");
        }

        var amount = entry.Amount;
        var secondY = start.Y + ImGui.GetFrameHeight() + spacing.Y;
        var price = PriceOf(action) * Math.Max(0, entry.Amount - have);
        var priceText = price > 0 ? $"{price:N0} credits" : "Stocked up";

        ImGui.SetCursorPos(new Vector2(labelX - spacing.X * 2f - ImGui.CalcTextSize(priceText).X, secondY));
        ImGui.AlignTextToFramePadding();
        ImGui.TextColored(price == 0 || !_creditsKnown ? Theme.Muted : price <= _credits ? Theme.Good : new Vector4(0.90f, 0.40f, 0.45f, 1f), priceText);

        ImGui.SetCursorPos(new Vector2(labelX, secondY));
        ImGui.AlignTextToFramePadding();
        ImGui.TextColored(Theme.Muted, "Buy to");
        ImGui.SetCursorPos(new Vector2(fieldX, secondY));
        ImGui.SetNextItemWidth(field);

        var others = Config.FCBuffs.RestockActions.Where(other => other != entry).Sum(other => other.Amount);

        if (ImGui.InputInt("##amount", ref amount, 0, 0)) {
            entry.Amount = Math.Clamp(amount, 0, Math.Max(0, GetStockLimit() - others));
            Config.FCBuffs.RestockConfirmed = false;
            Save();
        }

        if (ImGui.IsItemHovered()) {
            WrappedTooltip($"Cat buys until your FC has this many of this action.\n\nYour FC can hold {GetStockLimit()} actions in total at its rank, shared by everything on this list. The most you can set here is {Math.Max(0, GetStockLimit() - others)}.");
        }

        ImGui.SetCursorPos(new Vector2(start.X + width - remove, start.Y + (height - remove) * 0.5f));

        var button = ImGui.GetCursorScreenPos();
        var removed = Rows.DrawIconButton(new Rows.Row(button, button, remove), new Rows.Cell(button.X, remove), "remove", FontAwesomeIcon.Times, Rows.DimColour, new Vector4(0.95f, 0.35f, 0.40f, 1f));

        if (ImGui.IsItemHovered()) {
            WrappedTooltip("Take this action off the list.");
        }

        ImGui.SetCursorPos(start);
        ImGui.Dummy(new Vector2(width, height));
        ImGui.Spacing();

        return removed;
    }

    private void DrawRestock() {
        var FC = Config.FCBuffs;
        var restock = FC.Restock;
        var restockStart = ImGui.GetCursorScreenPos();
        var restockWidth = ImGui.GetContentRegionAvail().X;

        ImGui.Spacing();

        if (Menu.FeatureCheckbox("##FCBuffsRestock", "Restock actions at your Grand Company", "When an action on your list is almost used up, Cat tells you in chat. Type /cat restock and it goes to your Grand Company, talks to the Quartermaster and buys more with your FC credits.\n\nYou'll need Lifestream to get there, vnavmesh or Mapping the Realm to walk to the Quartermaster, an FC rank that may spend credits and enough credits. The Requirements page tells you where to get them.", ref restock, () => {
            if (!FC.SeenNew) {
                ImGui.TextColored(Theme.NewTag, "NEW!");
            }
        })) {
            FC.Restock = restock;
            FC.RestockConfirmed = false;
            _stockChecked = false;
            Save();
        }

        FC.RestockActions ??= new();

        if (FitRestock()) {
            Save();
        }

        using var disabled = ImRaii.Disabled(!restock);
        var automatic = FC.RestockAutomatically;

        if (automatic == false) {
            ImGui.TextColored(Theme.Accent, "You will need to use the command /cat restock to tell Cat to go shopping.");
            ImGui.Spacing();
        }

        var toast = FC.RestockToast;

        if (ImGui.Checkbox("Restock Automatically##FCRestockAuto", ref automatic)) {
            FC.RestockAutomatically = automatic;

            if (automatic) {
                _restockWaiting = false;
                _stockChecked = false;
                _nextRestock = 0;
                _remindAt = 0;
                Toast.Dismiss(RestockToast);
            }

            Save();
        }

        if (ImGui.IsItemHovered()) {
            WrappedTooltip("Cat goes shopping on its own when your actions run low. Leave this off and it tells you in chat instead, then waits for /cat restock.");
        }

        ImGui.Spacing();
        using (ImRaii.Disabled(automatic)) {
            if (ImGui.Checkbox("Ask me with a pop-up##FCRestockToast", ref toast)) {
                FC.RestockToast = toast;
                Save();
            }

            if (ImGui.IsItemHovered()) {
                WrappedTooltip("Shows a pop-up when your actions run low with buttons for you to choose from. Cat will wait for your answer, and /cat restock still works.");
            }

            ImGui.SameLine(0f, 28f);
            ImGui.AlignTextToFramePadding();
            using (ImRaii.Disabled(!toast)) {
                ImGui.TextColored(Theme.Muted, "Remind me after");
                ImGui.SameLine();
                ImGui.SetNextItemWidth(60f);

                var remind = FC.RestockRemindMinutes;

                if (ImGui.InputInt("##FCRestockRemind", ref remind, 0, 0)) {
                    FC.RestockRemindMinutes = Math.Clamp(remind, 1, 120);
                    Save();
                }

                if (ImGui.IsItemHovered(ImGuiHoveredFlags.AllowWhenDisabled)) {
                    WrappedTooltip("How much time Cat waits for before showing the pop-up again after you pick Remind Me Later.");
                }

                ImGui.SameLine();
                ImGui.AlignTextToFramePadding();
                ImGui.TextColored(Theme.Muted, "min");
            }

            ImGui.Spacing();

            using (ImRaii.Disabled(!toast)) {
                var movable = Config.ToastMovable;

                if (Menu.FeatureCheckbox("##FCRestockToastMovable", "Unlock Toast Pop-Up", "Drag the pop-up anywhere on screen. Turn this off and it stays where you left it.\nWhile this is ticked an example pop-up is shown so you can place it.", ref movable, () => {
                    var size = ImGui.GetFrameHeight() + 4f;
                    ImGui.SetCursorPosY(ImGui.GetCursorPosY() - 2f);

                    using (ImRaii.Disabled(!Config.ToastHasPos)) {
                        if (Widgets.IconButton("resettoastpos", FontAwesomeIcon.Undo, string.Empty, new Vector2(size, size), Theme.Dark)) {
                            Config.ToastHasPos = false;
                            Toast.ResetRequested = true;
                            Save();
                        }
                    }

                    if (ImGui.IsItemHovered(ImGuiHoveredFlags.AllowWhenDisabled)) {
                        ImGui.SetTooltip(Config.ToastHasPos ? "Reset Position" : "The pop-up is already at its default position");
                    }
                })) {
                    Config.ToastMovable = movable;
                    Save();
                }

                if (movable && toast && !automatic) {
                    Toast.Preview("FCBuffsRestockExample", "Restock FC Actions", "Your FC actions are running low. Restock them now?", "Go Now", "Remind Me Later", "No");
                }
            }
        }

        Menu.Gap();
        var actions = Svc.Data.GetExcelSheet<Lumina.Excel.Sheets.CompanyAction>()!;

        ImGui.Spacing();

        var statSize = new Vector2(HalfWidth(), Widgets.ButtonHeight);
        using (ImRaii.Disabled(FC.RestockActions.Count == 0)) {
            if (Widgets.IconButton("fcrestockcheck", FontAwesomeIcon.Sync, "Check Stock Now", statSize, Theme.Dark)) {
                _stockChecked = false;
                _nextRestock = 0;
            }
        }

        if (ImGui.IsItemHovered(ImGuiHoveredFlags.AllowWhenDisabled)) {
            WrappedTooltip("Have Cat look at your FC's stock right now instead of waiting.");
        }

        if (_creditsKnown) {
            ImGui.SameLine();

            var corner = ImGui.GetCursorScreenPos();
            var total = $"{_credits:N0} credits";
            var coins = FontAwesomeIcon.Coins.ToIconString();
            var gap = ImGui.GetStyle().ItemSpacing.X;
            var draw = ImGui.GetWindowDrawList();
            float coinsWidth;

            using (ImRaii.PushFont(UiBuilder.IconFont)) {
                coinsWidth = ImGui.CalcTextSize(coins).X;
            }

            var textX = corner.X + (statSize.X - coinsWidth - gap - ImGui.CalcTextSize(total).X) * 0.5f;
            var textY = corner.Y + (statSize.Y - ImGui.GetTextLineHeight()) * 0.5f;

            draw.AddRectFilled(corner, corner + statSize, ImGui.ColorConvertFloat4ToU32(new Vector4(1f, 1f, 1f, 0.05f)), 6f);

            using (ImRaii.PushFont(UiBuilder.IconFont)) {
                draw.AddText(new Vector2(textX, textY), ImGui.GetColorU32(Theme.Accent), coins);
            }

            draw.AddText(new Vector2(textX + coinsWidth + gap, textY), ImGui.GetColorU32(ImGuiCol.Text), total);
            ImGui.Dummy(statSize);

            if (ImGui.IsItemHovered()) {
                WrappedTooltip("Your Free Company's credits.");
            }
        }

        ImGui.Spacing();

        if (FC.RestockActions.Count == 0) {
            ImGui.TextColored(Theme.Muted, "Your restock list is empty.");
        } else {
            var removeAt = -1;

            for (var i = 0; i < FC.RestockActions.Count; i++) {
                ImGui.PushID(i);
                if (DrawRestockRow(FC.RestockActions[i], actions.GetRow(FC.RestockActions[i].Id))) {
                    removeAt = i;
                }

                ImGui.PopID();
            }

            if (removeAt >= 0) {
                FC.RestockActions.RemoveAt(removeAt);
                FC.RestockConfirmed = false;
                Save();
            }
        }

        Menu.Gap();

        var buttonSize = new Vector2(HalfWidth(), Widgets.ButtonHeight);

        if (Widgets.IconButton("fcrestockadd", FontAwesomeIcon.Plus, "Add an Action", buttonSize, Theme.Primary)) {
            ImGui.OpenPopup("##FCRestockPicker");
        }

        ImGui.SameLine();

        var pending = restock && FC.RestockActions.Count > 0 && !FC.RestockConfirmed;

        using (ImRaii.Disabled(!pending)) {
            if (Widgets.IconButton("fcrestockconfirm", FontAwesomeIcon.Check, "Confirm Actions", buttonSize, pending ? Theme.Primary : Theme.Dark)) {
                FC.RestockConfirmed = true;
                _stockChecked = false;
                _nextRestock = 0;
                Save();
            }
        }

        if (ImGui.IsItemHovered(ImGuiHoveredFlags.AllowWhenDisabled)) {
            WrappedTooltip(FC.RestockConfirmed ? "This list is confirmed." : "Cat only goes shopping once you confirm your list.");
        }

        bool open;
        using (ImRaii.PushStyle(ImGuiStyleVar.WindowPadding, new Vector2(16f, 14f))) {
            open = ImGui.BeginPopup("##FCRestockPicker");
        }

        if (open) {
            using (ImRaii.PushStyle(ImGuiStyleVar.ItemSpacing, new Vector2(8f, 8f))) {
                const int columns = 6;
                const float gap = 8f;

                var groups = Groups();
                var english = Svc.Data.GetExcelSheet<Lumina.Excel.Sheets.CompanyAction>(Dalamud.Game.ClientLanguage.English)!;
                var gridWidth = columns * (TileSize + 8f) + (columns - 1) * gap;
                var tierWidth = (gridWidth - gap) / 2f;
                var tierHeight = ImGui.GetFrameHeight() * 1.4f;

                ImGui.TextColored(Theme.Accent, "Add an Action");
                ImGui.SameLine();
                ImGui.TextColored(Theme.Muted, "•   Please pick a tier, then an action.");

                for (var tier = 1; tier <= 2; tier++) {
                    if (tier > 1) {
                        ImGui.SameLine();
                    }

                    var active = _restockTier == tier;

                    using (ImRaii.PushColor(ImGuiCol.Button, active ? Theme.Primary : Theme.Dark).Push(ImGuiCol.ButtonHovered, active ? Theme.Primary : Theme.PrimaryHover)) {
                        if (ImGui.Button($"Tier {Roman[tier - 1]}##restocktier{tier}", new Vector2(tierWidth, tierHeight))) {
                            _restockTier = tier;
                        }
                    }
                }

                for (var i = 0; i < groups.Count; i++) {
                    var match = groups[i].Tiers.FirstOrDefault(tier => tier.Tier == Roman[_restockTier - 1]);
                    var listed = FC.RestockActions.Any(entry => entry.Id == match.Id);
                    var craftOnly = match.Id != 0 && english.GetRow(match.Id).Name.ExtractText().EndsWith(" III");

                    if (i % columns != 0) {
                        ImGui.SameLine();
                    }

                    ImGui.PushID(i);

                    var (clicked, hovered) = Cell("##restockpick", match.Id != 0 ? match.Icon : groups[i].Icon, false, match.Id == 0 || listed || craftOnly);

                    if (hovered) {
                        WrappedTooltip(craftOnly ? $"{groups[i].Base} {match.Tier} has to be crafted, it can't be bought." : listed ? $"{groups[i].Base} {match.Tier} is already on your list." : match.Id != 0 ? $"{groups[i].Base} {match.Tier}\n{match.Description}\n\nCosts {PriceOf(actions.GetRow(match.Id)):N0} credits." : $"{groups[i].Base} doesn't come in Tier {Roman[_restockTier - 1]}.");
                    }

                    if (clicked && match.Id != 0 && !listed && !craftOnly) {
                        var left = Math.Max(0, GetStockLimit() - FC.RestockActions.Sum(entry => entry.Amount));

                        FC.RestockActions.Add(new RestockEntry { Id = match.Id, Amount = Math.Min(5, left) });
                        FC.RestockConfirmed = false;
                        _stockChecked = false;
                        Save();
                        ImGui.CloseCurrentPopup();
                    }

                    ImGui.PopID();
                }

                ImGui.Separator();
                ImGui.TextColored(Theme.Muted, "Tier III actions can't be bought, they have to be crafted,\nso they aren't listed here. Greyed out actions don't come\nin this tier or are already on your list.");
            }

            ImGui.EndPopup();
        }

        ImGui.Spacing();
        ImGui.AlignTextToFramePadding();
        ImGui.TextColored(Theme.Muted, "Status:");
        ImGui.SameLine();

        if (_step != RestockStep.Idle) {
            ImGui.TextColored(Theme.Muted, "Working on it...");
        } else if (!restock) {
            ImGui.TextColored(Theme.Muted, "This module has been turned off.");
        } else if (FC.RestockActions.Count == 0) {
            ImGui.TextColored(Theme.Warn, "Add an action to get started.");
        } else if (!FC.RestockConfirmed) {
            ImGui.TextColored(Theme.Warn, "Press Confirm Actions and Cat will start.");
        } else if (!FC.RestockAutomatically) {
            ImGui.TextColored(Theme.Good, $"Module is ready. Cat will wait for you to say go ({(FC.RestockToast ? "pop-up" : "/cat restock")}).");
        } else {
            ImGui.TextColored(Theme.Good, "Module is ready. Cat will restock whenever an action runs low.");
        }

        Guide.MarkSince("fcbuffs.restock", restockStart, restockWidth);
    }
}
