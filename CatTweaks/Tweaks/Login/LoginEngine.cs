using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading.Tasks;

using Dalamud.Bindings.ImGui;
using Dalamud.Hooking;
using Dalamud.Plugin.Services;

using ECommons.Automation.NeoTaskManager;
using ECommons.Automation.UIInput;
using ECommons.DalamudServices;
using ECommons.Throttlers;
using ECommons.UIHelpers.AddonMasterImplementations;

using FFXIVClientStructs.FFXIV.Client.UI;
using FFXIVClientStructs.FFXIV.Component.GUI;

using CatTweaks.Helpers;

namespace CatTweaks.Tweaks.Login;

internal sealed unsafe class LoginEngine : IDisposable {
    private enum ScanPhase { ToTitle, NextDC, Open, Select, Record, Back }
    private enum Screen { Unknown, Title, DCMap, Connecting, ServiceAccount, Dialog, CharLoading, CharList }

    private const int MaxAttempts = 2;

    private const string QueueStatus = "Waiting in server queue...";
    private const string LeavingQueueStatus = "Leaving the queue...";

    private bool _leavingQueue;
    private long _leaveQueueStart;
    private long _queueGoneSince;
    private long _lastLeaveAction;
    private long _confirmedAt;

    private static readonly int[] DisconnectCodes = { 90001, 90002, 90006, 90007 };

    private readonly TaskManager _taskManager = new(new TaskManagerConfiguration(timeLimitMS: 120000, abortOnTimeout: true));
    private readonly CharacterRegistry _registry;
    private readonly QuickLoginSettings _settings;
    private readonly Action _save;
    private readonly Func<CharRef?> _getCurrentCharacter;
    private readonly Func<bool> _isTweakActive;
    private readonly Stopwatch _listSettleTimer = new();
    private readonly Stopwatch _serviceAccountSeenTimer = new();

    private CharRef? _targetCharacter;
    private CharRef? _lastCharacter;
    private int _attemptCount;
    private bool _running;
    private bool _needsBackToTitle;
    private bool _retryRequested;

    private bool _recovering;
    private bool _isClearingErrors;
    private bool _shouldCaptureLast = true;
    private int _recoveryCount;
    private DateTime _lastRecoveryStart = DateTime.MinValue;

    private Hook<AddonSelectString.PopupMenuDerive.Delegates.ReceiveEvent>? _serviceAccountHook;
    private string? _serviceAccountText;
    private bool _serviceAccountActive;
    private int _serviceAccountCandidate = -1;
    private DateTime _autoPickTime = DateTime.MinValue;

    private uint _idPickedDC;
    private string? _pickedWorld;
    private DateTime _pickedWorldTime = DateTime.MinValue;

    private Screen _screen = Screen.Unknown;
    private bool _hasActed;
    private readonly Stopwatch _stuckTimer = new();

    private bool _scanning;
    private ScanPhase _scanPhase;
    private readonly Queue<(uint Id, string Name)> _scanQueue = new();
    private (uint Id, string Name) _scanCurrentDC;
    private readonly Stopwatch _scanStageTimer = new();
    private int _scanDoneCount;
    private int _scanTotalCount;

    private AccountData? _scanAccount;
    private readonly HashSet<ulong> _idsScanSeen = new();
    private readonly HashSet<ushort> _scanCoveredWorlds = new();

    private string? _listSignature;
    private readonly Stopwatch _signatureTimer = new();
    private bool _hasRecorded;

    internal LoginEngine(CharacterRegistry reg, QuickLoginSettings settings, Action save, Func<CharRef?> currentChar, Func<bool> isActive) {
        _registry = reg;
        _settings = settings;
        _save = save;
        _getCurrentCharacter = currentChar;
        _isTweakActive = isActive;
        _lastCharacter = settings.LastCharacter;

        Svc.Framework.Update += OnUpdate;
    }

    internal Action<CharRef>? BeforeRestart { get; set; }
    internal Func<bool>? AutoLoginRestartCheck { get; set; }

    private bool IsAutoRestartRequested => AutoLoginRestartCheck?.Invoke() == true;
    private bool IsRecoveryEnabled => (_isTweakActive() && _settings.DisconnectRecovery) || IsAutoRestartRequested;
    internal bool IsBusy => _running || _taskManager.IsBusy || _scanning;

    internal string StatusText { get; private set; } = string.Empty;

    internal Func<(string Path, string Args)>? LaunchOverride { get; set; }

    public void Dispose() {
        Svc.Framework.Update -= OnUpdate;

        UnhookServiceAccount();

        _taskManager.Abort();
        _taskManager.Dispose();
    }

