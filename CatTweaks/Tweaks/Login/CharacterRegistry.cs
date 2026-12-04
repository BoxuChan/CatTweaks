using System;
using System.Collections.Generic;
using System.Linq;

using ECommons.DalamudServices;

using CatTweaks.Helpers;

namespace CatTweaks.Tweaks.Login;

internal sealed class CharacterRegistry {
    private readonly QuickLoginSettings _settings;
    private readonly Action _save;

    internal int AddedCount;
    internal int UpdatedCount;
    internal int RemovedCount;

    internal CharacterRegistry(QuickLoginSettings settings, Action save) {
        _settings = settings;
        _save = save;
    }

    internal IReadOnlyList<CharRef> Known => _settings.Known;

    internal List<CharRef> AllKnownCharacters() {
        _ = _settings.Active;
        return _settings.Accounts.SelectMany(account => account.Known).ToList();
    }

    internal CharRef? MostRecentCharacter() => AllKnownCharacters().Where(knownCharacter => knownCharacter.LastLogin.HasValue).MaxBy(knownCharacter => knownCharacter.LastLogin) ?? _settings.LastCharacter;

    internal void ResetCounters() {
        AddedCount = 0;
        UpdatedCount = 0;
        RemovedCount = 0;
    }

    private static IEnumerable<CharRef> AllCharactersOf(AccountData account) => account.Known.Concat(account.PinnedCustom).Concat(account.PinnedByRegion.Values.SelectMany(list => list)).Concat(account.Groups.SelectMany(charGroup => charGroup.Members));

    private AccountData? _sessionAccount;
    private AccountData? SessionAccount() => _sessionAccount != null && _settings.Accounts.Contains(_sessionAccount) ? _sessionAccount : null;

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
        var account = locked;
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

        changed |= ActivateAccount(account);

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
            changed |= ActivateAccount(owner);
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
        if (coveredWorlds.Count == 0) {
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

        RemovedCount += gone.Count;
        _save();

        return gone.Count;
    }

    internal List<CharRef> PinnedFor(LoginRegion region) {
        if (!_settings.PinnedByRegion.TryGetValue(region, out var list)) {
            list = new List<CharRef>();
            _settings.PinnedByRegion[region] = list;
        }

        return list;
    }

    internal bool IsPinned(CharRef chara) => _settings.PinnedCustom.Any(pinned => pinned.Same(chara));

    internal void TogglePin(CharRef chara) {
        var region = WorldInfo.GetDataCenter(chara.HomeWorld).Region;

        if (IsPinned(chara)) {
            _settings.PinnedCustom.RemoveAll(pinned => pinned.Same(chara));

            foreach (var charGroup in _settings.Groups) {
                charGroup.Members.RemoveAll(member => member.Same(chara));
            }

            foreach (var list in _settings.PinnedByRegion.Values) {
                list.RemoveAll(pinned => pinned.Same(chara));
            }
        } else {
            _settings.PinnedCustom.Add(chara);
            PinnedFor(region).Add(chara);
        }

        _save();
    }
}
