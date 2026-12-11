using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Text;
using Microsoft.Win32.SafeHandles;
using TrayBattery.Models;
using TrayBattery.Native;

namespace TrayBattery.Providers
{
    internal static class HidEnumerationHelper
    {
        public sealed class HidInterfaceEntry
        {
            public string DevicePath;
            public ushort VendorId;
            public ushort ProductId;
            public ushort VersionNumber;
            public ushort UsagePage;
            public ushort Usage;
            public ushort InputReportLength;
            public ushort OutputReportLength;
            public ushort FeatureReportLength;
            public ushort NumberFeatureValueCaps;
            public string ProductString;
            public string ManufacturerString;
            public string SerialString;
        }

        public static List<HidInterfaceEntry> EnumerateHidInterfaces()
        {
            var entries = new List<HidInterfaceEntry>();
            Guid hidGuid;
            Win32Native.HidD_GetHidGuid(out hidGuid);

            IntPtr infoSet = Win32Native.SetupDiGetClassDevs(
                ref hidGuid,
                null,
                IntPtr.Zero,
                Win32Native.DIGCF_PRESENT | Win32Native.DIGCF_DEVICEINTERFACE);

            if (infoSet == Win32Native.INVALID_HANDLE_VALUE || infoSet == IntPtr.Zero)
            {
                return entries;
            }

            try
            {
                var ifaceData = new Win32Native.SP_DEVICE_INTERFACE_DATA();
                ifaceData.cbSize = (uint)Marshal.SizeOf(typeof(Win32Native.SP_DEVICE_INTERFACE_DATA));

                uint index = 0;
                while (Win32Native.SetupDiEnumDeviceInterfaces(infoSet, IntPtr.Zero, ref hidGuid, index, ref ifaceData))
                {
                    index++;
                    uint requiredSize = 0;
                    Win32Native.SetupDiGetDeviceInterfaceDetail(infoSet, ref ifaceData, IntPtr.Zero, 0, out requiredSize, IntPtr.Zero);
                    if (requiredSize < 8)
                    {
                        continue;
                    }

                    IntPtr detailBuffer = Marshal.AllocHGlobal((int)requiredSize);
                    try
                    {
                        Marshal.WriteInt32(detailBuffer, IntPtr.Size == 8 ? 8 : 4 + Marshal.SystemDefaultCharSize);
                        uint actualSize;
                        if (!Win32Native.SetupDiGetDeviceInterfaceDetail(infoSet, ref ifaceData, detailBuffer, requiredSize, out actualSize, IntPtr.Zero))
                        {
                            continue;
                        }

                        string devicePath = Marshal.PtrToStringUni(IntPtr.Add(detailBuffer, 4));
                        if (string.IsNullOrEmpty(devicePath))
                        {
                            continue;
                        }

                        var entry = InspectHidInterface(devicePath);
                        if (entry != null)
                        {
                            entries.Add(entry);
                        }
                    }
                    finally
                    {
                        Marshal.FreeHGlobal(detailBuffer);
                    }
                }
            }
            finally
            {
                Win32Native.SetupDiDestroyDeviceInfoList(infoSet);
            }

            return entries;
        }

        public static SafeFileHandle OpenHidForQuery(string devicePath, uint desiredAccess)
        {
            return Win32Native.CreateFileW(
                devicePath,
                desiredAccess,
                Win32Native.FILE_SHARE_READ | Win32Native.FILE_SHARE_WRITE,
                IntPtr.Zero,
                Win32Native.OPEN_EXISTING,
                0,
                IntPtr.Zero);
        }

