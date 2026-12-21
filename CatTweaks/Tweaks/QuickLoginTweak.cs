using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using System.Runtime.CompilerServices;

using Dalamud.Bindings.ImGui;
using Dalamud.Interface;
using Dalamud.Interface.Components;
using Dalamud.Interface.Utility.Raii;
using Dalamud.Interface.Windowing;

using CatTweaks.Helpers;
using CatTweaks.Tweaks.Login;
using CatTweaks.UI;

namespace CatTweaks.Tweaks;

internal sealed class QuickLoginTweak : Tweak {
    private readonly WindowSystem _windowSystem;
    private readonly CharacterRegistry _registry;
    private readonly LoginEngine _engine;
    private readonly QuickLoginOverlay _overlay;
    private readonly CharacterPicker _picker;

    private string _newGroupName = string.Empty;
    private CharGroup? _renamingGroup;
    private readonly HashSet<CharGroup> _collapsedGroups = new();

    internal QuickLoginTweak(Config config, Action save, WindowSystem windows, Func<CharRef?> currentChar) : base(config, save) {
        _windowSystem = windows;

        var settings = config.QuickLogin;

        _registry = new CharacterRegistry(settings, save);
        _engine = new LoginEngine(_registry, settings, save, currentChar, () => Active);
        _overlay = new QuickLoginOverlay(settings, _registry, _engine, () => Active, save, () => OpenSettings?.Invoke());
        _picker = new CharacterPicker(settings, _registry, _engine, save);

        _windowSystem.AddWindow(_overlay);
        _windowSystem.AddWindow(_picker);
    }

    internal CharacterRegistry Registry => _registry;
    internal LoginEngine Engine => _engine;
    internal Action? OpenSettings { get; set; }

    internal override string Id => "QuickLogin";
    internal override string Name => "Quick Login";
    internal override FontAwesomeIcon Icon => FontAwesomeIcon.SignInAlt;

    internal override bool Enabled {
        get => Config.QuickLogin.Enabled;
        set => Config.QuickLogin.Enabled = value;
    }

    internal void OnLogin() => _engine.OnLogin();

    internal void OnLogout(int type, int code) => _engine.OnLogout(type, code);

    public override void Dispose() {
        _engine.Dispose();
        _overlay.DisposeFonts();
    }

