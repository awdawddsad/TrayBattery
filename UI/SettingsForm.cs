using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Windows.Forms;
using TrayBattery.Models;
using TrayBattery.Native;
using TrayBattery.Providers;
using TrayBattery.Services;

namespace TrayBattery.UI
{
    public sealed class SettingsForm : Form
    {
        private readonly BatteryMonitorService _monitor;
        private readonly ThemeService _themeService;
        private readonly Font _baseFont;
        private ThemePalette _activePalette;

        private CheckBox _multiIconCheck;
        private CheckBox _useNumericIconCheck;
        private ComboBox _themeCombo;
        private ComboBox _intervalCombo;
        private CheckBox _lowBatteryNotifyCheck;
        private NumericUpDown _thresholdNumeric;
        private CheckBox _autoStartCheck;
        private CheckBox _logitechCheck;
        private CheckBox _razerCheck;
        private CheckBox _sonyCheck;
        private CheckBox _headsetCheck;
        private CheckBox _vendorWirelessCheck;
        private CheckBox _customRuleCheck;
        private ListView _deviceListView;
        private Button _toggleHideBtn;
        private Button _renameBtn;
        private Button _removeBtn;
        private Button _saveBtn;
        private Button _closeBtn;
        private TextBox _inlineRenameBox;
        private DeviceBatteryInfo _inlineRenameDevice;
        private bool _isClosingInlineRename;

        private sealed class IntervalOption
        {
            public string Label { get; set; }
            public int Seconds { get; set; }
            public override string ToString() => Label;
        }

        private sealed class ThemeOption
        {
            public string Label { get; set; }
            public string Value { get; set; }
            public override string ToString() => Label;
        }

        public SettingsForm(BatteryMonitorService monitor, ThemeService themeService)
        {
            _monitor = monitor;
            _themeService = themeService;

            SuspendLayout();
            _baseFont = new Font("Microsoft JhengHei UI", 9.5f);
            Text = "TrayBattery 設定與裝置管理";
            Width = 560;
            Height = 704;
            StartPosition = FormStartPosition.CenterScreen;
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox = false;
            MinimizeBox = false;
            Font = _baseFont;
            UiDrawingHelper.ApplyAppIcon(this);

            BuildLayout();
            UiDrawingHelper.EnableDpiScaling(this);
            ResumeLayout(false);
            PerformLayout();
            UiDrawingHelper.ScaleListViewColumns(_deviceListView, UiDrawingHelper.GetDpiScale(this));
            ApplyTheme();
            LoadState();
            _monitor.DevicesUpdated += OnMonitorDevicesUpdated;
        }

        private void OnMonitorDevicesUpdated(object sender, EventArgs e)
        {
            if (IsDisposed || !IsHandleCreated) return;
            try
            {
                BeginInvoke((Action)(() =>
                {
                    if (IsDisposed || (_inlineRenameBox != null && _inlineRenameBox.Visible)) return;
                    string selectedId = GetSelectedDevice()?.Id;
                    PopulateDevices(selectedId);
                }));
            }
            catch
            {
            }
        }

