using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.Serialization.Json;
using System.Text;
using Microsoft.Win32.SafeHandles;
using TrayBattery.Models;

namespace TrayBattery.Providers
{
    public sealed class CustomHidRuleProvider : IBatteryProvider
    {
        public string ProviderKey => "custom_hid";
        public string Name => "自訂 JSON 協定規則";

        private readonly string _rulesPath;
        private readonly object _cacheLock = new object();
        private DateTime _cachedWriteTimeUtc = DateTime.MinValue;
        private bool _cachedFileExists;
        private List<CustomHidProtocolRule> _cachedRules = new List<CustomHidProtocolRule>();
        private string _lastLoadError;

        public CustomHidRuleProvider(string customRulesPath = null)
        {
            if (!string.IsNullOrWhiteSpace(customRulesPath))
            {
                _rulesPath = customRulesPath;
            }
            else
            {
                _rulesPath = GetDefaultRulesPath();
            }
        }

        public string RulesPath => _rulesPath;

        public static string GetDefaultDirectory()
        {
            string appData = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
            return Path.Combine(appData, "TrayBattery");
        }

        public static string GetDefaultRulesPath()
        {
            return Path.Combine(GetDefaultDirectory(), "custom_protocols.json");
        }

        public static string GetSampleRulesPath()
        {
            return Path.Combine(GetDefaultDirectory(), "custom_protocols.sample.json");
        }