    internal override void DrawSettings() {
        var settings = Config.QuickLogin;

        Menu.SectionHeader("Quick Login");
        Menu.Text("This tweak adds one-click character buttons (or dropdowns) to the title screen. You may make groups for your Submarines, Raid accounts and more, all at the reach of a simple button to log onto it without trouble. Hold Shift to cancel a login in progress.");
        Menu.Gap();

        var enableStart = ImGui.GetCursorScreenPos();
        var enableWidth = ImGui.GetContentRegionAvail().X;
        var enabled = settings.Enabled;

        if (Menu.FeatureCheckbox("##QuickLoginEnabled", "Enable Quick Login", "Turns this tweak on or off.", ref enabled)) {
            settings.Enabled = enabled;
            Save();
        }

        Guide.MarkSince("quicklogin.enable", enableStart, enableWidth, ImGui.GetCursorScreenPos().Y - enableStart.Y - ImGui.GetStyle().ItemSpacing.Y * 2f);

        using var disabled = ImRaii.Disabled(!enabled);

        Menu.Heading("Available Characters");

        var pickerStart = ImGui.GetCursorScreenPos();
        var pickerWidth = ImGui.GetContentRegionAvail().X;
        var buttonHeight = Widgets.ButtonHeight;

        if (Widgets.IconButton("picker", FontAwesomeIcon.Users, "Open Character Picker", new Vector2(pickerWidth - 4f, buttonHeight), Theme.Primary)) {
            _picker.IsOpen = !_picker.IsOpen;
        }

        Guide.MarkSince("quicklogin.picker", pickerStart, pickerWidth, buttonHeight);

        ImGui.TextColored(settings.FirstTimeDone ? Theme.Muted : Theme.Warn, settings.FirstTimeDone ? "Pin the characters you want a shortcut for." : "Start here: Open the picker and pin the characters you want.");

        if (!settings.SeenAccountPicker) {
            ImGui.SameLine();
            ImGui.TextColored(Theme.NewTag, "NEW! Game Account Picker inside.");
        }

        ImGui.Spacing();

        Menu.Heading("Overlay Layout");

        var layoutStart = ImGui.GetCursorScreenPos();
        var layoutWidth = ImGui.GetContentRegionAvail().X;

        var modes = new (FontAwesomeIcon Icon, string Name, string Desc)[] {
            (FontAwesomeIcon.Globe, "By Region", "Displays the overlay with one row per region in order: North America (NA), Europe (EU), Japan (JP), Oceania (OCE)."),
            (FontAwesomeIcon.ListUl, "One List", "Displays the overlay with a singular list in the order you choose with all of your pinned characters."),
            (FontAwesomeIcon.ObjectGroup, "Custom Groups", "Displays the overlay with your own custom made rows, like \"Raid\" or \"Submarines\" or \"Alts\", whatever you may want.")
        };

        var third = (layoutWidth - ImGui.GetStyle().ItemSpacing.X * 2f - 4f) / 3f;

        for (var i = 0; i < modes.Length; i++) {
            if (i > 0) {
                ImGui.SameLine();
            }

            var selected = (int)settings.Layout == i;

            if (Widgets.IconButton($"layout{i}", modes[i].Icon, modes[i].Name, new Vector2(third, ImGui.GetFrameHeight() * 1.7f), selected ? Theme.PrimaryHover : Theme.Dark) && !selected) {
                settings.Layout = (LoginLayout)i;
                Save();
            }
        }

        ImGui.Spacing();
        ImGui.TextColored(Theme.Muted, modes[(int)settings.Layout].Desc);
        ImGui.Spacing();

        var dropdown = settings.UseDropdown;

        if (Menu.FeatureCheckbox("##QuickLoginDropdown", "Use a dropdown when a row has several characters", "Shows one dropdown instead of one button per character.", ref dropdown)) {
            settings.UseDropdown = dropdown;
            Save();
        }

        Guide.MarkSince("quicklogin.layout", layoutStart, layoutWidth);

        Menu.Heading(settings.Layout == LoginLayout.CustomGroups ? "Custom-Made Groups" : "Pinned Characters");

        if (settings.Viewed != settings.Active) {
            ImGui.TextColored(Theme.Warn, $"Viewing {settings.AccountLabel(settings.Viewed)}. Cat will keep on using your current account.");
            ImGui.Spacing();
        }

        var pinnedStart = ImGui.GetCursorScreenPos();
        var pinnedWidth = ImGui.GetContentRegionAvail().X;

        switch (settings.Layout) {
            case LoginLayout.CustomOrder:
                ImGui.TextColored(Theme.Muted, "Drag the dots to reorder your groups around. Hold Shift and Click the X to remove the group.");
                ImGui.Spacing();

                DrawPinTable("custom", settings.Viewed.PinnedCustom, character => _registry.TogglePin(character), true);
                break;

            case LoginLayout.CustomGroups:
                DrawGroups(settings);
                break;

            default:
                var anyPinned = WorldInfo.RegionOrder.Any(region => _registry.PinnedFor(region, settings.Viewed).Count > 0);

                if (!anyPinned) {
                    ImGui.TextColored(Theme.Muted, "Nothing pinned yet. Open the Character Picker and click the pin next to a character.");
                } else {
                    ImGui.TextColored(Theme.Muted, "Drag the dots to reorder your characters around. Hold Shift and Click the X to remove the character.");
                    ImGui.Spacing();

                    foreach (var region in WorldInfo.RegionOrder) {
                        var list = _registry.PinnedFor(region, settings.Viewed);

                        if (list.Count == 0) {
                            continue;
                        }

                        ImGui.TextColored(Theme.Accent, WorldInfo.RegionName(region));
                        ImGui.Spacing();
                        DrawPinTable(region.ToString(), list, character => _registry.TogglePin(character), false);
                        ImGui.Spacing();
                    }
                }

                break;
        }

        Guide.MarkSince("quicklogin.pinned", pinnedStart, pinnedWidth);

        Menu.Heading("Overlay Position");

        var positionStart = ImGui.GetCursorScreenPos();
        var positionWidth = ImGui.GetContentRegionAvail().X;
        var movable = settings.OverlayMovable;

        void ResetButton() {
            var size = ImGui.GetFrameHeight() + 4f;
            var cursor = ImGui.GetCursorPos();
            ImGui.SetCursorPosY(cursor.Y - 2f);

            using (ImRaii.Disabled(!settings.OverlayHasPos)) {
                if (Widgets.IconButton("resetpos", FontAwesomeIcon.Undo, string.Empty, new Vector2(size, size), Theme.Dark)) {
                    settings.OverlayHasPos = false;
                    _overlay.RequestResetPosition();
                    Save();
                }
            }

            if (ImGui.IsItemHovered(ImGuiHoveredFlags.AllowWhenDisabled)) {
                ImGui.SetTooltip(settings.OverlayHasPos ? "Reset Position" : "Overlay is already at its default position");
            }
        }

        if (Menu.FeatureCheckbox("##QuickLoginMovable", "Let me move the title screen overlay", "Drag the overlay anywhere on the title screen. Its position is remembered.", ref movable, ResetButton)) {
            settings.OverlayMovable = movable;
            Save();
        }

        Guide.MarkSince("quicklogin.position", positionStart, positionWidth);

        ImGui.Spacing();
        ImGui.Spacing();

        if (Guide.Active && Guide.Current.Key is "quicklogin.reconnect" or "quicklogin.service" or "quicklogin.visit" or "quicklogin.maintenance") {
            ImGui.SetNextItemOpen(true);
        }

        var advancedOpen = ImGui.CollapsingHeader("Advanced (optional)");

        if (advancedOpen) {
            ImGui.Spacing();

            var reconnectStart = ImGui.GetCursorScreenPos();
            var reconnectWidth = ImGui.GetContentRegionAvail().X;

            ImGui.TextColored(Theme.Accent, "Automatic Reconnect");
            ImGui.TextColored(Theme.Muted, "After a disconnect or lobby error (like 2002), Quick Login closes the error and logs your last character back in.");
            ImGui.Spacing();

            var recover = settings.DisconnectRecovery;

            if (Menu.FeatureCheckbox("##QuickLoginRecover", "Reconnect Automatically", "Turns the automatic reconnect on or off.", ref recover)) {
                settings.DisconnectRecovery = recover;
                Save();
            }

            ImGui.SetNextItemWidth(120f);
            var maxTries = settings.MaxRecoveryAttempts;
            bool maxChanged;

            using (Widgets.Roomy()) {
                ImGui.SetNextItemWidth(150f);
                maxChanged = ImGui.InputInt("Max Attempts", ref maxTries);
            }

            if (maxChanged) {
                settings.MaxRecoveryAttempts = Math.Clamp(maxTries, 1, 20);
                Save();
            }

            ImGuiComponents.HelpMarker("How many times it tries to reconnect before giving up.");

            ImGui.SetNextItemWidth(120f);
            var delay = settings.RecoveryDelaySeconds;
            bool delayChanged;

            using (Widgets.Roomy()) {
                ImGui.SetNextItemWidth(150f);
                delayChanged = ImGui.InputInt("Retry Delay (seconds)", ref delay);
            }

            if (delayChanged) {
                settings.RecoveryDelaySeconds = Math.Clamp(delay, 1, 60);
                Save();
            }

            ImGuiComponents.HelpMarker("How long it waits before the first retry. Each next retry waits longer.");
            ImGui.TextColored(Theme.Muted, $"Reconnected so far: {settings.RecoveredCount}");
            ImGui.TextColored(Theme.Muted, $"Login errors so far: {settings.AuthErrorCount}");

            Guide.MarkSince("quicklogin.reconnect", reconnectStart, reconnectWidth);

            Menu.Gap();

            var serviceStart = ImGui.GetCursorScreenPos();
            var serviceWidth = ImGui.GetContentRegionAvail().X;

            Menu.AccentLabel("Service Account", false);
            DrawServiceAccountPicker("Quick");

            Guide.MarkSince("quicklogin.service", serviceStart, serviceWidth);

            Menu.Gap();

            var visitStart = ImGui.GetCursorScreenPos();
            var visitWidth = ImGui.GetContentRegionAvail().X;

            Menu.AccentLabel("Visiting Another World", false);

            var visitPick = DrawVisitBehaviour("Quick", settings.VisitBehaviour);
            if (visitPick >= 0) {
                settings.VisitBehaviour = visitPick;
                Save();
            }

            Guide.MarkSince("quicklogin.visit", visitStart, visitWidth);

            Menu.Gap();

            var maintenanceStart = ImGui.GetCursorScreenPos();
            var maintenanceWidth = ImGui.GetContentRegionAvail().X;

            Menu.AccentLabel("All Worlds Maintenance", false);
            ImGui.TextColored(Theme.Muted, "This setting allows you to let Cat Tweaks close the game for you if All Worlds are undergoing maintenance.");
            ImGui.Spacing();

            var killOnMaintenance = settings.KillOnMaintenance;

            if (Menu.FeatureCheckbox("##QuickLoginKillMaintenance", "Close the game on Server Maintenance", "Only for error 1015 (All Worlds are currently undergoing maintenance).", ref killOnMaintenance)) {
                settings.KillOnMaintenance = killOnMaintenance;
                Save();
            }

            Guide.MarkSince("quicklogin.maintenance", maintenanceStart, maintenanceWidth);

            ImGui.Dummy(new Vector2(0f, Widgets.SectionGap));
        }
    }

