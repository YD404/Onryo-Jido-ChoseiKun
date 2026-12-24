using System.Drawing;
using System.Windows.Threading;
using AutoDuck.Engine;
using AutoDuck.Models;
using AutoDuck.Utils;
using WinForms = System.Windows.Forms;

namespace AutoDuck.UI;

public sealed class TrayApplicationContext : IDisposable
{
    private readonly DuckingEngine _engine;
    private readonly WinForms.NotifyIcon _notifyIcon;
    private readonly Dispatcher _dispatcher;
    private readonly Action _shutdownApp;

    private readonly Icon _iconIdle;
    private readonly Icon _iconActive;
    private readonly Icon _iconDisabled;

    private readonly WinForms.ToolStripMenuItem _statusItem;
    private readonly WinForms.ToolStripMenuItem _enabledItem;
    private readonly WinForms.ToolStripMenuItem _modeDuckItem;
    private readonly WinForms.ToolStripMenuItem _modePauseItem;

    private AppConfig _config;
    private SettingsWindow? _settingsWindow;
    private EngineState _lastIconState = EngineState.Idle;
    private EngineStatusSnapshot? _latestSnapshot;
    private DateTime _lastUiPushUtc = DateTime.MinValue;
    private bool _disposed;

    public TrayApplicationContext(AppConfig initialConfig, Dispatcher dispatcher, Action shutdownApp)
    {
        _config = initialConfig;
        _dispatcher = dispatcher;
        _shutdownApp = shutdownApp;

        _iconIdle = TrayIconGenerator.CreateIcon(EngineState.Idle);
        _iconActive = TrayIconGenerator.CreateIcon(EngineState.Active);
        _iconDisabled = TrayIconGenerator.CreateIcon(EngineState.Disabled);

        _statusItem = new WinForms.ToolStripMenuItem("待機中") { Enabled = false };
        _enabledItem = new WinForms.ToolStripMenuItem("有効")
        {
            Checked = _config.Enabled,
            CheckOnClick = false
        };
        _enabledItem.Click += (_, _) => ToggleEnabled();

        _modeDuckItem = new WinForms.ToolStripMenuItem("音量を下げる");
        _modeDuckItem.Click += (_, _) => SwitchMode(DuckActionMode.DuckVolume);

        _modePauseItem = new WinForms.ToolStripMenuItem("一時停止");
        _modePauseItem.Click += (_, _) => SwitchMode(DuckActionMode.PauseMedia);

        var openSettingsItem = new WinForms.ToolStripMenuItem("設定");
        openSettingsItem.Click += (_, _) => OpenSettings();

        var exitItem = new WinForms.ToolStripMenuItem("終了");
        exitItem.Click += (_, _) => ExitApplication();

        var menu = new WinForms.ContextMenuStrip();
        menu.Items.Add(_statusItem);
        menu.Items.Add(new WinForms.ToolStripSeparator());
        menu.Items.Add(_enabledItem);
        menu.Items.Add(_modeDuckItem);
        menu.Items.Add(_modePauseItem);
        menu.Items.Add(new WinForms.ToolStripSeparator());
        menu.Items.Add(openSettingsItem);
        menu.Items.Add(exitItem);

        _notifyIcon = new WinForms.NotifyIcon
        {
            Icon = _config.Enabled ? _iconIdle : _iconDisabled,
            Text = "音量自動調整くん - 待機中",
            ContextMenuStrip = menu,
            Visible = true
        };
        _notifyIcon.DoubleClick += (_, _) => OpenSettings();

        UpdateMenuChecks();

        _engine = new DuckingEngine(_config);
        _engine.StatusUpdated += OnEngineStatusUpdated;
        _engine.Start();
    }

