using System;
using System.Collections.Generic;
using System.Runtime.Serialization;

namespace TrayBattery.Models
{
    [DataContract]
    public sealed class CachedDeviceSnapshot
    {
        [DataMember]
        public string Id { get; set; }

        [DataMember]
        public string DefaultName { get; set; }

        [DataMember]
        public DeviceConnectionType ConnectionType { get; set; }

        [DataMember]
        public DeviceCategory Category { get; set; }

        [DataMember]
        public int? BatteryPercent { get; set; }

        [DataMember]
        public bool IsCharging { get; set; }

        [DataMember]
        public DateTime LastUpdated { get; set; }

        [DataMember]
        public string ProviderKey { get; set; }

        [DataMember]
        public string ProviderName { get; set; }

        [DataMember]
        public string ExtraInfo { get; set; }

        public DeviceBatteryInfo ToDeviceInfo(bool isSleeping)
        {
            return new DeviceBatteryInfo
            {
                Id = Id,
                DefaultName = DefaultName,
                ConnectionType = ConnectionType,
                Category = Category,
                BatteryPercent = BatteryPercent,
                IsCharging = ResolveChargingState(isSleeping),
                IsSleeping = isSleeping,
                LastUpdated = LastUpdated,
                ProviderKey = ProviderKey,
                ProviderName = ProviderName,
                ExtraInfo = ExtraInfo
            };
        }

        private bool ResolveChargingState(bool isSleeping)
        {
            return !isSleeping && IsCharging;
        }

        public CachedDeviceSnapshot Clone()
        {
            return new CachedDeviceSnapshot
            {
                Id = Id,
                DefaultName = DefaultName,
                ConnectionType = ConnectionType,
                Category = Category,
                BatteryPercent = BatteryPercent,
                IsCharging = IsCharging,
                LastUpdated = LastUpdated,
                ProviderKey = ProviderKey,
                ProviderName = ProviderName,
                ExtraInfo = ExtraInfo
            };
        }

        public static CachedDeviceSnapshot FromDeviceInfo(DeviceBatteryInfo info)
        {
            return new CachedDeviceSnapshot
            {
                Id = info.Id,
                DefaultName = info.DefaultName,
                ConnectionType = info.ConnectionType,
                Category = info.Category,
                BatteryPercent = info.BatteryPercent,
                IsCharging = info.IsCharging,
                LastUpdated = info.LastUpdated,
                ProviderKey = info.ProviderKey,
                ProviderName = info.ProviderName,
                ExtraInfo = info.ExtraInfo
            };
        }
    }

    [DataContract]
    public sealed class AppConfig
    {
        [DataMember]
        public int ConfigVersion { get; set; } = 2;

        [DataMember]
        public bool MultiIconMode { get; set; } = false;

        [DataMember]
        public bool UseNumericTrayIcon { get; set; } = false;

        [DataMember]
        public string FlyoutTheme { get; set; } = "Dark";

        [DataMember]
        public int PollIntervalSeconds { get; set; } = 180;

        [DataMember]
        public int LowBatteryThreshold { get; set; } = 20;

        [DataMember]
        public bool EnableLowBatteryNotifications { get; set; } = true;

        [DataMember]
        public string PinnedDeviceId { get; set; } = string.Empty;

        [DataMember]
        public Dictionary<string, string> CustomNames { get; set; } = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        [DataMember]
        public List<string> HiddenDeviceIds { get; set; } = new List<string>();

        [DataMember]
        public Dictionary<string, CachedDeviceSnapshot> LastKnownDevices { get; set; } = new Dictionary<string, CachedDeviceSnapshot>(StringComparer.OrdinalIgnoreCase);

        [DataMember]
        public List<ManualUsbDeviceEntry> ManualUsbDevices { get; set; } = new List<ManualUsbDeviceEntry>();

        [DataMember]
        public List<string> DisabledProviders { get; set; } = new List<string>();

        [OnDeserializing]
        private void OnDeserializing(StreamingContext context)
        {
            ConfigVersion = 0;
            MultiIconMode = false;
            UseNumericTrayIcon = false;
            FlyoutTheme = "Dark";
            PollIntervalSeconds = 180;
            LowBatteryThreshold = 20;
            EnableLowBatteryNotifications = true;
            PinnedDeviceId = string.Empty;
            ManualUsbDevices = new List<ManualUsbDeviceEntry>();
            DisabledProviders = new List<string>();
        }

