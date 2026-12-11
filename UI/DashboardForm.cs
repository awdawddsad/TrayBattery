using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Text;
using System.Linq;
using System.Windows.Forms;
using TrayBattery.Models;
using TrayBattery.Native;
using TrayBattery.Services;

namespace TrayBattery.UI
{
    public sealed class DashboardForm : Form
    {
        private readonly BatteryMonitorService _monitor;
        private readonly ThemeService _themeService;
        private readonly Action _openAddDeviceAction;
        private readonly Action _openSettingsAction;
        private readonly Action _openDiagnosticsAction;
        private readonly Action _exitAppAction;
        private readonly ToolTip _toolTip;

        private readonly Font _baseFont;
        private readonly Font _brandFont;
        private readonly Font _heroNameFont;
        private readonly Font _heroPctFont;
        private readonly Font _heroSubFont;
        private readonly Font _actionLinkFont;
        private readonly Font _pillFont;
        private readonly Font _tinyFont;

        private ThemePalette _activePalette;

        private Panel _topBar;
        private TopBarButton _addBtn;
        private TopBarButton _settingsBtn;
        private TopBarButton _minBtn;
        private TopBarButton _closeBtn;
        private UpdatePillButton _updateBtn;
        private System.Windows.Forms.Timer _updateStatusResetTimer;
        private UpdateCheckResult _availableUpdate;
        private HeroCanvasControl _heroCanvas;
        private FlowLayoutPanel _switcherPanel;

        private IList<DeviceBatteryInfo> _devices = new List<DeviceBatteryInfo>();
        private readonly List<DevicePillControl> _pillControls = new List<DevicePillControl>();
        private AppConfig _configSnapshot;
        private string _selectedDeviceId;
        private string _heroMenuDeviceId;

        public DashboardForm(
            BatteryMonitorService monitor,
            ThemeService themeService,
            Action openAddDeviceAction,
            Action openSettingsAction,
            Action openDiagnosticsAction,
            Action exitAppAction = null)
        {
            _monitor = monitor;
            _themeService = themeService;
            _openAddDeviceAction = openAddDeviceAction;
            _openSettingsAction = openSettingsAction;
            _openDiagnosticsAction = openDiagnosticsAction;
            _exitAppAction = exitAppAction;
            _toolTip = new ToolTip();

            _baseFont = new Font("Microsoft JhengHei UI", 9.5f);
            _brandFont = new Font("Segoe UI", 12.5f, FontStyle.Bold);
            _heroNameFont = new Font("Microsoft JhengHei UI", 17f, FontStyle.Regular);
            _heroPctFont = new Font("Segoe UI", 22f, FontStyle.Bold);
            _heroSubFont = new Font("Microsoft JhengHei UI", 9.5f, FontStyle.Regular);
            _actionLinkFont = new Font("Microsoft JhengHei UI", 9f, FontStyle.Regular);
            _pillFont = new Font("Microsoft JhengHei UI", 8.8f, FontStyle.Regular);
            _tinyFont = new Font("Microsoft JhengHei UI", 8.2f, FontStyle.Regular);

            FormBorderStyle = FormBorderStyle.None;
            StartPosition = FormStartPosition.CenterScreen;
            Width = S(860);
            Height = S(604);
            MinimumSize = new Size(S(720), S(520));
            DoubleBuffered = true;
            Text = "TrayBattery";
            Font = _baseFont;
            KeyPreview = true;
            UiDrawingHelper.ApplyAppIcon(this);

            BuildLayout();
            _monitor.DevicesUpdated += OnDevicesUpdated;
            _themeService.ThemeChanged += OnThemeChanged;
            RefreshData();
        }

        private int S(int px)
        {
            return UiDrawingHelper.ScalePx(px, UiDrawingHelper.GetDpiScale(this));
        }

        protected override void OnDpiChanged(DpiChangedEventArgs e)
        {
            base.OnDpiChanged(e);
            MinimumSize = new Size(S(720), S(520));
            if (_topBar != null)
            {
                _topBar.Height = S(54);
                Size btnSize = new Size(S(34), S(30));
                _closeBtn.Size = btnSize;
                _minBtn.Size = btnSize;
                _settingsBtn.Size = btnSize;
                _addBtn.Size = btnSize;
                _updateBtn.Location = new Point(S(144), S(14));
                _updateBtn.Height = S(26);
                _updateBtn.RefreshMetrics();
                LayoutTopBarButtons();
            }
            if (_switcherPanel != null)
            {
                _switcherPanel.Height = S(64);
            }
            _pillControls.Clear();
            RefreshData();
        }

        private void BuildLayout()
        {
            Padding = new Padding(1);

            _topBar = new Panel
            {
                Dock = DockStyle.Top,
                Height = S(54)
            };
            _topBar.Paint += OnTopBarPaint;
            _topBar.MouseDown += OnTopBarMouseDown;

            Size btnSize = new Size(S(34), S(30));
            _closeBtn = new TopBarButton(TopBarButton.Kind.Close) { Size = btnSize };
            _minBtn = new TopBarButton(TopBarButton.Kind.Minimize) { Size = btnSize };
            _settingsBtn = new TopBarButton(TopBarButton.Kind.Settings) { Size = btnSize };
            _addBtn = new TopBarButton(TopBarButton.Kind.Add) { Size = btnSize };
            _updateBtn = new UpdatePillButton(_tinyFont) { Location = new Point(S(144), S(14)), Height = S(26) };

            _updateStatusResetTimer = new System.Windows.Forms.Timer { Interval = 3200 };
            _updateStatusResetTimer.Tick += (s, e) =>
            {
                _updateStatusResetTimer.Stop();
                if (_updateBtn != null && _updateBtn.CurrentState != UpdatePillButton.VisualState.UpdateAvailable)
                {
                    _updateBtn.ResetToIdle();
                    _toolTip.SetToolTip(_updateBtn, "檢查 GitHub 新版本");
                }
            };

            _toolTip.SetToolTip(_updateBtn, "檢查 GitHub 新版本");
            _toolTip.SetToolTip(_addBtn, "添加 USB 設備");
            _toolTip.SetToolTip(_settingsBtn, "設定與裝置管理");
            _toolTip.SetToolTip(_minBtn, "最小化");
            _toolTip.SetToolTip(_closeBtn, "關閉並縮回系統匣");

            _updateBtn.Click += (s, e) => OnUpdatePillClicked();
            _addBtn.Click += (s, e) => _openAddDeviceAction?.Invoke();
            _settingsBtn.Click += (s, e) => _openSettingsAction?.Invoke();
            _minBtn.Click += (s, e) => WindowState = FormWindowState.Minimized;
            _closeBtn.Click += (s, e) => Close();

            _topBar.Controls.Add(_updateBtn);
            _topBar.Controls.Add(_addBtn);
            _topBar.Controls.Add(_settingsBtn);
            _topBar.Controls.Add(_minBtn);
            _topBar.Controls.Add(_closeBtn);
            _topBar.Resize += (s, e) => LayoutTopBarButtons();

            _switcherPanel = new FlowLayoutPanel
            {
                Dock = DockStyle.Bottom,
                Height = S(64),
                FlowDirection = FlowDirection.LeftToRight,
                WrapContents = false,
                AutoScroll = true,
                Padding = new Padding(S(24), S(10), S(24), S(12))
            };

            _heroCanvas = new HeroCanvasControl(
                _heroNameFont,
                _heroPctFont,
                _heroSubFont,
                _actionLinkFont,
                _tinyFont,
                onRefresh: () => _monitor.RefreshNowAsync(),
                onAddDevice: () => _openAddDeviceAction?.Invoke(),
                onDiagnostics: () => _openDiagnosticsAction?.Invoke(),
                onCommitRename: CommitInlineRename)
            {
                Dock = DockStyle.Fill
            };

            Controls.Add(_heroCanvas);
            Controls.Add(_switcherPanel);
            Controls.Add(_topBar);
            LayoutTopBarButtons();
        }

        private void LayoutTopBarButtons()
        {
            if (_topBar == null) return;
            int w = _topBar.ClientSize.Width > 0 ? _topBar.ClientSize.Width : Width;
            int y = S(12);
            _closeBtn.Location = new Point(w - S(46), y);
            _minBtn.Location = new Point(w - S(84), y);
            _settingsBtn.Location = new Point(w - S(122), y);
            _addBtn.Location = new Point(w - S(160), y);
        }

        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            ApplyDwmAttributes();
        }

        protected override void OnKeyDown(KeyEventArgs e)
        {
            base.OnKeyDown(e);
            if (e.KeyCode == Keys.Escape && !_heroCanvas.IsEditingName)
            {
                Close();
            }
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            ThemePalette palette = GetDashboardPalette();
            using (var pen = new Pen(palette.BorderColor, 1))
            {
                e.Graphics.DrawRectangle(pen, 0, 0, Width - 1, Height - 1);
            }
        }

