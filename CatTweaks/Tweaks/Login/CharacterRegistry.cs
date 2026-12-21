using System;
using System.Collections.Generic;
using System.Linq;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

using ECommons.DalamudServices;

using CatTweaks.Helpers;

namespace CatTweaks.Tweaks.Login;

internal sealed class CharacterRegistry {
    private readonly QuickLoginSettings _settings;
    private readonly Action _save;

    internal int AddedCount;
    internal int UpdatedCount;

    internal CharacterRegistry(QuickLoginSettings settings, Action save) {
        _settings = settings;
        _save = save;
    }

    internal IReadOnlyList<CharRef> Known => _settings.Viewed.Known;

    internal List<CharRef> AllKnownCharacters() {
        _ = _settings.Active;
        return _settings.Accounts.SelectMany(account => account.Known).ToList();
    }

    internal CharRef? MostRecentCharacter() => AllKnownCharacters().Where(knownCharacter => knownCharacter.LastLogin.HasValue).MaxBy(knownCharacter => knownCharacter.LastLogin) ?? _settings.LastCharacter;

    internal void ResetCounters() {
        AddedCount = 0;
        UpdatedCount = 0;
    }

    private static IEnumerable<CharRef> AllCharactersOf(AccountData account) => account.Known.Concat(account.PinnedCustom).Concat(account.PinnedByRegion.Values.SelectMany(list => list)).Concat(account.Groups.SelectMany(charGroup => charGroup.Members));

    private AccountData? _sessionAccount;
    private AccountData? SessionAccount() => _sessionAccount != null && _settings.Accounts.Contains(_sessionAccount) ? _sessionAccount : null;
    private string? _launcherKey;
    private string? _launcherUser;
    internal string LauncherKey => _launcherKey ??= ReadLauncherKey();
    internal string LauncherUser => _launcherUser ??= ReadLauncherUser();

    internal static string ReadLauncherUser() {
        var saved = Environment.GetEnvironmentVariable("CatTweaks_Username");

        if (!string.IsNullOrEmpty(saved)) {
            return saved;
        }

        try {
            var launcherFolder = Svc.PluginInterface.ConfigDirectory.Parent?.Parent;
            var path = Path.Combine(launcherFolder!.FullName, "launcherConfigV3.json");

            using var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
            using var json = JsonDocument.Parse(file);

            var id = json.RootElement.GetProperty("CurrentAccountId").GetString()?.Trim();
            if (string.IsNullOrEmpty(id)) {
                return string.Empty;
            }

            var parts = id.Split('-');
            if (parts.Length > 2) {
                id = string.Join('-', parts[..^2]);
            }

            Environment.SetEnvironmentVariable("CatTweaks_Username", id);
            return id;
        } catch {
            return string.Empty;
        }
    }

