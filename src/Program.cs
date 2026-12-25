using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using Microsoft.Win32;
using Timer = System.Windows.Forms.Timer;

namespace BatteryBar
{
    internal static class Program
    {
        [STAThread]
        private static int Main(string[] args)
        {
            if (args.Contains("--self-test")) return ProtocolChecks.Run();
            if (args.Contains("--diagnose")) return BatteryDiagnostics.Run();
            bool demo = args.Contains("--demo");
            bool created;
            using (var instance = new Mutex(true, @"Local\BluetoothAudioDock", out created))
            {
                if (!created)
                {
                    MessageBox.Show("BluetoothAudioDock 已在运行中，请点击右下角任务栏图标打开。", "BluetoothAudioDock");
                    return 0;
                }
                Native.SetProcessDPIAware();
                Application.EnableVisualStyles();
                Application.SetCompatibleTextRenderingDefault(false);
                Application.SetUnhandledExceptionMode(UnhandledExceptionMode.CatchException);
                Application.ThreadException += delegate { };
                try
                {
                    using (var app = new DeskBarApplication(demo)) Application.Run(app);
                }
                finally { Typography.Release(); }
            }
            return 0;
        }
    }

    internal sealed class DeskBarApplication : ApplicationContext
    {
        private readonly bool demo;
        private readonly Preferences preferences;
        private readonly History history;
        private readonly NotifyIcon tray;
        private readonly Icon trayIcon;
        private readonly ContextMenuStrip menu;
        private readonly ToolStripMenuItem audioMenu;
        private readonly ToolStripMenuItem refreshItem;
        private readonly TaskbarStrip strip;
        private readonly BluetoothAudioBridge audioBridge;
        private readonly ControlCenter center;
        private readonly Timer autoTimer = new Timer();
        private readonly Timer deviceChangeTimer = new Timer { Interval = 1150 };
        private readonly Timer layoutTimer = new Timer { Interval = 650 };
        private readonly HashSet<string> lowNotified = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        private readonly HashSet<string> fullNotified = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        private Reading[] all = new Reading[0];
        private Reading[] readings = new Reading[0];
        private Reading[] summary = new Reading[0];
        private bool refreshing, closing, openingMenu, inspecting;
        private DateTime? lastRefresh;
        private DateTime lastScanRequested;
        private TaskbarLayout dock;
        private Size scannedBarSize;

        internal DeskBarApplication(bool demo)
        {
            this.demo = demo;
            preferences = new Preferences(demo);
            history = new History(demo);
            Theme.LowLevel = preferences.LowLevel;
            Theme.Apply(preferences.Theme);

            strip = new TaskbarStrip(demo, () => summary);
            IntPtr unusedHandle = strip.Handle;
            audioBridge = new BluetoothAudioBridge(demo, preferences, strip);

            center = new ControlCenter(
                demo,
                preferences,
                history,
                audioBridge,
                () => readings,
                () => Presented(all),
                history.Estimate,
                history.ActiveDrainText,
                RefreshDevices,
                ApplyDisplaySettings,
                ApplyThemeSettings,
                ApplyFilters);

            menu = new ContextMenuStrip();
            menu.Items.Add("打开 BluetoothAudioDock", null, delegate { OpenCenter(0); });
            audioMenu = new ToolStripMenuItem("手机音频");
            menu.Items.Add(audioMenu);
            refreshItem = (ToolStripMenuItem)menu.Items.Add("立即刷新", null, delegate { RefreshDevices(); });
            menu.Items.Add(new ToolStripSeparator());
            menu.Items.Add("退出", null, delegate { ExitThread(); });
            menu.Opening += delegate { openingMenu = true; RebuildAudioMenu(); };
            menu.Closed += delegate { openingMenu = false; };

            trayIcon = Icon.ExtractAssociatedIcon(Application.ExecutablePath);
            tray = new NotifyIcon
            {
                Text = "BluetoothAudioDock",
                Icon = trayIcon ?? SystemIcons.Information,
                ContextMenuStrip = menu,
                Visible = true
            };
            tray.MouseUp += delegate(object sender, MouseEventArgs e)
            {
                if (e.Button == MouseButtons.Left) ToggleCenter();
            };

            strip.MouseUp += delegate(object sender, MouseEventArgs e)
            {
                if (e.Button == MouseButtons.Left) ToggleCenter();
                if (e.Button == MouseButtons.Right) menu.Show(Cursor.Position);
            };
            strip.DevicesChanged += delegate
            {
                if (demo || closing) return;
                audioBridge.OnBluetoothHardwareChanged();
                deviceChangeTimer.Stop();
                deviceChangeTimer.Start();
            };

            audioBridge.Changed += delegate
            {
                if (closing) return;
                center.UpdateAudio(audioBridge.Snapshot());
                if (!openingMenu) audioMenu.Text = "手机音频（" + audioBridge.ShortStatusText() + "）";
            };
            center.UpdateAudio(audioBridge.Snapshot());

            deviceChangeTimer.Tick += delegate
            {
                if (refreshing) return;
                deviceChangeTimer.Stop();
                RefreshDevices();
            };
            autoTimer.Interval = preferences.Interval * 60000;
            autoTimer.Tick += delegate { RefreshDevices(); };
            layoutTimer.Tick += delegate { PositionStrip(); };

            PositionStrip();
            autoTimer.Start();
            layoutTimer.Start();
            SystemEvents.PowerModeChanged += OnPowerChanged;
            SystemEvents.UserPreferenceChanged += OnUserPreferenceChanged;

            RefreshDevices();
            audioBridge.StartUp();
            if (demo) OpenCenter(0);
        }

