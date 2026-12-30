using System;
using System.Numerics;
using System.Collections.Generic;
using System.Linq;

using Dalamud.Configuration;

using Newtonsoft.Json;

using CatTweaks.Helpers;
using CatTweaks.Tweaks.Login;

namespace CatTweaks;

public class AccountData {
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public string LauncherKey { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public string LauncherUser { get; set; } = string.Empty;
    public List<CharRef> Known { get; set; } = new();
    public Dictionary<LoginRegion, List<CharRef>> PinnedByRegion { get; set; } = new();
    public List<CharRef> PinnedCustom { get; set; } = new();
    public List<CharGroup> Groups { get; set; } = new();
}

public class QuickLoginSettings {
    public bool Enabled { get; set; } = false;
    public bool FirstTimeDone { get; set; } = false;
    public bool GroupByDC { get; set; } = true;
    public bool OrderByServer { get; set; } = true;
    public bool SortByLogin { get; set; } = false;
    public bool OverlayMovable { get; set; } = true;
    public bool OverlayHasPos { get; set; } = false;
    public float OverlayX { get; set; } = 0f;
    public float OverlayY { get; set; } = 0f;
    public bool UseDropdown { get; set; } = false;
    public LoginLayout Layout { get; set; } = LoginLayout.ByRegion;
    public List<AccountData> Accounts { get; set; } = new();
    public string idActiveAccount { get; set; } = string.Empty;

    [JsonIgnore] public List<CharRef> Known => Active.Known;
    [JsonIgnore] public Dictionary<LoginRegion, List<CharRef>> PinnedByRegion => Active.PinnedByRegion;
    [JsonIgnore] public List<CharRef> PinnedCustom => Active.PinnedCustom;
    [JsonIgnore] public List<CharGroup> Groups => Active.Groups;

    [JsonIgnore] public string idViewedAccount { get; set; } = string.Empty;
    [JsonIgnore] public AccountData Viewed => Accounts.FirstOrDefault(candidate => candidate.Id == idViewedAccount) ?? Active;

    [JsonIgnore]
    public AccountData Active {
        get {
            var account = Accounts.FirstOrDefault(candidate => candidate.Id == idActiveAccount);

            if (account != null) {
                return account;
            }

            account = Accounts.FirstOrDefault() ?? CreateAccount();
            idActiveAccount = account.Id;
            return account;
        }
    }

    public AccountData CreateAccount() {
        var account = new AccountData();
        Accounts.Add(account);
        idActiveAccount = account.Id;
        return account;
    }

    public string AccountLabel(AccountData account) {
        var count = account.Known.Count;
        var characters = $"{count} character{(count == 1 ? "" : "s")}";

        if (account.LauncherKey.Length == 0) {
            return $"Account 0: Unbound Account ({characters})";
        }

        var number = Accounts.Where(other => other.LauncherKey.Length > 0).ToList().IndexOf(account) + 1;
        var name = account.Name;

        if (string.IsNullOrEmpty(name) && account.LauncherUser.Length > 0) {
            name = account.LauncherUser;
        } else if (string.IsNullOrEmpty(name)) {
            name = count == 0 ? "No characters yet" : string.Join(", ", account.Known.Take(2).Select(known => known.Name));
        }

        return $"Account {number}: {name} ({characters})";
    }

