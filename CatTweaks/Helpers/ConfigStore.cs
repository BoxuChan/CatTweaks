using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;

using ECommons.DalamudServices;

using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

using CatTweaks.Tweaks.Login;

namespace CatTweaks.Helpers;

internal static class ConfigStore {
    private static readonly JsonSerializerSettings JsonOptions = new() { Formatting = Formatting.Indented, ObjectCreationHandling = ObjectCreationHandling.Replace };

    private static readonly Dictionary<string, string> SavedFiles = new();
    private static readonly Dictionary<string, string> SavedAccounts = new();

    private static JObject _lastConfig = new();
    private static string _launcherKey = string.Empty;

    private static string AccountsFolder => Path.Combine(Svc.PluginInterface.GetPluginConfigDirectory(), "accounts");

    private class ClientState {
        public CharRef? LastCharacter { get; set; }
        public DateTime? RelaunchAt { get; set; }
        public CharRef? RelaunchChar { get; set; }
    }

    internal static Config Load(Config? oldConfig) {
        var config = oldConfig ?? new Config();
        config.Sanitize();

        try {
            _lastConfig = JObject.FromObject(config);

            var user = CharacterRegistry.ReadLauncherUser().ToLowerInvariant();
            _launcherKey = user.Length == 0 ? string.Empty : Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(user)))[..16];

            var configFile = Svc.PluginInterface.ConfigFile;
            if (!Directory.Exists(AccountsFolder) && configFile.Exists) {
                File.Copy(configFile.FullName, configFile.FullName + ".pre-split.bak", true);
            }

            var oldAccounts = config.QuickLogin.Accounts;
            config.QuickLogin.Accounts = new List<AccountData>();
            Refresh(config.QuickLogin);

            var order = Parse<List<string>>(Read(Path.Combine(AccountsFolder, "order.json"))) ?? new List<string>();
            config.QuickLogin.Accounts = config.QuickLogin.Accounts.Count == 0 ? oldAccounts : config.QuickLogin.Accounts.OrderBy(account => order.IndexOf(account.Id)).ToList();

            var mine = config.QuickLogin.Accounts.FirstOrDefault(account => _launcherKey.Length > 0 && account.LauncherKey == _launcherKey);
            var state = mine == null ? null : Parse<ClientState>(Read(Path.Combine(AccountsFolder, mine.Id, "client.json")));

            if (state != null) {
                config.QuickLogin.LastCharacter = state.LastCharacter;
                config.AutoLogin.RelaunchAt = state.RelaunchAt;
                config.AutoLogin.RelaunchChar = state.RelaunchChar;
            }

