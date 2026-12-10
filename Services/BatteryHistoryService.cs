using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.Serialization.Json;
using System.Text;
using TrayBattery.Models;

namespace TrayBattery.Services
{
    public sealed class BatteryHistoryService
    {
        private const long RetentionSeconds = 7L * 24L * 3600L; // 7 days
        private const long DischargeLookbackSeconds = 48L * 3600L; // 48 hours
        private const long PeriodicSampleSeconds = 3600L; // Record at least once per hour when connected
        private const int MaxSamplesPerDevice = 300;
        private static readonly DateTime UnixEpoch = new DateTime(1970, 1, 1, 0, 0, 0, DateTimeKind.Utc);

        private readonly string _historyPath;
        private readonly object _ioLock = new object();
        private Dictionary<string, List<BatterySample>> _devices;

        public BatteryHistoryService(string customHistoryPath = null)
        {
            if (!string.IsNullOrWhiteSpace(customHistoryPath))
            {
                _historyPath = customHistoryPath;
            }
            else
            {
                string appData = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
                _historyPath = Path.Combine(appData, "TrayBattery", "history.json");
            }

            _devices = LoadFromDisk();
        }

        public string HistoryPath => _historyPath;

        public static long ToUnixSeconds(DateTime utcTime)
        {
            DateTime normalized = utcTime.Kind == DateTimeKind.Utc ? utcTime : utcTime.ToUniversalTime();
            return (long)(normalized - UnixEpoch).TotalSeconds;
        }

        public void RecordSamples(IList<DeviceBatteryInfo> liveDevices, DateTime utcNow)
        {
            if (liveDevices == null || liveDevices.Count == 0) return;

            long nowSec = ToUnixSeconds(utcNow);
            long cutoffSec = nowSec - RetentionSeconds;
            bool dirty = false;

            lock (_ioLock)
            {
                foreach (var dev in liveDevices)
                {
                    if (dev == null || string.IsNullOrEmpty(dev.Id) || dev.IsSleeping || !dev.BatteryPercent.HasValue)
                    {
                        continue;
                    }
                    if (dev.Id.StartsWith("demo:", StringComparison.OrdinalIgnoreCase))
                    {
                        continue;
                    }

                    int pct = Math.Max(0, Math.Min(100, dev.BatteryPercent.Value));
                    List<BatterySample> list;
                    if (!_devices.TryGetValue(dev.Id, out list) || list == null)
                    {
                        list = new List<BatterySample>();
                        _devices[dev.Id] = list;
                    }

                    int beforeCount = list.Count;
                    list.RemoveAll(s => s == null || s.UnixSeconds < cutoffSec);
                    if (list.Count != beforeCount)
                    {
                        dirty = true;
                    }

                    BatterySample last = list.Count > 0 ? list[list.Count - 1] : null;
                    bool shouldAppend = last == null ||
                                        last.Percent != pct ||
                                        last.IsCharging != dev.IsCharging ||
                                        (nowSec - last.UnixSeconds) >= PeriodicSampleSeconds;

                    if (shouldAppend)
                    {
                        long sampleSec = (last != null && nowSec < last.UnixSeconds) ? last.UnixSeconds : nowSec;

                        list.Add(new BatterySample
                        {
                            UnixSeconds = sampleSec,
                            Percent = pct,
                            IsCharging = dev.IsCharging
                        });

                        if (list.Count > MaxSamplesPerDevice)
                        {
                            list.RemoveRange(0, list.Count - MaxSamplesPerDevice);
                        }
                        dirty = true;
                    }
                }

                if (dirty)
                {
                    SaveToDiskLocked();
                }
            }
        }

        public IList<BatterySample> GetRecentSamples(string deviceId)
        {
            var result = new List<BatterySample>();
            if (string.IsNullOrEmpty(deviceId)) return result;

            long cutoffSec = ToUnixSeconds(DateTime.UtcNow) - RetentionSeconds;
            lock (_ioLock)
            {
                List<BatterySample> list;
                if (_devices.TryGetValue(deviceId, out list) && list != null)
                {
                    foreach (var s in list)
                    {
                        if (s != null && s.UnixSeconds >= cutoffSec)
                        {
                            result.Add(s.Clone());
                        }
                    }
                }
            }
            return result;
        }

        public TimeSpan? EstimateRemainingTime(string deviceId, DeviceBatteryInfo currentDevice, DateTime utcNow)
        {
            if (string.IsNullOrEmpty(deviceId) ||
                currentDevice == null ||
                currentDevice.IsSleeping ||
                currentDevice.IsCharging ||
                !currentDevice.BatteryPercent.HasValue ||
                currentDevice.BatteryPercent.Value <= 0)
            {
                return null;
            }

            List<BatterySample> snapshot;
            lock (_ioLock)
            {
                List<BatterySample> list;
                if (!_devices.TryGetValue(deviceId, out list) || list == null || list.Count < 2)
                {
                    return null;
                }
                snapshot = new List<BatterySample>(list.Count);
                for (int i = 0; i < list.Count; i++)
                {
                    if (list[i] != null) snapshot.Add(list[i].Clone());
                }
            }

            return EstimateFromSamples(snapshot, currentDevice.BatteryPercent.Value, ToUnixSeconds(utcNow));
        }

