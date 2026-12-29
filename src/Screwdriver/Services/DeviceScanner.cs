using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using Screwdriver.Core;

namespace Screwdriver.Services
{
    /// <summary>Takılı aygıtları ve sürücülerini SetupAPI ile okur. Yönetici izni gerekmez.</summary>
    public static class DeviceScanner
    {
        private const uint DIGCF_PRESENT = 0x02, DIGCF_ALLCLASSES = 0x04;
        private const uint TypeUInt32 = 0x07, TypeFileTime = 0x10, TypeString = 0x12, TypeStringList = 0x2012;

        private static readonly Guid DeviceProps = new Guid("a45c254e-df1c-4efd-8020-67d146a850e0");
        private static readonly Guid DriverProps = new Guid("a8b865dd-2e3d-4094-ad97-e593a70c75d6");
        private static readonly Guid StatusProps = new Guid("4340a6c5-93fa-4706-972c-7b648008a5a7");

        private static readonly Guid InstallProps = new Guid("83da6326-97a6-4088-9453-a1923f573b29");

        public static IReadOnlyList<InstalledDevice> GetDevices()
        {
            var set = SetupDiGetClassDevsW(IntPtr.Zero, null, IntPtr.Zero, DIGCF_PRESENT | DIGCF_ALLCLASSES);
            if (set == new IntPtr(-1)) throw new Win32Exception(Marshal.GetLastWin32Error());
            try
            {
                var devices = new List<InstalledDevice>();
                var info = new SP_DEVINFO_DATA { cbSize = (uint)Marshal.SizeOf<SP_DEVINFO_DATA>() };
                for (uint i = 0; SetupDiEnumDeviceInfo(set, i, ref info); i++) devices.Add(Read(set, ref info));
                return devices;
            }
            finally { SetupDiDestroyDeviceInfoList(set); }
        }

        private static InstalledDevice Read(IntPtr set, ref SP_DEVINFO_DATA info)
        {
            var id = new StringBuilder(512);
            SetupDiGetDeviceInstanceIdW(set, ref info, id, (uint)id.Capacity, out _);
            var name = GetString(set, ref info, DeviceProps, 14);
            if (name.Length == 0) name = GetString(set, ref info, DeviceProps, 2);

            return new InstalledDevice
            {
                InstanceId = id.ToString(),
                Name = name.Length > 0 ? name : L.T("Bilinmeyen aygıt"),
                DeviceClass = GetString(set, ref info, DeviceProps, 9),
                HardwareIds = GetList(set, ref info, DeviceProps, 3),
                CompatibleIds = GetList(set, ref info, DeviceProps, 4),
                DriverDate = GetDate(set, ref info, DriverProps, 2),
                InstallDate = GetDate(set, ref info, InstallProps, 100)?.ToLocalTime(),
                DriverVersion = Versions.Parse(GetString(set, ref info, DriverProps, 3)),
                InfName = GetString(set, ref info, DriverProps, 5),
                MatchingId = GetString(set, ref info, DriverProps, 8),
                Provider = GetString(set, ref info, DriverProps, 9),
                ProblemCode = GetInt(set, ref info, StatusProps, 3),
            };
        }

        private static byte[]? GetRaw(IntPtr set, ref SP_DEVINFO_DATA info, Guid category, uint pid, uint expectedType)
        {
            var key = new DEVPROPKEY { fmtid = category, pid = pid };
            SetupDiGetDevicePropertyW(set, ref info, ref key, out _, null, 0, out var size, 0);
            if (size == 0) return null;
            var buffer = new byte[size];
            return SetupDiGetDevicePropertyW(set, ref info, ref key, out var type, buffer, size, out _, 0) && type == expectedType
                ? buffer : null;
        }

        private static string GetString(IntPtr set, ref SP_DEVINFO_DATA info, Guid category, uint pid)
        {
            var raw = GetRaw(set, ref info, category, pid, TypeString);
            return raw == null ? "" : Encoding.Unicode.GetString(raw).TrimEnd('\0').Trim();
        }

        private static IReadOnlyList<string> GetList(IntPtr set, ref SP_DEVINFO_DATA info, Guid category, uint pid)
        {
            var raw = GetRaw(set, ref info, category, pid, TypeStringList);
            return raw == null
                ? Array.Empty<string>()
                : Encoding.Unicode.GetString(raw).Split(new[] { '\0' }, StringSplitOptions.RemoveEmptyEntries);
        }

        private static DateTime? GetDate(IntPtr set, ref SP_DEVINFO_DATA info, Guid category, uint pid)
        {
            var raw = GetRaw(set, ref info, category, pid, TypeFileTime);
            return raw == null ? null : DateTime.FromFileTimeUtc(BitConverter.ToInt64(raw, 0));
        }

        private static int GetInt(IntPtr set, ref SP_DEVINFO_DATA info, Guid category, uint pid)
        {
            var raw = GetRaw(set, ref info, category, pid, TypeUInt32);
            return raw == null ? 0 : BitConverter.ToInt32(raw, 0);
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct SP_DEVINFO_DATA { public uint cbSize; public Guid ClassGuid; public uint DevInst; public IntPtr Reserved; }

        [StructLayout(LayoutKind.Sequential)]
        private struct DEVPROPKEY { public Guid fmtid; public uint pid; }

        [DllImport("setupapi.dll", SetLastError = true, CharSet = CharSet.Unicode)]
        private static extern IntPtr SetupDiGetClassDevsW(IntPtr classGuid, string? enumerator, IntPtr parent, uint flags);

        [DllImport("setupapi.dll", SetLastError = true)]
        private static extern bool SetupDiEnumDeviceInfo(IntPtr set, uint index, ref SP_DEVINFO_DATA info);

        [DllImport("setupapi.dll", SetLastError = true)]
        private static extern bool SetupDiDestroyDeviceInfoList(IntPtr set);

        [DllImport("setupapi.dll", SetLastError = true, CharSet = CharSet.Unicode)]
        private static extern bool SetupDiGetDeviceInstanceIdW(IntPtr set, ref SP_DEVINFO_DATA info, StringBuilder id, uint size, out uint required);

        [DllImport("setupapi.dll", SetLastError = true, CharSet = CharSet.Unicode)]
        private static extern bool SetupDiGetDevicePropertyW(IntPtr set, ref SP_DEVINFO_DATA info, ref DEVPROPKEY key,
            out uint type, byte[]? buffer, uint size, out uint required, uint flags);
    }
}
