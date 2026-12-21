using System;
using System.Linq;
using System.Numerics;

using Dalamud.Bindings.ImGui;
using Dalamud.Interface;
using Dalamud.Interface.Utility.Raii;

using CatTweaks.Helpers;
using CatTweaks.UI;

namespace CatTweaks.Tweaks.Login;

internal sealed class AccountSelector {
    private bool _renaming;
    private string _newName = string.Empty;

    internal void Draw(QuickLoginSettings settings, Action save) {
        var active = settings.Active;
        var viewed = settings.Viewed;
        var boxSize = new Vector2(ImGui.GetFontSize() + 14f);
        var gap = ImGui.GetStyle().ItemSpacing.X;
        var shift = ImGui.GetIO().KeyShift;
        var boxWidth = ImGui.GetContentRegionAvail().X - (boxSize.X + gap) * 2f;

        if (_renaming) {
            using (Widgets.Roomy(12f, 7f)) {
                ImGui.SetNextItemWidth(boxWidth);
                ImGui.InputTextWithHint("##renameAccount", "Account Name", ref _newName, 32);
            }

            ImGui.SameLine();
            if (Widgets.IconButton("renameSave", FontAwesomeIcon.Check, "", boxSize, Theme.Primary)) {
                viewed.Name = _newName.Trim();
                _renaming = false;
                save();
            }

            if (ImGui.IsItemHovered()) {
                ImGui.SetTooltip("Save the name. Leave it empty to go back to the default one.");
            }

            ImGui.SameLine();
            if (Widgets.IconButton("renameCancel", FontAwesomeIcon.Times, "", boxSize, Theme.Dark)) {
                _renaming = false;
            }

            if (ImGui.IsItemHovered()) {
                ImGui.SetTooltip("Cancel");
            }

            return;
        }

        string Label(AccountData account) => settings.AccountLabel(account) + (account == active ? " (In Use)" : "");
        var pick = Widgets.ModernCombo("##gameAccount", Label(viewed), settings.Accounts.Select(Label).ToList(), boxWidth);

        if (pick >= 0) {
            settings.idViewedAccount = settings.Accounts[pick].Id;
            ConfigStore.Refresh(settings);
        }

        ImGui.SameLine();
        var canRename = viewed.LauncherKey.Length > 0;
        using (ImRaii.Disabled(!canRename)) {
            if (Widgets.IconButton("renameAccount", FontAwesomeIcon.Pen, "", boxSize, Theme.Dark)) {
                _renaming = true;
                _newName = viewed.Name;
            }
        }

        if (ImGui.IsItemHovered(ImGuiHoveredFlags.AllowWhenDisabled)) {
            ImGui.SetTooltip(canRename ? "Rename this Account" : "Only accounts linked to your launcher can be renamed.");
        }

        ImGui.SameLine();
        using (ImRaii.Disabled(!shift || settings.Accounts.Count < 2)) {
            if (Widgets.IconButton("deleteAccount", FontAwesomeIcon.Times, "", boxSize, Theme.Danger)) {
                var index = settings.Accounts.IndexOf(viewed);

                settings.Accounts.Remove(viewed);
                settings.idViewedAccount = string.Empty;

                if (viewed == active) {
                    settings.idActiveAccount = settings.Accounts[Math.Min(index, settings.Accounts.Count - 1)].Id;
                }

                save();
            }
        }

        if (ImGui.IsItemHovered(ImGuiHoveredFlags.AllowWhenDisabled)) {
            ImGui.SetTooltip(settings.Accounts.Count < 2 ? "You need at least two accounts to delete one." : shift ? "Delete this account's character list (pins and groups included)" : "Hold Shift and Click to delete this account's character list (pins and groups included)");
        }

        ImGui.Spacing();

        if (viewed == active) {
            return;
        }

        ImGui.TextColoredWrapped(Theme.Warn, "You're only viewing this account's character list. Cat will keep on using your currently selected one so that no changes are done to your configs.");
        ImGui.Spacing();
    }
}