        private void BuildLayout()
        {
            var generalGroup = new GroupBox
            {
                Text = "一般與通知設定",
                Location = new Point(16, 12),
                Width = 512,
                Height = 226
            };

            _multiIconCheck = new CheckBox
            {
                Text = "多圖示模式（每個無線外設在系統匣各自顯示獨立電量圖示）",
                Location = new Point(16, 26),
                AutoSize = true
            };

            _useNumericIconCheck = new CheckBox
            {
                Text = "單圖示時在系統匣顯示電量數字（取消勾選則顯示簡潔狀態圖示）",
                Location = new Point(16, 54),
                AutoSize = true
            };

            var themeLabel = new Label
            {
                Text = "浮動面板主題：",
                Location = new Point(16, 88),
                AutoSize = true
            };

            _themeCombo = new ComboBox
            {
                Location = new Point(130, 84),
                Width = 150,
                DropDownStyle = ComboBoxStyle.DropDownList
            };
            _themeCombo.Items.Add(new ThemeOption { Label = "深色（預設）", Value = "Dark" });
            _themeCombo.Items.Add(new ThemeOption { Label = "淺色", Value = "Light" });
            _themeCombo.Items.Add(new ThemeOption { Label = "跟隨系統", Value = "System" });

            var intervalLabel = new Label
            {
                Text = "自動更新頻率：",
                Location = new Point(16, 122),
                AutoSize = true
            };

            _intervalCombo = new ComboBox
            {
                Location = new Point(130, 118),
                Width = 150,
                DropDownStyle = ComboBoxStyle.DropDownList
            };
            _intervalCombo.Items.Add(new IntervalOption { Label = "每 1 分鐘", Seconds = 60 });
            _intervalCombo.Items.Add(new IntervalOption { Label = "每 3 分鐘（建議）", Seconds = 180 });
            _intervalCombo.Items.Add(new IntervalOption { Label = "每 5 分鐘", Seconds = 300 });
            _intervalCombo.Items.Add(new IntervalOption { Label = "每 10 分鐘", Seconds = 600 });

            _lowBatteryNotifyCheck = new CheckBox
            {
                Text = "低電量系統通知，當電量低於或等於：",
                Location = new Point(16, 156),
                AutoSize = true
            };

            _thresholdNumeric = new NumericUpDown
            {
                Location = new Point(282, 153),
                Width = 56,
                Minimum = 5,
                Maximum = 50,
                Increment = 5
            };

            var pctUnitLabel = new Label
            {
                Text = "%",
                Location = new Point(344, 156),
                AutoSize = true
            };

            _autoStartCheck = new CheckBox
            {
                Text = "登入 Windows 時自動啟動 TrayBattery",
                Location = new Point(16, 188),
                AutoSize = true
            };

            generalGroup.Controls.Add(_multiIconCheck);
            generalGroup.Controls.Add(_useNumericIconCheck);
            generalGroup.Controls.Add(themeLabel);
            generalGroup.Controls.Add(_themeCombo);
            generalGroup.Controls.Add(intervalLabel);
            generalGroup.Controls.Add(_intervalCombo);
            generalGroup.Controls.Add(_lowBatteryNotifyCheck);
            generalGroup.Controls.Add(_thresholdNumeric);
            generalGroup.Controls.Add(pctUnitLabel);
            generalGroup.Controls.Add(_autoStartCheck);

            var protocolsGroup = new GroupBox
            {
                Text = "品牌電量協定開關（若與官方驅動衝突可單獨關閉）",
                Location = new Point(16, 246),
                Width = 512,
                Height = 118
            };

            _logitechCheck = new CheckBox
            {
                Text = "羅技 HID++ 2.0",
                Location = new Point(16, 24),
                AutoSize = true
            };

            _razerCheck = new CheckBox
            {
                Text = "雷蛇 Razer",
                Location = new Point(158, 24),
                AutoSize = true
            };

            _sonyCheck = new CheckBox
            {
                Text = "Sony PS 手把",
                Location = new Point(288, 24),
                AutoSize = true
            };

            _headsetCheck = new CheckBox
            {
                Text = "電競耳機 (HyperX/SS/Corsair)",
                Location = new Point(16, 52),
                AutoSize = true
            };

            _customRuleCheck = new CheckBox
            {
                Text = "自訂 JSON 規則",
                Location = new Point(248, 52),
                AutoSize = true
            };

            var openRulesDirBtn = new Button
            {
                Text = "規則資料夾",
                Location = new Point(394, 48),
                Width = 104,
                Height = 26,
                FlatStyle = FlatStyle.Flat
            };
            openRulesDirBtn.FlatAppearance.BorderSize = 0;
            openRulesDirBtn.Click += (s, e) =>
            {
                try
                {
                    CustomHidRuleProvider.EnsureSampleFile();
                    Process.Start(new ProcessStartInfo
                    {
                        FileName = CustomHidRuleProvider.GetDefaultDirectory(),
                        UseShellExecute = true
                    });
                }
                catch
                {
                    // Ignore shell launch errors
                }
            };

            _vendorWirelessCheck = new CheckBox
            {
                Text = "ASUS ROG / 2.4G 公版 (VGN / ATK / VXE)",
                Location = new Point(16, 82),
                AutoSize = true
            };

            protocolsGroup.Controls.Add(_logitechCheck);
            protocolsGroup.Controls.Add(_razerCheck);
            protocolsGroup.Controls.Add(_sonyCheck);
            protocolsGroup.Controls.Add(_headsetCheck);
            protocolsGroup.Controls.Add(_customRuleCheck);
            protocolsGroup.Controls.Add(openRulesDirBtn);
            protocolsGroup.Controls.Add(_vendorWirelessCheck);

            var devicesGroup = new GroupBox
            {
                Text = "已偵測與快取的外設（可自訂名稱、隱藏或移除記錄）",
                Location = new Point(16, 372),
                Width = 512,
                Height = 236
            };

            _deviceListView = new ListView
            {
                Location = new Point(14, 24),
                Width = 484,
                Height = 160,
                View = View.Details,
                FullRowSelect = true,
                MultiSelect = false,
                HideSelection = false
            };
            _deviceListView.Columns.Add("顯示名稱", 180);
            _deviceListView.Columns.Add("連線", 82);
            _deviceListView.Columns.Add("電量", 68);
            _deviceListView.Columns.Add("狀態", 136);
            ModernListViewStyler.Attach(_deviceListView, () => _activePalette ?? _themeService.GetFlyoutPalette(_monitor.GetConfigSnapshot().FlyoutTheme));
            _deviceListView.SelectedIndexChanged += (s, e) => UpdateDeviceButtons();

            _inlineRenameBox = new TextBox
            {
                BorderStyle = BorderStyle.FixedSingle,
                Visible = false
            };
            _inlineRenameBox.KeyDown += OnInlineRenameKeyDown;
            _inlineRenameBox.LostFocus += (s, e) => FinishInlineRename(commit: true);
            _deviceListView.Controls.Add(_inlineRenameBox);

            _renameBtn = new Button
            {
                Text = "自訂名稱",
                Location = new Point(14, 194),
                Width = 92,
                Height = 28,
                FlatStyle = FlatStyle.Flat
            };
            _renameBtn.FlatAppearance.BorderSize = 0;
            _renameBtn.Click += OnRenameSelected;

            _toggleHideBtn = new Button
            {
                Text = "隱藏／顯示",
                Location = new Point(114, 194),
                Width = 96,
                Height = 28,
                FlatStyle = FlatStyle.Flat
            };
            _toggleHideBtn.FlatAppearance.BorderSize = 0;
            _toggleHideBtn.Click += OnToggleHideSelected;

            _removeBtn = new Button
            {
                Text = "移除紀錄",
                Location = new Point(218, 194),
                Width = 92,
                Height = 28,
                FlatStyle = FlatStyle.Flat
            };
            _removeBtn.FlatAppearance.BorderSize = 0;
            _removeBtn.Click += OnRemoveSelected;

            var addUsbBtn = new Button
            {
                Text = "添加 USB 設備...",
                Location = new Point(372, 194),
                Width = 126,
                Height = 28,
                FlatStyle = FlatStyle.Flat
            };
            addUsbBtn.FlatAppearance.BorderSize = 0;
            addUsbBtn.Click += (s, e) =>
            {
                using (var dlg = new AddDeviceForm(_monitor, _themeService))
                {
                    dlg.ShowDialog(this);
                }
                PopulateDevices();
            };

            devicesGroup.Controls.Add(_deviceListView);
            devicesGroup.Controls.Add(_renameBtn);
            devicesGroup.Controls.Add(_toggleHideBtn);
            devicesGroup.Controls.Add(_removeBtn);
            devicesGroup.Controls.Add(addUsbBtn);

            _saveBtn = new Button
            {
                Text = "儲存設定",
                Location = new Point(352, 620),
                Width = 86,
                Height = 32,
                FlatStyle = FlatStyle.Flat
            };
            _saveBtn.FlatAppearance.BorderSize = 0;
            _saveBtn.Click += OnSaveClicked;

            _closeBtn = new Button
            {
                Text = "關閉",
                Location = new Point(444, 620),
                Width = 84,
                Height = 32,
                FlatStyle = FlatStyle.Flat,
                DialogResult = DialogResult.Cancel
            };
            _closeBtn.FlatAppearance.BorderSize = 0;
            _closeBtn.Click += (s, e) => Close();

            Controls.Add(generalGroup);
            Controls.Add(protocolsGroup);
            Controls.Add(devicesGroup);
            Controls.Add(_saveBtn);
            Controls.Add(_closeBtn);
            CancelButton = _closeBtn;
        }