    internal static readonly string[] VisitOptions = {
        "Ask me (Show choices on the overlay)",
        "Log in where the character is visiting",
        "Return the character home and log in"
    };

    internal static int DrawVisitBehaviour(string id, int current) {
        var index = Math.Clamp(current, 0, VisitOptions.Length - 1);
        var pick = Widgets.ModernCombo($"##VisitBehaviour{id}", VisitOptions[index], VisitOptions, ImGui.GetContentRegionAvail().X - 2f);

        ImGui.TextColored(Theme.Muted, "What to do when the character is visiting another world or datacenter.");
        ImGui.Spacing();

        return pick;
    }

    internal void DrawServiceAccountPicker(string id) {
        var settings = Config.QuickLogin;
        var names = settings.ServiceAccountNames;
        var count = Math.Max(1, names.Count);
        var items = new List<string>(count);

        for (var i = 0; i < count; i++) {
            items.Add(i < names.Count && !string.IsNullOrWhiteSpace(names[i]) ? names[i] : $"Service Account {i + 1}");
        }

        var current = settings.ServiceAccountIndex < 0 ? 0 : settings.ServiceAccountIndex;
        var preview = current < items.Count ? items[current] : $"Service Account {current + 1} (not detected)";
        var pick = Widgets.ModernCombo($"##ServiceAccount{id}", preview, items, ImGui.GetContentRegionAvail().X - 2f);

        if (pick >= 0) {
            settings.ServiceAccountIndex = pick;
            Save();
        }

        ImGui.TextColored(Theme.Muted, names.Count > 1 ? $"{names.Count} service accounts detected. The one picked here is selected automatically whenever the game asks you to choose." : "Only one service account detected. If you have more, they will appear here whenever the game asks you about it.");
        ImGui.Spacing();
    }

