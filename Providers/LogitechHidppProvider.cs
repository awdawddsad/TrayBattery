using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using Microsoft.Win32.SafeHandles;
using TrayBattery.Models;
using TrayBattery.Native;

namespace TrayBattery.Providers
{
    public sealed class LogitechHidppProvider : IBatteryProvider
    {
        public string ProviderKey => "logitech";
        public string Name => "羅技 HID++ 2.0";

        private const ushort LogitechVendorId = 0x046D;
        private const byte ShortReportId = 0x10;
        private const int ShortReportLength = 7;
        private const byte LongReportId = 0x11;
        private const int LongReportLength = 20;
        private const byte SoftwareId = 0x0A; // 0x0A..0x0F distinct from Logitech Options/G Hub
        private const int IoTimeoutMs = 120;

        private const ushort FeatureIRoot = 0x0000;
        private const ushort FeatureDeviceName = 0x0005;
        private const ushort FeatureBatteryStatus = 0x1000;
        private const ushort FeatureBatteryVoltage = 0x1001;
        private const ushort FeatureUnifiedBattery = 0x1004;
        private const ushort FeatureAdcMeasurement = 0x1F20;

        private sealed class HidppChannel
        {
            public HidEnumerationHelper.HidInterfaceEntry Entry;
            public bool IsLong;
        }

        public IList<DeviceBatteryInfo> QueryDevices()
        {
            var results = new List<DeviceBatteryInfo>();
            var interfaces = PollScanCache.GetHidInterfaces();
            var channelsByPid = SelectBestChannels(interfaces);
            var seenNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            DateTime now = DateTime.Now;

            foreach (var channel in channelsByPid)
            {
                using (SafeFileHandle handle = HidProtocolHelper.OpenOverlappedHandle(channel.Entry.DevicePath))
                {
                    if (handle == null || handle.IsInvalid)
                    {
                        continue;
                    }

                    bool isReceiver = IsWirelessReceiver(channel.Entry);
                    byte[] indicesToProbe = isReceiver
                        ? new byte[] { 1, 2, 3, 4, 5, 6, 0xFF }
                        : new byte[] { 0xFF };

                    foreach (byte deviceIndex in indicesToProbe)
                    {
                        DeviceBatteryInfo dev = ProbeDeviceIndex(handle, channel, deviceIndex, isReceiver, now);
                        if (dev == null)
                        {
                            continue;
                        }

                        string dedupKey = dev.DefaultName + "|" + channel.Entry.ProductId.ToString("X4");
                        if (deviceIndex == 0xFF && seenNames.Contains(dedupKey))
                        {
                            continue;
                        }

                        seenNames.Add(dedupKey);
                        results.Add(dev);
                    }
                }
            }

            return results;
        }

        public IList<DiagnosticDeviceEntry> CollectDiagnostics()
        {
            var results = new List<DiagnosticDeviceEntry>();
            var interfaces = PollScanCache.GetHidInterfaces();
            var channels = SelectBestChannels(interfaces);

            foreach (var channel in channels)
            {
                var foundDevices = new List<string>();
                bool isReceiver = IsWirelessReceiver(channel.Entry);
                using (SafeFileHandle handle = HidProtocolHelper.OpenOverlappedHandle(channel.Entry.DevicePath))
                {
                    if (handle != null && !handle.IsInvalid)
                    {
                        byte[] indices = isReceiver
                            ? new byte[] { 1, 2, 3, 4, 5, 6, 0xFF }
                            : new byte[] { 0xFF };
                        foreach (byte idx in indices)
                        {
                            DeviceBatteryInfo info = ProbeDeviceIndex(handle, channel, idx, isReceiver, DateTime.Now);
                            if (info != null)
                            {
                                foundDevices.Add(string.Format("{0}={1}%", info.DefaultName, info.BatteryPercent));
                            }
                        }
                    }
                }

                results.Add(new DiagnosticDeviceEntry
                {
                    Source = "Logitech HID++",
                    Name = channel.Entry.ProductString ?? string.Format("Logitech Receiver ({0:X4})", channel.Entry.ProductId),
                    VendorId = "0x046D",
                    ProductId = string.Format("0x{0:X4}", channel.Entry.ProductId),
                    UsagePage = string.Format("0x{0:X4}", channel.Entry.UsagePage),
                    Usage = string.Format("0x{0:X4}", channel.Entry.Usage),
                    Details = channel.IsLong ? "Long HID++ (0x11, 20B)" : "Short HID++ (0x10, 7B)",
                    BatteryNote = foundDevices.Count > 0 ? string.Join(", ", foundDevices) : "目前無在線配對裝置或裝置休眠中"
                });
            }

            return results;
        }

