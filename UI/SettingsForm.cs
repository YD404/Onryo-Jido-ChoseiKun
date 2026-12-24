using AutoDuck.Audio;
using AutoDuck.Engine;
using AutoDuck.Models;
using AutoDuck.Utils;

namespace AutoDuck.UI;

public sealed class SettingsForm : Form
{
    private static readonly Color BgWindow = Color.FromArgb(250, 250, 250);
    private static readonly Color BgCard = Color.FromArgb(255, 255, 255);
    private static readonly Color BorderColor = Color.FromArgb(212, 212, 212);
    private static readonly Color TextPrimary = Color.FromArgb(23, 23, 23);
    private static readonly Color TextSecondary = Color.FromArgb(82, 82, 82);
    private static readonly Color AccentDark = Color.FromArgb(23, 23, 23);

    private readonly Action<AppConfig> _onSave;
    private AppConfig _workingConfig;

    private readonly Label _liveStatusLabel;
    private readonly ListView _sessionListView;
    private readonly ListBox _triggerListBox;
    private readonly TextBox _triggerInput;
    private readonly RadioButton _scopeAllRadio;
    private readonly RadioButton _scopeListedRadio;
    private readonly Label _secondaryListHeader;
    private readonly ListBox _secondaryListBox;
    private readonly TextBox _secondaryInput;

    private readonly CheckBox _enabledCheck;
    private readonly RadioButton _modeDuckRadio;
    private readonly RadioButton _modePauseRadio;
    private readonly CheckBox _fallbackDuckCheck;
    private readonly CheckBox _useActiveCheck;
    private readonly CheckBox _ignoreSystemCheck;
    private readonly CheckBox _startupCheck;

    private readonly TrackBar _duckRatioBar;
    private readonly Label _duckRatioValue;
    private readonly TrackBar _thresholdBar;
    private readonly Label _thresholdValue;
    private readonly NumericUpDown _holdMsInput;
    private readonly NumericUpDown _attackMsInput;
    private readonly NumericUpDown _fadeDownInput;
    private readonly NumericUpDown _fadeUpInput;

    public SettingsForm(AppConfig currentConfig, Action<AppConfig> onSave)
    {
        _workingConfig = currentConfig.Clone();
        _workingConfig.RunAtStartup = StartupManager.IsRegistered();
        _onSave = onSave;

        Text = "AutoDuck 設定";
        Size = new Size(860, 720);
        MinimumSize = new Size(820, 680);
        StartPosition = FormStartPosition.CenterScreen;
        BackColor = BgWindow;
        ForeColor = TextPrimary;
        Font = new Font("Yu Gothic UI", 9.5f, FontStyle.Regular);

        var root = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 1,
            RowCount = 4,
            Padding = new Padding(16, 14, 16, 14),
            BackColor = BgWindow
        };
        root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        root.RowStyles.Add(new RowStyle(SizeType.Percent, 36f));
        root.RowStyles.Add(new RowStyle(SizeType.Percent, 64f));
        root.RowStyles.Add(new RowStyle(SizeType.AutoSize));

        // 1. ヘッダー＆状態表示
        var headerPanel = new Panel { Dock = DockStyle.Fill, Height = 44, BackColor = BgCard, Padding = new Padding(12, 8, 12, 8) };
        headerPanel.Paint += DrawCardBorder;

        var titleLabel = new Label
        {
            Text = "AutoDuck",
            Font = new Font("Yu Gothic UI", 12f, FontStyle.Bold),
            ForeColor = TextPrimary,
            AutoSize = true,
            Location = new Point(12, 10)
        };
        _liveStatusLabel = new Label
        {
            Text = "状態: 待機中",
            ForeColor = TextSecondary,
            AutoSize = true,
            Location = new Point(130, 13)
        };
        _enabledCheck = new CheckBox
        {
            Text = "自動制御を有効にする",
            AutoSize = true,
            Checked = _workingConfig.Enabled,
            Anchor = AnchorStyles.Top | AnchorStyles.Right,
            Location = new Point(640, 11)
        };
        headerPanel.Controls.Add(titleLabel);
        headerPanel.Controls.Add(_liveStatusLabel);
        headerPanel.Controls.Add(_enabledCheck);
        root.Controls.Add(headerPanel, 0, 0);

