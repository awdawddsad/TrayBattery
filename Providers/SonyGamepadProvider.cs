using System;
using System.Collections.Generic;
using Microsoft.Win32.SafeHandles;
using TrayBattery.Models;

namespace TrayBattery.Providers
{
    public sealed class SonyGamepadProvider : IBatteryProvider
    {
        public string ProviderKey => "sony";
        public string Name => "Sony PlayStation 手把";

        private const ushort SonyVendorId = 0x054C;
        private const int ReadTimeoutMs = 250;

        private enum SonyModel
        {
            DualShock4,
            DualSense
        }

        private sealed class SonyDeviceSpec
        {
            public SonyModel Model;
            public string FriendlyName;
        }

        private static readonly Dictionary<ushort, SonyDeviceSpec> SupportedProducts = new Dictionary<ushort, SonyDeviceSpec>
        {
            { 0x05C4, new SonyDeviceSpec { Model = SonyModel.DualShock4, FriendlyName = "DualShock 4" } },
            { 0x09CC, new SonyDeviceSpec { Model = SonyModel.DualShock4, FriendlyName = "DualShock 4 (v2)" } },
            { 0x0BA0, new SonyDeviceSpec { Model = SonyModel.DualShock4, FriendlyName = "DualShock 4 Wireless" } },
            { 0x0CE6, new SonyDeviceSpec { Model = SonyModel.DualSense, FriendlyName = "DualSense" } },
            { 0x0DF2, new SonyDeviceSpec { Model = SonyModel.DualSense, FriendlyName = "DualSense Edge" } }
        };

        public IList<DeviceBatteryInfo> QueryDevices()
        {
            var results = new List<DeviceBatteryInfo>();
            var interfaces = PollScanCache.GetHidInterfaces();
            var seenIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            DateTime now = DateTime.Now;

            foreach (var entry in interfaces)
            {
                SonyDeviceSpec spec;
                if (entry.VendorId != SonyVendorId || !SupportedProducts.TryGetValue(entry.ProductId, out spec))
                {
                    continue;
                }
                if (entry.UsagePage != 0x01 || entry.Usage != 0x05 || entry.InputReportLength <= 0)
                {
                    continue;
                }

                string stableId = BuildStableId(entry);
                if (!seenIds.Add(stableId))
                {
                    continue;
                }

                using (SafeFileHandle handle = HidProtocolHelper.OpenOverlappedHandle(entry.DevicePath, requireWrite: false))
                {
                    if (handle == null || handle.IsInvalid)
                    {
                        continue;
                    }

                    int reportLen = Math.Max(64, (int)entry.InputReportLength);
                    byte[] report = HidProtocolHelper.ReadSingleInputReport(
                        handle,
                        reportLen,
                        ReadTimeoutMs,
                        (buf, len) => spec.Model == SonyModel.DualSense
                            ? (len >= 54 && (buf[0] == 0x01 || (buf[0] == 0x31 && len >= 55)))
                            : (len >= 31 && (buf[0] == 0x01 || (buf[0] == 0x11 && len >= 33))));

                    if (report == null)
                    {
                        continue;
                    }

                    int percent;
                    bool isCharging;
                    bool isBluetooth;
                    bool parsed = spec.Model == SonyModel.DualSense
                        ? TryParseDualSenseReport(report, report.Length, out percent, out isCharging, out isBluetooth)
                        : TryParseDualShock4Report(report, report.Length, out percent, out isCharging, out isBluetooth);

                    if (!parsed)
                    {
                        continue;
                    }

                    string displayName = !string.IsNullOrWhiteSpace(entry.ProductString)
                        ? entry.ProductString.Trim()
                        : spec.FriendlyName;

                    results.Add(new DeviceBatteryInfo
                    {
                        Id = stableId,
                        DefaultName = displayName,
                        ConnectionType = isBluetooth ? DeviceConnectionType.Bluetooth : DeviceConnectionType.SonyGamepad,
                        Category = DeviceCategory.Gamepad,
                        BatteryPercent = percent,
                        IsCharging = isCharging,
                        IsSleeping = false,
                        LastUpdated = now,
                        ProviderName = Name,
                        ExtraInfo = string.Format("VID:{0:X4} PID:{1:X4} ({2})", entry.VendorId, entry.ProductId, isBluetooth ? "藍牙" : "USB")
                    });
                }
            }

            return results;
        }

