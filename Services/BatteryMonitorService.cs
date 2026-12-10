using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using TrayBattery.Models;
using TrayBattery.Providers;

namespace TrayBattery.Services
{
    public sealed class LowBatteryEventArgs : EventArgs
    {
        public DeviceBatteryInfo Device { get; set; }
        public string DisplayName { get; set; }
    }

    public sealed class BatteryMonitorService : IDisposable
    {
        private readonly ConfigService _configService;
        private readonly BatteryHistoryService _historyService;
        private readonly List<IBatteryProvider> _providers;
        private readonly System.Threading.Timer _pollTimer;
        private readonly System.Threading.Timer _debounceTimer;
        private readonly object _stateLock = new object();
        private readonly HashSet<string> _notifiedLowDevices = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        private int _isRefreshingFlag;
        private int _pendingRefreshFlag;
        private bool _disposed;
        private List<DeviceBatteryInfo> _currentDevices = new List<DeviceBatteryInfo>();

        public event EventHandler DevicesUpdated;
        public event EventHandler<LowBatteryEventArgs> LowBatteryTriggered;

        public AppConfig Config { get; private set; }
        public bool IsDemoMode { get; }
        public DateTime? LastPollTime { get; private set; }
        public bool IsRefreshing => Interlocked.CompareExchange(ref _isRefreshingFlag, 0, 0) != 0;

        public BatteryMonitorService(ConfigService configService, bool demoMode)
        {
            _configService = configService;
            IsDemoMode = demoMode;
            Config = _configService.Load();

            string cfgDir = Path.GetDirectoryName(_configService.ConfigPath);
            string historyPath = !string.IsNullOrEmpty(cfgDir) ? Path.Combine(cfgDir, "history.json") : null;
            _historyService = new BatteryHistoryService(historyPath);

            _providers = new List<IBatteryProvider>
            {
                new BluetoothBatteryProvider(),
                new LogitechHidppProvider(),
                new SonyGamepadProvider(),
                new RazerHidProvider(),
                new GamingHeadsetProvider(),
                new VendorWirelessProvider(),
                new StandardHidBatteryProvider(),
                new CustomHidRuleProvider(),
                new ManualUsbDeviceProvider(() => GetConfigSnapshot().ManualUsbDevices)
            };

            if (demoMode)
            {
                _providers.Add(new SimulatedBatteryProvider());
            }

            // Initialize runtime device list from persisted snapshots as sleeping until live poll confirms
            if (!demoMode && Config.LastKnownDevices != null && Config.LastKnownDevices.Count > 0)
            {
                foreach (var kv in Config.LastKnownDevices)
                {
                    if (kv.Value != null)
                    {
                        _currentDevices.Add(kv.Value.ToDeviceInfo(isSleeping: true));
                    }
                }
            }

            int intervalMs = Math.Max(30, Config.PollIntervalSeconds) * 1000;
            _pollTimer = new System.Threading.Timer(_ => RefreshNowAsync(), null, Timeout.Infinite, Timeout.Infinite);
            _debounceTimer = new System.Threading.Timer(_ => RefreshNowAsync(), null, Timeout.Infinite, Timeout.Infinite);
            _pollTimer.Change(400, intervalMs);
        }

        public AppConfig GetConfigSnapshot()
        {
            lock (_stateLock)
            {
                return Config.CloneSnapshot();
            }
        }

        public IList<DeviceBatteryInfo> GetAllDevicesSnapshot()
        {
            lock (_stateLock)
            {
                return _currentDevices
                    .Select(d => d.Clone())
                    .OrderBy(d => d.IsSleeping)
                    .ThenBy(d => d.BatteryPercent ?? 999)
                    .ThenBy(d => Config.GetDisplayName(d), StringComparer.CurrentCultureIgnoreCase)
                    .ToList();
            }
        }

        public IList<DeviceBatteryInfo> GetVisibleDevicesSnapshot()
        {
            lock (_stateLock)
            {
                return _currentDevices
                    .Where(d => !Config.IsHidden(d.Id))
                    .Select(d => d.Clone())
                    .OrderBy(d => d.IsSleeping)
                    .ThenBy(d => d.BatteryPercent ?? 999)
                    .ThenBy(d => Config.GetDisplayName(d), StringComparer.CurrentCultureIgnoreCase)
                    .ToList();
            }
        }

