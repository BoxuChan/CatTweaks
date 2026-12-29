using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;

using ECommons.DalamudServices;

using Lumina.Excel.Sheets;

namespace CatTweaks.Tweaks;

internal sealed unsafe partial class FCBuffsTweak {
    public sealed class FCData {
        public Dictionary<uint, long> Timers { get; set; } = new();
        public List<string> Tiers { get; set; } = new();
        public byte GrandCompany { get; set; }
        public byte Rank { get; set; }
        public byte Standing { get; set; }
        public uint Credits { get; set; }
        public string Name { get; set; } = "";
        public string Tag { get; set; } = "";
        public Dictionary<uint, int> Stock { get; set; } = new();
    }

    public sealed class FCCharacter {
        public bool AutoLoad { get; set; }
        public bool Reapply { get; set; }
        public List<uint> ReapplyActions { get; set; } = new();
        public bool Restock { get; set; }
        public List<RestockEntry> RestockActions { get; set; } = new();
        public bool RestockConfirmed { get; set; }
    }

    private sealed record ActionGroup(string Base, uint Icon, List<(uint Id, uint Icon, string Tier, string Description)> Tiers);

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

                    _tiers.AddRange(mine.Tiers.Where(GetActionNames().Contains));
                    _grandCompany = mine.GrandCompany;
                    _rank = mine.Rank;
                    _standing = mine.Standing;
                    _credits = mine.Credits;
                    _creditsKnown = mine.Credits > 0;
                    _nameFC = mine.Name ?? "";
                    _tagFC = mine.Tag ?? "";

                    foreach (var (actionId, count) in mine.Stock) {
                        _stock[actionId] = count;
                    }
                }

                return;
            }

            all[_charId] = new FCData { Timers = new(_endTimers), Tiers = new(_tiers), GrandCompany = _grandCompany, Rank = _rank, Standing = _standing, Credits = _credits, Name = _nameFC, Tag = _tagFC, Stock = new(_stock) };
            File.WriteAllText(path, JsonSerializer.Serialize(all));
        } catch (Exception e) {
            Svc.Log.Warning(e, "[Cat Tweaks] FC Buffs: Couldn't access buffsStorage.json.");
        }
    }

    private void CharacterSettings(bool write) {
        if (_charId == 0) {
            return;
        }

        var folder = Path.Combine(Svc.PluginInterface.GetPluginConfigDirectory(), "fcbuffs", "characters");
        var path = Path.Combine(folder, $"{_charId}.json");
        var FC = Config.FCBuffs;

        try {
            Directory.CreateDirectory(folder);

            if (write) {
                var text = JsonSerializer.Serialize(new FCCharacter { AutoLoad = FC.AutoLoad, Reapply = FC.Reapply, ReapplyActions = new(FC.ReapplyActions), Restock = FC.Restock, RestockActions = new(FC.RestockActions), RestockConfirmed = FC.RestockConfirmed });
                if (text != _savedSettings || !File.Exists(path)) {
                    File.WriteAllText(path, text);
                    _savedSettings = text;
                }

                return;
            }

            var mine = File.Exists(path) ? JsonSerializer.Deserialize<FCCharacter>(File.ReadAllText(path)) ?? new() : Directory.GetFiles(folder).Length > 0 ? new FCCharacter() : null;
            if (mine != null) {
                FC.AutoLoad = mine.AutoLoad;
                FC.Reapply = mine.Reapply;
                FC.ReapplyActions = new(mine.ReapplyActions);
                FC.Restock = mine.Restock;
                FC.RestockConfirmed = mine.RestockConfirmed;
                FC.RestockActions = (mine.RestockActions ?? new()).Where(entry => !Svc.Data.GetExcelSheet<CompanyAction>(Dalamud.Game.ClientLanguage.English)!.GetRow(entry.Id).Name.ExtractText().EndsWith(" III")).ToList();
            }
        } catch (Exception e) {
            if (!write) {
                FC.AutoLoad = false;
                FC.Reapply = false;
                FC.Restock = false;
                FC.RestockConfirmed = false;
            }

            Svc.Log.Warning(e, "[Cat Tweaks] FC Buffs: Couldn't access the character settings.");
        }
    }
}
