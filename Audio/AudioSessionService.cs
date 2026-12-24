using System.Collections.Concurrent;
using System.Diagnostics;
using System.Runtime.InteropServices;
using AutoDuck.Models;

namespace AutoDuck.Audio;

public sealed record AudioSessionInfo(
    string SessionInstanceId,
    uint ProcessId,
    string ProcessName,
    bool IsActive,
    float PeakValue,
    float MasterVolume,
    bool IsMuted,
    bool IsSystemSounds
);

public sealed class AudioSessionService : IDisposable
{
    private const uint ClsCtxAll = 23;
    private readonly object _syncLock = new();
    private readonly ConcurrentDictionary<uint, string> _processNameCache = new();
    private readonly DeviceNotificationClient _notificationClient;

    private IMMDeviceEnumerator? _deviceEnumerator;
    private IMMDevice? _defaultDevice;
    private IAudioSessionManager2? _sessionManager;
    private volatile bool _deviceDirty = true;
    private bool _disposed;

    public event Action? DefaultDeviceChanged;

    public AudioSessionService()
    {
        _notificationClient = new DeviceNotificationClient(OnDefaultDeviceChangedInternal);
        InitializeEnumerator();
    }

    private void InitializeEnumerator()
    {
        lock (_syncLock)
        {
            try
            {
                _deviceEnumerator = (IMMDeviceEnumerator)new MMDeviceEnumeratorComObject();
                _deviceEnumerator.RegisterEndpointNotificationCallback(_notificationClient);
                _deviceDirty = true;
            }
            catch
            {
                _deviceEnumerator = null;
            }
        }
    }

    private void OnDefaultDeviceChangedInternal()
    {
        _deviceDirty = true;
        DefaultDeviceChanged?.Invoke();
    }

    private bool EnsureSessionManager()
    {
        if (!_deviceDirty && _sessionManager is not null)
        {
            return true;
        }

        ReleaseDeviceObjects();

        if (_deviceEnumerator is null)
        {
            return false;
        }

        try
        {
            var hr = _deviceEnumerator.GetDefaultAudioEndpoint(EDataFlow.Render, ERole.Multimedia, out var device);
            if (hr != 0 || device is null)
            {
                return false;
            }

            _defaultDevice = device;
            var iid = typeof(IAudioSessionManager2).GUID;
            hr = _defaultDevice.Activate(ref iid, ClsCtxAll, IntPtr.Zero, out var managerObj);
            if (hr != 0 || managerObj is not IAudioSessionManager2 manager)
            {
                ReleaseDeviceObjects();
                return false;
            }

            _sessionManager = manager;
            _deviceDirty = false;
            return true;
        }
        catch
        {
            ReleaseDeviceObjects();
            return false;
        }
    }

    public List<AudioSessionInfo> GetSessions()
    {
        var result = new List<AudioSessionInfo>();

        lock (_syncLock)
        {
            if (_disposed || !EnsureSessionManager() || _sessionManager is null)
            {
                return result;
            }

            IAudioSessionEnumerator? enumerator = null;
            try
            {
                if (_sessionManager.GetSessionEnumerator(out enumerator) != 0 || enumerator is null)
                {
                    _deviceDirty = true;
                    return result;
                }

                if (enumerator.GetCount(out var count) != 0)
                {
                    return result;
                }

                for (var i = 0; i < count; i++)
                {
                    IAudioSessionControl? ctl = null;
                    try
                    {
                        if (enumerator.GetSession(i, out ctl) != 0 || ctl is null) continue;
                        if (ctl is not IAudioSessionControl2 ctl2) continue;

                        if (ctl2.GetState(out var state) != 0) continue;
                        if (state == AudioSessionState.Expired) continue;

                        ctl2.GetSessionInstanceIdentifier(out var instanceId);
                        if (string.IsNullOrWhiteSpace(instanceId)) continue;

                        ctl2.GetProcessId(out var pid);
                        var isSystem = ctl2.IsSystemSoundsSession() == 0;
                        var processName = isSystem ? "system" : ResolveProcessName(pid);

                        var peak = 0f;
                        if (ctl is IAudioMeterInformation meter)
                        {
                            meter.GetPeakValue(out peak);
                        }

                        var vol = 1f;
                        var muted = false;
                        if (ctl is ISimpleAudioVolume simpleVol)
                        {
                            simpleVol.GetMasterVolume(out vol);
                            simpleVol.GetMute(out muted);
                        }

                        result.Add(new AudioSessionInfo(
                            instanceId,
                            pid,
                            processName,
                            state == AudioSessionState.Active,
                            peak,
                            vol,
                            muted,
                            isSystem
                        ));
                    }
                    catch
                    {
                        // 個別セッション取得失敗は無視して続行する
                    }
                    finally
                    {
                        ReleaseCom(ctl);
                    }
                }
            }
            catch
            {
                _deviceDirty = true;
            }
            finally
            {
                ReleaseCom(enumerator);
            }
        }

        PruneProcessCache(result);
        return result;
    }

