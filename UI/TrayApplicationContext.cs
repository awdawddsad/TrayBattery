using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows.Forms;
using Microsoft.Win32;
using TrayBattery.Models;
using TrayBattery.Native;
using TrayBattery.Services;

namespace TrayBattery.UI
{
    public sealed class TrayApplicationContext : ApplicationContext
    {
        private readonly BatteryMonitorService _monitor;
        private readonly ThemeService _themeService;
        private readonly Control _uiInvoker;
        private readonly DeviceChangeWindow _deviceWindow;
        private readonly ContextMenuStrip _contextMenu;

        private readonly Dictionary<string, NotifyIcon> _deviceTrayIcons = new Dictionary<string, NotifyIcon>(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<NotifyIcon, string> _iconRenderKeys = new Dictionary<NotifyIcon, string>();
        private NotifyIcon _masterIcon;

        private FlyoutForm _flyoutForm;
        private DashboardForm _dashboardForm;
        private AddDeviceForm _addDeviceForm;
        private SettingsForm _settingsForm;
        private DiagnosticsForm _diagnosticsForm;

        private ToolStripMenuItem _multiIconMenuItem;
        private ToolStripMenuItem _autoStartMenuItem;
        private bool _cleanedUp;

        public TrayApplicationContext(BatteryMonitorService monitor, ThemeService themeService)
        {
            _monitor = monitor;
            _themeService = themeService;

            _uiInvoker = new Control();
            _uiInvoker.CreateControl();

            _contextMenu = BuildContextMenu();
            _masterIcon = CreateNotifyIcon();

            _deviceWindow = new DeviceChangeWindow(() => _monitor.TriggerDebouncedRefresh(900));

            _monitor.DevicesUpdated += OnDevicesUpdated;
            _monitor.LowBatteryTriggered += OnLowBatteryTriggered;
            _themeService.ThemeChanged += OnThemeChanged;
            SystemEvents.PowerModeChanged += OnPowerModeChanged;

            UpdateTrayIcons();
        }

        private ContextMenuStrip BuildContextMenu()
        {
            var menu = new ContextMenuStrip();

            var dashboardItem = new ToolStripMenuItem("展開主頁面...");
            dashboardItem.Click += (s, e) => OpenDashboard();

            var refreshItem = new ToolStripMenuItem("立即重新整理");
            refreshItem.Click += (s, e) => _monitor.RefreshNowAsync();

            _multiIconMenuItem = new ToolStripMenuItem("多圖示模式")
            {
                CheckOnClick = false,
                Checked = _monitor.GetConfigSnapshot().MultiIconMode
            };
            _multiIconMenuItem.Click += (s, e) =>
            {
                bool next = !_monitor.GetConfigSnapshot().MultiIconMode;
                _monitor.UpdateSettings(cfg => cfg.MultiIconMode = next);
            };

            var addDeviceItem = new ToolStripMenuItem("添加 USB 設備...");
            addDeviceItem.Click += (s, e) => OpenAddDevice();

            var settingsItem = new ToolStripMenuItem("設定與裝置管理...");
            settingsItem.Click += (s, e) => OpenSettings();

            var diagItem = new ToolStripMenuItem("裝置診斷資訊...");
            diagItem.Click += (s, e) => OpenDiagnostics();

            _autoStartMenuItem = new ToolStripMenuItem("開機自動啟動")
            {
                CheckOnClick = false,
                Checked = AutoStartService.IsEnabled()
            };
            _autoStartMenuItem.Click += (s, e) =>
            {
                bool next = !AutoStartService.IsEnabled();
                AutoStartService.SetEnabled(next);
                _autoStartMenuItem.Checked = AutoStartService.IsEnabled();
            };

            var exitItem = new ToolStripMenuItem("結束 TrayBattery");
            exitItem.Click += (s, e) => ExitThread();

            menu.Items.Add(dashboardItem);
            menu.Items.Add(refreshItem);
            menu.Items.Add(_multiIconMenuItem);
            menu.Items.Add(new ToolStripSeparator());
            menu.Items.Add(addDeviceItem);
            menu.Items.Add(settingsItem);
            menu.Items.Add(diagItem);
            menu.Items.Add(_autoStartMenuItem);
            menu.Items.Add(new ToolStripSeparator());
            menu.Items.Add(exitItem);

            menu.Opening += (s, e) =>
            {
                AppConfig cfg = _monitor.GetConfigSnapshot();
                _multiIconMenuItem.Checked = cfg.MultiIconMode;
                _autoStartMenuItem.Checked = AutoStartService.IsEnabled();
                ModernMenuRenderer.ApplyTo(menu, _themeService.GetFlyoutPalette(cfg.FlyoutTheme), showImageMargin: true);
            };

            ModernMenuRenderer.ApplyTo(menu, _themeService.GetFlyoutPalette(_monitor.GetConfigSnapshot().FlyoutTheme), showImageMargin: true);
            return menu;
        }

        private NotifyIcon CreateNotifyIcon()
        {
            var ni = new NotifyIcon
            {
                ContextMenuStrip = _contextMenu,
                Visible = true
            };
            ni.MouseClick += OnTrayIconMouseClick;
            return ni;
        }

        private void OnTrayIconMouseClick(object sender, MouseEventArgs e)
        {
            if (e.Button != MouseButtons.Left) return;
            ToggleFlyout();
        }

        private void ToggleFlyout()
        {
            if (_flyoutForm == null || _flyoutForm.IsDisposed)
            {
                _flyoutForm = new FlyoutForm(
                    _monitor,
                    _themeService,
                    OpenSettings,
                    OpenDiagnostics,
                    OpenAddDevice,
                    OpenDashboard,
                    ExitThread);
            }

            if (_flyoutForm.Visible)
            {
                _flyoutForm.Hide();
                return;
            }

            // Prevent immediate reopen when clicking the tray icon caused Deactivate just milliseconds ago
            if ((DateTime.UtcNow - _flyoutForm.LastDeactivatedUtc).TotalMilliseconds < 180)
            {
                return;
            }

            if (_monitor.IsStale(15))
            {
                _monitor.RefreshNowAsync();
            }

            _flyoutForm.ShowAnimated();
        }

        private void OpenDashboard()
        {
            if (_dashboardForm != null && !_dashboardForm.IsDisposed)
            {
                if (_dashboardForm.WindowState == FormWindowState.Minimized)
                {
                    _dashboardForm.WindowState = FormWindowState.Normal;
                }
                _dashboardForm.Activate();
                return;
            }

            _dashboardForm = new DashboardForm(_monitor, _themeService, OpenAddDevice, OpenSettings, OpenDiagnostics, ExitThread);
            _dashboardForm.FormClosed += (s, e) => _dashboardForm = null;
            _dashboardForm.Show();
        }

        private void OpenAddDevice()
        {
            if (_addDeviceForm != null && !_addDeviceForm.IsDisposed)
            {
                _addDeviceForm.Activate();
                return;
            }

            _addDeviceForm = new AddDeviceForm(_monitor, _themeService);
            _addDeviceForm.FormClosed += (s, e) => _addDeviceForm = null;
            _addDeviceForm.Show();
        }

        private void OpenSettings()
        {
            if (_settingsForm != null && !_settingsForm.IsDisposed)
            {
                _settingsForm.Activate();
                return;
            }

            _settingsForm = new SettingsForm(_monitor, _themeService);
            _settingsForm.FormClosed += (s, e) => _settingsForm = null;
            _settingsForm.Show();
        }

        private void OpenDiagnostics()
        {
            if (_diagnosticsForm != null && !_diagnosticsForm.IsDisposed)
            {
                _diagnosticsForm.Activate();
                return;
            }

            _diagnosticsForm = new DiagnosticsForm(_monitor, _themeService);
            _diagnosticsForm.FormClosed += (s, e) => _diagnosticsForm = null;
            _diagnosticsForm.Show();
        }

        private void OnDevicesUpdated(object sender, EventArgs e)
        {
            RunOnUiThread(() =>
            {
                UpdateTrayIcons();
                if (_flyoutForm != null && !_flyoutForm.IsDisposed && _flyoutForm.Visible)
                {
                    _flyoutForm.RefreshDevices();
                }
            });
        }

        private void OnThemeChanged(object sender, EventArgs e)
        {
            RunOnUiThread(() =>
            {
                UpdateTrayIcons();
                if (_flyoutForm != null && !_flyoutForm.IsDisposed)
                {
                    _flyoutForm.ApplyTheme();
                    if (_flyoutForm.Visible)
                    {
                        _flyoutForm.RefreshDevices();
                    }
                }
                if (_settingsForm != null && !_settingsForm.IsDisposed)
                {
                    _settingsForm.ApplyTheme();
                }
                if (_addDeviceForm != null && !_addDeviceForm.IsDisposed)
                {
                    _addDeviceForm.ApplyTheme();
                }
                if (_diagnosticsForm != null && !_diagnosticsForm.IsDisposed)
                {
                    _diagnosticsForm.ApplyTheme();
                }
            });
        }

        private void OnLowBatteryTriggered(object sender, LowBatteryEventArgs e)
        {
            RunOnUiThread(() =>
            {
                NotifyIcon target = _masterIcon;
                if (_deviceTrayIcons.TryGetValue(e.Device.Id, out NotifyIcon perDeviceIcon))
                {
                    target = perDeviceIcon;
                }
                else if ((target == null || !target.Visible) && _deviceTrayIcons.Count > 0)
                {
                    target = _deviceTrayIcons.Values.FirstOrDefault(i => i.Visible) ?? _deviceTrayIcons.Values.First();
                }

                if (target != null && target.Visible)
                {
                    string pctText = e.Device.BatteryPercent.HasValue ? e.Device.BatteryPercent.Value + "%" : "偏低";
                    target.BalloonTipTitle = "外設電量偏低";
                    target.BalloonTipText = string.Format("{0} 目前電量僅剩 {1}，請留意充電。", e.DisplayName, pctText);
                    target.BalloonTipIcon = ToolTipIcon.Warning;
                    target.ShowBalloonTip(5000);
                }
            });
        }

        private void OnPowerModeChanged(object sender, PowerModeChangedEventArgs e)
        {
            if (e.Mode == PowerModes.Resume)
            {
                _monitor.TriggerDebouncedRefresh(2000);
            }
        }

        private void RunOnUiThread(Action action)
        {
            if (_cleanedUp || _uiInvoker.IsDisposed) return;
            Action guarded = () =>
            {
                if (_cleanedUp || _uiInvoker.IsDisposed) return;
                action();
            };

            if (_uiInvoker.InvokeRequired)
            {
                try
                {
                    _uiInvoker.BeginInvoke(guarded);
                }
                catch
                {
                }
            }
            else
            {
                guarded();
            }
        }

        private void UpdateTrayIcons()
        {
            IList<DeviceBatteryInfo> visibleDevices = _monitor.GetMergedVisibleDevicesSnapshot();
            AppConfig config = _monitor.GetConfigSnapshot();
            bool darkTaskbar = _themeService.Current.IsDarkTaskbar;
            int threshold = config.LowBatteryThreshold;

            if (config.MultiIconMode && visibleDevices.Count > 0)
            {
                if (_masterIcon != null)
                {
                    _masterIcon.Visible = false;
                }

                var activeIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                foreach (var dev in visibleDevices)
                {
                    activeIds.Add(dev.Id);
                    NotifyIcon iconHost;
                    if (!_deviceTrayIcons.TryGetValue(dev.Id, out iconHost))
                    {
                        iconHost = CreateNotifyIcon();
                        _deviceTrayIcons[dev.Id] = iconHost;
                    }

                    string displayName = config.GetDisplayName(dev);
                    string tooltip = BuildSingleDeviceTooltip(displayName, dev);
                    SetNotifyIconAppearance(host: iconHost, percent: dev.BatteryPercent, isCharging: dev.IsCharging, isUsbConnected: IsUsbConnection(dev), isSleeping: dev.IsSleeping, lowThreshold: threshold, isDarkTaskbar: darkTaskbar, useNumeric: true, tooltip: tooltip);
                }

                var toRemove = _deviceTrayIcons.Keys.Where(k => !activeIds.Contains(k)).ToList();
                foreach (string key in toRemove)
                {
                    DisposeNotifyIcon(_deviceTrayIcons[key]);
                    _deviceTrayIcons.Remove(key);
                }
            }
            else
            {
                foreach (var kv in _deviceTrayIcons)
                {
                    DisposeNotifyIcon(kv.Value);
                }
                _deviceTrayIcons.Clear();

                if (_masterIcon == null)
                {
                    _masterIcon = CreateNotifyIcon();
                }

                DeviceBatteryInfo primary = PickPrimaryDevice(visibleDevices, config);
                bool useNumeric = config.UseNumericTrayIcon;
                if (primary != null)
                {
                    string tooltip = BuildSummaryTooltip(visibleDevices, config);
                    SetNotifyIconAppearance(_masterIcon, primary.BatteryPercent, primary.IsCharging, IsUsbConnection(primary), primary.IsSleeping, threshold, darkTaskbar, useNumeric, tooltip);
                }
                else
                {
                    SetNotifyIconAppearance(_masterIcon, null, false, false, false, threshold, darkTaskbar, useNumeric, "TrayBattery - 尚無可用無線外設");
                }
                _masterIcon.Visible = true;
            }
        }

        private static bool IsUsbConnection(DeviceBatteryInfo dev)
        {
            if (dev == null) return false;
            return dev.ConnectionType == DeviceConnectionType.LogitechUsb ||
                   dev.ConnectionType == DeviceConnectionType.StandardHid ||
                   dev.ConnectionType == DeviceConnectionType.ManualUsb;
        }

        private static DeviceBatteryInfo PickPrimaryDevice(IList<DeviceBatteryInfo> visibleDevices, AppConfig config)
        {
            if (visibleDevices == null || visibleDevices.Count == 0) return null;

            if (!string.IsNullOrEmpty(config.PinnedDeviceId))
            {
                var pinned = visibleDevices.FirstOrDefault(d => d.MatchesId(config.PinnedDeviceId));
                if (pinned != null) return pinned;
            }

            return visibleDevices
                .OrderBy(d => d.IsSleeping)
                .ThenByDescending(d => IsUsbConnection(d) || d.IsCharging)
                .ThenBy(d => d.BatteryPercent ?? 999)
                .FirstOrDefault();
        }

        private static string BuildSingleDeviceTooltip(string displayName, DeviceBatteryInfo dev)
        {
            if (!dev.BatteryPercent.HasValue)
            {
                return ClampTooltip(displayName + ": " + (dev.IsSleeping ? "離線" : "已連線"));
            }
            string pct = dev.BatteryPercent.Value + "%";
            string suffix = dev.IsCharging ? " (充電中)" : (dev.IsSleeping ? " (休眠)" : string.Empty);
            return ClampTooltip(displayName + ": " + pct + suffix);
        }

        private static string BuildSummaryTooltip(IList<DeviceBatteryInfo> visibleDevices, AppConfig config)
        {
            if (visibleDevices.Count == 1)
            {
                return BuildSingleDeviceTooltip(config.GetDisplayName(visibleDevices[0]), visibleDevices[0]);
            }

            var parts = new List<string>();
            foreach (var dev in visibleDevices.Take(3))
            {
                string name = config.GetDisplayName(dev);
                if (name.Length > 12) name = name.Substring(0, 11) + "…";
                string pct = dev.BatteryPercent.HasValue ? dev.BatteryPercent.Value + "%" : (dev.IsSleeping ? "離線" : "已連線");
                parts.Add(name + " " + pct);
            }
            return ClampTooltip(string.Join(" | ", parts));
        }

        private static string ClampTooltip(string text)
        {
            if (string.IsNullOrEmpty(text)) return "TrayBattery";
            // .NET Framework 4.7.2 NotifyIcon.Text enforces max 63 characters
            return text.Length <= 63 ? text : text.Substring(0, 62) + "…";
        }

        private void SetNotifyIconAppearance(
            NotifyIcon host,
            int? percent,
            bool isCharging,
            bool isUsbConnected,
            bool isSleeping,
            int lowThreshold,
            bool isDarkTaskbar,
            bool useNumeric,
            string tooltip)
        {
            string clamped = ClampTooltip(tooltip);
            if (!string.Equals(host.Text, clamped, StringComparison.Ordinal))
            {
                host.Text = clamped;
            }

            string renderKey = string.Format("{0}|{1}|{2}|{3}|{4}|{5}|{6}",
                percent.HasValue ? percent.Value.ToString() : "null",
                isCharging,
                isUsbConnected,
                isSleeping,
                lowThreshold,
                isDarkTaskbar,
                useNumeric);

            string existingKey;
            if (host.Icon != null && _iconRenderKeys.TryGetValue(host, out existingKey) && existingKey == renderKey)
            {
                return;
            }

            Icon oldIcon = host.Icon;
            Icon nextIcon = useNumeric
                ? TrayIconRenderer.RenderBatteryIcon(percent, isCharging, isSleeping, lowThreshold, isDarkTaskbar)
                : TrayIconRenderer.RenderCompactStatusIcon(percent, isCharging, isUsbConnected, isSleeping, lowThreshold, isDarkTaskbar);
            host.Icon = nextIcon;
            _iconRenderKeys[host] = renderKey;
            oldIcon?.Dispose();
        }

        private void DisposeNotifyIcon(NotifyIcon ni)
        {
            if (ni == null) return;
            _iconRenderKeys.Remove(ni);
            ni.Visible = false;
            Icon icon = ni.Icon;
            ni.Icon = null;
            icon?.Dispose();
            ni.Dispose();
        }

        private void CleanupResources()
        {
            if (_cleanedUp) return;
            _cleanedUp = true;

            _monitor.DevicesUpdated -= OnDevicesUpdated;
            _monitor.LowBatteryTriggered -= OnLowBatteryTriggered;
            _themeService.ThemeChanged -= OnThemeChanged;
            SystemEvents.PowerModeChanged -= OnPowerModeChanged;

            _deviceWindow?.Dispose();

            foreach (var kv in _deviceTrayIcons)
            {
                DisposeNotifyIcon(kv.Value);
            }
            _deviceTrayIcons.Clear();
            DisposeNotifyIcon(_masterIcon);
            _masterIcon = null;

            _flyoutForm?.Dispose();
            _dashboardForm?.Dispose();
            _addDeviceForm?.Dispose();
            _settingsForm?.Dispose();
            _diagnosticsForm?.Dispose();
            _contextMenu?.Dispose();
            _uiInvoker?.Dispose();
        }

        protected override void ExitThreadCore()
        {
            CleanupResources();
            base.ExitThreadCore();
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                CleanupResources();
            }
            base.Dispose(disposing);
        }

