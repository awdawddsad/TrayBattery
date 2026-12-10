using System;
using System.Collections.Generic;
using System.Text;
using TrayBattery.Native;

namespace TrayBattery.Providers
{
    internal static class PollScanCache
    {
        [ThreadStatic]
        private static ScanScope _currentScope;

        public static IDisposable BeginScope()
        {
            var scope = new ScanScope(_currentScope);
            _currentScope = scope;
            return scope;
        }

        public static bool HasActiveScope => _currentScope != null;

        public static char[] GetPresentDeviceIdList()
        {
            if (_currentScope != null)
            {
                if (!_currentScope.HasDeviceIds)
                {
                    _currentScope.DeviceIds = PnpDeviceHelper.ReadPresentDeviceIdList();
                    _currentScope.HasDeviceIds = true;
                }
                return _currentScope.DeviceIds;
            }
            return PnpDeviceHelper.ReadPresentDeviceIdList();
        }

        public static List<HidEnumerationHelper.HidInterfaceEntry> GetHidInterfaces()
        {
            if (_currentScope != null)
            {
                if (_currentScope.HidInterfaces == null)
                {
                    _currentScope.HidInterfaces = HidEnumerationHelper.EnumerateHidInterfaces();
                }
                return _currentScope.HidInterfaces;
            }
            return HidEnumerationHelper.EnumerateHidInterfaces();
        }

        private sealed class ScanScope : IDisposable
        {
            private readonly ScanScope _previous;
            public bool HasDeviceIds;
            public char[] DeviceIds;
            public List<HidEnumerationHelper.HidInterfaceEntry> HidInterfaces;

            public ScanScope(ScanScope previous)
            {
                _previous = previous;
            }

            public void Dispose()
            {
                _currentScope = _previous;
            }
        }
    }

    internal static class PnpDeviceHelper
    {
        public static char[] ReadPresentDeviceIdList()
        {
            for (int attempt = 0; attempt < 3; attempt++)
            {
                uint len = 0;
                uint cr = Win32Native.CM_Get_Device_ID_List_SizeW(out len, null, Win32Native.CM_GETIDLIST_FILTER_PRESENT);
                if (cr != Win32Native.CR_SUCCESS || len == 0)
                {
                    return null;
                }

                char[] candidate = new char[len];
                cr = Win32Native.CM_Get_Device_ID_ListW(null, candidate, len, Win32Native.CM_GETIDLIST_FILTER_PRESENT);
                if (cr == Win32Native.CR_SUCCESS)
                {
                    return candidate;
                }
                if (cr != Win32Native.CR_BUFFER_SMALL)
                {
                    return null;
                }
            }
            return null;
        }

        public static IEnumerable<string> SplitMultiSz(char[] buffer)
        {
            if (buffer == null) yield break;
            int start = 0;
            for (int i = 0; i < buffer.Length; i++)
            {
                if (buffer[i] == '\0')
                {
                    if (i > start)
                    {
                        yield return new string(buffer, start, i - start);
                        start = i + 1;
                    }
                    else
                    {
                        yield break;
                    }
                }
            }
        }

        public static byte[] ReadRawProperty(uint devInst, Win32Native.DEVPROPKEY key, out uint propType)
        {
            propType = 0;
            uint size = 0;
            uint cr = Win32Native.CM_Get_DevNode_PropertyW(devInst, ref key, out propType, null, ref size, 0);
            if ((cr != Win32Native.CR_BUFFER_SMALL && cr != Win32Native.CR_SUCCESS) || size == 0)
            {
                return null;
            }

            byte[] data = new byte[size];
            cr = Win32Native.CM_Get_DevNode_PropertyW(devInst, ref key, out propType, data, ref size, 0);
            return cr == Win32Native.CR_SUCCESS ? data : null;
        }

        public static string ReadStringProperty(uint devInst, Win32Native.DEVPROPKEY key)
        {
            uint propType;
            byte[] data = ReadRawProperty(devInst, key, out propType);
            if (data == null || data.Length < 2 || propType != Win32Native.DEVPROP_TYPE_STRING)
            {
                return null;
            }

            string text = Encoding.Unicode.GetString(data).TrimEnd('\0');
            return string.IsNullOrWhiteSpace(text) ? null : text;
        }

        public static string ReadGuidProperty(uint devInst, Win32Native.DEVPROPKEY key)
        {
            uint propType;
            byte[] data = ReadRawProperty(devInst, key, out propType);
            if (data == null || data.Length < 16 || propType != Win32Native.DEVPROP_TYPE_GUID)
            {
                return null;
            }

            Guid g = new Guid(data);
            return g == Guid.Empty ? null : g.ToString("B");
        }

        public static bool? ReadBoolProperty(uint devInst, Win32Native.DEVPROPKEY key)
        {
            uint propType;
            byte[] data = ReadRawProperty(devInst, key, out propType);
            if (data == null || data.Length < 1 || propType != Win32Native.DEVPROP_TYPE_BOOLEAN)
            {
                return null;
            }

            return data[0] != 0;
        }

        public static int? ReadBatteryProperty(uint devInst, Win32Native.DEVPROPKEY key)
        {
            uint propType;
            byte[] data = ReadRawProperty(devInst, key, out propType);
            if (data == null || data.Length == 0)
            {
                return null;
            }

            if (propType == Win32Native.DEVPROP_TYPE_BYTE && data.Length >= 1)
            {
                return data[0];
            }
            if (propType == Win32Native.DEVPROP_TYPE_UINT32 && data.Length >= 4)
            {
                uint val = BitConverter.ToUInt32(data, 0);
                if (val <= 100) return (int)val;
            }

            return null;
        }
    }
}
