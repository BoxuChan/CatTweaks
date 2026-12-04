using System;
using System.IO;
using System.Numerics;

using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Utility.Raii;
using Dalamud.Interface;

using ECommons.DalamudServices;

using CatTweaks.Helpers;
using CatTweaks.UI;

namespace CatTweaks.Tweaks;

internal sealed class AutoRelaunchTweak : Tweak {
    private readonly QuickLoginTweak _quickLogin;
    private readonly AutoLoginTweak _autoLogin;
    private DateTime _restartAskedAt = DateTime.MinValue;
    private DateTime _launcherRestartAskedAt = DateTime.MinValue;
    private string _launchError = string.Empty;

    internal AutoRelaunchTweak(Config config, Action save, QuickLoginTweak quick, AutoLoginTweak autoLogin) : base(config, save) {
        _quickLogin = quick;
        _autoLogin = autoLogin;

        var settings = Config.QuickLogin;

        if (!settings.LaunchDetected) {
            settings.LaunchDetected = true;

            if (string.IsNullOrWhiteSpace(settings.LaunchPath)) {
                settings.LaunchPath = LauncherLocator.FindLauncher();
            }

            if (string.IsNullOrWhiteSpace(settings.LaunchArgs)) {
                settings.LaunchArgs = LauncherLocator.RoamingArgument();
            }

            Save();
        }

        _quickLogin.Engine.BeforeRestart = _autoLogin.RecordRelaunch;
        _quickLogin.Engine.AutoLoginRestartCheck = () => _autoLogin.ShouldLoginAfterRelaunch;
        _quickLogin.Engine.LaunchOverride = () => (settings.LaunchPath, settings.LaunchArgs);
    }

    internal override string Id => "AutoRelaunch";
    internal override string Name => "Auto Relaunch";
    internal override FontAwesomeIcon Icon => FontAwesomeIcon.Redo;

    internal override bool Enabled {
        get => Config.QuickLogin.RestartOnAuthError;
        set => Config.QuickLogin.RestartOnAuthError = value;
    }

    public override void Dispose() {
        _quickLogin.Engine.BeforeRestart = null;
        _quickLogin.Engine.AutoLoginRestartCheck = null;
        _quickLogin.Engine.LaunchOverride = null;
    }

    internal override void DrawSettings() {
        var settings = Config.QuickLogin;

        Menu.SectionHeader("Auto Relaunch");
        Menu.Text("Sometimes the game can't reconnect after a disconnect because your login session has expired.");
        Menu.Text("When that happens, this tweak will close the game for you and reopen your launcher. Turn on Auto Login to get back into your character without clicking anything.");
        Menu.Gap();

        var enableStart = ImGui.GetCursorScreenPos();
        var enableWidth = ImGui.GetContentRegionAvail().X;
        var enabled = settings.RestartOnAuthError;

        if (Menu.FeatureCheckbox("##AutoRelaunchEnabled", "Relaunch the game when I can't reconnect", "If every reconnect attempt fails because of a login problem, the launcher below is opened and the game is closed.", ref enabled)) {
            settings.RestartOnAuthError = enabled;
            Save();
        }

        Guide.MarkSince("relaunch.enable", enableStart, enableWidth);
        using var disabled = ImRaii.Disabled(!enabled);

        Menu.Heading("Launcher");

        var restartStart = ImGui.GetCursorScreenPos();
        var restartWidth = ImGui.GetContentRegionAvail().X;

        var halfWidth = (ImGui.GetContentRegionAvail().X - 4f - ImGui.GetStyle().ItemSpacing.X) * 0.5f;
        var button = new Vector2(halfWidth, Widgets.ButtonHeight);

        var confirming = (DateTime.UtcNow - _restartAskedAt).TotalSeconds < 3;

        if (Widgets.IconButton("restartclient", FontAwesomeIcon.Redo, confirming ? "Click again to confirm" : "Relaunch now", button, Theme.Primary)) {
            if (confirming) {
                _restartAskedAt = DateTime.MinValue;
                _launchError = string.Empty;

                if (!_quickLogin.Engine.RestartClient(_quickLogin.Registry.MostRecentCharacter(), out var error, settings.LaunchPath, settings.LaunchArgs)) {
                    _launchError = error;
                }
            } else {
                _restartAskedAt = DateTime.UtcNow;
            }
        }

        ImGui.SameLine();

        var xlConfirming = (DateTime.UtcNow - _launcherRestartAskedAt).TotalSeconds < 3;

        if (Widgets.IconButton("restartxl", FontAwesomeIcon.Terminal, xlConfirming ? "Click again to confirm" : "Quick restart (/xlrestart)", button, Theme.Primary)) {
            if (xlConfirming) {
                _launcherRestartAskedAt = DateTime.MinValue;
                _launchError = string.Empty;

                if (!Svc.Commands.ProcessCommand("/xlrestart")) {
                    _launchError = "Your version of Dalamud doesn't have the /xlrestart command.";
                }
            } else {
                _launcherRestartAskedAt = DateTime.UtcNow;
            }
        }

        if (ImGui.IsItemHovered()) {
            ImGui.SetTooltip("Uses XIVLauncher's /xlrestart command, which restarts the game without asking you to log in again, if possible.");
        }

        ImGui.Spacing();

        var path = (settings.LaunchPath).Trim().Trim('"');
        var status = !string.IsNullOrEmpty(_launchError) ? _launchError : path.Length == 0 ? "No launcher path set." : !File.Exists(path) ? "There's no file at that path." : "Ready.";
        var isReady = string.IsNullOrEmpty(_launchError) && status == "Ready.";

        ImGui.AlignTextToFramePadding();
        ImGui.TextColored(Theme.Muted, "Status:");
        ImGui.SameLine();
        ImGui.TextColored(isReady ? Theme.Good : new Vector4(1f, 0.35f, 0.35f, 1f), status);
        ImGui.Spacing();

        ImGui.TextUnformatted("Launcher Path:");
        var launchPath = settings.LaunchPath;
        bool pathChanged;

        using (Widgets.Roomy()) {
            ImGui.SetNextItemWidth(-1f);
            pathChanged = ImGui.InputTextWithHint("##AutoRelaunchPath", "example: C:\\Users\\you\\AppData\\Local\\XIVLauncher\\current\\XIVLauncher.exe", ref launchPath, 260);
        }

        if (pathChanged) {
            settings.LaunchPath = launchPath;
            _launchError = string.Empty;
            Save();
        }

        ImGui.Spacing();
        ImGui.TextUnformatted("Launcher Arguments:");
        var launchArgs = settings.LaunchArgs;
        bool argsChanged;

        using (Widgets.Roomy()) {
            ImGui.SetNextItemWidth(-1f);
            argsChanged = ImGui.InputTextWithHint("##AutoRelaunchArgs", "example: --roamingPath=\"%appdata%\\XIVLauncher\" --account=name-False-False", ref launchArgs, 512);
        }

        if (argsChanged) {
            settings.LaunchArgs = launchArgs;
            Save();
        }

        ImGui.Dummy(new Vector2(0f, Widgets.SectionGap));

        Guide.MarkSince("relaunch.launcher", restartStart, restartWidth);
    }
}
