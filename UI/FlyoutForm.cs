using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Text;
using System.Runtime.InteropServices;
using System.Windows.Forms;
using TrayBattery.Models;
using TrayBattery.Native;
using TrayBattery.Services;

namespace TrayBattery.UI
{
    public sealed class FlyoutForm : Form
    {
        private readonly BatteryMonitorService _monitor;
        private readonly ThemeService _themeService;
        private readonly Action _openSettingsAction;
        private readonly Action _openDiagnosticsAction;
        private readonly Action _openAddDeviceAction;
        private readonly Action _openDashboardAction;
        private readonly Action _exitAppAction;
        private readonly ToolTip _toolTip;
        private readonly Font _baseFont;
        private readonly Font _titleFont;
        private readonly Font _emptyMsgFont;
        private readonly Font _rowNameFont;
        private readonly Font _rowAgeFont;
        private readonly Font _rowPctFont;

        private ThemePalette _activePalette;

        private readonly List<DeviceRowControl> _rowControls = new List<DeviceRowControl>();
        private readonly System.Windows.Forms.Timer _animTimer;
        private readonly System.Windows.Forms.Timer _shimmerTimer;

        private Panel _headerPanel;
        private Label _titleLabel;
        private HeaderIconButton _addButton;
        private HeaderIconButton _expandButton;
        private HeaderIconButton _moreButton;
        private Panel _contentPanel;
        private ContextMenuStrip _moreMenu;

        private int _animTick;
        private int _animStartY;
        private int _animTargetY;
        private float _shimmerPhase;
        private bool _isMenuOpen;
        private bool _isInlineRenaming;
        private bool ShouldSuppressDeactivate => _isMenuOpen || _isInlineRenaming;
        public DateTime LastDeactivatedUtc { get; private set; } = DateTime.MinValue;

        public FlyoutForm(
            BatteryMonitorService monitor,
            ThemeService themeService,
            Action openSettingsAction,
            Action openDiagnosticsAction,
            Action openAddDeviceAction = null,
            Action openDashboardAction = null,
            Action exitAppAction = null)
        {
            _monitor = monitor;
            _themeService = themeService;
            _openSettingsAction = openSettingsAction;
            _openDiagnosticsAction = openDiagnosticsAction;
            _openAddDeviceAction = openAddDeviceAction;
            _openDashboardAction = openDashboardAction;
            _exitAppAction = exitAppAction;
            _toolTip = new ToolTip();

            _baseFont = new Font("Microsoft JhengHei UI", 9.5f);
            _titleFont = new Font("Microsoft JhengHei UI", 10.5f, FontStyle.Bold);
            _emptyMsgFont = new Font("Microsoft JhengHei UI", 9f);
            _rowNameFont = new Font("Microsoft JhengHei UI", 9.8f, FontStyle.Bold);
            _rowAgeFont = new Font("Microsoft JhengHei UI", 8.5f, FontStyle.Regular);
            _rowPctFont = new Font("Segoe UI", 10.5f, FontStyle.Bold);

            _animTimer = new System.Windows.Forms.Timer { Interval = 15 };
            _animTimer.Tick += OnAnimationTick;

            _shimmerTimer = new System.Windows.Forms.Timer { Interval = 30 };
            _shimmerTimer.Tick += OnShimmerTick;

            FormBorderStyle = FormBorderStyle.None;
            ShowInTaskbar = false;
            TopMost = true;
            StartPosition = FormStartPosition.Manual;
            Width = S(342);
            Height = S(180);
            DoubleBuffered = true;
            Font = _baseFont;
            KeyPreview = true;

            BuildLayout();
            ApplyTheme();
            RefreshDevices();
        }

        private int S(int px)
        {
            return UiDrawingHelper.ScalePx(px, UiDrawingHelper.GetDpiScale(this));
        }

        protected override void OnDpiChanged(DpiChangedEventArgs e)
        {
            base.OnDpiChanged(e);
            ApplyDpiLayoutMetrics();
            _rowControls.Clear();
            RefreshDevices();
        }

        private void ApplyDpiLayoutMetrics()
        {
            Width = S(342);
            if (_headerPanel != null)
            {
                _headerPanel.Height = S(46);
                _titleLabel.Location = new Point(S(18), S(13));
                Size btnSize = new Size(S(30), S(28));
                _addButton.Size = btnSize;
                _expandButton.Size = btnSize;
                _moreButton.Size = btnSize;
                _addButton.Location = new Point(Width - S(110), S(9));
                _expandButton.Location = new Point(Width - S(76), S(9));
                _moreButton.Location = new Point(Width - S(42), S(9));
            }
            if (_contentPanel != null)
            {
                _contentPanel.Padding = new Padding(S(10), 0, S(10), S(12));
            }
        }