    internal void OnLogin() {
        _taskManager.Abort();

        if (_recovering) {
            _settings.RecoveredCount++;
            _save();
        }

        _recovering = false;
        _isClearingErrors = false;
        _recoveryCount = 0;
        _running = false;
        _shouldCaptureLast = true;

        StatusText = string.Empty;
    }

    internal void OnLogout(int type, int code) {
        if (!IsRecoveryEnabled || !DisconnectCodes.Contains(code)) {
            return;
        }

        BeginRecovery($"disconnect {code}");
    }

    internal void Stop() {
        _taskManager.Abort();
        _running = false;
        _recovering = false;
        _isClearingErrors = false;
        _retryRequested = false;
        _recoveryCount = 0;
        _scanning = false;
        _scanQueue.Clear();

        StatusText = string.Empty;
    }

    internal void Cancel() {
        var inQueue = LobbyScreens.IsQueueVisible();

        Stop();

        if (inQueue) {
            BeginLeaveQueue();
        }
    }

    private void BeginLeaveQueue() {
        _leavingQueue = true;
        _leaveQueueStart = Environment.TickCount64;
        _queueGoneSince = 0;
        _confirmedAt = 0;

        StatusText = LeavingQueueStatus;
    }

    private void HandleLeaveQueue() {
        var now = Environment.TickCount64;

        if (now - _leaveQueueStart > 15000) {
            _leavingQueue = false;
            StatusText = string.Empty;

            return;
        }

        if (LobbyScreens.TryGetQueueAddon(out var addon, out var name)) {
            _queueGoneSince = 0;

            if (name == "SelectYesno") {
                if (now - _lastLeaveAction > 250) {
                    _lastLeaveAction = now;
                    _confirmedAt = now;

                    new AddonMaster.SelectYesno(addon).Yes();
                }
            } else if (now - _lastLeaveAction > 500 && now - _confirmedAt > 1500) {
                _lastLeaveAction = now;

                if (name == "SelectOk" || name == "Dialogue") {
                    addon->FireCallbackInt(-1);
                }
            }

            return;
        }

        if (_queueGoneSince == 0) {
            _queueGoneSince = now;
        } else if (now - _queueGoneSince > 400) {
            _leavingQueue = false;

            StatusText = string.Empty;
        }
    }

    private void OnUpdate(IFramework _) {
        if (Svc.ClientState.IsLoggedIn) {
            if (_scanning) {
                FinishScan("Scan cancelled.");
            }

            if (_shouldCaptureLast && EzThrottler.Throttle("CatTweaks.Login.Capture", 1000)) {
                var current = _getCurrentCharacter();

                if (current != null && !string.IsNullOrWhiteSpace(current.Name) && current.HomeWorld != 0) {
                    _shouldCaptureLast = false;
                    _lastCharacter = current;

                    var last = _settings.LastCharacter;

                    if (last == null || !last.Same(current) || last.Name != current.Name || last.HomeWorld != current.HomeWorld) {
                        _settings.LastCharacter = current;
                        _save();
                    }

                    _registry.SyncCurrentCharacter(current, true);
                    _registry.MarkLoggedIn(current);
                }
            }

            if (EzThrottler.Throttle("CatTweaks.Login.Smart", 3000)) {
                var now = _getCurrentCharacter();

                if (now != null) {
                    _registry.SyncCurrentCharacter(now);
                }
            }

            return;
        }

        if (_leavingQueue) {
            HandleLeaveQueue();
        }

        if (LobbyScreens.IsQueueVisible() && (_running || _scanning || _recovering) && ImGui.GetIO().KeyShift && EzThrottler.Throttle("CatTweaks.Login.ShiftQueue", 500)) {
            Cancel();
            return;
        }

        if (LobbyScreens.IsInQueue()) {
            if (LobbyScreens.IsQueueVisible()) {
                StatusText = _leavingQueue ? LeavingQueueStatus : QueueStatus;
            } else if (StatusText == QueueStatus) {
                StatusText = string.Empty;
            }

            _stuckTimer.Restart();
            return;
        }

        if (StatusText == QueueStatus) {
            StatusText = string.Empty;
        }

        if (_isTweakActive() && !_running && !_scanning && !_taskManager.IsBusy) {
            ServiceAccountPrompt(false);
        }

        if (_scanning) {
            RunScanTick();
            return;
        }

        if (_running && ImGui.GetIO().KeyShift && EzThrottler.Throttle("CatTweaks.Login.Shift", 500)) {
            Stop();
            return;
        }

        if (_running && _targetCharacter != null && !_isClearingErrors && LobbyScreens.IsErrorVisible()) {
            if (IsRecoveryEnabled) {
                if (EzThrottler.Throttle("CatTweaks.Login.ErrEpisode", 1000)) {
                    BeginRecovery("lobby error");
                }
            } else if (EzThrottler.Throttle("CatTweaks.Login.ErrStop", 500)) {
                ClearErrorDialogs();
                Stop();
            }

            return;
        }

        if (_running && !_taskManager.IsBusy && !_retryRequested) {
            if (_recovering && (_isTweakActive() || IsAutoRestartRequested)) {
                BeginRecovery("stalled");
            } else {
                _running = false;
            }

            return;
        }

        if (_retryRequested) {
            _retryRequested = false;
            _taskManager.Abort();

            QueueLoginTasks(forceBack: true);
            return;
        }

        if (LobbyScreens.IsCharListReady()) {
            if (EzThrottler.Throttle("CatTweaks.Login.Record", 500)) {
                var chars = LobbyScreens.ReadCharactersOnDC();

                if (IsListStable(chars, 1500) && !_hasRecorded) {
                    _hasRecorded = true;
                    var account = _registry.MergeLobbyList(chars, ResolveCurrentAccount(chars));

                    if (account != null) {
                        var covered = LobbyScreens.ReadWorldsOnDC();

                        foreach (var chara in chars) {
                            covered.Add(chara.HomeWorld);
                        }

                        _registry.RemoveMissingCharacters(account, chars.Select(character => character.ContentId).ToHashSet(), covered);
                    }
                }
            }
        } else {
            _listSignature = null;
            _hasRecorded = false;
        }
    }

