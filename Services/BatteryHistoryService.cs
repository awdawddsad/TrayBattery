using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.Serialization.Json;
using System.Text;
using System.Threading;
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
        private bool _loadFailedIo;

        public bool LastLoadHadIoError
        {
            get
            {
                lock (_ioLock) return _loadFailedIo;
            }
        }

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

                // Prune expired samples across ALL persisted devices (including disconnected/stale ones)
                var emptyKeys = new List<string>();
                foreach (var kv in _devices)
                {
                    if (kv.Value == null)
                    {
                        emptyKeys.Add(kv.Key);
                        continue;
                    }
                    int countBefore = kv.Value.Count;
                    kv.Value.RemoveAll(s => s == null || s.UnixSeconds < cutoffSec);
                    if (kv.Value.Count != countBefore)
                    {
                        dirty = true;
                    }
                    if (kv.Value.Count == 0)
                    {
                        emptyKeys.Add(kv.Key);
                    }
                }
                for (int i = 0; i < emptyKeys.Count; i++)
                {
                    if (_devices.Remove(emptyKeys[i]))
                    {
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
            if (string.IsNullOrEmpty(deviceId)) return new List<BatterySample>();
            return GetRecentSamplesForIds(new[] { deviceId });
        }

        public IList<BatterySample> GetRecentSamplesForIds(IEnumerable<string> deviceIds)
        {
            var result = new List<BatterySample>();
            if (deviceIds == null) return result;

            long cutoffSec = ToUnixSeconds(DateTime.UtcNow) - RetentionSeconds;
            var seenIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            lock (_ioLock)
            {
                foreach (string id in deviceIds)
                {
                    if (string.IsNullOrEmpty(id) || !seenIds.Add(id)) continue;
                    List<BatterySample> list;
                    if (_devices.TryGetValue(id, out list) && list != null)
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
            }

            if (seenIds.Count > 1 && result.Count > 1)
            {
                result.Sort((a, b) => a.UnixSeconds.CompareTo(b.UnixSeconds));
                var deduped = new List<BatterySample>(result.Count);
                for (int i = 0; i < result.Count; i++)
                {
                    if (deduped.Count > 0 && deduped[deduped.Count - 1].UnixSeconds == result[i].UnixSeconds)
                    {
                        deduped[deduped.Count - 1] = result[i];
                    }
                    else
                    {
                        deduped.Add(result[i]);
                    }
                }
                if (deduped.Count > MaxSamplesPerDevice)
                {
                    deduped.RemoveRange(0, deduped.Count - MaxSamplesPerDevice);
                }
                return deduped;
            }
            return result;
        }

        public TimeSpan? EstimateRemainingTime(string deviceId, DeviceBatteryInfo currentDevice, DateTime utcNow)
        {
            if (string.IsNullOrEmpty(deviceId)) return null;
            return EstimateRemainingTime(new[] { deviceId }, currentDevice, utcNow);
        }

        public TimeSpan? EstimateRemainingTime(IEnumerable<string> deviceIds, DeviceBatteryInfo currentDevice, DateTime utcNow)
        {
            if (deviceIds == null ||
                currentDevice == null ||
                currentDevice.IsSleeping ||
                currentDevice.IsCharging ||
                !currentDevice.BatteryPercent.HasValue ||
                currentDevice.BatteryPercent.Value <= 0)
            {
                return null;
            }

            var snapshot = new List<BatterySample>();
            var seenIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            lock (_ioLock)
            {
                foreach (string id in deviceIds)
                {
                    if (string.IsNullOrEmpty(id) || !seenIds.Add(id)) continue;
                    List<BatterySample> list;
                    if (!_devices.TryGetValue(id, out list) || list == null) continue;
                    for (int i = 0; i < list.Count; i++)
                    {
                        if (list[i] != null) snapshot.Add(list[i].Clone());
                    }
                }
            }

            if (snapshot.Count < 2) return null;
            if (seenIds.Count > 1)
            {
                snapshot.Sort((a, b) => a.UnixSeconds.CompareTo(b.UnixSeconds));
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
            _loadFailedIo = false;

            if (!File.Exists(_historyPath))
            {
                return dict;
            }

            string json;
            if (!TryReadTextWithRetry(_historyPath, out json))
            {
                _loadFailedIo = true;
                return dict;
            }

            if (string.IsNullOrWhiteSpace(json))
            {
                return dict;
            }

            try
            {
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
                TryBackupCorruptFile(_historyPath);
            }
            return dict;
        }

        private void TryMergeRecoveredDiskHistoryLocked()
        {
            if (!_loadFailedIo || !File.Exists(_historyPath)) return;

            string json;
            if (!TryReadTextWithRetry(_historyPath, out json))
            {
                return;
            }

            _loadFailedIo = false;
            if (string.IsNullOrWhiteSpace(json)) return;

            try
            {
                var serializer = new DataContractJsonSerializer(typeof(BatteryHistoryFile));
                using (var ms = new MemoryStream(Encoding.UTF8.GetBytes(json)))
                {
                    var file = serializer.ReadObject(ms) as BatteryHistoryFile;
                    if (file != null && file.Devices != null)
                    {
                        foreach (var kv in file.Devices)
                        {
                            if (string.IsNullOrEmpty(kv.Key) || kv.Value == null) continue;
                            List<BatterySample> existing;
                            if (!_devices.TryGetValue(kv.Key, out existing) || existing == null)
                            {
                                _devices[kv.Key] = new List<BatterySample>(kv.Value);
                            }
                            else
                            {
                                var merged = new List<BatterySample>(kv.Value.Count + existing.Count);
                                merged.AddRange(kv.Value);
                                merged.AddRange(existing);
                                merged.RemoveAll(s => s == null);
                                merged.Sort((a, b) => a.UnixSeconds.CompareTo(b.UnixSeconds));
                                if (merged.Count > MaxSamplesPerDevice)
                                {
                                    merged.RemoveRange(0, merged.Count - MaxSamplesPerDevice);
                                }
                                _devices[kv.Key] = merged;
                            }
                        }
                    }
                }
            }
            catch
            {
                TryBackupCorruptFile(_historyPath);
            }
        }

        private void SaveToDiskLocked()
        {
            if (_loadFailedIo && File.Exists(_historyPath))
            {
                TryMergeRecoveredDiskHistoryLocked();
                if (_loadFailedIo)
                {
                    // Still unable to read existing history file; skip overwriting to prevent history wipe
                    return;
                }
            }

            string tmp = _historyPath + ".tmp";
            bool replaced = false;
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
                    File.WriteAllText(tmp, json, new UTF8Encoding(false));
                    if (File.Exists(_historyPath))
                    {
                        File.Replace(tmp, _historyPath, null);
                    }
                    else
                    {
                        File.Move(tmp, _historyPath);
                    }
                    replaced = true;
                }
            }
            catch
            {
                // Ignore transient I/O errors; next poll will persist updated history
            }
            finally
            {
                if (!replaced)
                {
                    try
                    {
                        if (File.Exists(tmp)) File.Delete(tmp);
                    }
                    catch
                    {
                    }
                }
            }
        }

        private static bool TryReadTextWithRetry(string path, out string text)
        {
            text = null;
            for (int attempt = 0; attempt < 3; attempt++)
            {
                try
                {
                    text = File.ReadAllText(path, Encoding.UTF8);
                    return true;
                }
                catch (IOException)
                {
                    if (attempt < 2) Thread.Sleep(80);
                }
                catch (UnauthorizedAccessException)
                {
                    if (attempt < 2) Thread.Sleep(80);
                }
            }
            return false;
        }

        private static void TryBackupCorruptFile(string path)
        {
            try
            {
                if (!File.Exists(path)) return;
                string backupPath = path + ".corrupt." + DateTime.Now.ToString("yyyyMMddHHmmss");
                if (!File.Exists(backupPath))
                {
                    File.Copy(path, backupPath, overwrite: false);
                }
            }
            catch
            {
            }
        }
    }
}