        private void BuildLayout()
        {
            Padding = new Padding(1, 3, 1, 1);

            _headerPanel = new Panel
            {
                Dock = DockStyle.Top,
                Height = S(46)
            };

            _titleLabel = new Label
            {
                Text = _monitor.IsDemoMode ? "外設電量（示範）" : "外設電量",
                AutoSize = true,
                Font = _titleFont,
                Location = new Point(S(18), S(13))
            };

            _addButton = new HeaderIconButton(HeaderIconButton.IconKind.Add)
            {
                Location = new Point(Width - S(110), S(9)),
                Size = new Size(S(30), S(28))
            };
            _toolTip.SetToolTip(_addButton, "添加 USB 設備");
            _addButton.Click += (s, e) =>
            {
                Hide();
                _openAddDeviceAction?.Invoke();
            };

            _expandButton = new HeaderIconButton(HeaderIconButton.IconKind.Expand)
            {
                Location = new Point(Width - S(76), S(9)),
                Size = new Size(S(30), S(28))
            };
            _toolTip.SetToolTip(_expandButton, "展開主頁面");
            _expandButton.Click += (s, e) =>
            {
                Hide();
                _openDashboardAction?.Invoke();
            };

            _moreButton = new HeaderIconButton(HeaderIconButton.IconKind.More)
            {
                Location = new Point(Width - S(42), S(9)),
                Size = new Size(S(30), S(28))
            };
            _toolTip.SetToolTip(_moreButton, "更多選項");
            _moreButton.Click += (s, e) => ShowMoreMenu();

            _headerPanel.Controls.Add(_titleLabel);
            _headerPanel.Controls.Add(_addButton);
            _headerPanel.Controls.Add(_expandButton);
            _headerPanel.Controls.Add(_moreButton);

            _contentPanel = new Panel
            {
                Dock = DockStyle.Fill,
                AutoScroll = true,
                Padding = new Padding(S(10), 0, S(10), S(12))
            };

            Controls.Add(_contentPanel);
            Controls.Add(_headerPanel);
        }

        private void ShowMoreMenu()
        {
            if (_moreMenu == null)
            {
                _moreMenu = new ContextMenuStrip();
                var refreshItem = new ToolStripMenuItem("立即重新整理");
                refreshItem.Click += (s, e) =>
                {
                    _monitor.RefreshNowAsync();
                    EnsureShimmerState();
                };

                var dashboardItem = new ToolStripMenuItem("展開主頁面...");
                dashboardItem.Click += (s, e) =>
                {
                    Hide();
                    _openDashboardAction?.Invoke();
                };

                var addItem = new ToolStripMenuItem("添加 USB 設備...");
                addItem.Click += (s, e) =>
                {
                    Hide();
                    _openAddDeviceAction?.Invoke();
                };

                var settingsItem = new ToolStripMenuItem("設定與裝置管理...");
                settingsItem.Click += (s, e) =>
                {
                    Hide();
                    _openSettingsAction?.Invoke();
                };

                var diagItem = new ToolStripMenuItem("裝置診斷資訊...");
                diagItem.Click += (s, e) =>
                {
                    Hide();
                    _openDiagnosticsAction?.Invoke();
                };

                var autoStartItem = new ToolStripMenuItem("開機自動啟動") { CheckOnClick = false };
                autoStartItem.Click += (s, e) => AutoStartService.SetEnabled(!AutoStartService.IsEnabled());

                var exitItem = new ToolStripMenuItem("結束 TrayBattery");
                exitItem.Click += (s, e) =>
                {
                    Hide();
                    _exitAppAction?.Invoke();
                };

                _moreMenu.Items.Add(refreshItem);
                _moreMenu.Items.Add(dashboardItem);
                _moreMenu.Items.Add(addItem);
                _moreMenu.Items.Add(new ToolStripSeparator());
                _moreMenu.Items.Add(settingsItem);
                _moreMenu.Items.Add(diagItem);
                _moreMenu.Items.Add(autoStartItem);
                _moreMenu.Items.Add(new ToolStripSeparator());
                _moreMenu.Items.Add(exitItem);

                _moreMenu.Opening += (s, e) =>
                {
                    _isMenuOpen = true;
                    autoStartItem.Checked = AutoStartService.IsEnabled();
                };
                _moreMenu.Closed += (s, e) =>
                {
                    _isMenuOpen = false;
                };
            }

            ModernMenuRenderer.ApplyTo(_moreMenu, GetActivePalette(), showImageMargin: true);
            _moreMenu.Show(_moreButton, new Point(0, _moreButton.Height + 2));
        }

        public void ShowAnimated()
        {
            RefreshDevices();
            EnsureShimmerState();

            Point target = ComputeTargetLocation();
            _animTimer.Stop();
            _animTick = 0;
            _animTargetY = target.Y;
            _animStartY = target.Y + 10;

            Location = new Point(target.X, _animStartY);
            Opacity = 0.05;
            Show();
            Activate();
            _animTimer.Start();
        }

        public void EnsureShimmerState()
        {
            if (IsDisposed) return;
            if (_monitor.IsRefreshing)
            {
                if (!_shimmerTimer.Enabled)
                {
                    _shimmerPhase = 0f;
                    _shimmerTimer.Start();
                }
            }
            else if (_shimmerTimer.Enabled)
            {
                _shimmerTimer.Stop();
                Invalidate(new Rectangle(0, 0, Width, 4));
            }
        }

        private void OnAnimationTick(object sender, EventArgs e)
        {
            _animTick++;
            const int totalTicks = 8; // 8 * 15ms = 120ms
            if (_animTick >= totalTicks)
            {
                _animTimer.Stop();
                Location = new Point(Location.X, _animTargetY);
                Opacity = 0.96;
                return;
            }

            double t = (double)_animTick / totalTicks;
            double eased = 1.0 - Math.Pow(1.0 - t, 3);
            int y = _animStartY + (int)Math.Round((_animTargetY - _animStartY) * eased);
            Location = new Point(Location.X, y);
            Opacity = 0.05 + 0.91 * eased;
        }

