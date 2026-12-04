using System;
using System.Collections.Generic;
using System.Linq;

using ECommons.DalamudServices;
using ECommons.UIHelpers.AddonMasterImplementations;

using FFXIVClientStructs.FFXIV.Client.UI.Agent;
using FFXIVClientStructs.FFXIV.Component.GUI;

using CatTweaks.Helpers;

namespace CatTweaks.Tweaks.Login;

internal static unsafe class LobbyScreens {
    internal static readonly string[] ErrorAddons = { "_TitleError", "TitleError", "TitleServerError", "TitleNetworkError" };
    private static readonly string[] QueueText = { "queue", "congested", "Your position", "Estimated time remaining" };
    private static readonly string[] QueueAddons = { "SelectYesno", "SelectOk", "Dialogue", "_TitleError", "TitleError", "TitleServerError", "TitleNetworkError" };
    private static long _queueLastSeenTick;
    private static readonly string[] LoginScreenAddons = { "_TitleMenu", "TitleDCWorldMap", "_CharaSelectListMenu", "_CharaSelectWorldServer", "SelectString" };
    private static HashSet<ushort> _cachedWorlds = new();
    private static long _cachedWorldsTick;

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
            if (AddonHelpers.Ready(name, out var addon) && AddonContainsText(addon, QueueText)) {
                _queueLastSeenTick = Environment.TickCount64;
                return true;
            }
        }

        return false;
    }

    internal static bool TryGetQueueAddon(out AtkUnitBase* addon, out string name) {
        foreach (var candidate in QueueAddons) {
            if (AddonHelpers.Ready(candidate, out var found) && AddonContainsText(found, QueueText)) {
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
