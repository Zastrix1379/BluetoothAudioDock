using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Threading;
using Microsoft.Win32.SafeHandles;

namespace BatteryBar
{
    internal enum DeviceKind { Generic, Mouse, Headset, Keyboard, Gamepad }

    internal sealed class Reading
    {
        internal readonly int? Level;
        internal readonly string Status;
        internal readonly string Link;
        internal readonly DateTime? Updated;
        internal readonly string Id, Name, Source;
        internal readonly DeviceKind Kind;
        internal readonly bool Connected;
        internal static readonly Reading Empty = new Reading(null, "无可显示设备", "—", null, "—", connected: false);


        internal Reading(int? level, string status, string link, string id = null, string name = null,
            DeviceKind kind = DeviceKind.Generic, string source = null, bool fresh = true, bool connected = true)
        {
            Level = level;
            Status = status;
            Link = link;
            Updated = level.HasValue && fresh ? DateTime.Now : (DateTime?)null;
            Id = id;
            Name = name;
            Kind = kind;
            Source = source;
            Connected = connected && level.HasValue;
        }

        // 复制一份读数并替换显示名称或图标（用于设备别名/自定义图标），保留原读取时间。
        internal Reading(Reading source, string name, DeviceKind kind)
        {
            Level = source.Level;
            Status = source.Status;
            Link = source.Link;
            Updated = source.Updated;
            Id = source.Id;
            Name = name;
            Kind = kind;
            Source = source.Source;
            Connected = source.Connected;
        }

        internal bool Charging { get { return Status == "充电中"; } }

        internal string Value { get { return Level.HasValue ? Level.Value + "%" : "—"; } }
    }

    internal static partial class Hid
    {
        [StructLayout(LayoutKind.Sequential)]
        private struct InterfaceData
        {
            internal int Size;
            internal Guid Class;
            internal int Flags;
            internal IntPtr Reserved;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct Overlap
        {
            internal IntPtr InternalLow, InternalHigh;
            internal int Offset, OffsetHigh;
            internal IntPtr Event;
        }

        internal static List<HidDevice> Discover()
        {
            Guid guid;
            HidD_GetHidGuid(out guid);
            var paths = new List<HidDevice>();
            IntPtr set = SetupDiGetClassDevs(ref guid, IntPtr.Zero, IntPtr.Zero, 0x12);
            if (set == new IntPtr(-1)) return paths;
            try
            {
                for (uint i = 0; ; i++)
                {
                    var data = new InterfaceData { Size = Marshal.SizeOf(typeof(InterfaceData)) };
                    if (!SetupDiEnumDeviceInterfaces(set, IntPtr.Zero, ref guid, i, ref data)) break;
                    int size;
                    SetupDiGetDeviceInterfaceDetail(set, ref data, IntPtr.Zero, 0, out size, IntPtr.Zero);
                    if (size < 8 || size > 65536) continue;
                    IntPtr detail = Marshal.AllocHGlobal(size);
                    try
                    {
                        Marshal.WriteInt32(detail, IntPtr.Size == 8 ? 8 : 6);
                        var node = new Pnp.DeviceInfo { Size = Marshal.SizeOf(typeof(Pnp.DeviceInfo)) };
                        if (GetInterfaceWithNode(set, ref data, detail, size, out size, ref node))
                            paths.Add(new HidDevice(Marshal.PtrToStringUni(IntPtr.Add(detail, 4)).ToLowerInvariant(), node.Node));
                    }
                    finally { Marshal.FreeHGlobal(detail); }
                }
            }
            finally { SetupDiDestroyDeviceInfoList(set); }
            return paths;
        }

        internal static SafeFileHandle Open(string path, bool overlapped)
        {
            return CreateFile(path, 0xc0000000, 3, IntPtr.Zero, 3, overlapped ? 0x40000000u : 0u, IntPtr.Zero);
        }

        internal static bool Capabilities(SafeFileHandle handle, out int page, out int input, out int output, out int feature)
        {
            page = input = output = feature = 0;
            IntPtr descriptor;
            if (!HidD_GetPreparsedData(handle, out descriptor)) return false;
            IntPtr caps = Marshal.AllocHGlobal(64);
            try
            {
                if (HidP_GetCaps(descriptor, caps) != 0x00110000) return false;
                page = (ushort)Marshal.ReadInt16(caps, 2);
                input = (ushort)Marshal.ReadInt16(caps, 4);
                output = (ushort)Marshal.ReadInt16(caps, 6);
                feature = (ushort)Marshal.ReadInt16(caps, 8);
                return true;
            }
            finally
            {
                Marshal.FreeHGlobal(caps);
                HidD_FreePreparsedData(descriptor);
            }
        }