        // 2. 起動中の音声アプリ一覧（ライブ監視）
        var sessionCard = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 1,
            RowCount = 3,
            Margin = new Padding(0, 10, 0, 10),
            Padding = new Padding(12),
            BackColor = BgCard
        };
        sessionCard.Paint += DrawCardBorder;
        sessionCard.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        sessionCard.RowStyles.Add(new RowStyle(SizeType.Percent, 100f));
        sessionCard.RowStyles.Add(new RowStyle(SizeType.AutoSize));

        sessionCard.Controls.Add(new Label
        {
            Text = "現在の音声セッション（選択して監視対象または除外・制御対象へ追加）",
            ForeColor = TextSecondary,
            AutoSize = true,
            Margin = new Padding(0, 0, 0, 6)
        }, 0, 0);

        _sessionListView = new ListView
        {
            Dock = DockStyle.Fill,
            View = View.Details,
            FullRowSelect = true,
            MultiSelect = false,
            GridLines = true,
            BorderStyle = BorderStyle.FixedSingle,
            BackColor = BgWindow,
            ForeColor = TextPrimary
        };
        _sessionListView.Columns.Add("プロセス名", 210);
        _sessionListView.Columns.Add("状態", 90);
        _sessionListView.Columns.Add("出力レベル", 150);
        _sessionListView.Columns.Add("現在の音量", 100);
        _sessionListView.Columns.Add("役割", 180);
        sessionCard.Controls.Add(_sessionListView, 0, 1);

        var sessionBtnBar = new FlowLayoutPanel
        {
            Dock = DockStyle.Fill,
            AutoSize = true,
            FlowDirection = FlowDirection.LeftToRight,
            Margin = new Padding(0, 8, 0, 0)
        };
        var addToTriggerBtn = CreateSecondaryButton("選択アプリを監視対象に追加");
        addToTriggerBtn.Click += (_, _) => AddSelectedSessionToTrigger();
        var addToSecondaryBtn = CreateSecondaryButton("選択アプリを右のリストに追加");
        addToSecondaryBtn.Click += (_, _) => AddSelectedSessionToSecondary();
        sessionBtnBar.Controls.Add(addToTriggerBtn);
        sessionBtnBar.Controls.Add(addToSecondaryBtn);
        sessionCard.Controls.Add(sessionBtnBar, 0, 2);

        root.Controls.Add(sessionCard, 0, 1);

        // 3. 中段：リスト設定（左・中）と動作詳細（右）
        var mainGrid = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 3,
            RowCount = 1,
            Margin = new Padding(0),
            BackColor = BgWindow
        };
        mainGrid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 30f));
        mainGrid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 30f));
        mainGrid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 40f));

        // 3-1. 監視対象（トリガー）カード
        var triggerCard = CreateCardLayout();
        triggerCard.Margin = new Padding(0, 0, 8, 0);
        triggerCard.Controls.Add(CreateSectionHeader("監視対象アプリ（発音側）"), 0, 0);
        _triggerListBox = new ListBox
        {
            Dock = DockStyle.Fill,
            BorderStyle = BorderStyle.FixedSingle,
            BackColor = BgWindow,
            ForeColor = TextPrimary
        };
        triggerCard.Controls.Add(_triggerListBox, 0, 1);

        var triggerEditPanel = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, AutoSize = true, Margin = new Padding(0, 6, 0, 0) };
        triggerEditPanel.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100f));
        triggerEditPanel.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        _triggerInput = new TextBox { Dock = DockStyle.Fill, PlaceholderText = "例: aviutl" };
        var triggerAddBtn = CreateSecondaryButton("追加");
        triggerAddBtn.Click += (_, _) => AddProcessToList(_triggerInput, _workingConfig.TriggerProcesses, RefreshProcessLists);
        triggerEditPanel.Controls.Add(_triggerInput, 0, 0);
        triggerEditPanel.Controls.Add(triggerAddBtn, 1, 0);
        triggerCard.Controls.Add(triggerEditPanel, 0, 2);

        var triggerDelBtn = CreateSecondaryButton("選択を削除");
        triggerDelBtn.Dock = DockStyle.Fill;
        triggerDelBtn.Margin = new Padding(0, 4, 0, 0);
        triggerDelBtn.Click += (_, _) => RemoveSelectedFromList(_triggerListBox, _workingConfig.TriggerProcesses, RefreshProcessLists);
        triggerCard.Controls.Add(triggerDelBtn, 0, 3);
        mainGrid.Controls.Add(triggerCard, 0, 0);

        // 3-2. 制御対象／除外リストカード
        var targetCard = CreateCardLayout();
        targetCard.Margin = new Padding(0, 0, 8, 0);

        var scopePanel = new FlowLayoutPanel { Dock = DockStyle.Fill, AutoSize = true, FlowDirection = FlowDirection.TopDown };
        _scopeAllRadio = new RadioButton { Text = "監視対象以外の全アプリを制御", AutoSize = true, Checked = _workingConfig.TargetScope == TargetScopeMode.AllExceptExcluded };
        _scopeListedRadio = new RadioButton { Text = "指定したアプリだけを制御", AutoSize = true, Checked = _workingConfig.TargetScope == TargetScopeMode.OnlyListedTargets };
        _scopeAllRadio.CheckedChanged += (_, _) => OnScopeChanged();
        _scopeListedRadio.CheckedChanged += (_, _) => OnScopeChanged();
        _secondaryListHeader = CreateSectionHeader("除外リスト（制御しないアプリ）");
        _secondaryListHeader.Margin = new Padding(0, 6, 0, 2);
        scopePanel.Controls.Add(_scopeAllRadio);
        scopePanel.Controls.Add(_scopeListedRadio);
        scopePanel.Controls.Add(_secondaryListHeader);
        targetCard.Controls.Add(scopePanel, 0, 0);

        _secondaryListBox = new ListBox
        {
            Dock = DockStyle.Fill,
            BorderStyle = BorderStyle.FixedSingle,
            BackColor = BgWindow,
            ForeColor = TextPrimary
        };
        targetCard.Controls.Add(_secondaryListBox, 0, 1);

        var secEditPanel = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, AutoSize = true, Margin = new Padding(0, 6, 0, 0) };
        secEditPanel.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100f));
        secEditPanel.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        _secondaryInput = new TextBox { Dock = DockStyle.Fill, PlaceholderText = "例: discord" };
        var secAddBtn = CreateSecondaryButton("追加");
        secAddBtn.Click += (_, _) => AddProcessToList(_secondaryInput, GetActiveSecondaryList(), RefreshProcessLists);
        secEditPanel.Controls.Add(_secondaryInput, 0, 0);
        secEditPanel.Controls.Add(secAddBtn, 1, 0);
        targetCard.Controls.Add(secEditPanel, 0, 2);

        var secDelBtn = CreateSecondaryButton("選択を削除");
        secDelBtn.Dock = DockStyle.Fill;
        secDelBtn.Margin = new Padding(0, 4, 0, 0);
        secDelBtn.Click += (_, _) => RemoveSelectedFromList(_secondaryListBox, GetActiveSecondaryList(), RefreshProcessLists);
        targetCard.Controls.Add(secDelBtn, 0, 3);
        mainGrid.Controls.Add(targetCard, 1, 0);

        // 3-3. 動作詳細カード
        var behaviorCard = new Panel
        {
            Dock = DockStyle.Fill,
            BackColor = BgCard,
            Padding = new Padding(12),
            AutoScroll = true
        };
        behaviorCard.Paint += DrawCardBorder;

        var behaviorStack = new TableLayoutPanel
        {
            Dock = DockStyle.Top,
            AutoSize = true,
            ColumnCount = 2
        };
        behaviorStack.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 60f));
        behaviorStack.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 40f));

        var row = 0;
        var modeHeader = CreateSectionHeader("動作モード");
        behaviorStack.Controls.Add(modeHeader, 0, row);
        behaviorStack.SetColumnSpan(modeHeader, 2);
        row++;

        _modeDuckRadio = new RadioButton { Text = "他アプリの音量を下げる", AutoSize = true, Checked = _workingConfig.ActionMode == DuckActionMode.DuckVolume };
        _modePauseRadio = new RadioButton { Text = "メディアを一時停止・再開する", AutoSize = true, Checked = _workingConfig.ActionMode == DuckActionMode.PauseMedia };
        behaviorStack.Controls.Add(_modeDuckRadio, 0, row);
        behaviorStack.SetColumnSpan(_modeDuckRadio, 2);
        row++;
        behaviorStack.Controls.Add(_modePauseRadio, 0, row);
        behaviorStack.SetColumnSpan(_modePauseRadio, 2);
        row++;

        _fallbackDuckCheck = new CheckBox
        {
            Text = "一時停止できないアプリは音量低下を使う",
            AutoSize = true,
            Checked = _workingConfig.FallbackToDuckWhenNoSmtc,
            Margin = new Padding(14, 2, 0, 8)
        };
        behaviorStack.Controls.Add(_fallbackDuckCheck, 0, row);
        behaviorStack.SetColumnSpan(_fallbackDuckCheck, 2);
        row++;

        // 下げ幅スライダー
        _duckRatioValue = new Label { AutoSize = true, TextAlign = ContentAlignment.MiddleRight, Dock = DockStyle.Fill, ForeColor = TextSecondary };
        behaviorStack.Controls.Add(new Label { Text = "音量低下の倍率", AutoSize = true, Margin = new Padding(0, 4, 0, 0) }, 0, row);
        behaviorStack.Controls.Add(_duckRatioValue, 1, row);
        row++;

        _duckRatioBar = new TrackBar
        {
            Minimum = 0,
            Maximum = 80,
            TickFrequency = 10,
            Value = Math.Clamp((int)Math.Round(_workingConfig.DuckVolumeRatio * 100), 0, 80),
            Dock = DockStyle.Fill,
            Height = 30
        };
        _duckRatioBar.ValueChanged += (_, _) => _duckRatioValue.Text = $"元の {_duckRatioBar.Value}%";
        _duckRatioValue.Text = $"元の {_duckRatioBar.Value}%";
        behaviorStack.Controls.Add(_duckRatioBar, 0, row);
        behaviorStack.SetColumnSpan(_duckRatioBar, 2);
        row++;

        // ピーク閾値スライダー（0.1%〜10.0%、値 1〜100）
        _thresholdValue = new Label { AutoSize = true, TextAlign = ContentAlignment.MiddleRight, Dock = DockStyle.Fill, ForeColor = TextSecondary };
        behaviorStack.Controls.Add(new Label { Text = "検知する音量しきい値", AutoSize = true, Margin = new Padding(0, 4, 0, 0) }, 0, row);
        behaviorStack.Controls.Add(_thresholdValue, 1, row);
        row++;

        _thresholdBar = new TrackBar
        {
            Minimum = 1,
            Maximum = 100,
            TickFrequency = 10,
            Value = Math.Clamp((int)Math.Round(_workingConfig.PeakThreshold * 1000), 1, 100),
            Dock = DockStyle.Fill,
            Height = 30
        };
        _thresholdBar.ValueChanged += (_, _) => _thresholdValue.Text = $"{_thresholdBar.Value / 10.0:F1}%";
        _thresholdValue.Text = $"{_thresholdBar.Value / 10.0:F1}%";
        behaviorStack.Controls.Add(_thresholdBar, 0, row);
        behaviorStack.SetColumnSpan(_thresholdBar, 2);
        row++;

        // 数値パラメータ群
        _holdMsInput = CreateNumeric(100, 10000, 100, _workingConfig.ReleaseHoldMs);
        AddNumericRow(behaviorStack, ref row, "復帰待機時間 (ms)", _holdMsInput);

        _attackMsInput = CreateNumeric(0, 2000, 50, _workingConfig.AttackDelayMs);
        AddNumericRow(behaviorStack, ref row, "開始遅延 (ms)", _attackMsInput);

        _fadeDownInput = CreateNumeric(0, 2000, 20, _workingConfig.FadeDownMs);
        AddNumericRow(behaviorStack, ref row, "下げるフェード (ms)", _fadeDownInput);

        _fadeUpInput = CreateNumeric(0, 3000, 50, _workingConfig.FadeUpMs);
        AddNumericRow(behaviorStack, ref row, "戻すフェード (ms)", _fadeUpInput);

        _useActiveCheck = new CheckBox
        {
            Text = "無音でも再生セッション有効中は作動",
            AutoSize = true,
            Checked = _workingConfig.UseSessionActiveForTrigger,
            Margin = new Padding(0, 6, 0, 2)
        };
        behaviorStack.Controls.Add(_useActiveCheck, 0, row);
        behaviorStack.SetColumnSpan(_useActiveCheck, 2);
        row++;

        _ignoreSystemCheck = new CheckBox
        {
            Text = "Windowsシステム音は下げない",
            AutoSize = true,
            Checked = _workingConfig.IgnoreSystemSounds,
            Margin = new Padding(0, 2, 0, 2)
        };
        behaviorStack.Controls.Add(_ignoreSystemCheck, 0, row);
        behaviorStack.SetColumnSpan(_ignoreSystemCheck, 2);
        row++;

        _startupCheck = new CheckBox
        {
            Text = "Windows起動時に自動で常駐する",
            AutoSize = true,
            Checked = _workingConfig.RunAtStartup,
            Margin = new Padding(0, 2, 0, 4)
        };
        behaviorStack.Controls.Add(_startupCheck, 0, row);
        behaviorStack.SetColumnSpan(_startupCheck, 2);

        behaviorCard.Controls.Add(behaviorStack);
        mainGrid.Controls.Add(behaviorCard, 2, 0);
        root.Controls.Add(mainGrid, 0, 2);

        // 4. 下段ボタンバー
        var footer = new FlowLayoutPanel
        {
            Dock = DockStyle.Fill,
            FlowDirection = FlowDirection.RightToLeft,
            AutoSize = true,
            Margin = new Padding(0, 10, 0, 0)
        };

        var saveBtn = CreatePrimaryButton("保存して適用");
        saveBtn.Click += (_, _) => SaveChanges();

        var closeBtn = CreateSecondaryButton("閉じる");
        closeBtn.Click += (_, _) => Close();

        var resetBtn = CreateSecondaryButton("初期設定に戻す");
        resetBtn.Click += (_, _) => ResetDefaults();

        footer.Controls.Add(saveBtn);
        footer.Controls.Add(closeBtn);
        footer.Controls.Add(resetBtn);
        root.Controls.Add(footer, 0, 3);

        Controls.Add(root);

        OnScopeChanged();
        RefreshProcessLists();
    }

    public void UpdateLiveStatus(EngineStatusSnapshot snapshot)
    {
        if (IsDisposed) return;

        _liveStatusLabel.Text = snapshot.State switch
        {
            EngineState.Disabled => "状態: 停止中",
            EngineState.Idle => "状態: 待機中",
            EngineState.AttackWaiting => "状態: 検知中",
            EngineState.Active => snapshot.IsMediaPaused
                ? $"状態: 一時停止中（トリガー: {snapshot.ActiveTriggerProcess}）"
                : $"状態: 音量低下中（トリガー: {snapshot.ActiveTriggerProcess}）",
            EngineState.ReleaseHolding => "状態: 復帰待機中",
            _ => "状態: 待機中"
        };

        var selectedProc = _sessionListView.SelectedItems.Count > 0
            ? _sessionListView.SelectedItems[0].Text
            : null;

        _sessionListView.BeginUpdate();
        try
        {
            _sessionListView.Items.Clear();
            foreach (var s in snapshot.Sessions.OrderByDescending(x => x.PeakValue).ThenBy(x => x.ProcessName))
            {
                if (s.IsSystemSounds) continue;
                var procName = string.IsNullOrWhiteSpace(s.ProcessName) ? $"PID:{s.ProcessId}" : s.ProcessName;
                var role = DetermineRoleLabel(procName);
                var barCount = (int)Math.Round(Math.Clamp(s.PeakValue, 0f, 1f) * 10);
                var meterText = $"{new string('|', barCount)}{new string('.', 10 - barCount)} {s.PeakValue * 100:F1}%";

                var item = new ListViewItem(procName);
                item.SubItems.Add(s.IsActive ? "Active" : "Inactive");
                item.SubItems.Add(meterText);
                item.SubItems.Add($"{s.MasterVolume * 100:F0}%");
                item.SubItems.Add(role);

                if (selectedProc is not null && string.Equals(procName, selectedProc, StringComparison.OrdinalIgnoreCase))
                {
                    item.Selected = true;
                }

                _sessionListView.Items.Add(item);
            }
        }
        finally
        {
            _sessionListView.EndUpdate();
        }
    }

    private string DetermineRoleLabel(string procName)
    {
        if (_workingConfig.TriggerProcesses.Contains(procName, StringComparer.OrdinalIgnoreCase))
        {
            return "監視対象";
        }

        if (_workingConfig.TargetScope == TargetScopeMode.AllExceptExcluded)
        {
            return _workingConfig.ExcludedProcesses.Contains(procName, StringComparer.OrdinalIgnoreCase)
                ? "除外"
                : "制御対象";
        }

        return _workingConfig.TargetProcesses.Contains(procName, StringComparer.OrdinalIgnoreCase)
            ? "制御対象"
            : "対象外";
    }

    private void OnScopeChanged()
    {
        _workingConfig.TargetScope = _scopeAllRadio.Checked
            ? TargetScopeMode.AllExceptExcluded
            : TargetScopeMode.OnlyListedTargets;

        if (_workingConfig.TargetScope == TargetScopeMode.AllExceptExcluded)
        {
            _secondaryListHeader.Text = "除外リスト（制御しないアプリ）";
            _secondaryInput.PlaceholderText = "例: discord";
        }
        else
        {
            _secondaryListHeader.Text = "制御対象リスト（下げるアプリ）";
            _secondaryInput.PlaceholderText = "例: firefox";
        }

        RefreshProcessLists();
    }

    private List<string> GetActiveSecondaryList()
    {
        return _workingConfig.TargetScope == TargetScopeMode.AllExceptExcluded
            ? _workingConfig.ExcludedProcesses
            : _workingConfig.TargetProcesses;
    }

    private void RefreshProcessLists()
    {
        _triggerListBox.Items.Clear();
        foreach (var item in _workingConfig.TriggerProcesses)
        {
            _triggerListBox.Items.Add(item);
        }

        _secondaryListBox.Items.Clear();
        foreach (var item in GetActiveSecondaryList())
        {
            _secondaryListBox.Items.Add(item);
        }
    }

    private void AddSelectedSessionToTrigger()
    {
        if (_sessionListView.SelectedItems.Count == 0) return;
        var proc = AppConfig.NormalizeProcessName(_sessionListView.SelectedItems[0].Text);
        if (string.IsNullOrWhiteSpace(proc) || proc.StartsWith("pid:", StringComparison.Ordinal)) return;

        if (!_workingConfig.TriggerProcesses.Contains(proc, StringComparer.OrdinalIgnoreCase))
        {
            _workingConfig.TriggerProcesses.Add(proc);
            RefreshProcessLists();
        }
    }

    private void AddSelectedSessionToSecondary()
    {
        if (_sessionListView.SelectedItems.Count == 0) return;
        var proc = AppConfig.NormalizeProcessName(_sessionListView.SelectedItems[0].Text);
        if (string.IsNullOrWhiteSpace(proc) || proc.StartsWith("pid:", StringComparison.Ordinal)) return;

        var list = GetActiveSecondaryList();
        if (!list.Contains(proc, StringComparer.OrdinalIgnoreCase))
        {
            list.Add(proc);
            RefreshProcessLists();
        }
    }

    private static void AddProcessToList(TextBox input, List<string> targetList, Action refresh)
    {
        var normalized = AppConfig.NormalizeProcessName(input.Text);
        if (string.IsNullOrWhiteSpace(normalized)) return;

        if (!targetList.Contains(normalized, StringComparer.OrdinalIgnoreCase))
        {
            targetList.Add(normalized);
            refresh();
        }
        input.Clear();
    }

    private static void RemoveSelectedFromList(ListBox listBox, List<string> targetList, Action refresh)
    {
        if (listBox.SelectedItem is not string selected) return;
        targetList.RemoveAll(x => string.Equals(x, selected, StringComparison.OrdinalIgnoreCase));
        refresh();
    }

    private void SaveChanges()
    {
        _workingConfig.Enabled = _enabledCheck.Checked;
        _workingConfig.ActionMode = _modePauseRadio.Checked ? DuckActionMode.PauseMedia : DuckActionMode.DuckVolume;
        _workingConfig.FallbackToDuckWhenNoSmtc = _fallbackDuckCheck.Checked;
        _workingConfig.TargetScope = _scopeListedRadio.Checked ? TargetScopeMode.OnlyListedTargets : TargetScopeMode.AllExceptExcluded;
        _workingConfig.DuckVolumeRatio = _duckRatioBar.Value / 100f;
        _workingConfig.PeakThreshold = _thresholdBar.Value / 1000f;
        _workingConfig.ReleaseHoldMs = (int)_holdMsInput.Value;
        _workingConfig.AttackDelayMs = (int)_attackMsInput.Value;
        _workingConfig.FadeDownMs = (int)_fadeDownInput.Value;
        _workingConfig.FadeUpMs = (int)_fadeUpInput.Value;
        _workingConfig.UseSessionActiveForTrigger = _useActiveCheck.Checked;
        _workingConfig.IgnoreSystemSounds = _ignoreSystemCheck.Checked;
        _workingConfig.RunAtStartup = _startupCheck.Checked;

        _onSave(_workingConfig.Clone());
        MessageBox.Show(this, "設定を保存し、すぐに反映しました。", "AutoDuck", MessageBoxButtons.OK, MessageBoxIcon.Information);
    }

    private void ResetDefaults()
    {
        _workingConfig = new AppConfig();
        _enabledCheck.Checked = _workingConfig.Enabled;
        _modeDuckRadio.Checked = _workingConfig.ActionMode == DuckActionMode.DuckVolume;
        _modePauseRadio.Checked = _workingConfig.ActionMode == DuckActionMode.PauseMedia;
        _fallbackDuckCheck.Checked = _workingConfig.FallbackToDuckWhenNoSmtc;
        _scopeAllRadio.Checked = _workingConfig.TargetScope == TargetScopeMode.AllExceptExcluded;
        _scopeListedRadio.Checked = _workingConfig.TargetScope == TargetScopeMode.OnlyListedTargets;
        _duckRatioBar.Value = (int)Math.Round(_workingConfig.DuckVolumeRatio * 100);
        _thresholdBar.Value = (int)Math.Round(_workingConfig.PeakThreshold * 1000);
        _holdMsInput.Value = _workingConfig.ReleaseHoldMs;
        _attackMsInput.Value = _workingConfig.AttackDelayMs;
        _fadeDownInput.Value = _workingConfig.FadeDownMs;
        _fadeUpInput.Value = _workingConfig.FadeUpMs;
        _useActiveCheck.Checked = _workingConfig.UseSessionActiveForTrigger;
        _ignoreSystemCheck.Checked = _workingConfig.IgnoreSystemSounds;
        _startupCheck.Checked = _workingConfig.RunAtStartup;
        OnScopeChanged();
        RefreshProcessLists();
    }

    private static TableLayoutPanel CreateCardLayout()
    {
        var panel = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 1,
            RowCount = 4,
            Padding = new Padding(12),
            BackColor = BgCard
        };
        panel.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        panel.RowStyles.Add(new RowStyle(SizeType.Percent, 100f));
        panel.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        panel.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        panel.Paint += DrawCardBorder;
        return panel;
    }

    private static Label CreateSectionHeader(string text)
    {
        return new Label
        {
            Text = text,
            Font = new Font("Yu Gothic UI", 9.5f, FontStyle.Bold),
            ForeColor = TextPrimary,
            AutoSize = true,
            Margin = new Padding(0, 0, 0, 6)
        };
    }

    private static NumericUpDown CreateNumeric(int min, int max, int step, int value)
    {
        return new NumericUpDown
        {
            Minimum = min,
            Maximum = max,
            Increment = step,
            Value = Math.Clamp(value, min, max),
            Dock = DockStyle.Fill,
            TextAlign = HorizontalAlignment.Right
        };
    }

    private static void AddNumericRow(TableLayoutPanel table, ref int row, string labelText, NumericUpDown input)
    {
        table.Controls.Add(new Label
        {
            Text = labelText,
            AutoSize = true,
            Anchor = AnchorStyles.Left,
            Margin = new Padding(0, 4, 0, 4)
        }, 0, row);
        table.Controls.Add(input, 1, row);
        row++;
    }

    private static Button CreatePrimaryButton(string text)
    {
        var btn = new Button
        {
            Text = text,
            AutoSize = true,
            Padding = new Padding(14, 5, 14, 5),
            FlatStyle = FlatStyle.Flat,
            BackColor = AccentDark,
            ForeColor = Color.White,
            Cursor = Cursors.Hand
        };
        btn.FlatAppearance.BorderSize = 0;
        return btn;
    }

    private static Button CreateSecondaryButton(string text)
    {
        var btn = new Button
        {
            Text = text,
            AutoSize = true,
            Padding = new Padding(10, 4, 10, 4),
            FlatStyle = FlatStyle.Flat,
            BackColor = BgWindow,
            ForeColor = TextPrimary,
            Cursor = Cursors.Hand
        };
        btn.FlatAppearance.BorderColor = BorderColor;
        btn.FlatAppearance.BorderSize = 1;
        return btn;
    }

    private static void DrawCardBorder(object? sender, PaintEventArgs e)
    {
        if (sender is not Control c) return;
        using var pen = new Pen(BorderColor, 1f);
        e.Graphics.DrawRectangle(pen, 0, 0, c.Width - 1, c.Height - 1);
    }
}