        private void ToggleCenter()
        {
            if (closing) return;
            if (center.Visible) center.Hide();
            else OpenCenter(0);
        }

        private void OpenCenter(int tabIndex)
        {
            if (closing) return;
            center.SelectTab(tabIndex);
            PlaceCenter(Screen.PrimaryScreen.WorkingArea);
            center.Show();
            center.Activate();
        }

        private void PlaceCenter(Rectangle area)
        {
            int bottom = strip.Visible ? Math.Min(area.Bottom, strip.Top) : area.Bottom;
            Point target = new Point(
                Math.Max(area.Left, area.Right - center.Width - Theme.S(14)),
                Math.Max(area.Top, bottom - center.Height - Theme.S(10)));
            if (center.Location != target) center.Location = target;
        }

        private void OnPowerChanged(object sender, PowerModeChangedEventArgs e)
        {
            if (e.Mode == PowerModes.Resume && !closing && strip.IsHandleCreated)
                strip.BeginInvoke(new Action(delegate
                {
                    RefreshDevices();
                    audioBridge.OnSystemResume();
                }));
        }

        private void OnUserPreferenceChanged(object sender, UserPreferenceChangedEventArgs e)
        {
            if (e.Category != UserPreferenceCategory.General || closing || !strip.IsHandleCreated) return;
            strip.BeginInvoke(new Action(ApplyThemeSettings));
        }

        private void ApplyThemeSettings()
        {
            Theme.Apply(preferences.Theme);
            center.ApplyTheme();
            PositionStrip();
            strip.Invalidate();
        }

        private void ApplyDisplaySettings()
        {
            Theme.LowLevel = preferences.LowLevel;
            autoTimer.Interval = preferences.Interval * 60000;
            lastScanRequested = DateTime.MinValue;
            strip.Invalidate();
            center.SetRefreshState(refreshing, lastRefresh);
            PositionStrip();
        }

        private void RebuildAudioMenu()
        {
            AudioBridgeSnapshot snap = audioBridge.Snapshot();
            audioMenu.Text = "手机音频（" + audioBridge.ShortStatusText() + "）";
            audioMenu.DropDownItems.Clear();

            string targetLabel = string.IsNullOrWhiteSpace(snap.DeviceName) ? "手机" : snap.DeviceName;
            string actionText = snap.State == AudioBridgeState.Connected ? "断开  " + targetLabel :
                snap.State == AudioBridgeState.Reconnecting ? "停止自动重连" :
                snap.State == AudioBridgeState.Connecting ? "取消连接" : "连接  " + targetLabel;
            var toggleItem = new ToolStripMenuItem(actionText, null, delegate { audioBridge.ToggleConnection(); });
            toggleItem.Enabled = snap.State != AudioBridgeState.Unsupported;
            audioMenu.DropDownItems.Add(toggleItem);

            audioMenu.DropDownItems.Add(new ToolStripSeparator());
            if (snap.Devices.Length == 0)
            {
                audioMenu.DropDownItems.Add(new ToolStripMenuItem("暂无已配对蓝牙设备") { Enabled = false });
            }
            else
            {
                foreach (AudioDeviceEntry dev in snap.Devices)
                {
                    AudioDeviceEntry captured = dev;
                    var devItem = new ToolStripMenuItem(captured.Name, null, delegate { audioBridge.SelectDevice(captured.Id, captured.Name, true); })
                    {
                        Checked = string.Equals(captured.Id, snap.DeviceId, StringComparison.OrdinalIgnoreCase)
                    };
                    audioMenu.DropDownItems.Add(devItem);
                }
            }
            audioMenu.DropDownItems.Add(new ToolStripSeparator());
            audioMenu.DropDownItems.Add("打开手机音频面板…", null, delegate { OpenCenter(1); });
        }

