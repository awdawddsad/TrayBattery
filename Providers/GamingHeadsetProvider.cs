using System;
using System.Collections.Generic;
using Microsoft.Win32.SafeHandles;
using TrayBattery.Models;

namespace TrayBattery.Providers
{
    public sealed class GamingHeadsetProvider : IBatteryProvider
    {
        public string ProviderKey => "headset";
        public string Name => "電競無線耳機 2.4G";

        private const int IoTimeoutMs = 200;

        internal enum HeadsetProtocolKind
        {
            SteelSeriesArctisClassic,
            SteelSeriesNova7,
            HyperXCloud2,
            HyperXCloudAlpha,
            HyperXCloud3,
            CorsairVoid
        }

        private sealed class HeadsetDeviceSpec
        {
            public string ProductName;
            public ushort ExpectedUsagePage;
            public HeadsetProtocolKind Protocol;
        }

        private static readonly Dictionary<uint, HeadsetDeviceSpec> SupportedDevices = new Dictionary<uint, HeadsetDeviceSpec>
        {
            // SteelSeries (0x1038)
            { MakeKey(0x1038, 0x1260), new HeadsetDeviceSpec { ProductName = "SteelSeries Arctis 7", ExpectedUsagePage = 0xFFC0, Protocol = HeadsetProtocolKind.SteelSeriesArctisClassic } },
            { MakeKey(0x1038, 0x12AD), new HeadsetDeviceSpec { ProductName = "SteelSeries Arctis 7 (2019)", ExpectedUsagePage = 0xFFC0, Protocol = HeadsetProtocolKind.SteelSeriesArctisClassic } },
            { MakeKey(0x1038, 0x12B3), new HeadsetDeviceSpec { ProductName = "SteelSeries Arctis 1 Wireless", ExpectedUsagePage = 0xFFC0, Protocol = HeadsetProtocolKind.SteelSeriesArctisClassic } },
            { MakeKey(0x1038, 0x12B6), new HeadsetDeviceSpec { ProductName = "SteelSeries Arctis 1 Wireless Xbox", ExpectedUsagePage = 0xFFC0, Protocol = HeadsetProtocolKind.SteelSeriesArctisClassic } },
            { MakeKey(0x1038, 0x12C2), new HeadsetDeviceSpec { ProductName = "SteelSeries Arctis 9", ExpectedUsagePage = 0xFFC0, Protocol = HeadsetProtocolKind.SteelSeriesArctisClassic } },
            { MakeKey(0x1038, 0x220E), new HeadsetDeviceSpec { ProductName = "SteelSeries Arctis 7+", ExpectedUsagePage = 0xFFC0, Protocol = HeadsetProtocolKind.SteelSeriesNova7 } },
            { MakeKey(0x1038, 0x2212), new HeadsetDeviceSpec { ProductName = "SteelSeries Arctis 7P+", ExpectedUsagePage = 0xFFC0, Protocol = HeadsetProtocolKind.SteelSeriesNova7 } },
            { MakeKey(0x1038, 0x2216), new HeadsetDeviceSpec { ProductName = "SteelSeries Arctis 7X+", ExpectedUsagePage = 0xFFC0, Protocol = HeadsetProtocolKind.SteelSeriesNova7 } },
            { MakeKey(0x1038, 0x2202), new HeadsetDeviceSpec { ProductName = "SteelSeries Arctis Nova 7", ExpectedUsagePage = 0xFFC0, Protocol = HeadsetProtocolKind.SteelSeriesNova7 } },
            { MakeKey(0x1038, 0x2206), new HeadsetDeviceSpec { ProductName = "SteelSeries Arctis Nova 7X", ExpectedUsagePage = 0xFFC0, Protocol = HeadsetProtocolKind.SteelSeriesNova7 } },
            { MakeKey(0x1038, 0x220A), new HeadsetDeviceSpec { ProductName = "SteelSeries Arctis Nova 7P", ExpectedUsagePage = 0xFFC0, Protocol = HeadsetProtocolKind.SteelSeriesNova7 } },
            { MakeKey(0x1038, 0x12E0), new HeadsetDeviceSpec { ProductName = "SteelSeries Arctis Nova Pro Wireless", ExpectedUsagePage = 0xFFC0, Protocol = HeadsetProtocolKind.SteelSeriesNova7 } },
            { MakeKey(0x1038, 0x12E5), new HeadsetDeviceSpec { ProductName = "SteelSeries Arctis Nova Pro Wireless Xbox", ExpectedUsagePage = 0xFFC0, Protocol = HeadsetProtocolKind.SteelSeriesNova7 } },

            // HyperX (Kingston 0x0951 / HP 0x03F0) - wired Cloud III (0x03F0:0x089D) intentionally excluded
            { MakeKey(0x0951, 0x1718), new HeadsetDeviceSpec { ProductName = "HyperX Cloud II Wireless", ExpectedUsagePage = 0xFF90, Protocol = HeadsetProtocolKind.HyperXCloud2 } },
            { MakeKey(0x03F0, 0x018B), new HeadsetDeviceSpec { ProductName = "HyperX Cloud II Wireless (HP)", ExpectedUsagePage = 0xFF90, Protocol = HeadsetProtocolKind.HyperXCloud2 } },
            { MakeKey(0x03F0, 0x098D), new HeadsetDeviceSpec { ProductName = "HyperX Cloud Alpha Wireless", ExpectedUsagePage = 0xFF90, Protocol = HeadsetProtocolKind.HyperXCloudAlpha } },
            { MakeKey(0x03F0, 0x05B7), new HeadsetDeviceSpec { ProductName = "HyperX Cloud III Wireless", ExpectedUsagePage = 0xFF90, Protocol = HeadsetProtocolKind.HyperXCloud3 } },

            // Corsair (0x1B1C)
            { MakeKey(0x1B1C, 0x0A14), new HeadsetDeviceSpec { ProductName = "Corsair Void Pro Wireless", ExpectedUsagePage = 0xFF42, Protocol = HeadsetProtocolKind.CorsairVoid } },
            { MakeKey(0x1B1C, 0x0A51), new HeadsetDeviceSpec { ProductName = "Corsair Void RGB Elite Wireless", ExpectedUsagePage = 0xFF42, Protocol = HeadsetProtocolKind.CorsairVoid } },
            { MakeKey(0x1B1C, 0x0A55), new HeadsetDeviceSpec { ProductName = "Corsair Void Elite Wireless", ExpectedUsagePage = 0xFF42, Protocol = HeadsetProtocolKind.CorsairVoid } },
            { MakeKey(0x1B1C, 0x0A38), new HeadsetDeviceSpec { ProductName = "Corsair HS70 Wireless", ExpectedUsagePage = 0xFF42, Protocol = HeadsetProtocolKind.CorsairVoid } },
            { MakeKey(0x1B1C, 0x0A4F), new HeadsetDeviceSpec { ProductName = "Corsair HS70 Pro Wireless", ExpectedUsagePage = 0xFF42, Protocol = HeadsetProtocolKind.CorsairVoid } }
        };

