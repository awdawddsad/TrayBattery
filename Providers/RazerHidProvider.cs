using System;
using System.Collections.Generic;
using Microsoft.Win32.SafeHandles;
using TrayBattery.Models;

namespace TrayBattery.Providers
{
    public sealed class RazerHidProvider : IBatteryProvider
    {
        public string ProviderKey => "razer";
        public string Name => "雷蛇 Razer 2.4G";

        private const ushort RazerVendorId = 0x1532;
        private const int RazerReportSize = 91; // Windows HID Feature Report: [0]=ReportID(0x00) + 90-byte Razer payload
        private const byte RazerStatusSuccess = 0x02;
        private const byte CommandClassPower = 0x07;
        private const byte CommandBatteryLevel = 0x80;
        private const byte CommandChargingStatus = 0x84;

        private sealed class RazerDeviceSpec
        {
            public string ProductName;
            public DeviceCategory Category;
            public byte TransactionId;
        }

        private static readonly Dictionary<ushort, RazerDeviceSpec> SupportedProducts = new Dictionary<ushort, RazerDeviceSpec>
        {
            { 0x007A, new RazerDeviceSpec { ProductName = "Razer Viper Ultimate (Wired)", Category = DeviceCategory.Mouse, TransactionId = 0x3F } },
            { 0x007B, new RazerDeviceSpec { ProductName = "Razer Viper Ultimate", Category = DeviceCategory.Mouse, TransactionId = 0x3F } },
            { 0x007C, new RazerDeviceSpec { ProductName = "Razer DeathAdder V2 Pro (Wired)", Category = DeviceCategory.Mouse, TransactionId = 0x3F } },
            { 0x007D, new RazerDeviceSpec { ProductName = "Razer DeathAdder V2 Pro", Category = DeviceCategory.Mouse, TransactionId = 0x3F } },
            { 0x0083, new RazerDeviceSpec { ProductName = "Razer Basilisk X HyperSpeed", Category = DeviceCategory.Mouse, TransactionId = 0x1F } },
            { 0x0086, new RazerDeviceSpec { ProductName = "Razer Basilisk Ultimate (Wired)", Category = DeviceCategory.Mouse, TransactionId = 0x3F } },
            { 0x0088, new RazerDeviceSpec { ProductName = "Razer Basilisk Ultimate", Category = DeviceCategory.Mouse, TransactionId = 0x3F } },
            { 0x0090, new RazerDeviceSpec { ProductName = "Razer Naga Pro (Wired)", Category = DeviceCategory.Mouse, TransactionId = 0x3F } },
            { 0x0091, new RazerDeviceSpec { ProductName = "Razer Naga Pro", Category = DeviceCategory.Mouse, TransactionId = 0x3F } },
            { 0x0094, new RazerDeviceSpec { ProductName = "Razer Orochi V2", Category = DeviceCategory.Mouse, TransactionId = 0x1F } },
            { 0x00A4, new RazerDeviceSpec { ProductName = "Razer Mouse Dock Pro", Category = DeviceCategory.Mouse, TransactionId = 0x1F } },
            { 0x00A5, new RazerDeviceSpec { ProductName = "Razer Viper V2 Pro (Wired)", Category = DeviceCategory.Mouse, TransactionId = 0x1F } },
            { 0x00A6, new RazerDeviceSpec { ProductName = "Razer Viper V2 Pro", Category = DeviceCategory.Mouse, TransactionId = 0x1F } },
            { 0x00A7, new RazerDeviceSpec { ProductName = "Razer Naga V2 Pro (Wired)", Category = DeviceCategory.Mouse, TransactionId = 0x1F } },
            { 0x00A8, new RazerDeviceSpec { ProductName = "Razer Naga V2 Pro", Category = DeviceCategory.Mouse, TransactionId = 0x1F } },
            { 0x00AA, new RazerDeviceSpec { ProductName = "Razer Basilisk V3 Pro (Wired)", Category = DeviceCategory.Mouse, TransactionId = 0x1F } },
            { 0x00AB, new RazerDeviceSpec { ProductName = "Razer Basilisk V3 Pro", Category = DeviceCategory.Mouse, TransactionId = 0x1F } },
            { 0x00AF, new RazerDeviceSpec { ProductName = "Razer Cobra Pro (Wired)", Category = DeviceCategory.Mouse, TransactionId = 0x1F } },
            { 0x00B0, new RazerDeviceSpec { ProductName = "Razer Cobra Pro", Category = DeviceCategory.Mouse, TransactionId = 0x1F } },
            { 0x00B3, new RazerDeviceSpec { ProductName = "Razer HyperPolling Wireless Dongle", Category = DeviceCategory.Mouse, TransactionId = 0x1F } },
            { 0x00B6, new RazerDeviceSpec { ProductName = "Razer DeathAdder V3 Pro (Wired)", Category = DeviceCategory.Mouse, TransactionId = 0x1F } },
            { 0x00B7, new RazerDeviceSpec { ProductName = "Razer DeathAdder V3 Pro", Category = DeviceCategory.Mouse, TransactionId = 0x1F } },
            { 0x00B8, new RazerDeviceSpec { ProductName = "Razer Viper V3 HyperSpeed", Category = DeviceCategory.Mouse, TransactionId = 0x1F } },
            { 0x00C0, new RazerDeviceSpec { ProductName = "Razer Viper V3 Pro (Wired)", Category = DeviceCategory.Mouse, TransactionId = 0x1F } },
            { 0x00C1, new RazerDeviceSpec { ProductName = "Razer Viper V3 Pro", Category = DeviceCategory.Mouse, TransactionId = 0x1F } },
            { 0x00C2, new RazerDeviceSpec { ProductName = "Razer DeathAdder V3 HyperSpeed", Category = DeviceCategory.Mouse, TransactionId = 0x1F } },
            { 0x025A, new RazerDeviceSpec { ProductName = "Razer BlackWidow V3 Pro", Category = DeviceCategory.Keyboard, TransactionId = 0x1F } },
            { 0x0271, new RazerDeviceSpec { ProductName = "Razer BlackWidow V3 Mini HyperSpeed", Category = DeviceCategory.Keyboard, TransactionId = 0x1F } },
            { 0x0290, new RazerDeviceSpec { ProductName = "Razer DeathStalker V2 Pro", Category = DeviceCategory.Keyboard, TransactionId = 0x1F } },
            { 0x0292, new RazerDeviceSpec { ProductName = "Razer DeathStalker V2 Pro TKL", Category = DeviceCategory.Keyboard, TransactionId = 0x1F } },
            { 0x02A5, new RazerDeviceSpec { ProductName = "Razer BlackWidow V4 Pro 75%", Category = DeviceCategory.Keyboard, TransactionId = 0x1F } }
        };