        private static List<HidppChannel> SelectBestChannels(List<HidEnumerationHelper.HidInterfaceEntry> interfaces)
        {
            // Group by physical parent/serial or PID+Usage, preferring Long (20-byte) over Short (7-byte)
            var byDeviceKey = new Dictionary<string, HidppChannel>(StringComparer.OrdinalIgnoreCase);

            foreach (var entry in interfaces)
            {
                if (entry.VendorId != LogitechVendorId || entry.UsagePage != 0xFF00)
                {
                    continue;
                }

                bool supportsLong = entry.InputReportLength >= LongReportLength && entry.OutputReportLength >= LongReportLength;
                bool supportsShort = entry.InputReportLength >= ShortReportLength && entry.OutputReportLength >= ShortReportLength;

                if (!supportsLong && !supportsShort)
                {
                    continue;
                }

                string groupKey = BuildPhysicalDeviceGroupKey(entry);
                HidppChannel existing;
                if (!byDeviceKey.TryGetValue(groupKey, out existing))
                {
                    byDeviceKey[groupKey] = new HidppChannel
                    {
                        Entry = entry,
                        IsLong = supportsLong
                    };
                }
                else if (!existing.IsLong && supportsLong)
                {
                    byDeviceKey[groupKey] = new HidppChannel
                    {
                        Entry = entry,
                        IsLong = true
                    };
                }
            }

            return new List<HidppChannel>(byDeviceKey.Values);
        }

        private static string BuildPhysicalDeviceGroupKey(HidEnumerationHelper.HidInterfaceEntry entry)
        {
            if (!string.IsNullOrEmpty(entry.DevicePath))
            {
                string[] parts = entry.DevicePath.Split('#');
                if (parts.Length >= 3)
                {
                    string hwId = parts[1];
                    int colIdx = hwId.IndexOf("&col", StringComparison.OrdinalIgnoreCase);
                    if (colIdx >= 0)
                    {
                        hwId = hwId.Substring(0, colIdx);
                    }

                    string instId = parts[2];
                    int lastAmp = instId.LastIndexOf('&');
                    if (lastAmp > 0 && instId.IndexOf('&') != lastAmp)
                    {
                        instId = instId.Substring(0, lastAmp);
                    }

                    return hwId + "#" + instId;
                }
            }
            return string.Format("{0:X4}:{1}", entry.ProductId, entry.SerialString ?? "noserial");
        }

        private static bool IsWirelessReceiver(HidEnumerationHelper.HidInterfaceEntry entry)
        {
            if (entry == null) return false;
            if (entry.ProductId >= 0xC500 && entry.ProductId <= 0xC5FF)
            {
                return true;
            }
            if (!string.IsNullOrWhiteSpace(entry.ProductString) &&
                entry.ProductString.IndexOf("Receiver", StringComparison.OrdinalIgnoreCase) >= 0)
            {
                return true;
            }
            return false;
        }

