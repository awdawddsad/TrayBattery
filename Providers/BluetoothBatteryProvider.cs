using System;
using System.Collections.Generic;
using System.Text;
using TrayBattery.Models;
using TrayBattery.Native;

namespace TrayBattery.Providers
{
    public sealed class BluetoothBatteryProvider : IBatteryProvider
    {
        public string ProviderKey => "bluetooth";
        public string Name => "藍牙通用";

        private sealed class BluetoothNodeInfo
        {
            public string DeviceId;
            public string FriendlyName;
            public string DeviceDesc;
            public string ContainerId;
            public string BluetoothAddress;
            public int? BatteryPercent;
            public bool? IsConnected;
        }

        public IList<DeviceBatteryInfo> QueryDevices()
        {
            var nodes = EnumerateBluetoothNodes();
            var grouped = GroupByContainerOrAddress(nodes);
            var results = new List<DeviceBatteryInfo>();
            DateTime now = DateTime.Now;

            foreach (var group in grouped)
            {
                string bestName = null;
                int? battery = null;
                bool? connected = null;
                string btAddr = null;
                string stableKey = null;

                foreach (var node in group)
                {
                    if (string.IsNullOrEmpty(stableKey))
                    {
                        stableKey = !string.IsNullOrEmpty(node.ContainerId)
                            ? node.ContainerId
                            : (!string.IsNullOrEmpty(node.BluetoothAddress) ? node.BluetoothAddress : node.DeviceId);
                    }

                    if (!string.IsNullOrWhiteSpace(node.FriendlyName) &&
                        (bestName == null || !IsGenericBluetoothName(node.FriendlyName)))
                    {
                        bestName = node.FriendlyName.Trim();
                    }
                    else if (bestName == null && !string.IsNullOrWhiteSpace(node.DeviceDesc))
                    {
                        bestName = node.DeviceDesc.Trim();
                    }

                    if (!string.IsNullOrWhiteSpace(node.BluetoothAddress))
                    {
                        btAddr = node.BluetoothAddress;
                    }

                    if (node.BatteryPercent.HasValue && node.BatteryPercent.Value >= 0 && node.BatteryPercent.Value <= 100)
                    {
                        battery = node.BatteryPercent.Value;
                    }

                    if (node.IsConnected.HasValue)
                    {
                        if (!connected.HasValue || node.IsConnected.Value)
                        {
                            connected = node.IsConnected.Value;
                        }
                    }
                }

                if (!battery.HasValue)
                {
                    continue;
                }

                if (string.IsNullOrWhiteSpace(bestName))
                {
                    bestName = "藍牙裝置";
                }

                bool isSleeping = connected.HasValue && !connected.Value;

                results.Add(new DeviceBatteryInfo
                {
                    Id = "bt:" + stableKey,
                    DefaultName = bestName,
                    ConnectionType = DeviceConnectionType.Bluetooth,
                    Category = DeviceBatteryInfo.InferCategory(bestName),
                    BatteryPercent = battery.Value,
                    IsCharging = false,
                    IsSleeping = isSleeping,
                    LastUpdated = now,
                    ProviderName = Name,
                    ExtraInfo = string.IsNullOrEmpty(btAddr) ? "Windows 系統快取" : "MAC: " + btAddr
                });
            }

            return results;
        }

        public IList<DiagnosticDeviceEntry> CollectDiagnostics()
        {
            var nodes = EnumerateBluetoothNodes();
            var grouped = GroupByContainerOrAddress(nodes);
            var list = new List<DiagnosticDeviceEntry>();

            foreach (var group in grouped)
            {
                string name = null;
                string addr = null;
                string container = null;
                int? battery = null;
                bool? connected = null;

                foreach (var node in group)
                {
                    if (string.IsNullOrWhiteSpace(name) || !IsGenericBluetoothName(node.FriendlyName))
                    {
                        if (!string.IsNullOrWhiteSpace(node.FriendlyName))
                        {
                            name = node.FriendlyName.Trim();
                        }
                    }
                    if (string.IsNullOrWhiteSpace(name) && !string.IsNullOrWhiteSpace(node.DeviceDesc))
                    {
                        name = node.DeviceDesc.Trim();
                    }
                    if (!string.IsNullOrWhiteSpace(node.BluetoothAddress)) addr = node.BluetoothAddress;
                    if (!string.IsNullOrWhiteSpace(node.ContainerId)) container = node.ContainerId;
                    if (node.BatteryPercent.HasValue) battery = node.BatteryPercent;
                    if (node.IsConnected.HasValue)
                    {
                        connected = (!connected.HasValue || node.IsConnected.Value) ? node.IsConnected.Value : connected;
                    }
                }

                string stateText = connected.HasValue ? (connected.Value ? "已連線" : "未連線/休眠") : "狀態未知";
                string batteryText = battery.HasValue ? battery.Value + "%" : "無電量屬性";

                list.Add(new DiagnosticDeviceEntry
                {
                    Source = "Bluetooth",
                    Name = string.IsNullOrWhiteSpace(name) ? "(未命名藍牙裝置)" : name,
                    VendorId = "-",
                    ProductId = "-",
                    UsagePage = "-",
                    Usage = "-",
                    Details = (string.IsNullOrEmpty(addr) ? "" : "MAC=" + addr + " ") +
                              (string.IsNullOrEmpty(container) ? "" : "Container=" + container) + " [" + stateText + "]",
                    BatteryNote = batteryText
                });
            }

            return list;
        }

