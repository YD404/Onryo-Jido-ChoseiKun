using AutoDuck.Audio;
using AutoDuck.Models;

namespace AutoDuck.Engine;

public enum EngineState
{
    Disabled = 0,
    Idle = 1,
    AttackWaiting = 2,
    Active = 3,
    ReleaseHolding = 4
}

public sealed record EngineStatusSnapshot(
    EngineState State,
    string? ActiveTriggerProcess,
    int ControlledSessionCount,
    bool IsMediaPaused,
    IReadOnlyList<AudioSessionInfo> Sessions
);

public sealed class DuckingEngine : IDisposable
{
    private const int PollIntervalMs = 50;
    private const int FadeStepMs = 20;

    private readonly AudioSessionService _audioService;
    private readonly MediaControlService _mediaService;
    private readonly object _stateLock = new();
    private readonly Dictionary<string, float> _originalVolumes = new(StringComparer.Ordinal);
    private readonly Dictionary<string, float> _currentTargetVolumes = new(StringComparer.Ordinal);

    private AppConfig _config;
    private CancellationTokenSource? _loopCts;
    private CancellationTokenSource? _fadeCts;
    private Task? _loopTask;

    private EngineState _state = EngineState.Idle;
    private DateTime _attackStartUtc;
    private DateTime _releaseStartUtc;
    private string? _activeTriggerProcess;
    private bool _disposed;

    public event Action<EngineStatusSnapshot>? StatusUpdated;

    public DuckingEngine(AppConfig initialConfig)
    {
        _config = initialConfig.Clone();
        _config.Normalize();
        _audioService = new AudioSessionService();
        _mediaService = new MediaControlService();
        _audioService.DefaultDeviceChanged += OnDefaultDeviceChanged;
    }

    public AppConfig GetConfigSnapshot()
    {
        lock (_stateLock)
        {
            return _config.Clone();
        }
    }

    public void UpdateConfig(AppConfig newConfig)
    {
        bool shouldRestoreNow;
        lock (_stateLock)
        {
            var wasEnabled = _config.Enabled;
            var oldMode = _config.ActionMode;
            _config = newConfig.Clone();
            _config.Normalize();
            shouldRestoreNow = (!_config.Enabled && wasEnabled) || (oldMode != _config.ActionMode);
            if (!_config.Enabled)
            {
                _state = EngineState.Disabled;
                _activeTriggerProcess = null;
            }
            else if (_state == EngineState.Disabled)
            {
                _state = EngineState.Idle;
            }
        }

        if (shouldRestoreNow)
        {
            _ = RestoreAllImmediateAsync();
        }
    }

    public void Start()
    {
        RecoverPreviousSessionIfNeeded();

        lock (_stateLock)
        {
            if (_loopTask is not null) return;
            _state = _config.Enabled ? EngineState.Idle : EngineState.Disabled;
            _loopCts = new CancellationTokenSource();
            _loopTask = Task.Run(() => MonitorLoopAsync(_loopCts.Token));
        }
    }

    private void RecoverPreviousSessionIfNeeded()
    {
        var backup = VolumeBackupStore.LoadBackup();
        if (backup.Count == 0) return;

        foreach (var pair in backup)
        {
            _audioService.SetSessionVolume(pair.Key, pair.Value);
        }
        VolumeBackupStore.ClearBackup();
    }

    private void OnDefaultDeviceChanged()
    {
        _ = RestoreAllImmediateAsync();
    }