        public bool IsStale(int maxAgeSeconds)
        {
            return !LastPollTime.HasValue || (DateTime.Now - LastPollTime.Value).TotalSeconds >= maxAgeSeconds;
        }

        public IList<DeviceBatteryInfo> GetMergedVisibleDevicesSnapshot()
        {
            IList<DeviceBatteryInfo> visible = GetVisibleDevicesSnapshot();
            AppConfig cfg = GetConfigSnapshot();

            // Group Logitech/Razer/ASUS ROG/USB-wired & 2.4G entries sharing the same normalized base name
            var groups = new Dictionary<string, List<DeviceBatteryInfo>>(StringComparer.OrdinalIgnoreCase);
            var nonMergeable = new List<DeviceBatteryInfo>();

            foreach (var dev in visible)
            {
                if (dev.ConnectionType == DeviceConnectionType.LogitechUsb ||
                    dev.ConnectionType == DeviceConnectionType.Logitech24G ||
                    dev.ConnectionType == DeviceConnectionType.StandardHid ||
                    dev.ConnectionType == DeviceConnectionType.RazerWireless ||
                    dev.ConnectionType == DeviceConnectionType.AsusRog)
                {
                    string baseName = NormalizeDeviceBaseName(dev.DefaultName);
                    if (!string.IsNullOrEmpty(baseName))
                    {
                        List<DeviceBatteryInfo> bucket;
                        if (!groups.TryGetValue(baseName, out bucket))
                        {
                            bucket = new List<DeviceBatteryInfo>();
                            groups[baseName] = bucket;
                        }
                        bucket.Add(dev);
                        continue;
                    }
                }
                nonMergeable.Add(dev);
            }

            var merged = new List<DeviceBatteryInfo>(nonMergeable);
            foreach (var bucket in groups.Values)
            {
                if (bucket.Count == 1)
                {
                    merged.Add(bucket[0]);
                    continue;
                }

                // Prefer active (non-sleeping) device, preferring USB/Wired if both live
                DeviceBatteryInfo bestLive = bucket
                    .Where(d => !d.IsSleeping)
                    .OrderByDescending(d => d.ConnectionType == DeviceConnectionType.LogitechUsb ||
                                            d.ConnectionType == DeviceConnectionType.StandardHid ||
                                            (!string.IsNullOrEmpty(d.DefaultName) && d.DefaultName.EndsWith("(Wired)", StringComparison.OrdinalIgnoreCase)))
                    .ThenByDescending(d => d.LastUpdated)
                    .FirstOrDefault();

                if (bestLive != null)
                {
                    merged.Add(bestLive);
                }
                else
                {
                    // All entries sleeping: keep only the most recently updated entry
                    merged.Add(bucket.OrderByDescending(d => d.LastUpdated).First());
                }
            }

            return merged
                .OrderBy(d => d.IsSleeping)
                .ThenBy(d => d.BatteryPercent ?? 999)
                .ThenBy(d => cfg.GetDisplayName(d), StringComparer.CurrentCultureIgnoreCase)
                .ToList();
        }

        public IList<BatterySample> GetDeviceHistorySnapshot(string deviceId)
        {
            if (string.IsNullOrEmpty(deviceId)) return new List<BatterySample>();
            if (IsDemoMode && deviceId.StartsWith("demo:", StringComparison.OrdinalIgnoreCase))
            {
                return BuildDemoHistory(deviceId);
            }
            return _historyService.GetRecentSamples(deviceId);
        }

        public string GetEstimatedRemainingText(DeviceBatteryInfo device)
        {
            if (device == null || string.IsNullOrEmpty(device.Id) || device.IsSleeping || device.IsCharging || !device.BatteryPercent.HasValue)
            {
                return null;
            }
            if (IsDemoMode && device.Id.StartsWith("demo:", StringComparison.OrdinalIgnoreCase))
            {
                IList<BatterySample> demoSamples = BuildDemoHistory(device.Id);
                TimeSpan? demoEst = BatteryHistoryService.EstimateFromSamples(demoSamples, device.BatteryPercent.Value, BatteryHistoryService.ToUnixSeconds(DateTime.UtcNow));
                return BatteryHistoryService.FormatRemainingTime(demoEst);
            }

            TimeSpan? est = _historyService.EstimateRemainingTime(device.Id, device, DateTime.UtcNow);
            return BatteryHistoryService.FormatRemainingTime(est);
        }