        private static HidInterfaceEntry InspectHidInterface(string devicePath)
        {
            using (SafeFileHandle handle = OpenHidForQuery(devicePath, 0))
            {
                if (handle == null || handle.IsInvalid)
                {
                    return null;
                }

                var attrs = new Win32Native.HIDD_ATTRIBUTES();
                attrs.Size = (uint)Marshal.SizeOf(typeof(Win32Native.HIDD_ATTRIBUTES));
                if (!Win32Native.HidD_GetAttributes(handle, ref attrs))
                {
                    return null;
                }

                var entry = new HidInterfaceEntry
                {
                    DevicePath = devicePath,
                    VendorId = attrs.VendorID,
                    ProductId = attrs.ProductID,
                    VersionNumber = attrs.VersionNumber,
                    ProductString = ReadHidString(Win32Native.HidD_GetProductString, handle),
                    ManufacturerString = ReadHidString(Win32Native.HidD_GetManufacturerString, handle),
                    SerialString = ReadHidString(Win32Native.HidD_GetSerialNumberString, handle)
                };

                IntPtr preparsedData;
                if (Win32Native.HidD_GetPreparsedData(handle, out preparsedData))
                {
                    try
                    {
                        Win32Native.HIDP_CAPS caps;
                        if (Win32Native.HidP_GetCaps(preparsedData, out caps) == Win32Native.HIDP_STATUS_SUCCESS)
                        {
                            entry.UsagePage = caps.UsagePage;
                            entry.Usage = caps.Usage;
                            entry.InputReportLength = caps.InputReportByteLength;
                            entry.OutputReportLength = caps.OutputReportByteLength;
                            entry.FeatureReportLength = caps.FeatureReportByteLength;
                            entry.NumberFeatureValueCaps = caps.NumberFeatureValueCaps;
                        }
                    }
                    finally
                    {
                        Win32Native.HidD_FreePreparsedData(preparsedData);
                    }
                }

                return entry;
            }
        }

        private delegate bool HidStringGetter(SafeFileHandle handle, StringBuilder sb, int bufferLength);

        private static string ReadHidString(HidStringGetter getter, SafeFileHandle handle)
        {
            var sb = new StringBuilder(256);
            try
            {
                if (getter(handle, sb, sb.Capacity * 2))
                {
                    string s = sb.ToString().Trim('\0', ' ');
                    return string.IsNullOrWhiteSpace(s) ? null : s;
                }
            }
            catch
            {
                // Ignore devices that fail string descriptors
            }
            return null;
        }
    }

    public sealed class StandardHidBatteryProvider : IBatteryProvider
    {
        public string ProviderKey => "standard_hid";
        public string Name => "標準 USB HID";

        private const ushort LogitechVendorId = 0x046D;

        public IList<DeviceBatteryInfo> QueryDevices()
        {
            var results = new List<DeviceBatteryInfo>();
            var interfaces = PollScanCache.GetHidInterfaces();
            var seenIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            DateTime now = DateTime.Now;

            foreach (var entry in interfaces)
            {
                if (entry.VendorId == LogitechVendorId && entry.UsagePage >= 0xFF00)
                {
                    continue;
                }

                if (entry.FeatureReportLength == 0 || entry.NumberFeatureValueCaps == 0)
                {
                    continue;
                }

                int? percent = TryReadStandardHidBattery(entry);
                if (!percent.HasValue)
                {
                    continue;
                }

                string stableId = BuildStableId(entry);
                if (!seenIds.Add(stableId))
                {
                    continue;
                }

                string displayName = BuildDisplayName(entry);
                DeviceCategory category = DeviceBatteryInfo.InferCategory(displayName, entry.UsagePage, entry.Usage);
                if (category == DeviceCategory.Mouse &&
                    !displayName.EndsWith("-USB", StringComparison.OrdinalIgnoreCase) &&
                    displayName.IndexOf("USB", StringComparison.OrdinalIgnoreCase) < 0)
                {
                    displayName += "-USB";
                }

                results.Add(new DeviceBatteryInfo
                {
                    Id = stableId,
                    DefaultName = displayName,
                    ConnectionType = DeviceConnectionType.StandardHid,
                    Category = category,
                    BatteryPercent = percent.Value,
                    IsCharging = false,
                    IsSleeping = false,
                    LastUpdated = now,
                    ProviderName = Name,
                    ExtraInfo = string.Format("VID:{0:X4} PID:{1:X4}", entry.VendorId, entry.ProductId)
                });
            }

            return results;
        }