    private void OnEngineStatusUpdated(EngineStatusSnapshot snapshot)
    {
        _latestSnapshot = snapshot;

        var now = DateTime.UtcNow;
        var stateChanged = MapVisualState(snapshot.State) != _lastIconState;
        if (!stateChanged && (now - _lastUiPushUtc).TotalMilliseconds < 120)
        {
            return;
        }
        _lastUiPushUtc = now;

        _dispatcher.BeginInvoke(() => ApplyStatusToUi(snapshot), DispatcherPriority.Background);
    }

    private static EngineState MapVisualState(EngineState state) => state switch
    {
        EngineState.Disabled => EngineState.Disabled,
        EngineState.Active or EngineState.ReleaseHolding => EngineState.Active,
        _ => EngineState.Idle
    };

    private void ApplyStatusToUi(EngineStatusSnapshot snapshot)
    {
        if (_disposed) return;

        var stateText = snapshot.State switch
        {
            EngineState.Disabled => "停止中",
            EngineState.Idle => "待機中",
            EngineState.AttackWaiting => "検知中",
            EngineState.Active => snapshot.IsMediaPaused
                ? $"一時停止 ({snapshot.ActiveTriggerProcess})"
                : $"音量低下 ({snapshot.ActiveTriggerProcess})",
            EngineState.ReleaseHolding => "復帰待機",
            _ => "待機中"
        };

        _statusItem.Text = stateText;

        var tooltip = $"音量自動調整くん - {stateText}";
        if (tooltip.Length >= 64)
        {
            tooltip = tooltip[..63];
        }
        _notifyIcon.Text = tooltip;

        var visualState = MapVisualState(snapshot.State);
        if (visualState != _lastIconState)
        {
            _lastIconState = visualState;
            _notifyIcon.Icon = visualState switch
            {
                EngineState.Disabled => _iconDisabled,
                EngineState.Active => _iconActive,
                _ => _iconIdle
            };
        }

        if (_settingsWindow is { IsVisible: true })
        {
            _settingsWindow.UpdateLiveStatus(snapshot);
        }
    }

    private void ToggleEnabled()
    {
        _config.Enabled = !_config.Enabled;
        SaveAndApplyConfig(_config);
    }

    private void SwitchMode(DuckActionMode mode)
    {
        if (_config.ActionMode == mode) return;
        _config.ActionMode = mode;
        SaveAndApplyConfig(_config);
    }

    private void SaveAndApplyConfig(AppConfig updated)
    {
        updated.Normalize();
        _config = updated.Clone();
        ConfigStore.Save(_config);
        StartupManager.SetEnabled(_config.RunAtStartup);
        _engine.UpdateConfig(_config);
        UpdateMenuChecks();
    }

    private void UpdateMenuChecks()
    {
        _enabledItem.Checked = _config.Enabled;
        _modeDuckItem.Checked = _config.ActionMode == DuckActionMode.DuckVolume;
        _modePauseItem.Checked = _config.ActionMode == DuckActionMode.PauseMedia;
    }

    private void OpenSettings()
    {
        if (_settingsWindow is not null)
        {
            if (_settingsWindow.WindowState == System.Windows.WindowState.Minimized)
            {
                _settingsWindow.WindowState = System.Windows.WindowState.Normal;
            }
            _settingsWindow.Activate();
            return;
        }

        _settingsWindow = new SettingsWindow(_config, SaveAndApplyConfig, ExitApplication);
        if (_latestSnapshot is not null)
        {
            _settingsWindow.UpdateLiveStatus(_latestSnapshot);
        }
        _settingsWindow.Closed += (_, _) => _settingsWindow = null;
        _settingsWindow.Show();
        _settingsWindow.Activate();
    }

    private void ExitApplication()
    {
        Dispose();
        _shutdownApp();
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;

        if (_settingsWindow is not null)
        {
            _settingsWindow.Close();
            _settingsWindow = null;
        }

        _notifyIcon.Visible = false;
        _engine.StatusUpdated -= OnEngineStatusUpdated;
        _engine.Dispose();

        _notifyIcon.Dispose();
        _iconIdle.Dispose();
        _iconActive.Dispose();
        _iconDisabled.Dispose();
    }
}
