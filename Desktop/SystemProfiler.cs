using System;
using System.IO;
using System.Text.RegularExpressions;
using Microsoft.Win32;

namespace CaiDesktop {
    public sealed class SystemCapabilities {
        public string CpuName { get; set; }
        public int CpuLogicalCores { get; set; }
        public double TotalRamGb { get; set; }
        public double AvailableRamGb { get; set; }
        public string GpuName { get; set; }
        public double GpuVramGb { get; set; }
        public double DiskFreeGb { get; set; }
        public double DiskTotalGb { get; set; }
        public bool IsLowMemoryDevice => TotalRamGb <= 8.5;
    }

    public static class SystemProfiler {
        private static SystemCapabilities _cached;

        public static SystemCapabilities Profile(bool forceRefresh = false) {
            if (_cached != null && !forceRefresh) return _cached;

            // CPU Name and Cores
            int logicalCores = Environment.ProcessorCount;
            string cpuName = "Unknown CPU";
            try {
                var regVal = Registry.GetValue(@"HKEY_LOCAL_MACHINE\HARDWARE\DESCRIPTION\System\CentralProcessor\0", "ProcessorNameString", null) as string;
                if (!string.IsNullOrWhiteSpace(regVal)) {
                    cpuName = Regex.Replace(regVal.Trim(), @"\s+", " ");
                } else {
                    var envVal = Environment.GetEnvironmentVariable("PROCESSOR_IDENTIFIER");
                    if (!string.IsNullOrWhiteSpace(envVal)) cpuName = envVal.Trim();
                }
            } catch {
                var envVal = Environment.GetEnvironmentVariable("PROCESSOR_IDENTIFIER");
                if (!string.IsNullOrWhiteSpace(envVal)) cpuName = envVal.Trim();
            }

            // RAM
            double totalRamGb = 8.0;
            double availRamGb = 4.0;
            try {
                var compInfo = new Microsoft.VisualBasic.Devices.ComputerInfo();
                totalRamGb = compInfo.TotalPhysicalMemory / 1073741824.0;
                availRamGb = compInfo.AvailablePhysicalMemory / 1073741824.0;
            } catch { }

            // GPU & VRAM
            string gpuName = "Standard Display Adapter";
            double gpuVramGb = 0.0;
            try {
                using (var baseKey = Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Control\Class\{4d36e968-e325-11ce-bfc1-08002be10318}")) {
                    if (baseKey != null) {
                        foreach (var subName in baseKey.GetSubKeyNames()) {
                            if (subName.Length == 4 && int.TryParse(subName, out _)) {
                                using (var sub = baseKey.OpenSubKey(subName)) {
                                    if (sub != null) {
                                        var desc = sub.GetValue("DriverDesc") as string;
                                        if (!string.IsNullOrEmpty(desc) && !desc.Equals("Microsoft Basic Display Adapter", StringComparison.OrdinalIgnoreCase)) {
                                            gpuName = desc;
                                            var qw = sub.GetValue("HardwareInformation.qwMemorySize");
                                            if (qw is long ql && ql > 0) {
                                                gpuVramGb = ql / 1073741824.0;
                                            } else if (qw is byte[] qb && qb.Length >= 8) {
                                                long val = BitConverter.ToInt64(qb, 0);
                                                if (val > 0) gpuVramGb = val / 1073741824.0;
                                            } else {
                                                var mem = sub.GetValue("HardwareInformation.MemorySize");
                                                if (mem is int mi && mi > 0) {
                                                    gpuVramGb = (uint)mi / 1073741824.0;
                                                } else if (mem is byte[] mb && mb.Length >= 4) {
                                                    uint val = BitConverter.ToUInt32(mb, 0);
                                                    if (val > 0) gpuVramGb = val / 1073741824.0;
                                                }
                                            }
                                            break;
                                        }
                                    }
                                }
                            }
                        }
                    }
                }
            } catch { }

            // Disk
            double diskFreeGb = 0.0;
            double diskTotalGb = 0.0;
            try {
                string localApp = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
                string root = Path.GetPathRoot(localApp);
                if (string.IsNullOrEmpty(root)) root = "C:\\";
                var drive = new DriveInfo(root);
                diskFreeGb = drive.AvailableFreeSpace / 1073741824.0;
                diskTotalGb = drive.TotalSize / 1073741824.0;
            } catch { }

            var caps = new SystemCapabilities {
                CpuName = cpuName,
                CpuLogicalCores = logicalCores,
                TotalRamGb = totalRamGb,
                AvailableRamGb = availRamGb,
                GpuName = gpuName,
                GpuVramGb = gpuVramGb,
                DiskFreeGb = diskFreeGb,
                DiskTotalGb = diskTotalGb
            };

            _cached = caps;
            return caps;
        }

        public static (string tier, string badge, string speed, string hexColor) Evaluate(int modelRamGb, SystemCapabilities caps) {
            double hostRam = caps != null ? caps.TotalRamGb : 8.0;
            return Evaluate((double)modelRamGb, hostRam);
        }

        public static (string tier, string badge, string speed, string hexColor) Evaluate(double modelRamGb, SystemCapabilities caps) {
            double hostRam = caps != null ? caps.TotalRamGb : 8.0;
            return Evaluate(modelRamGb, hostRam);
        }

        public static (string tier, string badge, string speed, string hexColor) Evaluate(double modelRamGb, double hostTotalRamGb) {
            bool isLowMem = hostTotalRamGb <= 8.5;
            if (isLowMem) {
                if (modelRamGb <= 4.0) {
                    return ("Fast", "Fast on this device", "28-45 t/s", "#107C41");
                } else if (modelRamGb <= 8.0) {
                    return ("Balanced", "Acceptable performance", "12-22 t/s", "#F2C811");
                } else {
                    return ("Heavy", "May exceed 8GB ceiling", "< 8 t/s", "#EA4335");
                }
            } else {
                if (modelRamGb <= 8.0) {
                    return ("Fast", "Fast on this device", "35-60 t/s", "#107C41");
                } else if (modelRamGb <= 16.0) {
                    return ("Balanced", "Balanced performance", "20-35 t/s", "#F2C811");
                } else {
                    return ("Heavy", "Resource intensive", "8-18 t/s", "#EA4335");
                }
            }
        }
    }
}
