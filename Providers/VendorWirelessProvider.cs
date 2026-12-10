using System;
using System.Collections.Generic;
using Microsoft.Win32.SafeHandles;
using TrayBattery.Models;

namespace TrayBattery.Providers
{
    public sealed class VendorWirelessProvider : IBatteryProvider
    {
        public string ProviderKey => "vendor_wireless";
        public string Name => "ASUS ROG / 2.4G 無線";

        private const int IoTimeoutMs = 200;

        internal enum VendorProtocolKind
        {
            AsusRog,
            Compx24G
        }

        private sealed class VendorDeviceSpec
        {
            public string ProductName;
            public DeviceCategory Category;
            public DeviceConnectionType ConnectionType;
            public VendorProtocolKind Protocol;
        }

        private static readonly Dictionary<uint, VendorDeviceSpec> SupportedDevices = new Dictionary<uint, VendorDeviceSpec>
        {
            // ASUS ROG (0x0B05) - AURA LED Controller (0x19AF) intentionally excluded
            { MakeKey(0x0B05, 0x1ACE), new VendorDeviceSpec { ProductName = "ROG Omni Receiver", Category = DeviceCategory.Mouse, ConnectionType = DeviceConnectionType.AsusRog, Protocol = VendorProtocolKind.AsusRog } },
            { MakeKey(0x0B05, 0x197D), new VendorDeviceSpec { ProductName = "ROG Gladius III Wireless (Wired)", Category = DeviceCategory.Mouse, ConnectionType = DeviceConnectionType.AsusRog, Protocol = VendorProtocolKind.AsusRog } },
            { MakeKey(0x0B05, 0x197F), new VendorDeviceSpec { ProductName = "ROG Gladius III Wireless", Category = DeviceCategory.Mouse, ConnectionType = DeviceConnectionType.AsusRog, Protocol = VendorProtocolKind.AsusRog } },
            { MakeKey(0x0B05, 0x1A70), new VendorDeviceSpec { ProductName = "ROG Gladius III AimPoint (Wired)", Category = DeviceCategory.Mouse, ConnectionType = DeviceConnectionType.AsusRog, Protocol = VendorProtocolKind.AsusRog } },
            { MakeKey(0x0B05, 0x1A72), new VendorDeviceSpec { ProductName = "ROG Gladius III AimPoint", Category = DeviceCategory.Mouse, ConnectionType = DeviceConnectionType.AsusRog, Protocol = VendorProtocolKind.AsusRog } },
            { MakeKey(0x0B05, 0x195E), new VendorDeviceSpec { ProductName = "ROG Keris Wireless (Wired)", Category = DeviceCategory.Mouse, ConnectionType = DeviceConnectionType.AsusRog, Protocol = VendorProtocolKind.AsusRog } },
            { MakeKey(0x0B05, 0x1960), new VendorDeviceSpec { ProductName = "ROG Keris Wireless", Category = DeviceCategory.Mouse, ConnectionType = DeviceConnectionType.AsusRog, Protocol = VendorProtocolKind.AsusRog } },
            { MakeKey(0x0B05, 0x1A66), new VendorDeviceSpec { ProductName = "ROG Keris AimPoint (Wired)", Category = DeviceCategory.Mouse, ConnectionType = DeviceConnectionType.AsusRog, Protocol = VendorProtocolKind.AsusRog } },
            { MakeKey(0x0B05, 0x1A68), new VendorDeviceSpec { ProductName = "ROG Keris AimPoint", Category = DeviceCategory.Mouse, ConnectionType = DeviceConnectionType.AsusRog, Protocol = VendorProtocolKind.AsusRog } },
            { MakeKey(0x0B05, 0x1B08), new VendorDeviceSpec { ProductName = "ROG Keris II Ace (Wired)", Category = DeviceCategory.Mouse, ConnectionType = DeviceConnectionType.AsusRog, Protocol = VendorProtocolKind.AsusRog } },
            { MakeKey(0x0B05, 0x1B0A), new VendorDeviceSpec { ProductName = "ROG Keris II Ace", Category = DeviceCategory.Mouse, ConnectionType = DeviceConnectionType.AsusRog, Protocol = VendorProtocolKind.AsusRog } },
            { MakeKey(0x0B05, 0x1A90), new VendorDeviceSpec { ProductName = "ROG Harpe Ace Aim Lab (Wired)", Category = DeviceCategory.Mouse, ConnectionType = DeviceConnectionType.AsusRog, Protocol = VendorProtocolKind.AsusRog } },
            { MakeKey(0x0B05, 0x1A92), new VendorDeviceSpec { ProductName = "ROG Harpe Ace Aim Lab", Category = DeviceCategory.Mouse, ConnectionType = DeviceConnectionType.AsusRog, Protocol = VendorProtocolKind.AsusRog } },
            { MakeKey(0x0B05, 0x1A18), new VendorDeviceSpec { ProductName = "ROG Chakram X (Wired)", Category = DeviceCategory.Mouse, ConnectionType = DeviceConnectionType.AsusRog, Protocol = VendorProtocolKind.AsusRog } },
            { MakeKey(0x0B05, 0x1A1A), new VendorDeviceSpec { ProductName = "ROG Chakram X", Category = DeviceCategory.Mouse, ConnectionType = DeviceConnectionType.AsusRog, Protocol = VendorProtocolKind.AsusRog } },
            { MakeKey(0x0B05, 0x1977), new VendorDeviceSpec { ProductName = "ROG Spatha X (Wired)", Category = DeviceCategory.Mouse, ConnectionType = DeviceConnectionType.AsusRog, Protocol = VendorProtocolKind.AsusRog } },
            { MakeKey(0x0B05, 0x1979), new VendorDeviceSpec { ProductName = "ROG Spatha X", Category = DeviceCategory.Mouse, ConnectionType = DeviceConnectionType.AsusRog, Protocol = VendorProtocolKind.AsusRog } },
            { MakeKey(0x0B05, 0x1A83), new VendorDeviceSpec { ProductName = "ROG Azoth (Wired)", Category = DeviceCategory.Keyboard, ConnectionType = DeviceConnectionType.AsusRog, Protocol = VendorProtocolKind.AsusRog } },
            { MakeKey(0x0B05, 0x1A85), new VendorDeviceSpec { ProductName = "ROG Azoth", Category = DeviceCategory.Keyboard, ConnectionType = DeviceConnectionType.AsusRog, Protocol = VendorProtocolKind.AsusRog } },
            { MakeKey(0x0B05, 0x193C), new VendorDeviceSpec { ProductName = "ROG Falchion (Wired)", Category = DeviceCategory.Keyboard, ConnectionType = DeviceConnectionType.AsusRog, Protocol = VendorProtocolKind.AsusRog } },
            { MakeKey(0x0B05, 0x193E), new VendorDeviceSpec { ProductName = "ROG Falchion", Category = DeviceCategory.Keyboard, ConnectionType = DeviceConnectionType.AsusRog, Protocol = VendorProtocolKind.AsusRog } },

            // Common 2.4G Wireless Mice (Compx / VGN / VXE / MCHOSE / Darmoshark / ATK / Dareu)
            { MakeKey(0x3554, 0xF501), new VendorDeviceSpec { ProductName = "VGN Dragonfly F1", Category = DeviceCategory.Mouse, ConnectionType = DeviceConnectionType.Wireless24G, Protocol = VendorProtocolKind.Compx24G } },
            { MakeKey(0x3554, 0xF50D), new VendorDeviceSpec { ProductName = "VGN Dragonfly F1 Pro Max", Category = DeviceCategory.Mouse, ConnectionType = DeviceConnectionType.Wireless24G, Protocol = VendorProtocolKind.Compx24G } },
            { MakeKey(0x3554, 0xF50F), new VendorDeviceSpec { ProductName = "VGN Dragonfly F1 MOBA", Category = DeviceCategory.Mouse, ConnectionType = DeviceConnectionType.Wireless24G, Protocol = VendorProtocolKind.Compx24G } },
            { MakeKey(0x3554, 0xF5D5), new VendorDeviceSpec { ProductName = "VXE R1 Wireless", Category = DeviceCategory.Mouse, ConnectionType = DeviceConnectionType.Wireless24G, Protocol = VendorProtocolKind.Compx24G } },
            { MakeKey(0x3554, 0xF5F7), new VendorDeviceSpec { ProductName = "VXE Mad R Wireless", Category = DeviceCategory.Mouse, ConnectionType = DeviceConnectionType.Wireless24G, Protocol = VendorProtocolKind.Compx24G } },
            { MakeKey(0x3554, 0xF58A), new VendorDeviceSpec { ProductName = "MCHOSE 2.4G Wireless Mouse", Category = DeviceCategory.Mouse, ConnectionType = DeviceConnectionType.Wireless24G, Protocol = VendorProtocolKind.Compx24G } },
            { MakeKey(0x3554, 0xF59F), new VendorDeviceSpec { ProductName = "MCHOSE A5 / A7 Wireless", Category = DeviceCategory.Mouse, ConnectionType = DeviceConnectionType.Wireless24G, Protocol = VendorProtocolKind.Compx24G } },
            { MakeKey(0x3554, 0xF511), new VendorDeviceSpec { ProductName = "Darmoshark M3 Wireless", Category = DeviceCategory.Mouse, ConnectionType = DeviceConnectionType.Wireless24G, Protocol = VendorProtocolKind.Compx24G } },
            { MakeKey(0x3554, 0xF521), new VendorDeviceSpec { ProductName = "Darmoshark M3s Wireless", Category = DeviceCategory.Mouse, ConnectionType = DeviceConnectionType.Wireless24G, Protocol = VendorProtocolKind.Compx24G } },
            { MakeKey(0x373B, 0x1001), new VendorDeviceSpec { ProductName = "ATK F1 / X1 Wireless", Category = DeviceCategory.Mouse, ConnectionType = DeviceConnectionType.Wireless24G, Protocol = VendorProtocolKind.Compx24G } },
            { MakeKey(0x373B, 0x1019), new VendorDeviceSpec { ProductName = "ATK Blazing Sky F1", Category = DeviceCategory.Mouse, ConnectionType = DeviceConnectionType.Wireless24G, Protocol = VendorProtocolKind.Compx24G } },
            { MakeKey(0x373B, 0x1028), new VendorDeviceSpec { ProductName = "ATK Blazing Sky X1", Category = DeviceCategory.Mouse, ConnectionType = DeviceConnectionType.Wireless24G, Protocol = VendorProtocolKind.Compx24G } },
            { MakeKey(0x373B, 0x1076), new VendorDeviceSpec { ProductName = "ATK 2.4G Wireless Mouse", Category = DeviceCategory.Mouse, ConnectionType = DeviceConnectionType.Wireless24G, Protocol = VendorProtocolKind.Compx24G } },
            { MakeKey(0x260D, 0x1095), new VendorDeviceSpec { ProductName = "Dareu A950 Wireless", Category = DeviceCategory.Mouse, ConnectionType = DeviceConnectionType.Wireless24G, Protocol = VendorProtocolKind.Compx24G } }
        };

