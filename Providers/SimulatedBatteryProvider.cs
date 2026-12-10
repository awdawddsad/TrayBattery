using System;
using System.Collections.Generic;
using TrayBattery.Models;

namespace TrayBattery.Providers
{
    public sealed class SimulatedBatteryProvider : IBatteryProvider
    {
        public string ProviderKey => "simulated";
        public string Name => "示範裝置";

        public IList<DeviceBatteryInfo> QueryDevices()
        {
            DateTime now = DateTime.Now;
            return new List<DeviceBatteryInfo>
            {
                new DeviceBatteryInfo
                {
                    Id = "demo:mouse-usb",
                    DefaultName = "PRO X2 SUPERSTRIKE-USB",
                    ConnectionType = DeviceConnectionType.LogitechUsb,
                    Category = DeviceCategory.Mouse,
                    BatteryPercent = 92,
                    IsCharging = true,
                    IsSleeping = false,
                    LastUpdated = now,
                    ProviderName = Name,
                    ExtraInfo = "USB 連線充電中"
                },
                new DeviceBatteryInfo
                {
                    Id = "demo:mouse-wireless",
                    DefaultName = "PRO X2 SUPERSTRIKE",
                    ConnectionType = DeviceConnectionType.Logitech24G,
                    Category = DeviceCategory.Mouse,
                    BatteryPercent = 92,
                    IsCharging = false,
                    IsSleeping = true,
                    LastUpdated = now.AddMinutes(-1),
                    ProviderName = Name,
                    ExtraInfo = "最後已知電量"
                }
            };
        }

        public IList<DiagnosticDeviceEntry> CollectDiagnostics()
        {
            return new List<DiagnosticDeviceEntry>
            {
                new DiagnosticDeviceEntry
                {
                    Source = "Demo",
                    Name = "PRO X2 SUPERSTRIKE-USB (示範)",
                    VendorId = "0x046D",
                    ProductId = "0xC099",
                    UsagePage = "0xFF00",
                    Usage = "0x0002",
                    Details = "Simulated Logitech USB",
                    BatteryNote = "92%"
                }
            };
        }
    }
}
