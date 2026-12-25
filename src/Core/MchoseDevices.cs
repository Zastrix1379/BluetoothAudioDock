using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
using Microsoft.Win32.SafeHandles;

namespace BatteryBar
{
    // 迈从（MCHOSE）2.4G 外设读取器。
    //
    // 鼠标 A7 V2 Pro（3837:100A 接收器 / 3837:4018 有线）
    //   集合 0xFF01，feature >= 21
    //   触发：FEATURE 报告 0x11，负载与 0xFF 异或（明文 0B AA），即 [F4 55 FF ...]
    //   应答：INPUT 报告 0x13，去掉报告号后整帧 XOR 0xFF
    //         [0]=0xE2 状态帧，[3]!=0 充电，[4]=电量%，[9..]=设备名 ASCII
    //
    // 键盘 K87S 2.4G（3837:3033）
    //   集合 0001:0000，无报告号，64 字节 in/out，无 feature 报告
    //   请求：[0x55][cmd][0][0][len][off 3B][csum][0...]，csum = (0x5A - sum(前8字节)) & 0xFF
    //   电量：cmd=0x05，len=0x38 -> 应答 [1]=0xAA，data[32] 低 7 位=电量，bit7=充电
    internal sealed class MchoseProtocol : IBatteryProtocol
    {
        private const string MouseReceiverId = "vid_3837&pid_100a";
        private const string MouseWiredId = "vid_3837&pid_4018";
        private const string KeyboardId = "vid_3837&pid_3033";

        private const int MouseTimeout = 900;
        private const int KeyboardTimeout = 700;

        public void Scan(DiscoverySnapshot snapshot, List<Reading> output)
        {
            ScanMouse(snapshot, output);
            ScanKeyboard(snapshot, output);
        }

        private static string StableId(HidDevice device)
        {
            string id = Pnp.ContainerId(device.Node);
            return id ?? device.Path;
        }

        // ── 鼠标 ─────────────────────────────────────────────────────────
        private static void ScanMouse(DiscoverySnapshot snapshot, List<Reading> output)
        {
            string id = null, name = null;
            int? level = null;
            bool charging = false, wired = false, sawTarget = false;

            foreach (HidDevice device in snapshot.Interfaces)
            {
                bool isWired = device.Path.Contains(MouseWiredId);
                if (!isWired && !device.Path.Contains(MouseReceiverId)) continue;

                int? found;
                bool charge;
                string product;
                if (!TryReadMouse(device, out found, out charge, out product)) continue;

                sawTarget = true;
                snapshot.ClaimedPaths.Add(device.Path);
                if (found.HasValue && !level.HasValue)
                {
                    level = found;
                    charging = charge;
                    wired = isWired;
                    name = product;
                    id = StableId(device);
                }
                else if (id == null)
                {
                    id = StableId(device);
                }
            }

            if (!sawTarget) return;
            string link = wired ? "USB 有线" : "2.4 GHz";
            string label = string.IsNullOrEmpty(name) ? "MCHOSE 无线鼠标" : name;
            output.Add(new Reading(level,
                level.HasValue ? (charging ? "充电中" : "已读取") : "暂时读不到电量",
                link, "mchose:mouse:" + id, label, DeviceKind.Mouse, "MCHOSE"));
        }

        // 返回 true 表示这个集合就是鼠标的 0xFF01 配置集合（无论是否读到电量）
        private static bool TryReadMouse(HidDevice device, out int? level, out bool charging, out string product)
        {
            level = null;
            charging = false;
            product = null;

            using (SafeFileHandle handle = Hid.Open(device.Path, true))
            {
                if (handle.IsInvalid) return false;

                int page, input, output, feature;
                if (!Hid.Capabilities(handle, out page, out input, out output, out feature)) return false;
                if (page != 0xff01 || input < 6) return false;

                if (!TriggerMouse(handle, feature))
                {
                    BatteryDiagnostics.Add("MCHOSE 鼠标: 0x11 触发失败");
                    return true;
                }

                var buffer = new byte[input];
                var clock = Stopwatch.StartNew();
                int seen = 0;
                while (clock.ElapsedMilliseconds < MouseTimeout)
                {
                    int remaining = MouseTimeout - (int)clock.ElapsedMilliseconds;
                    int count = Hid.Transfer(handle, buffer, false, Math.Max(1, remaining));
                    if (count <= 0) break;
                    seen++;

                    int parsed;
                    bool charge;
                    string name;
                    if (ParseMouse(buffer, count, out parsed, out charge, out name))
                    {
                        level = parsed;
                        charging = charge;
                        product = name;
                        return true;
                    }
                }

                BatteryDiagnostics.Add("MCHOSE 鼠标: 未收到 E2 状态帧（收到 " + seen + " 个报告）");
                return true;
            }
        }

        private static bool TriggerMouse(SafeFileHandle handle, int feature)
        {
            int[] lengths = feature >= 21 ? new[] { feature, 21 } : new[] { feature };
            foreach (int length in lengths)
            {
                if (length < 3) continue;
                var request = new byte[length];
                request[0] = 0x11;
                request[1] = 0xf4;   // 0x0b ^ 0xff
                request[2] = 0x55;   // 0xaa ^ 0xff
                for (int i = 3; i < length; i++) request[i] = 0xff;
                if (Hid.HidD_SetFeature(handle, request, length)) return true;
            }
            return false;
        }

