using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices.WindowsRuntime;
using System.Threading;
using System.Threading.Tasks;
using Windows.Devices.Enumeration;
using Windows.Foundation;
using Windows.Media.Audio;

namespace BatteryBar
{
    internal enum AudioBridgeState
    {
        Disconnected,
        Connecting,
        Connected,
        Reconnecting,
        Unsupported
    }

    internal sealed class AudioDeviceEntry
    {
        internal readonly string Id;
        internal readonly string Name;

        internal AudioDeviceEntry(string id, string name)
        {
            Id = id ?? "";
            Name = string.IsNullOrWhiteSpace(name) ? "未命名蓝牙设备" : name.Trim();
        }

        public override string ToString()
        {
            return Name;
        }
    }

    internal sealed class AudioBridgeSnapshot
    {
        internal AudioBridgeState State;
        internal string DeviceId;
        internal string DeviceName;
        internal string DetailText;
        internal AudioDeviceEntry[] Devices;
        internal string[] Logs;
    }

    internal sealed class BluetoothAudioBridge : IDisposable
    {
        private static readonly int[] RetryDelaysMs = { 2000, 3000, 5000, 8000, 12000, 15000 };
        private readonly bool demo;
        private readonly Preferences preferences;
        private readonly System.Windows.Forms.Control uiHost;
        private readonly object sync = new object();
        private readonly List<string> logs = new List<string>();
        private readonly System.Windows.Forms.Timer reconnectTimer;
        private readonly System.Windows.Forms.Timer healthTimer;

        private AudioPlaybackConnection connection;
        private AudioBridgeState state = AudioBridgeState.Disconnected;
        private string activeDeviceId = "";
        private string activeDeviceName = "";
        private string detailText = "未连接";
        private AudioDeviceEntry[] devices = new AudioDeviceEntry[0];
        private bool wantConnected;
        private bool pausedByNoHeadset;
        private string lastHeadsetEndpoint = "";
        private bool connecting;
        private bool disposed;
        private int generation;
        private int retryIndex;
        private bool supported = true;

        internal event EventHandler Changed;

        internal BluetoothAudioBridge(bool demo, Preferences preferences, System.Windows.Forms.Control uiHost)
        {
            this.demo = demo;
            this.preferences = preferences;
            this.uiHost = uiHost;
            activeDeviceId = preferences.AudioDeviceId ?? "";
            activeDeviceName = preferences.AudioDeviceName ?? "";

            reconnectTimer = new System.Windows.Forms.Timer { Interval = RetryDelaysMs[0] };
            reconnectTimer.Tick += delegate
            {
                reconnectTimer.Stop();
                if (!disposed && wantConnected && state != AudioBridgeState.Connected && !connecting)
                    BeginConnectInternal(true);
            };

            healthTimer = new System.Windows.Forms.Timer { Interval = 2500 };
            healthTimer.Tick += delegate { CheckConnectionHealth(); };
            healthTimer.Start();

            if (demo)
            {
                devices = new[]
                {
                    new AudioDeviceEntry("demo:phone", "Android 17 手机（演示）"),
                    new AudioDeviceEntry("demo:tablet", "平板设备（演示）")
                };
                activeDeviceId = devices[0].Id;
                activeDeviceName = devices[0].Name;
                detailText = "演示模式，点击即可测试状态切换";
                AppendLog("已加载演示蓝牙设备列表");
                return;
            }

            try
            {
                string selector = AudioPlaybackConnection.GetDeviceSelector();
                if (string.IsNullOrEmpty(selector))
                {
                    supported = false;
                    state = AudioBridgeState.Unsupported;
                    detailText = "当前 Windows 版本不支持蓝牙音频接收";
                }
            }
            catch (Exception ex)
            {
                supported = false;
                state = AudioBridgeState.Unsupported;
                detailText = "蓝牙音频接口不可用：" + ShortError(ex);
                AppendLog("初始化失败：" + ShortError(ex));
            }
        }