    private async Task MonitorLoopAsync(CancellationToken token)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromMilliseconds(PollIntervalMs));
        while (!token.IsCancellationRequested)
        {
            try
            {
                await TickAsync(token);
            }
            catch (OperationCanceledException)
            {
                break;
            }
            catch
            {
                // 一時的なオーディオAPIエラーは次周期で再試行する
            }

            try
            {
                await timer.WaitForNextTickAsync(token);
            }
            catch (OperationCanceledException)
            {
                break;
            }
        }
    }

    private async Task TickAsync(CancellationToken token)
    {
        var sessions = _audioService.GetSessions();
        AppConfig cfg;
        lock (_stateLock)
        {
            cfg = _config.Clone();
        }

        if (!cfg.Enabled)
        {
            PublishSnapshot(EngineState.Disabled, null, sessions);
            return;
        }

        var triggerSession = FindActiveTrigger(sessions, cfg);
        var isTriggered = triggerSession is not null;
        var now = DateTime.UtcNow;

        var startAction = false;
        var applyNewTargetsWhileActive = false;
        var endAction = false;
        EngineState currentState;
        string? triggerName;

        lock (_stateLock)
        {
            if (isTriggered)
            {
                _activeTriggerProcess = triggerSession!.ProcessName;
                switch (_state)
                {
                    case EngineState.Idle:
                        if (cfg.AttackDelayMs <= 0)
                        {
                            _state = EngineState.Active;
                            startAction = true;
                        }
                        else
                        {
                            _state = EngineState.AttackWaiting;
                            _attackStartUtc = now;
                        }
                        break;

                    case EngineState.AttackWaiting:
                        if ((now - _attackStartUtc).TotalMilliseconds >= cfg.AttackDelayMs)
                        {
                            _state = EngineState.Active;
                            startAction = true;
                        }
                        break;

                    case EngineState.ReleaseHolding:
                        _state = EngineState.Active;
                        applyNewTargetsWhileActive = true;
                        break;

                    case EngineState.Active:
                        applyNewTargetsWhileActive = true;
                        break;
                }
            }
            else
            {
                switch (_state)
                {
                    case EngineState.AttackWaiting:
                        _state = EngineState.Idle;
                        _activeTriggerProcess = null;
                        break;

                    case EngineState.Active:
                        _state = EngineState.ReleaseHolding;
                        _releaseStartUtc = now;
                        break;

                    case EngineState.ReleaseHolding:
                        if ((now - _releaseStartUtc).TotalMilliseconds >= cfg.ReleaseHoldMs)
                        {
                            _state = EngineState.Idle;
                            _activeTriggerProcess = null;
                            endAction = true;
                        }
                        break;
                }
            }

            currentState = _state;
            triggerName = _activeTriggerProcess;
        }

        if (startAction)
        {
            await EngageControlAsync(sessions, cfg, token);
        }
        else if (applyNewTargetsWhileActive)
        {
            await EnsureNewSessionsControlledAsync(sessions, cfg, token);
        }
        else if (endAction)
        {
            await ReleaseControlAsync(cfg, token);
        }

        PublishSnapshot(currentState, triggerName, sessions);
    }

    private static AudioSessionInfo? FindActiveTrigger(List<AudioSessionInfo> sessions, AppConfig cfg)
    {
        if (cfg.TriggerProcesses.Count == 0) return null;

        foreach (var session in sessions)
        {
            if (session.IsSystemSounds || string.IsNullOrWhiteSpace(session.ProcessName)) continue;
            if (!cfg.TriggerProcesses.Contains(session.ProcessName, StringComparer.OrdinalIgnoreCase)) continue;

            if (session.PeakValue >= cfg.PeakThreshold)
            {
                return session;
            }

            if (cfg.UseSessionActiveForTrigger && session.IsActive)
            {
                return session;
            }
        }

        return null;
    }

    private static List<AudioSessionInfo> SelectDuckTargets(List<AudioSessionInfo> sessions, AppConfig cfg)
    {
        var targets = new List<AudioSessionInfo>();
        foreach (var s in sessions)
        {
            if (s.IsSystemSounds && cfg.IgnoreSystemSounds) continue;
            if (string.IsNullOrWhiteSpace(s.ProcessName) && !s.IsSystemSounds) continue;
            if (cfg.TriggerProcesses.Contains(s.ProcessName, StringComparer.OrdinalIgnoreCase)) continue;

            if (cfg.ExcludedProcesses.Contains(s.ProcessName, StringComparer.OrdinalIgnoreCase)) continue;
            targets.Add(s);
        }

        return targets;
    }

    private async Task EngageControlAsync(List<AudioSessionInfo> sessions, AppConfig cfg, CancellationToken token)
    {
        if (cfg.ActionMode == DuckActionMode.PauseMedia)
        {
            var pausedCount = await _mediaService.PausePlayingMediaAsync(cfg);
            if (pausedCount > 0 || !cfg.FallbackToDuckWhenNoSmtc)
            {
                return;
            }
        }

        var targets = SelectDuckTargets(sessions, cfg);
        var fadePairs = new List<(string Id, float From, float To)>();

        lock (_stateLock)
        {
            foreach (var target in targets)
            {
                if (!_originalVolumes.ContainsKey(target.SessionInstanceId))
                {
                    _originalVolumes[target.SessionInstanceId] = target.MasterVolume;
                }

                var original = _originalVolumes[target.SessionInstanceId];
                var ducked = Math.Clamp(original * cfg.DuckVolumeRatio, 0f, 1f);
                _currentTargetVolumes[target.SessionInstanceId] = ducked;
                fadePairs.Add((target.SessionInstanceId, target.MasterVolume, ducked));
            }

            VolumeBackupStore.SaveBackup(_originalVolumes);
        }

        await RunFadeAsync(fadePairs, cfg.FadeDownMs, token);
    }

    private async Task EnsureNewSessionsControlledAsync(List<AudioSessionInfo> sessions, AppConfig cfg, CancellationToken token)
    {
        if (cfg.ActionMode == DuckActionMode.PauseMedia && _mediaService.HasPausedSessions)
        {
            return;
        }

        if (cfg.ActionMode == DuckActionMode.PauseMedia && !cfg.FallbackToDuckWhenNoSmtc)
        {
            return;
        }

        var targets = SelectDuckTargets(sessions, cfg);
        var newPairs = new List<(string Id, float From, float To)>();

        lock (_stateLock)
        {
            foreach (var target in targets)
            {
                if (_originalVolumes.ContainsKey(target.SessionInstanceId)) continue;
                _originalVolumes[target.SessionInstanceId] = target.MasterVolume;
                var ducked = Math.Clamp(target.MasterVolume * cfg.DuckVolumeRatio, 0f, 1f);
                _currentTargetVolumes[target.SessionInstanceId] = ducked;
                newPairs.Add((target.SessionInstanceId, target.MasterVolume, ducked));
            }

            if (newPairs.Count > 0)
            {
                VolumeBackupStore.SaveBackup(_originalVolumes);
            }
        }

        if (newPairs.Count > 0)
        {
            await RunFadeAsync(newPairs, cfg.FadeDownMs, token);
        }
    }

    private async Task ReleaseControlAsync(AppConfig cfg, CancellationToken token)
    {
        if (_mediaService.HasPausedSessions)
        {
            await _mediaService.ResumePausedMediaAsync();
        }

        List<(string Id, float From, float To)> fadePairs;
        lock (_stateLock)
        {
            fadePairs = new List<(string Id, float From, float To)>(_originalVolumes.Count);
            foreach (var pair in _originalVolumes)
            {
                var from = _currentTargetVolumes.TryGetValue(pair.Key, out var cur) ? cur : pair.Value * cfg.DuckVolumeRatio;
                fadePairs.Add((pair.Key, from, pair.Value));
            }
            _originalVolumes.Clear();
            _currentTargetVolumes.Clear();
        }

        if (fadePairs.Count > 0)
        {
            await RunFadeAsync(fadePairs, cfg.FadeUpMs, token);
        }

        VolumeBackupStore.ClearBackup();
    }

    public async Task RestoreAllImmediateAsync()
    {
        CancelOngoingFade();

        if (_mediaService.HasPausedSessions)
        {
            await _mediaService.ResumePausedMediaAsync();
        }

        Dictionary<string, float> toRestore;
        lock (_stateLock)
        {
            toRestore = new Dictionary<string, float>(_originalVolumes, StringComparer.Ordinal);
            _originalVolumes.Clear();
            _currentTargetVolumes.Clear();
            if (_state != EngineState.Disabled)
            {
                _state = EngineState.Idle;
            }
            _activeTriggerProcess = null;
        }

        foreach (var pair in toRestore)
        {
            _audioService.SetSessionVolume(pair.Key, pair.Value);
        }

        VolumeBackupStore.ClearBackup();
    }

    private void CancelOngoingFade()
    {
        lock (_stateLock)
        {
            try
            {
                _fadeCts?.Cancel();
                _fadeCts?.Dispose();
            }
            catch
            {
                // キャンセル例外は無視する
            }
            _fadeCts = null;
        }
    }

    private async Task RunFadeAsync(List<(string Id, float From, float To)> pairs, int durationMs, CancellationToken outerToken)
    {
        if (pairs.Count == 0) return;

        CancellationTokenSource localCts;
        lock (_stateLock)
        {
            try
            {
                _fadeCts?.Cancel();
                _fadeCts?.Dispose();
            }
            catch
            {
                // 既存フェード停止時の例外は無視する
            }
            localCts = CancellationTokenSource.CreateLinkedTokenSource(outerToken);
            _fadeCts = localCts;
        }

        var token = localCts.Token;

        if (durationMs <= FadeStepMs)
        {
            foreach (var item in pairs)
            {
                _audioService.SetSessionVolume(item.Id, item.To);
            }
            return;
        }

        var steps = Math.Max(1, durationMs / FadeStepMs);
        for (var step = 1; step <= steps; step++)
        {
            if (token.IsCancellationRequested) return;
            var t = (float)step / steps;
            foreach (var item in pairs)
            {
                var level = item.From + (item.To - item.From) * t;
                _audioService.SetSessionVolume(item.Id, level);
            }

            try
            {
                await Task.Delay(FadeStepMs, token);
            }
            catch (OperationCanceledException)
            {
                return;
            }
        }
    }

    private void PublishSnapshot(EngineState state, string? triggerName, List<AudioSessionInfo> sessions)
    {
        int controlledCount;
        lock (_stateLock)
        {
            controlledCount = _originalVolumes.Count;
        }

        StatusUpdated?.Invoke(new EngineStatusSnapshot(
            state,
            triggerName,
            controlledCount,
            _mediaService.HasPausedSessions,
            sessions
        ));
    }

    public AudioSessionService AudioService => _audioService;
    public MediaControlService MediaService => _mediaService;

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;

        try
        {
            _loopCts?.Cancel();
            _loopTask?.Wait(1000);
        }
        catch
        {
            // 終了待機時の例外は無視する
        }

        try
        {
            RestoreAllImmediateAsync().GetAwaiter().GetResult();
        }
        catch
        {
            // 終了時の復元失敗は無視する
        }

        _fadeCts?.Dispose();
        _loopCts?.Dispose();
        _audioService.DefaultDeviceChanged -= OnDefaultDeviceChanged;
        _audioService.Dispose();
    }
}