        public void EnsureDefaults()
        {
            if (ConfigVersion < 2)
            {
                MultiIconMode = false;
                UseNumericTrayIcon = false;
                FlyoutTheme = "Dark";
                ConfigVersion = 2;
            }

            if (!string.Equals(FlyoutTheme, "Dark", StringComparison.OrdinalIgnoreCase) &&
                !string.Equals(FlyoutTheme, "Light", StringComparison.OrdinalIgnoreCase) &&
                !string.Equals(FlyoutTheme, "System", StringComparison.OrdinalIgnoreCase))
            {
                FlyoutTheme = "Dark";
            }

            if (PollIntervalSeconds < 30 || PollIntervalSeconds > 3600)
            {
                PollIntervalSeconds = 180;
            }
            if (LowBatteryThreshold < 5 || LowBatteryThreshold > 50)
            {
                LowBatteryThreshold = 20;
            }
            if (PinnedDeviceId == null)
            {
                PinnedDeviceId = string.Empty;
            }
            if (CustomNames == null)
            {
                CustomNames = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            }
            else if (!Equals(CustomNames.Comparer, StringComparer.OrdinalIgnoreCase))
            {
                var normalizedNames = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                foreach (var kv in CustomNames)
                {
                    if (!string.IsNullOrEmpty(kv.Key))
                    {
                        normalizedNames[kv.Key] = kv.Value;
                    }
                }
                CustomNames = normalizedNames;
            }

            if (HiddenDeviceIds == null)
            {
                HiddenDeviceIds = new List<string>();
            }

            if (LastKnownDevices == null)
            {
                LastKnownDevices = new Dictionary<string, CachedDeviceSnapshot>(StringComparer.OrdinalIgnoreCase);
            }
            else if (!Equals(LastKnownDevices.Comparer, StringComparer.OrdinalIgnoreCase))
            {
                var normalizedSnapshots = new Dictionary<string, CachedDeviceSnapshot>(StringComparer.OrdinalIgnoreCase);
                foreach (var kv in LastKnownDevices)
                {
                    if (!string.IsNullOrEmpty(kv.Key) && kv.Value != null)
                    {
                        normalizedSnapshots[kv.Key] = kv.Value;
                    }
                }
                LastKnownDevices = normalizedSnapshots;
            }

            if (ManualUsbDevices == null)
            {
                ManualUsbDevices = new List<ManualUsbDeviceEntry>();
            }
            if (DisabledProviders == null)
            {
                DisabledProviders = new List<string>();
            }
        }

        public AppConfig CloneSnapshot()
        {
            var copy = new AppConfig
            {
                ConfigVersion = ConfigVersion,
                MultiIconMode = MultiIconMode,
                UseNumericTrayIcon = UseNumericTrayIcon,
                FlyoutTheme = FlyoutTheme,
                PollIntervalSeconds = PollIntervalSeconds,
                LowBatteryThreshold = LowBatteryThreshold,
                EnableLowBatteryNotifications = EnableLowBatteryNotifications,
                PinnedDeviceId = PinnedDeviceId ?? string.Empty,
                CustomNames = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase),
                HiddenDeviceIds = HiddenDeviceIds != null ? new List<string>(HiddenDeviceIds) : new List<string>(),
                LastKnownDevices = new Dictionary<string, CachedDeviceSnapshot>(StringComparer.OrdinalIgnoreCase),
                ManualUsbDevices = new List<ManualUsbDeviceEntry>(),
                DisabledProviders = DisabledProviders != null ? new List<string>(DisabledProviders) : new List<string>()
            };

            if (ManualUsbDevices != null)
            {
                foreach (var entry in ManualUsbDevices)
                {
                    if (entry != null)
                    {
                        copy.ManualUsbDevices.Add(entry.Clone());
                    }
                }
            }

            if (CustomNames != null)
            {
                foreach (var kv in CustomNames)
                {
                    copy.CustomNames[kv.Key] = kv.Value;
                }
            }

            if (LastKnownDevices != null)
            {
                foreach (var kv in LastKnownDevices)
                {
                    if (kv.Value != null)
                    {
                        copy.LastKnownDevices[kv.Key] = kv.Value.Clone();
                    }
                }
            }

            return copy;
        }

        public string GetDisplayName(DeviceBatteryInfo device)
        {
            if (device == null) return string.Empty;
            string custom;
            if (CustomNames != null)
            {
                if (!string.IsNullOrEmpty(device.Id) && CustomNames.TryGetValue(device.Id, out custom) && !string.IsNullOrWhiteSpace(custom))
                {
                    return custom.Trim();
                }
                if (device.AliasIds != null)
                {
                    for (int i = 0; i < device.AliasIds.Count; i++)
                    {
                        string aliasId = device.AliasIds[i];
                        if (!string.IsNullOrEmpty(aliasId) && CustomNames.TryGetValue(aliasId, out custom) && !string.IsNullOrWhiteSpace(custom))
                        {
                            return custom.Trim();
                        }
                    }
                }
            }
            return string.IsNullOrWhiteSpace(device.DefaultName) ? "未命名外設" : device.DefaultName.Trim();
        }

        public bool IsHidden(string deviceId)
        {
            if (string.IsNullOrEmpty(deviceId) || HiddenDeviceIds == null) return false;
            for (int i = 0; i < HiddenDeviceIds.Count; i++)
            {
                if (string.Equals(HiddenDeviceIds[i], deviceId, StringComparison.OrdinalIgnoreCase))
                {
                    return true;
                }
            }
            return false;
        }

        public void SetHidden(string deviceId, bool hidden)
        {
            if (string.IsNullOrEmpty(deviceId)) return;
            if (HiddenDeviceIds == null) HiddenDeviceIds = new List<string>();

            HiddenDeviceIds.RemoveAll(id => string.Equals(id, deviceId, StringComparison.OrdinalIgnoreCase));
            if (hidden)
            {
                HiddenDeviceIds.Add(deviceId);
            }
        }

        public bool IsProviderEnabled(string providerKey)
        {
            if (string.IsNullOrEmpty(providerKey) || DisabledProviders == null) return true;
            for (int i = 0; i < DisabledProviders.Count; i++)
            {
                if (string.Equals(DisabledProviders[i], providerKey, StringComparison.OrdinalIgnoreCase))
                {
                    return false;
                }
            }
            return true;
        }

        public void SetProviderEnabled(string providerKey, bool enabled)
        {
            if (string.IsNullOrEmpty(providerKey)) return;
            if (DisabledProviders == null) DisabledProviders = new List<string>();

            DisabledProviders.RemoveAll(k => string.Equals(k, providerKey, StringComparison.OrdinalIgnoreCase));
            if (!enabled)
            {
                DisabledProviders.Add(providerKey);
            }
        }
    }
}