        private static uint MakeKey(ushort vid, ushort pid)
        {
            return ((uint)vid << 16) | pid;
        }

        public IList<DeviceBatteryInfo> QueryDevices()
        {
            var results = new List<DeviceBatteryInfo>();
            var interfaces = PollScanCache.GetHidInterfaces();
            var seenKeys = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            DateTime now = DateTime.Now;

            foreach (var entry in interfaces)
            {
                VendorDeviceSpec spec;
                if (!SupportedDevices.TryGetValue(MakeKey(entry.VendorId, entry.ProductId), out spec))
                {
                    continue;
                }
                if (entry.UsagePage < 0xFF00)
                {
                    continue;
                }

                string deviceKey = HidProtocolHelper.BuildPhysicalDeviceKey(entry);
                if (seenKeys.Contains(deviceKey))
                {
                    continue;
                }

                DeviceBatteryInfo probed = ProbeVendorDevice(entry, spec, deviceKey, now);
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
                VendorDeviceSpec spec;
                if (!SupportedDevices.TryGetValue(MakeKey(entry.VendorId, entry.ProductId), out spec))
                {
                    continue;
                }
                if (entry.UsagePage < 0xFF00)
                {
                    continue;
                }

                string key = HidProtocolHelper.BuildPhysicalDeviceKey(entry);
                if (resolvedKeys.Contains(key))
                {
                    continue;
                }

                DeviceBatteryInfo probed = ProbeVendorDevice(entry, spec, key, DateTime.Now);
                var diag = new DiagnosticDeviceEntry
                {
                    Source = "ASUS ROG / 2.4G",
                    Name = entry.ProductString ?? spec.ProductName,
                    VendorId = string.Format("0x{0:X4}", entry.VendorId),
                    ProductId = string.Format("0x{0:X4}", entry.ProductId),
                    UsagePage = string.Format("0x{0:X4}", entry.UsagePage),
                    Usage = string.Format("0x{0:X4}", entry.Usage),
                    Details = string.Format("Protocol={0} In={1}B Out={2}B Feat={3}B",
                        spec.Protocol, entry.InputReportLength, entry.OutputReportLength, entry.FeatureReportLength),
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

        private DeviceBatteryInfo ProbeVendorDevice(
            HidEnumerationHelper.HidInterfaceEntry entry,
            VendorDeviceSpec spec,
            string deviceKey,
            DateTime now)
        {
            int percent;
            bool isCharging;
            bool parsed;

            if (spec.Protocol == VendorProtocolKind.AsusRog)
            {
                if (entry.InputReportLength < 4 || entry.OutputReportLength < 3)
                {
                    return null;
                }

                byte[] req = new byte[entry.OutputReportLength];
                req[0] = 0x00;
                req[1] = 0x12;
                req[2] = 0x07;

                using (SafeFileHandle handle = HidProtocolHelper.OpenOverlappedHandle(entry.DevicePath, requireWrite: true))
                {
                    if (handle == null || handle.IsInvalid) return null;
                    byte[] resp = HidProtocolHelper.SendOutputAndReadInput(
                        handle,
                        req,
                        entry.InputReportLength,
                        IoTimeoutMs,
                        (buf, len) => len >= 4 && ((buf[0] == 0x12 && buf[1] == 0x07) || (buf[1] == 0x12 && buf[2] == 0x07)));
                    parsed = TryParseAsusRogBattery(resp, resp != null ? resp.Length : 0, out percent, out isCharging);
                }
            }
            else
            {
                parsed = ProbeCompx24G(entry, out percent, out isCharging);
            }

            if (!parsed)
            {
                return null;
            }

            string displayName = !string.IsNullOrWhiteSpace(entry.ProductString)
                ? entry.ProductString.Trim()
                : spec.ProductName;

            return new DeviceBatteryInfo
            {
                Id = "vendor:" + deviceKey,
                DefaultName = displayName,
                ConnectionType = spec.ConnectionType,
                Category = spec.Category,
                BatteryPercent = percent,
                IsCharging = isCharging,
                IsSleeping = false,
                LastUpdated = now,
                ProviderName = Name,
                ExtraInfo = string.Format("VID:{0:X4} PID:{1:X4}", entry.VendorId, entry.ProductId)
            };
        }

        private static bool ProbeCompx24G(HidEnumerationHelper.HidInterfaceEntry entry, out int percent, out bool isCharging)
        {
            percent = 0;
            isCharging = false;

            byte[] req = BuildCompxBatteryRequest();
            if (entry.FeatureReportLength >= 17)
            {
                byte[] padded = new byte[entry.FeatureReportLength];
                Buffer.BlockCopy(req, 0, padded, 0, req.Length);

                using (SafeFileHandle handle = HidProtocolHelper.OpenFeatureHandle(entry.DevicePath))
                {
                    if (handle != null && !handle.IsInvalid)
                    {
                        byte[] resp = HidProtocolHelper.SendFeatureAndReceive(handle, padded, padded.Length, delayMs: 25);
                        if (TryParseCompxBattery(resp, resp != null ? resp.Length : 0, out percent, out isCharging))
                        {
                            return true;
                        }
                    }
                }
            }

            if (entry.OutputReportLength >= 17 && entry.InputReportLength >= 8)
            {
                byte[] outBuf = new byte[entry.OutputReportLength];
                Buffer.BlockCopy(req, 0, outBuf, 0, req.Length);

                using (SafeFileHandle handle = HidProtocolHelper.OpenOverlappedHandle(entry.DevicePath, requireWrite: true))
                {
                    if (handle != null && !handle.IsInvalid)
                    {
                        byte[] resp = HidProtocolHelper.SendOutputAndReadInput(
                            handle,
                            outBuf,
                            entry.InputReportLength,
                            IoTimeoutMs,
                            (buf, len) => len >= 8 && buf[0] == 0x08 && buf[1] == 0x04);
                        if (TryParseCompxBattery(resp, resp != null ? resp.Length : 0, out percent, out isCharging))
                        {
                            return true;
                        }
                    }
                }
            }

            return false;
        }

        internal static bool TryParseAsusRogBattery(byte[] resp, int len, out int percent, out bool isCharging)
        {
            percent = 0;
            isCharging = false;
            if (resp == null || len < 4 || resp.Length < 4) return false;

            int offset;
            if (resp[0] == 0x12 && resp[1] == 0x07)
            {
                offset = 0;
            }
            else if (len >= 5 && resp.Length >= 5 && resp[1] == 0x12 && resp[2] == 0x07)
            {
                offset = 1;
            }
            else
            {
                return false;
            }

            byte status = resp[offset + 2]; // 0=discharging, 1=charging, 2=full
            byte raw = resp[offset + 3];
            if (raw > 100) return false;

            isCharging = status == 0x01 || status == 0x02;
            if (raw == 0 && !isCharging)
            {
                return false; // Paired mouse offline/sleeping
            }

            percent = raw;
            return true;
        }

        internal static byte[] BuildCompxBatteryRequest()
        {
            byte[] buf = new byte[17];
            buf[0] = 0x08;
            buf[1] = 0x04;
            buf[16] = CalculateCompxChecksum(buf);
            return buf;
        }

        internal static byte CalculateCompxChecksum(byte[] packet17)
        {
            if (packet17 == null || packet17.Length < 17) return 0;
            int sum = 0;
            for (int i = 0; i < 16; i++)
            {
                sum += packet17[i];
            }
            return (byte)((0x55 - (sum & 0xFF)) & 0xFF);
        }

        internal static bool TryParseCompxBattery(byte[] resp, int len, out int percent, out bool isCharging)
        {
            percent = 0;
            isCharging = false;
            if (resp == null || len < 8 || resp.Length < 8) return false;
            if (resp[0] != 0x08 || resp[1] != 0x04) return false;

            byte raw = resp[6];
            isCharging = resp[7] == 0x01;
            if (raw > 100) return false;
            if (raw == 0 && !isCharging) return false;

            percent = raw;
            return true;
        }
    }
}