        public void ApplyTheme()
        {
            _activePalette = _themeService.GetFlyoutPalette(_monitor.GetConfigSnapshot().FlyoutTheme);
            ThemePalette palette = _activePalette;
            BackColor = palette.WindowBackground;
            ForeColor = palette.PrimaryText;

            foreach (Control c in Controls)
            {
                if (c is GroupBox)
                {
                    c.ForeColor = palette.PrimaryText;
                    foreach (Control child in c.Controls)
                    {
                        if (child is Button btn)
                        {
                            btn.BackColor = palette.ButtonBackground;
                            btn.ForeColor = palette.PrimaryText;
                        }
                        else if (child is ListView lv)
                        {
                            lv.BackColor = palette.CardBackground;
                            lv.ForeColor = palette.PrimaryText;
                        }
                        else if (child is ComboBox || child is NumericUpDown)
                        {
                            child.BackColor = palette.CardBackground;
                            child.ForeColor = palette.PrimaryText;
                        }
                        else
                        {
                            child.ForeColor = palette.PrimaryText;
                        }
                    }
                }
            }

            _saveBtn.BackColor = palette.AccentColor;
            _saveBtn.ForeColor = Color.White;
            _closeBtn.BackColor = palette.ButtonBackground;
            _closeBtn.ForeColor = palette.PrimaryText;

            UiDrawingHelper.ApplyDwmDarkAndCorners(Handle, palette.IsDarkApp, roundedCorners: false);
            _deviceListView?.Invalidate();
            Invalidate(true);
        }

        protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
        {
            if (_inlineRenameBox != null && _inlineRenameBox.Visible)
            {
                if (keyData == Keys.Escape)
                {
                    FinishInlineRename(commit: false);
                    return true;
                }
                if (keyData == Keys.Enter)
                {
                    FinishInlineRename(commit: true);
                    return true;
                }
            }
            return base.ProcessCmdKey(ref msg, keyData);
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                _monitor.DevicesUpdated -= OnMonitorDevicesUpdated;
                _baseFont?.Dispose();
            }
            base.Dispose(disposing);
        }

        private void LoadState()
        {
            AppConfig cfg = _monitor.GetConfigSnapshot();
            _multiIconCheck.Checked = cfg.MultiIconMode;
            _useNumericIconCheck.Checked = cfg.UseNumericTrayIcon;
            _lowBatteryNotifyCheck.Checked = cfg.EnableLowBatteryNotifications;
            _thresholdNumeric.Value = Math.Max(5, Math.Min(50, cfg.LowBatteryThreshold));
            _autoStartCheck.Checked = AutoStartService.IsEnabled();
            _logitechCheck.Checked = cfg.IsProviderEnabled("logitech");
            _razerCheck.Checked = cfg.IsProviderEnabled("razer");
            _sonyCheck.Checked = cfg.IsProviderEnabled("sony");
            _headsetCheck.Checked = cfg.IsProviderEnabled("headset");
            _vendorWirelessCheck.Checked = cfg.IsProviderEnabled("vendor_wireless");
            _customRuleCheck.Checked = cfg.IsProviderEnabled("custom_hid");

            int themeIdx = 0;
            for (int i = 0; i < _themeCombo.Items.Count; i++)
            {
                var opt = (ThemeOption)_themeCombo.Items[i];
                if (string.Equals(opt.Value, cfg.FlyoutTheme, StringComparison.OrdinalIgnoreCase))
                {
                    themeIdx = i;
                    break;
                }
            }
            _themeCombo.SelectedIndex = themeIdx;

            int bestIndex = 1;
            int minDiff = int.MaxValue;
            for (int i = 0; i < _intervalCombo.Items.Count; i++)
            {
                var opt = (IntervalOption)_intervalCombo.Items[i];
                int diff = Math.Abs(opt.Seconds - cfg.PollIntervalSeconds);
                if (diff < minDiff)
                {
                    minDiff = diff;
                    bestIndex = i;
                }
            }
            _intervalCombo.SelectedIndex = bestIndex;

            PopulateDevices();
        }

