using AutoDuck.Models;
using Windows.Media.Control;

namespace AutoDuck.Audio;

public sealed class MediaControlService
{
    private readonly object _syncLock = new();
    private readonly HashSet<string> _pausedSessionIds = new(StringComparer.OrdinalIgnoreCase);
    private GlobalSystemMediaTransportControlsSessionManager? _manager;

    private async Task<GlobalSystemMediaTransportControlsSessionManager?> GetManagerAsync()
    {
        if (_manager is not null)
        {
            return _manager;
        }

        try
        {
            _manager = await GlobalSystemMediaTransportControlsSessionManager.RequestAsync();
            return _manager;
        }
        catch
        {
            return null;
        }
    }

    public async Task<int> PausePlayingMediaAsync(AppConfig config)
    {
        var manager = await GetManagerAsync();
        if (manager is null) return 0;

        var pausedCount = 0;
        var sessions = manager.GetSessions();
        foreach (var session in sessions)
        {
            try
            {
                var appId = session.SourceAppUserModelId ?? string.Empty;
                if (IsTriggerAppId(appId, config.TriggerProcesses))
                {
                    continue;
                }

                if (IsExcludedAppId(appId, config.ExcludedProcesses))
                {
                    continue;
                }

                var playbackInfo = session.GetPlaybackInfo();
                if (playbackInfo.PlaybackStatus != GlobalSystemMediaTransportControlsSessionPlaybackStatus.Playing)
                {
                    continue;
                }

                if (!playbackInfo.Controls.IsPauseEnabled)
                {
                    continue;
                }

                var ok = await session.TryPauseAsync();
                if (ok)
                {
                    lock (_syncLock)
                    {
                        _pausedSessionIds.Add(appId);
                    }
                    pausedCount++;
                }
            }
            catch
            {
                // 個別メディアセッションの制御失敗は無視して続行する
            }
        }

        return pausedCount;
    }

    public async Task ResumePausedMediaAsync()
    {
        List<string> targetIds;
        lock (_syncLock)
        {
            if (_pausedSessionIds.Count == 0) return;
            targetIds = _pausedSessionIds.ToList();
            _pausedSessionIds.Clear();
        }

        var manager = await GetManagerAsync();
        if (manager is null) return;

        var sessions = manager.GetSessions();
        foreach (var session in sessions)
        {
            try
            {
                var appId = session.SourceAppUserModelId ?? string.Empty;
                if (!targetIds.Contains(appId, StringComparer.OrdinalIgnoreCase))
                {
                    continue;
                }

                var playbackInfo = session.GetPlaybackInfo();
                if (playbackInfo.PlaybackStatus == GlobalSystemMediaTransportControlsSessionPlaybackStatus.Paused &&
                    playbackInfo.Controls.IsPlayEnabled)
                {
                    await session.TryPlayAsync();
                }
            }
            catch
            {
                // 再開失敗時は無視する
            }
        }
    }

    public bool HasPausedSessions
    {
        get
        {
            lock (_syncLock)
            {
                return _pausedSessionIds.Count > 0;
            }
        }
    }

    public async Task<List<string>> DescribeSessionsAsync()
    {
        var list = new List<string>();
        var manager = await GetManagerAsync();
        if (manager is null) return list;

        foreach (var session in manager.GetSessions())
        {
            try
            {
                var info = session.GetPlaybackInfo();
                var props = await session.TryGetMediaPropertiesAsync();
                list.Add($"{session.SourceAppUserModelId} [{info.PlaybackStatus}] {props.Title} - {props.Artist}");
            }
            catch
            {
                list.Add($"{session.SourceAppUserModelId} [Unknown]");
            }
        }
        return list;
    }

    private static bool IsTriggerAppId(string appId, List<string> triggerProcesses)
    {
        if (string.IsNullOrWhiteSpace(appId)) return false;
        var lower = appId.ToLowerInvariant();
        return triggerProcesses.Any(proc => !string.IsNullOrWhiteSpace(proc) && lower.Contains(proc, StringComparison.Ordinal));
    }

    private static bool IsExcludedAppId(string appId, List<string> excludedProcesses)
    {
        if (string.IsNullOrWhiteSpace(appId)) return false;
        var lower = appId.ToLowerInvariant();
        return excludedProcesses.Any(proc => !string.IsNullOrWhiteSpace(proc) && lower.Contains(proc, StringComparison.Ordinal));
    }
}