        private async void ScanBand(TaskbarLayout band)
        {
            inspecting = true;
            lastScanRequested = DateTime.UtcNow;
            Size size = strip.Size;
            try
            {
                TaskbarLayout result = await Task.Run(() => TaskbarDock.Inspect(band, size, Theme.S(7)));
                if (!closing && size == strip.Size && summary.Length > 0)
                {
                    dock = result;
                    scannedBarSize = size;
                }
            }
            catch (Exception) { dock = null; }
            finally { inspecting = false; }
            if (!closing) PositionStrip();
        }

        private void PositionStrip()
        {
            Screen screen = Screen.PrimaryScreen;
            Rectangle area = screen.WorkingArea;
            bool fullScreen = Native.FullScreen(screen.Bounds, strip.Handle, center.IsHandleCreated ? center.Handle : IntPtr.Zero);
            bool hasDevices = summary.Length > 0;
            if (!openingMenu && strip.AdjustWidth(summary.Length))
            {
                dock = null;
                lastScanRequested = DateTime.MinValue;
            }
            bool onTaskbar = false;
            Point target = new Point(area.Right - strip.Width - Theme.S(14), area.Bottom - strip.Height - Theme.S(6));
            if (hasDevices && preferences.Placement == BarPlacement.Taskbar && TaskbarDock.CanInspect && !fullScreen)
            {
                TaskbarLayout band = TaskbarDock.Band(screen.Bounds, strip.Size);
                if (band != null)
                {
                    if (!inspecting && (!band.SameBand(dock) || (DateTime.UtcNow - lastScanRequested).TotalSeconds >= 2) &&
                        (DateTime.UtcNow - lastScanRequested).TotalMilliseconds > 350)
                        ScanBand(band);
                    if (scannedBarSize == strip.Size && band.SameBand(dock) && dock.Position.HasValue && (DateTime.UtcNow - dock.Captured).TotalSeconds < 6)
                    {
                        target = dock.Position.Value;
                        onTaskbar = true;
                    }
                }
            }

            strip.SetPlacement(onTaskbar);
            bool barVisible = hasDevices && preferences.Placement != BarPlacement.TrayOnly && !fullScreen;
            if (!openingMenu)
            {
                if (strip.Location != target) strip.Location = target;
                if (barVisible && !strip.Visible) strip.Show();
                if (!barVisible && strip.Visible) strip.Hide();
                if (onTaskbar && strip.Visible) Native.RaiseWithoutActivating(strip.Handle);
            }
            if (center.Visible) PlaceCenter(area);
        }

        private Reading[] Presented(Reading[] list)
        {
            return list.Select(preferences.Present).ToArray();
        }

        private void ApplyFilters()
        {
            readings = Presented(all).Where(item => !preferences.IsHidden(item.Id)).ToArray();
            summary = Devices.SelectSummary(readings, preferences.PinnedDevices, preferences.ShownDevices);
            string values = string.Join(" · ", summary.Select(item => item.Value));
            string tip = "BluetoothAudioDock" + (demo ? "（演示）" : "") + (values.Length > 0 ? "  " + values : "");
            tray.Text = tip.Length > 63 ? tip.Substring(0, 63) : tip;
            PositionStrip();
            strip.Invalidate();
            center.DataChanged();
        }

        private void CheckAlerts()
        {
            var low = new List<string>();
            var full = new List<string>();
            foreach (Reading state in readings)
            {
                if (!state.Connected || !state.Level.HasValue || state.Id == null) continue;
                int level = state.Level.Value;
                if (level <= preferences.LowLevel && !state.Charging)
                {
                    if (lowNotified.Add(state.Id) && preferences.LowAlert) low.Add(state.Name + "  " + level + "%");
                }
                else if (state.Charging || level > preferences.LowLevel + 3) lowNotified.Remove(state.Id);

                if (state.Charging && level >= 100)
                {
                    if (fullNotified.Add(state.Id) && preferences.FullAlert) full.Add(state.Name);
                }
                else if (!state.Charging) fullNotified.Remove(state.Id);
            }
            if (low.Count > 0)
                tray.ShowBalloonTip(8000, "BluetoothAudioDock · 外设电量低", string.Join("\n", low) + "\n请及时充电。", ToolTipIcon.Warning);
            else if (full.Count > 0)
                tray.ShowBalloonTip(8000, "BluetoothAudioDock · 外设已充满", string.Join("、", full) + " 已充满 100%。", ToolTipIcon.Info);
        }