        private void OnShimmerTick(object sender, EventArgs e)
        {
            if (!_monitor.IsRefreshing || !Visible)
            {
                _shimmerTimer.Stop();
                Invalidate(new Rectangle(0, 0, Width, 4));
                return;
            }

            _shimmerPhase += 0.09f;
            if (_shimmerPhase > 1.3f) _shimmerPhase = -0.3f;
            Invalidate(new Rectangle(0, 0, Width, 4));
        }

        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            ApplyDwmAttributes();
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            ThemePalette palette = _activePalette ?? RefreshActivePalette();
            using (var pen = new Pen(palette.BorderColor, 1))
            {
                e.Graphics.DrawRectangle(pen, 0, 0, Width - 1, Height - 1);
            }

            if (_monitor.IsRefreshing)
            {
                float segW = Width * 0.36f;
                float segX = _shimmerPhase * Width;
                using (var brush = new LinearGradientBrush(
                    new RectangleF(segX, 1f, segW, 2f),
                    Color.Transparent,
                    palette.AccentColor,
                    LinearGradientMode.Horizontal))
                {
                    var blend = new ColorBlend(3)
                    {
                        Colors = new[] { Color.Transparent, palette.AccentColor, Color.Transparent },
                        Positions = new[] { 0f, 0.5f, 1f }
                    };
                    brush.InterpolationColors = blend;
                    e.Graphics.FillRectangle(brush, Math.Max(1f, segX), 1f, Math.Min(Width - 2f, segW), 2f);
                }
            }
        }

        protected override void OnKeyDown(KeyEventArgs e)
        {
            base.OnKeyDown(e);
            if (e.KeyCode == Keys.Escape && !_rowControls.Exists(r => r.IsEditingName))
            {
                Hide();
            }
        }

        protected override void OnDeactivate(EventArgs e)
        {
            base.OnDeactivate(e);
            if (!ShouldSuppressDeactivate && Visible)
            {
                _animTimer.Stop();
                _shimmerTimer.Stop();
                LastDeactivatedUtc = DateTime.UtcNow;
                Hide();
            }
        }

        private Point ComputeTargetLocation()
        {
            Screen screen = Screen.FromPoint(Cursor.Position);
            Rectangle wa = screen.WorkingArea;
            int x = wa.Right - Width - 12;
            int y = wa.Bottom - Height - 12;
            if (x < wa.Left + 8) x = wa.Left + 8;
            if (y < wa.Top + 8) y = wa.Top + 8;
            return new Point(x, y);
        }

        public void PositionNearCursorOrTray()
        {
            Location = ComputeTargetLocation();
        }

        private ThemePalette RefreshActivePalette()
        {
            _activePalette = _themeService.GetFlyoutPalette(_monitor.GetConfigSnapshot().FlyoutTheme);
            return _activePalette;
        }

        private ThemePalette GetActivePalette()
        {
            return _activePalette ?? RefreshActivePalette();
        }

        public void ApplyTheme()
        {
            ThemePalette palette = RefreshActivePalette();
            BackColor = palette.WindowBackground;
            _headerPanel.BackColor = palette.WindowBackground;
            _contentPanel.BackColor = palette.WindowBackground;
            _titleLabel.ForeColor = palette.PrimaryText;

            _addButton.UpdatePalette(palette);
            _expandButton.UpdatePalette(palette);
            _moreButton.UpdatePalette(palette);

            ApplyDwmAttributes();
            Invalidate();
        }

        private void ApplyDwmAttributes()
        {
            if (!IsHandleCreated) return;
            ThemePalette palette = GetActivePalette();
            UiDrawingHelper.ApplyDwmDarkAndCorners(Handle, palette.IsDarkApp, roundedCorners: true);

            try
            {
                // Subtle Win11 Acrylic blur behind layered flyout
                uint tintAbgr = palette.IsDarkApp ? 0xD8202227u : 0xE6F4F5F7u;
                var accent = new Win32Native.ACCENT_POLICY
                {
                    AccentState = Win32Native.ACCENT_ENABLE_ACRYLICBLURBEHIND,
                    AccentFlags = 2,
                    GradientColor = tintAbgr
                };
                int size = Marshal.SizeOf(typeof(Win32Native.ACCENT_POLICY));
                IntPtr ptr = Marshal.AllocHGlobal(size);
                try
                {
                    Marshal.StructureToPtr(accent, ptr, false);
                    var data = new Win32Native.WINDOWCOMPOSITIONATTRIBDATA
                    {
                        Attribute = Win32Native.WCA_ACCENT_POLICY,
                        Data = ptr,
                        SizeOfData = size
                    };
                    Win32Native.SetWindowCompositionAttribute(Handle, ref data);
                }
                finally
                {
                    Marshal.FreeHGlobal(ptr);
                }
            }
            catch
            {
            }
        }