    private void DrawGroups(QuickLoginSettings settings) {
        var account = settings.Viewed;

        ImGui.TextColored(Theme.Muted, "Each group becomes its own row on the title screen. From there, a character can be placed in several groups if you desire, so that you can order your list as much as you wish.");
        ImGui.Spacing();

        if (account.PinnedCustom.Count == 0) {
            ImGui.TextColored(Theme.Warn, "Pin characters in the Character Picker first, then add them to your groups here.");
            ImGui.Spacing();
        }

        var buttonHeight = Widgets.ButtonHeight;
        var paddingY = (buttonHeight - ImGui.GetFontSize()) * 0.5f;

        using (Widgets.Roomy(10f, paddingY)) {
            ImGui.SetNextItemWidth(ImGui.GetContentRegionAvail().X - 172f);
            ImGui.InputTextWithHint("##NewGroup", "Group Name (e.g. Raid)", ref _newGroupName, 32);
        }

        ImGui.SameLine(0f, 12f);

        var canAdd = !string.IsNullOrWhiteSpace(_newGroupName);

        using (ImRaii.Disabled(!canAdd)) {
            if (Widgets.IconButton("newgroup", FontAwesomeIcon.Plus, "New Group", new Vector2(160f, buttonHeight), Theme.Primary)) {
                account.Groups.Add(new CharGroup { Name = _newGroupName.Trim() });
                _newGroupName = string.Empty;
                Save();
            }
        }

        ImGui.Spacing();

        if (account.Groups.Count == 0) {
            ImGui.TextColored(Theme.Muted, "No groups yet. Type a name above and press \"New Group\".");
            return;
        }

        ImGui.TextColored(Theme.Muted, "Click the arrow to open or close a group. Edit its name in the box. Drag the dots to reorder it around.");
        ImGui.Spacing();

        var width = ImGui.GetContentRegionAvail().X - 2f;
        var scope = new ReorderScope<CharGroup>(account.Groups);
        CharGroup? delete = null;

        for (var groupIndex = 0; groupIndex < account.Groups.Count; groupIndex++) {
            var charGroup = account.Groups[groupIndex];
            using var idGroup = ImRaii.PushId(RuntimeHelpers.GetHashCode(charGroup));

            var open = !scope.IsBeingDragged(groupIndex) && !_collapsedGroups.Contains(charGroup);
            var row = Rows.Begin(width, true);

            if (Rows.DrawIconButton(row, new Rows.Cell(row.Min.X + 6f, 28f), "fold", open ? FontAwesomeIcon.ChevronDown : FontAwesomeIcon.ChevronRight, Theme.Accent, Rows.WhiteColour)) {
                if (!_collapsedGroups.Remove(charGroup)) {
                    _collapsedGroups.Add(charGroup);
                }
            }

            if (ImGui.IsItemHovered()) {
                ImGui.SetTooltip(open ? "Close this Group" : "Open this Group");
            }

            var nameWidth = Math.Max(60f, width - 38f - 2f * 28f - 20f);
            var nameMin = row.Min with { X = row.Min.X + 38f };
            var nameMax = row.Max with { X = nameMin.X + nameWidth };
            var editing = ReferenceEquals(_renamingGroup, charGroup);
            var showInput = editing || (_renamingGroup == null && !scope.IsDragging && ImGui.IsWindowHovered() && ImGui.IsMouseHoveringRect(nameMin, nameMax));

            if (showInput) {
                var name = charGroup.Name;
                bool nameChanged;

                using (Widgets.Roomy(10f, ImGui.GetStyle().FramePadding.Y)) {
                    ImGui.SetCursorScreenPos(nameMin with { Y = row.Min.Y + (Rows.RowHeight - ImGui.GetFrameHeight()) * 0.5f });
                    ImGui.SetNextItemWidth(nameWidth);
                    nameChanged = ImGui.InputTextWithHint("##GroupName", "Group Name", ref name, 32);
                }

                if (nameChanged) {
                    charGroup.Name = name;
                    Save();
                }

                if (ImGui.IsItemActive()) {
                    _renamingGroup = charGroup;
                }
                else if (editing) {
                    _renamingGroup = null;
                }

                if (ImGui.IsItemHovered()) {
                    ImGui.SetTooltip("Click to rename this group");
                }
            }
            else {
                var shown = string.IsNullOrWhiteSpace(charGroup.Name) ? "Unnamed Group" : charGroup.Name;
                Rows.DrawText(row, new Rows.Cell(nameMin.X + 10f, nameWidth - 10f), shown, string.IsNullOrWhiteSpace(charGroup.Name) ? Rows.DimColour : Rows.WhiteColour, true);
            }

            if (scope.Controls(row, groupIndex, string.IsNullOrWhiteSpace(charGroup.Name) ? "Group" : charGroup.Name)) {
                delete = charGroup;
            }

            Rows.End(row);

            if (open) {
                ImGui.Indent(16f);
                ImGui.Spacing();
                DrawPinTable($"members{groupIndex}", charGroup.Members, character => { charGroup.Members.RemoveAll(member => member.Same(character)); Save(); }, true);

                var candidates = account.PinnedCustom.Where(character => !charGroup.Members.Any(member => member.Same(character))).ToList();

                if (candidates.Count > 0) {
                    ImGui.Spacing();
                    var pick = Widgets.ModernCombo("##AddMember", "+  Add a character to this group...", candidates.Select(character => character.Label).ToList(), ImGui.GetContentRegionAvail().X - 2f);

                    if (pick >= 0) {
                        var chosen = candidates[pick];
                        charGroup.Members.Add(new CharRef { ContentId = chosen.ContentId, Name = chosen.Name, HomeWorld = chosen.HomeWorld, LastLogin = chosen.LastLogin });
                        Save();
                    }
                }

                ImGui.Unindent(16f);
            }

            ImGui.Dummy(new Vector2(0f, open ? 14f : 6f));
        }

        if (scope.Finish()) {
            Save();
        }

        if (delete != null) {
            account.Groups.Remove(delete);
            _collapsedGroups.Remove(delete);
            Save();
        }
    }

