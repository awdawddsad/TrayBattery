using System;
using System.Collections.Generic;
using System.Drawing;
using System.Threading;
using System.Windows.Forms;
using TrayBattery.Models;
using TrayBattery.Native;
using TrayBattery.Providers;
using TrayBattery.Services;

namespace TrayBattery.UI
{
    public sealed class AddDeviceForm : Form
    {
        private readonly BatteryMonitorService _monitor;
        private readonly ThemeService _themeService;
        private readonly Font _baseFont;
        private ThemePalette _activePalette;

        private Label _hintLabel;
        private CheckBox _hideSystemCheck;
        private Button _rescanBtn;
        private ListView _usbListView;
        private Label _nameLabel;
        private TextBox _nameTextBox;
        private Label _categoryLabel;
        private ComboBox _categoryCombo;
        private Label _statusLabel;
        private Button _addBtn;
        private Button _closeBtn;

        private List<UsbPortDeviceCandidate> _allScanned = new List<UsbPortDeviceCandidate>();

        private sealed class CategoryOption
        {
            public string Label { get; set; }
            public DeviceCategory Value { get; set; }
            public override string ToString() => Label;
        }

        public AddDeviceForm(BatteryMonitorService monitor, ThemeService themeService)
        {
            _monitor = monitor;
            _themeService = themeService;

            SuspendLayout();
            _baseFont = new Font("Microsoft JhengHei UI", 9.5f);
            Text = "添加電腦 USB 設備";
            Width = 680;
            Height = 500;
            MinimumSize = new Size(580, 420);
            StartPosition = FormStartPosition.CenterScreen;
            Font = _baseFont;
            UiDrawingHelper.ApplyAppIcon(this);

            BuildLayout();
            UiDrawingHelper.EnableDpiScaling(this);
            ResumeLayout(false);
            PerformLayout();
            UiDrawingHelper.ScaleListViewColumns(_usbListView, UiDrawingHelper.GetDpiScale(this));
            ApplyTheme();
            RunScanAsync();
        }

