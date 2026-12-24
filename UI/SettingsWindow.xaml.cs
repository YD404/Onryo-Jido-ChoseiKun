using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Runtime.CompilerServices;
using System.Windows;
using System.Windows.Input;
using AutoDuck.Audio;
using AutoDuck.Engine;
using AutoDuck.Models;
using AutoDuck.Utils;
using Wpf.Ui.Appearance;
using Wpf.Ui.Controls;

namespace AutoDuck.UI;

public sealed class AudioSessionRow : INotifyPropertyChanged
{
    private double _peakPercent;
    private string _peakText = "0%";
    private string _volumeText = "100%";
    private string _roleText = string.Empty;
    private bool _canAddTrigger = true;
    private bool _canAddExcluded = true;

    public required string Key { get; init; }
    public required string ProcessName { get; init; }

    public double PeakPercent
    {
        get => _peakPercent;
        set
        {
            if (Math.Abs(_peakPercent - value) < 0.2) return;
            _peakPercent = value;
            OnPropertyChanged();
        }
    }

    public string PeakText
    {
        get => _peakText;
        set
        {
            if (_peakText == value) return;
            _peakText = value;
            OnPropertyChanged();
        }
    }

    public string VolumeText
    {
        get => _volumeText;
        set
        {
            if (_volumeText == value) return;
            _volumeText = value;
            OnPropertyChanged();
        }
    }

    public string RoleText
    {
        get => _roleText;
        set
        {
            if (_roleText == value) return;
            _roleText = value;
            OnPropertyChanged();
        }
    }

    public bool CanAddTrigger
    {
        get => _canAddTrigger;
        set
        {
            if (_canAddTrigger == value) return;
            _canAddTrigger = value;
            OnPropertyChanged();
        }
    }

    public bool CanAddExcluded
    {
        get => _canAddExcluded;
        set
        {
            if (_canAddExcluded == value) return;
            _canAddExcluded = value;
            OnPropertyChanged();
        }
    }

    public event PropertyChangedEventHandler? PropertyChanged;

    private void OnPropertyChanged([CallerMemberName] string? propertyName = null)
    {
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));
    }
}

public partial class SettingsWindow : FluentWindow
{
    private readonly Action<AppConfig> _onSave;
    private readonly Action _onExit;
    private readonly ObservableCollection<AudioSessionRow> _sessionRows = new();
    private readonly ObservableCollection<string> _triggerItems = new();
    private readonly ObservableCollection<string> _excludedItems = new();

    private AppConfig _workingConfig;

    public SettingsWindow(AppConfig currentConfig, Action<AppConfig> onSave, Action onExit)
    {
        _workingConfig = currentConfig.Clone();
        _workingConfig.RunAtStartup = StartupManager.IsRegistered();
        _onSave = onSave;
        _onExit = onExit;

        InitializeComponent();

        SystemThemeWatcher.Watch(this);

        SessionsItemsControl.ItemsSource = _sessionRows;
        TriggerListControl.ItemsSource = _triggerItems;
        ExcludedListControl.ItemsSource = _excludedItems;

        LoadConfigToControls();
    }

    private void LoadConfigToControls()
    {
        EnabledToggle.IsChecked = _workingConfig.Enabled;
        ModeDuckRadio.IsChecked = _workingConfig.ActionMode == DuckActionMode.DuckVolume;
        ModePauseRadio.IsChecked = _workingConfig.ActionMode == DuckActionMode.PauseMedia;
        FallbackDuckToggle.IsChecked = _workingConfig.FallbackToDuckWhenNoSmtc;

        DuckRatioSlider.Value = Math.Clamp(Math.Round(_workingConfig.DuckVolumeRatio * 100), 0, 80);
        DuckRatioText.Text = $"{(int)DuckRatioSlider.Value}%";

        ThresholdSlider.Value = Math.Clamp(Math.Round(_workingConfig.PeakThreshold * 1000), 1, 100);
        ThresholdText.Text = $"{ThresholdSlider.Value / 10.0:F1}%";

        HoldMsBox.Value = _workingConfig.ReleaseHoldMs;
        AttackMsBox.Value = _workingConfig.AttackDelayMs;
        FadeDownBox.Value = _workingConfig.FadeDownMs;
        FadeUpBox.Value = _workingConfig.FadeUpMs;

        UseActiveToggle.IsChecked = _workingConfig.UseSessionActiveForTrigger;
        IgnoreSystemToggle.IsChecked = _workingConfig.IgnoreSystemSounds;
        StartupToggle.IsChecked = _workingConfig.RunAtStartup;

        SyncProcessLists();
    }