        public IList<DiagnosticDeviceEntry> CollectDiagnostics()
        {
            var list = new List<DiagnosticDeviceEntry>();
            var interfaces = PollScanCache.GetHidInterfaces();

            foreach (var entry in interfaces)
            {
                SonyDeviceSpec spec;
                if (entry.VendorId != SonyVendorId || !SupportedProducts.TryGetValue(entry.ProductId, out spec))
                {
                    continue;
                }
                if (entry.UsagePage != 0x01 || entry.Usage != 0x05)
                {
                    continue;
                }

                list.Add(new DiagnosticDeviceEntry
                {
                    Source = "Sony Gamepad",
                    Name = entry.ProductString ?? spec.FriendlyName,
                    VendorId = string.Format("0x{0:X4}", entry.VendorId),
                    ProductId = string.Format("0x{0:X4}", entry.ProductId),
                    UsagePage = string.Format("0x{0:X4}", entry.UsagePage),
                    Usage = string.Format("0x{0:X4}", entry.Usage),
                    Details = string.Format("Model={0} In={1}B", spec.Model, entry.InputReportLength),
                    BatteryNote = "支援唯讀 Input Report 電量解析"
                });
            }

            return list;
        }

        internal static bool TryParseDualSenseReport(
            byte[] report,
            int length,
            out int percent,
            out bool isCharging,
            out bool isBluetooth)
        {
            percent = 0;
            isCharging = false;
            isBluetooth = false;
            if (report == null) return false;

            int batteryIdx;
            if (report.Length >= 54 && length >= 54 && report[0] == 0x01)
            {
                batteryIdx = 53;
                isBluetooth = false;
            }
            else if (report.Length >= 55 && length >= 55 && report[0] == 0x31)
            {
                batteryIdx = 54;
                isBluetooth = true;
            }
            else
            {
                return false;
            }

            byte raw = report[batteryIdx];
            int level = raw & 0x0F;
            int state = (raw >> 4) & 0x0F;

            switch (state)
            {
                case 0x00: // Discharging
                    isCharging = false;
                    percent = Math.Min(100, level * 10 + 5);
                    return true;
                case 0x01: // Charging
                    isCharging = true;
                    percent = Math.Min(100, level * 10 + 5);
                    return true;
                case 0x02: // Full
                    isCharging = true;
                    percent = 100;
                    return true;
                default: // Abnormal voltage/temperature/charging error
                    return false;
            }
        }

        internal static bool TryParseDualShock4Report(
            byte[] report,
            int length,
            out int percent,
            out bool isCharging,
            out bool isBluetooth)
        {
            percent = 0;
            isCharging = false;
            isBluetooth = false;
            if (report == null) return false;

            int batteryIdx;
            if (report.Length >= 31 && length >= 31 && report[0] == 0x01)
            {
                batteryIdx = 30;
                isBluetooth = false;
            }
            else if (report.Length >= 33 && length >= 33 && report[0] == 0x11)
            {
                batteryIdx = 32;
                isBluetooth = true;
            }
            else
            {
                return false;
            }

            byte raw = report[batteryIdx];
            bool cableConnected = (raw & 0x10) != 0;
            int level = raw & 0x0F;

            if (cableConnected)
            {
                isCharging = true;
                percent = level >= 10 ? 100 : Math.Min(100, level * 10 + 5);
            }
            else
            {
                isCharging = false;
                percent = Math.Min(100, level * 10 + 5);
            }

            return true;
        }

        private static string BuildStableId(HidEnumerationHelper.HidInterfaceEntry entry)
        {
            return "sony:" + HidProtocolHelper.BuildPhysicalDeviceKey(entry);
        }
    }
}