        public IList<DeviceBatteryInfo> QueryDevices()
        {
            var results = new List<DeviceBatteryInfo>();
            var interfaces = PollScanCache.GetHidInterfaces();
            var seenKeys = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            DateTime now = DateTime.Now;

            foreach (var entry in interfaces)
            {
                RazerDeviceSpec spec;
                if (entry.VendorId != RazerVendorId || !SupportedProducts.TryGetValue(entry.ProductId, out spec))
                {
                    continue;
                }
                if (entry.FeatureReportLength < RazerReportSize)
                {
                    continue;
                }

                string deviceKey = HidProtocolHelper.BuildPhysicalDeviceKey(entry);
                if (seenKeys.Contains(deviceKey))
                {
                    continue;
                }

                DeviceBatteryInfo probed = ProbeRazerDevice(entry, spec, deviceKey, now);
                if (probed != null)
                {
                    seenKeys.Add(deviceKey);
                    results.Add(probed);
                }
            }

            return results;
        }

        public IList<DiagnosticDeviceEntry> CollectDiagnostics()
        {
            var list = new List<DiagnosticDeviceEntry>();
            var interfaces = PollScanCache.GetHidInterfaces();
            var byKey = new Dictionary<string, DiagnosticDeviceEntry>(StringComparer.OrdinalIgnoreCase);
            var resolvedKeys = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            foreach (var entry in interfaces)
            {
                RazerDeviceSpec spec;
                if (entry.VendorId != RazerVendorId || !SupportedProducts.TryGetValue(entry.ProductId, out spec))
                {
                    continue;
                }
                if (entry.FeatureReportLength < RazerReportSize)
                {
                    continue;
                }

                string key = HidProtocolHelper.BuildPhysicalDeviceKey(entry);
                if (resolvedKeys.Contains(key))
                {
                    continue;
                }

                DeviceBatteryInfo probed = ProbeRazerDevice(entry, spec, key, DateTime.Now);
                var diag = new DiagnosticDeviceEntry
                {
                    Source = "Razer HID",
                    Name = entry.ProductString ?? spec.ProductName,
                    VendorId = string.Format("0x{0:X4}", entry.VendorId),
                    ProductId = string.Format("0x{0:X4}", entry.ProductId),
                    UsagePage = string.Format("0x{0:X4}", entry.UsagePage),
                    Usage = string.Format("0x{0:X4}", entry.Usage),
                    Details = string.Format("Feat={0}B TxId=0x{1:X2}", entry.FeatureReportLength, spec.TransactionId),
                    BatteryNote = probed != null
                        ? string.Format("{0}%{1}", probed.BatteryPercent, probed.IsCharging ? " (充電中)" : string.Empty)
                        : "裝置休眠中或尚未回應"
                };

                if (probed != null)
                {
                    resolvedKeys.Add(key);
                    byKey[key] = diag;
                }
                else if (!byKey.ContainsKey(key))
                {
                    byKey[key] = diag;
                }
            }

            list.AddRange(byKey.Values);
            return list;
        }

