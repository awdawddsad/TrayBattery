using System;
using System.Collections.Generic;
using System.Globalization;
using TrayBattery.Models;
using TrayBattery.Native;

namespace TrayBattery.Providers
{
    public sealed class UsbPortDeviceCandidate
    {
        public string InstanceId { get; set; }
        public ushort VendorId { get; set; }
        public ushort ProductId { get; set; }
        public string SerialOrPortKey { get; set; }
        public string DisplayName { get; set; }
        public DeviceCategory Category { get; set; }
        public bool IsSystemOrHubDevice { get; set; }
        public string StatusHint { get; set; }
    }

    public static class UsbDeviceScanner
    {
        private const ushort LogitechVendorId = 0x046D;

        public static List<UsbPortDeviceCandidate> ScanConnectedUsbDevices(bool includeHidProbe = true)
        {
            var candidates = new List<UsbPortDeviceCandidate>();
            char[] buffer = PollScanCache.GetPresentDeviceIdList();
            if (buffer == null)
            {
                return candidates;
            }

            HashSet<uint> hidBatterySet = null;
            if (includeHidProbe)
            {
                hidBatterySet = new HashSet<uint>();
                try
                {
                    var hidEntries = PollScanCache.GetHidInterfaces();
                    foreach (var hid in hidEntries)
                    {
                        if (hid.VendorId != LogitechVendorId &&
                            hid.FeatureReportLength > 0 &&
                            hid.NumberFeatureValueCaps > 0)
                        {
                            hidBatterySet.Add(((uint)hid.VendorId << 16) | hid.ProductId);
                        }
                    }
                }
                catch
                {
                    // Keep PnP USB scan working even if raw HID interface enumeration is restricted
                }
            }

            foreach (string instanceId in PnpDeviceHelper.SplitMultiSz(buffer))
            {
                if (!IsPhysicalUsbPortNode(instanceId))
                {
                    continue;
                }

                ushort vid;
                ushort pid;
                string serialKey;
                if (!TryParseUsbInstanceId(instanceId, out vid, out pid, out serialKey))
                {
                    continue;
                }

                uint devInst;
                if (Win32Native.CM_Locate_DevNodeW(out devInst, instanceId, 0) != Win32Native.CR_SUCCESS)
                {
                    continue;
                }

                string busDesc = PnpDeviceHelper.ReadStringProperty(devInst, Win32Native.DEVPKEY_Device_BusReportedDeviceDesc);
                string friendlyName = PnpDeviceHelper.ReadStringProperty(devInst, Win32Native.DEVPKEY_Device_FriendlyName);
                string deviceDesc = PnpDeviceHelper.ReadStringProperty(devInst, Win32Native.DEVPKEY_Device_DeviceDesc);
                string manufacturer = PnpDeviceHelper.ReadStringProperty(devInst, Win32Native.DEVPKEY_Device_Manufacturer);

                string displayName = PickBestUsbName(busDesc, friendlyName, deviceDesc, vid, pid);
                DeviceCategory category = DeviceBatteryInfo.InferCategory(displayName);
                bool hasStdHid = hidBatterySet != null && hidBatterySet.Contains(((uint)vid << 16) | pid);
                bool isSystemOrHub = IsSystemOrHub(displayName, deviceDesc, manufacturer);

                string statusHint;
                if (vid == LogitechVendorId)
                {
                    statusHint = "羅技裝置（支援 HID++ 自動偵測）";
                }
                else if (hasStdHid)
                {
                    statusHint = "支援標準 HID 電量回報";
                }
                else if (category == DeviceCategory.Gamepad &&
                         displayName.IndexOf("Xbox", StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    statusHint = "支援 XInput 電量／USB 狀態";
                }
                else
                {
                    statusHint = "可加入（僅監控 USB 連線狀態）";
                }

                candidates.Add(new UsbPortDeviceCandidate
                {
                    InstanceId = instanceId,
                    VendorId = vid,
                    ProductId = pid,
                    SerialOrPortKey = serialKey,
                    DisplayName = displayName,
                    Category = category,
                    IsSystemOrHubDevice = isSystemOrHub,
                    StatusHint = statusHint
                });
            }

            candidates.Sort((a, b) =>
            {
                int sysCmp = a.IsSystemOrHubDevice.CompareTo(b.IsSystemOrHubDevice);
                if (sysCmp != 0) return sysCmp;
                return string.Compare(a.DisplayName, b.DisplayName, StringComparison.CurrentCultureIgnoreCase);
            });

            return candidates;
        }

        private static bool IsPhysicalUsbPortNode(string instanceId)
        {
            if (string.IsNullOrEmpty(instanceId)) return false;
            if (!instanceId.StartsWith("USB\\VID_", StringComparison.OrdinalIgnoreCase)) return false;
            if (instanceId.IndexOf("&MI_", StringComparison.OrdinalIgnoreCase) >= 0) return false;
            if (instanceId.IndexOf("&IG_", StringComparison.OrdinalIgnoreCase) >= 0) return false;
            if (instanceId.IndexOf("&LAMPARRAY", StringComparison.OrdinalIgnoreCase) >= 0) return false;
            return true;
        }

        private static bool TryParseUsbInstanceId(string instanceId, out ushort vid, out ushort pid, out string serialKey)
        {
            vid = 0;
            pid = 0;
            serialKey = "usb";

            string[] parts = instanceId.Split('\\');
            if (parts.Length < 3) return false;

            string vp = parts[1];
            int vidIdx = vp.IndexOf("VID_", StringComparison.OrdinalIgnoreCase);
            int pidIdx = vp.IndexOf("PID_", StringComparison.OrdinalIgnoreCase);
            if (vidIdx < 0 || pidIdx < 0 || vidIdx + 8 > vp.Length || pidIdx + 8 > vp.Length)
            {
                return false;
            }

            if (!ushort.TryParse(vp.Substring(vidIdx + 4, 4), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out vid))
            {
                return false;
            }
            if (!ushort.TryParse(vp.Substring(pidIdx + 4, 4), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out pid))
            {
                return false;
            }

            serialKey = string.IsNullOrWhiteSpace(parts[2]) ? "usb" : parts[2].Trim();
            return true;
        }

        private static string PickBestUsbName(string busDesc, string friendlyName, string deviceDesc, ushort vid, ushort pid)
        {
            bool busGeneric = IsGenericUsbLabel(busDesc);
            bool fnGeneric = IsGenericUsbLabel(friendlyName);

            if (!string.IsNullOrWhiteSpace(friendlyName) && !fnGeneric && busGeneric)
            {
                return friendlyName.Trim();
            }
            if (!string.IsNullOrWhiteSpace(busDesc) && !busGeneric)
            {
                return busDesc.Trim();
            }
            if (!string.IsNullOrWhiteSpace(friendlyName) && !fnGeneric)
            {
                return friendlyName.Trim();
            }
            if (!string.IsNullOrWhiteSpace(deviceDesc) && !IsGenericUsbLabel(deviceDesc))
            {
                return deviceDesc.Trim();
            }
            if (!string.IsNullOrWhiteSpace(busDesc))
            {
                return busDesc.Trim();
            }
            if (!string.IsNullOrWhiteSpace(deviceDesc))
            {
                return deviceDesc.Trim();
            }
            return string.Format("USB 裝置 ({0:X4}:{1:X4})", vid, pid);
        }

        private static bool IsGenericUsbLabel(string name)
        {
            if (string.IsNullOrWhiteSpace(name)) return true;
            string lower = name.Trim().ToLowerInvariant();
            return lower == "usb receiver" ||
                   lower == "usb composite device" ||
                   lower == "usb input device" ||
                   lower == "generic usb hub" ||
                   lower == "usb root hub" ||
                   lower == "usb mass storage device";
        }

        private static bool IsSystemOrHub(string displayName, string deviceDesc, string manufacturer)
        {
            string combined = ((displayName ?? "") + " " + (deviceDesc ?? "") + " " + (manufacturer ?? "")).ToLowerInvariant();
            return combined.Contains("bluetooth radio") ||
                   combined.Contains("bluetooth adapter") ||
                   combined.Contains("root hub") ||
                   combined.Contains("generic usb hub") ||
                   combined.Contains("usb hub") ||
                   combined.Contains("host controller") ||
                   string.Equals(displayName, "USB Composite Device", StringComparison.OrdinalIgnoreCase);
        }
    }
}