        internal bool AutoReconnect
        {
            get { return preferences.AudioAutoReconnect; }
            set
            {
                preferences.SaveAudioSettings(preferences.AudioDeviceId, preferences.AudioDeviceName, value, preferences.AudioAutoConnectOnStart, preferences.AudioHeadsetOnly);
                AppendLog(value ? "已开启断线自动重连" : "已关闭断线自动重连");
                if (!value)
                {
                    reconnectTimer.Stop();
                    if (state == AudioBridgeState.Reconnecting && !pausedByNoHeadset)
                    {
                        wantConnected = false;
                        state = AudioBridgeState.Disconnected;
                        detailText = "已断开";
                    }
                }
                NotifyChanged();
            }
        }

        internal bool AutoConnectOnStart
        {
            get { return preferences.AudioAutoConnectOnStart; }
            set
            {
                preferences.SaveAudioSettings(preferences.AudioDeviceId, preferences.AudioDeviceName, preferences.AudioAutoReconnect, value, preferences.AudioHeadsetOnly);
                AppendLog(value ? "已开启启动时自动连接" : "已关闭启动时自动连接");
                NotifyChanged();
            }
        }

        internal bool HeadsetOnly
        {
            get { return preferences.AudioHeadsetOnly; }
            set
            {
                preferences.SaveAudioSettings(preferences.AudioDeviceId, preferences.AudioDeviceName, preferences.AudioAutoReconnect, preferences.AudioAutoConnectOnStart, value);
                AppendLog(value ? "已开启仅连耳机时播放（防外放）" : "已关闭仅连耳机限制（允许电脑外放）");
                if (value)
                {
                    CheckHeadsetPolicy();
                }
                else if (pausedByNoHeadset && wantConnected && !string.IsNullOrEmpty(activeDeviceId))
                {
                    pausedByNoHeadset = false;
                    BeginConnectInternal(false);
                }
                NotifyChanged();
            }
        }

        internal AudioBridgeSnapshot Snapshot()
        {
            lock (sync)
            {
                return new AudioBridgeSnapshot
                {
                    State = state,
                    DeviceId = activeDeviceId,
                    DeviceName = activeDeviceName,
                    DetailText = detailText,
                    Devices = devices.ToArray(),
                    Logs = logs.ToArray()
                };
            }
        }

        internal string ShortStatusText()
        {
            switch (state)
            {
                case AudioBridgeState.Connected: return "已连接";
                case AudioBridgeState.Connecting: return "连接中…";
                case AudioBridgeState.Reconnecting: return "自动重连中…";
                case AudioBridgeState.Unsupported: return "系统不支持";
                default: return "未连接";
            }
        }

        internal void StartUp()
        {
            if (disposed || !supported) return;
            PostToUi(delegate
            {
                if (!disposed) RefreshDevicesAsync(preferences.AudioAutoConnectOnStart && !string.IsNullOrEmpty(activeDeviceId));
            });
        }

        internal void OnSystemResume()
        {
            if (disposed || demo || !supported) return;
            AppendLog("检测到系统唤醒，检查蓝牙音频状态");
            if (wantConnected || (preferences.AudioAutoConnectOnStart && !string.IsNullOrEmpty(activeDeviceId)))
            {
                wantConnected = true;
                ReleaseConnection();
                state = AudioBridgeState.Reconnecting;
                detailText = "系统唤醒，等待蓝牙就绪…";
                retryIndex = 0;
                reconnectTimer.Interval = 3000;
                reconnectTimer.Stop();
                reconnectTimer.Start();
                NotifyChanged();
            }
        }

        internal void OnBluetoothHardwareChanged()
        {
            if (disposed || demo || !supported) return;
            PostToUi(delegate
            {
                if (disposed) return;
                CheckHeadsetPolicy();
                if (wantConnected && !pausedByNoHeadset && state == AudioBridgeState.Reconnecting && !connecting)
                {
                    AppendLog("检测到蓝牙设备变化，立即尝试重连");
                    reconnectTimer.Stop();
                    reconnectTimer.Interval = 1500;
                    reconnectTimer.Start();
                }
            });
        }

