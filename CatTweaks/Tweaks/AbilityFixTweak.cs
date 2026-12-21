using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Diagnostics.CodeAnalysis;
using System.Linq;
using System.Numerics;
using System.Text.RegularExpressions;

using Dalamud.Bindings.ImGui;
using Dalamud.Game.ClientState.Conditions;
using Dalamud.Interface;
using Dalamud.Interface.Utility.Raii;
using Dalamud.Plugin.Services;

using ECommons.DalamudServices;

using FFXIVClientStructs.FFXIV.Client.UI.Misc;
using ClassJobSheet = Lumina.Excel.Sheets.ClassJob;
using LuminaAction = Lumina.Excel.Sheets.Action;
using SlotType = FFXIVClientStructs.FFXIV.Client.UI.Misc.RaptureHotbarModule.HotbarSlotType;

using CatTweaks.Helpers;
using CatTweaks.UI;

namespace CatTweaks.Tweaks;

internal sealed unsafe partial class AbilityFixTweak : Tweak {
    private const int TickMs = 500;
    private const uint StandardHotbars = 10;
    private const uint AllHotbars = 18;
    private const uint SlotsPerHotbar = 16;

    private static readonly string[] LockOptions = ["HotbarLock", "HotbarCrossLock"];

    private static readonly (string Name, string Text)[] SimpleUpgrades = [
        ("Cure", "Cure II -> Cure (White Mage, Conjurer)"),
        ("Benefic", "Benefic II -> Benefic (Astrologian)")
    ];

    private readonly HotbarSwapSettings _settings;
    private readonly Stopwatch _timer = Stopwatch.StartNew();

    private readonly Dictionary<uint, string> _actionNames = new();
    private readonly Dictionary<uint, string> _jobNames = new();
    private readonly Dictionary<uint, string> _baseNames = new();

    private readonly HashSet<(uint Bar, uint Slot)> _rejected = new();
    private readonly HashSet<HotbarSwapRecord> _stuck = new();
    private bool _warnedSwap;
    private bool _warnedRestore;
    private int _lastLevel = -1;

    internal AbilityFixTweak(Config config, Action save) : base(config, save) {
        _settings = config.HotbarSwap;

        var seen = new HashSet<(uint, uint, uint)>();
        if (_settings.Swaps.RemoveAll(swap => !seen.Add((swap.IdClassJob, swap.IdHotbar, swap.IdSlot))) > 0) {
            Save();
        }

        Svc.Framework.Update += OnUpdate;
    }

    internal override string Id => "AbilityFix";
    internal override string Name => "Ability Fix";
    internal override FontAwesomeIcon Icon => FontAwesomeIcon.BandAid;

    internal override bool Enabled {
        get => Config.HotbarSwap.Enabled;
        set => Config.HotbarSwap.Enabled = value;
    }

    [field: AllowNull, MaybeNull]
    private Dictionary<uint, List<(uint Id, int Level)>> Families => field ??= BuildFamilies();

    public override void Dispose() {
        Svc.Framework.Update -= OnUpdate;

        try {
            var module = RaptureHotbarModule.Instance();
            if (module != null && module->ModuleReady && !module->PvPHotbarsActive && !PvPCheck.Active()) {
                Restore(module);
            }
        } catch { }
    }

