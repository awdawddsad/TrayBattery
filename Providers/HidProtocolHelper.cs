using System;
using System.Collections.Generic;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Threading;
using Microsoft.Win32.SafeHandles;
using TrayBattery.Native;

namespace TrayBattery.Providers
{
    internal static class HidProtocolHelper
    {
        public static SafeFileHandle OpenOverlappedHandle(string devicePath, bool requireWrite = true)
        {
            if (string.IsNullOrEmpty(devicePath)) return null;
            uint access = requireWrite
                ? (Win32Native.GENERIC_READ | Win32Native.GENERIC_WRITE)
                : Win32Native.GENERIC_READ;

            return Win32Native.CreateFileW(
                devicePath,
                access,
                Win32Native.FILE_SHARE_READ | Win32Native.FILE_SHARE_WRITE,
                IntPtr.Zero,
                Win32Native.OPEN_EXISTING,
                Win32Native.FILE_FLAG_OVERLAPPED,
                IntPtr.Zero);
        }

        public static SafeFileHandle OpenFeatureHandle(string devicePath)
        {
            if (string.IsNullOrEmpty(devicePath)) return null;
            SafeFileHandle handle = HidEnumerationHelper.OpenHidForQuery(
                devicePath,
                Win32Native.GENERIC_READ | Win32Native.GENERIC_WRITE);
            if (handle != null && !handle.IsInvalid)
            {
                return handle;
            }
            handle?.Dispose();

            handle = HidEnumerationHelper.OpenHidForQuery(devicePath, 0);
            if (handle != null && !handle.IsInvalid)
            {
                return handle;
            }
            handle?.Dispose();
            return null;
        }

        public static bool WriteOverlapped(SafeFileHandle handle, byte[] buffer, int timeoutMs)
        {
            if (handle == null || handle.IsInvalid || buffer == null || buffer.Length == 0) return false;
            uint bytesWritten;
            return ExecuteOverlappedIo(handle, buffer, timeoutMs, isWrite: true, bytesTransferred: out bytesWritten)
                && bytesWritten > 0;
        }

        public static bool ReadOverlapped(SafeFileHandle handle, byte[] buffer, int timeoutMs, out int bytesRead)
        {
            bytesRead = 0;
            if (handle == null || handle.IsInvalid || buffer == null || buffer.Length == 0) return false;
            uint transferred;
            if (!ExecuteOverlappedIo(handle, buffer, timeoutMs, isWrite: false, bytesTransferred: out transferred))
            {
                return false;
            }
            bytesRead = (int)transferred;
            return bytesRead > 0;
        }

        public static bool ExecuteOverlappedIo(
            SafeFileHandle handle,
            byte[] buffer,
            int timeoutMs,
            bool isWrite,
            out uint bytesTransferred)
        {
            bytesTransferred = 0;
            if (handle == null || handle.IsInvalid || buffer == null || buffer.Length == 0) return false;

            IntPtr hEvent = Win32Native.CreateEvent(IntPtr.Zero, true, false, null);
            if (hEvent == IntPtr.Zero) return false;

            GCHandle bufPin = default(GCHandle);
            IntPtr overlappedPtr = IntPtr.Zero;
            try
            {
                bufPin = GCHandle.Alloc(buffer, GCHandleType.Pinned);
                overlappedPtr = Marshal.AllocHGlobal(Marshal.SizeOf(typeof(Win32Native.OVERLAPPED)));
                var overlapped = new Win32Native.OVERLAPPED { hEvent = hEvent };
                Marshal.StructureToPtr(overlapped, overlappedPtr, false);

                IntPtr bufAddr = bufPin.AddrOfPinnedObject();
                bool ok = isWrite
                    ? Win32Native.WriteFile(handle, bufAddr, (uint)buffer.Length, IntPtr.Zero, overlappedPtr)
                    : Win32Native.ReadFile(handle, bufAddr, (uint)buffer.Length, IntPtr.Zero, overlappedPtr);

                if (ok)
                {
                    return Win32Native.GetOverlappedResult(handle, overlappedPtr, out bytesTransferred, false);
                }

                int err = Marshal.GetLastWin32Error();
                if (err != Win32Native.ERROR_IO_PENDING)
                {
                    return false;
                }

                uint wait = Win32Native.WaitForSingleObject(hEvent, (uint)Math.Max(1, timeoutMs));
                if (wait != Win32Native.WAIT_OBJECT_0)
                {
                    Win32Native.CancelIoEx(handle, overlappedPtr);
                    uint ignored;
                    Win32Native.GetOverlappedResult(handle, overlappedPtr, out ignored, true);
                    return false;
                }

                return Win32Native.GetOverlappedResult(handle, overlappedPtr, out bytesTransferred, false);
            }
            finally
            {
                if (overlappedPtr != IntPtr.Zero) Marshal.FreeHGlobal(overlappedPtr);
                if (bufPin.IsAllocated) bufPin.Free();
                Win32Native.CloseHandle(hEvent);
            }
        }

