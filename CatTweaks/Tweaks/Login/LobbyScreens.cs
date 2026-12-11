using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

using Dalamud.Game;

using ECommons.DalamudServices;
using ECommons.UIHelpers.AddonMasterImplementations;

using FFXIVClientStructs.FFXIV.Client.UI.Agent;
using FFXIVClientStructs.FFXIV.Component.GUI;
using Lumina.Text.ReadOnly;

using CatTweaks.Helpers;

using Lumina.Excel.Sheets;

namespace CatTweaks.Tweaks.Login;

internal static unsafe class LobbyScreens {
    internal static readonly string[] ErrorAddons = { "_TitleError", "TitleError", "TitleServerError", "TitleNetworkError" };
    private static readonly string[] QueueText = { "queue", "congested", "Your position", "Estimated time remaining" };
    private static readonly string[] QueueAddons = { "SelectYesno", "SelectOk", "Dialogue", "_TitleError", "TitleError", "TitleServerError", "TitleNetworkError" };
    private static long _queueLastSeenTick;
    private static readonly string[] LoginScreenAddons = { "_TitleMenu", "TitleDCWorldMap", "_CharaSelectListMenu", "_CharaSelectWorldServer", "SelectString" };
    private static HashSet<ushort> _cachedWorlds = new();
    private static long _cachedWorldsTick;

    private static readonly string[] StillLoggedInText = { "still logged in", "already logged in", "currently logged in" };
    private static readonly string[] MaintenanceText = { "All Worlds are currently undergoing maintenance", "All Worlds are undergoing maintenance" };
    private static readonly string[] DialogAddons = { "SelectOk", "Dialogue", "SelectYesno", "_TitleError", "TitleError", "TitleServerError", "TitleNetworkError" };
    private static readonly Regex MaintenanceCode = new(@"(?<!\d)1015(?!\d)", RegexOptions.Compiled);
    private static readonly Dictionary<string, string[]> LocalizedCache = new();
    private static string[]? _queueText;
    private static string[]? _stillLoggedInText;
    private static string[]? _maintenanceText;
    private static string[]? _leaveQueueText;
    private static string[]? _returnHomeText;

    private static string[] QueueNeedles => _queueText ??= Localize(QueueText);
    private static string[] StillLoggedInNeedles => _stillLoggedInText ??= Localize(StillLoggedInText);
    private static string[] MaintenanceNeedles => _maintenanceText ??= Localize(MaintenanceText);
    internal static string[] LeaveQueueNeedles => _leaveQueueText ??= Localize("leave the queue");
    internal static string[] ReturnHomeNeedles => _returnHomeText ??= Localize("Return to Home");

    internal static string[] Localize(params string[] english) {
        var key = string.Join("\u001F", english);

        if (LocalizedCache.TryGetValue(key, out var cached)) {
            return cached;
        }

        var result = new List<string>(english);

        try {
            if (Svc.Data.Language != ClientLanguage.English) {
                var en = Svc.Data.GetExcelSheet<Lobby>(ClientLanguage.English);
                var local = Svc.Data.GetExcelSheet<Lobby>();

                foreach (var row in en) {
                    var text = row.Text.ExtractText();

                    if (!english.Any(needle => text.Contains(needle, StringComparison.OrdinalIgnoreCase))) {
                        continue;
                    }

                    var localRow = local.GetRowOrDefault(row.RowId);

                    if (localRow == null) {
                        continue;
                    }

                    var fragment = LongestLiteral(localRow.Value.Text);

                    if (fragment.Length >= 4 && !result.Contains(fragment, StringComparer.OrdinalIgnoreCase)) {
                        result.Add(fragment);
                    }
                }
            }
        } catch (Exception e) {
            Svc.Log.Warning(e, "[Cat Tweaks] Couldn't load localized lobby text.");
        }

        var array = result.ToArray();
        LocalizedCache[key] = array;

        return array;
    }

    private static string LongestLiteral(ReadOnlySeString text) {
        var best = string.Empty;

        foreach (var payload in text) {
            if (payload.Type != ReadOnlySePayloadType.Text) {
                continue;
            }

            var literal = Encoding.UTF8.GetString(payload.Body.Span).Trim();

            if (literal.Length > best.Length) {
                best = literal;
            }
        }

        return best;
    }

    private static bool AddonMatches(AtkUnitBase* addon, Regex regex) {
        if (addon == null || addon->UldManager.NodeList == null) {
            return false;
        }

        for (var i = 0; i < addon->UldManager.NodeListCount; i++) {
            var node = addon->UldManager.NodeList[i];

            if (node == null || node->Type != NodeType.Text) {
                continue;
            }

            var text = ((AtkTextNode*)node)->NodeText.ToString();

            if (!string.IsNullOrEmpty(text) && regex.IsMatch(text)) {
                return true;
            }
        }

        return false;
    }

    internal static bool IsStillLoggedInVisible() {
        if (IsInQueue()) {
            return false;
        }

        foreach (var name in DialogAddons) {
            if (AddonHelpers.Ready(name, out var addon) && AddonContainsText(addon, StillLoggedInNeedles)) {
                return true;
            }
        }

        return false;
    }