        internal static TimeSpan? EstimateFromSamples(IList<BatterySample> orderedSamples, int currentPercent, long nowSec)
        {
            if (orderedSamples == null || orderedSamples.Count < 2 || currentPercent <= 0)
            {
                return null;
            }

            long minTime = nowSec - DischargeLookbackSeconds;
            BatterySample newest = orderedSamples[orderedSamples.Count - 1];
            if (newest == null || newest.IsCharging || newest.UnixSeconds < minTime)
            {
                return null;
            }

            BatterySample earliestInSegment = newest;
            for (int i = orderedSamples.Count - 2; i >= 0; i--)
            {
                BatterySample prev = orderedSamples[i];
                if (prev == null || prev.UnixSeconds < minTime) break;
                if (prev.IsCharging) break;
                // Stop if a recharge/jump happened (>= 4% increase going forward)
                if (earliestInSegment.Percent - prev.Percent >= 4) break;
                earliestInSegment = prev;
            }

            double elapsedHours = (newest.UnixSeconds - earliestInSegment.UnixSeconds) / 3600.0;
            int drop = earliestInSegment.Percent - newest.Percent;
            if (elapsedHours < 0.25 || drop < 3)
            {
                return null;
            }

            double pctPerHour = drop / elapsedHours;
            if (pctPerHour < 0.05 || pctPerHour > 60.0)
            {
                return null;
            }

            double estHours = Math.Max(0.1, Math.Min(720.0, currentPercent / pctPerHour));
            return TimeSpan.FromHours(estHours);
        }

        public static string FormatRemainingTime(TimeSpan? remaining)
        {
            if (!remaining.HasValue) return null;
            TimeSpan ts = remaining.Value;
            if (ts.TotalMinutes < 60.0)
            {
                int mins = Math.Max(5, (int)Math.Round(ts.TotalMinutes));
                return "約剩 " + mins + " 分鐘";
            }
            if (ts.TotalHours < 10.0)
            {
                return "約剩 " + ts.TotalHours.ToString("0.0") + " 小時";
            }
            if (ts.TotalHours < 48.0)
            {
                return "約剩 " + (int)Math.Round(ts.TotalHours) + " 小時";
            }

            int days = (int)ts.TotalDays;
            int remHours = ts.Hours;
            return remHours > 0
                ? string.Format("約剩 {0} 天 {1} 小時", days, remHours)
                : string.Format("約剩 {0} 天", days);
        }

        public void RemoveDevice(string deviceId)
        {
            if (string.IsNullOrEmpty(deviceId)) return;
            lock (_ioLock)
            {
                if (_devices.Remove(deviceId))
                {
                    SaveToDiskLocked();
                }
            }
        }

        private Dictionary<string, List<BatterySample>> LoadFromDisk()
        {
            var dict = new Dictionary<string, List<BatterySample>>(StringComparer.OrdinalIgnoreCase);
            try
            {
                if (!File.Exists(_historyPath))
                {
                    return dict;
                }

                string json = File.ReadAllText(_historyPath, Encoding.UTF8);
                if (string.IsNullOrWhiteSpace(json))
                {
                    return dict;
                }

                var serializer = new DataContractJsonSerializer(typeof(BatteryHistoryFile));
                using (var ms = new MemoryStream(Encoding.UTF8.GetBytes(json)))
                {
                    var file = serializer.ReadObject(ms) as BatteryHistoryFile;
                    if (file != null && file.Devices != null)
                    {
                        foreach (var kv in file.Devices)
                        {
                            if (!string.IsNullOrEmpty(kv.Key) && kv.Value != null)
                            {
                                dict[kv.Key] = kv.Value;
                            }
                        }
                    }
                }
            }
            catch
            {
                // Corrupt or locked history file falls back cleanly to empty history
            }
            return dict;
        }

        private void SaveToDiskLocked()
        {
            try
            {
                string dir = Path.GetDirectoryName(_historyPath);
                if (!string.IsNullOrEmpty(dir))
                {
                    Directory.CreateDirectory(dir);
                }

                var file = new BatteryHistoryFile
                {
                    Devices = new Dictionary<string, List<BatterySample>>(_devices, StringComparer.OrdinalIgnoreCase)
                };
                var serializer = new DataContractJsonSerializer(typeof(BatteryHistoryFile));
                using (var ms = new MemoryStream())
                {
                    serializer.WriteObject(ms, file);
                    string json = Encoding.UTF8.GetString(ms.ToArray());
                    string tmp = _historyPath + ".tmp";
                    File.WriteAllText(tmp, json, new UTF8Encoding(false));
                    if (File.Exists(_historyPath))
                    {
                        File.Replace(tmp, _historyPath, null);
                    }
                    else
                    {
                        File.Move(tmp, _historyPath);
                    }
                }
            }
            catch
            {
                // Ignore transient I/O errors; next poll will persist updated history
            }
        }
    }
}