        private static List<List<BluetoothNodeInfo>> GroupByContainerOrAddress(List<BluetoothNodeInfo> nodes)
        {
            var groups = new Dictionary<string, List<BluetoothNodeInfo>>(StringComparer.OrdinalIgnoreCase);
            foreach (var node in nodes)
            {
                string key = !string.IsNullOrEmpty(node.ContainerId)
                    ? "c:" + node.ContainerId
                    : (!string.IsNullOrEmpty(node.BluetoothAddress) ? "a:" + node.BluetoothAddress : "d:" + node.DeviceId);

                List<BluetoothNodeInfo> bucket;
                if (!groups.TryGetValue(key, out bucket))
                {
                    bucket = new List<BluetoothNodeInfo>();
                    groups[key] = bucket;
                }
                bucket.Add(node);
            }
            return new List<List<BluetoothNodeInfo>>(groups.Values);
        }

        private static bool IsGenericBluetoothName(string name)
        {
            if (string.IsNullOrWhiteSpace(name)) return true;
            string lower = name.ToLowerInvariant();
            return lower.Contains("generic") ||
                   lower.Contains("battery service") ||
                   lower.Contains("device information") ||
                   lower.Contains("avrcp") ||
                   lower.Contains("hands-free") ||
                   lower.Contains("hid-compliant");
        }

        private static List<BluetoothNodeInfo> EnumerateBluetoothNodes()
        {
            var result = new List<BluetoothNodeInfo>();
            char[] buffer = PollScanCache.GetPresentDeviceIdList();
            if (buffer == null)
            {
                return result;
            }

            foreach (string deviceId in PnpDeviceHelper.SplitMultiSz(buffer))
            {
                if (!IsBluetoothPeripheralNode(deviceId))
                {
                    continue;
                }

                uint devInst;
                if (Win32Native.CM_Locate_DevNodeW(out devInst, deviceId, 0) != Win32Native.CR_SUCCESS)
                {
                    continue;
                }

                var node = new BluetoothNodeInfo
                {
                    DeviceId = deviceId,
                    FriendlyName = PnpDeviceHelper.ReadStringProperty(devInst, Win32Native.DEVPKEY_Device_FriendlyName),
                    DeviceDesc = PnpDeviceHelper.ReadStringProperty(devInst, Win32Native.DEVPKEY_Device_DeviceDesc),
                    ContainerId = PnpDeviceHelper.ReadGuidProperty(devInst, Win32Native.DEVPKEY_Device_ContainerId),
                    BluetoothAddress = PnpDeviceHelper.ReadStringProperty(devInst, Win32Native.DEVPKEY_Bluetooth_DeviceAddress),
                    BatteryPercent = PnpDeviceHelper.ReadBatteryProperty(devInst, Win32Native.DEVPKEY_Bluetooth_Battery),
                    IsConnected = PnpDeviceHelper.ReadBoolProperty(devInst, Win32Native.DEVPKEY_Device_IsConnected)
                };

                result.Add(node);
            }

            return result;
        }

        private static bool IsBluetoothPeripheralNode(string deviceId)
        {
            if (string.IsNullOrEmpty(deviceId)) return false;
            return deviceId.StartsWith("BTHENUM\\", StringComparison.OrdinalIgnoreCase) ||
                   deviceId.StartsWith("BTHLE\\", StringComparison.OrdinalIgnoreCase) ||
                   deviceId.StartsWith("BTHLEDEVICE\\", StringComparison.OrdinalIgnoreCase);
        }
    }
}