        internal async void RefreshDevicesAsync(bool autoConnectAfter = false)
        {
            if (disposed || !supported) return;
            if (demo)
            {
                if (autoConnectAfter && !string.IsNullOrEmpty(activeDeviceId)) Connect(activeDeviceId, activeDeviceName);
                else NotifyChanged();
                return;
            }

            try
            {
                string selector = AudioPlaybackConnection.GetDeviceSelector();
                DeviceInformationCollection found = await AwaitOp(DeviceInformation.FindAllAsync(selector));
                var list = new List<AudioDeviceEntry>();
                if (found != null)
                {
                    foreach (DeviceInformation info in found)
                    {
                        if (info == null || string.IsNullOrEmpty(info.Id)) continue;
                        list.Add(new AudioDeviceEntry(info.Id, info.Name));
                    }
                }
                list.Sort((a, b) => string.Compare(a.Name, b.Name, StringComparison.CurrentCultureIgnoreCase));
                lock (sync)
                {
                    if (!string.IsNullOrEmpty(activeDeviceId) &&
                        (state == AudioBridgeState.Connected || state == AudioBridgeState.Connecting) &&
                        !list.Any(d => string.Equals(d.Id, activeDeviceId, StringComparison.OrdinalIgnoreCase)))
                    {
                        list.Add(new AudioDeviceEntry(activeDeviceId, activeDeviceName));
                        list.Sort((a, b) => string.Compare(a.Name, b.Name, StringComparison.CurrentCultureIgnoreCase));
                    }
                    devices = list.ToArray();
                    AudioDeviceEntry matched = devices.FirstOrDefault(d => string.Equals(d.Id, activeDeviceId, StringComparison.OrdinalIgnoreCase));
                    if (matched != null) activeDeviceName = matched.Name;
                    else if (string.IsNullOrEmpty(activeDeviceId) && devices.Length == 1)
                    {
                        activeDeviceId = devices[0].Id;
                        activeDeviceName = devices[0].Name;
                    }
                }
                AppendLog("已扫描到 " + list.Count + " 台可接收音频的蓝牙设备");
                NotifyChanged();

                if (autoConnectAfter && !disposed && !string.IsNullOrEmpty(activeDeviceId))
                {
                    bool exists = list.Any(d => string.Equals(d.Id, activeDeviceId, StringComparison.OrdinalIgnoreCase));
                    PostToUi(delegate
                    {
                        if (disposed) return;
                        if (exists)
                            Connect(activeDeviceId, activeDeviceName);
                        else if (preferences.AudioAutoReconnect)
                        {
                            wantConnected = true;
                            ScheduleReconnect("暂未检测到目标手机，等待上线…");
                        }
                    });
                }
            }
            catch (Exception ex)
            {
                AppendLog("扫描蓝牙设备失败：" + ShortError(ex));
                NotifyChanged();
            }
        }

        internal void SelectDevice(string deviceId, string deviceName, bool connectNow)
        {
            if (disposed || string.IsNullOrEmpty(deviceId)) return;
            bool changed = !string.Equals(activeDeviceId, deviceId, StringComparison.OrdinalIgnoreCase);
            activeDeviceId = deviceId;
            activeDeviceName = string.IsNullOrWhiteSpace(deviceName) ? "蓝牙设备" : deviceName.Trim();
            preferences.SaveAudioSettings(activeDeviceId, activeDeviceName, preferences.AudioAutoReconnect, preferences.AudioAutoConnectOnStart, preferences.AudioHeadsetOnly);
            if (connectNow)
                Connect(activeDeviceId, activeDeviceName);
            else if (changed)
                NotifyChanged();
        }