        private static uint MakeKey(ushort vid, ushort pid)
        {
            return ((uint)vid << 16) | pid;
        }

        private sealed class CandidateInterface
        {
            public HidEnumerationHelper.HidInterfaceEntry Entry;
            public HeadsetDeviceSpec Spec;
            public string DeviceKey;
            public bool ExactUsagePageMatch;
        }

        public IList<DeviceBatteryInfo> QueryDevices()
        {
            var results = new List<DeviceBatteryInfo>();
            var candidates = CollectOrderedCandidates();
            var seenKeys = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            DateTime now = DateTime.Now;

            foreach (var c in candidates)
            {
                if (seenKeys.Contains(c.DeviceKey))
                {
                    continue;
                }

                DeviceBatteryInfo probed = ProbeHeadset(c.Entry, c.Spec, c.DeviceKey, now);
                if (probed != null)
                {
                    seenKeys.Add(c.DeviceKey);
                    results.Add(probed);
                }
            }

            return results;
        }

        public IList<DiagnosticDeviceEntry> CollectDiagnostics()
        {
            var list = new List<DiagnosticDeviceEntry>();
            var candidates = CollectOrderedCandidates();
            var byKey = new Dictionary<string, DiagnosticDeviceEntry>(StringComparer.OrdinalIgnoreCase);
            var resolvedKeys = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            foreach (var c in candidates)
            {
                if (resolvedKeys.Contains(c.DeviceKey))
                {
                    continue;
                }

                DeviceBatteryInfo probed = ProbeHeadset(c.Entry, c.Spec, c.DeviceKey, DateTime.Now);
                var diag = new DiagnosticDeviceEntry
                {
                    Source = "Gaming Headset",
                    Name = c.Entry.ProductString ?? c.Spec.ProductName,
                    VendorId = string.Format("0x{0:X4}", c.Entry.VendorId),
                    ProductId = string.Format("0x{0:X4}", c.Entry.ProductId),
                    UsagePage = string.Format("0x{0:X4}", c.Entry.UsagePage),
                    Usage = string.Format("0x{0:X4}", c.Entry.Usage),
                    Details = string.Format("Protocol={0} In={1}B Out={2}B", c.Spec.Protocol, c.Entry.InputReportLength, c.Entry.OutputReportLength),
                    BatteryNote = probed != null
                        ? string.Format("{0}%{1}", probed.BatteryPercent, probed.IsCharging ? " (充電中)" : string.Empty)
                        : "耳機休眠中或尚未連線"
                };

                if (probed != null)
                {
                    resolvedKeys.Add(c.DeviceKey);
                    byKey[c.DeviceKey] = diag;
                }
                else if (!byKey.ContainsKey(c.DeviceKey))
                {
                    byKey[c.DeviceKey] = diag;
                }
            }

            list.AddRange(byKey.Values);
            return list;
        }

