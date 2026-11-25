using System;
using System.Runtime.InteropServices;

namespace LiveAlbum.Core
{
    /// <summary>
    /// Memory tiers. Always compare in GB floats: a "16GB" box reports 16054MB,
    /// so an integer-MB comparison silently drops it into the 8GB tier.
    /// </summary>
    public static class MemoryProfile
    {
        private static long _totalPhysicalMB;

        public static long TotalPhysicalMB
        {
            get
            {
                if (_totalPhysicalMB == 0) _totalPhysicalMB = DetectTotalMB();
                return _totalPhysicalMB;
            }
        }

        /// <summary>Test hook: pretend to be a different machine.</summary>
        public static void OverrideForTests(long totalPhysicalMB) => _totalPhysicalMB = totalPhysicalMB;

        private static double TotalGB => TotalPhysicalMB / 1024.0;

        public static int TranscodeWorkers(PerfMode mode)
        {
            switch (mode)
            {
                case PerfMode.Eco: return 1;
                case PerfMode.Fast: return TotalGB < 9 ? 1 : 2;
                default: return TotalGB < 9 ? 1 : 2;
            }
        }

        public static long ThumbnailBudgetBytes
        {
            get
            {
                double gb = TotalGB;
                if (gb < 9) return 32L * 1024 * 1024;
                if (gb < 24) return 48L * 1024 * 1024;
                return 64L * 1024 * 1024;
            }
        }

        public static int HoverPoolSize => TotalGB < 9 ? 1 : 2;

        public static int ViewerMaxLongEdge => TotalGB >= 24 ? 3840 : 2560;

        public static int PosterMaxLongEdge => 1280;

        [StructLayout(LayoutKind.Sequential)]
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
        private static extern bool GlobalMemoryStatusEx(ref MEMORYSTATUSEX lpBuffer);

        private static long DetectTotalMB()
        {
            var status = new MEMORYSTATUSEX();
            status.dwLength = (uint)Marshal.SizeOf(typeof(MEMORYSTATUSEX));
            if (!GlobalMemoryStatusEx(ref status)) return 8192;
            return (long)(status.ullTotalPhys / (1024UL * 1024UL));
        }
    }
}