        public static void EnsureSampleFile()
        {
            string samplePath = GetSampleRulesPath();
            if (File.Exists(samplePath)) return;

            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(samplePath));
                var sample = new CustomHidProtocolRuleFile
                {
                    Rules = new List<CustomHidProtocolRule>
                    {
                        new CustomHidProtocolRule
                        {
                            Name = "範例：公版 2.4G 無線滑鼠（請改為實際數值並將 Enabled 設為 true）",
                            VendorIdHex = "0x3554",
                            ProductIdHex = "0xF501",
                            UsagePageHex = "0xFF00",
                            UsageHex = "",
                            Category = DeviceCategory.Mouse,
                            Transport = "Feature",
                            RequestHex = "08 04 00 00",
                            ExpectedHeaderHex = "08 04",
                            BatteryByteIndex = 4,
                            BatteryMaskHex = "7F",
                            BatteryMaxValue = 100,
                            ChargingByteIndex = 5,
                            ChargingBitMaskHex = "01",
                            TimeoutMs = 180,
                            Enabled = false
                        }
                    }
                };
                SaveRules(samplePath, sample);
            }
            catch
            {
                // Non-fatal helper
            }
        }

        public int GetLoadedRuleCount()
        {
            return LoadRules().Count;
        }

        public IList<DeviceBatteryInfo> QueryDevices()
        {
            List<CustomHidProtocolRule> rules = LoadRules();
            var results = new List<DeviceBatteryInfo>();
            if (rules.Count == 0) return results;

            var interfaces = PollScanCache.GetHidInterfaces();
            var seenKeys = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            DateTime now = DateTime.Now;

            foreach (var rule in rules)
            {
                if (rule == null || !rule.Enabled || rule.BatteryByteIndex < 0)
                {
                    continue;
                }

                ushort vid;
                ushort pid;
                if (!HidProtocolHelper.TryParseHexUInt16(rule.VendorIdHex, out vid) ||
                    !HidProtocolHelper.TryParseHexUInt16(rule.ProductIdHex, out pid))
                {
                    continue;
                }

                ushort? usagePageFilter = null;
                ushort parsedUp;
                if (HidProtocolHelper.TryParseHexUInt16(rule.UsagePageHex, out parsedUp))
                {
                    usagePageFilter = parsedUp;
                }

                ushort? usageFilter = null;
                ushort parsedUsage;
                if (HidProtocolHelper.TryParseHexUInt16(rule.UsageHex, out parsedUsage))
                {
                    usageFilter = parsedUsage;
                }

                foreach (var entry in interfaces)
                {
                    if (entry.VendorId != vid || entry.ProductId != pid) continue;
                    if (usagePageFilter.HasValue && entry.UsagePage != usagePageFilter.Value) continue;
                    if (usageFilter.HasValue && entry.Usage != usageFilter.Value) continue;

                    string physKey = HidProtocolHelper.BuildPhysicalDeviceKey(entry) + "|" + (rule.Name ?? string.Empty);
                    if (seenKeys.Contains(physKey)) continue;

                    DeviceBatteryInfo probed = ProbeByRule(entry, rule, physKey, now);
                    if (probed != null)
                    {
                        seenKeys.Add(physKey);
                        results.Add(probed);
                    }
                }
            }

            return results;
        }

        public IList<DiagnosticDeviceEntry> CollectDiagnostics()
        {
            List<CustomHidProtocolRule> rules = LoadRules();
            string loadErr;
            lock (_cacheLock)
            {
                loadErr = _lastLoadError;
            }

            var list = new List<DiagnosticDeviceEntry>();
            if (rules.Count == 0 && string.IsNullOrEmpty(loadErr))
            {
                return list;
            }

            int enabledCount = 0;
            foreach (var r in rules)
            {
                if (r != null && r.Enabled) enabledCount++;
            }

            list.Add(new DiagnosticDeviceEntry
            {
                Source = "Custom JSON Rules",
                Name = Path.GetFileName(_rulesPath),
                VendorId = "-",
                ProductId = "-",
                UsagePage = "-",
                Usage = "-",
                Details = string.Format("總規則={0} (啟用={1}) | 路徑: {2}", rules.Count, enabledCount, _rulesPath),
                BatteryNote = !string.IsNullOrEmpty(loadErr)
                    ? "JSON 解析失敗：" + loadErr
                    : (enabledCount > 0 ? "規則引擎就緒" : "目前無啟用中的自訂規則")
            });

            return list;
        }

        private DeviceBatteryInfo ProbeByRule(
            HidEnumerationHelper.HidInterfaceEntry entry,
            CustomHidProtocolRule rule,
            string physKey,
            DateTime now)
        {
            string mode = (rule.Transport ?? "OutputInput").Trim();
            int timeoutMs = Math.Max(50, Math.Min(1000, rule.TimeoutMs > 0 ? rule.TimeoutMs : 180));
            byte[] response = null;

            if (string.Equals(mode, "Feature", StringComparison.OrdinalIgnoreCase))
            {
                byte[] req = HidProtocolHelper.ParseHexBytes(rule.RequestHex);
                if (req == null || req.Length == 0 || entry.FeatureReportLength < req.Length) return null;

                byte[] padded = new byte[entry.FeatureReportLength];
                Buffer.BlockCopy(req, 0, padded, 0, req.Length);

                using (SafeFileHandle handle = HidProtocolHelper.OpenFeatureHandle(entry.DevicePath))
                {
                    if (handle == null || handle.IsInvalid) return null;
                    response = HidProtocolHelper.SendFeatureAndReceive(handle, padded, padded.Length, delayMs: 25);
                }
            }
            else if (string.Equals(mode, "InputOnly", StringComparison.OrdinalIgnoreCase))
            {
                if (entry.InputReportLength <= 0) return null;
                byte[] header = null;
                if (!string.IsNullOrWhiteSpace(rule.ExpectedHeaderHex))
                {
                    header = HidProtocolHelper.ParseHexBytes(rule.ExpectedHeaderHex);
                    if (header == null) return null;
                }
                using (SafeFileHandle handle = HidProtocolHelper.OpenOverlappedHandle(entry.DevicePath, requireWrite: false))
                {
                    if (handle == null || handle.IsInvalid) return null;
                    response = HidProtocolHelper.ReadSingleInputReport(
                        handle,
                        entry.InputReportLength,
                        timeoutMs,
                        header != null ? (Func<byte[], int, bool>)((buf, len) => MatchesHeader(buf, len, header)) : null);
                }
            }
            else
            {
                byte[] req = HidProtocolHelper.ParseHexBytes(rule.RequestHex);
                if (req == null || req.Length == 0 || entry.InputReportLength <= 0 || entry.OutputReportLength < req.Length)
                {
                    return null;
                }

                byte[] header = null;
                if (!string.IsNullOrWhiteSpace(rule.ExpectedHeaderHex))
                {
                    header = HidProtocolHelper.ParseHexBytes(rule.ExpectedHeaderHex);
                    if (header == null) return null;
                }

                byte[] padded = new byte[entry.OutputReportLength];
                Buffer.BlockCopy(req, 0, padded, 0, req.Length);

                using (SafeFileHandle handle = HidProtocolHelper.OpenOverlappedHandle(entry.DevicePath, requireWrite: true))
                {
                    if (handle == null || handle.IsInvalid) return null;
                    response = HidProtocolHelper.SendOutputAndReadInput(
                        handle,
                        padded,
                        entry.InputReportLength,
                        timeoutMs,
                        header != null ? (Func<byte[], int, bool>)((buf, len) => MatchesHeader(buf, len, header)) : null);
                }
            }

            int percent;
            bool isCharging;
            if (!TryEvaluateRuleResponse(rule, response, response != null ? response.Length : 0, out percent, out isCharging))
            {
                return null;
            }

            string displayName = !string.IsNullOrWhiteSpace(rule.Name)
                ? rule.Name.Trim()
                : (!string.IsNullOrWhiteSpace(entry.ProductString) ? entry.ProductString.Trim() : string.Format("HID 裝置 ({0:X4}:{1:X4})", entry.VendorId, entry.ProductId));

            return new DeviceBatteryInfo
            {
                Id = "customhid:" + physKey,
                DefaultName = displayName,
                ConnectionType = DeviceConnectionType.CustomHid,
                Category = rule.Category,
                BatteryPercent = percent,
                IsCharging = isCharging,
                IsSleeping = false,
                LastUpdated = now,
                ProviderName = Name,
                ExtraInfo = string.Format("VID:{0:X4} PID:{1:X4} (JSON規則)", entry.VendorId, entry.ProductId)
            };
        }

        internal static bool TryEvaluateRuleResponse(
            CustomHidProtocolRule rule,
            byte[] response,
            int length,
            out int percent,
            out bool isCharging)
        {
            percent = 0;
            isCharging = false;

            if (rule == null || response == null || length <= 0 || response.Length < length)
            {
                return false;
            }
            if (rule.BatteryByteIndex < 0 || rule.BatteryByteIndex >= length)
            {
                return false;
            }

            if (!string.IsNullOrWhiteSpace(rule.ExpectedHeaderHex))
            {
                byte[] header = HidProtocolHelper.ParseHexBytes(rule.ExpectedHeaderHex);
                if (header == null || !MatchesHeader(response, length, header))
                {
                    return false;
                }
            }

            byte mask = 0xFF;
            if (!string.IsNullOrWhiteSpace(rule.BatteryMaskHex))
            {
                byte parsedMask;
                if (!HidProtocolHelper.TryParseHexByte(rule.BatteryMaskHex, out parsedMask))
                {
                    return false;
                }
                mask = parsedMask;
            }

            int maxVal = rule.BatteryMaxValue > 0 ? rule.BatteryMaxValue : 100;
            int raw = response[rule.BatteryByteIndex] & mask;
            percent = Math.Max(0, Math.Min(100, (int)Math.Round(raw * 100.0 / maxVal)));

            if (rule.ChargingByteIndex >= 0 && rule.ChargingByteIndex < length)
            {
                byte chgMask = 0x01;
                if (!string.IsNullOrWhiteSpace(rule.ChargingBitMaskHex))
                {
                    byte parsedChg;
                    if (!HidProtocolHelper.TryParseHexByte(rule.ChargingBitMaskHex, out parsedChg))
                    {
                        return false;
                    }
                    chgMask = parsedChg;
                }
                isCharging = (response[rule.ChargingByteIndex] & chgMask) != 0;
            }

            return true;
        }

        private static bool MatchesHeader(byte[] response, int length, byte[] header)
        {
            if (header == null || header.Length == 0) return true;
            if (response == null || length < header.Length || response.Length < header.Length) return false;
            for (int i = 0; i < header.Length; i++)
            {
                if (response[i] != header[i]) return false;
            }
            return true;
        }

        internal List<CustomHidProtocolRule> LoadRules()
        {
            lock (_cacheLock)
            {
                try
                {
                    bool exists = File.Exists(_rulesPath);
                    if (!exists)
                    {
                        _cachedFileExists = false;
                        _cachedWriteTimeUtc = DateTime.MinValue;
                        _cachedRules = new List<CustomHidProtocolRule>();
                        _lastLoadError = null;
                        return _cachedRules;
                    }

                    DateTime writeTime = File.GetLastWriteTimeUtc(_rulesPath);
                    if (_cachedFileExists && writeTime == _cachedWriteTimeUtc && _cachedRules != null)
                    {
                        return _cachedRules;
                    }

                    string json = File.ReadAllText(_rulesPath, Encoding.UTF8);
                    var serializer = new DataContractJsonSerializer(typeof(CustomHidProtocolRuleFile));
                    using (var ms = new MemoryStream(Encoding.UTF8.GetBytes(json)))
                    {
                        var file = serializer.ReadObject(ms) as CustomHidProtocolRuleFile;
                        _cachedRules = file != null && file.Rules != null
                            ? new List<CustomHidProtocolRule>(file.Rules)
                            : new List<CustomHidProtocolRule>();
                    }
                    _cachedFileExists = true;
                    _cachedWriteTimeUtc = writeTime;
                    _lastLoadError = null;
                    return _cachedRules;
                }
                catch (Exception ex)
                {
                    _lastLoadError = ex.Message;
                    _cachedFileExists = false;
                    _cachedWriteTimeUtc = DateTime.MinValue;
                    _cachedRules = new List<CustomHidProtocolRule>();
                    return _cachedRules;
                }
            }
        }

        internal static void SaveRules(string path, CustomHidProtocolRuleFile file)
        {
            var serializer = new DataContractJsonSerializer(typeof(CustomHidProtocolRuleFile));
            using (var ms = new MemoryStream())
            {
                serializer.WriteObject(ms, file ?? new CustomHidProtocolRuleFile());
                string json = Encoding.UTF8.GetString(ms.ToArray());
                Directory.CreateDirectory(Path.GetDirectoryName(path));
                File.WriteAllText(path, json, new UTF8Encoding(false));
            }
        }
    }
}