        internal static bool ParseMouse(byte[] report, int count, out int level, out bool charging, out string name)
        {
            level = 0;
            charging = false;
            name = null;
            if (report == null || count < 6 || count > report.Length) return false;
            if (report[0] != 0x13) return false;

            int length = count - 1;
            var frame = new byte[length];
            for (int i = 0; i < length; i++) frame[i] = unchecked((byte)(report[i + 1] ^ 0xff));

            if (frame[0] != 0xe2) return false;
            int percent = frame[4];
            if (percent > 100) return false;

            level = percent;
            charging = frame[3] != 0;
            if (length > 9)
            {
                var text = new StringBuilder();
                for (int i = 9; i < length; i++)
                {
                    byte value = frame[i];
                    if (value == 0) break;
                    if (value >= 0x20 && value < 0x7f) text.Append((char)value);
                }
                if (text.Length > 0) name = text.ToString();
            }
            return true;
        }

        // ── 键盘 ─────────────────────────────────────────────────────────
        private static void ScanKeyboard(DiscoverySnapshot snapshot, List<Reading> output)
        {
            string id = null;
            int? level = null;
            bool charging = false, sawTarget = false;

            foreach (HidDevice device in snapshot.Interfaces)
            {
                if (!device.Path.Contains(KeyboardId)) continue;

                int? found;
                bool charge;
                if (!TryReadKeyboard(device, out found, out charge)) continue;

                sawTarget = true;
                snapshot.ClaimedPaths.Add(device.Path);
                if (found.HasValue && !level.HasValue)
                {
                    level = found;
                    charging = charge;
                    id = StableId(device);
                }
                else if (id == null)
                {
                    id = StableId(device);
                }
            }

            if (!sawTarget) return;
            output.Add(new Reading(level,
                level.HasValue ? (charging ? "充电中" : "已读取") : "暂时读不到电量",
                "2.4 GHz", "mchose:keyboard:" + id, "MCHOSE K87S 2.4G",
                DeviceKind.Keyboard, "MCHOSE"));
        }

        private static bool TryReadKeyboard(HidDevice device, out int? level, out bool charging)
        {
            level = null;
            charging = false;

            // 写用同步句柄、读用 OVERLAPPED 句柄：同一句柄既写又读收不到应答
            using (SafeFileHandle writer = Hid.Open(device.Path, false))
            using (SafeFileHandle reader = Hid.Open(device.Path, true))
            {
                if (writer.IsInvalid || reader.IsInvalid) return false;

                int page, input, output, feature;
                if (!Hid.Capabilities(reader, out page, out input, out output, out feature)) return false;
                if (page != 0x0001 || feature != 0 || input < 42 || output < 65) return false;

                byte[] request = KeyboardRequest();
                if (Hid.WriteSync(writer, request) != request.Length)
                {
                    BatteryDiagnostics.Add("MCHOSE 键盘: 写入失败");
                    return true;
                }

                var buffer = new byte[input];
                var clock = Stopwatch.StartNew();
                int seen = 0;
                while (clock.ElapsedMilliseconds < KeyboardTimeout)
                {
                    int remaining = KeyboardTimeout - (int)clock.ElapsedMilliseconds;
                    int count = Hid.Transfer(reader, buffer, false, Math.Max(1, remaining));
                    if (count <= 0) break;
                    seen++;

                    int parsed;
                    bool charge;
                    if (ParseKeyboard(buffer, count, out parsed, out charge))
                    {
                        level = parsed;
                        charging = charge;
                        return true;
                    }
                }

                BatteryDiagnostics.Add("MCHOSE 键盘: 未收到 0x05 应答（收到 " + seen + " 个报告）");
                return true;
            }
        }

        internal static byte[] KeyboardRequest()
        {
            var request = new byte[65];
            request[0] = 0x00;   // 报告号
            request[1] = 0x55;   // 帧头
            request[2] = 0x05;   // cmd：读状态块
            request[5] = 0x38;   // len = 56
            byte sum = 0;
            for (int i = 1; i <= 8; i++) sum = unchecked((byte)(sum + request[i]));
            request[9] = unchecked((byte)(0x5a - sum));
            return request;
        }

        internal static bool ParseKeyboard(byte[] report, int count, out int level, out bool charging)
        {
            level = 0;
            charging = false;
            if (report == null || count < 42) return false;
            if (report[0] != 0x00 || report[1] != 0xaa || report[2] != 0x05) return false;

            byte raw = report[41];
            int percent = raw & 0x7f;
            if (percent > 100) return false;

            level = percent;
            charging = (raw & 0x80) != 0;
            return true;
        }
    }

    internal static partial class Hid
    {
        // 同步写：非 OVERLAPPED 句柄，OVERLAPPED 指针传 NULL
        internal static int WriteSync(SafeFileHandle handle, byte[] bytes)
        {
            GCHandle pin = GCHandle.Alloc(bytes, GCHandleType.Pinned);
            try
            {
                int transferred;
                if (WriteFileSync(handle, pin.AddrOfPinnedObject(), bytes.Length, out transferred, IntPtr.Zero))
                    return transferred;
                return -1;
            }
            finally
            {
                pin.Free();
            }
        }

        [DllImport("kernel32.dll", EntryPoint = "WriteFile", SetLastError = true)]
        private static extern bool WriteFileSync(SafeFileHandle file, IntPtr bytes, int length,
            out int transferred, IntPtr overlap);
    }
}