    private void BeginRecovery(string reason) {
        var target = _lastCharacter ?? _settings.LastCharacter;
        if (target == null) {
            return;
        }

        var now = DateTime.UtcNow;
        if ((now - _lastRecoveryStart).TotalSeconds < 3) {
            return;
        }

        _lastRecoveryStart = now;
        var max = Math.Max(1, _settings.MaxRecoveryAttempts);

        if (_recoveryCount >= max) {
            _settings.AuthErrorCount++;
            _save();

            if (_settings.RestartOnAuthError || IsAutoRestartRequested) {
                RestartGame(target);
                return;
            }

            Svc.Chat.PrintError($"[Cat Tweaks] Quick Login: Gave up recovering {target.Label} after {max} attempts.");
            Stop();

            return;
        }

        _recoveryCount++;

        _taskManager.Abort();
        _isClearingErrors = false;
        _retryRequested = false;
        _targetCharacter = target;
        _attemptCount = 0;
        _running = true;
        _recovering = true;

        StatusText = $"Recovering ({_recoveryCount}/{max}): {target.Label}";

        _taskManager.EnqueueDelay(3000);
        _taskManager.Enqueue(() => { _isClearingErrors = true; return true; }, "ClearBegin");
        _taskManager.Enqueue(ClearErrorDialogs, "ClearErrors");
        _taskManager.Enqueue(() => { _isClearingErrors = false; return true; }, "ClearEnd");

        if (_recoveryCount > 1) {
            var backoff = Math.Min(60, Math.Max(1, _settings.RecoveryDelaySeconds) * (1 << (_recoveryCount - 2)));
            _taskManager.EnqueueDelay(backoff * 1000);
        }

        QueueLoginTasks(forceBack: false);
    }

    internal bool RestartClient(CharRef? target, out string error, string? pathOverride = null, string? argsOverride = null) {
        error = string.Empty;
        var path = (pathOverride ?? _settings.LaunchPath).Trim().Trim('"');

        if (path.Length == 0) {
            error = "Missing launch path.";
            return false;
        }

        if (!File.Exists(path)) {
            error = "Launch path not found.";
            return false;
        }

        try {
            if (target != null) {
                BeforeRestart?.Invoke(target);
            }

            Svc.Chat.Print("[Cat Tweaks] Quick Login: Restarting the game...");
            Process.Start(new ProcessStartInfo(path, argsOverride ?? _settings.LaunchArgs) { UseShellExecute = false, WorkingDirectory = Path.GetDirectoryName(path) ?? string.Empty });

            _ = Task.Delay(1500).ContinueWith(_ => {
                using var self = Process.GetCurrentProcess();
                self.Kill();
            });

            return true;
        } catch (Exception e) {
            Svc.Log.Error(e, "[Cat Tweaks] Quick Login: Couldn't restart the game.");
            error = "Couldn't start the launcher.";

            return false;
        }
    }

    private void RestartGame(CharRef target) {
        string? path = null;
        string? args = null;

        if (!_settings.RestartOnAuthError && LaunchOverride != null) {
            var launch = LaunchOverride();

            path = launch.Path;
            args = launch.Args;
        }

        if (!RestartClient(target, out var error, path, args)) {
            Svc.Chat.PrintError($"[Cat Tweaks] Quick Login: {error}");
            Stop();
        }
    }

