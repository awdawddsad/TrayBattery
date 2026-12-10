using System.Collections.Generic;
using TrayBattery.Models;

namespace TrayBattery.Providers
{
    public interface IBatteryProvider
    {
        string ProviderKey { get; }
        string Name { get; }
        IList<DeviceBatteryInfo> QueryDevices();
        IList<DiagnosticDeviceEntry> CollectDiagnostics();
    }
}
