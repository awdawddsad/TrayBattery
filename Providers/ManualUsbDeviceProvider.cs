using System;
using System.Collections.Generic;
using TrayBattery.Models;
using TrayBattery.Native;

namespace TrayBattery.Providers
{
    public sealed class ManualUsbDeviceProvider : IBatteryProvider
    {
        private readonly Func<IList<ManualUsbDeviceEntry>> _getEntries;

        public string ProviderKey => "manual_usb";
        public string Name => "手動 USB 設備";

        public ManualUsbDeviceProvider(Func<IList<ManualUsbDeviceEntry>> getEntries)
        {
            _getEntries = getEntries;
        }

        public IList<DeviceBatteryInfo> QueryDevices()
        {
            var results = new List<DeviceBatteryInfo>();
            IList<ManualUsbDeviceEntry> entries = _getEntries != null ? _getEntries() : null;
            if (entries == null || entries.Count == 0)
            {
                return results;
            }

            List<UsbPortDeviceCandidate> connected = UsbDeviceScanner.ScanConnectedUsbDevices(includeHidProbe: false);
            IList<HidEnumerationHelper.HidInterfaceEntry> hidInterfaces = PollScanCache.GetHidInterfaces();
            var usedXInputSlots = new HashSet<uint>();
            DateTime now = DateTime.Now;

            foreach (var entry in entries)
            {
                if (entry == null || string.IsNullOrEmpty(entry.Id)) continue;

                UsbPortDeviceCandidate matched = FindMatchingCandidate(entry, connected);
                if (matched == null)
                {
                    results.Add(new DeviceBatteryInfo
                    {
                        Id = entry.Id,
                        DefaultName = entry.DefaultName,
                        ConnectionType = DeviceConnectionType.ManualUsb,
                        Category = entry.Category,
                        BatteryPercent = null,
                        IsCharging = false,
                        IsSleeping = true,
                        LastUpdated = now,
                        ProviderName = Name,
                        ExtraInfo = "USB 已拔除"
                    });
                    continue;
                }

                int? percent = null;
                bool isCharging = false;
                string extra = "USB 已連線（無標準電量介面）";

                try
                {
                    percent = StandardHidBatteryProvider.TryReadBatteryForVidPid(entry.VendorId, entry.ProductId, hidInterfaces);
                    if (percent.HasValue)
                    {
                        extra = "HID 標準電量";
                    }
                }
                catch
                {
                    // Ignore HID read errors on non-battery devices
                }

                if (!percent.HasValue && IsGamepadCandidate(entry, matched))
                {
                    int? xinputPct;
                    bool xinputWired;
                    if (TryReadXInputBattery(usedXInputSlots, out xinputPct, out xinputWired))
                    {
                        percent = xinputPct;
                        isCharging = false;
                        extra = xinputWired ? "XInput 有線連線" : "XInput 無線電量";
                    }
                }

                results.Add(new DeviceBatteryInfo
                {
                    Id = entry.Id,
                    DefaultName = entry.DefaultName,
                    ConnectionType = DeviceConnectionType.ManualUsb,
                    Category = entry.Category,
                    BatteryPercent = percent,
                    IsCharging = isCharging,
                    IsSleeping = false,
                    LastUpdated = now,
                    ProviderName = Name,
                    ExtraInfo = extra
                });
            }

            return results;
        }

        public IList<DiagnosticDeviceEntry> CollectDiagnostics()
        {
            return new List<DiagnosticDeviceEntry>();
        }

        private static UsbPortDeviceCandidate FindMatchingCandidate(ManualUsbDeviceEntry entry, List<UsbPortDeviceCandidate> connected)
        {
            for (int i = 0; i < connected.Count; i++)
            {
                if (!string.IsNullOrEmpty(entry.InstanceId) &&
                    string.Equals(connected[i].InstanceId, entry.InstanceId, StringComparison.OrdinalIgnoreCase))
                {
                    return connected[i];
                }
            }

            for (int i = 0; i < connected.Count; i++)
            {
                if (connected[i].VendorId == entry.VendorId && connected[i].ProductId == entry.ProductId)
                {
                    return connected[i];
                }
            }

            return null;
        }

        private static bool IsGamepadCandidate(ManualUsbDeviceEntry entry, UsbPortDeviceCandidate candidate)
        {
            // Exclude Sony controllers handled natively by SonyGamepadProvider to avoid borrowing another Xbox slot
            if (entry.VendorId == 0x054C) return false;
            if (entry.Category == DeviceCategory.Gamepad) return true;
            string name = (entry.DefaultName ?? "") + " " + (candidate.DisplayName ?? "");
            return name.IndexOf("Xbox", StringComparison.OrdinalIgnoreCase) >= 0 ||
                   name.IndexOf("Controller", StringComparison.OrdinalIgnoreCase) >= 0;
        }

        private static bool TryReadXInputBattery(HashSet<uint> usedSlots, out int? percent, out bool isWired)
        {
            percent = null;
            isWired = false;
            try
            {
                for (uint userIndex = 0; userIndex < 4; userIndex++)
                {
                    if (usedSlots != null && usedSlots.Contains(userIndex))
                    {
                        continue;
                    }

                    Win32Native.XINPUT_BATTERY_INFORMATION info;
                    if (Win32Native.XInputGetBatteryInformation(userIndex, Win32Native.BATTERY_DEVTYPE_GAMEPAD, out info) != 0)
                    {
                        continue;
                    }

                    if (info.BatteryType == Win32Native.BATTERY_TYPE_DISCONNECTED)
                    {
                        continue;
                    }

                    if (info.BatteryType == Win32Native.BATTERY_TYPE_WIRED)
                    {
                        usedSlots?.Add(userIndex);
                        isWired = true;
                        percent = null;
                        return true;
                    }

                    if (info.BatteryType == Win32Native.BATTERY_TYPE_ALKALINE ||
                        info.BatteryType == Win32Native.BATTERY_TYPE_NIMH)
                    {
                        switch (info.BatteryLevel)
                        {
                            case Win32Native.BATTERY_LEVEL_FULL:
                                usedSlots?.Add(userIndex);
                                percent = 100;
                                return true;
                            case Win32Native.BATTERY_LEVEL_MEDIUM:
                                usedSlots?.Add(userIndex);
                                percent = 65;
                                return true;
                            case Win32Native.BATTERY_LEVEL_LOW:
                                usedSlots?.Add(userIndex);
                                percent = 30;
                                return true;
                            case Win32Native.BATTERY_LEVEL_EMPTY:
                                usedSlots?.Add(userIndex);
                                percent = 5;
                                return true;
                        }
                    }
                }
            }
            catch
            {
                // xinput1_4.dll unavailable on older systems
            }
            return false;
        }
    }
}