        private static List<CandidateInterface> CollectOrderedCandidates()
        {
            var interfaces = PollScanCache.GetHidInterfaces();
            var exact = new List<CandidateInterface>();
            var fallback = new List<CandidateInterface>();

            foreach (var entry in interfaces)
            {
                HeadsetDeviceSpec spec;
                if (!SupportedDevices.TryGetValue(MakeKey(entry.VendorId, entry.ProductId), out spec))
                {
                    continue;
                }
                if (!MatchesUsagePage(entry, spec))
                {
                    continue;
                }

                var item = new CandidateInterface
                {
                    Entry = entry,
                    Spec = spec,
                    DeviceKey = HidProtocolHelper.BuildPhysicalDeviceKey(entry),
                    ExactUsagePageMatch = entry.UsagePage == spec.ExpectedUsagePage
                };

                if (item.ExactUsagePageMatch) exact.Add(item);
                else fallback.Add(item);
            }

            exact.AddRange(fallback);
            return exact;
        }

        private static bool MatchesUsagePage(HidEnumerationHelper.HidInterfaceEntry entry, HeadsetDeviceSpec spec)
        {
            if (entry.UsagePage == spec.ExpectedUsagePage) return true;
            // Allow vendor-defined fallback pages on variants where firmware exposes 0xFF00 / 0xFF43
            return entry.UsagePage >= 0xFF00 && entry.OutputReportLength > 0 && entry.InputReportLength > 0;
        }