        internal void ToggleConnection()
        {
            if (disposed || !supported) return;
            if (state == AudioBridgeState.Connected || state == AudioBridgeState.Connecting || state == AudioBridgeState.Reconnecting)
            {
                Disconnect();
                return;
            }
            if (string.IsNullOrEmpty(activeDeviceId))
            {
                AudioDeviceEntry first;
                lock (sync) first = devices.FirstOrDefault();
                if (first != null)
                    SelectDevice(first.Id, first.Name, true);
                else
                {
                    detailText = "请先在下方列表或 Windows 蓝牙中配对手机";
                    AppendLog("未选择设备，无法连接");
                    NotifyChanged();
                }
                return;
            }
            Connect(activeDeviceId, activeDeviceName);
        }

        internal void Connect(string deviceId, string deviceName)
        {
            if (disposed || !supported || string.IsNullOrEmpty(deviceId)) return;
            activeDeviceId = deviceId;
            if (!string.IsNullOrWhiteSpace(deviceName)) activeDeviceName = deviceName.Trim();
            preferences.SaveAudioSettings(activeDeviceId, activeDeviceName, preferences.AudioAutoReconnect, preferences.AudioAutoConnectOnStart, preferences.AudioHeadsetOnly);

            wantConnected = true;
            pausedByNoHeadset = false;
            retryIndex = 0;
            reconnectTimer.Stop();

            if (demo)
            {
                state = AudioBridgeState.Connected;
                detailText = "演示已连接 · 自动守护中";
                AppendLog("已连接到 " + activeDeviceName + "（演示）");
                NotifyChanged();
                return;
            }

            if (preferences.AudioHeadsetOnly)
            {
                string endpoint;
                if (!SystemAudioVolume.IsDefaultOutputHeadset(out endpoint))
                {
                    pausedByNoHeadset = true;
                    state = AudioBridgeState.Reconnecting;
                    detailText = "未连接耳机，已暂停防外放（连上耳机自动连接）";
                    AppendLog("当前输出非耳机（" + (string.IsNullOrEmpty(endpoint) ? "未知" : endpoint) + "），等待连接耳机…");
                    NotifyChanged();
                    return;
                }
            }

            BeginConnectInternal(false);
        }

        internal void Disconnect()
        {
            if (disposed) return;
            wantConnected = false;
            pausedByNoHeadset = false;
            reconnectTimer.Stop();
            generation++;
            connecting = false;
            ReleaseConnection();
            state = AudioBridgeState.Disconnected;
            detailText = "已手动断开";
            AppendLog("已手动断开手机音频连接");
            NotifyChanged();
        }