        private DeviceBatteryInfo ProbeDeviceIndex(SafeFileHandle handle, HidppChannel channel, byte deviceIndex, bool isReceiver, DateTime now)
        {
            // 1. Ping IRoot (feature 0x00, function 0x01 = getProtocolVersion)
            byte[] pingResp = SendHidppRequest(handle, channel, deviceIndex, (byte)FeatureIRoot, 0x01, 0x00, 0x00, 0xAA);
            if (pingResp == null)
            {
                return null;
            }

            byte protocolMajor = pingResp[4];
            if (protocolMajor < 2)
            {
                return null;
            }

            // 2. Query device name if feature 0x0005 is present
            string deviceName = QueryDeviceName(handle, channel, deviceIndex);
            if (string.IsNullOrWhiteSpace(deviceName))
            {
                deviceName = !string.IsNullOrWhiteSpace(channel.Entry.ProductString)
                    ? channel.Entry.ProductString
                    : string.Format("羅技無線裝置 ({0:X4} #{1})", channel.Entry.ProductId, deviceIndex);
            }

            // 3. Query battery using preferred HID++ 2.0 features in order
            int? batteryPercent = null;
            bool isCharging = false;
            string extraInfo = null;

            byte? unifiedIdx = GetFeatureIndex(handle, channel, deviceIndex, FeatureUnifiedBattery);
            if (unifiedIdx.HasValue)
            {
                byte[] resp = SendHidppRequest(handle, channel, deviceIndex, unifiedIdx.Value, 0x01);
                if (resp != null)
                {
                    byte pct = resp[4];
                    byte coarseMask = resp[5];
                    byte status = resp[6]; // 0=discharging, 1=charging, 2=charging slow, 3=charging complete
                    if (pct == 0 && coarseMask != 0)
                    {
                        batteryPercent = MapCoarseLevel(coarseMask);
                        isCharging = status >= 1 && status <= 3;
                    }
                    else if (pct <= 100)
                    {
                        batteryPercent = pct;
                        isCharging = status >= 1 && status <= 3;
                    }
                }
            }

            if (!batteryPercent.HasValue)
            {
                byte? statusIdx = GetFeatureIndex(handle, channel, deviceIndex, FeatureBatteryStatus);
                if (statusIdx.HasValue)
                {
                    byte[] resp = SendHidppRequest(handle, channel, deviceIndex, statusIdx.Value, 0x00);
                    if (resp != null)
                    {
                        byte pct = resp[4];
                        byte status = resp[6];
                        if (pct <= 100)
                        {
                            batteryPercent = pct;
                            isCharging = status >= 1 && status <= 4;
                        }
                    }
                }
            }

            if (!batteryPercent.HasValue)
            {
                byte? voltIdx = GetFeatureIndex(handle, channel, deviceIndex, FeatureBatteryVoltage);
                if (voltIdx.HasValue)
                {
                    byte[] resp = SendHidppRequest(handle, channel, deviceIndex, voltIdx.Value, 0x00);
                    if (resp != null)
                    {
                        int mv = (resp[4] << 8) | resp[5];
                        byte flags = resp[6];
                        if (mv >= 2500 && mv <= 4500)
                        {
                            batteryPercent = EstimateLiPoPercent(mv);
                            isCharging = (flags & 0x80) != 0;
                            extraInfo = mv + " mV";
                        }
                    }
                }
            }

            if (!batteryPercent.HasValue)
            {
                byte? adcIdx = GetFeatureIndex(handle, channel, deviceIndex, FeatureAdcMeasurement);
                if (adcIdx.HasValue)
                {
                    byte[] resp = SendHidppRequest(handle, channel, deviceIndex, adcIdx.Value, 0x00);
                    if (resp != null)
                    {
                        int mv = (resp[4] << 8) | resp[5];
                        byte flags = resp[6];
                        if (mv >= 2500 && mv <= 4500)
                        {
                            batteryPercent = EstimateLiPoPercent(mv);
                            isCharging = (flags & 0x01) != 0;
                            extraInfo = mv + " mV";
                        }
                    }
                }
            }

            if (!batteryPercent.HasValue)
            {
                return null;
            }

            DeviceConnectionType connectionType;
            if (!isReceiver)
            {
                connectionType = DeviceConnectionType.LogitechUsb;
                if (!deviceName.EndsWith("-USB", StringComparison.OrdinalIgnoreCase))
                {
                    deviceName += "-USB";
                }
            }
            else
            {
                connectionType = DeviceConnectionType.Logitech24G;
            }
            string stableId = BuildStableDeviceId(channel.Entry, isReceiver, deviceIndex);

            return new DeviceBatteryInfo
            {
                Id = stableId,
                DefaultName = deviceName,
                ConnectionType = connectionType,
                Category = DeviceBatteryInfo.InferCategory(deviceName),
                BatteryPercent = batteryPercent.Value,
                IsCharging = isCharging,
                IsSleeping = false,
                LastUpdated = now,
                ProviderName = Name,
                ExtraInfo = extraInfo ?? string.Format("HID++ {0}.{1}", pingResp[4], pingResp[5])
            };
        }