            config.Sanitize();
            Save(config);
        } catch (Exception e) {
            Svc.Log.Warning(e, "[Cat Tweaks] Couldn't load the configs.");
        }

        return config;
    }

    internal static void Save(Config config) {
        try {
            Refresh(config.QuickLogin);

            var accounts = config.QuickLogin.Accounts;

            foreach (var account in accounts) {
                Write(Path.Combine(AccountsFolder, account.Id, "characters.json"), account, SavedAccounts);
            }

            foreach (var path in SavedAccounts.Keys.ToList()) {
                if (accounts.All(account => path != Path.Combine(AccountsFolder, account.Id, "characters.json"))) {
                    File.Delete(path);
                    SavedAccounts.Remove(path);
                }
            }

            Write(Path.Combine(AccountsFolder, "order.json"), accounts.Select(account => account.Id), SavedFiles);

            var current = JObject.FromObject(config);
            var onDisk = Svc.PluginInterface.GetPluginConfig() as Config;
            var merged = current;

            if (onDisk != null) {
                merged = JObject.FromObject(onDisk);
                Merge(_lastConfig, current, merged);
            }

            var mainConfig = merged.ToObject<Config>()!;
            mainConfig.QuickLogin.Accounts = new List<AccountData>();

            var mine = accounts.FirstOrDefault(account => _launcherKey.Length > 0 && account.LauncherKey == _launcherKey);

            if (mine != null) {
                var state = new ClientState { LastCharacter = config.QuickLogin.LastCharacter, RelaunchAt = config.AutoLogin.RelaunchAt, RelaunchChar = config.AutoLogin.RelaunchChar };
                Write(Path.Combine(AccountsFolder, mine.Id, "client.json"), state, SavedFiles);

                mainConfig.QuickLogin.LastCharacter = null;
                mainConfig.AutoLogin.RelaunchAt = null;
                mainConfig.AutoLogin.RelaunchChar = null;
            }

            Svc.PluginInterface.SavePluginConfig(mainConfig);
            _lastConfig = current;
        } catch (Exception e) {
            Svc.Log.Warning(e, "[Cat Tweaks] Couldn't save the configs.");
        }
    }

    private static void Merge(JObject last, JObject current, JObject onDisk) {
        foreach (var setting in current.Properties()) {
            var name = setting.Name;
            var isSection = name is "QuickLogin" or "AutoLogin" or "HotbarSwap" or "FCBuffs" or "CurrentWorlds";

            if (isSection && last[name] is JObject lastSection && setting.Value is JObject section && onDisk[name] is JObject diskSection) {
                Merge(lastSection, section, diskSection);
            } else if (!JToken.DeepEquals(last[name], setting.Value)) {
                onDisk[name] = setting.Value.DeepClone();
            }
        }
    }

    internal static void Refresh(QuickLoginSettings settings) {
        if (!Directory.Exists(AccountsFolder)) {
            return;
        }

        var accounts = settings.Accounts.ToList();

        foreach (var folder in Directory.GetDirectories(AccountsFolder)) {
            var path = Path.Combine(folder, "characters.json");
            var text = Read(path);
            var saved = Parse<AccountData>(text);

            if (text == null || saved == null) {
                continue;
            }

            var current = accounts.FirstOrDefault(account => account.Id == saved.Id);

            if (!SavedAccounts.TryGetValue(path, out var lastText)) {
                if (current == null) {
                    accounts.Add(saved);

                    SavedAccounts[path] = text;
                }
            } else if (current != null && text != lastText && JsonConvert.SerializeObject(current, JsonOptions) == lastText) {
                current.LauncherKey = saved.LauncherKey;
                current.Name = saved.Name;
                current.LauncherUser = saved.LauncherUser;
                current.Known = saved.Known;
                current.PinnedByRegion = saved.PinnedByRegion;
                current.PinnedCustom = saved.PinnedCustom;
                current.Groups = saved.Groups;

                SavedAccounts[path] = text;
            }
        }

        foreach (var path in SavedAccounts.Keys.Where(path => !File.Exists(path)).ToList()) {
            accounts.RemoveAll(account => path == Path.Combine(AccountsFolder, account.Id, "characters.json"));
            SavedAccounts.Remove(path);
        }

        settings.Accounts = accounts;
    }

    private static string? Read(string path) {
        try {
            return File.Exists(path) ? File.ReadAllText(path) : null;
        } catch {
            return null;
        }
    }

    private static T? Parse<T>(string? text) where T : class {
        try {
            return text == null ? null : JsonConvert.DeserializeObject<T>(text, JsonOptions);
        } catch {
            return null;
        }
    }

    private static void Write(string path, object data, Dictionary<string, string> savedTexts) {
        var text = JsonConvert.SerializeObject(data, JsonOptions);

        if (savedTexts.TryGetValue(path, out var lastText) && lastText == text) {
            return;
        }

        Directory.CreateDirectory(Path.GetDirectoryName(path)!);

        var tempPath = $"{path}.{Environment.ProcessId}.tmp";
        File.WriteAllText(tempPath, text);
        File.Move(tempPath, path, true);
        savedTexts[path] = text;
    }
}