        public void RefreshDevices()
        {
            if (IsDisposed) return;
            if (InvokeRequired)
            {
                try
                {
                    BeginInvoke((Action)RefreshDevices);
                }
                catch
                {
                }
                return;
            }

            AppConfig config = _monitor.GetConfigSnapshot();
            _activePalette = _themeService.GetFlyoutPalette(config.FlyoutTheme);
            ThemePalette palette = _activePalette;

            BackColor = palette.WindowBackground;
            _headerPanel.BackColor = palette.WindowBackground;
            _contentPanel.BackColor = palette.WindowBackground;
            _titleLabel.ForeColor = palette.PrimaryText;
            _addButton.UpdatePalette(palette);
            _expandButton.UpdatePalette(palette);
            _moreButton.UpdatePalette(palette);
            ApplyDwmAttributes();
            Invalidate();

            EnsureShimmerState();
            IList<DeviceBatteryInfo> visibleDevices = _monitor.GetMergedVisibleDevicesSnapshot();

            // Check if existing row controls match the exact same device IDs to update in-place with zero flicker
            if (visibleDevices.Count > 0 && CanUpdateRowsInPlace(visibleDevices))
            {
                for (int i = 0; i < visibleDevices.Count; i++)
                {
                    DeviceBatteryInfo dev = visibleDevices[i];
                    string displayName = config.GetDisplayName(dev);
                    string badgeText = ResolveRowBadge(dev);
                    _rowControls[i].UpdateData(dev, displayName, badgeText, config.LowBatteryThreshold, palette);
                }
                return;
            }

            _isInlineRenaming = false;
            _contentPanel.SuspendLayout();
            _rowControls.Clear();
            while (_contentPanel.Controls.Count > 0)
            {
                Control old = _contentPanel.Controls[0];
                _contentPanel.Controls.RemoveAt(0);
                old.Dispose();
            }

            if (visibleDevices.Count == 0)
            {
                var emptyPanel = CreateEmptyStatePanel(palette);
                _contentPanel.Controls.Add(emptyPanel);
                Height = S(192);
            }
            else
            {
                int rowHeight = S(58);
                int y = S(2);
                int rowWidth = Width - S(22);

                foreach (var dev in visibleDevices)
                {
                    DeviceRowControl row = CreateDeviceRow(dev, config, rowWidth, rowHeight, palette);
                    row.Location = new Point(S(10), y);
                    _rowControls.Add(row);
                    _contentPanel.Controls.Add(row);
                    y += rowHeight + S(2);
                }

                int desiredHeight = Math.Min(S(430), Math.Max(S(120), S(48) + y + S(10)));
                Height = desiredHeight;
                if (y > Height - S(54))
                {
                    foreach (Control c in _contentPanel.Controls)
                    {
                        c.Width = Width - S(38);
                    }
                }
            }

            _contentPanel.ResumeLayout();
            if (Visible && !_animTimer.Enabled)
            {
                PositionNearCursorOrTray();
            }
        }

        private bool CanUpdateRowsInPlace(IList<DeviceBatteryInfo> visibleDevices)
        {
            if (_rowControls.Count != visibleDevices.Count) return false;
            for (int i = 0; i < visibleDevices.Count; i++)
            {
                if (!string.Equals(_rowControls[i].DeviceId, visibleDevices[i].Id, StringComparison.OrdinalIgnoreCase))
                {
                    return false;
                }
            }
            return true;
        }

        private Control CreateEmptyStatePanel(ThemePalette palette)
        {
            var panel = new Panel
            {
                Width = Width - S(24),
                Height = S(126),
                Location = new Point(S(11), S(4)),
                BackColor = palette.WindowBackground
            };

            var msg = new Label
            {
                Text = "尚未偵測到回報電量的外設。\r\n請確認藍牙外設已連線或滑鼠未休眠。",
                Location = new Point(S(8), S(12)),
                Width = panel.Width - S(16),
                Height = S(46),
                ForeColor = palette.SecondaryText,
                Font = _emptyMsgFont
            };

            var addBtn = new Button
            {
                Text = "添加 USB 設備",
                Location = new Point(S(8), S(70)),
                Width = S(132),
                Height = S(30),
                FlatStyle = FlatStyle.Flat,
                BackColor = palette.AccentColor,
                ForeColor = Color.White,
                Cursor = Cursors.Hand
            };
            addBtn.FlatAppearance.BorderSize = 0;
            addBtn.Click += (s, e) =>
            {
                Hide();
                _openAddDeviceAction?.Invoke();
            };

            var diagBtn = new Button
            {
                Text = "裝置診斷資訊",
                Location = new Point(S(148), S(70)),
                Width = S(132),
                Height = S(30),
                FlatStyle = FlatStyle.Flat,
                BackColor = palette.ButtonBackground,
                ForeColor = palette.PrimaryText,
                Cursor = Cursors.Hand
            };
            diagBtn.FlatAppearance.BorderSize = 0;
            diagBtn.Click += (s, e) =>
            {
                Hide();
                _openDiagnosticsAction?.Invoke();
            };

            panel.Controls.Add(msg);
            panel.Controls.Add(addBtn);
            panel.Controls.Add(diagBtn);
            return panel;
        }

        private string ResolveRowBadge(DeviceBatteryInfo dev)
        {
            if (dev == null) return null;
            if (dev.IsSleeping) return UiDrawingHelper.FormatRelativeTime(dev.LastUpdated);
            if (dev.IsCharging) return "充電中";
            return _monitor.GetEstimatedRemainingText(dev);
        }