        protected override void OnFormClosed(FormClosedEventArgs e)
        {
            _monitor.DevicesUpdated -= OnDevicesUpdated;
            _themeService.ThemeChanged -= OnThemeChanged;
            base.OnFormClosed(e);
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                _monitor.DevicesUpdated -= OnDevicesUpdated;
                _themeService.ThemeChanged -= OnThemeChanged;
                if (_heroCanvas != null)
                {
                    ContextMenuStrip heroMenu = _heroCanvas.ContextMenuStrip;
                    _heroCanvas.ContextMenuStrip = null;
                    heroMenu?.Dispose();
                }
                _updateStatusResetTimer?.Stop();
                _updateStatusResetTimer?.Dispose();
                _toolTip?.Dispose();
                _baseFont?.Dispose();
                _brandFont?.Dispose();
                _heroNameFont?.Dispose();
                _heroPctFont?.Dispose();
                _heroSubFont?.Dispose();
                _actionLinkFont?.Dispose();
                _pillFont?.Dispose();
                _tinyFont?.Dispose();
            }
            base.Dispose(disposing);
        }

        private ThemePalette RefreshDashboardPalette(string flyoutTheme)
        {
            ThemePalette basePal = _themeService.GetFlyoutPalette(flyoutTheme);
            if (basePal.IsDarkApp)
            {
                _activePalette = new ThemePalette
                {
                    IsDarkApp = true,
                    IsDarkTaskbar = basePal.IsDarkTaskbar,
                    WindowBackground = Color.FromArgb(10, 11, 14),
                    CardBackground = Color.FromArgb(22, 24, 29),
                    CardHoverBackground = Color.FromArgb(34, 37, 45),
                    BorderColor = Color.FromArgb(38, 41, 49),
                    PrimaryText = Color.FromArgb(236, 239, 244),
                    SecondaryText = Color.FromArgb(156, 163, 175),
                    MutedText = Color.FromArgb(107, 114, 128),
                    AccentColor = Color.FromArgb(42, 209, 137),
                    ChargingColor = Color.FromArgb(42, 209, 137),
                    LowBatteryColor = Color.FromArgb(248, 113, 113),
                    ProgressTrack = Color.FromArgb(42, 46, 56),
                    BadgeBackground = Color.FromArgb(28, 31, 38),
                    ButtonBackground = Color.FromArgb(28, 31, 38)
                };
            }
            else
            {
                _activePalette = basePal;
            }
            return _activePalette;
        }

        private ThemePalette GetDashboardPalette()
        {
            if (_activePalette != null) return _activePalette;
            string mode = _configSnapshot != null ? _configSnapshot.FlyoutTheme : _monitor.GetConfigSnapshot().FlyoutTheme;
            return RefreshDashboardPalette(mode);
        }

        private void ApplyTheme()
        {
            ThemePalette palette = GetDashboardPalette();
            BackColor = palette.WindowBackground;
            _topBar.BackColor = palette.WindowBackground;
            _heroCanvas.UpdatePalette(palette);
            _switcherPanel.BackColor = palette.WindowBackground;

            _updateBtn.UpdatePalette(palette);
            _addBtn.UpdatePalette(palette);
            _settingsBtn.UpdatePalette(palette);
            _minBtn.UpdatePalette(palette);
            _closeBtn.UpdatePalette(palette);

            ApplyDwmAttributes();
            _topBar.Invalidate();
            Invalidate();
        }

        private void ApplyDwmAttributes()
        {
            if (!IsHandleCreated) return;
            UiDrawingHelper.ApplyDwmDarkAndCorners(Handle, GetDashboardPalette().IsDarkApp, roundedCorners: true);
        }

        public void RefreshData()
        {
            if (IsDisposed) return;
            if (InvokeRequired)
            {
                try
                {
                    BeginInvoke((Action)RefreshData);
                }
                catch
                {
                }
                return;
            }

            _configSnapshot = _monitor.GetConfigSnapshot();
            RefreshDashboardPalette(_configSnapshot.FlyoutTheme);
            _devices = _monitor.GetMergedVisibleDevicesSnapshot();

            if (_devices.Count == 0)
            {
                _selectedDeviceId = null;
            }
            else if (string.IsNullOrEmpty(_selectedDeviceId) ||
                     !_devices.Any(d => string.Equals(d.Id, _selectedDeviceId, StringComparison.OrdinalIgnoreCase)))
            {
                _selectedDeviceId = _devices[0].Id;
            }

            ApplyTheme();
            DeviceBatteryInfo active = _devices.FirstOrDefault(d => string.Equals(d.Id, _selectedDeviceId, StringComparison.OrdinalIgnoreCase));
            string activeName = active != null ? _configSnapshot.GetDisplayName(active) : null;
            string remainingText = active != null ? _monitor.GetEstimatedRemainingText(active) : null;
            IList<BatterySample> historySamples = active != null ? _monitor.GetDeviceHistorySnapshot(active) : null;
            _heroCanvas.SetDevice(active, activeName, _configSnapshot.LowBatteryThreshold, _monitor.IsRefreshing, remainingText, historySamples);

            string nextHeroMenuId = active != null ? active.Id : null;
            if (!string.Equals(_heroMenuDeviceId, nextHeroMenuId, StringComparison.OrdinalIgnoreCase) ||
                (active != null && _heroCanvas.ContextMenuStrip == null))
            {
                _heroMenuDeviceId = nextHeroMenuId;
                ContextMenuStrip oldHeroMenu = _heroCanvas.ContextMenuStrip;
                _heroCanvas.ContextMenuStrip = active != null ? CreateDeviceContextMenu(active.Id, isHero: true) : null;
                DisposeMenuSafely(oldHeroMenu);
            }

            RebuildSwitcherStrip();
        }

        private static void DisposeMenuSafely(ContextMenuStrip menu)
        {
            if (menu == null || menu.IsDisposed) return;
            if (menu.Visible)
            {
                menu.Closed += (s, e) =>
                {
                    if (!menu.IsDisposed) menu.Dispose();
                };
            }
            else
            {
                menu.Dispose();
            }
        }

        private bool CanUpdatePillsInPlace()
        {
            if (_pillControls.Count != _devices.Count) return false;
            for (int i = 0; i < _devices.Count; i++)
            {
                if (!string.Equals(_pillControls[i].DeviceId, _devices[i].Id, StringComparison.OrdinalIgnoreCase))
                {
                    return false;
                }
            }
            return true;
        }

        private void RebuildSwitcherStrip()
        {
            ThemePalette palette = GetDashboardPalette();

            if (_devices.Count > 0 && CanUpdatePillsInPlace())
            {
                int totalW = 0;
                for (int i = 0; i < _devices.Count; i++)
                {
                    DeviceBatteryInfo dev = _devices[i];
                    bool selected = string.Equals(dev.Id, _selectedDeviceId, StringComparison.OrdinalIgnoreCase);
                    string name = _configSnapshot.GetDisplayName(dev);
                    string valText = dev.BatteryPercent.HasValue
                        ? dev.BatteryPercent.Value + "%"
                        : (dev.IsSleeping ? "離線" : "已連線");
                    _pillControls[i].UpdateData(dev, name, valText, selected, _configSnapshot.LowBatteryThreshold, palette);
                    totalW += _pillControls[i].Width + _pillControls[i].Margin.Right;
                }
                int pad = Math.Max(S(20), (_switcherPanel.ClientSize.Width - totalW) / 2);
                if (_switcherPanel.Padding.Left != pad)
                {
                    _switcherPanel.Padding = new Padding(pad, S(10), S(20), S(12));
                }
                return;
            }

            _switcherPanel.SuspendLayout();
            _pillControls.Clear();
            while (_switcherPanel.Controls.Count > 0)
            {
                Control old = _switcherPanel.Controls[0];
                _switcherPanel.Controls.RemoveAt(0);
                old.Dispose();
            }

            if (_devices.Count > 0)
            {
                int totalWidth = 0;
                foreach (var dev in _devices)
                {
                    bool selected = string.Equals(dev.Id, _selectedDeviceId, StringComparison.OrdinalIgnoreCase);
                    string name = _configSnapshot.GetDisplayName(dev);
                    string valText = dev.BatteryPercent.HasValue
                        ? dev.BatteryPercent.Value + "%"
                        : (dev.IsSleeping ? "離線" : "已連線");

                    string devIdCopy = dev.Id;
                    var pill = new DevicePillControl(dev, name, valText, selected, _configSnapshot.LowBatteryThreshold, palette, _pillFont);
                    pill.MouseClick += (s, e) =>
                    {
                        if (e.Button == MouseButtons.Left)
                        {
                            _selectedDeviceId = devIdCopy;
                            RefreshData();
                        }
                    };
                    pill.ContextMenuStrip = CreateDeviceContextMenu(devIdCopy, isHero: false);
                    _pillControls.Add(pill);
                    totalWidth += pill.Width + pill.Margin.Right;
                }

                int leftPad = Math.Max(S(20), (_switcherPanel.ClientSize.Width - totalWidth) / 2);
                _switcherPanel.Padding = new Padding(leftPad, S(10), S(20), S(12));
                foreach (var pill in _pillControls)
                {
                    _switcherPanel.Controls.Add(pill);
                }
            }

            _switcherPanel.ResumeLayout();
        }

        private void OnTopBarPaint(object sender, PaintEventArgs e)
        {
            ThemePalette palette = GetDashboardPalette();
            float s = UiDrawingHelper.GetDpiScale(this);
            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.TextRenderingHint = TextRenderingHint.ClearTypeGridFit;

            // Minimal brand mark + wordmark in top-left (like Maono logo)
            using (var accentPen = new Pen(palette.AccentColor, 2.0f * s) { StartCap = LineCap.Round, EndCap = LineCap.Round })
            {
                g.DrawLine(accentPen, 22f * s, 20f * s, 22f * s, 32f * s);
                g.DrawLine(accentPen, 26.5f * s, 17f * s, 26.5f * s, 35f * s);
                g.DrawLine(accentPen, 31f * s, 22f * s, 31f * s, 30f * s);
            }

            using (var textBrush = new SolidBrush(palette.PrimaryText))
            {
                g.DrawString("TrayBattery", _brandFont, textBrush, 39f * s, 15f * s);
            }
        }

        private void OnUpdatePillClicked()
        {
            if (_updateBtn == null || _updateBtn.CurrentState == UpdatePillButton.VisualState.Checking)
            {
                return;
            }

            if (_updateBtn.CurrentState == UpdatePillButton.VisualState.UpdateAvailable && _availableUpdate != null)
            {
                ShowUpdateDialog(_availableUpdate);
                return;
            }

            _updateStatusResetTimer.Stop();
            _updateBtn.SetState(UpdatePillButton.VisualState.Checking, "檢查中...");
            _toolTip.SetToolTip(_updateBtn, "正在連線 GitHub 檢查最新版本...");

            UpdateService.CheckForUpdatesAsync(res =>
            {
                if (IsDisposed || !IsHandleCreated) return;
                try
                {
                    BeginInvoke((Action)(() => OnUpdateCheckCompleted(res)));
                }
                catch
                {
                }
            });
        }

        private void OnUpdateCheckCompleted(UpdateCheckResult res)
        {
            if (IsDisposed) return;

            if (res != null && res.Success && res.HasUpdate)
            {
                _availableUpdate = res;
                _updateBtn.SetState(UpdatePillButton.VisualState.UpdateAvailable, "更新 " + res.LatestTag);
                _toolTip.SetToolTip(_updateBtn, "點擊立即升級至 " + res.LatestTag);
                ShowUpdateDialog(res);
                return;
            }

            if (res != null && res.Success)
            {
                _availableUpdate = null;
                _updateBtn.SetState(UpdatePillButton.VisualState.UpToDate, "已是最新");
                _toolTip.SetToolTip(_updateBtn, "目前已是最新版本 " + UpdateService.GetCurrentVersionDisplay());
                _updateStatusResetTimer.Interval = 3000;
                _updateStatusResetTimer.Start();
                return;
            }

            string err = (res != null && !string.IsNullOrWhiteSpace(res.ErrorMessage))
                ? res.ErrorMessage
                : "無法檢查更新";
            _updateBtn.SetState(UpdatePillButton.VisualState.Error, "檢查失敗");
            _toolTip.SetToolTip(_updateBtn, err);
            _updateStatusResetTimer.Interval = 4000;
            _updateStatusResetTimer.Start();
        }

        private void ShowUpdateDialog(UpdateCheckResult result)
        {
            using (var dlg = new UpdateDialogForm(result, GetDashboardPalette()))
            {
                dlg.ShowDialog(this);
                if (dlg.UpdateLaunched)
                {
                    if (_exitAppAction != null)
                    {
                        _exitAppAction();
                    }
                    else
                    {
                        Application.Exit();
                    }
                }
            }
        }

        private void OnTopBarMouseDown(object sender, MouseEventArgs e)
        {
            if (e.Button == MouseButtons.Left)
            {
                Win32Native.ReleaseCapture();
                Win32Native.SendMessage(Handle, Win32Native.WM_NCLBUTTONDOWN, new IntPtr(Win32Native.HTCAPTION), IntPtr.Zero);
            }
        }

        private void OnDevicesUpdated(object sender, EventArgs e)
        {
            RefreshData();
        }

        private void OnThemeChanged(object sender, EventArgs e)
        {
            RefreshData();
        }

        private ContextMenuStrip CreateDeviceContextMenu(string deviceId, bool isHero)
        {
            var menu = new ContextMenuStrip();
            var renameItem = new ToolStripMenuItem("自訂名稱");
            renameItem.Click += (s, e) =>
            {
                if (!isHero && !string.Equals(_selectedDeviceId, deviceId, StringComparison.OrdinalIgnoreCase))
                {
                    _selectedDeviceId = deviceId;
                    RefreshData();
                }
                _heroCanvas.BeginInlineRename();
            };

            var deleteItem = new ToolStripMenuItem("刪除設備");
            deleteItem.Click += (s, e) =>
            {
                DeviceBatteryInfo target = _devices.FirstOrDefault(d => string.Equals(d.Id, deviceId, StringComparison.OrdinalIgnoreCase));
                DeleteDevice(target ?? new DeviceBatteryInfo { Id = deviceId });
            };

            menu.Items.Add(renameItem);
            menu.Items.Add(deleteItem);
            menu.Opening += (s, e) => ModernMenuRenderer.ApplyTo(menu, GetDashboardPalette(), showImageMargin: false);
            return menu;
        }

        private void DeleteDevice(DeviceBatteryInfo dev)
        {
            if (dev == null || string.IsNullOrEmpty(dev.Id)) return;
            if (dev.Id.StartsWith("manual-usb:", StringComparison.OrdinalIgnoreCase))
            {
                _monitor.RemoveManualUsbDevice(dev.Id);
            }
            else
            {
                _monitor.UpdateSettings(cfg =>
                {
                    cfg.SetHidden(dev.Id, true);
                    if (dev.AliasIds != null)
                    {
                        for (int i = 0; i < dev.AliasIds.Count; i++)
                        {
                            cfg.SetHidden(dev.AliasIds[i], true);
                        }
                    }
                });
            }
        }

        private void CommitInlineRename(string deviceId, string newName)
        {
            if (string.IsNullOrEmpty(deviceId) || string.IsNullOrWhiteSpace(newName))
            {
                return;
            }

            string trimmed = newName.Trim();
            DeviceBatteryInfo current = _devices.FirstOrDefault(d => string.Equals(d.Id, deviceId, StringComparison.OrdinalIgnoreCase));
            List<string> aliases = current != null && current.AliasIds != null ? new List<string>(current.AliasIds) : null;
            _monitor.UpdateSettings(cfg =>
            {
                cfg.CustomNames[deviceId] = trimmed;
                if (aliases != null)
                {
                    for (int i = 0; i < aliases.Count; i++)
                    {
                        cfg.CustomNames[aliases[i]] = trimmed;
                    }
                }
            });
        }

        private sealed class UpdatePillButton : Control
        {
            public enum VisualState
            {
                Idle,
                Checking,
                UpToDate,
                UpdateAvailable,
                Error
            }

            private readonly Font _font;
            private ThemePalette _palette;
            private VisualState _state = VisualState.Idle;
            private string _label;
            private bool _hovered;

            public VisualState CurrentState => _state;

            public UpdatePillButton(Font font)
            {
                _font = font;
                _label = UpdateService.GetCurrentVersionDisplay();
                SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.SupportsTransparentBackColor, true);
                BackColor = Color.Transparent;
                Cursor = Cursors.Hand;
                UpdateWidth();
            }

            public void UpdatePalette(ThemePalette palette)
            {
                _palette = palette;
                Invalidate();
            }

            public void ResetToIdle()
            {
                SetState(VisualState.Idle, UpdateService.GetCurrentVersionDisplay());
            }

            public void SetState(VisualState state, string label)
            {
                _state = state;
                _label = string.IsNullOrEmpty(label) ? UpdateService.GetCurrentVersionDisplay() : label;
                Cursor = state == VisualState.Checking ? Cursors.WaitCursor : Cursors.Hand;
                UpdateWidth();
                Invalidate();
            }

            public void RefreshMetrics()
            {
                UpdateWidth();
                Invalidate();
            }

            private void UpdateWidth()
            {
                float s = UiDrawingHelper.GetDpiScale(this);
                int textW = TextRenderer.MeasureText(_label, _font).Width;
                Width = Math.Max(UiDrawingHelper.ScalePx(70, s), Math.Min(UiDrawingHelper.ScalePx(138, s), textW + UiDrawingHelper.ScalePx(28, s)));
            }

            protected override void OnMouseEnter(EventArgs e)
            {
                base.OnMouseEnter(e);
                _hovered = true;
                Invalidate();
            }

            protected override void OnMouseLeave(EventArgs e)
            {
                base.OnMouseLeave(e);
                _hovered = false;
                Invalidate();
            }

            protected override void OnPaint(PaintEventArgs e)
            {
                if (_palette == null) return;
                Graphics g = e.Graphics;
                g.SmoothingMode = SmoothingMode.AntiAlias;
                g.TextRenderingHint = TextRenderingHint.ClearTypeGridFit;

                Color bg = _hovered ? _palette.CardHoverBackground : _palette.BadgeBackground;
                Color border = _palette.BorderColor;
                Color textColor = _hovered ? _palette.PrimaryText : _palette.MutedText;
                Color iconColor = _hovered ? _palette.PrimaryText : _palette.SecondaryText;

                if (_state == VisualState.UpdateAvailable)
                {
                    bg = Color.FromArgb(_hovered ? 48 : 30, _palette.AccentColor);
                    border = Color.FromArgb(140, _palette.AccentColor);
                    textColor = _palette.AccentColor;
                    iconColor = _palette.AccentColor;
                }
                else if (_state == VisualState.UpToDate)
                {
                    border = Color.FromArgb(100, _palette.AccentColor);
                    textColor = _palette.AccentColor;
                    iconColor = _palette.AccentColor;
                }
                else if (_state == VisualState.Error)
                {
                    border = Color.FromArgb(120, _palette.LowBatteryColor);
                    textColor = _palette.LowBatteryColor;
                    iconColor = _palette.LowBatteryColor;
                }

                float r = (Height - 1f) / 2f;
                using (var bgBrush = new SolidBrush(bg))
                using (var pen = new Pen(border, 1f))
                {
                    UiDrawingHelper.FillRoundedRect(g, bgBrush, 0.5f, 0.5f, Width - 2f, Height - 2f, r);
                    UiDrawingHelper.DrawRoundedRect(g, pen, 0.5f, 0.5f, Width - 2f, Height - 2f, r);
                }

                float s = UiDrawingHelper.GetDpiScale(this);
                float iconCx = 13f * s;
                float iconCy = Height / 2f;
                if (_state == VisualState.UpdateAvailable)
                {
                    using (var dotBrush = new SolidBrush(_palette.AccentColor))
                    {
                        g.FillEllipse(dotBrush, iconCx - 3.5f * s, iconCy - 3.5f * s, 7f * s, 7f * s);
                    }
                }
                else
                {
                    using (var iconPen = new Pen(iconColor, 1.35f * s) { StartCap = LineCap.Round, EndCap = LineCap.Round })
                    {
                        g.DrawArc(iconPen, iconCx - 4.2f * s, iconCy - 4.2f * s, 8.4f * s, 8.4f * s, -65, 240);
                        g.DrawLine(iconPen, iconCx + 2.1f * s, iconCy - 4.2f * s, iconCx + 4.3f * s, iconCy - 2.3f * s);
                        g.DrawLine(iconPen, iconCx + 2.1f * s, iconCy - 4.2f * s, iconCx + 4.2f * s, iconCy - 5.2f * s);
                    }
                }

                using (var textBrush = new SolidBrush(textColor))
                using (var fmt = new StringFormat { Alignment = StringAlignment.Near, LineAlignment = StringAlignment.Center, FormatFlags = StringFormatFlags.NoWrap })
                {
                    g.DrawString(_label, _font, textBrush, new RectangleF(22f * s, 0, Width - 26f * s, Height), fmt);
                }
            }
        }

        private sealed class TopBarButton : Control
        {
            public enum Kind
            {
                Add,
                Settings,
                Minimize,
                Close
            }

            private readonly Kind _kind;
            private ThemePalette _palette;
            private bool _hovered;

            public TopBarButton(Kind kind)
            {
                _kind = kind;
                SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.SupportsTransparentBackColor, true);
                Cursor = Cursors.Hand;
                BackColor = Color.Transparent;
            }

            public void UpdatePalette(ThemePalette palette)
            {
                _palette = palette;
                Invalidate();
            }

            protected override void OnMouseEnter(EventArgs e)
            {
                base.OnMouseEnter(e);
                _hovered = true;
                Invalidate();
            }

            protected override void OnMouseLeave(EventArgs e)
            {
                base.OnMouseLeave(e);
                _hovered = false;
                Invalidate();
            }

            protected override void OnPaint(PaintEventArgs e)
            {
                if (_palette == null) return;
                float s = UiDrawingHelper.GetDpiScale(this);
                Graphics g = e.Graphics;
                g.SmoothingMode = SmoothingMode.AntiAlias;

                if (_hovered)
                {
                    Color hoverBg = _kind == Kind.Close ? Color.FromArgb(196, 43, 28) : _palette.CardHoverBackground;
                    using (var brush = new SolidBrush(hoverBg))
                    {
                        UiDrawingHelper.FillRoundedRect(g, brush, 0, 0, Width - 1, Height - 1, 6f * s);
                    }
                }

                Color fg = _hovered && _kind == Kind.Close ? Color.White : (_hovered ? _palette.PrimaryText : _palette.SecondaryText);
                float cx = Width / 2f;
                float cy = Height / 2f;

                using (var pen = new Pen(fg, 1.5f * s) { StartCap = LineCap.Round, EndCap = LineCap.Round })
                {
                    switch (_kind)
                    {
                        case Kind.Add:
                            g.DrawLine(pen, cx - 5.5f * s, cy, cx + 5.5f * s, cy);
                            g.DrawLine(pen, cx, cy - 5.5f * s, cx, cy + 5.5f * s);
                            break;
                        case Kind.Minimize:
                            g.DrawLine(pen, cx - 5.5f * s, cy, cx + 5.5f * s, cy);
                            break;
                        case Kind.Close:
                            g.DrawLine(pen, cx - 4.8f * s, cy - 4.8f * s, cx + 4.8f * s, cy + 4.8f * s);
                            g.DrawLine(pen, cx + 4.8f * s, cy - 4.8f * s, cx - 4.8f * s, cy + 4.8f * s);
                            break;
                        case Kind.Settings:
                            g.DrawEllipse(pen, cx - 3.2f * s, cy - 3.2f * s, 6.4f * s, 6.4f * s);
                            for (int i = 0; i < 8; i++)
                            {
                                double ang = i * Math.PI / 4.0;
                                float x1 = cx + (float)Math.Cos(ang) * 4.7f * s;
                                float y1 = cy + (float)Math.Sin(ang) * 4.7f * s;
                                float x2 = cx + (float)Math.Cos(ang) * 6.4f * s;
                                float y2 = cy + (float)Math.Sin(ang) * 6.4f * s;
                                g.DrawLine(pen, x1, y1, x2, y2);
                            }
                            break;
                    }
                }
            }
        }

        private sealed class HeroCanvasControl : Control
        {
            private readonly Font _nameFont;
            private readonly Font _pctFont;
            private readonly Font _subFont;
            private readonly Font _linkFont;
            private readonly Font _tinyFont;
            private readonly Action _onRefresh;
            private readonly Action _onAddDevice;
            private readonly Action _onDiagnostics;
            private readonly Action<string, string> _onCommitRename;
            private readonly TextBox _inlineRenameBox;

            private ThemePalette _palette;
            private DeviceBatteryInfo _device;
            private string _displayName;
            private string _remainingText;
            private IList<BatterySample> _historySamples;
            private int _lowThreshold = 20;
            private bool _isRefreshing;
            private bool _isCommittingRename;

            private RectangleF _heroNameRect;
            private RectangleF _refreshLinkRect;
            private RectangleF _renameLinkRect;
            private RectangleF _diagLinkRect;
            private RectangleF _emptyAddBtnRect;
            private int _hoveredLinkIndex = -1; // 0=refresh, 1=rename, 2=diag, 3=emptyAdd, 4=heroName

            public bool IsEditingName => _inlineRenameBox.Visible;

            public HeroCanvasControl(
                Font nameFont,
                Font pctFont,
                Font subFont,
                Font linkFont,
                Font tinyFont,
                Action onRefresh,
                Action onAddDevice,
                Action onDiagnostics,
                Action<string, string> onCommitRename)
            {
                _nameFont = nameFont;
                _pctFont = pctFont;
                _subFont = subFont;
                _linkFont = linkFont;
                _tinyFont = tinyFont;
                _onRefresh = onRefresh;
                _onAddDevice = onAddDevice;
                _onDiagnostics = onDiagnostics;
                _onCommitRename = onCommitRename;

                _inlineRenameBox = new TextBox
                {
                    BorderStyle = BorderStyle.None,
                    TextAlign = HorizontalAlignment.Center,
                    Font = nameFont,
                    Visible = false
                };
                _inlineRenameBox.KeyDown += OnInlineRenameKeyDown;
                _inlineRenameBox.LostFocus += (s, e) => CommitInlineRename();
                Controls.Add(_inlineRenameBox);

                SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint | ControlStyles.OptimizedDoubleBuffer, true);
            }

            public void BeginInlineRename()
            {
                if (_device == null || _palette == null) return;

                float s = UiDrawingHelper.GetDpiScale(this);
                int boxW = Math.Min(UiDrawingHelper.ScalePx(420, s), Math.Max(UiDrawingHelper.ScalePx(220, s), Width - UiDrawingHelper.ScalePx(160, s)));
                _inlineRenameBox.BackColor = _palette.CardBackground;
                _inlineRenameBox.ForeColor = _palette.PrimaryText;
                _inlineRenameBox.Bounds = new Rectangle((Width - boxW) / 2, UiDrawingHelper.ScalePx(20, s), boxW, UiDrawingHelper.ScalePx(34, s));
                _inlineRenameBox.Text = _displayName ?? _device.DefaultName ?? string.Empty;
                _inlineRenameBox.Visible = true;
                _inlineRenameBox.Focus();
                _inlineRenameBox.SelectAll();
                Invalidate();
            }

            private void CommitInlineRename()
            {
                if (_isCommittingRename || !_inlineRenameBox.Visible) return;
                _isCommittingRename = true;
                try
                {
                    string entered = _inlineRenameBox.Text;
                    string devId = _device?.Id;
                    _inlineRenameBox.Visible = false;
                    Invalidate();
                    if (!string.IsNullOrWhiteSpace(entered) && !string.IsNullOrEmpty(devId))
                    {
                        _onCommitRename?.Invoke(devId, entered);
                    }
                }
                finally
                {
                    _isCommittingRename = false;
                }
            }

            private void CancelInlineRename()
            {
                if (!_inlineRenameBox.Visible) return;
                _isCommittingRename = true;
                try
                {
                    _inlineRenameBox.Visible = false;
                    Invalidate();
                }
                finally
                {
                    _isCommittingRename = false;
                }
            }

            private void OnInlineRenameKeyDown(object sender, KeyEventArgs e)
            {
                if (e.KeyCode == Keys.Enter)
                {
                    e.Handled = true;
                    e.SuppressKeyPress = true;
                    CommitInlineRename();
                }
                else if (e.KeyCode == Keys.Escape)
                {
                    e.Handled = true;
                    e.SuppressKeyPress = true;
                    CancelInlineRename();
                }
            }

            public void UpdatePalette(ThemePalette palette)
            {
                _palette = palette;
                BackColor = palette.WindowBackground;
                if (_inlineRenameBox.Visible)
                {
                    _inlineRenameBox.BackColor = palette.CardBackground;
                    _inlineRenameBox.ForeColor = palette.PrimaryText;
                }
                Invalidate();
            }

            public void SetDevice(
                DeviceBatteryInfo device,
                string displayName,
                int lowThreshold,
                bool isRefreshing,
                string remainingText,
                IList<BatterySample> historySamples)
            {
                if (_device != null && (device == null || !string.Equals(_device.Id, device.Id, StringComparison.OrdinalIgnoreCase)))
                {
                    CancelInlineRename();
                }
                _device = device;
                _displayName = displayName;
                _lowThreshold = lowThreshold;
                _isRefreshing = isRefreshing;
                _remainingText = remainingText;
                _historySamples = historySamples;
                Invalidate();
            }

            protected override void OnMouseMove(MouseEventArgs e)
            {
                base.OnMouseMove(e);
                int next = -1;
                if (_device == null)
                {
                    if (_emptyAddBtnRect.Contains(e.Location)) next = 3;
                }
                else
                {
                    if (_refreshLinkRect.Contains(e.Location)) next = 0;
                    else if (_renameLinkRect.Contains(e.Location)) next = 1;
                    else if (_diagLinkRect.Contains(e.Location)) next = 2;
                    else if (_heroNameRect.Contains(e.Location)) next = 4;
                }

                if (next != _hoveredLinkIndex)
                {
                    _hoveredLinkIndex = next;
                    Cursor = next >= 0 ? Cursors.Hand : Cursors.Default;
                    Invalidate();
                }
            }

            protected override void OnMouseClick(MouseEventArgs e)
            {
                base.OnMouseClick(e);
                if (e.Button != MouseButtons.Left) return;

                if (_inlineRenameBox.Visible)
                {
                    CommitInlineRename();
                    return;
                }

                if (_device == null)
                {
                    if (_emptyAddBtnRect.Contains(e.Location)) _onAddDevice?.Invoke();
                    return;
                }

                if (_refreshLinkRect.Contains(e.Location)) _onRefresh?.Invoke();
                else if (_renameLinkRect.Contains(e.Location) || _heroNameRect.Contains(e.Location)) BeginInlineRename();
                else if (_diagLinkRect.Contains(e.Location)) _onDiagnostics?.Invoke();
            }

            protected override void OnPaint(PaintEventArgs e)
            {
                if (_palette == null) return;
                float s = UiDrawingHelper.GetDpiScale(this);
                Graphics g = e.Graphics;
                g.SmoothingMode = SmoothingMode.AntiAlias;
                g.TextRenderingHint = TextRenderingHint.ClearTypeGridFit;
                g.Clear(_palette.WindowBackground);

                float cx = Width / 2f;
                float cy = Height / 2f;

                if (_device == null)
                {
                    DrawEmptyShowcase(g, cx, cy, s);
                    return;
                }

                Color levelColor = ResolveLevelColor();

                // 1. Centered Device Name (clickable or inline editable)
                _heroNameRect = new RectangleF(Math.Max(40f * s, cx - 210f * s), 18f * s, Math.Min(420f * s, Width - 80f * s), 38f * s);
                if (_inlineRenameBox.Visible)
                {
                    using (var accentPen = new Pen(_palette.AccentColor, 2f * s))
                    {
                        g.DrawLine(accentPen, _inlineRenameBox.Left, _inlineRenameBox.Bottom + 2, _inlineRenameBox.Right, _inlineRenameBox.Bottom + 2);
                    }
                }
                else
                {
                    using (var nameBrush = new SolidBrush(_hoveredLinkIndex == 4 ? _palette.AccentColor : _palette.PrimaryText))
                    using (var fmt = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center })
                    {
                        g.DrawString(_displayName ?? _device.DefaultName, _nameFont, nameBrush, _heroNameRect, fmt);
                    }
                }

                // 1b. Brand / Connection & Charging / Low-Battery Badge Pills (hidden during inline rename)
                if (!_inlineRenameBox.Visible)
                {
                    DrawStatusBadges(g, cx, 60f * s, _device, levelColor, s);
                }

                // 2. Soft Radial Ambient Glow behind the hero illustration
                float heroY = Math.Max(150f * s, Math.Min(cy - 48f * s, Height - 275f * s));
                DrawAmbientGlow(g, cx, heroY, 102f * s, levelColor, _device.IsSleeping ? 26 : 54);

                // 3. Large Custom Vector Device Illustration (pure vector scaled around hero center)
                GraphicsState heroState = g.Save();
                g.TranslateTransform(cx, heroY);
                if (Math.Abs(s - 1f) > 0.01f) g.ScaleTransform(s, s);
                DrawHeroDeviceIllustration(g, 0f, 0f, _device, levelColor);
                g.Restore(heroState);

                // 4. Percentage / Status + Slim Rounded Progress Bar + Subtitle
                float statsY = heroY + 84f * s;
                string valueText = _device.BatteryPercent.HasValue
                    ? _device.BatteryPercent.Value + "%"
                    : (_device.IsSleeping ? "離線" : "已連線");

                using (var valBrush = new SolidBrush(_device.IsSleeping ? _palette.MutedText : _palette.PrimaryText))
                using (var fmt = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center })
                {
                    g.DrawString(valueText, _pctFont, valBrush, new RectangleF(cx - 120f * s, statsY, 240f * s, 34f * s), fmt);
                }

                float barW = 220f * s;
                float barH = 6f * s;
                float barX = cx - barW / 2f;
                float barY = statsY + 38f * s;
                using (var trackBrush = new SolidBrush(_palette.ProgressTrack))
                {
                    UiDrawingHelper.FillRoundedRect(g, trackBrush, barX, barY, barW, barH, barH / 2f);
                }

                if (_device.BatteryPercent.HasValue)
                {
                    float ratio = Math.Max(0.04f, Math.Min(1.0f, _device.BatteryPercent.Value / 100f));
                    using (var fillBrush = new SolidBrush(levelColor))
                    {
                        UiDrawingHelper.FillRoundedRect(g, fillBrush, barX, barY, barW * ratio, barH, barH / 2f);
                    }
                }
                else if (!_device.IsSleeping)
                {
                    using (var fillBrush = new SolidBrush(levelColor))
                    {
                        UiDrawingHelper.FillRoundedRect(g, fillBrush, barX, barY, barW, barH, barH / 2f);
                    }
                }

                string sub = BuildSubtitle(_device, _remainingText);
                using (var subBrush = new SolidBrush(_palette.SecondaryText))
                using (var fmt = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center })
                {
                    g.DrawString(sub, _subFont, subBrush, new RectangleF(40f * s, barY + 10f * s, Width - 80f * s, 22f * s), fmt);
                }

                // 5. Subtle action links
                float linkY = barY + 36f * s;
                _refreshLinkRect = new RectangleF(cx - 125f * s, linkY, 76f * s, 24f * s);
                _renameLinkRect = new RectangleF(cx - 38f * s, linkY, 76f * s, 24f * s);
                _diagLinkRect = new RectangleF(cx + 49f * s, linkY, 76f * s, 24f * s);

                DrawSubtleLink(g, _isRefreshing ? "更新中..." : "立即重整", _refreshLinkRect, _hoveredLinkIndex == 0);
                DrawSubtleLink(g, "自訂名稱", _renameLinkRect, _hoveredLinkIndex == 1);
                DrawSubtleLink(g, "裝置診斷", _diagLinkRect, _hoveredLinkIndex == 2);

                // 6. Mini 7-day battery sparkline (rendered cleanly when >= 2 samples & vertical room available)
                float sparkTop = linkY + 30f * s;
                if (_historySamples != null && _historySamples.Count >= 2 && Height - sparkTop >= 58f * s)
                {
                    DrawMiniSparkline(g, new RectangleF(cx - 144f * s, sparkTop, 288f * s, 50f * s), _historySamples, levelColor, s);
                }
            }

            private void DrawEmptyShowcase(Graphics g, float cx, float cy, float s)
            {
                DrawAmbientGlow(g, cx, cy - 36f * s, 90f * s, _palette.AccentColor, 34);
                using (var pen = new Pen(_palette.SecondaryText, 2.2f * s) { StartCap = LineCap.Round, EndCap = LineCap.Round })
                {
                    g.DrawEllipse(pen, cx - 32f * s, cy - 68f * s, 64f * s, 64f * s);
                    g.DrawLine(pen, cx - 14f * s, cy - 36f * s, cx + 14f * s, cy - 36f * s);
                    g.DrawLine(pen, cx, cy - 50f * s, cx, cy - 22f * s);
                }

                using (var titleBrush = new SolidBrush(_palette.PrimaryText))
                using (var subBrush = new SolidBrush(_palette.SecondaryText))
                using (var fmt = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center })
                {
                    g.DrawString("尚未偵測到外設", _nameFont, titleBrush, new RectangleF(40f * s, cy + 12f * s, Width - 80f * s, 34f * s), fmt);
                    g.DrawString("可點擊下方或右上角的 + 按鈕，從電腦 USB 埠加入你的設備", _subFont, subBrush, new RectangleF(40f * s, cy + 48f * s, Width - 80f * s, 24f * s), fmt);
                }

                _emptyAddBtnRect = new RectangleF(cx - 84f * s, cy + 88f * s, 168f * s, 36f * s);
                Color btnColor = _hoveredLinkIndex == 3 ? ControlPaint.Light(_palette.AccentColor, 0.1f) : _palette.AccentColor;
                using (var btnBrush = new SolidBrush(btnColor))
                using (var btnText = new SolidBrush(Color.White))
                using (var fmt = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center })
                {
                    UiDrawingHelper.FillRoundedRect(g, btnBrush, _emptyAddBtnRect.X, _emptyAddBtnRect.Y, _emptyAddBtnRect.Width, _emptyAddBtnRect.Height, 18f * s);
                    g.DrawString("+ 添加 USB 設備", _subFont, btnText, _emptyAddBtnRect, fmt);
                }
            }

            private void DrawSubtleLink(Graphics g, string text, RectangleF rect, bool hovered)
            {
                using (var brush = new SolidBrush(hovered ? _palette.AccentColor : _palette.MutedText))
                using (var fmt = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center })
                {
                    g.DrawString(text, _linkFont, brush, rect, fmt);
                }
            }

            private Color ResolveLevelColor()
            {
                if (_device.IsSleeping) return _palette.MutedText;
                if (_device.IsCharging) return _palette.ChargingColor;
                if (_device.BatteryPercent.HasValue && _device.BatteryPercent.Value <= _lowThreshold) return _palette.LowBatteryColor;
                return _palette.ChargingColor;
            }

            private static string BuildSubtitle(DeviceBatteryInfo dev, string remainingText)
            {
                string conn = DeviceBatteryInfo.GetConnectionDisplayName(dev.ConnectionType);
                if (dev.IsSleeping)
                {
                    return conn + " · 休眠／離線（" + UiDrawingHelper.FormatRelativeTime(dev.LastUpdated) + "）";
                }
                if (dev.IsCharging) return conn + " · 充電中";

                var parts = new List<string> { conn };
                if (!string.IsNullOrEmpty(dev.ExtraInfo) && dev.ExtraInfo.EndsWith("mV", StringComparison.OrdinalIgnoreCase))
                {
                    parts.Add(dev.ExtraInfo);
                }
                else
                {
                    parts.Add("連線中");
                }
                if (!string.IsNullOrEmpty(remainingText))
                {
                    parts.Add(remainingText);
                }
                return string.Join(" · ", parts);
            }

            private void DrawStatusBadges(Graphics g, float cx, float y, DeviceBatteryInfo dev, Color levelColor, float s)
            {
                string brandText = DeviceBatteryInfo.GetConnectionDisplayName(dev.ConnectionType);
                string stateText = null;
                Color stateColor = _palette.SecondaryText;

                if (dev.IsCharging)
                {
                    stateText = "充電中";
                    stateColor = _palette.ChargingColor;
                }
                else if (dev.IsSleeping)
                {
                    stateText = "休眠／離線";
                    stateColor = _palette.MutedText;
                }
                else if (dev.BatteryPercent.HasValue && dev.BatteryPercent.Value <= _lowThreshold)
                {
                    stateText = "電量偏低";
                    stateColor = _palette.LowBatteryColor;
                }

                float h = 21f * s;
                float brandW = g.MeasureString(brandText, _tinyFont).Width + 18f * s;
                float stateW = !string.IsNullOrEmpty(stateText) ? g.MeasureString(stateText, _tinyFont).Width + 18f * s : 0f;
                float gap = stateW > 0f ? 6f * s : 0f;
                float totalW = brandW + gap + stateW;
                float startX = cx - totalW / 2f;

                using (var bgBrush = new SolidBrush(_palette.BadgeBackground))
                using (var borderPen = new Pen(_palette.BorderColor, 1f))
                using (var textBrush = new SolidBrush(_palette.SecondaryText))
                using (var fmt = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center })
                {
                    UiDrawingHelper.FillRoundedRect(g, bgBrush, startX, y, brandW, h, h / 2f);
                    UiDrawingHelper.DrawRoundedRect(g, borderPen, startX, y, brandW, h, h / 2f);
                    g.DrawString(brandText, _tinyFont, textBrush, new RectangleF(startX, y, brandW, h), fmt);
                }

                if (stateW > 0f)
                {
                    float sx = startX + brandW + gap;
                    using (var tintBrush = new SolidBrush(Color.FromArgb(34, stateColor)))
                    using (var borderPen = new Pen(Color.FromArgb(110, stateColor), 1f))
                    using (var textBrush = new SolidBrush(stateColor))
                    using (var fmt = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center })
                    {
                        UiDrawingHelper.FillRoundedRect(g, tintBrush, sx, y, stateW, h, h / 2f);
                        UiDrawingHelper.DrawRoundedRect(g, borderPen, sx, y, stateW, h, h / 2f);
                        g.DrawString(stateText, _tinyFont, textBrush, new RectangleF(sx, y, stateW, h), fmt);
                    }
                }
            }

            private void DrawMiniSparkline(Graphics g, RectangleF rect, IList<BatterySample> samples, Color lineColor, float s)
            {
                using (var bgBrush = new SolidBrush(_palette.CardBackground))
                using (var borderPen = new Pen(_palette.BorderColor, 1f))
                {
                    UiDrawingHelper.FillRoundedRect(g, bgBrush, rect.X, rect.Y, rect.Width, rect.Height, 8f * s);
                    UiDrawingHelper.DrawRoundedRect(g, borderPen, rect.X, rect.Y, rect.Width, rect.Height, 8f * s);
                }

                int minPct = 100;
                int maxPct = 0;
                long minT = long.MaxValue;
                long maxT = long.MinValue;
                for (int i = 0; i < samples.Count; i++)
                {
                    BatterySample sample = samples[i];
                    if (sample.Percent < minPct) minPct = sample.Percent;
                    if (sample.Percent > maxPct) maxPct = sample.Percent;
                    if (sample.UnixSeconds < minT) minT = sample.UnixSeconds;
                    if (sample.UnixSeconds > maxT) maxT = sample.UnixSeconds;
                }

                using (var leftBrush = new SolidBrush(_palette.MutedText))
                using (var rightBrush = new SolidBrush(_palette.SecondaryText))
                using (var leftFmt = new StringFormat { Alignment = StringAlignment.Near, LineAlignment = StringAlignment.Center })
                using (var rightFmt = new StringFormat { Alignment = StringAlignment.Far, LineAlignment = StringAlignment.Center })
                {
                    g.DrawString("近 7 天電量變化", _tinyFont, leftBrush, new RectangleF(rect.X + 10f * s, rect.Y + 3f * s, 130f * s, 16f * s), leftFmt);
                    string rangeText = minPct == maxPct ? maxPct + "%" : string.Format("{0}% ~ {1}%", minPct, maxPct);
                    g.DrawString(rangeText, _tinyFont, rightBrush, new RectangleF(rect.Right - 130f * s, rect.Y + 3f * s, 120f * s, 16f * s), rightFmt);
                }

                float plotX = rect.X + 10f * s;
                float plotY = rect.Y + 21f * s;
                float plotW = rect.Width - 20f * s;
                float plotH = rect.Height - 27f * s;

                var pts = new PointF[samples.Count];
                long spanT = Math.Max(1L, maxT - minT);
                int yMin = Math.Max(0, minPct - 8);
                int yMax = Math.Min(100, Math.Max(yMin + 15, maxPct + 5));
                float ySpan = Math.Max(1f, yMax - yMin);

                for (int i = 0; i < samples.Count; i++)
                {
                    float rx = samples.Count == 1
                        ? 0.5f
                        : (spanT > 1L ? (float)(samples[i].UnixSeconds - minT) / spanT : (float)i / (samples.Count - 1));
                    float ry = (samples[i].Percent - yMin) / ySpan;
                    pts[i] = new PointF(plotX + rx * plotW, plotY + plotH - ry * plotH);
                }

                var areaPts = new PointF[pts.Length + 2];
                Array.Copy(pts, areaPts, pts.Length);
                areaPts[pts.Length] = new PointF(pts[pts.Length - 1].X, plotY + plotH);
                areaPts[pts.Length + 1] = new PointF(pts[0].X, plotY + plotH);
                using (var areaBrush = new SolidBrush(Color.FromArgb(32, lineColor)))
                {
                    g.FillPolygon(areaBrush, areaPts);
                }

                using (var linePen = new Pen(lineColor, 1.8f * s) { LineJoin = LineJoin.Round, StartCap = LineCap.Round, EndCap = LineCap.Round })
                {
                    g.DrawLines(linePen, pts);
                }

                PointF lastPt = pts[pts.Length - 1];
                using (var dotBrush = new SolidBrush(lineColor))
                {
                    g.FillEllipse(dotBrush, lastPt.X - 3f * s, lastPt.Y - 3f * s, 6f * s, 6f * s);
                }
            }

            private static void DrawAmbientGlow(Graphics g, float cx, float cy, float radius, Color color, int maxAlpha)
            {
                using (var path = new GraphicsPath())
                {
                    path.AddEllipse(cx - radius, cy - radius, radius * 2f, radius * 2f);
                    using (var pgb = new PathGradientBrush(path))
                    {
                        pgb.CenterColor = Color.FromArgb(maxAlpha, color);
                        pgb.SurroundColors = new[] { Color.FromArgb(0, color) };
                        g.FillPath(pgb, path);
                    }
                }
            }

            private void DrawHeroDeviceIllustration(Graphics g, float cx, float cy, DeviceBatteryInfo dev, Color accent)
            {
                string lower = ((_displayName ?? "") + " " + (dev.DefaultName ?? "")).ToLowerInvariant();
                bool isMic = lower.Contains("mic") || lower.Contains("pd100") || lower.Contains("podcast") || lower.Contains("yeti") || lower.Contains("quadcast");
                bool isUsb = dev.ConnectionType == DeviceConnectionType.LogitechUsb ||
                             dev.ConnectionType == DeviceConnectionType.StandardHid ||
                             dev.ConnectionType == DeviceConnectionType.ManualUsb ||
                             dev.IsCharging;

                Color bodyFill = _palette.IsDarkApp ? Color.FromArgb(30, 33, 40) : Color.FromArgb(236, 239, 244);
                Color bodyStroke = _palette.IsDarkApp ? Color.FromArgb(88, 96, 112) : Color.FromArgb(148, 156, 170);
                Color highlight = _palette.IsDarkApp ? Color.FromArgb(52, 57, 68) : Color.FromArgb(250, 251, 253);

                if (isMic)
                {
                    DrawMicrophoneHero(g, cx, cy, bodyFill, bodyStroke, accent);
                    return;
                }

                switch (dev.Category)
                {
                    case DeviceCategory.Keyboard:
                        DrawKeyboardHero(g, cx, cy, bodyFill, bodyStroke, highlight, accent, isUsb);
                        break;
                    case DeviceCategory.Headset:
                        DrawHeadsetHero(g, cx, cy, bodyFill, bodyStroke, accent, isUsb);
                        break;
                    case DeviceCategory.Gamepad:
                        DrawGamepadHero(g, cx, cy, bodyFill, bodyStroke, accent);
                        break;
                    case DeviceCategory.Mouse:
                        DrawMouseHero(g, cx, cy, bodyFill, bodyStroke, highlight, accent, isUsb);
                        break;
                    default:
                        DrawUsbModuleHero(g, cx, cy, bodyFill, bodyStroke, accent, isUsb);
                        break;
                }

                if (dev.IsCharging)
                {
                    DrawChargingBoltBadge(g, cx + 52f, cy - 52f, _palette.ChargingColor);
                }
            }

            private static void DrawWirelessWaves(Graphics g, float x, float y, Color accent)
            {
                using (var wavePen = new Pen(Color.FromArgb(170, accent), 1.8f) { StartCap = LineCap.Round, EndCap = LineCap.Round })
                {
                    g.DrawArc(wavePen, x - 6f, y - 6f, 12f, 12f, -65, 90);
                    g.DrawArc(wavePen, x - 11f, y - 11f, 22f, 22f, -65, 90);
                }
            }

            private static void DrawChargingBoltBadge(Graphics g, float bx, float by, Color chargingColor)
            {
                using (var bgBrush = new SolidBrush(Color.FromArgb(46, chargingColor)))
                using (var borderPen = new Pen(chargingColor, 1.3f))
                using (var boltBrush = new SolidBrush(chargingColor))
                {
                    g.FillEllipse(bgBrush, bx - 12f, by - 12f, 24f, 24f);
                    g.DrawEllipse(borderPen, bx - 12f, by - 12f, 24f, 24f);
                    var bolt = new[]
                    {
                        new PointF(bx + 1f, by - 7f),
                        new PointF(bx - 5f, by + 1f),
                        new PointF(bx, by + 1f),
                        new PointF(bx - 1f, by + 7f),
                        new PointF(bx + 5f, by - 1f),
                        new PointF(bx, by - 1f)
                    };
                    g.FillPolygon(boltBrush, bolt);
                }
            }

            private static void DrawMouseHero(Graphics g, float cx, float cy, Color fill, Color stroke, Color highlight, Color accent, bool isUsb)
            {
                if (isUsb)
                {
                    using (var cordPen = new Pen(stroke, 2.5f) { StartCap = LineCap.Round })
                    {
                        g.DrawBezier(cordPen, cx, cy - 64f, cx, cy - 82f, cx + 10f, cy - 88f, cx + 16f, cy - 96f);
                    }
                }
                else
                {
                    DrawWirelessWaves(g, cx + 40f, cy - 52f, accent);
                }

                // Sculpted mouse silhouette
                var bodyRect = new RectangleF(cx - 38f, cy - 64f, 76f, 128f);
                using (var bodyPath = UiDrawingHelper.CreateRoundedRectPath(bodyRect.X, bodyRect.Y, bodyRect.Width, bodyRect.Height, 36f))
                using (var bodyBrush = new LinearGradientBrush(bodyRect, highlight, fill, LinearGradientMode.Vertical))
                using (var borderPen = new Pen(stroke, 2.0f))
                {
                    g.FillPath(bodyBrush, bodyPath);
                    g.DrawPath(borderPen, bodyPath);
                }

                // Left thumb buttons & split button seam
                using (var sideBrush = new SolidBrush(stroke))
                {
                    UiDrawingHelper.FillRoundedRect(g, sideBrush, cx - 40.5f, cy - 20f, 3f, 15f, 1.5f);
                    UiDrawingHelper.FillRoundedRect(g, sideBrush, cx - 40.5f, cy - 1f, 3f, 14f, 1.5f);
                }

                using (var seamPen = new Pen(stroke, 1.5f))
                {
                    g.DrawLine(seamPen, cx - 35f, cy - 20f, cx + 35f, cy - 20f);
                    g.DrawLine(seamPen, cx, cy - 64f, cx, cy - 20f);
                }

                using (var wheelBrush = new SolidBrush(accent))
                {
                    UiDrawingHelper.FillRoundedRect(g, wheelBrush, cx - 4.5f, cy - 48f, 9f, 20f, 4.5f);
                }

                // Subtle tail LED accent arc
                using (var ledPen = new Pen(accent, 2.4f) { StartCap = LineCap.Round, EndCap = LineCap.Round })
                {
                    g.DrawArc(ledPen, cx - 22f, cy + 28f, 44f, 24f, 20, 140);
                }
            }

            private static void DrawMicrophoneHero(Graphics g, float cx, float cy, Color fill, Color stroke, Color accent)
            {
                // Boom arm stem (vertical + angled bracket like Maono PD100X)
                using (var armBrush = new SolidBrush(Color.FromArgb(46, 50, 58)))
                using (var armPen = new Pen(stroke, 2f))
                {
                    UiDrawingHelper.FillRoundedRect(g, armBrush, cx - 6f, cy - 92f, 12f, 44f, 4f);
                    g.DrawLine(armPen, cx, cy - 48f, cx - 26f, cy - 22f);
                    g.DrawLine(armPen, cx - 26f, cy - 22f, cx + 10f, cy + 24f);
                }

                GraphicsState state = g.Save();
                g.TranslateTransform(cx, cy + 8f);
                g.RotateTransform(42f);

                // Rear RGB/glowing collar
                var rearRect = new RectangleF(-26f, -54f, 52f, 44f);
                using (var rgbBrush = new LinearGradientBrush(rearRect, accent, Color.FromArgb(180, 92, 246), LinearGradientMode.Horizontal))
                {
                    UiDrawingHelper.FillRoundedRect(g, rgbBrush, rearRect.X, rearRect.Y, rearRect.Width, rearRect.Height, 10f);
                }

                // Foam mic head
                var headRect = new RectangleF(-27f, -14f, 54f, 72f);
                using (var foamBrush = new SolidBrush(fill))
                using (var borderPen = new Pen(stroke, 1.8f))
                {
                    UiDrawingHelper.FillRoundedRect(g, foamBrush, headRect.X, headRect.Y, headRect.Width, headRect.Height, 18f);
                    UiDrawingHelper.DrawRoundedRect(g, borderPen, headRect.X, headRect.Y, headRect.Width, headRect.Height, 18f);
                }

                // Gain knob detail
                using (var knobBrush = new SolidBrush(Color.FromArgb(20, 22, 26)))
                {
                    g.FillEllipse(knobBrush, -8f, -44f, 16f, 16f);
                }

                g.Restore(state);
            }

            private static void DrawKeyboardHero(Graphics g, float cx, float cy, Color fill, Color stroke, Color highlight, Color accent, bool isUsb)
            {
                if (isUsb)
                {
                    using (var cordPen = new Pen(stroke, 2.4f) { StartCap = LineCap.Round })
                    {
                        g.DrawBezier(cordPen, cx - 36f, cy - 44f, cx - 36f, cy - 62f, cx - 24f, cy - 68f, cx - 18f, cy - 76f);
                    }
                }
                else
                {
                    DrawWirelessWaves(g, cx + 74f, cy - 54f, accent);
                }

                var frame = new RectangleF(cx - 88f, cy - 44f, 176f, 88f);
                using (var brush = new LinearGradientBrush(frame, highlight, fill, LinearGradientMode.Vertical))
                using (var pen = new Pen(stroke, 2f))
                {
                    UiDrawingHelper.FillRoundedRect(g, brush, frame.X, frame.Y, frame.Width, frame.Height, 10f);
                    UiDrawingHelper.DrawRoundedRect(g, pen, frame.X, frame.Y, frame.Width, frame.Height, 10f);
                }

                // Keycap rows with accented Esc key
                using (var keyBrush = new SolidBrush(Color.FromArgb(60, stroke)))
                using (var escBrush = new SolidBrush(Color.FromArgb(190, accent)))
                {
                    for (int row = 0; row < 4; row++)
                    {
                        float ky = frame.Y + 12f + row * 16f;
                        int cols = row == 3 ? 6 : 10;
                        float kw = row == 3 ? 22f : 13f;
                        float gap = 3.5f;
                        float startX = cx - (cols * (kw + gap) - gap) / 2f;
                        for (int col = 0; col < cols; col++)
                        {
                            float w = (row == 3 && col == 2) ? kw * 2.1f : kw;
                            Brush b = (row == 0 && col == 0) ? escBrush : keyBrush;
                            UiDrawingHelper.FillRoundedRect(g, b, startX, ky, w, 11f, 2.5f);
                            startX += w + gap;
                            if (row == 3 && col == 2) col++;
                        }
                    }
                }

                // Bottom accent strip
                using (var accentBrush = new SolidBrush(accent))
                {
                    UiDrawingHelper.FillRoundedRect(g, accentBrush, cx - 50f, frame.Bottom - 7f, 100f, 3f, 1.5f);
                }
            }

            private static void DrawHeadsetHero(Graphics g, float cx, float cy, Color fill, Color stroke, Color accent, bool isUsb)
            {
                if (!isUsb)
                {
                    DrawWirelessWaves(g, cx + 62f, cy - 48f, accent);
                }

                using (var outerBandPen = new Pen(stroke, 10f) { StartCap = LineCap.Round, EndCap = LineCap.Round })
                using (var innerBandPen = new Pen(fill, 4.5f) { StartCap = LineCap.Round, EndCap = LineCap.Round })
                {
                    g.DrawArc(outerBandPen, cx - 58f, cy - 64f, 116f, 102f, 185, 170);
                    g.DrawArc(innerBandPen, cx - 58f, cy - 64f, 116f, 102f, 195, 150);
                }

                using (var fillBrush = new SolidBrush(fill))
                using (var strokePen = new Pen(stroke, 2f))
                using (var accentPen = new Pen(accent, 2.2f))
                using (var boomPen = new Pen(stroke, 2.6f) { StartCap = LineCap.Round })
                using (var micBrush = new SolidBrush(accent))
                {
                    // Left & right earcups
                    UiDrawingHelper.FillRoundedRect(g, fillBrush, cx - 72f, cy - 10f, 28f, 56f, 12f);
                    UiDrawingHelper.FillRoundedRect(g, fillBrush, cx + 44f, cy - 10f, 28f, 56f, 12f);
                    UiDrawingHelper.DrawRoundedRect(g, strokePen, cx - 72f, cy - 10f, 28f, 56f, 12f);
                    UiDrawingHelper.DrawRoundedRect(g, strokePen, cx + 44f, cy - 10f, 28f, 56f, 12f);

                    g.DrawEllipse(accentPen, cx - 64f, cy + 7f, 12f, 22f);
                    g.DrawEllipse(accentPen, cx + 52f, cy + 7f, 12f, 22f);

                    // Boom microphone from left earcup
                    g.DrawBezier(boomPen, cx - 58f, cy + 44f, cx - 54f, cy + 62f, cx - 34f, cy + 62f, cx - 18f, cy + 56f);
                    UiDrawingHelper.FillRoundedRect(g, micBrush, cx - 22f, cy + 52.5f, 11f, 6f, 3f);
                }
            }

            private static void DrawGamepadHero(Graphics g, float cx, float cy, Color fill, Color stroke, Color accent)
            {
                // Top shoulder bumpers
                using (var bumperPen = new Pen(stroke, 3.2f) { StartCap = LineCap.Round })
                {
                    g.DrawArc(bumperPen, cx - 68f, cy - 52f, 44f, 18f, 200, 120);
                    g.DrawArc(bumperPen, cx + 24f, cy - 52f, 44f, 18f, 220, 120);
                }

                // Contoured body with grip handles
                var body = new RectangleF(cx - 78f, cy - 46f, 156f, 88f);
                using (var brush = new SolidBrush(fill))
                using (var pen = new Pen(stroke, 2f))
                {
                    UiDrawingHelper.FillRoundedRect(g, brush, cx - 76f, cy - 10f, 34f, 64f, 16f);
                    UiDrawingHelper.DrawRoundedRect(g, pen, cx - 76f, cy - 10f, 34f, 64f, 16f);
                    UiDrawingHelper.FillRoundedRect(g, brush, cx + 42f, cy - 10f, 34f, 64f, 16f);
                    UiDrawingHelper.DrawRoundedRect(g, pen, cx + 42f, cy - 10f, 34f, 64f, 16f);

                    UiDrawingHelper.FillRoundedRect(g, brush, body.X, body.Y, body.Width, body.Height - 10f, 30f);
                    UiDrawingHelper.DrawRoundedRect(g, pen, body.X, body.Y, body.Width, body.Height - 10f, 30f);

                    // Left D-pad cross
                    g.DrawLine(pen, cx - 54f, cy - 26f, cx - 54f, cy - 6f);
                    g.DrawLine(pen, cx - 64f, cy - 16f, cx - 44f, cy - 16f);

                    // Dual thumbsticks
                    g.DrawEllipse(pen, cx - 34f, cy - 2f, 22f, 22f);
                    g.DrawEllipse(pen, cx + 12f, cy - 2f, 22f, 22f);
                }

                // 4 face buttons on right + top lightbar + glowing guide button
                using (var facePen = new Pen(stroke, 1.5f))
                using (var accentBrush = new SolidBrush(accent))
                {
                    g.DrawEllipse(facePen, cx + 51f, cy - 29f, 7f, 7f);
                    g.DrawEllipse(facePen, cx + 51f, cy - 13f, 7f, 7f);
                    g.DrawEllipse(facePen, cx + 43f, cy - 21f, 7f, 7f);
                    g.DrawEllipse(facePen, cx + 59f, cy - 21f, 7f, 7f);

                    UiDrawingHelper.FillRoundedRect(g, accentBrush, cx - 22f, cy - 42f, 44f, 3.5f, 1.75f);
                    g.FillEllipse(accentBrush, cx - 7f, cy - 24f, 14f, 14f);
                }
            }

            private static void DrawUsbModuleHero(Graphics g, float cx, float cy, Color fill, Color stroke, Color accent, bool hideWaves)
            {
                if (!hideWaves)
                {
                    DrawWirelessWaves(g, cx + 42f, cy - 36f, accent);
                }

                // USB-A metal plug at top
                using (var plugBrush = new SolidBrush(Color.FromArgb(40, stroke)))
                using (var pen = new Pen(stroke, 1.8f))
                {
                    UiDrawingHelper.FillRoundedRect(g, plugBrush, cx - 18f, cy - 64f, 36f, 24f, 4f);
                    UiDrawingHelper.DrawRoundedRect(g, pen, cx - 18f, cy - 64f, 36f, 24f, 4f);
                    g.DrawRectangle(pen, cx - 10f, cy - 56f, 6f, 6f);
                    g.DrawRectangle(pen, cx + 4f, cy - 56f, 6f, 6f);
                }

                var rect = new RectangleF(cx - 34f, cy - 40f, 68f, 92f);
                using (var brush = new SolidBrush(fill))
                using (var pen = new Pen(stroke, 2f))
                using (var accentBrush = new SolidBrush(accent))
                {
                    UiDrawingHelper.FillRoundedRect(g, brush, rect.X, rect.Y, rect.Width, rect.Height, 12f);
                    UiDrawingHelper.DrawRoundedRect(g, pen, rect.X, rect.Y, rect.Width, rect.Height, 12f);
                    UiDrawingHelper.FillRoundedRect(g, accentBrush, cx - 16f, cy - 2f, 32f, 7f, 3.5f);
                }
            }
        }

        private sealed class DevicePillControl : Control
        {
            private DeviceBatteryInfo _device;
            private string _name;
            private string _valText;
            private bool _selected;
            private int _lowThreshold;
            private ThemePalette _palette;
            private readonly Font _font;
            private bool _hovered;

            public string DeviceId => _device?.Id;

            public DevicePillControl(
                DeviceBatteryInfo device,
                string name,
                string valText,
                bool selected,
                int lowThreshold,
                ThemePalette palette,
                Font font)
            {
                _font = font;
                SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint | ControlStyles.OptimizedDoubleBuffer, true);
                Cursor = Cursors.Hand;
                float s = UiDrawingHelper.GetDpiScale(this);
                Height = UiDrawingHelper.ScalePx(36, s);
                Margin = new Padding(0, 0, UiDrawingHelper.ScalePx(8, s), 0);
                UpdateData(device, name, valText, selected, lowThreshold, palette);
            }

            public void UpdateData(
                DeviceBatteryInfo device,
                string name,
                string valText,
                bool selected,
                int lowThreshold,
                ThemePalette palette)
            {
                _device = device;
                _name = name ?? string.Empty;
                _valText = valText ?? string.Empty;
                _selected = selected;
                _lowThreshold = lowThreshold;
                _palette = palette;

                float s = UiDrawingHelper.GetDpiScale(this);
                int targetH = UiDrawingHelper.ScalePx(36, s);
                if (Height != targetH) Height = targetH;
                string shortName = _name.Length > 16 ? _name.Substring(0, 15) + "…" : _name;
                int measured = TextRenderer.MeasureText(shortName + "  " + _valText, _font).Width;
                int targetW = Math.Max(UiDrawingHelper.ScalePx(118, s), Math.Min(UiDrawingHelper.ScalePx(230, s), measured + UiDrawingHelper.ScalePx(36, s)));
                if (Width != targetW)
                {
                    Width = targetW;
                }
                Invalidate();
            }

            protected override void Dispose(bool disposing)
            {
                if (disposing)
                {
                    ContextMenuStrip menu = ContextMenuStrip;
                    ContextMenuStrip = null;
                    DisposeMenuSafely(menu);
                }
                base.Dispose(disposing);
            }

            protected override void OnMouseEnter(EventArgs e)
            {
                base.OnMouseEnter(e);
                _hovered = true;
                Invalidate();
            }

            protected override void OnMouseLeave(EventArgs e)
            {
                base.OnMouseLeave(e);
                _hovered = false;
                Invalidate();
            }

            protected override void OnPaint(PaintEventArgs e)
            {
                float s = UiDrawingHelper.GetDpiScale(this);
                Graphics g = e.Graphics;
                g.SmoothingMode = SmoothingMode.AntiAlias;
                g.TextRenderingHint = TextRenderingHint.ClearTypeGridFit;

                Color bg = _selected ? _palette.CardHoverBackground : (_hovered ? _palette.CardBackground : _palette.BadgeBackground);
                Color border = _selected ? _palette.AccentColor : _palette.BorderColor;
                float radius = Height / 2f;

                using (var brush = new SolidBrush(bg))
                using (var pen = new Pen(border, _selected ? 1.4f : 1f))
                {
                    UiDrawingHelper.FillRoundedRect(g, brush, 0, 0, Width - 1, Height - 1, radius);
                    UiDrawingHelper.DrawRoundedRect(g, pen, 0.5f, 0.5f, Width - 2f, Height - 2f, radius);
                }

                Color dotColor = _device.IsSleeping
                    ? _palette.MutedText
                    : (!_device.IsCharging && _device.BatteryPercent.HasValue && _device.BatteryPercent.Value <= _lowThreshold
                        ? _palette.LowBatteryColor
                        : _palette.AccentColor);
                using (var dotBrush = new SolidBrush(dotColor))
                {
                    float d = 7f * s;
                    g.FillEllipse(dotBrush, 12f * s, Height / 2f - d / 2f, d, d);
                }

                using (var textBrush = new SolidBrush(_selected ? _palette.PrimaryText : _palette.SecondaryText))
                using (var valBrush = new SolidBrush(_device.IsSleeping ? _palette.MutedText : _palette.PrimaryText))
                using (var leftFmt = new StringFormat { Alignment = StringAlignment.Near, LineAlignment = StringAlignment.Center, Trimming = StringTrimming.EllipsisCharacter, FormatFlags = StringFormatFlags.NoWrap })
                using (var rightFmt = new StringFormat { Alignment = StringAlignment.Far, LineAlignment = StringAlignment.Center, FormatFlags = StringFormatFlags.NoWrap })
                {
                    var valRect = new RectangleF(Width - 56f * s, 0, 44f * s, Height);
                    var nameRect = new RectangleF(24f * s, 0, Width - 82f * s, Height);
                    g.DrawString(_name, _font, textBrush, nameRect, leftFmt);
                    g.DrawString(_valText, _font, valBrush, valRect, rightFmt);
                }
            }
        }
    }
}