        private void PopulateDevices(string preserveSelectedId = null)
        {
            _deviceListView.BeginUpdate();
            _deviceListView.Items.Clear();
            AppConfig cfg = _monitor.GetConfigSnapshot();
            IList<DeviceBatteryInfo> devices = _monitor.GetAllDevicesSnapshot();
            foreach (var dev in devices)
            {
                bool hidden = cfg.IsHidden(dev.Id);
                string status = hidden ? "已隱藏" : (dev.IsSleeping ? "休眠／離線" : (dev.IsCharging ? "充電中" : "連線中"));
                string pct = dev.BatteryPercent.HasValue ? dev.BatteryPercent.Value + "%" : (dev.IsSleeping ? "離線" : "已連線");

                var item = new ListViewItem(cfg.GetDisplayName(dev));
                item.SubItems.Add(DeviceBatteryInfo.GetConnectionDisplayName(dev.ConnectionType));
                item.SubItems.Add(pct);
                item.SubItems.Add(status);
                item.Tag = dev;
                if (!string.IsNullOrEmpty(preserveSelectedId) &&
                    string.Equals(dev.Id, preserveSelectedId, StringComparison.OrdinalIgnoreCase))
                {
                    item.Selected = true;
                }
                _deviceListView.Items.Add(item);
            }
            _deviceListView.EndUpdate();
            UpdateDeviceButtons();
        }

        private DeviceBatteryInfo GetSelectedDevice()
        {
            if (_deviceListView.SelectedItems.Count == 0) return null;
            return _deviceListView.SelectedItems[0].Tag as DeviceBatteryInfo;
        }

        private void UpdateDeviceButtons()
        {
            DeviceBatteryInfo dev = GetSelectedDevice();
            bool hasSelection = dev != null;
            _renameBtn.Enabled = hasSelection;
            _toggleHideBtn.Enabled = hasSelection;
            _removeBtn.Enabled = hasSelection;
            if (hasSelection)
            {
                _toggleHideBtn.Text = _monitor.GetConfigSnapshot().IsHidden(dev.Id) ? "恢復顯示" : "隱藏裝置";
            }
            else
            {
                _toggleHideBtn.Text = "隱藏／顯示";
            }
        }

        private void OnRenameSelected(object sender, EventArgs e)
        {
            if (_deviceListView.SelectedItems.Count == 0) return;
            ListViewItem item = _deviceListView.SelectedItems[0];
            DeviceBatteryInfo dev = item.Tag as DeviceBatteryInfo;
            if (dev == null) return;

            AppConfig cfgSnapshot = _monitor.GetConfigSnapshot();
            ThemePalette palette = _activePalette ?? _themeService.GetFlyoutPalette(cfgSnapshot.FlyoutTheme);
            Rectangle cellBounds = item.SubItems[0].Bounds;
            float scale = UiDrawingHelper.GetDpiScale(this);
            int width = Math.Max(UiDrawingHelper.ScalePx(100, scale), _deviceListView.Columns[0].Width - 2);

            _inlineRenameDevice = dev;
            _inlineRenameBox.BackColor = palette.CardHoverBackground;
            _inlineRenameBox.ForeColor = palette.PrimaryText;
            _inlineRenameBox.Bounds = new Rectangle(cellBounds.X + 2, cellBounds.Y, width, Math.Max(UiDrawingHelper.ScalePx(20, scale), cellBounds.Height));
            _inlineRenameBox.Text = cfgSnapshot.GetDisplayName(dev);
            _inlineRenameBox.Visible = true;
            _inlineRenameBox.Focus();
            _inlineRenameBox.SelectAll();
        }

