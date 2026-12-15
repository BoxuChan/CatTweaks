using System;
using System.Diagnostics;
using System.Linq;
using System.Numerics;

using Dalamud.Bindings.ImGui;
using Dalamud.Interface;
using Dalamud.Interface.Utility.Raii;
using Dalamud.Plugin.Services;

using ECommons.DalamudServices;

using CatTweaks.Helpers;
using CatTweaks.Tweaks.Login;
using CatTweaks.UI;

namespace CatTweaks.Tweaks;

internal sealed class AutoLoginTweak : Tweak {
    private const int SettleDelayMs = 1500;
    private const int RelaunchWindowMinutes = 5;

    private readonly AccountSelector _accountSelector = new();
    private readonly AutoLoginSettings _settings;
    private readonly QuickLoginTweak _quickLogin;
    private readonly Stopwatch _titleTimer = new();

    private bool _isPending = true;
    private readonly bool _wasRelaunched;
    private readonly CharRef? _relaunchCharacter;

    internal AutoLoginTweak(Config config, Action save, QuickLoginTweak quick) : base(config, save) {
        _settings = config.AutoLogin;
        _quickLogin = quick;
        _quickLogin.Engine.AutoServiceAccountCheck = () => Active;

        if (_settings.RelaunchAt.HasValue) {
            _wasRelaunched = (DateTime.UtcNow - _settings.RelaunchAt.Value).TotalMinutes < RelaunchWindowMinutes;
            _relaunchCharacter = _settings.RelaunchChar;
            _settings.RelaunchAt = null;
            _settings.RelaunchChar = null;
            Save();
        }

        Svc.Framework.Update += OnUpdate;
    }

    internal override string Id => "AutoLogin";
    internal override string Name => "Auto Login";
    internal override FontAwesomeIcon Icon => FontAwesomeIcon.PlayCircle;

    internal override bool Enabled {
        get => Config.AutoLogin.Enabled;
        set => Config.AutoLogin.Enabled = value;
    }

    internal bool ShouldLoginAfterRelaunch => Active && _settings.LoginAfterRelaunch;

    internal void RecordRelaunch(CharRef chara) {
        _settings.RelaunchAt = DateTime.UtcNow;
        _settings.RelaunchChar = chara;
        Save();
    }

    public override void Dispose() {
        Svc.Framework.Update -= OnUpdate;
        _quickLogin.Engine.AutoServiceAccountCheck = null;
    }

    private CharRef? ResolveTarget() {
        var reg = _quickLogin.Registry;

        if (_settings.Character != null) {
            var picked = reg.AllKnownCharacters().FirstOrDefault(knownCharacter => knownCharacter.Same(_settings.Character));

            if (picked != null) {
                return picked;
            }
        }

        return reg.MostRecentCharacter();
    }

    private void OnUpdate(IFramework _) {
        if (!_isPending) {
            return;
        }

        if (Svc.ClientState.IsLoggedIn) {
            _isPending = false;
            return;
        }

        if (!LobbyScreens.IsTitleReady()) {
            _titleTimer.Reset();
            return;
        }

        if (!_titleTimer.IsRunning) {
            _titleTimer.Restart();
        }

        if (_titleTimer.ElapsedMilliseconds < SettleDelayMs || _quickLogin.Engine.IsBusy) {
            return;
        }

        _isPending = false;

        if (!Active || ImGui.GetIO().KeyShift) {
            return;
        }

        CharRef? target;

        if (_wasRelaunched) {
            if (!_settings.LoginAfterRelaunch) {
                return;
            }

            target = _relaunchCharacter ?? ResolveTarget();
        } else {
            target = ResolveTarget();
        }

        if (target == null) {
            return;
        }

        _quickLogin.Engine.StartLogin(target, _settings.VisitBehaviour);
    }