        private async void BeginConnectInternal(bool isRetry)
        {
            if (disposed || !supported || string.IsNullOrEmpty(activeDeviceId)) return;
            int token = ++generation;
            connecting = true;
            ReleaseConnection();

            state = isRetry ? AudioBridgeState.Reconnecting : AudioBridgeState.Connecting;
            detailText = isRetry ? "正在重连 " + activeDeviceName + "…" : "正在连接 " + activeDeviceName + "…";
            NotifyChanged();

            AudioPlaybackConnection next = null;
            try
            {
                next = AudioPlaybackConnection.TryCreateFromId(activeDeviceId);
                if (next == null)
                    throw new InvalidOperationException("无法创建连接对象（请确认手机已与电脑配对）");

                await AwaitActionWithTimeout(next.StartAsync(), 8000);
                if (disposed || token != generation || !wantConnected)
                {
                    SafeDispose(next);
                    return;
                }

                AudioPlaybackConnectionOpenResult openResult = await AwaitOpWithTimeout(next.OpenAsync(), 10000);
                if (disposed || token != generation || !wantConnected)
                {
                    SafeDispose(next);
                    return;
                }

                if (openResult == null || openResult.Status != AudioPlaybackConnectionOpenResultStatus.Success)
                {
                    string reason = openResult == null ? "未知错误" : DescribeOpenStatus(openResult);
                    SafeDispose(next);
                    throw new InvalidOperationException(reason);
                }

                next.StateChanged += OnConnectionStateChanged;
                connection = next;
                next = null;
                connecting = false;
                retryIndex = 0;
                state = AudioBridgeState.Connected;
                detailText = "已连接 · 手机声音正通过电脑播放";
                lock (sync)
                {
                    if (!string.IsNullOrEmpty(activeDeviceId) &&
                        !devices.Any(d => string.Equals(d.Id, activeDeviceId, StringComparison.OrdinalIgnoreCase)))
                    {
                        var nextList = devices.ToList();
                        nextList.Add(new AudioDeviceEntry(activeDeviceId, activeDeviceName));
                        nextList.Sort((a, b) => string.Compare(a.Name, b.Name, StringComparison.CurrentCultureIgnoreCase));
                        devices = nextList.ToArray();
                    }
                }
                AppendLog((isRetry ? "自动重连成功：" : "已连接：") + activeDeviceName);
                NotifyChanged();
                ScheduleDelayedVolumeRefresh(token);
            }
            catch (Exception ex)
            {
                SafeDispose(next);
                if (disposed || token != generation) return;
                connecting = false;
                string message = ShortError(ex);
                AppendLog((isRetry ? "重连未成功：" : "连接失败：") + message);
                if (wantConnected && preferences.AudioAutoReconnect)
                    ScheduleReconnect(message);
                else
                {
                    wantConnected = false;
                    state = AudioBridgeState.Disconnected;
                    detailText = "连接失败：" + message;
                    NotifyChanged();
                }
            }
        }

        private void OnConnectionStateChanged(AudioPlaybackConnection sender, object args)
        {
            PostToUi(delegate
            {
                if (disposed || sender != connection) return;
                AudioPlaybackConnectionState current;
                try { current = sender.State; }
                catch (Exception) { current = AudioPlaybackConnectionState.Closed; }

                if (current == AudioPlaybackConnectionState.Opened)
                {
                    state = AudioBridgeState.Connected;
                    detailText = "已连接 · 手机声音正通过电脑播放";
                    NotifyChanged();
                    return;
                }

                ReleaseConnection();
                if (wantConnected && preferences.AudioAutoReconnect)
                {
                    AppendLog("检测到蓝牙音频连接断开，启动自动重连");
                    retryIndex = 0;
                    ScheduleReconnect("连接已断开，准备自动重连…");
                }
                else
                {
                    wantConnected = false;
                    state = AudioBridgeState.Disconnected;
                    detailText = "蓝牙音频连接已断开";
                    AppendLog("蓝牙音频连接已断开");
                    NotifyChanged();
                }
            });
        }

        private void CheckHeadsetPolicy()
        {
            if (disposed || demo || !supported || !preferences.AudioHeadsetOnly) return;
            if (!wantConnected) return;
            string endpoint;
            bool hasHeadset = SystemAudioVolume.IsDefaultOutputHeadset(out endpoint);
            if (!hasHeadset)
            {
                lastHeadsetEndpoint = "";
                if (!pausedByNoHeadset)
                {
                    pausedByNoHeadset = true;
                    reconnectTimer.Stop();
                    generation++;
                    connecting = false;
                    ReleaseConnection();
                    state = AudioBridgeState.Reconnecting;
                    detailText = "未连接耳机，已暂停防外放（连上耳机自动恢复）";
                    AppendLog("耳机已断开（当前输出：" + (string.IsNullOrEmpty(endpoint) ? "扬声器" : endpoint) + "），已自动暂停手机音频");
                    NotifyChanged();
                }
            }
            else if (pausedByNoHeadset)
            {
                pausedByNoHeadset = false;
                lastHeadsetEndpoint = endpoint ?? "";
                retryIndex = 0;
                state = AudioBridgeState.Reconnecting;
                detailText = "检测到耳机已连接，等待音频就绪…";
                AppendLog("检测到耳机已连接（" + endpoint + "），2 秒后自动恢复手机音频");
                reconnectTimer.Stop();
                reconnectTimer.Interval = 2000;
                reconnectTimer.Start();
                NotifyChanged();
            }
            else if (!string.IsNullOrEmpty(endpoint) && !string.IsNullOrEmpty(lastHeadsetEndpoint) &&
                !string.Equals(endpoint, lastHeadsetEndpoint, StringComparison.OrdinalIgnoreCase))
            {
                lastHeadsetEndpoint = endpoint;
                AppendLog("检测到切换耳机（" + endpoint + "），刷新手机音频连接");
                retryIndex = 0;
                ReleaseConnection();
                generation++;
                connecting = false;
                state = AudioBridgeState.Reconnecting;
                detailText = "已切换耳机，正在重新接管手机音频…";
                reconnectTimer.Stop();
                reconnectTimer.Interval = 2000;
                reconnectTimer.Start();
                NotifyChanged();
            }
            else if (!string.IsNullOrEmpty(endpoint))
            {
                lastHeadsetEndpoint = endpoint;
            }
        }

