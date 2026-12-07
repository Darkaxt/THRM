using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using LibreHardwareMonitor.Hardware;
using LibreHardwareMonitor.Hardware.Gpu;

namespace THRM.TempBridge
{
    // One immutable-for-the-sample snapshot, shared by refresh and collection.
    internal sealed class GpuPowerStateGate
    {
        private readonly HashSet<string> sleepingDevices;
        private bool allNvidiaAsleep;
        private static readonly Guid DisplayClass = new Guid("4D36E968-E325-11CE-BFC1-08002BE10318");
        private static readonly Guid PowerDataFormat = new Guid("A45C254E-DF1C-4EFD-8020-67D146A850E0");

        internal GpuPowerStateGate(IEnumerable<string> sleepingDevices, bool allNvidiaAsleep)
        {
            this.sleepingDevices = new HashSet<string>(sleepingDevices, StringComparer.OrdinalIgnoreCase);
            this.allNvidiaAsleep = allNvidiaAsleep;
        }

        internal static GpuPowerStateGate Capture(IComputer computer)
        {
            var snapshot = new GpuPowerStateGate(Array.Empty<string>(), false);
            if (computer != null && computer.Hardware.Any(h => h.HardwareType == HardwareType.GpuNvidia))
                snapshot.ReadSleepingDevices();
            return snapshot;
        }

        internal bool ShouldSkip(IHardware hardware)
        {
            return ShouldSkip(hardware.HardwareType, (hardware as GenericGpu)?.DeviceId);
        }

        internal bool ShouldSkip(HardwareType type, string deviceId)
        {
            if (type != HardwareType.GpuNvidia) return false;
            return string.IsNullOrEmpty(deviceId) ? allNvidiaAsleep : sleepingDevices.Contains(deviceId);
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct DeviceInfo
        {
            public uint Size;
            public Guid ClassGuid;
            public uint DevInst;
            public IntPtr Reserved;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct PropertyKey
        {
            public Guid Format;
            public uint Id;
        }

        [DllImport("setupapi.dll", CharSet = CharSet.Unicode, ExactSpelling = true, SetLastError = true)]
        private static extern IntPtr SetupDiGetClassDevsW(ref Guid classGuid, IntPtr enumerator, IntPtr parent, uint flags);
        [DllImport("setupapi.dll", ExactSpelling = true, SetLastError = true)]
        private static extern bool SetupDiEnumDeviceInfo(IntPtr set, uint index, ref DeviceInfo info);
        [DllImport("setupapi.dll", CharSet = CharSet.Unicode, ExactSpelling = true, SetLastError = true)]
        private static extern bool SetupDiGetDeviceInstanceIdW(IntPtr set, ref DeviceInfo info, StringBuilder id, uint size, out uint required);
        [DllImport("setupapi.dll", SetLastError = true)]
        private static extern bool SetupDiDestroyDeviceInfoList(IntPtr set);
        [DllImport("cfgmgr32.dll", ExactSpelling = true)]
        private static extern uint CM_Get_DevNode_PropertyW(uint instance, ref PropertyKey key, out uint type, IntPtr buffer, ref uint size, uint flags);

        private void ReadSleepingDevices()
        {
            Guid displayClass = DisplayClass;
            IntPtr set = SetupDiGetClassDevsW(ref displayClass, IntPtr.Zero, IntPtr.Zero, 2);
            if (set == IntPtr.Zero || set == new IntPtr(-1)) return;
            try
            {
                bool allAsleep = true;
                var id = new StringBuilder(256);
                var info = new DeviceInfo { Size = (uint)Marshal.SizeOf(typeof(DeviceInfo)) };
                for (uint index = 0; SetupDiEnumDeviceInfo(set, index, ref info); index++)
                {
                    id.Clear();
                    if (!SetupDiGetDeviceInstanceIdW(set, ref info, id, (uint)id.Capacity, out _))
                    {
                        allAsleep = false;
                        continue;
                    }
                    string instanceId = id.ToString();
                    if (!instanceId.StartsWith(@"PCI\VEN_10DE&", StringComparison.OrdinalIgnoreCase)) continue;
                    if (ReadDevicePowerState(info.DevInst) == 4) sleepingDevices.Add(instanceId);
                    else allAsleep = false;
                }
                allNvidiaAsleep = Marshal.GetLastWin32Error() == 259 && allAsleep && sleepingDevices.Count > 0;
            }
            finally { SetupDiDestroyDeviceInfoList(set); }
        }

        private static int ReadDevicePowerState(uint instance)
        {
            var key = new PropertyKey { Format = PowerDataFormat, Id = 32 };
            uint size = 256;
            IntPtr buffer = Marshal.AllocHGlobal((int)size);
            try
            {
                uint result = CM_Get_DevNode_PropertyW(instance, ref key, out uint type, buffer, ref size, 0);
                return result == 0 && type == 0x1003 && size >= 8 ? Marshal.ReadInt32(buffer, 4) : -1;
            }
            finally { Marshal.FreeHGlobal(buffer); }
        }
    }
}