    public void UpdateLiveStatus(EngineStatusSnapshot snapshot)
    {
        if (!IsLoaded) return;

        LiveStatusText.Text = snapshot.State switch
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

        StatusIcon.Symbol = snapshot.State switch
        {
            EngineState.Disabled => SymbolRegular.PauseCircle20,
            EngineState.Active or EngineState.ReleaseHolding => SymbolRegular.Speaker120,
            _ => SymbolRegular.CheckmarkCircle20
        };

        // 既存行のプロパティのみ更新し、リスト再構築による点滅を防ぐ
        var incoming = snapshot.Sessions
            .Where(s => !s.IsSystemSounds)
            .GroupBy(s => string.IsNullOrWhiteSpace(s.ProcessName) ? $"pid:{s.ProcessId}" : s.ProcessName, StringComparer.OrdinalIgnoreCase)
            .Select(g => new
            {
                Key = g.Key.ToLowerInvariant(),
                ProcessName = g.Key,
                Peak = g.Max(x => x.PeakValue),
                Volume = g.Average(x => x.MasterVolume)
            })
            .OrderBy(x => x.ProcessName, StringComparer.OrdinalIgnoreCase)
            .ToList();

        var incomingKeys = new HashSet<string>(incoming.Select(x => x.Key), StringComparer.OrdinalIgnoreCase);

        for (var i = _sessionRows.Count - 1; i >= 0; i--)
        {
            if (!incomingKeys.Contains(_sessionRows[i].Key))
            {
                _sessionRows.RemoveAt(i);
            }
        }

        foreach (var item in incoming)
        {
            var existing = _sessionRows.FirstOrDefault(r => string.Equals(r.Key, item.Key, StringComparison.OrdinalIgnoreCase));
            var peakPct = Math.Clamp(item.Peak * 100.0, 0.0, 100.0);
            var peakText = $"{peakPct:F0}%";
            var volText = $"{item.Volume * 100.0:F0}%";
            var role = DetermineRoleLabel(item.ProcessName);
            var canAddTrigger = !_workingConfig.TriggerProcesses.Contains(item.ProcessName, StringComparer.OrdinalIgnoreCase);
            var canAddExcluded = !_workingConfig.ExcludedProcesses.Contains(item.ProcessName, StringComparer.OrdinalIgnoreCase);

            if (existing is not null)
            {
                existing.PeakPercent = peakPct;
                existing.PeakText = peakText;
                existing.VolumeText = volText;
                existing.RoleText = role;
                existing.CanAddTrigger = canAddTrigger;
                existing.CanAddExcluded = canAddExcluded;
            }
            else
            {
                _sessionRows.Add(new AudioSessionRow
                {
                    Key = item.Key,
                    ProcessName = item.ProcessName,
                    PeakPercent = peakPct,
                    PeakText = peakText,
                    VolumeText = volText,
                    RoleText = role,
                    CanAddTrigger = canAddTrigger,
                    CanAddExcluded = canAddExcluded
                });
            }
        }

        EmptySessionsText.Visibility = _sessionRows.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    private string DetermineRoleLabel(string procName)
    {
        if (_workingConfig.TriggerProcesses.Contains(procName, StringComparer.OrdinalIgnoreCase))
        {
            return "他を下げる";
        }

        return _workingConfig.ExcludedProcesses.Contains(procName, StringComparer.OrdinalIgnoreCase)
            ? "下げない"
            : "対象";
    }

    private void SyncProcessLists()
    {
        _triggerItems.Clear();
        foreach (var p in _workingConfig.TriggerProcesses)
        {
            _triggerItems.Add(p);
        }

        _excludedItems.Clear();
        foreach (var p in _workingConfig.ExcludedProcesses)
        {
            _excludedItems.Add(p);
        }

        foreach (var row in _sessionRows)
        {
            row.RoleText = DetermineRoleLabel(row.ProcessName);
            row.CanAddTrigger = !_workingConfig.TriggerProcesses.Contains(row.ProcessName, StringComparer.OrdinalIgnoreCase);
            row.CanAddExcluded = !_workingConfig.ExcludedProcesses.Contains(row.ProcessName, StringComparer.OrdinalIgnoreCase);
        }
    }

    private void DuckRatioSlider_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (DuckRatioText is not null)
        {
            DuckRatioText.Text = $"{(int)Math.Round(e.NewValue)}%";
        }
    }