        private DeviceBatteryInfo ProbeHeadset(
            HidEnumerationHelper.HidInterfaceEntry entry,
            HeadsetDeviceSpec spec,
            string deviceKey,
            DateTime now)
        {
            if (entry.OutputReportLength <= 0 || entry.InputReportLength <= 0)
            {
                return null;
            }

            byte[] req = BuildProbeRequest(spec.Protocol, entry.OutputReportLength);
            if (req == null) return null;

            using (SafeFileHandle handle = HidProtocolHelper.OpenOverlappedHandle(entry.DevicePath, requireWrite: true))
            {
                if (handle == null || handle.IsInvalid)
                {
                    return null;
                }

                byte[] resp = HidProtocolHelper.SendOutputAndReadInput(
                    handle,
                    req,
                    entry.InputReportLength,
                    IoTimeoutMs,
                    (buf, len) => MatchesHeadsetResponse(spec.Protocol, buf, len));
                if (resp == null) return null;

                int percent;
                bool isCharging;
                bool parsed;
                switch (spec.Protocol)
                {
                    case HeadsetProtocolKind.SteelSeriesArctisClassic:
                        parsed = TryParseSteelSeriesArctisClassic(resp, resp.Length, out percent, out isCharging);
                        break;
                    case HeadsetProtocolKind.SteelSeriesNova7:
                        parsed = TryParseSteelSeriesNova7(resp, resp.Length, out percent, out isCharging);
                        break;
                    case HeadsetProtocolKind.HyperXCloud2:
                        parsed = TryParseHyperXCloud2(resp, resp.Length, out percent, out isCharging);
                        break;
                    case HeadsetProtocolKind.HyperXCloudAlpha:
                        parsed = TryParseHyperXCloudAlpha(resp, resp.Length, out percent, out isCharging);
                        break;
                    case HeadsetProtocolKind.HyperXCloud3:
                        parsed = TryParseHyperXCloud3(resp, resp.Length, out percent, out isCharging);
                        break;
                    case HeadsetProtocolKind.CorsairVoid:
                        parsed = TryParseCorsairVoid(resp, resp.Length, out percent, out isCharging);
                        break;
                    default:
                        percent = 0;
                        isCharging = false;
                        parsed = false;
                        break;
                }

                if (!parsed) return null;

                string displayName = !string.IsNullOrWhiteSpace(entry.ProductString)
                    ? entry.ProductString.Trim()
                    : spec.ProductName;

                return new DeviceBatteryInfo
                {
                    Id = "headset:" + deviceKey,
                    DefaultName = displayName,
                    ConnectionType = DeviceConnectionType.GamingHeadset,
                    Category = DeviceCategory.Headset,
                    BatteryPercent = percent,
                    IsCharging = isCharging,
                    IsSleeping = false,
                    LastUpdated = now,
                    ProviderName = Name,
                    ExtraInfo = string.Format("VID:{0:X4} PID:{1:X4}", entry.VendorId, entry.ProductId)
                };
            }
        }

        internal static byte[] BuildProbeRequest(HeadsetProtocolKind protocol, int packetLen)
        {
            int requiredLen;
            switch (protocol)
            {
                case HeadsetProtocolKind.HyperXCloud2:
                    requiredLen = 4;
                    break;
                case HeadsetProtocolKind.HyperXCloudAlpha:
                    requiredLen = 3;
                    break;
                default:
                    requiredLen = 2;
                    break;
            }

            if (packetLen < requiredLen)
            {
                return null;
            }

            byte[] buf = new byte[packetLen];
            switch (protocol)
            {
                case HeadsetProtocolKind.SteelSeriesArctisClassic:
                    buf[0] = 0x06;
                    buf[1] = 0x18;
                    return buf;
                case HeadsetProtocolKind.SteelSeriesNova7:
                    buf[0] = 0x00;
                    buf[1] = 0xB0;
                    return buf;
                case HeadsetProtocolKind.HyperXCloud2:
                    buf[0] = 0x06;
                    buf[1] = 0xFF;
                    buf[2] = 0xBB;
                    buf[3] = 0x02;
                    return buf;
                case HeadsetProtocolKind.HyperXCloudAlpha:
                    buf[0] = 0x21;
                    buf[1] = 0xBB;
                    buf[2] = 0x0B;
                    return buf;
                case HeadsetProtocolKind.HyperXCloud3:
                    buf[0] = 0x66;
                    buf[1] = 0x89;
                    return buf;
                case HeadsetProtocolKind.CorsairVoid:
                    buf[0] = 0xC9;
                    buf[1] = 0x64;
                    return buf;
                default:
                    return null;
            }
        }

        internal static bool MatchesHeadsetResponse(HeadsetProtocolKind protocol, byte[] buf, int len)
        {
            if (buf == null || len <= 0 || buf.Length < len) return false;
            switch (protocol)
            {
                case HeadsetProtocolKind.SteelSeriesArctisClassic:
                    return len >= 4 && buf[0] == 0x06 && buf[1] == 0x18;
                case HeadsetProtocolKind.SteelSeriesNova7:
                    return len >= 4 && (buf[0] == 0xB0 || buf[1] == 0xB0);
                case HeadsetProtocolKind.HyperXCloud2:
                    return len >= 8 && buf[0] == 0x06 && buf[1] == 0xFF;
                case HeadsetProtocolKind.HyperXCloudAlpha:
                    return len >= 4 && buf[0] == 0x21 && buf[1] == 0xBB;
                case HeadsetProtocolKind.HyperXCloud3:
                    return len >= 5 && buf[0] == 0x66 && buf[1] == 0x89;
                case HeadsetProtocolKind.CorsairVoid:
                    return len >= 5 && (buf[0] == 0x64 || buf[0] == 0xC9);
                default:
                    return false;
            }
        }