        private static IList<BatterySample> BuildDemoHistory(string deviceId)
        {
            long nowSec = BatteryHistoryService.ToUnixSeconds(DateTime.UtcNow);
            if (string.Equals(deviceId, "demo:mouse-usb", StringComparison.OrdinalIgnoreCase))
            {
                return new List<BatterySample>
                {
                    new BatterySample { UnixSeconds = nowSec - 72L * 3600L, Percent = 78, IsCharging = false },
                    new BatterySample { UnixSeconds = nowSec - 48L * 3600L, Percent = 62, IsCharging = false },
                    new BatterySample { UnixSeconds = nowSec - 24L * 3600L, Percent = 44, IsCharging = false },
                    new BatterySample { UnixSeconds = nowSec - 4L * 3600L, Percent = 38, IsCharging = true },
                    new BatterySample { UnixSeconds = nowSec, Percent = 92, IsCharging = true }
                };
            }

            return new List<BatterySample>
            {
                new BatterySample { UnixSeconds = nowSec - 72L * 3600L, Percent = 100, IsCharging = false },
                new BatterySample { UnixSeconds = nowSec - 48L * 3600L, Percent = 88, IsCharging = false },
                new BatterySample { UnixSeconds = nowSec - 24L * 3600L, Percent = 74, IsCharging = false },
                new BatterySample { UnixSeconds = nowSec - 6L * 3600L, Percent = 62, IsCharging = false },
                new BatterySample { UnixSeconds = nowSec, Percent = 58, IsCharging = false }
            };
        }

        internal static string NormalizeDeviceBaseName(string name)
        {
            if (string.IsNullOrWhiteSpace(name)) return string.Empty;
            string trimmed = name.Trim();
            if (trimmed.EndsWith("-USB", StringComparison.OrdinalIgnoreCase))
            {
                trimmed = trimmed.Substring(0, trimmed.Length - 4).Trim();
            }
            else if (trimmed.EndsWith("(Wired)", StringComparison.OrdinalIgnoreCase))
            {
                trimmed = trimmed.Substring(0, trimmed.Length - 7).Trim();
            }
            return trimmed;
        }

        public void TriggerDebouncedRefresh(int delayMs = 900)
        {
            if (_disposed) return;
            _debounceTimer.Change(delayMs, Timeout.Infinite);
        }

        public void RefreshNowAsync()
        {
            if (_disposed) return;

            if (Interlocked.CompareExchange(ref _isRefreshingFlag, 1, 0) != 0)
            {
                Interlocked.Exchange(ref _pendingRefreshFlag, 1);
                return;
            }

            ThreadPool.QueueUserWorkItem(_ =>
            {
                List<LowBatteryEventArgs> alerts = null;
                bool completed = false;
                try
                {
                    alerts = ExecuteRefreshCore();
                    completed = true;
                }
                catch
                {
                    // Never allow unhandled background exception to terminate process
                }
                finally
                {
                    Interlocked.Exchange(ref _isRefreshingFlag, 0);
                }

                if (completed)
                {
                    DevicesUpdated?.Invoke(this, EventArgs.Empty);
                    if (alerts != null)
                    {
                        foreach (var alert in alerts)
                        {
                            LowBatteryTriggered?.Invoke(this, alert);
                        }
                    }
                }

                if (!_disposed && Interlocked.Exchange(ref _pendingRefreshFlag, 0) != 0)
                {
                    RefreshNowAsync();
                }
            });
        }