    private bool? ConfirmLogin() {
        if (Svc.ClientState.IsLoggedIn) {
            return true;
        }

        if (LobbyScreens.IsInQueue()) {
            if (AddonHelpers.Ready("SelectYesno", out var leavePrompt) && LobbyScreens.AddonContainsText(leavePrompt, "leave the queue") && EzThrottler.Throttle("CatTweaks.Login.StayInQueue", 500)) {
                new AddonMaster.SelectYesno(leavePrompt).No();
            }

            return false;
        }

        if (LobbyScreens.IsErrorVisible()) {
            return false;
        }

        if (AddonHelpers.Ready("SelectYesno", out var yesno) && EzThrottler.Throttle("CatTweaks.Login.Confirm", 150)) {
            new AddonMaster.SelectYesno(yesno).Yes();
        }

        return false;
    }

    private static bool ClearErrorDialogs() {
        if (!LobbyScreens.IsErrorVisible()) {
            return true;
        }

        if (!EzThrottler.Throttle("CatTweaks.Login.ClearErr", 500)) {
            return false;
        }

        if (AddonHelpers.Ready("Dialogue", out var dialogue)) {
            var button = dialogue->GetComponentButtonById(4);

            if (button != null) {
                button->ClickAddonButton(dialogue);
            }
        } else if (AddonHelpers.Ready("SelectOk", out var okDialog)) {
            new AddonMaster.SelectOk((void*)okDialog).Ok();
        } else {
            foreach (var name in LobbyScreens.ErrorAddons) {
                if (AddonHelpers.Ready(name, out var errorAddon)) {
                    errorAddon->FireCallbackInt(0);
                    break;
                }
            }
        }

        return false;
    }

    private bool TryGetServiceAccountPrompt(out AddonMaster.SelectString master, out int count) {
        master = null!;
        count = 0;

        if (!AddonHelpers.Ready("SelectString", out var selectStringPtr) || AddonHelpers.Visible("_CharaSelectListMenu")) {
            return false;
        }

        _serviceAccountText ??= Svc.Data.GetExcelSheet<Lumina.Excel.Sheets.Lobby>()?.GetRow(11).Text.ExtractText();

        if (string.IsNullOrEmpty(_serviceAccountText)) {
            return false;
        }

        var selectString = new AddonMaster.SelectString(selectStringPtr);

        if (!string.Equals(selectString.Text, _serviceAccountText, StringComparison.Ordinal)) {
            return false;
        }

        count = selectString.Entries.Length;

        if (count <= 0) {
            return false;
        }

        master = selectString;
        return true;
    }

    private void ServiceAccountPrompt(bool pick = true) {
        if (!TryGetServiceAccountPrompt(out var selectString, out var count)) {
            if (_serviceAccountActive) {
                _serviceAccountActive = false;

                if (_serviceAccountCandidate >= 0 && _serviceAccountCandidate != _settings.ServiceAccountIndex && !LobbyScreens.IsErrorVisible()) {
                    _settings.ServiceAccountIndex = _serviceAccountCandidate;
                    _save();
                }

                _serviceAccountCandidate = -1;
                UnhookServiceAccount();
            }

            return;
        }

        if (!_serviceAccountActive) {
            _serviceAccountActive = true;
            _serviceAccountCandidate = -1;
            _serviceAccountSeenTimer.Restart();
        }

        EnsureServiceAccountHook();

        if (pick) {
            var accountIndex = _settings.ServiceAccountIndex;

            if (accountIndex >= 0 && accountIndex < count) {
                StatusText = "Selecting service account...";

                if (_serviceAccountSeenTimer.ElapsedMilliseconds > 600 && EzThrottler.Throttle("CatTweaks.Login.SA", 1500)) {
                    _autoPickTime = DateTime.UtcNow;
                    selectString.Entries.ElementAt(accountIndex).Select();
                }
            } else {
                StatusText = "Pick your service account once; it will be remembered.";
            }
        }
    }

    private void EnsureServiceAccountHook() {
        if (_serviceAccountHook != null || !AddonHelpers.TryGet("SelectString", out var addon)) {
            return;
        }

        var popup = &((AddonSelectString*)addon)->PopupMenu;
        var vTable = *(nint**) popup;

        if (vTable == null || vTable[2] == nint.Zero) {
            return;
        }

        _serviceAccountHook = Svc.Hook.HookFromAddress<AddonSelectString.PopupMenuDerive.Delegates.ReceiveEvent>(vTable[2], ServiceAccountDetour);
        _serviceAccountHook.Enable();
    }

