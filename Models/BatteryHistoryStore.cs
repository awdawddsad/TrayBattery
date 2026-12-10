using System.Collections.Generic;
using System.Runtime.Serialization;

namespace TrayBattery.Models
{
    [DataContract]
    public sealed class BatterySample
    {
        [DataMember]
        public long UnixSeconds { get; set; }

        [DataMember]
        public int Percent { get; set; }

        [DataMember]
        public bool IsCharging { get; set; }

        public BatterySample Clone()
        {
            return new BatterySample
            {
                UnixSeconds = UnixSeconds,
                Percent = Percent,
                IsCharging = IsCharging
            };
        }
    }

    [DataContract]
    public sealed class BatteryHistoryFile
    {
        [DataMember]
        public Dictionary<string, List<BatterySample>> Devices { get; set; } = new Dictionary<string, List<BatterySample>>();
    }
}
