using System.Collections.Generic;
using System.Runtime.Serialization;

namespace TrayBattery.Models
{
    [DataContract]
    public sealed class CustomHidProtocolRuleFile
    {
        [DataMember]
        public List<CustomHidProtocolRule> Rules { get; set; } = new List<CustomHidProtocolRule>();
    }

    [DataContract]
    public sealed class CustomHidProtocolRule
    {
        [DataMember]
        public string Name { get; set; } = string.Empty;

        [DataMember]
        public string VendorIdHex { get; set; } = string.Empty;

        [DataMember]
        public string ProductIdHex { get; set; } = string.Empty;

        [DataMember]
        public string UsagePageHex { get; set; } = string.Empty;

        [DataMember]
        public string UsageHex { get; set; } = string.Empty;

        [DataMember]
        public DeviceCategory Category { get; set; } = DeviceCategory.Mouse;

        /// <summary>
        /// "OutputInput" (WriteFile + ReadFile), "Feature" (HidD_SetFeature + HidD_GetFeature), or "InputOnly" (ReadFile only).
        /// </summary>
        [DataMember]
        public string Transport { get; set; } = "OutputInput";

        [DataMember]
        public string RequestHex { get; set; } = string.Empty;

        [DataMember]
        public string ExpectedHeaderHex { get; set; } = string.Empty;

        [DataMember]
        public int BatteryByteIndex { get; set; } = -1;

        [DataMember]
        public string BatteryMaskHex { get; set; } = "FF";

        [DataMember]
        public int BatteryMaxValue { get; set; } = 100;

        [DataMember]
        public int ChargingByteIndex { get; set; } = -1;

        [DataMember]
        public string ChargingBitMaskHex { get; set; } = "01";

        [DataMember]
        public int TimeoutMs { get; set; } = 180;

        [DataMember]
        public bool Enabled { get; set; } = true;
    }
}