        private void OnInlineRenameKeyDown(object sender, KeyEventArgs e)
        {
            if (e.KeyCode == Keys.Enter)
            {
                e.Handled = true;
                e.SuppressKeyPress = true;
                FinishInlineRename(commit: true);
            }
            else if (e.KeyCode == Keys.Escape)
            {
                e.Handled = true;
                e.SuppressKeyPress = true;
                FinishInlineRename(commit: false);
            }
        }

        private void FinishInlineRename(bool commit)
        {
            if (_isClosingInlineRename || !_inlineRenameBox.Visible) return;
            _isClosingInlineRename = true;
            try
            {
                string next = commit ? _inlineRenameBox.Text : null;
                DeviceBatteryInfo dev = _inlineRenameDevice;
                _inlineRenameDevice = null;
                _inlineRenameBox.Visible = false;

                if (dev != null && !string.IsNullOrWhiteSpace(next))
                {
                    string trimmed = next.Trim();
                    _monitor.UpdateSettings(cfg => cfg.CustomNames[dev.Id] = trimmed);
                    PopulateDevices();
                }
            }
            finally
            {
                _isClosingInlineRename = false;
            }
        }

        private void OnToggleHideSelected(object sender, EventArgs e)
        {
            DeviceBatteryInfo dev = GetSelectedDevice();
            if (dev == null) return;

            bool nextHidden = !_monitor.GetConfigSnapshot().IsHidden(dev.Id);
            _monitor.UpdateSettings(cfg => cfg.SetHidden(dev.Id, nextHidden));
            PopulateDevices();
        }

        private void OnRemoveSelected(object sender, EventArgs e)
        {
            DeviceBatteryInfo dev = GetSelectedDevice();
            if (dev == null) return;

            _monitor.RemoveDeviceFromCache(dev.Id);
            PopulateDevices();
        }

        private void OnSaveClicked(object sender, EventArgs e)
        {
            var interval = _intervalCombo.SelectedItem as IntervalOption;
            int seconds = interval != null ? interval.Seconds : 180;
            var themeOpt = _themeCombo.SelectedItem as ThemeOption;
            string flyoutTheme = themeOpt != null ? themeOpt.Value : "Dark";
            bool multiIcon = _multiIconCheck.Checked;
            bool useNumeric = _useNumericIconCheck.Checked;
            bool notify = _lowBatteryNotifyCheck.Checked;
            int threshold = (int)_thresholdNumeric.Value;
            bool enLogitech = _logitechCheck.Checked;
            bool enRazer = _razerCheck.Checked;
            bool enSony = _sonyCheck.Checked;
            bool enHeadset = _headsetCheck.Checked;
            bool enVendorWireless = _vendorWirelessCheck.Checked;
            bool enCustom = _customRuleCheck.Checked;

            AppConfig prevCfg = _monitor.GetConfigSnapshot();
            bool providersChanged =
                prevCfg.IsProviderEnabled("logitech") != enLogitech ||
                prevCfg.IsProviderEnabled("razer") != enRazer ||
                prevCfg.IsProviderEnabled("sony") != enSony ||
                prevCfg.IsProviderEnabled("headset") != enHeadset ||
                prevCfg.IsProviderEnabled("vendor_wireless") != enVendorWireless ||
                prevCfg.IsProviderEnabled("custom_hid") != enCustom;

            _monitor.UpdateSettings(cfg =>
            {
                cfg.MultiIconMode = multiIcon;
                cfg.UseNumericTrayIcon = useNumeric;
                cfg.FlyoutTheme = flyoutTheme;
                cfg.PollIntervalSeconds = seconds;
                cfg.EnableLowBatteryNotifications = notify;
                cfg.LowBatteryThreshold = threshold;
                cfg.SetProviderEnabled("logitech", enLogitech);
                cfg.SetProviderEnabled("razer", enRazer);
                cfg.SetProviderEnabled("sony", enSony);
                cfg.SetProviderEnabled("headset", enHeadset);
                cfg.SetProviderEnabled("vendor_wireless", enVendorWireless);
                cfg.SetProviderEnabled("custom_hid", enCustom);
            });

            if (providersChanged)
            {
                _monitor.RefreshNowAsync();
            }

            AutoStartService.SetEnabled(_autoStartCheck.Checked);
            DialogResult = DialogResult.OK;
            Close();
        }
    }
}
