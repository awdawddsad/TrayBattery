namespace TrayBattery.Models
{
    public sealed class DiagnosticDeviceEntry
    {
        public string Source { get; set; }
        public string Name { get; set; }
        public string VendorId { get; set; }
        public string ProductId { get; set; }
        public string UsagePage { get; set; }
        public string Usage { get; set; }
        public string Details { get; set; }
        public string BatteryNote { get; set; }
    }
}