        private void CheckConnectionHealth()
        {
            if (disposed || demo || !supported) return;
            CheckHeadsetPolicy();
            if (pausedByNoHeadset || connecting) return;
            if (connection == null) return;
            try
            {
                if (connection.State == AudioPlaybackConnectionState.Closed)
                {
                    ReleaseConnection();
                    if (wantConnected && preferences.AudioAutoReconnect)
                    {
                        AppendLog("健康巡检发现连接已失效，触发自动重连");
                        retryIndex = 0;
                        ScheduleReconnect("连接已失效，正在自动重连…");
                    }
                    else
                    {
                        state = AudioBridgeState.Disconnected;
                        detailText = "连接已断开";
                        NotifyChanged();
                    }
                }
            }
            catch (Exception)
            {
                ReleaseConnection();
                if (wantConnected && preferences.AudioAutoReconnect)
                    ScheduleReconnect("连接状态异常，正在自动重连…");
            }
        }

        private void ScheduleReconnect(string reason)
        {
            PostToUi(delegate
            {
                if (disposed || !wantConnected) return;
                int delay = RetryDelaysMs[Math.Min(retryIndex, RetryDelaysMs.Length - 1)];
                if (retryIndex < RetryDelaysMs.Length - 1) retryIndex++;
                state = AudioBridgeState.Reconnecting;
                detailText = string.Format("{0}（{1} 秒后重试）", reason, Math.Max(1, delay / 1000));
                reconnectTimer.Stop();
                reconnectTimer.Interval = delay;
                reconnectTimer.Start();
                NotifyChanged();
            });
        }

        private void ReleaseConnection()
        {
            AudioPlaybackConnection current = connection;
            connection = null;
            if (current == null) return;
            try { current.StateChanged -= OnConnectionStateChanged; } catch (Exception) { }
            SafeDispose(current);
        }

        private async void ScheduleDelayedVolumeRefresh(int token)
        {
            try
            {
                await Task.Delay(900);
                if (!disposed && token == generation && state == AudioBridgeState.Connected)
                    NotifyChanged();
            }
            catch (Exception) { }
        }

        private static void SafeDispose(AudioPlaybackConnection target)
        {
            if (target == null) return;
            try { target.Dispose(); } catch (Exception) { }
        }

        private void AppendLog(string message)
        {
            string line = DateTime.Now.ToString("HH:mm:ss") + "  " + message;
            lock (sync)
            {
                logs.Add(line);
                if (logs.Count > 50) logs.RemoveRange(0, logs.Count - 50);
            }
        }

        private void NotifyChanged()
        {
            PostToUi(delegate
            {
                if (disposed) return;
                EventHandler handler = Changed;
                if (handler != null) handler(this, EventArgs.Empty);
            });
        }

