using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;

using Dalamud.Bindings.ImGui;
using Dalamud.Interface;
using Dalamud.Interface.Components;
using Dalamud.Interface.Utility.Raii;
using Dalamud.Interface.Windowing;

using ECommons.DalamudServices;

using CatTweaks.Helpers;
using CatTweaks.UI;

namespace CatTweaks.Tweaks.Login;

internal sealed class CharacterPicker : Window {
    private const string PinTooltip = "Click to pin this character as a shortcut option";

    private static readonly Rows.Column[] GroupedColumns = [
        new("", 38f),
        new("Character", 0f),
        new("Server", 130f),
        new("Last Login", 150f)
    ];

    private static readonly Rows.Column[] FlatColumns = [
        new("", 38f),
        new("Character", 0f),
        new("Server", 110f),
        new("Datacenter", 115f),
        new("Last Login", 150f)
    ];

    private readonly QuickLoginSettings _settings;
    private readonly CharacterRegistry _registry;
    private readonly LoginEngine _engine;
    private readonly Action _save;

    internal CharacterPicker(QuickLoginSettings settings, CharacterRegistry reg, LoginEngine engine, Action save) : base("Cat Tweaks  |  Character Picker###CatTweaksPicker", ImGuiWindowFlags.NoCollapse) {
        _settings = settings;
        _registry = reg;
        _engine = engine;
        _save = save;

        var scale = Dalamud.Interface.Utility.ImGuiHelpers.GlobalScale;

        Size = new Vector2(760f, 500f) * scale;
        SizeCondition = ImGuiCond.FirstUseEver;

        SizeConstraints = new WindowSizeConstraints {
            MinimumSize = new Vector2(560f, 440f) * scale,
            MaximumSize = new Vector2(float.MaxValue, float.MaxValue)
        };
    }

    internal static void SectionHeader(string text) {
        var width = ImGui.GetContentRegionAvail().X;
        var textWidth = ImGui.CalcTextSize(text).X;

        ImGui.SetCursorPosX(ImGui.GetCursorPosX() + (width - textWidth) * 0.5f);
        ImGui.TextColored(Theme.Accent, text);

        ImGui.Separator();
        ImGui.Spacing();
        ImGui.Spacing();
    }

    private static void CenteredText(string text) {
        var startX = ImGui.GetCursorPosX();
        var width = ImGui.GetContentRegionAvail().X;

        void DrawLine(string line) {
            ImGui.SetCursorPosX(startX + Math.Max(0f, (width - ImGui.CalcTextSize(line).X) * 0.5f));
            ImGui.TextUnformatted(line);
        }

        foreach (var paragraph in text.Split('\n')) {
            if (paragraph.Length == 0) {
                ImGui.NewLine();
                continue;
            }

            var line = "";

            foreach (var word in paragraph.Split(' ')) {
                var candidate = line.Length == 0 ? word : $"{line} {word}";

                if (line.Length > 0 && ImGui.CalcTextSize(candidate).X > width) {
                    DrawLine(line);
                    line = word;
                } else {
                    line = candidate;
                }
            }

            DrawLine(line);
        }
    }

    public override void PreDraw() => Theme.Push();

    public override void PostDraw() => Theme.Pop();