        private DeviceRowControl CreateDeviceRow(DeviceBatteryInfo dev, AppConfig config, int width, int height, ThemePalette palette)
        {
            string displayName = config.GetDisplayName(dev);
            string badgeText = ResolveRowBadge(dev);

            var row = new DeviceRowControl(
                dev,
                displayName,
                badgeText,
                config.LowBatteryThreshold,
                palette,
                _rowNameFont,
                _rowAgeFont,
                _rowPctFont)
            {
                Size = new Size(width, height)
            };

            var rowMenu = new ContextMenuStrip();
            var renameItem = new ToolStripMenuItem("自訂名稱");
            renameItem.Click += (s, e) => BeginInlineRenameOnRow(row);

            var hideItem = new ToolStripMenuItem("隱藏此裝置");
            hideItem.Click += (s, e) => _monitor.UpdateSettings(cfg =>
            {
                cfg.SetHidden(row.DeviceId, true);
                if (row.CurrentDevice?.AliasIds != null)
                {
                    for (int i = 0; i < row.CurrentDevice.AliasIds.Count; i++)
                    {
                        cfg.SetHidden(row.CurrentDevice.AliasIds[i], true);
                    }
                }
            });

            var pinItem = new ToolStripMenuItem("釘選為主顯示裝置");
            pinItem.Click += (s, e) =>
            {
                string pinnedId = _monitor.GetConfigSnapshot().PinnedDeviceId;
                bool currentlyPinned = row.CurrentDevice != null
                    ? row.CurrentDevice.MatchesId(pinnedId)
                    : string.Equals(pinnedId, row.DeviceId, StringComparison.OrdinalIgnoreCase);
                _monitor.UpdateSettings(cfg => cfg.PinnedDeviceId = currentlyPinned ? string.Empty : row.DeviceId);
            };

            var expandItem = new ToolStripMenuItem("展開主頁面...");
            expandItem.Click += (s, e) =>
            {
                Hide();
                _openDashboardAction?.Invoke();
            };

            var addItem = new ToolStripMenuItem("添加 USB 設備...");
            addItem.Click += (s, e) =>
            {
                Hide();
                _openAddDeviceAction?.Invoke();
            };

            var diagItem = new ToolStripMenuItem("裝置診斷資訊...");
            diagItem.Click += (s, e) =>
            {
                Hide();
                _openDiagnosticsAction?.Invoke();
            };

            var refreshItem = new ToolStripMenuItem("立即重新整理");
            refreshItem.Click += (s, e) =>
            {
                _monitor.RefreshNowAsync();
                EnsureShimmerState();
            };

            rowMenu.Items.Add(renameItem);
            rowMenu.Items.Add(hideItem);
            rowMenu.Items.Add(pinItem);
            if (dev.Id != null && dev.Id.StartsWith("manual-usb:", StringComparison.OrdinalIgnoreCase))
            {
                var removeManualItem = new ToolStripMenuItem("移除此手動設備");
                removeManualItem.Click += (s, e) => _monitor.RemoveManualUsbDevice(row.DeviceId);
                rowMenu.Items.Add(removeManualItem);
            }
            rowMenu.Items.Add(new ToolStripSeparator());
            rowMenu.Items.Add(expandItem);
            rowMenu.Items.Add(addItem);
            rowMenu.Items.Add(diagItem);
            rowMenu.Items.Add(refreshItem);

            rowMenu.Opening += (s, e) =>
            {
                _isMenuOpen = true;
                string pinnedId = _monitor.GetConfigSnapshot().PinnedDeviceId;
                bool pinnedNow = row.CurrentDevice != null
                    ? row.CurrentDevice.MatchesId(pinnedId)
                    : string.Equals(pinnedId, row.DeviceId, StringComparison.OrdinalIgnoreCase);
                pinItem.Text = pinnedNow ? "取消釘選為主裝置" : "釘選為主顯示裝置";
                ModernMenuRenderer.ApplyTo(rowMenu, GetActivePalette(), showImageMargin: false);
            };
            rowMenu.Closed += (s, e) => { _isMenuOpen = false; };
            row.ContextMenuStrip = rowMenu;

            return row;
        }