        private void PostToUi(Action action)
        {
            if (disposed) return;
            try
            {
                if (uiHost != null && !uiHost.IsDisposed && uiHost.IsHandleCreated)
                {
                    if (uiHost.InvokeRequired)
                        uiHost.BeginInvoke(new Action(delegate { if (!disposed) action(); }));
                    else
                        action();
                }
                else if (uiHost == null)
                {
                    action();
                }
            }
            catch (ObjectDisposedException) { }
            catch (InvalidOperationException) { }
        }

        private static string DescribeOpenStatus(AudioPlaybackConnectionOpenResult result)
        {
            switch (result.Status)
            {
                case AudioPlaybackConnectionOpenResultStatus.RequestTimedOut:
                    return "手机未响应（超时）";
                case AudioPlaybackConnectionOpenResultStatus.DeniedBySystem:
                    return "被系统拒绝（请检查蓝牙连接）";
                default:
                    if (result.ExtendedError != null && !string.IsNullOrWhiteSpace(result.ExtendedError.Message))
                        return result.ExtendedError.Message.Trim();
                    return "连接未成功（" + result.Status + "）";
            }
        }

        private static string ShortError(Exception ex)
        {
            if (ex == null) return "未知错误";
            string text = (ex.Message ?? ex.GetType().Name).Replace('\r', ' ').Replace('\n', ' ').Trim();
            return text.Length > 70 ? text.Substring(0, 70) + "…" : text;
        }

        private static async Task<T> AwaitOpWithTimeout<T>(IAsyncOperation<T> operation, int timeoutMs)
        {
            Task<T> task = AwaitOp(operation);
            Task completed = await Task.WhenAny(task, Task.Delay(timeoutMs));
            if (completed != task)
            {
                try { operation.Cancel(); } catch (Exception) { }
                throw new TimeoutException("蓝牙音频连接响应超时");
            }
            return await task;
        }

        private static async Task AwaitActionWithTimeout(IAsyncAction action, int timeoutMs)
        {
            Task task = AwaitAction(action);
            Task completed = await Task.WhenAny(task, Task.Delay(timeoutMs));
            if (completed != task)
            {
                try { action.Cancel(); } catch (Exception) { }
                throw new TimeoutException("蓝牙音频初始化超时");
            }
            await task;
        }

        private static Task<T> AwaitOp<T>(IAsyncOperation<T> operation)
        {
            var tcs = new TaskCompletionSource<T>();
            operation.Completed = delegate(IAsyncOperation<T> info, AsyncStatus status)
            {
                if (status == AsyncStatus.Completed)
                {
                    try { tcs.TrySetResult(info.GetResults()); }
                    catch (Exception ex) { tcs.TrySetException(ex); }
                }
                else if (status == AsyncStatus.Canceled)
                    tcs.TrySetCanceled();
                else
                    tcs.TrySetException(info.ErrorCode ?? new InvalidOperationException("WinRT 调用失败：" + status));
            };
            return tcs.Task;
        }

        private static Task AwaitAction(IAsyncAction action)
        {
            var tcs = new TaskCompletionSource<bool>();
            action.Completed = delegate(IAsyncAction info, AsyncStatus status)
            {
                if (status == AsyncStatus.Completed)
                {
                    try
                    {
                        info.GetResults();
                        tcs.TrySetResult(true);
                    }
                    catch (Exception ex) { tcs.TrySetException(ex); }
                }
                else if (status == AsyncStatus.Canceled)
                    tcs.TrySetCanceled();
                else
                    tcs.TrySetException(info.ErrorCode ?? new InvalidOperationException("WinRT 调用失败：" + status));
            };
            return tcs.Task;
        }

        public void Dispose()
        {
            if (disposed) return;
            disposed = true;
            wantConnected = false;
            generation++;
            reconnectTimer.Stop();
            reconnectTimer.Dispose();
            healthTimer.Stop();
            healthTimer.Dispose();
            ReleaseConnection();
        }
    }
}