    private void ServiceAccountDetour(AddonSelectString.PopupMenuDerive* thisPtr, AtkEventType type, int param, AtkEvent* atkEvent, AtkEventData* data) {
        try {
            if (_serviceAccountActive && param >= 0 && (DateTime.UtcNow - _autoPickTime).TotalMilliseconds > 1500) {
                var name = type.ToString();

                if (name.StartsWith("ListItem", StringComparison.Ordinal) && !name.Contains("Roll", StringComparison.Ordinal)) {
                    _serviceAccountCandidate = param;
                }
            }
        } catch { }

        _serviceAccountHook!.Original(thisPtr, type, param, atkEvent, data);
    }

    private void UnhookServiceAccount() {
        _serviceAccountHook?.Disable();
        _serviceAccountHook?.Dispose();
        _serviceAccountHook = null;
    }

    internal void LoginCharacter(CharRef target) {
        Stop();

        _targetCharacter = target;
        _attemptCount = 0;
        _running = true;
        StatusText = $"Logging in: {target.Label}";

        QueueLoginTasks(forceBack: false);
    }

    private void QueueLoginTasks(bool forceBack) {
        var target = _targetCharacter!;
        var idDC = WorldInfo.GetDataCenter(target.HomeWorld).idDC;

        _listSettleTimer.Reset();
        _idPickedDC = 0;
        _pickedWorld = null;

        if (forceBack) {
            _taskManager.Enqueue(BackToTitle, "BackToTitle");
        } else {
            _taskManager.Enqueue(() => DecideIfBackNeeded(target), "Decide");
            _taskManager.Enqueue(() => _needsBackToTitle ? BackToTitle() : true, "BackIfWrongList");
        }

        _taskManager.Enqueue(OpenDCMenu, "OpenDCMenu");
        _taskManager.Enqueue(() => SelectDC(idDC), "SelectDC");
        _taskManager.Enqueue(() => PickCharacter(target), "PickCharacter");
        _taskManager.Enqueue(ConfirmLogin, "ConfirmLogin", new TaskManagerConfiguration(timeLimitMS: 3600000, abortOnTimeout: true));
    }

    private static bool IsSameCharacter(CharRef x, CharRef y) {
        if (x.ContentId != 0 && y.ContentId != 0 && x.ContentId == y.ContentId) {
            return true;
        }

        return string.Equals(x.Name, y.Name, StringComparison.Ordinal) && x.HomeWorld == y.HomeWorld;
    }

    private bool? DecideIfBackNeeded(CharRef target) {
        _needsBackToTitle = false;

        if (LobbyScreens.IsCharListReady()) {
            var targetDC = WorldInfo.GetDataCenter(target.HomeWorld).idDC;
            var currentDC = LobbyScreens.GetCurrentDC();

            if (targetDC != 0 && currentDC != 0 && targetDC == currentDC) {
                _needsBackToTitle = false;
                return true;
            }

            if (!LobbyScreens.ReadCharactersOnDC().Any(character => IsSameCharacter(character, target) || string.Equals(character.Name, target.Name, StringComparison.Ordinal))) {
                _needsBackToTitle = true;
            }
        }

        return true;
    }

    private static bool MatchesTarget(AddonMaster._CharaSelectListMenu.Character lobbyCharacter, CharRef target) {
        if (string.Equals(lobbyCharacter.Name, target.Name, StringComparison.Ordinal)) {
            return target.HomeWorld == 0 || lobbyCharacter.HomeWorld == target.HomeWorld;
        }

        return false;
    }

    private bool IsListStable(List<CharRef> chars, int milliseconds) {
        var sig = $"{chars.Count}:{string.Join(",", chars.Select(character => character.ContentId).OrderBy(id => id))}";

        if (sig != _listSignature) {
            _listSignature = sig;
            _hasRecorded = false;
            _signatureTimer.Restart();
            return false;
        }

        return _signatureTimer.ElapsedMilliseconds >= milliseconds;
    }

    private Screen DetectScreen() {
        if (AddonHelpers.Ready("SelectYesno", out _)) {
            return Screen.Dialog;
        }

        if (TryGetServiceAccountPrompt(out _, out _)) {
            return Screen.ServiceAccount;
        }

        if (LobbyScreens.IsTitleReady()) {
            return Screen.Title;
        }

        if (AddonHelpers.Visible("_CharaSelectListMenu")) {
            return LobbyScreens.IsCharListReady() ? Screen.CharList : Screen.CharLoading;
        }

        if (AddonHelpers.Ready("TitleDCWorldMap", out _)) {
            return Screen.DCMap;
        }

        if (AddonHelpers.Visible("TitleConnect")) {
            return Screen.Connecting;
        }

        if (LobbyScreens.IsTitleReady()) {
            return Screen.Title;
        }

        return Screen.Unknown;
    }