    public override void Draw() {
        SectionHeader("Character Picker");
        ImGui.TextWrapped("These are the characters that have currently been found and saved by Cat Tweaks for your account(s).\nIn order to create shortcut, browse the list and pin the ones you want to use.");
        ImGui.TextWrapped("If this list seems emptier than it should be, log onto your characters or scan all datacenters from the title screen.");

        Menu.Gap();

        DrawAccountPicker();

        var canScan = !_engine.IsBusy && !Svc.ClientState.IsLoggedIn && LobbyScreens.IsOnTitleOrLoginScreens();
        var buttonHeight = Widgets.ButtonHeight;
        var gap = ImGui.GetStyle().ItemSpacing.X;
        var scanWidth = 210f;
        var cancelWidth = 110f;
        var rowWidth = _engine.IsBusy ? scanWidth + gap + cancelWidth : scanWidth;
        var availableWidth = ImGui.GetContentRegionAvail().X;

        ImGui.SetCursorPosX(ImGui.GetCursorPosX() + Math.Max(0f, (availableWidth - rowWidth) * 0.5f));

        using (ImRaii.Disabled(!canScan)) {
            if (Widgets.IconButton("scan", FontAwesomeIcon.Search, "Scan All Datacenters", new Vector2(scanWidth, buttonHeight), Theme.Primary)) {
                _engine.ScanAllDataCenters();
            }
        }

        if (ImGui.IsItemHovered(ImGuiHoveredFlags.AllowWhenDisabled)) {
            ImGui.SetTooltip("This visits each datacenter's character list and returns to the title screen.\nNo character gets logged in during this process.\n\nYou may Hold Shift to stop it at any time.");
        }

        if (_engine.IsBusy) {
            ImGui.SameLine();

            if (Widgets.IconButton("cancel", FontAwesomeIcon.Times, "Cancel", new Vector2(cancelWidth, buttonHeight), Theme.Danger)) {
                _engine.Cancel();
            }
        }

        var statusText = !canScan && !_engine.IsBusy && string.IsNullOrEmpty(_engine.StatusText) ? (Svc.ClientState.IsLoggedIn ? "Not available while you are in game." : "Go to the title screen to scan.") : _engine.StatusText;

        if (!string.IsNullOrEmpty(statusText)) {
            var textWidth = ImGui.CalcTextSize(statusText).X;
            ImGui.SetCursorPosX(ImGui.GetCursorPosX() + System.Math.Max(0f, (availableWidth - textWidth) * 0.5f));
            ImGui.TextColored(Theme.Muted, statusText);
        }

        Menu.Gap();

        var byDC = _settings.GroupByDC;

        if (ImGui.Checkbox("Group by DC", ref byDC)) {
            _settings.GroupByDC = byDC;
            _save();
        }

        ImGuiComponents.HelpMarker("On: Characters are grouped by Region and Datacenter.\nOff: One single list with a Datacenter column.");
        ImGui.SameLine();

        var byServer = _settings.OrderByServer;

        if (ImGui.Checkbox("Sort by Server", ref byServer)) {
            _settings.OrderByServer = byServer;
            _save();
        }

        ImGuiComponents.HelpMarker("Sorts the lines alphabetically by Server (inside each Datacenter when grouped).");
        ImGui.SameLine();

        var byLogin = _settings.SortByLogin;

        if (ImGui.Checkbox("Sort by Login Date", ref byLogin)) {
            _settings.SortByLogin = byLogin;
            _save();
        }

        ImGuiComponents.HelpMarker("Sorts the list with your most recently logged-in characters first.");

        ImGui.Separator();

        using (var child = ImRaii.Child("##pickerList", new Vector2(0, -(buttonHeight + ImGui.GetStyle().ItemSpacing.Y * 2f)))) {
            if (child) {
                DrawList();
            }
        }

        var doneWidth = ImGui.GetContentRegionAvail().X;

        if (Widgets.IconButton("done", FontAwesomeIcon.Check, "Done", new Vector2(doneWidth, buttonHeight), Theme.Primary)) {
            _settings.FirstTimeDone = true;
            _save();
            IsOpen = false;
        }
    }

    private string AccountLabel(int index) {
        var account = _settings.Accounts[index];
        var names = string.Join(", ", account.Known.Take(2).Select(knownCharacter => knownCharacter.Name));

        return $"Account {index + 1}: {(names.Length == 0 ? "No characters yet" : names)} ({account.Known.Count})";
    }

    private void DrawAccountPicker() {
        var active = _settings.Active;

        if (_settings.Accounts.Count < 2) {
            return;
        }

        ImGui.SetNextItemWidth(360f);

        using (var combo = ImRaii.Combo("Game Account##acct", AccountLabel(_settings.Accounts.IndexOf(active)))) {
            if (combo) {
                for (var i = 0; i < _settings.Accounts.Count; i++) {
                    if (ImGui.Selectable($"{AccountLabel(i)}##acct{i}", _settings.Accounts[i] == active)) {
                        _settings.idActiveAccount = _settings.Accounts[i].Id;
                        _save();
                    }
                }
            }
        }

        ImGuiComponents.HelpMarker("Characters are kept separately for each account. This switches automatically; only pick one here if it ever guesses wrong.");
        ImGui.SameLine();

        using (ImRaii.Disabled(!ImGui.GetIO().KeyShift)) {
            if (ImGui.Button("Delete this List##delacct")) {
                var index = _settings.Accounts.IndexOf(active);

                _settings.Accounts.Remove(active);
                _settings.idActiveAccount = _settings.Accounts[Math.Min(index, _settings.Accounts.Count - 1)].Id;
                _save();
            }
        }

        if (ImGui.IsItemHovered(ImGuiHoveredFlags.AllowWhenDisabled)) {
            ImGui.SetTooltip("Hold Shift and Click to delete the selected account's character list (pins and groups included).");
        }
    }

