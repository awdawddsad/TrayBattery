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
        private readonly HashSet<string> _removedDuringPoll = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        private int _isRefreshingFlag;
        private int _pendingRefreshFlag;
        private int _disposedFlag;
        private List<DeviceBatteryInfo> _currentDevices = new List<DeviceBatteryInfo>();

        private bool IsDisposed => Interlocked.CompareExchange(ref _disposedFlag, 0, 0) != 0;

        public event EventHandler DevicesUpdated;
        public event EventHandler<LowBatteryEventArgs> LowBatteryTriggered;

        private AppConfig Config { get; set; }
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
                        var restored = kv.Value.ToDeviceInfo(isSleeping: true);
                        string provKey = ResolveProviderKey(restored);
                        if (string.IsNullOrEmpty(provKey) || Config.IsProviderEnabled(provKey))
                        {
                            _currentDevices.Add(restored);
                        }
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
                    .Where(d => !Config.IsHidden(d.Id) && IsDeviceProviderEnabled(d, Config))
                    .Select(d => d.Clone())
                    .OrderBy(d => d.IsSleeping)
                    .ThenBy(d => d.BatteryPercent ?? 999)
                    .ThenBy(d => Config.GetDisplayName(d), StringComparer.CurrentCultureIgnoreCase)
                    .ToList();
            }
        }

        internal static string ResolveProviderKey(DeviceBatteryInfo dev)
        {
            if (dev == null) return null;
            if (!string.IsNullOrEmpty(dev.ProviderKey)) return dev.ProviderKey;
            string id = dev.Id ?? string.Empty;
            if (id.StartsWith("bt:", StringComparison.OrdinalIgnoreCase)) return "bluetooth";
            if (id.StartsWith("logi:", StringComparison.OrdinalIgnoreCase) || id.StartsWith("logi-usb:", StringComparison.OrdinalIgnoreCase)) return "logitech";
            if (id.StartsWith("razer:", StringComparison.OrdinalIgnoreCase)) return "razer";
            if (id.StartsWith("sony:", StringComparison.OrdinalIgnoreCase)) return "sony";
            if (id.StartsWith("headset:", StringComparison.OrdinalIgnoreCase)) return "headset";
            if (id.StartsWith("vendor:", StringComparison.OrdinalIgnoreCase)) return "vendor_wireless";
            if (id.StartsWith("hid:", StringComparison.OrdinalIgnoreCase)) return "standard_hid";
            if (id.StartsWith("customhid:", StringComparison.OrdinalIgnoreCase)) return "custom_hid";
            if (id.StartsWith("manual-usb:", StringComparison.OrdinalIgnoreCase)) return "manual_usb";
            if (id.StartsWith("demo:", StringComparison.OrdinalIgnoreCase)) return "simulated";
            return null;
        }

        private static bool IsDeviceProviderEnabled(DeviceBatteryInfo dev, AppConfig cfg)
        {
            if (dev == null || cfg == null) return true;
            string key = ResolveProviderKey(dev);
            return string.IsNullOrEmpty(key) || cfg.IsProviderEnabled(key);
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

                DeviceBatteryInfo winner = bestLive ?? bucket.OrderByDescending(d => d.LastUpdated).First();
                var aliases = new List<string>();
                for (int i = 0; i < bucket.Count; i++)
                {
                    if (!string.Equals(bucket[i].Id, winner.Id, StringComparison.OrdinalIgnoreCase) &&
                        !string.IsNullOrEmpty(bucket[i].Id))
                    {
                        aliases.Add(bucket[i].Id);
                    }
                }
                if (aliases.Count > 0)
                {
                    winner.AliasIds = aliases;
                }
                merged.Add(winner);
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

        public IList<BatterySample> GetDeviceHistorySnapshot(DeviceBatteryInfo device)
        {
            if (device == null || string.IsNullOrEmpty(device.Id)) return new List<BatterySample>();
            if (IsDemoMode && device.Id.StartsWith("demo:", StringComparison.OrdinalIgnoreCase))
            {
                return BuildDemoHistory(device.Id);
            }
            return _historyService.GetRecentSamplesForIds(CollectDeviceAndAliasIds(device));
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

            TimeSpan? est = _historyService.EstimateRemainingTime(CollectDeviceAndAliasIds(device), device, DateTime.UtcNow);
            return BatteryHistoryService.FormatRemainingTime(est);
        }

        private static List<string> CollectDeviceAndAliasIds(DeviceBatteryInfo device)
        {
            var ids = new List<string> { device.Id };
            if (device.AliasIds != null)
            {
                for (int i = 0; i < device.AliasIds.Count; i++)
                {
                    if (!string.IsNullOrEmpty(device.AliasIds[i]))
                    {
                        ids.Add(device.AliasIds[i]);
                    }
                }
            }
            return ids;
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
            lock (_stateLock)
            {
                if (IsDisposed) return;
                _debounceTimer.Change(delayMs, Timeout.Infinite);
            }
        }

        public void RefreshNowAsync()
        {
            if (IsDisposed) return;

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
                    if (!IsDisposed)
                    {
                        alerts = ExecuteRefreshCore();
                        completed = !IsDisposed;
                    }
                }
                catch
                {
                    // Never allow unhandled background exception to terminate process
                }
                finally
                {
                    Interlocked.Exchange(ref _isRefreshingFlag, 0);
                }

                if (completed && !IsDisposed)
                {
                    DevicesUpdated?.Invoke(this, EventArgs.Empty);
                    if (alerts != null)
                    {
                        foreach (var alert in alerts)
                        {
                            if (IsDisposed) break;
                            LowBatteryTriggered?.Invoke(this, alert);
                        }
                    }
                }

                if (!IsDisposed && Interlocked.Exchange(ref _pendingRefreshFlag, 0) != 0)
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
                if (IsDisposed) return;
                updater(Config);
                Config.EnsureDefaults();
                _currentDevices.RemoveAll(d => !IsDeviceProviderEnabled(d, Config));
                if (!IsDemoMode)
                {
                    snapshotToSave = Config.CloneSnapshot();
                }

                int intervalMs = Math.Max(30, Config.PollIntervalSeconds) * 1000;
                _pollTimer.Change(intervalMs, intervalMs);
            }

            if (snapshotToSave != null)
            {
                TrySaveSnapshot(snapshotToSave, isUserInitiated: true);
            }

            if (!IsDisposed)
            {
                DevicesUpdated?.Invoke(this, EventArgs.Empty);
            }
        }

        public void AddManualUsbDevice(ManualUsbDeviceEntry entry, string customName)
        {
            if (entry == null || string.IsNullOrEmpty(entry.Id)) return;

            AppConfig snapshotToSave = null;
            lock (_stateLock)
            {
                if (IsDisposed) return;
                _removedDuringPoll.Remove(entry.Id);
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
                TrySaveSnapshot(snapshotToSave, isUserInitiated: true);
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
                if (IsDisposed) return;
                _removedDuringPoll.Add(deviceId);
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
                TrySaveSnapshot(snapshotToSave, isUserInitiated: true);
            }

            _historyService.RemoveDevice(deviceId);
            if (!IsDisposed)
            {
                DevicesUpdated?.Invoke(this, EventArgs.Empty);
            }
        }

        private List<LowBatteryEventArgs> ExecuteRefreshCore()
        {
            AppConfig cfgSnapshot;
            lock (_stateLock)
            {
                if (IsDisposed) return null;
                _removedDuringPoll.Clear();
                cfgSnapshot = Config.CloneSnapshot();
            }

            var freshList = new List<DeviceBatteryInfo>();
            using (PollScanCache.BeginScope())
            {
                foreach (var provider in _providers)
                {
                    if (IsDisposed) return null;
                    if (!cfgSnapshot.IsProviderEnabled(provider.ProviderKey))
                    {
                        continue;
                    }

                    try
                    {
                        var list = provider.QueryDevices();
                        if (list != null)
                        {
                            for (int i = 0; i < list.Count; i++)
                            {
                                if (list[i] != null && string.IsNullOrEmpty(list[i].ProviderKey))
                                {
                                    list[i].ProviderKey = provider.ProviderKey;
                                }
                            }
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
            var acceptedLiveList = new List<DeviceBatteryInfo>();
            AppConfig snapshotToSave = null;

            lock (_stateLock)
            {
                if (IsDisposed) return null;
                var merged = new Dictionary<string, DeviceBatteryInfo>(StringComparer.OrdinalIgnoreCase);

                // Seed with previous devices marked sleeping (dropping devices belonging to disabled providers)
                foreach (var prev in _currentDevices)
                {
                    if (string.IsNullOrEmpty(prev.Id) || !IsDeviceProviderEnabled(prev, Config)) continue;
                    var sleepingCopy = prev.Clone();
                    sleepingCopy.IsSleeping = true;
                    sleepingCopy.IsCharging = false;
                    merged[prev.Id] = sleepingCopy;
                }

                bool configDirty = false;

                // Overlay live query results (skipping devices explicitly removed while this poll was in flight)
                foreach (var live in freshList)
                {
                    if (live == null || string.IsNullOrEmpty(live.Id)) continue;
                    if (_removedDuringPoll.Contains(live.Id))
                    {
                        continue;
                    }
                    if (live.Id.StartsWith("manual-usb:", StringComparison.OrdinalIgnoreCase) &&
                        !Config.ManualUsbDevices.Any(m => m != null && string.Equals(m.Id, live.Id, StringComparison.OrdinalIgnoreCase)))
                    {
                        continue;
                    }

                    acceptedLiveList.Add(live);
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

                _removedDuringPoll.Clear();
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
                TrySaveSnapshot(snapshotToSave, isUserInitiated: false);
            }

            if (!IsDemoMode && acceptedLiveList.Count > 0)
            {
                _historyService.RecordSamples(acceptedLiveList, DateTime.UtcNow);
            }

            return lowNotifications;
        }

        private void TrySaveSnapshot(AppConfig snapshot, bool isUserInitiated)
        {
            try
            {
                _configService.Save(snapshot, isUserInitiated);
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
            lock (_stateLock)
            {
                if (Interlocked.Exchange(ref _disposedFlag, 1) != 0) return;
                _pollTimer?.Dispose();
                _debounceTimer?.Dispose();
            }
        }
    }
}