        public List<DiagnosticDeviceEntry> CollectAllDiagnostics()
        {
            var all = new List<DiagnosticDeviceEntry>();
            AppConfig cfg = GetConfigSnapshot();
            using (PollScanCache.BeginScope())
            {
                foreach (var provider in _providers)
                {
                    if (!cfg.IsProviderEnabled(provider.ProviderKey) &&
                        !string.Equals(provider.ProviderKey, "standard_hid", StringComparison.OrdinalIgnoreCase))
                    {
                        all.Add(new DiagnosticDeviceEntry
                        {
                            Source = provider.Name,
                            Name = "(已在設定中停用)",
                            VendorId = "-",
                            ProductId = "-",
                            UsagePage = "-",
                            Usage = "-",
                            Details = "ProviderKey=" + provider.ProviderKey,
                            BatteryNote = "略過掃描"
                        });
                        continue;
                    }

                    try
                    {
                        var items = provider.CollectDiagnostics();
                        if (items != null)
                        {
                            all.AddRange(items);
                        }
                    }
                    catch (Exception ex)
                    {
                        all.Add(new DiagnosticDeviceEntry
                        {
                            Source = provider.Name,
                            Name = "(掃描失敗)",
                            VendorId = "-",
                            ProductId = "-",
                            UsagePage = "-",
                            Usage = "-",
                            Details = ex.Message,
                            BatteryNote = "Error"
                        });
                    }
                }
            }
            return all;
        }

        public void UpdateSettings(Action<AppConfig> updater)
        {
            if (updater == null) return;

            AppConfig snapshotToSave = null;
            lock (_stateLock)
            {
                updater(Config);
                Config.EnsureDefaults();
                if (!IsDemoMode)
                {
                    snapshotToSave = Config.CloneSnapshot();
                }

                int intervalMs = Math.Max(30, Config.PollIntervalSeconds) * 1000;
                _pollTimer.Change(intervalMs, intervalMs);
            }

            if (snapshotToSave != null)
            {
                TrySaveSnapshot(snapshotToSave);
            }

            DevicesUpdated?.Invoke(this, EventArgs.Empty);
        }

        public void AddManualUsbDevice(ManualUsbDeviceEntry entry, string customName)
        {
            if (entry == null || string.IsNullOrEmpty(entry.Id)) return;

            AppConfig snapshotToSave = null;
            lock (_stateLock)
            {
                Config.ManualUsbDevices.RemoveAll(e => string.Equals(e.Id, entry.Id, StringComparison.OrdinalIgnoreCase));
                Config.ManualUsbDevices.Add(entry.Clone());
                Config.SetHidden(entry.Id, false);

                if (!string.IsNullOrWhiteSpace(customName) &&
                    !string.Equals(customName.Trim(), entry.DefaultName, StringComparison.Ordinal))
                {
                    Config.CustomNames[entry.Id] = customName.Trim();
                }
                else
                {
                    Config.CustomNames.Remove(entry.Id);
                }

                if (!IsDemoMode)
                {
                    snapshotToSave = Config.CloneSnapshot();
                }
            }

            if (snapshotToSave != null)
            {
                TrySaveSnapshot(snapshotToSave);
            }

            RefreshNowAsync();
        }

        public void RemoveManualUsbDevice(string deviceId)
        {
            RemoveDeviceFromCache(deviceId);
        }

        public void RemoveDeviceFromCache(string deviceId)
        {
            if (string.IsNullOrEmpty(deviceId)) return;

            AppConfig snapshotToSave = null;
            lock (_stateLock)
            {
                _currentDevices.RemoveAll(d => string.Equals(d.Id, deviceId, StringComparison.OrdinalIgnoreCase));
                Config.ManualUsbDevices.RemoveAll(e => string.Equals(e.Id, deviceId, StringComparison.OrdinalIgnoreCase));
                Config.LastKnownDevices.Remove(deviceId);
                Config.CustomNames.Remove(deviceId);
                Config.SetHidden(deviceId, false);
                if (string.Equals(Config.PinnedDeviceId, deviceId, StringComparison.OrdinalIgnoreCase))
                {
                    Config.PinnedDeviceId = string.Empty;
                }
                if (!IsDemoMode)
                {
                    snapshotToSave = Config.CloneSnapshot();
                }
            }

            if (snapshotToSave != null)
            {
                TrySaveSnapshot(snapshotToSave);
            }

            _historyService.RemoveDevice(deviceId);
            DevicesUpdated?.Invoke(this, EventArgs.Empty);
        }