        private void BuildLayout()
        {
            _hintLabel = new Label
            {
                Text = "選擇目前插在電腦 USB 埠上的設備，即可加入右側監控列表：",
                Location = new Point(16, 14),
                AutoSize = true
            };

            _hideSystemCheck = new CheckBox
            {
                Text = "隱藏集線器／內建藍牙介面",
                Location = new Point(16, 40),
                AutoSize = true,
                Checked = true
            };
            _hideSystemCheck.CheckedChanged += (s, e) => PopulateList();

            _rescanBtn = new Button
            {
                Text = "重新掃描 USB",
                Location = new Point(544, 34),
                Width = 108,
                Height = 28,
                FlatStyle = FlatStyle.Flat,
                Anchor = AnchorStyles.Top | AnchorStyles.Right,
                Cursor = Cursors.Hand
            };
            _rescanBtn.FlatAppearance.BorderSize = 0;
            _rescanBtn.Click += (s, e) => RunScanAsync();

            _usbListView = new ListView
            {
                Location = new Point(16, 72),
                Width = 636,
                Height = 282,
                View = View.Details,
                FullRowSelect = true,
                MultiSelect = false,
                HideSelection = false,
                Anchor = AnchorStyles.Top | AnchorStyles.Bottom | AnchorStyles.Left | AnchorStyles.Right
            };
            _usbListView.Columns.Add("USB 設備名稱", 226);
            _usbListView.Columns.Add("類型", 64);
            _usbListView.Columns.Add("VID / PID", 110);
            _usbListView.Columns.Add("電量支援／狀態", 216);
            ModernListViewStyler.Attach(_usbListView, () => _activePalette ?? _themeService.GetFlyoutPalette(_monitor.GetConfigSnapshot().FlyoutTheme));
            _usbListView.SelectedIndexChanged += OnSelectionChanged;
            _usbListView.DoubleClick += (s, e) => AddSelectedDevice();

            _nameLabel = new Label
            {
                Text = "顯示名稱：",
                Location = new Point(16, 372),
                AutoSize = true,
                Anchor = AnchorStyles.Bottom | AnchorStyles.Left
            };

            _nameTextBox = new TextBox
            {
                Location = new Point(92, 369),
                Width = 270,
                Anchor = AnchorStyles.Bottom | AnchorStyles.Left
            };

            _categoryLabel = new Label
            {
                Text = "裝置類型：",
                Location = new Point(378, 372),
                AutoSize = true,
                Anchor = AnchorStyles.Bottom | AnchorStyles.Left
            };

            _categoryCombo = new ComboBox
            {
                Location = new Point(452, 368),
                Width = 110,
                DropDownStyle = ComboBoxStyle.DropDownList,
                Anchor = AnchorStyles.Bottom | AnchorStyles.Left
            };
            _categoryCombo.Items.Add(new CategoryOption { Label = "滑鼠", Value = DeviceCategory.Mouse });
            _categoryCombo.Items.Add(new CategoryOption { Label = "鍵盤", Value = DeviceCategory.Keyboard });
            _categoryCombo.Items.Add(new CategoryOption { Label = "耳機", Value = DeviceCategory.Headset });
            _categoryCombo.Items.Add(new CategoryOption { Label = "手把", Value = DeviceCategory.Gamepad });
            _categoryCombo.Items.Add(new CategoryOption { Label = "外設", Value = DeviceCategory.Other });
            _categoryCombo.SelectedIndex = 0;

            _statusLabel = new Label
            {
                Text = string.Empty,
                Location = new Point(16, 414),
                Width = 410,
                Height = 24,
                Anchor = AnchorStyles.Bottom | AnchorStyles.Left | AnchorStyles.Right
            };

            _addBtn = new Button
            {
                Text = "加入設備",
                Location = new Point(448, 410),
                Width = 104,
                Height = 32,
                FlatStyle = FlatStyle.Flat,
                Enabled = false,
                Anchor = AnchorStyles.Bottom | AnchorStyles.Right,
                Cursor = Cursors.Hand
            };
            _addBtn.FlatAppearance.BorderSize = 0;
            _addBtn.Click += (s, e) => AddSelectedDevice();

            _closeBtn = new Button
            {
                Text = "關閉",
                Location = new Point(560, 410),
                Width = 92,
                Height = 32,
                FlatStyle = FlatStyle.Flat,
                DialogResult = DialogResult.Cancel,
                Anchor = AnchorStyles.Bottom | AnchorStyles.Right,
                Cursor = Cursors.Hand
            };
            _closeBtn.FlatAppearance.BorderSize = 0;
            _closeBtn.Click += (s, e) => Close();

            Controls.Add(_hintLabel);
            Controls.Add(_hideSystemCheck);
            Controls.Add(_rescanBtn);
            Controls.Add(_usbListView);
            Controls.Add(_nameLabel);
            Controls.Add(_nameTextBox);
            Controls.Add(_categoryLabel);
            Controls.Add(_categoryCombo);
            Controls.Add(_statusLabel);
            Controls.Add(_addBtn);
            Controls.Add(_closeBtn);
            CancelButton = _closeBtn;
        }

        public void ApplyTheme()
        {
            _activePalette = _themeService.GetFlyoutPalette(_monitor.GetConfigSnapshot().FlyoutTheme);
            ThemePalette palette = _activePalette;
            BackColor = palette.WindowBackground;
            ForeColor = palette.PrimaryText;

            _hintLabel.ForeColor = palette.PrimaryText;
            _hideSystemCheck.ForeColor = palette.SecondaryText;
            _nameLabel.ForeColor = palette.PrimaryText;
            _categoryLabel.ForeColor = palette.PrimaryText;
            _statusLabel.ForeColor = palette.AccentColor;

            _usbListView.BackColor = palette.CardBackground;
            _usbListView.ForeColor = palette.PrimaryText;
            _nameTextBox.BackColor = palette.CardBackground;
            _nameTextBox.ForeColor = palette.PrimaryText;
            _categoryCombo.BackColor = palette.CardBackground;
            _categoryCombo.ForeColor = palette.PrimaryText;

            _rescanBtn.BackColor = palette.ButtonBackground;
            _rescanBtn.ForeColor = palette.PrimaryText;
            _addBtn.BackColor = palette.AccentColor;
            _addBtn.ForeColor = Color.White;
            _closeBtn.BackColor = palette.ButtonBackground;
            _closeBtn.ForeColor = palette.PrimaryText;

            UiDrawingHelper.ApplyDwmDarkAndCorners(Handle, palette.IsDarkApp, roundedCorners: false);
            _usbListView?.Invalidate();
            Invalidate(true);
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                _baseFont?.Dispose();
            }
            base.Dispose(disposing);
        }