    private Screen ObserveScreen() {
        var screen = DetectScreen();

        if (screen == Screen.Unknown) {
            return screen;
        }

        if (screen != _screen) {
            _screen = screen;
            _hasActed = false;
            _stuckTimer.Restart();
        } else if (_hasActed && _stuckTimer.Elapsed.TotalSeconds > 45) {
            _hasActed = false;
            _stuckTimer.Restart();
        }

        return screen;
    }

    private bool TryActOnce() {
        if (_hasActed) {
            return false;
        }

        _hasActed = true;
        _stuckTimer.Restart();

        return true;
    }

    private bool? BackToTitle() {
        switch (ObserveScreen()) {
            case Screen.Title:
                return true;

            case Screen.Dialog:
                if (AddonHelpers.Ready("SelectYesno", out var yesno) && TryActOnce()) {
                    new AddonMaster.SelectYesno(yesno).Yes();
                }

                break;

            case Screen.CharList:
                if (AddonHelpers.Ready("_CharaSelectReturn", out var back)) {
                    if (_hasActed && _stuckTimer.ElapsedMilliseconds > 2500) {
                        _hasActed = false;
                    }

                    var locked = LobbyScreens.IsLobbyLocked();

                    if ((!locked || _stuckTimer.ElapsedMilliseconds > 8000) && TryActOnce()) {
                        var button = back->GetComponentButtonById(4);

                        if (button != null) {
                            button->ClickAddonButton(back);
                        }
                    }
                }

                break;

            case Screen.DCMap:
                if (AddonHelpers.Ready("TitleDCWorldMap", out var map) && TryActOnce()) {
                    map->Close(true);
                }

                break;
        }

        return false;
    }

    private bool? OpenDCMenu() {
        switch (ObserveScreen()) {
            case Screen.DCMap:
            case Screen.CharList:
                return true;

            case Screen.ServiceAccount:
                ServiceAccountPrompt();
                break;

            case Screen.Dialog:
                if (AddonHelpers.Ready("SelectYesno", out var yesno) && TryActOnce()) {
                    new AddonMaster.SelectYesno(yesno).Yes();
                }

                break;

            case Screen.Title:
                if (AddonHelpers.Ready("_TitleMenu", out var title) && TryActOnce()) {
                    new AddonMaster._TitleMenu(title).DataCenter();
                }

                break;
        }

        return false;
    }

    private bool? SelectDC(uint idDC) {
        switch (ObserveScreen()) {
            case Screen.CharList:
                return true;

            case Screen.ServiceAccount:
                ServiceAccountPrompt();
                break;

            case Screen.Dialog:
                if (AddonHelpers.Ready("SelectYesno", out var yesno) && TryActOnce()) {
                    new AddonMaster.SelectYesno(yesno).Yes();
                }

                break;

            case Screen.DCMap:
                if (!AddonHelpers.Ready("TitleDCWorldMap", out var map)) {
                    break;
                }

                if (_idPickedDC != idDC) {
                    if (TryActOnce()) {
                        if (!new AddonMaster.TitleDCWorldMap(map).Select((int)idDC)) {
                            if (_scanning) {
                                Svc.Log.Warning($"[Cat Tweaks] Quick Login: Couldn't select {_scanCurrentDC.Name} while scanning, skipping it.");

                                _hasActed = false;
                                _scanPhase = ScanPhase.Back;
                                _scanStageTimer.Restart();

                                return false;
                            }

                            Svc.Chat.PrintError("[Cat Tweaks] Quick Login: That datacenter can't be selected.");
                            Stop();

                            return true;
                        }

                        _idPickedDC = idDC;
                    }
                } else {
                    map->Close(true);
                }

                break;
        }

        return false;
    }