        private List<LowBatteryEventArgs> ExecuteRefreshCore()
        {
            AppConfig cfgSnapshot = GetConfigSnapshot();
            var freshList = new List<DeviceBatteryInfo>();
            using (PollScanCache.BeginScope())
            {
                foreach (var provider in _providers)
                {
                    if (!cfgSnapshot.IsProviderEnabled(provider.ProviderKey))
                    {
                        continue;
                    }

                    try
                    {
                        var list = provider.QueryDevices();
                        if (list != null)
                        {
                            freshList.AddRange(list);
                        }
                    }
                    catch
                    {
                        // Isolate individual provider failures so other devices still update
                    }
                }
            }

            var lowNotifications = new List<LowBatteryEventArgs>();
            AppConfig snapshotToSave = null;

            lock (_stateLock)
            {
                var merged = new Dictionary<string, DeviceBatteryInfo>(StringComparer.OrdinalIgnoreCase);

                // Seed with previous devices marked sleeping
                foreach (var prev in _currentDevices)
                {
                    if (string.IsNullOrEmpty(prev.Id)) continue;
                    var sleepingCopy = prev.Clone();
                    sleepingCopy.IsSleeping = true;
                    sleepingCopy.IsCharging = false;
                    merged[prev.Id] = sleepingCopy;
                }

                bool configDirty = false;

                // Overlay live query results
                foreach (var live in freshList)
                {
                    if (string.IsNullOrEmpty(live.Id)) continue;
                    merged[live.Id] = live;

                    if (!IsDemoMode && !live.Id.StartsWith("demo:", StringComparison.OrdinalIgnoreCase))
                    {
                        CachedDeviceSnapshot existing;
                        if (!Config.LastKnownDevices.TryGetValue(live.Id, out existing) || HasSnapshotChanged(existing, live))
                        {
                            Config.LastKnownDevices[live.Id] = CachedDeviceSnapshot.FromDeviceInfo(live);
                            configDirty = true;
                        }
                    }
                }

                _currentDevices = merged.Values.ToList();
                LastPollTime = DateTime.Now;

                if (!IsDemoMode && configDirty)
                {
                    snapshotToSave = Config.CloneSnapshot();
                }

                // Evaluate low-battery alerts
                if (Config.EnableLowBatteryNotifications)
                {
                    int threshold = Config.LowBatteryThreshold;
                    foreach (var dev in _currentDevices)
                    {
                        if (Config.IsHidden(dev.Id) || dev.IsSleeping || !dev.BatteryPercent.HasValue)
                        {
                            continue;
                        }

                        int pct = dev.BatteryPercent.Value;
                        if (dev.IsCharging || pct >= threshold + 5)
                        {
                            _notifiedLowDevices.Remove(dev.Id);
                        }
                        else if (pct <= threshold && _notifiedLowDevices.Add(dev.Id))
                        {
                            lowNotifications.Add(new LowBatteryEventArgs
                            {
                                Device = dev.Clone(),
                                DisplayName = Config.GetDisplayName(dev)
                            });
                        }
                    }
                }
            }

            if (snapshotToSave != null)
            {
                TrySaveSnapshot(snapshotToSave);
            }

            if (!IsDemoMode)
            {
                _historyService.RecordSamples(freshList, DateTime.UtcNow);
            }

            return lowNotifications;
        }

        private void TrySaveSnapshot(AppConfig snapshot)
        {
            try
            {
                _configService.Save(snapshot);
            }
            catch
            {
                // Ignore transient disk/antivirus lock failures; next update will retry
            }
        }

        private static bool HasSnapshotChanged(CachedDeviceSnapshot prev, DeviceBatteryInfo next)
        {
            if (prev == null || next == null) return true;
            return !string.Equals(prev.DefaultName, next.DefaultName, StringComparison.Ordinal) ||
                   prev.ConnectionType != next.ConnectionType ||
                   prev.Category != next.Category ||
                   prev.BatteryPercent != next.BatteryPercent ||
                   prev.IsCharging != next.IsCharging ||
                   !string.Equals(prev.ExtraInfo, next.ExtraInfo, StringComparison.Ordinal) ||
                   Math.Abs((next.LastUpdated - prev.LastUpdated).TotalMinutes) >= 15;
        }

        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            _pollTimer?.Dispose();
            _debounceTimer?.Dispose();
        }
    }
}