        private void RunScanAsync()
        {
            _rescanBtn.Enabled = false;
            _addBtn.Enabled = false;
            _statusLabel.Text = "正在掃描電腦上的 USB 設備...";

            ThreadPool.QueueUserWorkItem(_ =>
            {
                List<UsbPortDeviceCandidate> scanned;
                try
                {
                    scanned = UsbDeviceScanner.ScanConnectedUsbDevices();
                }
                catch
                {
                    scanned = new List<UsbPortDeviceCandidate>();
                }

                if (!IsDisposed && IsHandleCreated)
                {
                    try
                    {
                        BeginInvoke((Action)(() =>
                        {
                            if (!IsDisposed)
                            {
                                _allScanned = scanned;
                                _rescanBtn.Enabled = true;
                                _statusLabel.Text = string.Format("共掃描到 {0} 個實體 USB 裝置。", scanned.Count);
                                PopulateList();
                            }
                        }));
                    }
                    catch
                    {
                    }
                }
            });
        }

        private void PopulateList()
        {
            AppConfig config = _monitor.GetConfigSnapshot();
            var existingIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            if (config.ManualUsbDevices != null)
            {
                foreach (var m in config.ManualUsbDevices)
                {
                    if (!string.IsNullOrEmpty(m.Id)) existingIds.Add(m.Id);
                }
            }

            _usbListView.BeginUpdate();
            _usbListView.Items.Clear();

            foreach (var dev in _allScanned)
            {
                if (_hideSystemCheck.Checked && dev.IsSystemOrHubDevice)
                {
                    continue;
                }

                string manualId = BuildManualDeviceId(dev);
                bool alreadyAdded = existingIds.Contains(manualId);
                string note = alreadyAdded ? "已加入監控列表 · " + dev.StatusHint : dev.StatusHint;

                var item = new ListViewItem(dev.DisplayName);
                item.SubItems.Add(DeviceBatteryInfo.GetCategoryDisplayName(dev.Category));
                item.SubItems.Add(string.Format("{0:X4}:{1:X4}", dev.VendorId, dev.ProductId));
                item.SubItems.Add(note);
                item.Tag = dev;
                _usbListView.Items.Add(item);
            }

            _usbListView.EndUpdate();
            OnSelectionChanged(this, EventArgs.Empty);
        }

        private UsbPortDeviceCandidate GetSelectedCandidate()
        {
            if (_usbListView.SelectedItems.Count == 0) return null;
            return _usbListView.SelectedItems[0].Tag as UsbPortDeviceCandidate;
        }

        private void OnSelectionChanged(object sender, EventArgs e)
        {
            UsbPortDeviceCandidate selected = GetSelectedCandidate();
            bool has = selected != null;
            _addBtn.Enabled = has;
            _nameTextBox.Enabled = has;
            _categoryCombo.Enabled = has;

            if (!has)
            {
                _nameTextBox.Text = string.Empty;
                return;
            }

            _nameTextBox.Text = selected.DisplayName;
            for (int i = 0; i < _categoryCombo.Items.Count; i++)
            {
                var opt = (CategoryOption)_categoryCombo.Items[i];
                if (opt.Value == selected.Category)
                {
                    _categoryCombo.SelectedIndex = i;
                    break;
                }
            }
        }

        private void AddSelectedDevice()
        {
            UsbPortDeviceCandidate selected = GetSelectedCandidate();
            if (selected == null) return;

            var catOpt = _categoryCombo.SelectedItem as CategoryOption;
            DeviceCategory category = catOpt != null ? catOpt.Value : selected.Category;
            string finalName = string.IsNullOrWhiteSpace(_nameTextBox.Text) ? selected.DisplayName : _nameTextBox.Text.Trim();

            var entry = new ManualUsbDeviceEntry
            {
                Id = BuildManualDeviceId(selected),
                VendorId = selected.VendorId,
                ProductId = selected.ProductId,
                InstanceId = selected.InstanceId,
                DefaultName = selected.DisplayName,
                Category = category
            };

            _monitor.AddManualUsbDevice(entry, finalName);
            _statusLabel.Text = "已加入「" + finalName + "」到監控列表！";
            PopulateList();
        }

        private static string BuildManualDeviceId(UsbPortDeviceCandidate dev)
        {
            string key = string.IsNullOrWhiteSpace(dev.SerialOrPortKey) ? "usb" : dev.SerialOrPortKey;
            return string.Format("manual-usb:{0:X4}:{1:X4}:{2}", dev.VendorId, dev.ProductId, key);
        }
    }
}
