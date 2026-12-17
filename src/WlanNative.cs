using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Net.NetworkInformation;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;

namespace ClashWifi
{
    public sealed class WifiLink
    {
        public string Alias;       // Windows adapter alias, e.g. "WLAN" / "WLAN 3"
        public string Description; // Hardware description from wlanapi
        public string Ssid;        // Currently connected SSID
    }

    public sealed class WlanAdapterInfo
    {
        public string Alias;
        public string Description;
        public int State;
        public string DisplayName
        {
            get { return Alias + " — " + Description + (State == 1 ? "（已连接）" : "（未连接）"); }
        }

        public override string ToString()
        {
            return DisplayName;
        }
    }

    /// <summary>
    /// Reads currently connected SSIDs via the native WLAN API (no subprocess, no netsh parsing).
    /// The struct layout / opcode numbers mirror the approach used by the WeChat switch.ps1 reference.
    /// </summary>
    public static class WlanNative
    {
        [DllImport("wlanapi.dll")]
        private static extern int WlanOpenHandle(uint version, IntPtr reserved, out uint negotiated, out IntPtr handle);
        [DllImport("wlanapi.dll")]
        private static extern int WlanEnumInterfaces(IntPtr handle, IntPtr reserved, out IntPtr list);
        [DllImport("wlanapi.dll")]
        private static extern int WlanQueryInterface(IntPtr handle, ref Guid id, int opcode, IntPtr reserved,
            out int size, out IntPtr data, IntPtr valueType);
        [DllImport("wlanapi.dll")]
        private static extern int WlanGetAvailableNetworkList(IntPtr handle, ref Guid interfaceGuid, int flags, IntPtr reserved, out IntPtr networkList);

        [DllImport("wlanapi.dll")]
        private static extern int WlanScan(IntPtr handle, ref Guid interfaceGuid, IntPtr ssid, IntPtr ieData, IntPtr reserved);