    internal override void DrawSettings() {
        Menu.SectionHeader("Ability Fix");
        Menu.Text("This tweak was built with healers in mind while queueing or engaging with low-level content. When a level sync locks an upgraded spell (like Cure II), the older version (Cure) is now put in the same hotbar slot, and everything goes back when the sync ends so that you don't have to go looking for where your basic spell is.");
        Menu.Gap();

        var enableStart = ImGui.GetCursorScreenPos();
        var enableWidth = ImGui.GetContentRegionAvail().X;
        var enabled = _settings.Enabled;

        if (Menu.FeatureCheckbox("##SyncFixEnabled", "Fix Abilities locked by Level Sync", "Replaces abilities your synced level can't use with the strongest version you do have.", ref enabled)) {
            _settings.Enabled = enabled;
            Save();
        }

        Guide.MarkSince("abilityfix.enable", enableStart, enableWidth);

        using var disabled = ImRaii.Disabled(!enabled);

        Menu.Heading("Hotbars");
        DrawCrossToggle();
        Menu.Heading("Abilities");
        DrawModeOptions();
        DrawProblems();

        var listStart = ImGui.GetCursorScreenPos();
        var listWidth = ImGui.GetContentRegionAvail().X;

        DrawSwapList();

        Guide.MarkSince("abilityfix.list", listStart, listWidth);
    }

    private void DrawCrossToggle() {
        var start = ImGui.GetCursorScreenPos();
        var width = ImGui.GetContentRegionAvail().X;
        var cross = _settings.IncludeCrossHotbars;

        if (Menu.FeatureCheckbox("##SyncFixCross", "Include Cross Hotbars", "Also fix abilities placed on controller cross hotbars.", ref cross)) {
            _settings.IncludeCrossHotbars = cross;
            Save();
        }

        Guide.MarkSince("abilityfix.cross", start, width);
    }

    private void DrawModeOptions() {
        var start = ImGui.GetCursorScreenPos();
        var width = ImGui.GetContentRegionAvail().X;
        var all = _settings.SwapAll;

        if (Menu.FeatureCheckbox("##SyncFixAll", "Fix Every Locked Ability", "On: Any kind of ability you do not have at that synced level gets replaced with its lower equivalent.\nOff: Only the simple upgrades below are fixed (Cure II -> Cure).", ref all)) {
            _settings.SwapAll = all;
            Save();
        }

        if (!all) {
            ImGui.Spacing();
            ImGui.TextColored(Theme.Accent, "Only Fix These");
            ImGui.Spacing();

            foreach (var (name, text) in SimpleUpgrades) {
                var on = !_settings.SimpleOff.Contains(name);

                if (!Menu.FeatureCheckbox($"##SyncFixSimple{name}", name, text, ref on)) {
                    continue;
                }

                if (on) {
                    _settings.SimpleOff.Remove(name);
                } else {
                    _settings.SimpleOff.Add(name);
                }

                Save();
            }
        }

        Guide.MarkSince("abilityfix.mode", start, width);
    }

    private void DrawProblems() {
        if (PvPCheck.Active()) {
            ImGui.TextColored(Theme.Muted, "Ability Fix is fully disabled while you are in PvPCheck.");
        }

        if (_rejected.Count > 0) {
            ImGui.TextColored(Theme.Warn, $"{_rejected.Count} slot(s) couldn't be changed by the game. Details are in /xllog.");
        }

        if (_stuck.Count > 0) {
            ImGui.TextColored(Theme.Warn, $"{_stuck.Count} slot(s) couldn't be put back yet. Retrying.");
        }
    }