        public static byte[] SendFeatureAndReceive(SafeFileHandle handle, byte[] request, int responseLength, int delayMs = 25)
        {
            if (handle == null || handle.IsInvalid || request == null || request.Length == 0 || responseLength <= 0)
            {
                return null;
            }

            if (!Win32Native.HidD_SetFeature(handle, request, request.Length))
            {
                return null;
            }

            if (delayMs > 0)
            {
                Thread.Sleep(delayMs);
            }

            byte[] response = new byte[responseLength];
            response[0] = request[0];
            if (!Win32Native.HidD_GetFeature(handle, response, response.Length))
            {
                return null;
            }

            return response;
        }

        public static byte[] SendOutputAndReadInput(
            SafeFileHandle handle,
            byte[] request,
            int inputLength,
            int timeoutMs,
            Func<byte[], int, bool> responseMatcher = null)
        {
            if (handle == null || handle.IsInvalid || request == null || request.Length == 0 || inputLength <= 0)
            {
                return null;
            }

            Win32Native.HidD_FlushQueue(handle);
            if (!WriteOverlapped(handle, request, timeoutMs))
            {
                return null;
            }

            return ReadMatchingInputReport(handle, inputLength, timeoutMs, responseMatcher);
        }

        public static byte[] ReadSingleInputReport(
            SafeFileHandle handle,
            int inputLength,
            int timeoutMs,
            Func<byte[], int, bool> responseMatcher = null)
        {
            if (handle == null || handle.IsInvalid || inputLength <= 0)
            {
                return null;
            }

            Win32Native.HidD_FlushQueue(handle);
            return ReadMatchingInputReport(handle, inputLength, timeoutMs, responseMatcher);
        }

        private static byte[] ReadMatchingInputReport(
            SafeFileHandle handle,
            int inputLength,
            int timeoutMs,
            Func<byte[], int, bool> responseMatcher)
        {
            int deadline = Environment.TickCount + Math.Max(10, timeoutMs);
            while (true)
            {
                int remaining = deadline - Environment.TickCount;
                if (remaining <= 0)
                {
                    return null;
                }

                byte[] buf = new byte[inputLength];
                int bytesRead;
                if (!ReadOverlapped(handle, buf, remaining, out bytesRead))
                {
                    return null;
                }

                if (responseMatcher == null || responseMatcher(buf, bytesRead))
                {
                    if (bytesRead == buf.Length)
                    {
                        return buf;
                    }
                    byte[] trimmed = new byte[bytesRead];
                    Buffer.BlockCopy(buf, 0, trimmed, 0, bytesRead);
                    return trimmed;
                }
            }
        }

        public static byte[] ParseHexBytes(string hex)
        {
            if (string.IsNullOrWhiteSpace(hex)) return null;

            var bytes = new List<byte>();
            string[] tokens = hex.Split(new[] { ' ', '\t', ',', '-', ';', '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries);
            if (tokens.Length == 1 && tokens[0].Length > 2 && !tokens[0].StartsWith("0x", StringComparison.OrdinalIgnoreCase))
            {
                string compact = tokens[0];
                if (compact.Length % 2 != 0) return null;
                for (int i = 0; i < compact.Length; i += 2)
                {
                    byte b;
                    if (!byte.TryParse(compact.Substring(i, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out b))
                    {
                        return null;
                    }
                    bytes.Add(b);
                }
                return bytes.ToArray();
            }

            for (int i = 0; i < tokens.Length; i++)
            {
                string token = tokens[i].Trim();
                if (token.StartsWith("0x", StringComparison.OrdinalIgnoreCase))
                {
                    token = token.Substring(2);
                }
                if (token.Length == 0 || token.Length > 2) return null;

                byte b;
                if (!byte.TryParse(token, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out b))
                {
                    return null;
                }
                bytes.Add(b);
            }

            return bytes.Count > 0 ? bytes.ToArray() : null;
        }

        public static bool TryParseHexUInt16(string hex, out ushort value)
        {
            value = 0;
            if (string.IsNullOrWhiteSpace(hex)) return false;

            string trimmed = hex.Trim();
            if (trimmed.StartsWith("0x", StringComparison.OrdinalIgnoreCase))
            {
                trimmed = trimmed.Substring(2);
            }
            return ushort.TryParse(trimmed, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out value);
        }

        public static bool TryParseHexByte(string hex, out byte value)
        {
            value = 0;
            if (string.IsNullOrWhiteSpace(hex)) return false;

            string trimmed = hex.Trim();
            if (trimmed.StartsWith("0x", StringComparison.OrdinalIgnoreCase))
            {
                trimmed = trimmed.Substring(2);
            }
            return byte.TryParse(trimmed, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out value);
        }

        public static string BuildPhysicalDeviceKey(HidEnumerationHelper.HidInterfaceEntry entry)
        {
            if (entry == null) return "unknown";
            if (!string.IsNullOrWhiteSpace(entry.SerialString))
            {
                return string.Format("{0:X4}:{1:X4}:{2}", entry.VendorId, entry.ProductId, entry.SerialString.Trim());
            }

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

            return string.Format("{0:X4}:{1:X4}:noserial", entry.VendorId, entry.ProductId);
        }
    }
}