        private sealed class DeviceChangeWindow : NativeWindow, IDisposable
        {
            private readonly Action _onDeviceChanged;
            private IntPtr _hidNotifyHandle;

            public DeviceChangeWindow(Action onDeviceChanged)
            {
                _onDeviceChanged = onDeviceChanged;
                CreateHandle(new CreateParams());
                RegisterHidNotifications();
            }

            private void RegisterHidNotifications()
            {
                try
                {
                    Guid hidGuid;
                    Win32Native.HidD_GetHidGuid(out hidGuid);

                    var filter = new Win32Native.DEV_BROADCAST_DEVICEINTERFACE
                    {
                        dbcc_size = Marshal.SizeOf(typeof(Win32Native.DEV_BROADCAST_DEVICEINTERFACE)),
                        dbcc_devicetype = Win32Native.DBT_DEVTYP_DEVICEINTERFACE,
                        dbcc_classguid = hidGuid
                    };

                    IntPtr ptr = Marshal.AllocHGlobal(filter.dbcc_size);
                    try
                    {
                        Marshal.StructureToPtr(filter, ptr, false);
                        _hidNotifyHandle = Win32Native.RegisterDeviceNotification(Handle, ptr, Win32Native.DEVICE_NOTIFY_WINDOW_HANDLE);
                    }
                    finally
                    {
                        Marshal.FreeHGlobal(ptr);
                    }
                }
                catch
                {
                    // Fallback to standard WM_DEVICECHANGE broadcast if registration fails
                }
            }

            protected override void WndProc(ref Message m)
            {
                if (m.Msg == Win32Native.WM_DEVICECHANGE)
                {
                    long wParam = m.WParam.ToInt64();
                    if (wParam == Win32Native.DBT_DEVICEARRIVAL || wParam == Win32Native.DBT_DEVICEREMOVECOMPLETE)
                    {
                        _onDeviceChanged?.Invoke();
                    }
                }
                base.WndProc(ref m);
            }

            public void Dispose()
            {
                if (_hidNotifyHandle != IntPtr.Zero)
                {
                    Win32Native.UnregisterDeviceNotification(_hidNotifyHandle);
                    _hidNotifyHandle = IntPtr.Zero;
                }
                DestroyHandle();
            }
        }
    }
}