    private bool? PickCharacter(CharRef target) {
        var screen = ObserveScreen();

        if (screen == Screen.Dialog) {
            return true;
        }

        if (screen == Screen.ServiceAccount) {
            ServiceAccountPrompt();
            return false;
        }

        if (screen != Screen.CharList || !AddonHelpers.TryGet("_CharaSelectListMenu", out var list)) {
            return false;
        }

        if (target.ContentId != 0) {
            var live = LobbyScreens.ReadCharactersOnDC().FirstOrDefault(character => character.ContentId == target.ContentId);

            if (live != null && (live.Name != target.Name || live.HomeWorld != target.HomeWorld)) {
                _registry.MergeLobbyList(new[] { live }, null);
                target.Name = live.Name;
                target.HomeWorld = live.HomeWorld;
            }
        }

        var menu = new AddonMaster._CharaSelectListMenu(list);
        var match = menu.Characters.FirstOrDefault(character => MatchesTarget(character, target));

        if (match != null) {
            _pickedWorld = null;

            if (TryActOnce()) {
                match.Login();
            }

            return false;
        }

        var worldName = WorldInfo.GetWorldName(target.HomeWorld);
        var targetDC = WorldInfo.GetDataCenter(target.HomeWorld).idDC;
        var currentDC = LobbyScreens.GetCurrentDC();
        var onTargetDC = (targetDC != 0 && currentDC != 0 && targetDC == currentDC) || LobbyScreens.ReadCharactersOnDC().Any(character => IsSameCharacter(character, target) || string.Equals(character.Name, target.Name, StringComparison.Ordinal));

        if (onTargetDC && !string.IsNullOrWhiteSpace(worldName)) {
            if (_pickedWorld == worldName && (DateTime.UtcNow - _pickedWorldTime).TotalSeconds < 6) {
                return false;
            }

            if (_pickedWorld == worldName && (DateTime.UtcNow - _pickedWorldTime).TotalSeconds >= 6) {
                _pickedWorld = null;
            }

            if (LobbyScreens.IsLobbyLocked()) {
                return false;
            }

            if (AddonHelpers.TryGet("_CharaSelectWorldServer", out var worldServerAddon) && worldServerAddon != null) {
                var worldServer = new AddonMaster._CharaSelectWorldServer(worldServerAddon);
                var world = worldServer.Worlds.FirstOrDefault(option => string.Equals(option.Name, worldName, StringComparison.OrdinalIgnoreCase) || option.Name.Contains(worldName, StringComparison.OrdinalIgnoreCase));

                if (world != null) {
                    if (EzThrottler.Throttle("CatTweaks.Login.WorldPick", 1500)) {
                        _pickedWorld = worldName;
                        _pickedWorldTime = DateTime.UtcNow;
                        world.Select();
                    }

                    return false;
                }

                if (EzThrottler.Throttle("CatTweaks.Login.WorldMissingLog", 3000)) {
                    var available = string.Join(", ", worldServer.Worlds.Select(option => option.Name));
                    Svc.Log.Warning($"[Cat Tweaks] Quick Login: World '{worldName}' not found in _CharaSelectWorldServer. Available: [{available}]");
                }
            } else if (EzThrottler.Throttle("CatTweaks.Login.OpenWorld", 1500)) {
                menu.World();
            }

            return false;
        }

        _attemptCount++;

        if (_attemptCount >= MaxAttempts) {
            Svc.Chat.PrintError($"[Cat Tweaks] Quick Login: Couldn't find {target.Label} on its datacenter's character list.");
            Stop();

            return true;
        }

        _pickedWorld = null;
        _retryRequested = true;
        return false;
    }

    internal void ScanAllDataCenters() {
        if (Svc.ClientState.IsLoggedIn) {
            return;
        }

        if (ObserveScreen() is not (Screen.Title or Screen.DCMap or Screen.CharList)) {
            StatusText = "Go to the title screen first, then scan.";
            return;
        }

        Stop();
        _hasActed = false;
        _stuckTimer.Restart();

        foreach (var dataCenter in WorldInfo.AllDataCenters()) {
            if (AddonMaster.TitleDCWorldMap.PublicDC.Contains((int)dataCenter.Id)) {
                _scanQueue.Enqueue((dataCenter.Id, dataCenter.Name));
            }
        }

        _scanTotalCount = _scanQueue.Count;
        _scanDoneCount = 0;
        _scanAccount = null;
        _idsScanSeen.Clear();
        _scanCoveredWorlds.Clear();
        _listSignature = null;
        _registry.ResetCounters();
        _scanPhase = ScanPhase.ToTitle;
        _scanStageTimer.Restart();
        _scanning = true;

        StatusText = "Scanning all datacenters... (Hold Shift to cancel)";
    }

    private void FinishScan(string status) {
        _scanning = false;
        _scanQueue.Clear();
        _scanPhase = ScanPhase.ToTitle;

        StatusText = status;
    }