    internal override void DrawSettings() {
        var settings = _settings;

        Menu.SectionHeader("Auto Login");
        Menu.Text("This tweak directly logs onto a character by itself once the game has finished loading. Characters come from Quick Login's Character Picker. Hold Shift while the game starts to skip it.");
        Menu.Gap();

        var enableStart = ImGui.GetCursorScreenPos();
        var enableWidth = ImGui.GetContentRegionAvail().X;
        var enabled = settings.Enabled;

        if (Menu.FeatureCheckbox("##AutoLoginEnabled", "Enable Auto Login", "Turns this tweak on or off.", ref enabled)) {
            settings.Enabled = enabled;
            Save();
        }

        Guide.MarkSince("autologin.enable", enableStart, enableWidth);

        using var disabled = ImRaii.Disabled(!enabled);

        Menu.Heading("Game Account", !Config.QuickLogin.SeenAccountPicker);
        DrawAccountPicker();

        Menu.Heading("Which character do you want to automatically log onto?");

        var charStart = ImGui.GetCursorScreenPos();
        var charWidth = ImGui.GetContentRegionAvail().X;

        DrawPicker(settings);

        Guide.MarkSince("autologin.character", charStart, charWidth);

        Menu.Heading("Service Account");

        var serviceStart = ImGui.GetCursorScreenPos();
        var serviceWidth = ImGui.GetContentRegionAvail().X;

        _quickLogin.DrawServiceAccountPicker("Auto");

        Guide.MarkSince("autologin.service", serviceStart, serviceWidth);

        Menu.Heading("Visiting Another World");

        var visitStart = ImGui.GetCursorScreenPos();
        var visitWidth = ImGui.GetContentRegionAvail().X;
        var visitPick = QuickLoginTweak.DrawVisitBehaviour("Auto", settings.VisitBehaviour);
        if (visitPick >= 0) {
            settings.VisitBehaviour = visitPick;
            Save();
        }

        Guide.MarkSince("autologin.visit", visitStart, visitWidth);

        Menu.Heading("After an Automatic Restart (Whether you chose to or the game did)");

        var restartStart = ImGui.GetCursorScreenPos();
        var restartWidth = ImGui.GetContentRegionAvail().X;
        var relaunch = settings.LoginAfterRelaunch;

        if (Menu.FeatureCheckbox("##AutoLoginRelaunch", "Log in after Auto Relaunch restarts the game", "When Auto Relaunch restarts the game, directly log back in on your assigned character.", ref relaunch)) {
            settings.LoginAfterRelaunch = relaunch;
            Save();
        }

        Menu.Gap();

        Guide.MarkSince("autologin.restart", restartStart, restartWidth);
    }

    private void DrawAccountPicker() {
        _accountSelector.Draw(Config.QuickLogin, Save);

        if (Config.QuickLogin.Accounts.Count < 2) {
            ImGui.TextColored(Theme.Muted, "Only one game account detected. If you have more, they appear here once Cat sees them.");
            ImGui.Spacing();
        }
    }

    private void DrawPicker(AutoLoginSettings settings) {
        var accounts = Config.QuickLogin.Accounts;

        if (_quickLogin.Registry.LauncherKey.Length == 0) {
            ImGui.TextColored(Theme.Warn, "Account Detection is Off (XIVLauncher Not Detected).");

            if (ImGui.IsItemHovered()) {
                ImGui.SetTooltip("Automatic account switching requires XIVLauncher, which stores the account you launched the game with. Without it, all characters stay in one account list.");
            }

            ImGui.Spacing();
        }

        var all = (accounts.Count > 1 ? Config.QuickLogin.Active.Known : _quickLogin.Registry.AllKnownCharacters()).OrderBy(character => WorldInfo.GetWorldName(character.HomeWorld), StringComparer.OrdinalIgnoreCase).ThenBy(character => character.Name, StringComparer.OrdinalIgnoreCase).ToList();

        if (all.Count == 0) {
            ImGui.TextColored(Theme.Warn, "No characters yet. Open Quick Login's Character Picker and scan your characters first.");
            return;
        }

        ImGui.TextColored(Theme.Muted, "Click on a character to log in on game start.");
        ImGui.Spacing();

        using var spacing = ImRaii.PushStyle(ImGuiStyleVar.ItemSpacing, Widgets.RowSpacing);

        var columns = new[] { new Rows.Column("", 38f), new Rows.Column("Character", 0f), new Rows.Column("Server", 130f), new Rows.Column("Last Login", 150f) };
        var cells = Rows.Header(columns, out var width);

        var isEnabled = settings.Enabled;

        Vector4 Fade(Vector4 colour) => isEnabled ? colour : colour with { W = colour.W * 0.35f };

        foreach (var chara in all) {
            using var id = ImRaii.PushId(chara.Key);

            var picked = settings.Character != null && settings.Character.Same(chara);
            var row = Rows.Begin(width, picked, isEnabled);
            var clicked = Rows.DrawIconButton(row, cells[0], "pick", picked ? FontAwesomeIcon.CheckCircle : FontAwesomeIcon.Circle, picked ? Theme.Accent : Rows.DimColour, Rows.WhiteColour, isEnabled);

            Rows.AddHitArea(cells[1], row, "##row");
            clicked |= ImGui.IsItemClicked();

            Rows.DrawText(row, cells[1], chara.Name, Fade(Rows.WhiteColour), true);
            Rows.DrawText(row, cells[2], WorldInfo.GetWorldName(chara.HomeWorld), Fade(Rows.ServerColour));

            if (chara.LastLogin.HasValue) {
                Rows.DrawText(row, cells[3], chara.LastLogin.Value.ToString("dd/MM/yyyy HH:mm:ss"), Fade(Rows.LoginColour));
            } else {
                Rows.DrawText(row, cells[3], "-", Fade(Rows.DimColour));
            }

            Rows.End(row);

            if (clicked && isEnabled) {
                settings.Character = picked ? null : new CharRef { ContentId = chara.ContentId, Name = chara.Name, HomeWorld = chara.HomeWorld };
                Save();
            }
        }

        if (settings.Character == null) {
            ImGui.Spacing();
            ImGui.TextColored(Theme.Warn, "If you have none selected, the character you most recently logged onto will be chosen automatically on each reboot.");
        }
    }
}