        private void BeginInlineRenameOnRow(DeviceRowControl row)
        {
            if (row == null || row.IsDisposed) return;
            _isInlineRenaming = true;
            row.BeginInlineRename(newName =>
            {
                _isInlineRenaming = false;
                if (!string.IsNullOrWhiteSpace(newName))
                {
                    string trimmed = newName.Trim();
                    string id = row.DeviceId;
                    List<string> aliases = row.CurrentDevice?.AliasIds != null
                        ? new List<string>(row.CurrentDevice.AliasIds)
                        : null;
                    _monitor.UpdateSettings(cfg =>
                    {
                        cfg.CustomNames[id] = trimmed;
                        if (aliases != null)
                        {
                            for (int i = 0; i < aliases.Count; i++)
                            {
                                cfg.CustomNames[aliases[i]] = trimmed;
                            }
                        }
                    });
                }
            });
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                _animTimer?.Stop();
                _animTimer?.Dispose();
                _shimmerTimer?.Stop();
                _shimmerTimer?.Dispose();
                _moreMenu?.Dispose();
                _toolTip?.Dispose();
                _baseFont?.Dispose();
                _titleFont?.Dispose();
                _emptyMsgFont?.Dispose();
                _rowNameFont?.Dispose();
                _rowAgeFont?.Dispose();
                _rowPctFont?.Dispose();
            }
            base.Dispose(disposing);
        }

        private sealed class HeaderIconButton : Control
        {
            public enum IconKind
            {
                Add,
                Expand,
                More
            }

            private readonly IconKind _kind;
            private ThemePalette _palette;
            private bool _hovered;

            public HeaderIconButton(IconKind kind)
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
                float scale = UiDrawingHelper.GetDpiScale(this);
                Graphics g = e.Graphics;
                g.SmoothingMode = SmoothingMode.AntiAlias;

                if (_hovered && Enabled)
                {
                    using (var hoverBrush = new SolidBrush(_palette.CardHoverBackground))
                    {
                        UiDrawingHelper.FillRoundedRect(g, hoverBrush, 0, 0, Width - 1, Height - 1, 6f * scale);
                    }
                }

                // Dimmed until hovered for cleaner minimalist look
                Color iconColor = _hovered && Enabled ? _palette.PrimaryText : _palette.MutedText;
                if (!Enabled) iconColor = _palette.ProgressTrack;

                using (var pen = new Pen(iconColor, 1.5f * scale) { StartCap = LineCap.Round, EndCap = LineCap.Round })
                using (var dotBrush = new SolidBrush(iconColor))
                {
                    if (_kind == IconKind.Add)
                    {
                        float cx = Width / 2f;
                        float cy = Height / 2f;
                        float r = 5.2f * scale;
                        g.DrawLine(pen, cx - r, cy, cx + r, cy);
                        g.DrawLine(pen, cx, cy - r, cx, cy + r);
                    }
                    else if (_kind == IconKind.Expand)
                    {
                        float x = 8.5f * scale;
                        float y = 7.5f * scale;
                        float s = 12.5f * scale;
                        g.DrawLine(pen, x + 5f * scale, y, x, y);
                        g.DrawLine(pen, x, y, x, y + s);
                        g.DrawLine(pen, x, y + s, x + s, y + s);
                        g.DrawLine(pen, x + s, y + s, x + s, y + 7.5f * scale);

                        g.DrawLine(pen, x + 5.5f * scale, y + 7f * scale, x + s, y);
                        g.DrawLine(pen, x + s - 4.2f * scale, y, x + s, y);
                        g.DrawLine(pen, x + s, y, x + s, y + 4.2f * scale);
                    }
                    else
                    {
                        float cy = Height / 2f - 1.5f * scale;
                        float cx = Width / 2f;
                        float d = 3f * scale;
                        g.FillEllipse(dotBrush, cx - 6.5f * scale, cy, d, d);
                        g.FillEllipse(dotBrush, cx - 1.5f * scale, cy, d, d);
                        g.FillEllipse(dotBrush, cx + 3.5f * scale, cy, d, d);
                    }
                }
            }
        }

        private sealed class DeviceRowControl : Control
        {
            private DeviceBatteryInfo _device;
            private string _displayName;
            private string _sleepingAge;
            private int _lowThreshold;
            private ThemePalette _palette;
            private readonly Font _nameFont;
            private readonly Font _ageFont;
            private readonly Font _pctFont;
            private readonly TextBox _inlineEditBox;
            private Action<string> _onInlineFinish;
            private bool _isClosingInline;
            private bool _hovered;

            public string DeviceId => _device?.Id;
            public DeviceBatteryInfo CurrentDevice => _device;
            public bool IsEditingName => _inlineEditBox.Visible;

            public DeviceRowControl(
                DeviceBatteryInfo device,
                string displayName,
                string sleepingAge,
                int lowThreshold,
                ThemePalette palette,
                Font nameFont,
                Font ageFont,
                Font pctFont)
            {
                _device = device;
                _displayName = displayName;
                _sleepingAge = sleepingAge;
                _lowThreshold = lowThreshold;
                _palette = palette;
                _nameFont = nameFont;
                _ageFont = ageFont;
                _pctFont = pctFont;

                _inlineEditBox = new TextBox
                {
                    BorderStyle = BorderStyle.None,
                    Font = nameFont,
                    Visible = false
                };
                _inlineEditBox.KeyDown += OnInlineEditKeyDown;
                _inlineEditBox.LostFocus += (s, e) => EndInlineEdit(commit: true);
                Controls.Add(_inlineEditBox);

                SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.SupportsTransparentBackColor, true);
                BackColor = Color.Transparent;
            }

            public void BeginInlineRename(Action<string> onFinish)
            {
                _onInlineFinish = onFinish;
                float scale = UiDrawingHelper.GetDpiScale(this);
                int maxW = Math.Max(UiDrawingHelper.ScalePx(80, scale), Width - UiDrawingHelper.ScalePx(110, scale));
                _inlineEditBox.BackColor = _palette.CardBackground;
                _inlineEditBox.ForeColor = _palette.PrimaryText;
                _inlineEditBox.Bounds = new Rectangle(
                    UiDrawingHelper.ScalePx(44, scale),
                    UiDrawingHelper.ScalePx(11, scale),
                    maxW,
                    UiDrawingHelper.ScalePx(20, scale));
                _inlineEditBox.Text = _displayName ?? string.Empty;
                _inlineEditBox.Visible = true;
                _inlineEditBox.Focus();
                _inlineEditBox.SelectAll();
                Invalidate();
            }

            private void EndInlineEdit(bool commit)
            {
                if (_isClosingInline || !_inlineEditBox.Visible) return;
                _isClosingInline = true;
                try
                {
                    string text = commit ? _inlineEditBox.Text : null;
                    _inlineEditBox.Visible = false;
                    Invalidate();
                    _onInlineFinish?.Invoke(text);
                    _onInlineFinish = null;
                }
                finally
                {
                    _isClosingInline = false;
                }
            }

            private void OnInlineEditKeyDown(object sender, KeyEventArgs e)
            {
                if (e.KeyCode == Keys.Enter)
                {
                    e.Handled = true;
                    e.SuppressKeyPress = true;
                    EndInlineEdit(commit: true);
                }
                else if (e.KeyCode == Keys.Escape)
                {
                    e.Handled = true;
                    e.SuppressKeyPress = true;
                    EndInlineEdit(commit: false);
                }
            }

            public void UpdateData(
                DeviceBatteryInfo device,
                string displayName,
                string sleepingAge,
                int lowThreshold,
                ThemePalette palette)
            {
                _device = device;
                _displayName = displayName;
                _sleepingAge = sleepingAge;
                _lowThreshold = lowThreshold;
                _palette = palette;
                Invalidate();
            }

            protected override void Dispose(bool disposing)
            {
                if (disposing)
                {
                    if (_onInlineFinish != null)
                    {
                        Action<string> cb = _onInlineFinish;
                        _onInlineFinish = null;
                        cb(null);
                    }
                    ContextMenuStrip menu = ContextMenuStrip;
                    ContextMenuStrip = null;
                    menu?.Dispose();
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
                float scale = UiDrawingHelper.GetDpiScale(this);
                Graphics g = e.Graphics;
                g.SmoothingMode = SmoothingMode.AntiAlias;
                g.TextRenderingHint = TextRenderingHint.ClearTypeGridFit;

                if (_hovered)
                {
                    using (var hoverBrush = new SolidBrush(_palette.CardHoverBackground))
                    {
                        UiDrawingHelper.FillRoundedRect(g, hoverBrush, 0, 0, Width - 1, Height - 1, 8f * scale);
                    }
                }

                bool isSleeping = _device.IsSleeping;
                bool isCharging = _device.IsCharging;
                bool isUsb = _device.ConnectionType == DeviceConnectionType.LogitechUsb ||
                             _device.ConnectionType == DeviceConnectionType.StandardHid ||
                             _device.ConnectionType == DeviceConnectionType.ManualUsb;

                Color textColor = isSleeping ? _palette.MutedText : _palette.PrimaryText;
                Color barColor;
                if (isSleeping)
                {
                    barColor = _palette.MutedText;
                }
                else if (isCharging)
                {
                    barColor = _palette.ChargingColor;
                }
                else if (_device.BatteryPercent.HasValue && _device.BatteryPercent.Value <= _lowThreshold)
                {
                    barColor = _palette.LowBatteryColor;
                }
                else
                {
                    barColor = _palette.ChargingColor;
                }

                GraphicsState glyphState = g.Save();
                if (Math.Abs(scale - 1f) > 0.01f) g.ScaleTransform(scale, scale);
                DrawDeviceGlyph(g, isUsb, isCharging, isCharging ? _palette.ChargingColor : (isSleeping ? _palette.MutedText : _palette.SecondaryText));
                g.Restore(glyphState);

                string pctText = _device.BatteryPercent.HasValue
                    ? _device.BatteryPercent.Value + "%"
                    : (isSleeping ? "離線" : "已連線");
                int pctWidth = UiDrawingHelper.ScalePx(_device.BatteryPercent.HasValue ? 52 : 58, scale);
                Font statusFont = _device.BatteryPercent.HasValue ? _pctFont : _ageFont;
                var pctRect = new Rectangle(
                    Width - pctWidth - UiDrawingHelper.ScalePx(8, scale),
                    UiDrawingHelper.ScalePx(9, scale),
                    pctWidth,
                    UiDrawingHelper.ScalePx(24, scale));
                using (var pctBrush = new SolidBrush(textColor))
                using (var pctFormat = new StringFormat { Alignment = StringAlignment.Far, LineAlignment = StringAlignment.Center })
                {
                    g.DrawString(pctText, statusFont, pctBrush, pctRect, pctFormat);
                }

                int nameX = UiDrawingHelper.ScalePx(44, scale);
                int maxNameRight = Width - pctWidth - UiDrawingHelper.ScalePx(14, scale);
                using (var nameBrush = new SolidBrush(textColor))
                using (var ageBrush = new SolidBrush(_palette.MutedText))
                {
                    int ageWidth = 0;
                    if (!string.IsNullOrEmpty(_sleepingAge))
                    {
                        SizeF ageSize = g.MeasureString(_sleepingAge, _ageFont);
                        ageWidth = (int)Math.Ceiling(ageSize.Width) + UiDrawingHelper.ScalePx(6, scale);
                    }

                    int availableNameW = Math.Max(UiDrawingHelper.ScalePx(40, scale), maxNameRight - nameX - ageWidth);
                    var nameRect = new RectangleF(nameX, 9f * scale, availableNameW, 24f * scale);
                    using (var nameFormat = new StringFormat
                    {
                        Alignment = StringAlignment.Near,
                        LineAlignment = StringAlignment.Center,
                        Trimming = StringTrimming.EllipsisCharacter,
                        FormatFlags = StringFormatFlags.NoWrap
                    })
                    {
                        g.DrawString(_displayName, _nameFont, nameBrush, nameRect, nameFormat);
                        if (!string.IsNullOrEmpty(_sleepingAge))
                        {
                            SizeF measuredName = g.MeasureString(_displayName, _nameFont, availableNameW, nameFormat);
                            float ageX = nameX + Math.Min(availableNameW, measuredName.Width) + 4f * scale;
                            var ageRect = new RectangleF(ageX, 10f * scale, Math.Max(0f, maxNameRight - ageX), 22f * scale);
                            g.DrawString(_sleepingAge, _ageFont, ageBrush, ageRect, nameFormat);
                        }
                    }
                }

                float barX = 44f * scale;
                float barY = 39f * scale;
                float barW = Width - barX - 10f * scale;
                float barH = 5f * scale;

                using (var trackBrush = new SolidBrush(_palette.ProgressTrack))
                {
                    UiDrawingHelper.FillRoundedRect(g, trackBrush, barX, barY, barW, barH, barH / 2f);
                }

                if (_device.BatteryPercent.HasValue)
                {
                    float ratio = Math.Max(0.04f, Math.Min(1.0f, _device.BatteryPercent.Value / 100f));
                    using (var fillBrush = new SolidBrush(barColor))
                    {
                        UiDrawingHelper.FillRoundedRect(g, fillBrush, barX, barY, barW * ratio, barH, barH / 2f);
                    }
                }
                else if (!isSleeping)
                {
                    using (var fillBrush = new SolidBrush(barColor))
                    {
                        UiDrawingHelper.FillRoundedRect(g, fillBrush, barX, barY, barW, barH, barH / 2f);
                    }
                }
            }

            private void DrawDeviceGlyph(Graphics g, bool isUsbPlug, bool isCharging, Color color)
            {
                if (isCharging)
                {
                    using (var boltBrush = new SolidBrush(color))
                    {
                        var bolt = new[]
                        {
                            new PointF(23.5f, 19f),
                            new PointF(17.5f, 28.5f),
                            new PointF(21.5f, 28.5f),
                            new PointF(20.5f, 37f),
                            new PointF(26.5f, 27.5f),
                            new PointF(22.5f, 27.5f)
                        };
                        g.FillPolygon(boltBrush, bolt);
                    }
                    return;
                }

                using (var pen = new Pen(color, 1.5f) { StartCap = LineCap.Round, EndCap = LineCap.Round })
                {
                    if (isUsbPlug)
                    {
                        GraphicsState state = g.Save();
                        g.TranslateTransform(22f, 28f);
                        g.RotateTransform(-45f);

                        g.DrawLine(pen, 4.5f, -2.2f, 8.2f, -2.2f);
                        g.DrawLine(pen, 4.5f, 2.2f, 8.2f, 2.2f);
                        g.DrawLine(pen, 4.5f, -4.5f, 4.5f, 4.5f);
                        g.DrawArc(pen, -4.5f, -4.5f, 9f, 9f, 90, 180);
                        g.DrawLine(pen, 0f, -4.5f, 4.5f, -4.5f);
                        g.DrawLine(pen, 0f, 4.5f, 4.5f, 4.5f);
                        g.DrawLine(pen, -4.5f, 0f, -8.5f, 0f);

                        g.Restore(state);
                        return;
                    }

                    string lower = ((_displayName ?? string.Empty) + " " + (_device.DefaultName ?? string.Empty)).ToLowerInvariant();
                    if (lower.Contains("mic") || lower.Contains("pd100") || lower.Contains("podcast") || lower.Contains("yeti"))
                    {
                        UiDrawingHelper.DrawRoundedRect(g, pen, 18.5f, 19f, 7f, 11f, 3.5f);
                        g.DrawArc(pen, 15.5f, 22f, 13f, 11f, 0, 180);
                        g.DrawLine(pen, 22f, 33f, 22f, 36.5f);
                        g.DrawLine(pen, 18f, 36.5f, 26f, 36.5f);
                        return;
                    }

                    switch (_device.Category)
                    {
                        case DeviceCategory.Keyboard:
                            g.DrawRectangle(pen, 12.5f, 21.5f, 19f, 12f);
                            g.DrawLine(pen, 15.5f, 25.5f, 17.5f, 25.5f);
                            g.DrawLine(pen, 20.5f, 25.5f, 23.5f, 25.5f);
                            g.DrawLine(pen, 26.5f, 25.5f, 28.5f, 25.5f);
                            g.DrawLine(pen, 16.5f, 29.5f, 27.5f, 29.5f);
                            break;
                        case DeviceCategory.Headset:
                            g.DrawArc(pen, 13.5f, 18.5f, 17f, 17f, 180, 180);
                            g.DrawRectangle(pen, 12.5f, 26.5f, 3.5f, 7.5f);
                            g.DrawRectangle(pen, 28f, 26.5f, 3.5f, 7.5f);
                            g.DrawLine(pen, 15f, 34f, 20f, 36f);
                            break;
                        case DeviceCategory.Gamepad:
                            g.DrawArc(pen, 12.5f, 21f, 19f, 12f, 180, 180);
                            g.DrawLine(pen, 12.5f, 27.5f, 12.5f, 33f);
                            g.DrawLine(pen, 31.5f, 27.5f, 31.5f, 33f);
                            g.DrawLine(pen, 16.5f, 27f, 19.5f, 27f);
                            g.DrawLine(pen, 18f, 25.5f, 18f, 28.5f);
                            g.DrawEllipse(pen, 25f, 25.5f, 2f, 2f);
                            g.DrawEllipse(pen, 28f, 27.5f, 2f, 2f);
                            break;
                        default:
                            g.DrawEllipse(pen, 15.5f, 18.5f, 13f, 19f);
                            g.DrawLine(pen, 22f, 22f, 22f, 25.5f);
                            break;
                    }
                }
            }
        }
    }
}
