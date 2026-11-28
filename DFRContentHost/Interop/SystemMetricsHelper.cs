using System;
using System.Globalization;
using System.IO;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Runtime.InteropServices;

namespace DFRContentHost.Interop
{
    public sealed class SystemMetricsSnapshot
    {
        public int CpuLoadPercent { get; set; }
        public double RamUsedGb { get; set; }
        public double RamTotalGb { get; set; }
        public double DiskFreeGb { get; set; }
        public double RxBytesPerSec { get; set; }
        public double TxBytesPerSec { get; set; }
        public string LocalIp { get; set; } = "No IP";
    }

    public sealed class SystemMetricsHelper
    {
        [StructLayout(LayoutKind.Sequential)]
        private struct FILETIME
        {
            public uint dwLowDateTime;
            public uint dwHighDateTime;
            public ulong ToUInt64() => ((ulong)dwHighDateTime << 32) | dwLowDateTime;
        }

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Auto)]
        private struct MEMORYSTATUSEX
        {
            public uint dwLength;
            public uint dwMemoryLoad;
            public ulong ullTotalPhys;
            public ulong ullAvailPhys;
            public ulong ullTotalPageFile;
            public ulong ullAvailPageFile;
            public ulong ullTotalVirtual;
            public ulong ullAvailVirtual;
            public ulong ullAvailExtendedVirtual;
        }

        [DllImport("kernel32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool GetSystemTimes(out FILETIME idleTime, out FILETIME kernelTime, out FILETIME userTime);

        [DllImport("kernel32.dll", CharSet = CharSet.Auto, SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool GlobalMemoryStatusEx(ref MEMORYSTATUSEX lpBuffer);

        private ulong _prevIdle;
        private ulong _prevKernel;
        private ulong _prevUser;
        private bool _hasCpuSample;

        private long _prevRxBytes;
        private long _prevTxBytes;
        private DateTime _prevNetUtc = DateTime.MinValue;
        private string _cachedIp = "No IP";
        private DateTime _lastSlowRefreshUtc = DateTime.MinValue;
        private double _cachedDiskFreeGb = 0.0;

        public SystemMetricsSnapshot Sample()
        {
            var snap = new SystemMetricsSnapshot();

            // 1. CPU Load % via GetSystemTimes delta
            try
            {
                if (GetSystemTimes(out FILETIME idleFt, out FILETIME kernelFt, out FILETIME userFt))
                {
                    ulong idle = idleFt.ToUInt64();
                    ulong kernel = kernelFt.ToUInt64();
                    ulong user = userFt.ToUInt64();

                    if (_hasCpuSample)
                    {
                        ulong dIdle = idle >= _prevIdle ? idle - _prevIdle : 0;
                        ulong dKernel = kernel >= _prevKernel ? kernel - _prevKernel : 0;
                        ulong dUser = user >= _prevUser ? user - _prevUser : 0;
                        ulong total = dKernel + dUser;
                        if (total > 0)
                        {
                            double busy = Math.Max(0.0, Math.Min(100.0, ((double)(total - dIdle) / total) * 100.0));
                            snap.CpuLoadPercent = (int)Math.Round(busy);
                        }
                    }

                    _prevIdle = idle;
                    _prevKernel = kernel;
                    _prevUser = user;
                    _hasCpuSample = true;
                }
            }
            catch { }

            // 2. RAM Used / Total GB via GlobalMemoryStatusEx
            try
            {
                var mem = new MEMORYSTATUSEX { dwLength = (uint)Marshal.SizeOf(typeof(MEMORYSTATUSEX)) };
                if (GlobalMemoryStatusEx(ref mem) && mem.ullTotalPhys > 0)
                {
                    const double Gb = 1024.0 * 1024.0 * 1024.0;
                    snap.RamTotalGb = mem.ullTotalPhys / Gb;
                    snap.RamUsedGb = (mem.ullTotalPhys - mem.ullAvailPhys) / Gb;
                }
            }
            catch { }

            // 3. Disk C: Free GB & Local IPv4 (cached every 8 seconds)
            DateTime now = DateTime.UtcNow;
            if ((now - _lastSlowRefreshUtc).TotalSeconds >= 8.0)
            {
                _lastSlowRefreshUtc = now;
                try
                {
                    var drive = new DriveInfo("C");
                    if (drive.IsReady)
                    {
                        _cachedDiskFreeGb = drive.AvailableFreeSpace / (1024.0 * 1024.0 * 1024.0);
                    }
                }
                catch { }

                _cachedIp = ResolvePreferredLocalIpv4();
            }
            snap.DiskFreeGb = _cachedDiskFreeGb;
            snap.LocalIp = _cachedIp;

            // 4. Network RX / TX Bytes per Second across active real interfaces
            try
            {
                long totalRx = 0;
                long totalTx = 0;
                foreach (var ni in NetworkInterface.GetAllNetworkInterfaces())
                {
                    if (ni.OperationalStatus != OperationalStatus.Up) continue;
                    if (ni.NetworkInterfaceType == NetworkInterfaceType.Loopback ||
                        ni.NetworkInterfaceType == NetworkInterfaceType.Tunnel) continue;

                    // Skip Apple T2 USB NCM link-local adapter (169.254.84.1)
                    if (ni.Description != null &&
                        ni.Description.IndexOf("Apple T2 USB NCM", StringComparison.OrdinalIgnoreCase) >= 0) continue;

                    var stats = ni.GetIPStatistics();
                    totalRx += stats.BytesReceived;
                    totalTx += stats.BytesSent;
                }

                if (_prevNetUtc != DateTime.MinValue)
                {
                    double dt = (now - _prevNetUtc).TotalSeconds;
                    if (dt > 0.25 && totalRx >= _prevRxBytes && totalTx >= _prevTxBytes)
                    {
                        snap.RxBytesPerSec = (totalRx - _prevRxBytes) / dt;
                        snap.TxBytesPerSec = (totalTx - _prevTxBytes) / dt;
                    }
                }

                _prevRxBytes = totalRx;
                _prevTxBytes = totalTx;
                _prevNetUtc = now;
            }
            catch { }

            return snap;
        }

        private static string ResolvePreferredLocalIpv4()
        {
            try
            {
                string fallbackIp = null;
                foreach (var ni in NetworkInterface.GetAllNetworkInterfaces())
                {
                    if (ni.OperationalStatus != OperationalStatus.Up) continue;
                    if (ni.NetworkInterfaceType == NetworkInterfaceType.Loopback ||
                        ni.NetworkInterfaceType == NetworkInterfaceType.Tunnel) continue;

                    var props = ni.GetIPProperties();
                    foreach (var ua in props.UnicastAddresses)
                    {
                        if (ua.Address.AddressFamily != AddressFamily.InterNetwork) continue;
                        string ip = ua.Address.ToString();
                        if (ip.StartsWith("169.254.", StringComparison.Ordinal) || ip.StartsWith("127.", StringComparison.Ordinal))
                        {
                            continue;
                        }

                        // Prefer interface with an active default gateway (Wi-Fi / LAN)
                        if (props.GatewayAddresses != null && props.GatewayAddresses.Count > 0)
                        {
                            return ip;
                        }
                        if (fallbackIp == null) fallbackIp = ip;
                    }
                }
                return fallbackIp ?? "Offline";
            }
            catch
            {
                return "Offline";
            }
        }

        public static string FormatRate(double bytesPerSec)
        {
            if (bytesPerSec < 1024.0) return "0K";
            if (bytesPerSec < 1024.0 * 1024.0)
            {
                return Math.Round(bytesPerSec / 1024.0).ToString("0", CultureInfo.InvariantCulture) + "K";
            }
            return (bytesPerSec / (1024.0 * 1024.0)).ToString("0.0", CultureInfo.InvariantCulture) + "M";
        }
    }
}