    public bool SetSessionVolume(string sessionInstanceId, float level)
    {
        var clamped = Math.Clamp(level, 0f, 1f);

        lock (_syncLock)
        {
            if (_disposed || !EnsureSessionManager() || _sessionManager is null)
            {
                return false;
            }

            IAudioSessionEnumerator? enumerator = null;
            try
            {
                if (_sessionManager.GetSessionEnumerator(out enumerator) != 0 || enumerator is null)
                {
                    _deviceDirty = true;
                    return false;
                }

                if (enumerator.GetCount(out var count) != 0)
                {
                    return false;
                }

                for (var i = 0; i < count; i++)
                {
                    IAudioSessionControl? ctl = null;
                    try
                    {
                        if (enumerator.GetSession(i, out ctl) != 0 || ctl is null) continue;
                        if (ctl is not IAudioSessionControl2 ctl2) continue;

                        ctl2.GetSessionInstanceIdentifier(out var instanceId);
                        if (!string.Equals(instanceId, sessionInstanceId, StringComparison.Ordinal))
                        {
                            continue;
                        }

                        if (ctl is ISimpleAudioVolume simpleVol)
                        {
                            var ctx = Guid.Empty;
                            return simpleVol.SetMasterVolume(clamped, ref ctx) == 0;
                        }
                    }
                    finally
                    {
                        ReleaseCom(ctl);
                    }
                }
            }
            catch
            {
                _deviceDirty = true;
            }
            finally
            {
                ReleaseCom(enumerator);
            }
        }

        return false;
    }

    private string ResolveProcessName(uint pid)
    {
        if (pid == 0) return string.Empty;

        if (_processNameCache.TryGetValue(pid, out var cached))
        {
            return cached;
        }

        try
        {
            using var proc = Process.GetProcessById((int)pid);
            var normalized = AppConfig.NormalizeProcessName(proc.ProcessName);
            _processNameCache[pid] = normalized;
            return normalized;
        }
        catch
        {
            return string.Empty;
        }
    }

    private void PruneProcessCache(List<AudioSessionInfo> currentSessions)
    {
        if (_processNameCache.Count <= 64) return;
        var activePids = new HashSet<uint>(currentSessions.Select(s => s.ProcessId));
        foreach (var key in _processNameCache.Keys)
        {
            if (!activePids.Contains(key))
            {
                _processNameCache.TryRemove(key, out _);
            }
        }
    }

    private void ReleaseDeviceObjects()
    {
        ReleaseCom(_sessionManager);
        _sessionManager = null;
        ReleaseCom(_defaultDevice);
        _defaultDevice = null;
    }

    private static void ReleaseCom(object? obj)
    {
        if (obj is not null && Marshal.IsComObject(obj))
        {
            try
            {
                Marshal.ReleaseComObject(obj);
            }
            catch
            {
                // 解放失敗時は無視する
            }
        }
    }

    public void Dispose()
    {
        lock (_syncLock)
        {
            if (_disposed) return;
            _disposed = true;

            ReleaseDeviceObjects();

            if (_deviceEnumerator is not null)
            {
                try
                {
                    _deviceEnumerator.UnregisterEndpointNotificationCallback(_notificationClient);
                }
                catch
                {
                    // 解除失敗時は無視する
                }

                ReleaseCom(_deviceEnumerator);
                _deviceEnumerator = null;
            }
        }
    }

    private sealed class DeviceNotificationClient : IMMNotificationClient
    {
        private readonly Action _onDefaultDeviceChanged;

        public DeviceNotificationClient(Action onDefaultDeviceChanged)
        {
            _onDefaultDeviceChanged = onDefaultDeviceChanged;
        }

        public int OnDeviceStateChanged(string deviceId, uint newState) => 0;
        public int OnDeviceAdded(string pwstrDeviceId) => 0;
        public int OnDeviceRemoved(string deviceId) => 0;
        public int OnPropertyValueChanged(string pwstrDeviceId, PropertyKey key) => 0;

        public int OnDefaultDeviceChanged(EDataFlow flow, ERole role, string defaultDeviceId)
        {
            if (flow == EDataFlow.Render && role == ERole.Multimedia)
            {
                _onDefaultDeviceChanged();
            }
            return 0;
        }
    }
}