        private async void RefreshDevices()
        {
            if (refreshing || closing) return;
            refreshing = true;
            refreshItem.Enabled = false;
            center.SetRefreshState(true, lastRefresh);
            Reading[] result;
            try
            {
                if (demo)
                {
                    await Task.Delay(200);
                    result = new[]
                    {
                        new Reading(70, "已读取", "2.4 GHz", "demo:mouse", "A7 V2 Pro", DeviceKind.Mouse, "MCHOSE"),
                        new Reading(100, "已连接", "Bluetooth", "demo:headset", "EDIFIER FitClip Ultra", DeviceKind.Headset, "Windows 蓝牙"),
                        new Reading(21, "已读取", "2.4 GHz", "demo:keyboard", "MCHOSE K87S 2.4G", DeviceKind.Keyboard, "MCHOSE")
                    };
                }
                else result = await Task.Run(new Func<Reading[]>(Devices.Poll));
            }
            catch { result = new Reading[0]; }
            if (closing) return;
            all = result;
            history.Record(result);
            lastRefresh = DateTime.Now;
            refreshing = false;
            refreshItem.Enabled = true;
            ApplyFilters();
            CheckAlerts();
            center.SetRefreshState(false, lastRefresh);
        }

        protected override void ExitThreadCore()
        {
            if (closing) return;
            closing = true;
            SystemEvents.PowerModeChanged -= OnPowerChanged;
            SystemEvents.UserPreferenceChanged -= OnUserPreferenceChanged;
            layoutTimer.Dispose();
            autoTimer.Dispose();
            deviceChangeTimer.Dispose();
            tray.Dispose();
            if (trayIcon != null) trayIcon.Dispose();
            menu.Dispose();
            audioBridge.Dispose();
            center.Dispose();
            strip.Dispose();
            base.ExitThreadCore();
        }
    }

    internal static class Native
    {
        [StructLayout(LayoutKind.Sequential)]
        private struct Rect { internal int Left, Top, Right, Bottom; }

        internal static bool FullScreen(Rectangle screen, IntPtr bar, IntPtr panel)
        {
            IntPtr foreground = GetForegroundWindow();
            if (foreground == IntPtr.Zero || foreground == bar || foreground == panel || foreground == GetShellWindow())
                return false;
            uint process;
            GetWindowThreadProcessId(foreground, out process);
            uint shellProcess;
            GetWindowThreadProcessId(GetShellWindow(), out shellProcess);
            if (process == shellProcess) return false;
            Rect window;
            return GetWindowRect(foreground, out window) && window.Left <= screen.Left &&
                window.Right >= screen.Right && window.Top <= screen.Top && window.Bottom >= screen.Bottom;
        }

        internal static void RaiseWithoutActivating(IntPtr window)
        {
            SetWindowPos(window, new IntPtr(-1), 0, 0, 0, 0, 0x13);
        }

        [DllImport("user32.dll")] private static extern bool SetWindowPos(IntPtr handle, IntPtr after, int x, int y, int width, int height, uint flags);
        [DllImport("user32.dll")] internal static extern bool SetProcessDPIAware();
        [DllImport("user32.dll")] private static extern IntPtr GetForegroundWindow();
        [DllImport("user32.dll")] private static extern IntPtr GetShellWindow();
        [DllImport("user32.dll")] private static extern bool GetWindowRect(IntPtr handle, out Rect rect);
        [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(IntPtr handle, out uint process);
    }

    internal static class ProtocolChecks
    {
        internal static int Run()
        {
            byte[] request = MchoseProtocol.KeyboardRequest();
            if (request.Length != 65) return 1;
            if (request[0] != 0x00 || request[1] != 0x55 || request[2] != 0x05 || request[5] != 0x38) return 2;
            if (request[9] != 0xc8) return 3;

            byte[] reply = new byte[65];
            reply[1] = 0xaa;
            reply[2] = 0x05;
            reply[41] = 0x29;
            int level;
            bool charging;
            if (!MchoseProtocol.ParseKeyboard(reply, reply.Length, out level, out charging)) return 5;
            if (level != 41 || charging) return 6;

            byte[] mouse = { 0x13, 0x1d, 0xfe, 0xfe, 0xff, 0x9e, 0xfd, 0xfd, 0xf9, 0xd6, 0xbe,
                0xc8, 0xdf, 0xa9, 0xcd, 0xdf, 0xaf, 0x8d, 0x90, 0xff, 0xff };
            string name;
            if (!MchoseProtocol.ParseMouse(mouse, mouse.Length, out level, out charging, out name)) return 13;
            if (level != 97 || charging || name != "A7 V2 Pro") return 14;

            var start = new DateTime(2026, 1, 1, 8, 0, 0);
            var drain = new[]
            {
                new HistoryPoint(start, 90, false),
                new HistoryPoint(start.AddMinutes(30), 87, false),
                new HistoryPoint(start.AddMinutes(60), 85, false),
                new HistoryPoint(start.AddHours(13), 85, false),
                new HistoryPoint(start.AddHours(13).AddMinutes(30), 82, false),
                new HistoryPoint(start.AddHours(14), 80, false)
            };
            double? hours = History.HoursLeft(drain);
            if (!hours.HasValue || Math.Abs(hours.Value - 16) > 1.0) return 21;
            return 0;
        }
    }
}