    private void RunScanTick() {
        if (ImGui.GetIO().KeyShift) {
            FinishScan("The scan was cancelled by the user.");
            return;
        }

        if (LobbyScreens.IsErrorVisible()) {
            ClearErrorDialogs();
            return;
        }

        if (_serviceAccountActive) {
            _scanStageTimer.Restart();
        }

        if (_scanStageTimer.Elapsed.TotalSeconds > 60) {
            if (_scanPhase == ScanPhase.ToTitle || _scanPhase == ScanPhase.Back) {
                FinishScan("Scan Stopped: Couldn't get back to the title screen.");
                return;
            }

            Svc.Log.Warning($"[Cat Tweaks] Quick Login: Got stuck on {_scanCurrentDC.Name} while scanning, skipping it.");
            _scanPhase = ScanPhase.Back;
            _scanStageTimer.Restart();
        }

        switch (_scanPhase) {
            case ScanPhase.ToTitle:
                if (BackToTitle() == true) {
                    _scanPhase = ScanPhase.NextDC;
                }

                break;

            case ScanPhase.NextDC:
                if (!_scanQueue.TryDequeue(out _scanCurrentDC)) {
                    var removed = _scanAccount != null ? _registry.RemoveMissingCharacters(_scanAccount, _idsScanSeen, _scanCoveredWorlds) : 0;
                    FinishScan($"Scan Finished: {_registry.AddedCount} new, {_registry.UpdatedCount} updated, {removed} removed.");

                    return;
                }

                _idPickedDC = 0;
                _listSignature = null;
                StatusText = $"Scanning {_scanCurrentDC.Name} ({_scanDoneCount + 1}/{_scanTotalCount})...";
                _scanPhase = ScanPhase.Open;
                _scanStageTimer.Restart();
                break;

            case ScanPhase.Open:
                if (OpenDCMenu() == true) {
                    _scanPhase = ScanPhase.Select;
                    _scanStageTimer.Restart();
                }

                break;

            case ScanPhase.Select:
                if (!_scanning) {
                    return;
                }

                if (SelectDC(_scanCurrentDC.Id) == true) {
                    _scanPhase = ScanPhase.Record;
                    _scanStageTimer.Restart();
                }

                break;

            case ScanPhase.Record:
                if (RecordScannedList() == true) {
                    _scanDoneCount++;
                    _scanPhase = ScanPhase.Back;
                    _scanStageTimer.Restart();
                }

                break;

            case ScanPhase.Back:
                if (BackToTitle() == true) {
                    _scanPhase = ScanPhase.NextDC;
                    _scanStageTimer.Restart();
                }

                break;
        }
    }

    private AccountData? ResolveCurrentAccount(IReadOnlyList<CharRef> seen) {
        var knownAll = _registry.AllKnownCharacters();

        if (seen.Any(seenCharacter => knownAll.Any(knownCharacter => knownCharacter.Same(seenCharacter)))) {
            return null;
        }

        var anchor = _lastCharacter ?? _settings.LastCharacter ?? _getCurrentCharacter();

        if (anchor != null && anchor.ContentId != 0) {
            var owner = _settings.Accounts.FirstOrDefault(account => account.Known.Any(knownCharacter => knownCharacter.Same(anchor)));

            if (owner != null) {
                return owner;
            }
        }

        return _settings.Active;
    }

    private bool? RecordScannedList() {
        switch (ObserveScreen()) {
            case Screen.ServiceAccount:
                ServiceAccountPrompt();
                return false;

            case Screen.CharList:
                break;

            default:
                return false;
        }

        if (_scanStageTimer.ElapsedMilliseconds < 1500) {
            return false;
        }

        var chars = LobbyScreens.ReadCharactersOnDC();

        if (!IsListStable(chars, 800)) {
            return false;
        }

        foreach (var chara in chars) {
            var idDC = WorldInfo.GetDataCenter(chara.HomeWorld).idDC;

            if (idDC != 0 && idDC != _scanCurrentDC.Id) {
                Svc.Log.Warning($"[Cat Tweaks] Quick Login: {chara.Label} resolves to DC {idDC} but was found while scanning {_scanCurrentDC.Name} ({_scanCurrentDC.Id}).");
            }
        }

        var account = _registry.MergeLobbyList(chars, _scanAccount);

        if (account != null) {
            _scanAccount = account;
        }

        foreach (var chara in chars) {
            _idsScanSeen.Add(chara.ContentId);
            _scanCoveredWorlds.Add(chara.HomeWorld);
        }

        foreach (var world in LobbyScreens.ReadWorldsOnDC()) {
            _scanCoveredWorlds.Add(world);
        }

        return true;
    }

    internal void ReturnToTitle() {
        Stop();

        if (LobbyScreens.IsQueueVisible()) {
            BeginLeaveQueue();
        }

        _running = true;
        _hasActed = false;
        _stuckTimer.Restart();
        StatusText = "Returning to the title screen...";

        var startedAt = Environment.TickCount64;

        _taskManager.Enqueue(() => {
            if (Environment.TickCount64 - startedAt > 60000) {
                Svc.Log.Warning("[Cat Tweaks] Quick Login: Returning to the title screen timed out.");
                return true;
            }

            if (_hasActed && _stuckTimer.ElapsedMilliseconds > 1200) {
                _hasActed = false;
                _stuckTimer.Restart();
            }

            if (!_leavingQueue) {
                StatusText = LobbyScreens.IsLobbyLocked() ? "Waiting for the game to finish leaving the queue..." : "Returning to the title screen...";
            }

            return BackToTitle();
        }, "BackToTitle");

        _taskManager.Enqueue(() => {
            _running = false;
            StatusText = string.Empty;
            return true;
        }, "BackDone");
    }

}