    public int ServiceAccountIndex { get; set; } = -1;
    public List<string> ServiceAccountNames { get; set; } = new();
    public bool KillOnMaintenance { get; set; } = false;
    public int VisitBehaviour { get; set; } = 0;
    public Dictionary<ulong, ushort> CurrentWorlds { get; set; } = new();
    public bool DisconnectRecovery { get; set; } = true;
    public int MaxRecoveryAttempts { get; set; } = 5;
    public int RecoveryDelaySeconds { get; set; } = 5;
    public int RecoveredCount { get; set; } = 0;
    public int AuthErrorCount { get; set; } = 0;
    public CharRef? LastCharacter { get; set; }
    public bool RestartOnAuthError { get; set; } = false;
    public string LaunchPath { get; set; } = string.Empty;
    public string LaunchArgs { get; set; } = string.Empty;
    public bool LaunchDetected { get; set; } = false;
    public bool SeenNew { get; set; } = false;
    public bool SeenAccountPicker { get; set; } = false;
    public double WorldWait { get; set; } = 0;
    public double OpenWorldWait { get; set; } = 0;
    public double ReturnOpenWait { get; set; } = 0;
}

public class AutoLoginSettings {
    public bool Enabled { get; set; } = false;
    public CharRef? Character { get; set; }
    public bool LoginAfterRelaunch { get; set; } = true;
    public DateTime? RelaunchAt { get; set; }
    public CharRef? RelaunchChar { get; set; }
    public int VisitBehaviour { get; set; } = 1;
    public bool SeenNew { get; set; } = false;
}

[Serializable]
public class HotbarSwapRecord {
    public uint IdClassJob { get; set; }
    public uint IdHotbar { get; set; }
    public uint IdSlot { get; set; }
    public uint IdOriginal { get; set; }
    public uint IdReplacement { get; set; }
}

public class HotbarSwapSettings {
    public bool Enabled { get; set; } = false;
    public bool IncludeCrossHotbars { get; set; } = true;
    public List<HotbarSwapRecord> Swaps { get; set; } = new();
    public bool SwapAll { get; set; } = false;
    public List<string> SimpleOff { get; set; } = new();
}

public class RestockEntry {
    public uint Id { get; set; }
    public int MinStock { get; set; } = 1;
    public int Amount { get; set; } = 1;
}

public class FCBuffsSettings {
    public bool Enabled { get; set; } = false;
    public bool AutoLoad { get; set; } = false;
    public bool Reapply { get; set; } = false;
    public List<uint> ReapplyActions { get; set; } = new();
    public bool Restock { get; set; } = false;
    public List<RestockEntry> RestockActions { get; set; } = new();
    public bool RestockConfirmed { get; set; } = false;
    public bool RestockAutomatically { get; set; } = false;
    public bool RestockToast { get; set; } = false;
    public int RestockRemindMinutes { get; set; } = 5;
    public bool SeenNew { get; set; } = false;
    public bool CustomColors { get; set; } = false;
    public float Hue { get; set; } = 145f;
    public Vector3 TextColor { get; set; } = new(0.788f, 1f, 0.894f);
    public Vector3 GlowColor { get; set; } = new(0.039f, 0.373f, 0.141f);
}

public class Config : IPluginConfiguration {
    public int Version { get; set; } = 1;
    public bool IsEnabled { get; set; } = true;
    public bool HideBadge { get; set; } = false;
    public bool SeenRequirements { get; set; } = false;
    public bool ToastMovable { get; set; } = false;
    public bool ToastHasPos { get; set; } = false;
    public float ToastX { get; set; } = 0f;
    public float ToastY { get; set; } = 0f;
    public QuickLoginSettings QuickLogin { get; set; } = new();
    public AutoLoginSettings AutoLogin { get; set; } = new();
    public HotbarSwapSettings HotbarSwap { get; set; } = new();
    public FCBuffsSettings FCBuffs { get; set; } = new();

    internal void Sanitize() {
        QuickLogin ??= new QuickLoginSettings();
        AutoLogin ??= new AutoLoginSettings();
        HotbarSwap ??= new HotbarSwapSettings();
        FCBuffs ??= new FCBuffsSettings();

        QuickLogin.Accounts ??= new List<AccountData>();
        QuickLogin.Accounts.RemoveAll(account => account == null);
        QuickLogin.ServiceAccountNames ??= new List<string>();
        QuickLogin.CurrentWorlds ??= new Dictionary<ulong, ushort>();
        QuickLogin.WorldWait = QuickLogin.WorldWait is >= 200 and <= 1500 ? QuickLogin.WorldWait : 0;
        QuickLogin.OpenWorldWait = QuickLogin.OpenWorldWait is >= 150 and <= 1000 ? QuickLogin.OpenWorldWait : 0;
        QuickLogin.ReturnOpenWait = QuickLogin.ReturnOpenWait is >= 200 and <= 1200 ? QuickLogin.ReturnOpenWait : 0;

        foreach (var key in QuickLogin.CurrentWorlds.Where(entry => entry.Key == 0 || entry.Value == 0).Select(entry => entry.Key).ToList()) {
            QuickLogin.CurrentWorlds.Remove(key);
        }

        QuickLogin.VisitBehaviour = Math.Clamp(QuickLogin.VisitBehaviour, 0, 2);
        AutoLogin.VisitBehaviour = Math.Clamp(AutoLogin.VisitBehaviour, 0, 2);
    }
}