    private void DrawSwapList() {
        var swaps = _settings.Swaps.OrderBy(swap => swap.IdClassJob).ThenBy(swap => swap.IdHotbar).ThenBy(swap => swap.IdSlot).ToList();

        Menu.Heading($"What's Fixed Right Now ({swaps.Count})");

        if (swaps.Count == 0) {
            ImGui.TextColored(Theme.Muted, "Nothing right now. When a level sync locks one of your abilities, it will show up here.");
            return;
        }

        ImGui.TextColored(Theme.Muted, "These slots hold a lower-level version for now. They'll go back to normal by themselves once the level sync ends.");
        ImGui.Spacing();

        var height = (Math.Min(swaps.Count, 8) + 1) * (Rows.RowHeight + ImGui.GetStyle().ItemSpacing.Y) + 12f;

        using var spacing = ImRaii.PushStyle(ImGuiStyleVar.ItemSpacing, new Vector2(8f, 4f));
        using var child = ImRaii.Child("##syncfixswaps", new Vector2(0f, height), false);

        if (!child) {
            return;
        }

        const float jobWidth = 48f;
        const float slotWidth = 92f;

        var half = Math.Max(70f, (ImGui.GetContentRegionAvail().X - 2f - 24f - jobWidth - slotWidth) * 0.5f);

        var cells = Rows.Header([
            new Rows.Column("Job", jobWidth),
            new Rows.Column("Slot", slotWidth),
            new Rows.Column("Original", half),
            new Rows.Column("Now", half)
        ], out var width);

        foreach (var swap in swaps) {
            var slot = swap.IdHotbar < StandardHotbars ? $"Bar {swap.IdHotbar + 1} #{swap.IdSlot + 1}" : $"Cross {swap.IdHotbar - StandardHotbars + 1} #{swap.IdSlot + 1}";
            var row = Rows.Begin(width);

            Rows.DrawText(row, cells[0], JobName(swap.IdClassJob), Theme.Muted);
            Rows.DrawText(row, cells[1], slot, Theme.Muted);
            Rows.DrawText(row, cells[2], ActionName(swap.IdOriginal), Rows.WhiteColour, true);
            Rows.DrawText(row, cells[3], ActionName(swap.IdReplacement), Theme.Accent);

            Rows.End(row);
        }
    }

    private void OnUpdate(IFramework framework) {
        if (_timer.ElapsedMilliseconds < TickMs) {
            return;
        }

        _timer.Restart();

        try {
            Tick();
        } catch (Exception e) {
            Svc.Log.Warning(e, "[Cat Tweaks] Ability Fix: Update failed.");
        }
    }

    private void Tick() {
        if (Svc.Objects.LocalPlayer == null || Svc.Condition[ConditionFlag.BetweenAreas] || Svc.Condition[ConditionFlag.BetweenAreas51]) {
            return;
        }

        if (PvPCheck.Active()) {
            return;
        }

        var wantFix = Active && Svc.PlayerState.IsLevelSynced;

        if (!wantFix) {
            _rejected.Clear();
            _lastLevel = -1;
            _warnedSwap = false;

            if (_settings.Swaps.Count == 0) {
                return;
            }
        }

        var module = RaptureHotbarModule.Instance();
        if (module == null || !module->ModuleReady || module->PvPHotbarsActive || module->ActiveHotbarClassJobId != Svc.PlayerState.ClassJob.RowId) {
            return;
        }

        if (wantFix) {
            Swap(module, Svc.PlayerState.EffectiveLevel);
        } else {
            Restore(module);
        }
    }

    private void Swap(RaptureHotbarModule* module, int level) {
        if (level != _lastLevel) {
            _rejected.Clear();
            _lastLevel = level;
        }

        var changes = FindSlotsToFix(module, level);

        if (changes.Count == 0) {
            return;
        }

        var classJob = Svc.PlayerState.ClassJob.RowId;
        var unlocked = Unlock();

        try {
            foreach (var (idHotbar, idSlot, idActionFrom, idActionTo) in changes) {
                if (Write(module, classJob, idHotbar, idSlot, idActionTo)) {
                    SaveSwap(classJob, idHotbar, idSlot, idActionFrom, idActionTo);
                    continue;
                }

                _rejected.Add((idHotbar, idSlot));

                if (!_warnedSwap) {
                    _warnedSwap = true;
                    Svc.Log.Warning($"[Cat Tweaks] Ability Fix: The game didn't accept the change on hotbar {idHotbar}, slot {idSlot} (action {idActionFrom} -> {idActionTo}). It won't retry until the level or sync state changes.");
                }
            }
        }
        finally {
            Relock(unlocked);
            Save();
        }
    }