    private string ReadLauncherKey() {
        var id = LauncherUser.ToLowerInvariant();
        return id.Length == 0 ? string.Empty : Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(id)))[..16];
    }

    internal AccountData? AccountForLauncher(IReadOnlyList<CharRef>? lobby = null) {
        if (LauncherKey.Length == 0 || lobby?.Count == 0) {
            return null;
        }

        var account = _settings.Accounts.FirstOrDefault(other => other.LauncherKey == LauncherKey);
        if (account == null) {
            if (lobby == null && _settings.Accounts.All(other => other.LauncherKey.Length == 0)) {
                return null;
            }

            var match = lobby == null ? null : FindMatchingAccount(lobby);
            var active = _settings.Active;

            if (match != null && match.LauncherKey.Length == 0) {
                account = match;
            } else if (active.Known.Count == 0 && active.LauncherKey.Length == 0) {
                account = active;
            } else {
                account = _settings.CreateAccount();
            }

            account.LauncherKey = LauncherKey;
            _save();
        }

        if (account.LauncherUser != LauncherUser) {
            account.LauncherUser = LauncherUser;
            _save();
        }

        if (lobby == null && ActivateAccount(account)) {
            _save();
        }

        _sessionAccount = account;
        return account;
    }

    private AccountData? FindMatchingAccount(IReadOnlyList<CharRef> seen) {
        AccountData? best = null;
        var bestScore = 0;

        foreach (var account in _settings.Accounts) {
            var score = seen.Count(seenCharacter => account.Known.Any(knownCharacter => knownCharacter.Same(seenCharacter) || (knownCharacter.Name == seenCharacter.Name && knownCharacter.HomeWorld == seenCharacter.HomeWorld)));

            if (score > bestScore) {
                best = account;
                bestScore = score;
            }
        }

        return best;
    }

    private bool ActivateAccount(AccountData account) {
        if (_settings.idActiveAccount == account.Id) {
            return false;
        }

        _settings.idActiveAccount = account.Id;
        return true;
    }

    internal AccountData? MergeLobbyList(IReadOnlyList<CharRef> seen, AccountData? locked) {
        var account = AccountForLauncher(seen) ?? locked;
        var changed = false;

        if (account == null) {
            if (seen.Count == 0) {
                return null;
            }

            account = FindMatchingAccount(seen) ?? SessionAccount();

            if (account == null) {
                var active = _settings.Active;

                if (active.Known.Count == 0) {
                    account = active;
                } else {
                    account = _settings.CreateAccount();
                    changed = true;
                }
            }
        }

        foreach (var lobbyChar in seen) {
            if (lobbyChar.ContentId != 0 && !string.IsNullOrWhiteSpace(lobbyChar.Name) && lobbyChar.HomeWorld != 0) {
                changed |= AddOrUpdate(account, lobbyChar, true);
            }
        }

        if (changed) {
            _save();
        }

        _sessionAccount = account;
        return account;
    }

    internal void SyncCurrentCharacter(CharRef current, bool force = false) {
        if (current.ContentId == 0) {
            return;
        }

        var owner = _settings.Accounts.FirstOrDefault(account => account.Known.Any(knownCharacter => knownCharacter.Same(current)));
        var changed = false;

        if (owner == null) {
            if (_settings.Accounts.Count > 1 && !force) {
                return;
            }

            owner = SessionAccount() ?? _settings.Active;
            changed |= AddOrUpdate(owner, current, true);
        } else {
            changed |= AddOrUpdate(owner, current, false);
        }

        _sessionAccount = owner;

        if (changed) {
            _save();
        }
    }

    internal void MarkLoggedIn(CharRef chara) {
        foreach (var account in _settings.Accounts) {
            var known = account.Known.FirstOrDefault(knownCharacter => knownCharacter.Same(chara));

            if (known != null) {
                known.LastLogin = DateTime.Now;
                _save();

                return;
            }
        }
    }

    private bool AddOrUpdate(AccountData account, CharRef incoming, bool add) {
        var known = account.Known.FirstOrDefault(knownCharacter => knownCharacter.Same(incoming));

        if (known == null) {
            if (!add) {
                return false;
            }

            account.Known.Add(new CharRef { ContentId = incoming.ContentId, Name = incoming.Name, HomeWorld = incoming.HomeWorld });
            AddedCount++;

            return true;
        }

        if (known.Name == incoming.Name && known.HomeWorld == incoming.HomeWorld) {
            if (known.ContentId == incoming.ContentId) {
                return false;
            }

            foreach (var chara in AllCharactersOf(account).Where(character => character.Same(incoming)).ToList()) {
                chara.ContentId = incoming.ContentId;
            }

            if (_settings.LastCharacter != null && _settings.LastCharacter.Same(incoming)) {
                _settings.LastCharacter.ContentId = incoming.ContentId;
            }

            return true;
        }

        var worldChanged = false;

        foreach (var chara in AllCharactersOf(account)) {
            if (!chara.Same(incoming)) {
                continue;
            }

            worldChanged |= chara.HomeWorld != incoming.HomeWorld;
            chara.ContentId = incoming.ContentId;
            chara.Name = incoming.Name;
            chara.HomeWorld = incoming.HomeWorld;
        }

        var last = _settings.LastCharacter;

        if (last != null && last.Same(incoming)) {
            last.ContentId = incoming.ContentId;
            last.Name = incoming.Name;
            last.HomeWorld = incoming.HomeWorld;
        }

        if (worldChanged) {
            FillMissingRegions(account);
        }

        UpdatedCount++;
        return true;
    }

    private static void FillMissingRegions(AccountData account) {
        foreach (var pair in account.PinnedByRegion.ToList()) {
            foreach (var chara in pair.Value.ToList()) {
                var region = WorldInfo.GetDataCenter(chara.HomeWorld).Region;

                if (region == LoginRegion.Unknown || region == pair.Key) {
                    continue;
                }

                pair.Value.Remove(chara);

                if (!account.PinnedByRegion.TryGetValue(region, out var list)) {
                    list = new List<CharRef>();
                    account.PinnedByRegion[region] = list;
                }

                list.Add(chara);
            }
        }
    }

    internal int RemoveMissingCharacters(AccountData account, ISet<ulong> idsSeen, ISet<ushort> coveredWorlds) {
        if (coveredWorlds.Count == 0 || !account.Known.Any(known => idsSeen.Contains(known.ContentId))) {
            return 0;
        }

        var gone = account.Known.Where(knownCharacter => coveredWorlds.Contains(knownCharacter.HomeWorld) && !(knownCharacter.ContentId != 0 && idsSeen.Contains(knownCharacter.ContentId))).ToList();

        if (gone.Count == 0) {
            return 0;
        }

        var idsGone = gone.Where(character => character.ContentId != 0).Select(character => character.ContentId).ToHashSet();
        bool IsGone(CharRef chara) => (chara.ContentId != 0 && idsGone.Contains(chara.ContentId)) || gone.Any(goneCharacter => goneCharacter.ContentId == 0 && goneCharacter.Same(chara));

        account.Known.RemoveAll(IsGone);
        account.PinnedCustom.RemoveAll(IsGone);

        foreach (var list in account.PinnedByRegion.Values) {
            list.RemoveAll(IsGone);
        }

        foreach (var charGroup in account.Groups) {
            charGroup.Members.RemoveAll(IsGone);
        }

        if (_settings.LastCharacter != null && IsGone(_settings.LastCharacter)) {
            _settings.LastCharacter = null;
        }

        _save();

        return gone.Count;
    }

    internal List<CharRef> PinnedFor(LoginRegion region, AccountData? account = null) {
        var byRegion = (account ?? _settings.Active).PinnedByRegion;

        if (!byRegion.TryGetValue(region, out var list)) {
            list = new List<CharRef>();
            byRegion[region] = list;
        }

        return list;
    }

    internal bool IsPinned(CharRef chara) => _settings.Viewed.PinnedCustom.Any(pinned => pinned.Same(chara));

    internal void TogglePin(CharRef chara) {
        var account = _settings.Viewed;
        var region = WorldInfo.GetDataCenter(chara.HomeWorld).Region;

        if (IsPinned(chara)) {
            account.PinnedCustom.RemoveAll(pinned => pinned.Same(chara));

            foreach (var charGroup in account.Groups) {
                charGroup.Members.RemoveAll(member => member.Same(chara));
            }

            foreach (var list in account.PinnedByRegion.Values) {
                list.RemoveAll(pinned => pinned.Same(chara));
            }
        } else {
            account.PinnedCustom.Add(chara);
            PinnedFor(region, account).Add(chara);
        }

        _save();
    }
}