        internal static bool TryParseSteelSeriesArctisClassic(byte[] resp, int len, out int percent, out bool isCharging)
        {
            percent = 0;
            isCharging = false;
            if (resp == null || len < 4 || resp.Length < 4) return false;
            if (resp[0] != 0x06 || resp[1] != 0x18) return false;

            byte raw = resp[2];
            if (raw == 0 || raw > 100) return false; // 0 indicates disconnected/off on classic Arctis receivers
            percent = raw;
            isCharging = resp[3] == 0x01;
            return true;
        }

        internal static bool TryParseSteelSeriesNova7(byte[] resp, int len, out int percent, out bool isCharging)
        {
            percent = 0;
            isCharging = false;
            if (resp == null || len < 4 || resp.Length < 4) return false;

            int offset = resp[0] == 0xB0 ? 0 : (resp[1] == 0xB0 ? 1 : -1);
            if (offset < 0 || offset + 3 > Math.Min(len, resp.Length)) return false;

            byte status = resp[offset + 1];
            byte rawLevel = resp[offset + 2];
            if (status == 0x02) return false; // Disconnected / offline

            isCharging = status == 0x01;
            if (rawLevel <= 4)
            {
                int[] tiers = { 5, 25, 50, 75, 100 };
                percent = tiers[rawLevel];
                return true;
            }

            if (rawLevel <= 100)
            {
                percent = rawLevel;
                return true;
            }

            return false;
        }

        internal static bool TryParseHyperXCloud2(byte[] resp, int len, out int percent, out bool isCharging)
        {
            percent = 0;
            isCharging = false;
            if (resp == null || len < 8 || resp.Length < 8) return false;
            if (resp[0] != 0x06 || resp[1] != 0xFF) return false;
            if (resp[3] == 0x00) return false; // Headset offline

            byte raw = resp[7];
            if (raw > 100) return false;
            percent = raw;
            isCharging = resp[4] == 0x10 || resp[5] == 0x01;
            return true;
        }

        internal static bool TryParseHyperXCloudAlpha(byte[] resp, int len, out int percent, out bool isCharging)
        {
            percent = 0;
            isCharging = false;
            if (resp == null || len < 4 || resp.Length < 4) return false;
            if (resp[0] != 0x21 || resp[1] != 0xBB) return false;

            if (resp[2] == 0x0B)
            {
                byte raw = resp[3];
                if (raw == 0 || raw > 100) return false;
                percent = raw;
                return true;
            }

            if (resp[2] == 0x0C && len >= 5 && resp.Length >= 5)
            {
                isCharging = resp[3] != 0;
                byte raw = resp[4];
                if (raw > 100) return false;
                percent = raw;
                return true;
            }

            return false;
        }

        internal static bool TryParseHyperXCloud3(byte[] resp, int len, out int percent, out bool isCharging)
        {
            percent = 0;
            isCharging = false;
            if (resp == null || len < 5 || resp.Length < 5) return false;
            if (resp[0] != 0x66 || resp[1] != 0x89) return false;

            byte raw = resp[4];
            if (raw == 0 || raw > 100) return false;
            percent = raw;
            isCharging = resp[3] == 0x01;
            return true;
        }

        internal static bool TryParseCorsairVoid(byte[] resp, int len, out int percent, out bool isCharging)
        {
            percent = 0;
            isCharging = false;
            if (resp == null || len < 5 || resp.Length < 5) return false;
            if (resp[0] != 0x64 && resp[0] != 0xC9) return false;

            byte state = resp[4];
            if (state == 0x00) return false; // Disconnected

            int raw = resp[2] & 0x7F;
            if (raw > 100) raw = 100;
            percent = raw;
            isCharging = state == 0x04 || state == 0x05;
            return true;
        }
    }
}