    private List<(uint idHotbar, uint idSlot, uint idActionFrom, uint idActionTo)> FindSlotsToFix(RaptureHotbarModule* module, int level) {
        var changes = new List<(uint idHotbar, uint idSlot, uint idActionFrom, uint idActionTo)>();
        var bars = _settings.IncludeCrossHotbars ? AllHotbars : StandardHotbars;

        for (uint bar = 0; bar < bars; bar++) {
            if (module->IsHotbarShared(bar)) {
                continue;
            }

            for (uint slot = 0; slot < SlotsPerHotbar; slot++) {
                if (_rejected.Contains((bar, slot))) {
                    continue;
                }

                var data = module->GetSlotById(bar, slot);

                if (data == null || data->CommandType != SlotType.Action) {
                    continue;
                }

                if (!_settings.SwapAll && !IsSimpleUpgrade(data->CommandId)) {
                    continue;
                }

                var replacement = FindReplacement(data->CommandId, level);

                if (replacement != 0) {
                    changes.Add((bar, slot, data->CommandId, replacement));
                }
            }
        }

        return changes;
    }

    private void SaveSwap(uint classJob, uint bar, uint slot, uint from, uint to) {
        var existing = _settings.Swaps.FirstOrDefault(swap => swap.IdClassJob == classJob && swap.IdHotbar == bar && swap.IdSlot == slot);
        if (existing == null) {
            _settings.Swaps.Add(new HotbarSwapRecord { IdClassJob = classJob, IdHotbar = bar, IdSlot = slot, IdOriginal = from, IdReplacement = to });
            return;
        }

        if (existing.IdReplacement != from) {
            existing.IdOriginal = from;
        }

        existing.IdReplacement = to;
    }

    private void Restore(RaptureHotbarModule* module) {
        var classJob = (uint) module->ActiveHotbarClassJobId;
        var classJobSwaps = _settings.Swaps.Where(swap => swap.IdClassJob == classJob).ToList();

        if (classJobSwaps.Count == 0) {
            return;
        }

        var unlocked = Unlock();
        var changed = false;

        try {
            foreach (var swap in classJobSwaps) {
                if (!PutBack(module, classJob, swap)) {
                    _stuck.Add(swap);

                    if (!_warnedRestore) {
                        _warnedRestore = true;
                        Svc.Log.Warning($"[Cat Tweaks] Ability Fix: Couldn't put action {swap.IdOriginal} back on hotbar {swap.IdHotbar}, slot {swap.IdSlot}. Retrying.");
                    }

                    continue;
                }

                _stuck.Remove(swap);
                _settings.Swaps.Remove(swap);
                changed = true;
            }

            if (_stuck.Count == 0) {
                _warnedRestore = false;
            }
        }
        finally {
            Relock(unlocked);

            if (changed) {
                Save();
            }
        }
    }

    private static bool PutBack(RaptureHotbarModule* module, uint classJob, HotbarSwapRecord swap) {
        if (swap.IdHotbar >= AllHotbars || swap.IdSlot >= SlotsPerHotbar) {
            return true;
        }

        if (Holds(module, swap.IdHotbar, swap.IdSlot, swap.IdOriginal) || !Holds(module, swap.IdHotbar, swap.IdSlot, swap.IdReplacement)) {
            return true;
        }

        return Write(module, classJob, swap.IdHotbar, swap.IdSlot, swap.IdOriginal);
    }

    private static bool Holds(RaptureHotbarModule* module, uint bar, uint slot, uint id) {
        var data = module->GetSlotById(bar, slot);

        return data != null && data->CommandType == SlotType.Action && data->CommandId == id;
    }

    private static bool Write(RaptureHotbarModule* module, uint classJob, uint bar, uint slot, uint id) {
        module->SetAndSaveSlot(bar, slot, SlotType.Action, id);
        if (Holds(module, bar, slot, id)) {
            return true;
        }

        var data = module->GetSlotById(bar, slot);
        if (data == null) {
            return false;
        }

        data->Set(SlotType.Action, id);
        module->WriteSavedSlot(classJob, bar, slot, data, false, false);

        return Holds(module, bar, slot, id);
    }