        private DeviceBatteryInfo ProbeRazerDevice(
            HidEnumerationHelper.HidInterfaceEntry entry,
            RazerDeviceSpec spec,
            string deviceKey,
            DateTime now)
        {
            int reportLen = Math.Max(RazerReportSize, (int)entry.FeatureReportLength);
            using (SafeFileHandle handle = HidProtocolHelper.OpenFeatureHandle(entry.DevicePath))
            {
                if (handle == null || handle.IsInvalid)
                {
                    return null;
                }

                byte activeTxId = spec.TransactionId;
                byte[] batReq = BuildPaddedRazerReport(activeTxId, CommandClassPower, CommandBatteryLevel, 0x02, reportLen);
                byte[] batResp = HidProtocolHelper.SendFeatureAndReceive(handle, batReq, reportLen, delayMs: 35);

                int percent;
                if (!TryParseBatteryResponse(batResp, out percent))
                {
                    byte altTxId = activeTxId == 0x1F ? (byte)0x3F : (byte)0x1F;
                    batReq = BuildPaddedRazerReport(altTxId, CommandClassPower, CommandBatteryLevel, 0x02, reportLen);
                    batResp = HidProtocolHelper.SendFeatureAndReceive(handle, batReq, reportLen, delayMs: 35);
                    if (!TryParseBatteryResponse(batResp, out percent))
                    {
                        return null;
                    }
                    activeTxId = altTxId;
                }

                bool isCharging = false;
                byte[] chgReq = BuildPaddedRazerReport(activeTxId, CommandClassPower, CommandChargingStatus, 0x02, reportLen);
                byte[] chgResp = HidProtocolHelper.SendFeatureAndReceive(handle, chgReq, reportLen, delayMs: 35);
                TryParseChargingResponse(chgResp, out isCharging);

                // Razer wireless receivers often report raw=0 when the paired peripheral is powered off/asleep
                if (batResp[10] == 0 && !isCharging)
                {
                    return null;
                }

                string displayName = !string.IsNullOrWhiteSpace(entry.ProductString)
                    ? entry.ProductString.Trim()
                    : spec.ProductName;

                return new DeviceBatteryInfo
                {
                    Id = "razer:" + deviceKey,
                    DefaultName = displayName,
                    ConnectionType = DeviceConnectionType.RazerWireless,
                    Category = spec.Category,
                    BatteryPercent = percent,
                    IsCharging = isCharging,
                    IsSleeping = false,
                    LastUpdated = now,
                    ProviderName = Name,
                    ExtraInfo = string.Format("VID:{0:X4} PID:{1:X4} Tx:0x{2:X2}", entry.VendorId, entry.ProductId, activeTxId)
                };
            }
        }

        private static byte[] BuildPaddedRazerReport(byte transactionId, byte commandClass, byte commandId, byte dataSize, int reportLength)
        {
            byte[] payload = BuildRazerReport(transactionId, commandClass, commandId, dataSize);
            if (reportLength <= payload.Length) return payload;
            byte[] padded = new byte[reportLength];
            Buffer.BlockCopy(payload, 0, padded, 0, payload.Length);
            return padded;
        }

        internal static byte[] BuildRazerReport(byte transactionId, byte commandClass, byte commandId, byte dataSize)
        {
            byte[] buf = new byte[RazerReportSize];
            buf[0] = 0x00; // Windows Report ID
            buf[1] = 0x00; // Status = new command
            buf[2] = transactionId;
            buf[6] = dataSize;
            buf[7] = commandClass;
            buf[8] = commandId;
            buf[89] = CalculateCrc(buf);
            return buf;
        }

        internal static byte CalculateCrc(byte[] report91)
        {
            if (report91 == null || report91.Length < RazerReportSize) return 0;
            byte crc = 0;
            for (int i = 3; i <= 88; i++)
            {
                crc ^= report91[i];
            }
            return crc;
        }

        internal static bool VerifyCrc(byte[] report91)
        {
            return report91 != null && report91.Length >= RazerReportSize && report91[89] == CalculateCrc(report91);
        }

        internal static bool TryParseBatteryResponse(byte[] response, out int percent)
        {
            percent = 0;
            if (!VerifyCrc(response)) return false;
            if (response[1] != RazerStatusSuccess ||
                response[7] != CommandClassPower ||
                response[8] != CommandBatteryLevel)
            {
                return false;
            }

            byte raw = response[10];
            percent = Math.Max(0, Math.Min(100, (int)Math.Round(raw * 100.0 / 255.0)));
            return true;
        }

        internal static bool TryParseChargingResponse(byte[] response, out bool isCharging)
        {
            isCharging = false;
            if (!VerifyCrc(response)) return false;
            if (response[1] != RazerStatusSuccess ||
                response[7] != CommandClassPower ||
                response[8] != CommandChargingStatus)
            {
                return false;
            }

            isCharging = response[10] != 0;
            return true;
        }
    }
}