        internal static string BuildStableDeviceId(HidEnumerationHelper.HidInterfaceEntry entry, bool isReceiver, byte deviceIndex)
        {
            string uniquePart = !string.IsNullOrWhiteSpace(entry.SerialString)
                ? entry.SerialString.Trim()
                : HidProtocolHelper.BuildPhysicalDeviceKey(entry);

            if (!isReceiver)
            {
                return string.Format("logi-usb:{0:X4}:{1}", entry.ProductId, uniquePart);
            }
            return string.Format("logi:{0:X4}:{1}:{2}", entry.ProductId, uniquePart, deviceIndex);
        }

        private static byte? GetFeatureIndex(SafeFileHandle handle, HidppChannel channel, byte deviceIndex, ushort featureId)
        {
            byte hi = (byte)(featureId >> 8);
            byte lo = (byte)(featureId & 0xFF);
            byte[] resp = SendHidppRequest(handle, channel, deviceIndex, (byte)FeatureIRoot, 0x00, hi, lo, 0x00);
            if (resp == null || resp[4] == 0)
            {
                return null;
            }
            return resp[4];
        }

        private static string QueryDeviceName(SafeFileHandle handle, HidppChannel channel, byte deviceIndex)
        {
            byte? nameIdx = GetFeatureIndex(handle, channel, deviceIndex, FeatureDeviceName);
            if (!nameIdx.HasValue)
            {
                return null;
            }

            byte[] lenResp = SendHidppRequest(handle, channel, deviceIndex, nameIdx.Value, 0x00);
            if (lenResp == null)
            {
                return null;
            }

            int totalLength = lenResp[4];
            if (totalLength <= 0 || totalLength > 64)
            {
                return null;
            }

            var bytes = new List<byte>(totalLength);
            bool reachedNull = false;
            while (bytes.Count < totalLength && !reachedNull)
            {
                byte[] chunkResp = SendHidppRequest(handle, channel, deviceIndex, nameIdx.Value, 0x01, (byte)bytes.Count);
                if (chunkResp == null)
                {
                    break;
                }

                int beforeCount = bytes.Count;
                int logicalLen = chunkResp[0] == ShortReportId ? ShortReportLength : LongReportLength;
                int available = Math.Min(chunkResp.Length, logicalLen) - 4;
                for (int i = 0; i < available && bytes.Count < totalLength; i++)
                {
                    byte b = chunkResp[4 + i];
                    if (b == 0)
                    {
                        reachedNull = true;
                        break;
                    }
                    bytes.Add(b);
                }

                if (bytes.Count == beforeCount)
                {
                    break;
                }
            }

            if (bytes.Count == 0)
            {
                return null;
            }

            return Encoding.UTF8.GetString(bytes.ToArray()).Trim();
        }

        internal static void ComputeReportBufferLengths(
            bool isLong,
            ushort outputReportLength,
            ushort inputReportLength,
            out int writeLength,
            out int readLength)
        {
            int minPacketLen = isLong ? LongReportLength : ShortReportLength;
            writeLength = Math.Max(minPacketLen, (int)outputReportLength);
            readLength = Math.Max(minPacketLen, (int)inputReportLength);
        }