    private void DrawPinTable(string id, List<CharRef> list, Action<CharRef> onRemove, bool showPhysical) {
        if (list.Count == 0) {
            ImGui.TextColored(Theme.Muted, "Nothing here yet.");
            return;
        }

        using var spacing = ImRaii.PushStyle(ImGuiStyleVar.ItemSpacing, Widgets.RowSpacing);

        var columns = showPhysical ? new[] { new Rows.Column("#", 30f), new Rows.Column("Character", 0f), new Rows.Column("Server", 110f), new Rows.Column("Datacenter", 100f), new Rows.Column("Physical Datacenter", 140f), new Rows.Column("", 68f) } : new[] { new Rows.Column("#", 30f), new Rows.Column("Character", 0f), new Rows.Column("Server", 110f), new Rows.Column("Datacenter", 100f), new Rows.Column("", 68f) };

        var cells = Rows.Header(columns, out var width);
        var scope = new ReorderScope<CharRef>(list);
        CharRef? remove = null;

        for (var i = 0; i < list.Count; i++) {
            var chara = list[i];
            using var idRow = ImRaii.PushId($"{id}{chara.Key}");
            var row = Rows.Begin(width);

            Rows.DrawText(row, cells[0], $"{i + 1}", Theme.Muted);
            Rows.DrawText(row, cells[1], chara.Name, Rows.WhiteColour, true);
            Rows.DrawText(row, cells[2], WorldInfo.GetWorldName(chara.HomeWorld), Rows.ServerColour);
            Rows.DrawText(row, cells[3], WorldInfo.GetDataCenter(chara.HomeWorld).nameDC, Theme.Muted);

            if (showPhysical) {
                Rows.DrawText(row, cells[4], WorldInfo.GetPhysicalDC(chara.HomeWorld), Theme.Muted);
            }

            if (scope.Controls(row, i, $"{chara.Name}   {WorldInfo.GetWorldName(chara.HomeWorld)}")) {
                remove = chara;
            }

            Rows.End(row);
        }

        if (scope.Finish()) {
            Save();
        }

        if (remove != null) {
            onRemove(remove);
        }
    }
}