        internal static int Transfer(SafeFileHandle handle, byte[] bytes, bool write, int timeout)
        {
            using (var ready = new EventWaitHandle(false, EventResetMode.ManualReset))
            {
                IntPtr overlap = Marshal.AllocHGlobal(Marshal.SizeOf(typeof(Overlap)));
                GCHandle pin = GCHandle.Alloc(bytes, GCHandleType.Pinned);
                try
                {
                    Marshal.StructureToPtr(new Overlap { Event = ready.SafeWaitHandle.DangerousGetHandle() }, overlap, false);
                    int transferred;
                    bool ok = write
                        ? WriteFile(handle, pin.AddrOfPinnedObject(), bytes.Length, out transferred, overlap)
                        : ReadFile(handle, pin.AddrOfPinnedObject(), bytes.Length, out transferred, overlap);
                    if (ok) return transferred;
                    if (Marshal.GetLastWin32Error() != 997) return -1;
                    if (!ready.WaitOne(timeout))
                    {
                        CancelIoEx(handle, overlap);
                        GetOverlappedResult(handle, overlap, out transferred, true);
                        return -1;
                    }
                    return GetOverlappedResult(handle, overlap, out transferred, false) ? transferred : -1;
                }
                finally
                {
                    pin.Free();
                    Marshal.FreeHGlobal(overlap);
                }
            }
        }

        [DllImport("hid.dll")] private static extern void HidD_GetHidGuid(out Guid guid);
        [DllImport("hid.dll")] [return: MarshalAs(UnmanagedType.U1)] private static extern bool HidD_GetPreparsedData(SafeFileHandle file, out IntPtr data);
        [DllImport("hid.dll")] [return: MarshalAs(UnmanagedType.U1)] private static extern bool HidD_FreePreparsedData(IntPtr data);
        [DllImport("hid.dll")] private static extern int HidP_GetCaps(IntPtr data, IntPtr caps);
        [DllImport("hid.dll")] [return: MarshalAs(UnmanagedType.U1)] internal static extern bool HidD_SetFeature(SafeFileHandle file, byte[] report, int length);
        [DllImport("hid.dll")] [return: MarshalAs(UnmanagedType.U1)] internal static extern bool HidD_GetFeature(SafeFileHandle file, [In, Out] byte[] report, int length);
        [DllImport("setupapi.dll", CharSet = CharSet.Unicode, SetLastError = true)] private static extern IntPtr SetupDiGetClassDevs(ref Guid guid, IntPtr enumerator, IntPtr parent, int flags);
        [DllImport("setupapi.dll", SetLastError = true)] private static extern bool SetupDiEnumDeviceInterfaces(IntPtr set, IntPtr device, ref Guid guid, uint index, ref InterfaceData data);
        [DllImport("setupapi.dll", CharSet = CharSet.Unicode, SetLastError = true)] private static extern bool SetupDiGetDeviceInterfaceDetail(IntPtr set, ref InterfaceData data, IntPtr detail, int size, out int required, IntPtr device);
        [DllImport("setupapi.dll", EntryPoint = "SetupDiGetDeviceInterfaceDetailW", ExactSpelling = true, SetLastError = true)]
        private static extern bool GetInterfaceWithNode(IntPtr set, ref InterfaceData data, IntPtr detail, int size,
            out int required, ref Pnp.DeviceInfo device);
        [DllImport("setupapi.dll")] private static extern bool SetupDiDestroyDeviceInfoList(IntPtr set);
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)] private static extern SafeFileHandle CreateFile(string path, uint access, int share, IntPtr security, int creation, uint flags, IntPtr template);
        [DllImport("kernel32.dll", SetLastError = true)] private static extern bool ReadFile(SafeFileHandle file, IntPtr bytes, int length, out int transferred, IntPtr overlap);
        [DllImport("kernel32.dll", SetLastError = true)] private static extern bool WriteFile(SafeFileHandle file, IntPtr bytes, int length, out int transferred, IntPtr overlap);
        [DllImport("kernel32.dll", SetLastError = true)] private static extern bool CancelIoEx(SafeFileHandle file, IntPtr overlap);
        [DllImport("kernel32.dll", SetLastError = true)] private static extern bool GetOverlappedResult(SafeFileHandle file, IntPtr overlap, out int transferred, bool wait);
    }
}