    private static List<string> Unlock() {
        var changed = new List<string>();

        try {
            foreach (var option in LockOptions) {
                if (Svc.GameConfig.UiConfig.TryGet(option, out uint value) && value != 0) {
                    Svc.GameConfig.UiConfig.Set(option, 0u);
                    changed.Add(option);
                }
            }
        } catch { }

        return changed;
    }

    private static void Relock(List<string> options) {
        try {
            foreach (var option in options) {
                Svc.GameConfig.UiConfig.Set(option, 1u);
            }
        } catch { }
    }

    private uint FindReplacement(uint idAction, int level) {
        if (!Families.TryGetValue(idAction, out var family)) {
            return 0;
        }

        var ownLevel = family.First(entry => entry.Id == idAction).Level;
        if (ownLevel <= level) {
            return 0;
        }

        uint best = 0;
        var bestLevel = 0;

        foreach (var (id, memberLevel) in family) {
            if (memberLevel <= level && memberLevel < ownLevel && memberLevel > bestLevel) {
                best = id;
                bestLevel = memberLevel;
            }
        }

        return best;
    }

    private bool IsSimpleUpgrade(uint idAction) {
        _ = Families;

        return _baseNames.TryGetValue(idAction, out var name) && SimpleUpgrades.Any(upgrade => upgrade.Name == name) && !_settings.SimpleOff.Contains(name);
    }

    private Dictionary<uint, List<(uint Id, int Level)>> BuildFamilies() {
        var groups = new Dictionary<string, List<(uint Id, int Level)>>();
        var sheet = Svc.Data.GetExcelSheet<LuminaAction>(Dalamud.Game.ClientLanguage.English);

        foreach (var row in sheet) {
            if (!row.IsPlayerAction || row.IsPvP || row.ClassJobLevel == 0) {
                continue;
            }

            var name = row.Name.ExtractText();

            if (string.IsNullOrWhiteSpace(name)) {
                continue;
            }

            var baseName = BaseName(name);
            var key = $"{row.ClassJobCategory.RowId}|{baseName}|{row.ActionCategory.RowId}|{row.CastType}|{row.EffectRange}|{row.TargetArea}|{row.CanTargetHostile}";

            if (!groups.TryGetValue(key, out var list)) {
                groups[key] = list = new();
            }

            list.Add((row.RowId, row.ClassJobLevel));
            _baseNames[row.RowId] = baseName;
        }

        var result = new Dictionary<uint, List<(uint Id, int Level)>>();

        foreach (var list in groups.Values.Where(group => group.Count > 1)) {
            list.Sort((a, b) => a.Level.CompareTo(b.Level));

            foreach (var (id, _) in list) {
                result[id] = list;
            }
        }

        return result;
    }

    [GeneratedRegex(@"\s+(?:I|II|III|IV|V|VI|VII|VIII|IX|X)$")]
    private static partial Regex NumeralRegex();

    private static string BaseName(string name) => NumeralRegex().Replace(name.Trim(), string.Empty);
    private string ActionName(uint id) => LookUp(_actionNames, id, () => Svc.Data.GetExcelSheet<LuminaAction>()?.GetRowOrDefault(id)?.Name.ExtractText(), $"Action {id}");
    private string JobName(uint id) => LookUp(_jobNames, id, () => Svc.Data.GetExcelSheet<ClassJobSheet>()?.GetRowOrDefault(id)?.Abbreviation.ExtractText(), $"#{id}");

    private static string LookUp(Dictionary<uint, string> cache, uint id, Func<string?> read, string fallback) {
        if (cache.TryGetValue(id, out var hit)) {
            return hit;
        }

        string? name = null;

        try {
            name = read();
        } catch { }

        return cache[id] = string.IsNullOrWhiteSpace(name) ? fallback : name;
    }
}
