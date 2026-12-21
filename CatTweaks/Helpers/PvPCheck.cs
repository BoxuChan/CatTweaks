using ECommons.DalamudServices;

using FFXIVClientStructs.FFXIV.Client.Game;
using Lumina.Excel.Sheets;

namespace CatTweaks.Helpers;

internal static class PvPCheck {
    private static uint _territory = uint.MaxValue;
    private static bool _byUse;

    internal static bool Active() {
        if (Svc.ClientState.IsPvP) {
            return true;
        }

        try {
            if (GameMain.IsInPvPArea() || GameMain.IsInPvPInstance()) {
                return true;
            }
        } catch { }

        var territory = Svc.ClientState.TerritoryType;

        if (territory != _territory) {
            _territory = territory;
            _byUse = Svc.Data.GetExcelSheet<TerritoryType>() is { } sheet && sheet.TryGetRow(territory, out var row) && row.TerritoryIntendedUse.RowId is 18 or 28 or 37 or 39;
        }

        return _byUse;
    }
}
