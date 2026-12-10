using System.Runtime.Serialization;

namespace TrayBattery.Models
{
    [DataContract]
    public sealed class ManualUsbDeviceEntry
    {
        [DataMember]
        public string Id { get; set; }

        [DataMember]
        public ushort VendorId { get; set; }

        [DataMember]
        public ushort ProductId { get; set; }

        [DataMember]
        public string InstanceId { get; set; }

        [DataMember]
        public string DefaultName { get; set; }

        [DataMember]
        public DeviceCategory Category { get; set; }

        public ManualUsbDeviceEntry Clone()
        {
            return new ManualUsbDeviceEntry
            {
                Id = Id,
                VendorId = VendorId,
                ProductId = ProductId,
                InstanceId = InstanceId,
                DefaultName = DefaultName,
                Category = Category
            };
        }
    }
}