    private void ThresholdSlider_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (ThresholdText is not null)
        {
            ThresholdText.Text = $"{e.NewValue / 10.0:F1}%";
        }
    }

    private void AddSessionToTrigger_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not FrameworkElement { Tag: string proc }) return;
        AddNormalizedProcess(proc, _workingConfig.TriggerProcesses);
    }

    private void AddSessionToExcluded_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not FrameworkElement { Tag: string proc }) return;
        AddNormalizedProcess(proc, _workingConfig.ExcludedProcesses);
    }

    private void AddTrigger_Click(object sender, RoutedEventArgs e)
    {
        AddNormalizedProcess(TriggerInput.Text, _workingConfig.TriggerProcesses);
        TriggerInput.Clear();
    }

    private void TriggerInput_KeyDown(object sender, System.Windows.Input.KeyEventArgs e)
    {
        if (e.Key == Key.Enter)
        {
            AddNormalizedProcess(TriggerInput.Text, _workingConfig.TriggerProcesses);
            TriggerInput.Clear();
        }
    }

    private void RemoveTrigger_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not FrameworkElement { Tag: string proc }) return;
        _workingConfig.TriggerProcesses.RemoveAll(x => string.Equals(x, proc, StringComparison.OrdinalIgnoreCase));
        SyncProcessLists();
    }

    private void AddExcluded_Click(object sender, RoutedEventArgs e)
    {
        AddNormalizedProcess(ExcludedInput.Text, _workingConfig.ExcludedProcesses);
        ExcludedInput.Clear();
    }

    private void ExcludedInput_KeyDown(object sender, System.Windows.Input.KeyEventArgs e)
    {
        if (e.Key == Key.Enter)
        {
            AddNormalizedProcess(ExcludedInput.Text, _workingConfig.ExcludedProcesses);
            ExcludedInput.Clear();
        }
    }

    private void RemoveExcluded_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not FrameworkElement { Tag: string proc }) return;
        _workingConfig.ExcludedProcesses.RemoveAll(x => string.Equals(x, proc, StringComparison.OrdinalIgnoreCase));
        SyncProcessLists();
    }

    private void AddNormalizedProcess(string raw, List<string> targetList)
    {
        var normalized = AppConfig.NormalizeProcessName(raw);
        if (string.IsNullOrWhiteSpace(normalized) || normalized.StartsWith("pid:", StringComparison.Ordinal))
        {
            return;
        }

        if (!targetList.Contains(normalized, StringComparer.OrdinalIgnoreCase))
        {
            targetList.Add(normalized);
            SyncProcessLists();
        }
    }

    private async void SaveButton_Click(object sender, RoutedEventArgs e)
    {
        _workingConfig.Enabled = EnabledToggle.IsChecked == true;
        _workingConfig.ActionMode = ModePauseRadio.IsChecked == true ? DuckActionMode.PauseMedia : DuckActionMode.DuckVolume;
        _workingConfig.FallbackToDuckWhenNoSmtc = FallbackDuckToggle.IsChecked == true;
        _workingConfig.DuckVolumeRatio = (float)(DuckRatioSlider.Value / 100.0);
        _workingConfig.PeakThreshold = (float)(ThresholdSlider.Value / 1000.0);
        _workingConfig.ReleaseHoldMs = (int)Math.Round(HoldMsBox.Value ?? 1500);
        _workingConfig.AttackDelayMs = (int)Math.Round(AttackMsBox.Value ?? 0);
        _workingConfig.FadeDownMs = (int)Math.Round(FadeDownBox.Value ?? 120);
        _workingConfig.FadeUpMs = (int)Math.Round(FadeUpBox.Value ?? 450);
        _workingConfig.UseSessionActiveForTrigger = UseActiveToggle.IsChecked == true;
        _workingConfig.IgnoreSystemSounds = IgnoreSystemToggle.IsChecked == true;
        _workingConfig.RunAtStartup = StartupToggle.IsChecked == true;

        _onSave(_workingConfig.Clone());

        SavedNoticeText.Opacity = 1;
        await Task.Delay(1800);
        if (IsLoaded)
        {
            SavedNoticeText.Opacity = 0;
        }
    }

    private void ResetButton_Click(object sender, RoutedEventArgs e)
    {
        _workingConfig = new AppConfig();
        LoadConfigToControls();
    }

    private void ExitButton_Click(object sender, RoutedEventArgs e)
    {
        _onExit();
    }
}
