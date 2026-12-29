using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.IO;
using System.Linq;
using System.Threading.Tasks;

using Dalamud.Game.Command;
using Dalamud.Interface.Windowing;
using Dalamud.Plugin;
using Dalamud.Plugin.Services;

using ECommons;

using CatTweaks.Helpers;
using CatTweaks.Tweaks;
using CatTweaks.Tweaks.Login;
using CatTweaks.UI;

namespace CatTweaks;

[SuppressMessage("ReSharper", "UnusedType.Global")]
public class CatTweaks : IDalamudPlugin {
    private static readonly string[] Commands = { "/cattweaks", "/cat", "/ct", "/ctweaks" };

    private readonly Config _config;
    private readonly IDalamudPluginInterface _pluginInterface;
    private readonly ICommandManager _commandManager;
    private readonly IChatGui _chatGui;
    private readonly IClientState _clientState;
    private readonly IPlayerState _playerState;

    private readonly List<Tweak> _tweaks = new();
    private readonly QuickLoginTweak _quickLogin;
    private readonly AutoLoginTweak _autoLogin;
    private readonly AutoRelaunchTweak _autoRelaunch;
    private readonly Menu _mainWindow;
    private readonly WindowSystem _windowSystem = new("CatTweaks");

    private SupporterInfo? _supporter;

    public CatTweaks(IDalamudPluginInterface pluginInterface, ICommandManager cmdManager, IChatGui chatGui, ITextureProvider textureProvider, IClientState clientState, IPlayerState playerState) {
        ECommonsMain.Init(pluginInterface, this);

        _pluginInterface = pluginInterface;
        _commandManager = cmdManager;
        _chatGui = chatGui;
        _clientState = clientState;
        _playerState = playerState;

        _config = ConfigStore.Load(_pluginInterface.GetPluginConfig() as Config);

        try {
            var configFile = _pluginInterface.ConfigFile;

            if (_config.Version < 2 && configFile.Exists) {
                var backup = configFile.FullName + ".pre-1.6.0.0.bak";
                if (!File.Exists(backup)) {
                    configFile.CopyTo(backup);
                }
            }

            _config.Sanitize();

            if (_config.Version < 3) {
                _config.Version = 3;
                _config.QuickLogin.SeenNew = false;
                _config.QuickLogin.SeenAccountPicker = false;
                _config.AutoLogin.SeenNew = false;
                _config.FCBuffs.SeenNew = false;
                ConfigStore.Save(_config);
            }

            if (_config.Version < 5) {
                _config.Version = 5;
                _config.FCBuffs.SeenNew = false;
                ConfigStore.Save(_config);
            }
        } catch { }

        _quickLogin = new QuickLoginTweak(_config, SaveConfig, _windowSystem, GetCurrentCharacter);
        _tweaks.Add(_quickLogin);

        _autoLogin = new AutoLoginTweak(_config, SaveConfig, _quickLogin);
        _tweaks.Add(_autoLogin);

        _autoRelaunch = new AutoRelaunchTweak(_config, SaveConfig, _quickLogin, _autoLogin);
        _tweaks.Add(_autoRelaunch);

        _tweaks.Add(new AbilityFixTweak(_config, SaveConfig));
        _tweaks.Add(new FCBuffsTweak(_config, SaveConfig));
        _tweaks.Add(new LightManagerTweak(_config, SaveConfig));

        _ = CheckSupporterAsync();

        _mainWindow = new Menu(_config, _tweaks, SaveConfig, _pluginInterface, textureProvider, () => _supporter);
        _quickLogin.OpenSettings = () => _mainWindow.OpenPage(_quickLogin.Id);
        _windowSystem.AddWindow(_mainWindow);
        _windowSystem.AddWindow(new GuideOverlay());
        _windowSystem.AddWindow(new ToastOverlay(_config, SaveConfig));

        _pluginInterface.UiBuilder.Draw += _windowSystem.Draw;
        _pluginInterface.UiBuilder.OpenConfigUi += OpenConfigUi;
        _pluginInterface.UiBuilder.OpenMainUi += OpenConfigUi;

        _clientState.Login += OnLogin;
        _clientState.Logout += OnLogout;

        foreach (var command in Commands) {
            _commandManager.AddHandler(command, new CommandInfo(OnCommand) {
                HelpMessage = $"{command} [on/off/user]"
            });
        }
    }

    public void Dispose() {
        Guide.Stop();

        _pluginInterface.UiBuilder.Draw -= _windowSystem.Draw;
        _pluginInterface.UiBuilder.OpenConfigUi -= OpenConfigUi;
        _pluginInterface.UiBuilder.OpenMainUi -= OpenConfigUi;

        _windowSystem.RemoveAllWindows();
        _mainWindow.Dispose();

        _clientState.Login -= OnLogin;
        _clientState.Logout -= OnLogout;

        foreach (var tweak in _tweaks) {
            tweak.Dispose();
        }

        foreach (var command in Commands) {
            _commandManager.RemoveHandler(command);
        }

        ECommonsMain.Dispose();

        GC.SuppressFinalize(this);
    }

    private void SaveConfig() => ConfigStore.Save(_config);

    private void OpenConfigUi() => _mainWindow.IsOpen = true;

    private string GetIdUser() => Supporter.HashID(_playerState.ContentId);

    private void OnLogin() {
        _quickLogin.OnLogin();
        _ = CheckSupporterAsync();
    }

    private void OnLogout(int type, int code) => _quickLogin.OnLogout(type, code);

    private CharRef? GetCurrentCharacter() {
        try {
            if (!_playerState.IsLoaded) {
                return null;
            }

            var name = _playerState.CharacterName;
            var world = (ushort)_playerState.HomeWorld.RowId;

            return string.IsNullOrWhiteSpace(name) || world == 0 ? null : new CharRef { ContentId = _playerState.ContentId, Name = name, HomeWorld = world };
        } catch {
            return null;
        }
    }

    private async Task CheckSupporterAsync() {
        try {
            var idUser = GetIdUser();

            for (var i = 0; i < 10 && idUser == Supporter.noID; i++) {
                await Task.Delay(500).ConfigureAwait(false);
                idUser = GetIdUser();
            }

            if (idUser == Supporter.noID) {
                return;
            }

            _supporter = await Supporter.CheckUser(idUser).ConfigureAwait(false);
        } catch { }
    }

    private void OnCommand(string cmd, string args) {
        switch (args.Trim().ToLowerInvariant()) {
            case "on":
            case "start":
            case "enable":
                SetPluginState(true);
                break;

            case "off":
            case "stop":
            case "disable":
                SetPluginState(false);
                break;

            case "restock":
                _tweaks.OfType<FCBuffsTweak>().FirstOrDefault()?.RestockNow();
                break;

            case "user":
            case "userid":
            case "id":
                _chatGui.Print($"[Cat Tweaks] Your User ID is: {GetIdUser()}");
                _chatGui.Print("[Cat Tweaks] Copy this and send it to @Boxu when reporting a bug!");
                break;

            default:
                _mainWindow.IsOpen = !_mainWindow.IsOpen;
                break;
        }
    }

    private void SetPluginState(bool enabled) {
        _config.IsEnabled = enabled;
        SaveConfig();

        _chatGui.Print($"[Cat Tweaks] {(enabled ? "Enabled" : "Disabled")}.");
    }
}