    private IEnumerable<CharRef> SortCharacters(IEnumerable<CharRef> source, bool alphabetical = false) {
        var byServer = _settings.OrderByServer;
        var byLogin = _settings.SortByLogin;
        var comparer = System.StringComparer.OrdinalIgnoreCase;

        if (byServer && byLogin) {
            return source.OrderBy(character => WorldInfo.GetWorldName(character.HomeWorld), comparer).ThenByDescending(character => character.LastLogin ?? DateTime.MinValue);
        }

        if (byServer) {
            return alphabetical ? source.OrderBy(character => WorldInfo.GetWorldName(character.HomeWorld), comparer).ThenBy(character => character.Name, comparer) : source.OrderBy(character => WorldInfo.GetWorldName(character.HomeWorld), comparer);
        }

        if (byLogin) {
            return source.OrderByDescending(character => character.LastLogin ?? DateTime.MinValue);
        }

        return alphabetical ? source.OrderBy(character => character.Name, comparer) : source;
    }

    private void DrawList() {
        using var spacing = ImRaii.PushStyle(ImGuiStyleVar.ItemSpacing, Widgets.RowSpacing);

        var known = _registry.Known.Select(character => (Chara: character, DC: WorldInfo.GetDataCenter(character.HomeWorld))).ToList();

        if (known.Count == 0) {
            ImGui.Dummy(new Vector2(0f, 30f * Dalamud.Interface.Utility.ImGuiHelpers.GlobalScale));

            using var color = ImRaii.PushColor(ImGuiCol.Text, Theme.Muted);
            CenteredText("No characters have been found yet.\n\nGo to the title screen and press \"Scan All Datacenters\" or start logging onto your characters, Cat Tweaks will log them automatically.");
            return;
        }

        foreach (var region in WorldInfo.RegionOrder) {
            var inRegion = known.Where(entry => entry.DC.Region == region).ToList();

            if (inRegion.Count == 0) {
                continue;
            }

            if (!ImGui.CollapsingHeader($"{WorldInfo.RegionName(region)} ({inRegion.Count})##{region}", ImGuiTreeNodeFlags.DefaultOpen)) {
                continue;
            }

            ImGui.Spacing();
            ImGui.Indent(14f);

            if (!_settings.GroupByDC) {
                var flat = Rows.Header(FlatColumns, out var flatWidth);

                foreach (var chara in SortCharacters(inRegion.Select(entry => entry.Chara), true)) {
                    DrawRow(chara, flat, flatWidth, true);
                }

                ImGui.Spacing();
                ImGui.Spacing();
                ImGui.Spacing();
            }
            else {
                foreach (var groupDC in inRegion.GroupBy(entry => entry.DC.nameDC).OrderBy(group => group.Key)) {
                    ImGui.TextColored(Theme.Accent, groupDC.Key);
                    ImGui.SameLine();
                    ImGui.TextColored(Theme.Muted, $"({groupDC.Count()})");
                    ImGui.Spacing();
                    ImGui.Spacing();

                    var cells = Rows.Header(GroupedColumns, out var width);

                    foreach (var chara in SortCharacters(groupDC.Select(entry => entry.Chara))) {
                        DrawRow(chara, cells, width, false);
                    }

                    ImGui.Spacing();
                    ImGui.Spacing();
                    ImGui.Spacing();
                }
            }

            ImGui.Unindent(14f);
        }
    }

    private void DrawRow(CharRef chara, Rows.Cell[] cells, float width, bool showDC) {
        using var id = ImRaii.PushId(chara.Key);

        var pinned = _registry.IsPinned(chara);
        var tip = pinned ? "This character is already within your pinned list. Click to unpin it." : PinTooltip;
        var row = Rows.Begin(width, pinned);

        if (Rows.DrawIconButton(row, cells[0], "pin", FontAwesomeIcon.Thumbtack, pinned ? Theme.Accent : Rows.DimColour, Rows.WhiteColour)) {
            _registry.TogglePin(chara);
        }

        if (ImGui.IsItemHovered()) {
            ImGui.SetTooltip(tip);
        }

        Rows.AddHitArea(new Rows.Cell(cells[1].Left, row.Max.X - cells[1].Left), row, "##line");

        if (ImGui.IsItemClicked()) {
            _registry.TogglePin(chara);
        }

        if (ImGui.IsItemHovered()) {
            ImGui.SetTooltip(tip);
        }

        Rows.DrawText(row, cells[1], chara.Name, Rows.WhiteColour, true);
        Rows.DrawText(row, cells[2], WorldInfo.GetWorldName(chara.HomeWorld), Rows.ServerColour);

        if (showDC) {
            Rows.DrawText(row, cells[3], WorldInfo.GetDataCenter(chara.HomeWorld).nameDC, Theme.Muted);
        }

        var last = showDC ? 4 : 3;

        if (chara.LastLogin.HasValue) {
            Rows.DrawText(row, cells[last], chara.LastLogin.Value.ToString("dd/MM/yyyy HH:mm:ss"), Rows.LoginColour);
        } else {
            Rows.DrawText(row, cells[last], "-", Rows.DimColour);
        }

        Rows.End(row);
    }
}