        [DllImport("wlanapi.dll")]
        private static extern void WlanFreeMemory(IntPtr data);
        [DllImport("wlanapi.dll")]
        private static extern int WlanCloseHandle(IntPtr handle, IntPtr reserved);

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        private struct InterfaceInfo
        {
            public Guid Id;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 256)] public string Description;
            public int State;
        }

        // WLAN_CONNECTION_ATTRIBUTES: state(int), mode(int), profileName[256], then
        // WLAN_ASSOCIATION_ATTRIBUTES which starts with DOT11_SSID { uint uSSIDLength; uchar ucSSID[32]; }
        private const int SsidOffset = 2 * sizeof(int) + 256 * sizeof(char);

        private static void Check(int result)
        {
            if (result != 0) throw new Win32Exception(result);
        }

        /// <summary>Returns one entry per connected wireless interface (only State == connected).</summary>
        public static List<WifiLink> GetConnectedLinks()
        {
            List<WifiLink> result = new List<WifiLink>();
            IntPtr handle, list = IntPtr.Zero;
            uint negotiated;
            Check(WlanOpenHandle(2, IntPtr.Zero, out negotiated, out handle));
            try
            {
                Check(WlanEnumInterfaces(handle, IntPtr.Zero, out list));
                int count = Marshal.ReadInt32(list);
                int stride = Marshal.SizeOf(typeof(InterfaceInfo));
                for (int i = 0; i < count; i++)
                {
                    InterfaceInfo info = (InterfaceInfo)Marshal.PtrToStructure(
                        IntPtr.Add(list, 8 + i * stride), typeof(InterfaceInfo));
                    if (info.State != 1) continue; // wlan_interface_state_connected
                    int length;
                    IntPtr data;
                    // wlan_intf_opcode_current_connection == 7
                    Check(WlanQueryInterface(handle, ref info.Id, 7, IntPtr.Zero, out length, out data, IntPtr.Zero));
                    try
                    {
                        if (length < SsidOffset + 4) throw new InvalidOperationException("Invalid WLAN connection data.");
                        int size = Marshal.ReadInt32(data, SsidOffset);
                        if (size < 0 || size > 32) throw new InvalidOperationException("Invalid WLAN SSID length.");
                        byte[] bytes = new byte[size];
                        if (size > 0) Marshal.Copy(IntPtr.Add(data, SsidOffset + 4), bytes, 0, size);
                        string ssid = Encoding.UTF8.GetString(bytes);
                        result.Add(new WifiLink
                        {
                            Alias = ResolveAlias(info.Description),
                            Description = info.Description,
                            Ssid = ssid
                        });
                    }
                    finally
                    {
                        WlanFreeMemory(data);
                    }
                }
            }
            finally
            {
                if (list != IntPtr.Zero) WlanFreeMemory(list);
                WlanCloseHandle(handle, IntPtr.Zero);
            }
            return result;
        }

        /// <summary>Returns all wireless interfaces (connected or not) with their Windows alias.</summary>
        public static List<WlanAdapterInfo> GetAllWlanAdapters()
        {
            List<WlanAdapterInfo> result = new List<WlanAdapterInfo>();
            IntPtr handle, list = IntPtr.Zero;
            uint negotiated;
            Check(WlanOpenHandle(2, IntPtr.Zero, out negotiated, out handle));
            try
            {
                Check(WlanEnumInterfaces(handle, IntPtr.Zero, out list));
                int count = Marshal.ReadInt32(list);
                int stride = Marshal.SizeOf(typeof(InterfaceInfo));
                for (int i = 0; i < count; i++)
                {
                    InterfaceInfo info = (InterfaceInfo)Marshal.PtrToStructure(
                        IntPtr.Add(list, 8 + i * stride), typeof(InterfaceInfo));
                    result.Add(new WlanAdapterInfo
                    {
                        Alias = ResolveAlias(info.Description),
                        Description = info.Description,
                        State = info.State
                    });
                }
            }
            finally
            {
                if (list != IntPtr.Zero) WlanFreeMemory(list);
                WlanCloseHandle(handle, IntPtr.Zero);
            }
            return result;
        }

        /// <summary>Enumerates nearby visible SSIDs via the native WLAN API (no netsh / codepage issues).</summary>
        public static List<string> GetAvailableSsids()
        {
            List<string> result = new List<string>();
            IntPtr handle, list = IntPtr.Zero;
            uint negotiated;
            Check(WlanOpenHandle(2, IntPtr.Zero, out negotiated, out handle));
            try
            {
                Check(WlanEnumInterfaces(handle, IntPtr.Zero, out list));
                int count = Marshal.ReadInt32(list);
                int stride = Marshal.SizeOf(typeof(InterfaceInfo));
                List<InterfaceInfo> interfaces = new List<InterfaceInfo>();
                for (int i = 0; i < count; i++)
                {
                    interfaces.Add((InterfaceInfo)Marshal.PtrToStructure(
                        IntPtr.Add(list, 8 + i * stride), typeof(InterfaceInfo)));
                }
                // Ask the radio to do an active scan first; otherwise the cached list may only contain
                // the currently connected network (especially when both adapters are already connected).
                bool scanRequested = false;
                foreach (InterfaceInfo info in interfaces)
                {
                    try
                    {
                        Guid g = info.Id;
                        if (WlanScan(handle, ref g, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero) == 0) scanRequested = true;
                    }
                    catch { }
                }
                if (scanRequested) Thread.Sleep(2500);

                foreach (InterfaceInfo info in interfaces)
                {
                    IntPtr networks = IntPtr.Zero;
                    try
                    {
                        // flags: 0 = include hidden? use 0 (GENERATE_LEVEL_2... not needed)
                        Guid netGuid = info.Id;
                        Check(WlanGetAvailableNetworkList(handle, ref netGuid, 0, IntPtr.Zero, out networks));
                        int netCount = Marshal.ReadInt32(networks);
                        // WLAN_AVAILABLE_NETWORK: strProfileName[256] (512 bytes), then DOT11_SSID
                        // { uSSIDLength (4 bytes), ucSSID[32] } at offset 512.
                        const int ssidLengthOffset = 512;
                        const int ssidBytesOffset = 516;
                        const int netStride = 628;
                        for (int j = 0; j < netCount; j++)
                        {
                            IntPtr net = IntPtr.Add(networks, 8 + j * netStride);
                            int len = Marshal.ReadInt32(net, ssidLengthOffset);
                            if (len <= 0 || len > 32) continue;
                            byte[] bytes = new byte[len];
                            Marshal.Copy(IntPtr.Add(net, ssidBytesOffset), bytes, 0, len);
                            string ssid = DecodeSsid(bytes);
                            if (!string.IsNullOrEmpty(ssid) && !result.Contains(ssid)) result.Add(ssid);
                        }
                    }
                    finally
                    {
                        if (networks != IntPtr.Zero) WlanFreeMemory(networks);
                    }
                }
            }
            finally
            {
                if (list != IntPtr.Zero) WlanFreeMemory(list);
                WlanCloseHandle(handle, IntPtr.Zero);
            }
            return result;
        }

        private static string DecodeSsid(byte[] bytes)
        {
            try
            {
                string utf8 = new UTF8Encoding(false, true).GetString(bytes).Trim();
                if (!string.IsNullOrEmpty(utf8)) return utf8;
            }
            catch { }
            try { return Encoding.GetEncoding(936).GetString(bytes).Trim(); }
            catch { return Encoding.Default.GetString(bytes).Trim(); }
        }

        private static string ResolveAlias(string description)
        {
            try
            {
                foreach (NetworkInterface ni in NetworkInterface.GetAllNetworkInterfaces())
                {
                    if (!string.IsNullOrEmpty(ni.Description) &&
                        string.Equals(ni.Description, description, StringComparison.OrdinalIgnoreCase))
                        return ni.Name;
                }
            }
            catch { }
            return description; // fallback: keep description so logs still make sense
        }
    }
}