        public IList<DiagnosticDeviceEntry> CollectDiagnostics()
        {
            var interfaces = PollScanCache.GetHidInterfaces();
            var list = new List<DiagnosticDeviceEntry>();
            var dedup = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            foreach (var entry in interfaces)
            {
                string key = string.Format("{0:X4}:{1:X4}:{2:X4}:{3:X4}", entry.VendorId, entry.ProductId, entry.UsagePage, entry.Usage);
                if (!dedup.Add(key))
                {
                    continue;
                }

                string name = BuildDisplayName(entry);
                string batteryNote = "無標準電量 Feature";
                if (entry.VendorId == LogitechVendorId && entry.UsagePage == 0xFF00)
                {
                    batteryNote = "由羅技 HID++ 協定偵測";
                }
                else if (entry.FeatureReportLength > 0 && entry.NumberFeatureValueCaps > 0)
                {
                    int? p = TryReadStandardHidBattery(entry);
                    if (p.HasValue)
                    {
                        batteryNote = p.Value + "%";
                    }
                }

                string details = string.Format("In={0}B Out={1}B Feat={2}B", entry.InputReportLength, entry.OutputReportLength, entry.FeatureReportLength);
                if (!string.IsNullOrWhiteSpace(entry.ManufacturerString))
                {
                    details += " | 廠商: " + entry.ManufacturerString;
                }

                list.Add(new DiagnosticDeviceEntry
                {
                    Source = "USB HID",
                    Name = name,
                    VendorId = string.Format("0x{0:X4}", entry.VendorId),
                    ProductId = string.Format("0x{0:X4}", entry.ProductId),
                    UsagePage = string.Format("0x{0:X4}", entry.UsagePage),
                    Usage = string.Format("0x{0:X4}", entry.Usage),
                    Details = details,
                    BatteryNote = batteryNote
                });
            }

            return list;
        }

        internal static int? TryReadBatteryForVidPid(
            ushort vendorId,
            ushort productId,
            IList<HidEnumerationHelper.HidInterfaceEntry> cachedInterfaces = null)
        {
            var interfaces = cachedInterfaces ?? PollScanCache.GetHidInterfaces();
            foreach (var entry in interfaces)
            {
                if (entry.VendorId != vendorId || entry.ProductId != productId)
                {
                    continue;
                }
                if (entry.FeatureReportLength == 0 || entry.NumberFeatureValueCaps == 0)
                {
                    continue;
                }

                int? pct = TryReadStandardHidBattery(entry);
                if (pct.HasValue)
                {
                    return pct.Value;
                }
            }
            return null;
        }

        internal static bool HasStandardBatteryFeatureCap(HidEnumerationHelper.HidInterfaceEntry entry)
        {
            if (entry == null || string.IsNullOrEmpty(entry.DevicePath) ||
                entry.FeatureReportLength == 0 || entry.NumberFeatureValueCaps == 0)
            {
                return false;
            }

            using (SafeFileHandle handle = HidEnumerationHelper.OpenHidForQuery(entry.DevicePath, 0))
            {
                if (handle == null || handle.IsInvalid)
                {
                    return false;
                }

                IntPtr preparsedData;
                if (!Win32Native.HidD_GetPreparsedData(handle, out preparsedData))
                {
                    return false;
                }

                try
                {
                    ushort capCount = entry.NumberFeatureValueCaps;
                    var caps = new Win32Native.HIDP_VALUE_CAPS[capCount];
                    if (Win32Native.HidP_GetValueCaps(Win32Native.HidP_Feature, caps, ref capCount, preparsedData) != Win32Native.HIDP_STATUS_SUCCESS)
                    {
                        return false;
                    }

                    for (int i = 0; i < capCount; i++)
                    {
                        ushort matchedUsage;
                        if (TryMatchBatteryUsage(caps[i], out matchedUsage))
                        {
                            return true;
                        }
                    }
                }
                finally
                {
                    Win32Native.HidD_FreePreparsedData(preparsedData);
                }
            }

            return false;
        }

        private static bool TryMatchBatteryUsage(Win32Native.HIDP_VALUE_CAPS cap, out ushort matchedUsage)
        {
            matchedUsage = 0;
            if (cap.UsagePage == 0x06)
            {
                if (CapContainsUsage(cap, 0x20))
                {
                    matchedUsage = 0x20;
                    return true;
                }
            }
            else if (cap.UsagePage == 0x85)
            {
                if (CapContainsUsage(cap, 0x66))
                {
                    matchedUsage = 0x66;
                    return true;
                }
                if (CapContainsUsage(cap, 0x65))
                {
                    matchedUsage = 0x65;
                    return true;
                }
            }
            return false;
        }