        private static byte[] SendHidppRequest(
            SafeFileHandle handle,
            HidppChannel channel,
            byte deviceIndex,
            byte featureIndex,
            byte functionId,
            byte p0 = 0,
            byte p1 = 0,
            byte p2 = 0)
        {
            int writeLength;
            int readLength;
            ComputeReportBufferLengths(
                channel.IsLong,
                channel.Entry.OutputReportLength,
                channel.Entry.InputReportLength,
                out writeLength,
                out readLength);

            byte[] writeBuf = new byte[writeLength];
            writeBuf[0] = channel.IsLong ? LongReportId : ShortReportId;
            writeBuf[1] = deviceIndex;
            writeBuf[2] = featureIndex;
            writeBuf[3] = (byte)(((functionId & 0x0F) << 4) | (SoftwareId & 0x0F));
            writeBuf[4] = p0;
            writeBuf[5] = p1;
            writeBuf[6] = p2;

            if (!HidProtocolHelper.WriteOverlapped(handle, writeBuf, IoTimeoutMs))
            {
                return null;
            }

            int deadline = Environment.TickCount + IoTimeoutMs;
            while (true)
            {
                int remaining = deadline - Environment.TickCount;
                if (remaining <= 0)
                {
                    return null;
                }

                byte[] readBuf = new byte[readLength];
                int bytesRead;
                if (!HidProtocolHelper.ReadOverlapped(handle, readBuf, remaining, out bytesRead) || bytesRead < 7)
                {
                    return null;
                }

                byte expectedFunc = (byte)(functionId & 0x0F);

                // Match HID++ 2.0 error frame: [0]=0x10/0x11, [1]=deviceIndex, [2]=0xFF, [3]=featureIndex, [4]=func|swId
                if (readBuf.Length >= 7 &&
                    (readBuf[0] == ShortReportId || readBuf[0] == LongReportId) &&
                    readBuf[1] == deviceIndex &&
                    readBuf[2] == 0xFF &&
                    readBuf[3] == featureIndex &&
                    ((readBuf[4] >> 4) & 0x0F) == expectedFunc &&
                    (readBuf[4] & 0x0F) == SoftwareId)
                {
                    // Error response (e.g. 0x09 = resource error / sleeping device)
                    return null;
                }

                // Match HID++ 1.0 error frame: [0]=0x10, [1]=deviceIndex, [2]=0x8F, [3]=subId
                if (readBuf.Length >= 6 &&
                    readBuf[0] == ShortReportId &&
                    readBuf[1] == deviceIndex &&
                    readBuf[2] == 0x8F &&
                    readBuf[3] == featureIndex)
                {
                    return null;
                }

                // Match normal HID++ 2.0 response
                if (readBuf.Length >= 7 &&
                    (readBuf[0] == ShortReportId || readBuf[0] == LongReportId) &&
                    readBuf[1] == deviceIndex &&
                    readBuf[2] == featureIndex &&
                    ((readBuf[3] >> 4) & 0x0F) == expectedFunc &&
                    (readBuf[3] & 0x0F) == SoftwareId)
                {
                    return readBuf;
                }

                // Ignore unrelated notification packets on the bus and keep waiting until deadline
                Thread.Sleep(1);
            }
        }

        private static int? MapCoarseLevel(byte mask)
        {
            if ((mask & 0x08) != 0) return 90; // Full
            if ((mask & 0x04) != 0) return 50; // Good
            if ((mask & 0x02) != 0) return 20; // Low
            if ((mask & 0x01) != 0) return 5;  // Critical
            return null;
        }

        private static int EstimateLiPoPercent(int mv)
        {
            // Piecewise curve for standard 3.7V Li-Po mouse/keyboard battery (mV)
            int[] volts = { 4186, 4156, 4127, 4098, 4069, 4040, 4012, 3984, 3957, 3930, 3904, 3879, 3855, 3832, 3810, 3789, 3769, 3750, 3732, 3715, 3698, 3681, 3664, 3646, 3627, 3606, 3582, 3553, 3518, 3475, 3422, 3355 };
            int[] pcts =  {  100,   98,   95,   92,   89,   86,   83,   80,   77,   74,   70,   66,   62,   58,   54,   50,   46,   42,   38,   34,   30,   26,   22,   18,   15,   12,    9,    6,    4,    2,    1,    0 };

            if (mv >= volts[0]) return 100;
            if (mv <= volts[volts.Length - 1]) return 0;

            for (int i = 0; i < volts.Length - 1; i++)
            {
                if (mv <= volts[i] && mv >= volts[i + 1])
                {
                    double ratio = (double)(mv - volts[i + 1]) / (volts[i] - volts[i + 1]);
                    return (int)Math.Round(pcts[i + 1] + ratio * (pcts[i] - pcts[i + 1]));
                }
            }
            return 50;
        }
    }
}
