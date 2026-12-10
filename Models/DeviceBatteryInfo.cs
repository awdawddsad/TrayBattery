using System;

namespace TrayBattery.Models
{
    public enum DeviceConnectionType
    {
        Bluetooth,
        Logitech24G,
        LogitechUsb,
        StandardHid,
        ManualUsb,
        Simulated,
        RazerWireless,
        SonyGamepad,
        GamingHeadset,
        CustomHid,
        AsusRog,
        Wireless24G
    }

    public enum DeviceCategory
    {
        Mouse,
        Keyboard,
        Headset,
        Gamepad,
        Other
    }

    public sealed class DeviceBatteryInfo
    {
        public string Id { get; set; }
        public string DefaultName { get; set; }
        public DeviceConnectionType ConnectionType { get; set; }
        public DeviceCategory Category { get; set; }
        public int? BatteryPercent { get; set; }
        public bool IsCharging { get; set; }
        public bool IsSleeping { get; set; }
        public DateTime LastUpdated { get; set; }
        public string ProviderName { get; set; }
        public string ExtraInfo { get; set; }

        public DeviceBatteryInfo Clone()
        {
            return new DeviceBatteryInfo
            {
                Id = Id,
                DefaultName = DefaultName,
                ConnectionType = ConnectionType,
                Category = Category,
                BatteryPercent = BatteryPercent,
                IsCharging = IsCharging,
                IsSleeping = IsSleeping,
                LastUpdated = LastUpdated,
                ProviderName = ProviderName,
                ExtraInfo = ExtraInfo
            };
        }

        public static string GetConnectionDisplayName(DeviceConnectionType type)
        {
            switch (type)
            {
                case DeviceConnectionType.Bluetooth:
                    return "藍牙";
                case DeviceConnectionType.Logitech24G:
                    return "羅技 2.4G";
                case DeviceConnectionType.LogitechUsb:
                    return "USB";
                case DeviceConnectionType.StandardHid:
                    return "USB HID";
                case DeviceConnectionType.ManualUsb:
                    return "USB 設備";
                case DeviceConnectionType.Simulated:
                    return "示範模式";
                case DeviceConnectionType.RazerWireless:
                    return "雷蛇 2.4G";
                case DeviceConnectionType.SonyGamepad:
                    return "PS 手把";
                case DeviceConnectionType.GamingHeadset:
                    return "電競耳機 2.4G";
                case DeviceConnectionType.CustomHid:
                    return "自訂協定";
                case DeviceConnectionType.AsusRog:
                    return "ASUS ROG";
                case DeviceConnectionType.Wireless24G:
                    return "2.4G 無線";
                default:
                    return "無線";
            }
        }

        public static string GetCategoryDisplayName(DeviceCategory category)
        {
            switch (category)
            {
                case DeviceCategory.Mouse:
                    return "滑鼠";
                case DeviceCategory.Keyboard:
                    return "鍵盤";
                case DeviceCategory.Headset:
                    return "耳機";
                case DeviceCategory.Gamepad:
                    return "手把";
                default:
                    return "外設";
            }
        }

        public static DeviceCategory InferCategory(string name, ushort usagePage = 0, ushort usage = 0)
        {
            if (usagePage == 0x01)
            {
                if (usage == 0x02) return DeviceCategory.Mouse;
                if (usage == 0x06 || usage == 0x07) return DeviceCategory.Keyboard;
                if (usage == 0x04 || usage == 0x05) return DeviceCategory.Gamepad;
            }
            if (usagePage == 0x0C)
            {
                return DeviceCategory.Headset;
            }

            if (string.IsNullOrWhiteSpace(name))
            {
                return DeviceCategory.Other;
            }

            string lower = name.ToLowerInvariant();
            if (lower.Contains("mouse") || lower.Contains("superlight") || lower.Contains("viper") ||
                lower.Contains("deathadder") || lower.Contains("basilisk") || lower.Contains("master") ||
                lower.Contains("anywhere") || lower.Contains("lift") || lower.Contains("g304") ||
                lower.Contains("g305") || lower.Contains("g502") || lower.Contains("g703") ||
                lower.Contains("g903") || lower.Contains("pro x") || lower.Contains("滑鼠"))
            {
                return DeviceCategory.Mouse;
            }

            if (lower.Contains("keyboard") || lower.Contains("keychron") || lower.Contains("kbd") ||
                lower.Contains("g913") || lower.Contains("g915") || lower.Contains("k380") ||
                lower.Contains("k780") || lower.Contains("mx keys") || lower.Contains("rs6") ||
                lower.Contains("鍵盤"))
            {
                return DeviceCategory.Keyboard;
            }

            if (lower.Contains("headset") || lower.Contains("headphone") || lower.Contains("earbuds") ||
                lower.Contains("airpods") || lower.Contains("buds") || lower.Contains("wh-") ||
                lower.Contains("wf-") || lower.Contains("qc") || lower.Contains("audio") ||
                lower.Contains("g733") || lower.Contains("g535") || lower.Contains("arctis") ||
                lower.Contains("hyperx") || lower.Contains("cloud") || lower.Contains("microphone") ||
                lower.Contains("mic") || lower.Contains("耳機"))
            {
                return DeviceCategory.Headset;
            }

            if (lower.Contains("xbox") || lower.Contains("dualsense") || lower.Contains("dualshock") ||
                lower.Contains("controller") || lower.Contains("gamepad") || lower.Contains("手把"))
            {
                return DeviceCategory.Gamepad;
            }

            return DeviceCategory.Other;
        }
    }
}