        private static bool CapContainsUsage(Win32Native.HIDP_VALUE_CAPS cap, ushort targetUsage)
        {
            if (cap.IsRange != 0)
            {
                return targetUsage >= cap.UsageMin && targetUsage <= cap.UsageMax;
            }
            return cap.Usage == targetUsage;
        }

        private static int? TryReadStandardHidBattery(HidEnumerationHelper.HidInterfaceEntry entry)
        {
            SafeFileHandle handle = HidEnumerationHelper.OpenHidForQuery(entry.DevicePath, Win32Native.GENERIC_READ);
            if (handle == null || handle.IsInvalid)
            {
                handle?.Dispose();
                handle = HidEnumerationHelper.OpenHidForQuery(entry.DevicePath, 0);
            }

            if (handle == null || handle.IsInvalid)
            {
                handle?.Dispose();
                return null;
            }

            using (handle)
            {
                IntPtr preparsedData;
                if (!Win32Native.HidD_GetPreparsedData(handle, out preparsedData))
                {
                    return null;
                }

                try
                {
                    ushort capCount = entry.NumberFeatureValueCaps;
                    var caps = new Win32Native.HIDP_VALUE_CAPS[capCount];
                    if (Win32Native.HidP_GetValueCaps(Win32Native.HidP_Feature, caps, ref capCount, preparsedData) != Win32Native.HIDP_STATUS_SUCCESS)
                    {
                        return null;
                    }

                    for (int i = 0; i < capCount; i++)
                    {
                        var cap = caps[i];
                        ushort usage;
                        if (!TryMatchBatteryUsage(cap, out usage))
                        {
                            continue;
                        }

                        byte[] report = new byte[entry.FeatureReportLength];
                        report[0] = cap.ReportID;

                        if (!Win32Native.HidD_GetFeature(handle, report, report.Length))
                        {
                            continue;
                        }

                        uint rawValue;
                        if (Win32Native.HidP_GetUsageValue(
                            Win32Native.HidP_Feature,
                            cap.UsagePage,
                            cap.LinkCollection,
                            usage,
                            out rawValue,
                            preparsedData,
                            report,
                            (uint)report.Length) != Win32Native.HIDP_STATUS_SUCCESS)
                        {
                            continue;
                        }

                        int min = cap.LogicalMin;
                        int max = cap.LogicalMax;
                        int percent;
                        if (max > min && max != 100)
                        {
                            percent = (int)Math.Round(((double)rawValue - min) * 100.0 / (max - min));
                        }
                        else
                        {
                            percent = (int)rawValue;
                        }

                        if (percent >= 0 && percent <= 100)
                        {
                            return percent;
                        }
                    }
                }
                finally
                {
                    Win32Native.HidD_FreePreparsedData(preparsedData);
                }
            }

            return null;
        }

        private static string BuildStableId(HidEnumerationHelper.HidInterfaceEntry entry)
        {
            if (!string.IsNullOrEmpty(entry.SerialString))
            {
                return string.Format("hid:{0:X4}:{1:X4}:{2}", entry.VendorId, entry.ProductId, entry.SerialString);
            }
            return string.Format("hid:{0:X4}:{1:X4}", entry.VendorId, entry.ProductId);
        }

        private static string BuildDisplayName(HidEnumerationHelper.HidInterfaceEntry entry)
        {
            string mfg = entry.ManufacturerString ?? string.Empty;
            string prod = entry.ProductString ?? string.Empty;

            if (!string.IsNullOrWhiteSpace(prod))
            {
                if (!string.IsNullOrWhiteSpace(mfg) && !prod.StartsWith(mfg, StringComparison.OrdinalIgnoreCase))
                {
                    return (mfg + " " + prod).Trim();
                }
                return prod.Trim();
            }

            return string.Format("HID 裝置 ({0:X4}:{1:X4})", entry.VendorId, entry.ProductId);
        }
    }
}