    internal static bool IsMaintenanceVisible() {
        if (IsInQueue()) {
            return false;
        }

        foreach (var name in DialogAddons) {
            if (AddonHelpers.Ready(name, out var addon) && (AddonMatches(addon, MaintenanceCode) || AddonContainsText(addon, MaintenanceNeedles))) {
                return true;
            }
        }

        return false;
    }

    internal static bool AddonContainsText(AtkUnitBase* addon, params string[] needles) {
        if (addon == null || addon->UldManager.NodeList == null) {
            return false;
        }

        var count = addon->UldManager.NodeListCount;
        for (var i = 0; i < count; i++) {
            var node = addon->UldManager.NodeList[i];
            if (node == null || node->Type != NodeType.Text) {
                continue;
            }

            var textNode = (AtkTextNode*)node;
            var text = textNode->NodeText.ToString();
            if (string.IsNullOrEmpty(text)) {
                continue;
            }

            foreach (var needle in needles) {
                if (text.Contains(needle, StringComparison.OrdinalIgnoreCase)) {
                    return true;
                }
            }
        }

        return false;
    }

    internal static bool IsQueueVisible() {
        foreach (var name in QueueAddons) {
            if (AddonHelpers.Ready(name, out var addon) && AddonContainsText(addon, QueueNeedles)) {
                _queueLastSeenTick = Environment.TickCount64;
                return true;
            }
        }

        return false;
    }

    internal static bool TryGetQueueAddon(out AtkUnitBase* addon, out string name) {
        foreach (var candidate in QueueAddons) {
            if (AddonHelpers.Ready(candidate, out var found) && AddonContainsText(found, QueueNeedles)) {
                addon = found;
                name = candidate;
                return true;
            }
        }

        addon = null;
        name = string.Empty;
        return false;
    }

    internal static bool IsInQueue() => IsQueueVisible() || (_queueLastSeenTick != 0 && Environment.TickCount64 - _queueLastSeenTick < 4000);

    internal static bool IsErrorVisible() {
        if (IsInQueue()) {
            return false;
        }

        if (AddonHelpers.Ready("Dialogue", out _) || AddonHelpers.Ready("SelectOk", out _)) {
            return true;
        }

        foreach (var name in ErrorAddons) {
            if (AddonHelpers.Ready(name, out _)) {
                return true;
            }
        }

        return false;
    }

    internal static bool IsCharListReady() => AddonHelpers.Ready("_CharaSelectListMenu", out _);

    internal static List<CharRef> ReadCharactersOnDC() {
        var result = new List<CharRef>();
        var lobby = AgentLobby.Instance();

        if (lobby == null) {
            return result;
        }

        var all = lobby->LobbyData.LobbyUIClient.CurrentDataCenterCharacters.ToArray();

        for (var i = 0; i < all.Length; i++) {
            if (all[i].DeletedFlag != 0 || all[i].HomeWorldId == 0) {
                continue;
            }

            var name = all[i].NameString;

            if (!string.IsNullOrWhiteSpace(name)) {
                result.Add(new CharRef { ContentId = all[i].ContentId, Name = name, HomeWorld = all[i].HomeWorldId });
            }
        }

        return result;
    }

    internal static Dictionary<ulong, ushort> ReadCurrentWorldsOnDC() {
        var result = new Dictionary<ulong, ushort>();
        var lobby = AgentLobby.Instance();

        if (lobby == null) {
            return result;
        }

        foreach (var entry in lobby->LobbyData.LobbyUIClient.CurrentDataCenterCharacters.ToArray()) {
            if (entry.DeletedFlag != 0 || entry.ContentId == 0 || entry.CurrentWorldId == 0) {
                continue;
            }

            result[entry.ContentId] = entry.CurrentWorldId;
        }

        return result;
    }

    internal static HashSet<ushort> ReadWorldsOnDC() {
        var result = new HashSet<ushort>();
        var lobby = AgentLobby.Instance();

        if (lobby == null) {
            return result;
        }

        foreach (var world in lobby->LobbyData.LobbyUIClient.CurrentDataCenterWorlds.ToArray()) {
            if (world.Id != 0) {
                result.Add(world.Id);
            }
        }

        return result;
    }

    internal static bool IsLobbyLocked() {
        var lobby = AgentLobby.Instance();
        return lobby != null && lobby->TemporaryLocked;
    }

    internal static uint GetCurrentDC() {
        var worlds = ReadWorldsOnDC();
        var firstWorld = worlds.FirstOrDefault();

        return firstWorld != 0 ? WorldInfo.GetDataCenter(firstWorld).idDC : 0u;
    }

    internal static bool IsTitleReady() => AddonHelpers.TryGet("_TitleMenu", out var title) && new AddonMaster._TitleMenu((void*)title).IsReady;

    internal static bool IsInCharSelect() => AddonHelpers.Visible("_CharaSelectListMenu");

    internal static HashSet<ushort> ConnectedWorlds() {
        var now = Environment.TickCount64;

        if (now - _cachedWorldsTick >= 500) {
            _cachedWorldsTick = now;
            _cachedWorlds = ReadWorldsOnDC();
        }

        return _cachedWorlds;
    }

    internal static bool IsOnTitleOrLoginScreens() {
        if (Svc.ClientState.IsLoggedIn) {
            return false;
        }

        foreach (var name in LoginScreenAddons) {
            if (AddonHelpers.Ready(name, out _)) {
                return true;
            }
        }

        return false;
    }
}
