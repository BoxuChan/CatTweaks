using System;
using System.Collections.Generic;
using System.Linq;

using ECommons.DalamudServices;
using ECommons.ExcelServices;
using ECommons.UIHelpers.AddonMasterImplementations;

using Lumina.Excel.Sheets;

namespace CatTweaks.Helpers;

public enum LoginRegion { Unknown = 0, NA, EU, JP, OCE }

internal static class WorldInfo {
    internal static readonly LoginRegion[] RegionOrder = [LoginRegion.NA, LoginRegion.EU, LoginRegion.JP, LoginRegion.OCE];

    internal static bool IsHiddenDC(uint id, string name) => id == 12 || string.Equals(name, "Shadow", StringComparison.OrdinalIgnoreCase);

    internal static string RegionName(LoginRegion region) {
        if (region == LoginRegion.NA) {
            return "North America";
        }

        if (region == LoginRegion.EU) {
            return "Europe";
        }

        if (region == LoginRegion.JP) {
            return "Japan";
        }

        if (region == LoginRegion.OCE) {
            return "Oceania";
        }

        return region.ToString();
    }

    internal static string GetWorldName(ushort id) => ExcelWorldHelper.GetName(id);

    internal static string GetPhysicalDC(ushort world) => ExcelWorldHelper.TryGet(world, out var row) ? row.DataCenter.Value.Name.ExtractText() : string.Empty;

    private static LoginRegion ToLoginRegion(byte region) {
        return region switch {
            1 => LoginRegion.JP,
            2 => LoginRegion.NA,
            3 => LoginRegion.EU,
            4 => LoginRegion.OCE,
            _ => LoginRegion.Unknown
        };
    }

    internal static (uint idDC, string nameDC, LoginRegion Region) GetDataCenter(ushort world) {
        if (ExcelWorldHelper.TryGet(world, out var row)) {
            var id = row.DataCenter.RowId;
            var visual = (uint)row.Unknown0;

            if (visual != 0 && visual != id && AddonMaster.TitleDCWorldMap.PublicDC.Contains((int) visual)) {
                id = visual;
            }

            var rowDC = Svc.Data.GetExcelSheet<WorldDCGroupType>()?.GetRowOrDefault(id) ?? row.DataCenter.Value;
            return (id, rowDC.Name.ExtractText(), ToLoginRegion((byte)rowDC.Region.RowId));
        }

        return (0, string.Empty, LoginRegion.Unknown);
    }

    internal static List<(uint Id, string Name, LoginRegion Region)> AllDataCenters() {
        var result = new List<(uint Id, string Name, LoginRegion Region)>();
        var sheet = Svc.Data.GetExcelSheet<WorldDCGroupType>();

        foreach (var rowDC in sheet) {
            if (rowDC.RowId == 0) {
                continue;
            }

            var name = rowDC.Name.ExtractText();

            if (string.IsNullOrWhiteSpace(name) || IsHiddenDC(rowDC.RowId, name)) {
                continue;
            }

            var region = ToLoginRegion((byte) rowDC.Region.RowId);

            if (region != LoginRegion.Unknown) {
                result.Add((rowDC.RowId, name, region));
            }
        }

        return result.OrderBy(dataCenter => dataCenter.Region).ThenBy(dataCenter => dataCenter.Name).ToList();
    }

    internal static bool SamePhysicalDC(ushort a, ushort b) {
        if (a == 0 || b == 0) {
            return false;
        }

        if (a == b) {
            return true;
        }

        var regionA = GetDataCenter(a).Region;
        var regionB = GetDataCenter(b).Region;

        return regionA != LoginRegion.Unknown && regionA == regionB;
    }
}
