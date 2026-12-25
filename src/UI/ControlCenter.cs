using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Linq;
using System.Windows.Forms;

namespace BatteryBar
{
    internal sealed class ControlCenter : FluentSurface
    {
        private const int WinW = 540;
        private const int WinH = 480;

        private readonly bool demo;
        private readonly Preferences preferences;
        private readonly History history;
        private readonly BluetoothAudioBridge audioBridge;
        private readonly Func<Reading[]> getVisibleReadings;
        private readonly Func<Reading[]> getAllReadings;
        private readonly Func<string, string> getEstimate;
        private readonly Func<string, string> getDrain;
        private readonly Action requestRefresh;
        private readonly Action onDisplayChanged;
        private readonly Action onThemeChanged;
        private readonly Action onFiltersChanged;

        // Top chrome
        private readonly SegmentTabs tabs;
        private readonly FluentButton refreshBtn, closeBtn;

        // Overview + Audio shared controls
        private readonly FluentButton prevPageBtn, nextPageBtn;
        private readonly FluentButton audioActionBtn, audioScanBtn;
        private readonly FluentSlider phoneSlider, masterSlider;
        private readonly FluentToggle autoReconnectToggle, autoStartToggle, headsetOnlyToggle;

        // Settings controls
        private readonly SegmentTabs themeSeg, placementSeg, intervalSeg, lowLevelSeg;
        private readonly FluentToggle lowAlertToggle, fullAlertToggle, startupToggle;

        // Inline rename box for Devices tab
        private readonly TextBox renameBox;
        private readonly Timer volumeSyncTimer;
        private string renamingDeviceId;

        // State
        private int overviewPage;
        private int deviceScroll;
        private string selectedDeviceId;
        private int audioDeviceHover = -1;
        private int logScrollOffset;
        private AudioBridgeSnapshot audioSnap;
        private DateTime? lastRefresh;
        private bool busy;
        private bool syncing;

        internal ControlCenter(
            bool demo,
            Preferences preferences,
            History history,
            BluetoothAudioBridge audioBridge,
            Func<Reading[]> getVisibleReadings,
            Func<Reading[]> getAllReadings,
            Func<string, string> getEstimate,
            Func<string, string> getDrain,
            Action requestRefresh,
            Action onDisplayChanged,
            Action onThemeChanged,
            Action onFiltersChanged) : base(WinW, WinH, 14)
        {
            this.demo = demo;
            this.preferences = preferences;
            this.history = history;
            this.audioBridge = audioBridge;
            this.getVisibleReadings = getVisibleReadings;
            this.getAllReadings = getAllReadings;
            this.getEstimate = getEstimate;
            this.getDrain = getDrain;
            this.requestRefresh = requestRefresh;
            this.onDisplayChanged = onDisplayChanged;
            this.onThemeChanged = onThemeChanged;
            this.onFiltersChanged = onFiltersChanged;

            KeyPreview = true;
            AccessibleName = "BluetoothAudioDock 控制中心";

            // Top bar
            tabs = new SegmentTabs(new[] { "概览", "手机音频", "设备", "设置" })
            {
                Bounds = new Rectangle(Theme.S(20), Theme.S(16), Theme.S(340), Theme.S(34))
            };
            tabs.SelectedIndexChanged += delegate { CancelRename(); LayoutActiveTab(); Invalidate(); };
            Controls.Add(tabs);

            refreshBtn = new FluentButton("刷新")
            {
                Bounds = new Rectangle(Theme.S(WinW - 120), Theme.S(16), Theme.S(56), Theme.S(34))
            };
            refreshBtn.Click += delegate { requestRefresh(); audioBridge.RefreshDevicesAsync(false); };
            Controls.Add(refreshBtn);

            closeBtn = new FluentButton("×", false, true)
            {
                Bounds = new Rectangle(Theme.S(WinW - 56), Theme.S(16), Theme.S(36), Theme.S(34))
            };
            closeBtn.Click += delegate { CancelRename(); Hide(); };
            Controls.Add(closeBtn);

            // Overview pagination
            prevPageBtn = new FluentButton("‹", false, true)
            {
                Bounds = new Rectangle(Theme.S(WinW - 88), Theme.S(266), Theme.S(28), Theme.S(24))
            };
            prevPageBtn.Click += delegate
            {
                if (overviewPage > 0)
                {
                    overviewPage--;
                    LayoutActiveTab();
                    Invalidate();
                }
            };
            Controls.Add(prevPageBtn);

            nextPageBtn = new FluentButton("›", false, true)
            {
                Bounds = new Rectangle(Theme.S(WinW - 52), Theme.S(266), Theme.S(28), Theme.S(24))
            };
            nextPageBtn.Click += delegate
            {
                int pages = TotalOverviewPages();
                if (overviewPage < pages - 1)
                {
                    overviewPage++;
                    LayoutActiveTab();
                    Invalidate();
                }
            };
            Controls.Add(nextPageBtn);

            // Audio controls
            audioActionBtn = new FluentButton("连接", true) { BackdropColor = () => Theme.Current.Card };
            audioActionBtn.Click += delegate { audioBridge.ToggleConnection(); };
            Controls.Add(audioActionBtn);

            audioScanBtn = new FluentButton("扫描") { BackdropColor = () => Theme.Current.Card };
            audioScanBtn.Click += delegate { audioBridge.RefreshDevicesAsync(false); };
            Controls.Add(audioScanBtn);

            phoneSlider = new FluentSlider("手机") { BackdropColor = () => Theme.Current.Card };
            phoneSlider.ValueChanged += delegate
            {
                if (!this.demo) SystemAudioVolume.SetPhoneSessionVolume(audioSnap == null ? "" : audioSnap.DeviceName, phoneSlider.Value);
            };
            phoneSlider.MuteClicked += delegate
            {
                if (this.demo) { phoneSlider.Muted = !phoneSlider.Muted; return; }
                SystemAudioVolume.TogglePhoneSessionMute(audioSnap == null ? "" : audioSnap.DeviceName);
                SyncVolumes();
            };
            Controls.Add(phoneSlider);

            masterSlider = new FluentSlider("耳机") { BackdropColor = () => Theme.Current.Card };
            masterSlider.ValueChanged += delegate
            {
                if (!this.demo) SystemAudioVolume.SetMasterVolume(masterSlider.Value);
            };
            masterSlider.MuteClicked += delegate
            {
                if (this.demo) { masterSlider.Muted = !masterSlider.Muted; return; }
                SystemAudioVolume.ToggleMasterMute();
                SyncVolumes();
            };
            Controls.Add(masterSlider);

            autoReconnectToggle = new FluentToggle("断线自动重连")
            {
                Bounds = new Rectangle(Theme.S(34), Theme.S(323), Theme.S(218), Theme.S(26)),
                BackdropColor = () => Theme.Current.Card
            };
            autoReconnectToggle.CheckedChanged += delegate { if (!syncing) audioBridge.AutoReconnect = autoReconnectToggle.Checked; };
            Controls.Add(autoReconnectToggle);

            autoStartToggle = new FluentToggle("启动自动连接")
            {
                Bounds = new Rectangle(Theme.S(286), Theme.S(323), Theme.S(218), Theme.S(26)),
                BackdropColor = () => Theme.Current.Card
            };
            autoStartToggle.CheckedChanged += delegate { if (!syncing) audioBridge.AutoConnectOnStart = autoStartToggle.Checked; };
            Controls.Add(autoStartToggle);

            headsetOnlyToggle = new FluentToggle("仅连接耳机时播放手机音频（防止电脑外放）")
            {
                Bounds = new Rectangle(Theme.S(34), Theme.S(352), Theme.S(470), Theme.S(26)),
                BackdropColor = () => Theme.Current.Card
            };
            headsetOnlyToggle.CheckedChanged += delegate { if (!syncing) audioBridge.HeadsetOnly = headsetOnlyToggle.Checked; };
            Controls.Add(headsetOnlyToggle);

            // Settings controls
            themeSeg = new SegmentTabs(new[] { "跟随系统", "浅色", "深色" })
            {
                Bounds = new Rectangle(Theme.S(220), Theme.S(92), Theme.S(284), Theme.S(32)),
                BackdropColor = () => Theme.Current.Card
            };
            themeSeg.SelectedIndexChanged += delegate
            {
                if (syncing) return;
                preferences.SaveTheme((ThemePreference)themeSeg.SelectedIndex);
                onThemeChanged();
            };
            Controls.Add(themeSeg);

            placementSeg = new SegmentTabs(new[] { "任务栏同排", "任务栏上方", "仅托盘" })
            {
                Bounds = new Rectangle(Theme.S(220), Theme.S(136), Theme.S(284), Theme.S(32)),
                BackdropColor = () => Theme.Current.Card
            };
            placementSeg.SelectedIndexChanged += delegate
            {
                if (syncing) return;
                preferences.SaveDisplay(preferences.Interval, preferences.LowLevel, (BarPlacement)placementSeg.SelectedIndex);
                onDisplayChanged();
            };
            Controls.Add(placementSeg);

            intervalSeg = new SegmentTabs(new[] { "1分", "3分", "5分", "10分", "15分" })
            {
                Bounds = new Rectangle(Theme.S(220), Theme.S(224), Theme.S(284), Theme.S(32)),
                BackdropColor = () => Theme.Current.Card
            };
            intervalSeg.SelectedIndexChanged += delegate
            {
                if (syncing) return;
                preferences.SaveDisplay(Preferences.Intervals[intervalSeg.SelectedIndex], preferences.LowLevel, preferences.Placement);
                onDisplayChanged();
            };
            Controls.Add(intervalSeg);

            lowLevelSeg = new SegmentTabs(new[] { "10%", "15%", "20%", "25%", "30%" })
            {
                Bounds = new Rectangle(Theme.S(220), Theme.S(268), Theme.S(284), Theme.S(32)),
                BackdropColor = () => Theme.Current.Card
            };
            lowLevelSeg.SelectedIndexChanged += delegate
            {
                if (syncing) return;
                preferences.SaveDisplay(preferences.Interval, Preferences.LowLevels[lowLevelSeg.SelectedIndex], preferences.Placement);
                onDisplayChanged();
            };
            Controls.Add(lowLevelSeg);

            lowAlertToggle = new FluentToggle("低电量桌面提醒")
            {
                Bounds = new Rectangle(Theme.S(36), Theme.S(350), Theme.S(468), Theme.S(30)),
                BackdropColor = () => Theme.Current.Card
            };
            lowAlertToggle.CheckedChanged += delegate { if (!syncing) preferences.SaveAlerts(lowAlertToggle.Checked, fullAlertToggle.Checked); };
            Controls.Add(lowAlertToggle);

            fullAlertToggle = new FluentToggle("充满电（100%）提醒")
            {
                Bounds = new Rectangle(Theme.S(36), Theme.S(386), Theme.S(468), Theme.S(30)),
                BackdropColor = () => Theme.Current.Card
            };
            fullAlertToggle.CheckedChanged += delegate { if (!syncing) preferences.SaveAlerts(lowAlertToggle.Checked, fullAlertToggle.Checked); };
            Controls.Add(fullAlertToggle);

            startupToggle = new FluentToggle(demo ? "登录 Windows 时自动启动（实机可用）" : "登录 Windows 时自动启动 BluetoothAudioDock")
            {
                Bounds = new Rectangle(Theme.S(36), Theme.S(422), Theme.S(468), Theme.S(30)),
                BackdropColor = () => Theme.Current.Card,
                Enabled = !demo
            };
            startupToggle.CheckedChanged += delegate { if (!syncing) preferences.SetRunOnLogin(startupToggle.Checked); };
            Controls.Add(startupToggle);

            // Inline rename box
            renameBox = new TextBox
            {
                Visible = false,
                BorderStyle = BorderStyle.FixedSingle,
                Font = Typography.SystemFont(Theme.S(12))
            };
            renameBox.KeyDown += delegate(object sender, KeyEventArgs e)
            {
                if (e.KeyCode == Keys.Enter) { e.SuppressKeyPress = true; CommitRename(); }
                else if (e.KeyCode == Keys.Escape) { e.SuppressKeyPress = true; CancelRename(); }
            };
            renameBox.LostFocus += delegate { CommitRename(); };
            Controls.Add(renameBox);

            KeyDown += delegate(object sender, KeyEventArgs e)
            {
                if (e.KeyCode == Keys.Escape)
                {
                    if (renameBox.Visible) CancelRename();
                    else Hide();
                }
                else if (e.KeyCode == Keys.F5)
                {
                    requestRefresh();
                    audioBridge.RefreshDevicesAsync(false);
                }
            };
            Deactivate += delegate
            {
                if (renameBox.Visible) return;
                Hide();
            };
            volumeSyncTimer = new Timer { Interval = 1500 };
            volumeSyncTimer.Tick += delegate
            {
                if (Visible && (tabs.SelectedIndex == 0 || tabs.SelectedIndex == 1))
                    SyncVolumes();
            };

            VisibleChanged += delegate
            {
                if (Visible)
                {
                    SyncSettingsUI();
                    SyncVolumes();
                    LayoutActiveTab();
                    volumeSyncTimer.Start();
                    Invalidate();
                }
                else
                {
                    volumeSyncTimer.Stop();
                }
            };
            FormClosing += delegate(object sender, FormClosingEventArgs e)
            {
                if (e.CloseReason != CloseReason.UserClosing) return;
                e.Cancel = true;
                volumeSyncTimer.Stop();
                CancelRename();
                Hide();
            };

            ApplyTheme();
            SyncSettingsUI();
            LayoutActiveTab();
        }

        internal void SelectTab(int index)
        {
            tabs.SelectedIndex = index;
            LayoutActiveTab();
            Invalidate();
        }

        internal void ApplyTheme()
        {
            BackColor = Theme.Current.Canvas;
            renameBox.BackColor = Theme.Current.CardSubtle;
            renameBox.ForeColor = Theme.Current.Ink;
            Invalidate(true);
        }

        internal void SetRefreshState(bool running, DateTime? time)
        {
            busy = running;
            lastRefresh = time;
            refreshBtn.Enabled = !running;
            refreshBtn.Text = running ? "…" : "刷新";
            Invalidate();
        }

        internal void UpdateAudio(AudioBridgeSnapshot snapshot)
        {
            audioSnap = snapshot;
            if (snapshot != null)
            {
                syncing = true;
                autoReconnectToggle.Checked = audioBridge.AutoReconnect;
                autoStartToggle.Checked = audioBridge.AutoConnectOnStart;
                headsetOnlyToggle.Checked = audioBridge.HeadsetOnly;
                syncing = false;

                switch (snapshot.State)
                {
                    case AudioBridgeState.Connected:
                        audioActionBtn.Text = "断开";
                        audioActionBtn.Primary = false;
                        audioActionBtn.Enabled = true;
                        break;
                    case AudioBridgeState.Connecting:
                        audioActionBtn.Text = "取消";
                        audioActionBtn.Primary = false;
                        audioActionBtn.Enabled = true;
                        break;
                    case AudioBridgeState.Reconnecting:
                        audioActionBtn.Text = "停止重连";
                        audioActionBtn.Primary = false;
                        audioActionBtn.Enabled = true;
                        break;
                    case AudioBridgeState.Unsupported:
                        audioActionBtn.Text = "不可用";
                        audioActionBtn.Primary = false;
                        audioActionBtn.Enabled = false;
                        break;
                    default:
                        audioActionBtn.Text = "连接";
                        audioActionBtn.Primary = true;
                        audioActionBtn.Enabled = true;
                        break;
                }
                audioActionBtn.Invalidate();
            }
            SyncVolumes();
            Invalidate();
        }

        internal void DataChanged()
        {
            LayoutActiveTab();
            Invalidate();
        }

        private void SyncSettingsUI()
        {
            syncing = true;
            try
            {
                themeSeg.SelectedIndex = (int)preferences.Theme;
                placementSeg.SelectedIndex = (int)preferences.Placement;
                int ivIdx = Array.IndexOf(Preferences.Intervals, preferences.Interval);
                intervalSeg.SelectedIndex = ivIdx >= 0 ? ivIdx : 2;
                int lvIdx = Array.IndexOf(Preferences.LowLevels, preferences.LowLevel);
                lowLevelSeg.SelectedIndex = lvIdx >= 0 ? lvIdx : 2;
                lowAlertToggle.Checked = preferences.LowAlert;
                fullAlertToggle.Checked = preferences.FullAlert;
                startupToggle.Checked = preferences.RunOnLogin;
                autoReconnectToggle.Checked = audioBridge.AutoReconnect;
                autoStartToggle.Checked = audioBridge.AutoConnectOnStart;
                headsetOnlyToggle.Checked = audioBridge.HeadsetOnly;
            }
            finally { syncing = false; }
        }

        private void SyncVolumes()
        {
            if (demo)
            {
                phoneSlider.Enabled = true;
                masterSlider.Enabled = true;
                return;
            }
            int pVol, mVol;
            bool pMute, mMute;
            string name = audioSnap == null ? "" : audioSnap.DeviceName;
            bool hasPhone = SystemAudioVolume.TryGetPhoneSessionVolume(name, out pVol, out pMute);
            phoneSlider.Enabled = hasPhone;
            if (hasPhone) { phoneSlider.Value = pVol; phoneSlider.Muted = pMute; }
            bool hasMaster = SystemAudioVolume.TryGetMasterVolume(out mVol, out mMute);
            masterSlider.Enabled = hasMaster;
            if (hasMaster) { masterSlider.Value = mVol; masterSlider.Muted = mMute; }
        }

        private int TotalOverviewPages()
        {
            Reading[] vis = getVisibleReadings();
            return Math.Max(1, (vis.Length + 2) / 3);
        }

        private void LayoutActiveTab()
        {
            int tab = tabs.SelectedIndex;
            int pages = TotalOverviewPages();
            if (overviewPage < 0) overviewPage = 0;
            if (overviewPage >= pages) overviewPage = pages - 1;

            prevPageBtn.Visible = tab == 0 && pages > 1;
            nextPageBtn.Visible = tab == 0 && pages > 1;
            prevPageBtn.Enabled = overviewPage > 0;
            nextPageBtn.Enabled = overviewPage < pages - 1;
            prevPageBtn.Invalidate();
            nextPageBtn.Invalidate();

            bool showAudioCard = tab == 0 || tab == 1;
            audioActionBtn.Visible = showAudioCard;
            audioScanBtn.Visible = tab == 1;
            phoneSlider.Visible = showAudioCard;
            masterSlider.Visible = showAudioCard;

            if (tab == 0)
            {
                audioActionBtn.Bounds = new Rectangle(Theme.S(WinW - 114), Theme.S(314), Theme.S(78), Theme.S(32));
                phoneSlider.Bounds = new Rectangle(Theme.S(36), Theme.S(370), Theme.S(224), Theme.S(26));
                masterSlider.Bounds = new Rectangle(Theme.S(280), Theme.S(370), Theme.S(224), Theme.S(26));
            }
            else if (tab == 1)
            {
                audioScanBtn.Bounds = new Rectangle(Theme.S(WinW - 180), Theme.S(82), Theme.S(60), Theme.S(32));
                audioActionBtn.Bounds = new Rectangle(Theme.S(WinW - 114), Theme.S(82), Theme.S(78), Theme.S(32));
                phoneSlider.Bounds = new Rectangle(Theme.S(36), Theme.S(136), Theme.S(224), Theme.S(26));
                masterSlider.Bounds = new Rectangle(Theme.S(280), Theme.S(136), Theme.S(224), Theme.S(26));
            }

            autoReconnectToggle.Visible = tab == 1;
            autoStartToggle.Visible = tab == 1;
            headsetOnlyToggle.Visible = tab == 1;

            bool isSettings = tab == 3;
            themeSeg.Visible = isSettings;
            placementSeg.Visible = isSettings;
            intervalSeg.Visible = isSettings;
            lowLevelSeg.Visible = isSettings;
            lowAlertToggle.Visible = isSettings;
            fullAlertToggle.Visible = isSettings;
            startupToggle.Visible = isSettings;
        }

        private void StartRename(string id, string currentName, RectangleF rowRect)
        {
            renamingDeviceId = id;
            renameBox.Text = currentName ?? "";
            renameBox.Bounds = new Rectangle(
                Theme.S((int)(rowRect.X + 52)),
                Theme.S((int)(rowRect.Y + 11)),
                Theme.S(190),
                Theme.S(26));
            renameBox.Visible = true;
            renameBox.Focus();
            renameBox.SelectAll();
        }

        private void CommitRename()
        {
            if (!renameBox.Visible || string.IsNullOrEmpty(renamingDeviceId)) return;
            string id = renamingDeviceId;
            string next = renameBox.Text;
            renamingDeviceId = null;
            renameBox.Visible = false;
            preferences.SetAlias(id, next);
            onFiltersChanged();
            Invalidate();
        }

        private void CancelRename()
        {
            renamingDeviceId = null;
            renameBox.Visible = false;
        }

        protected override void OnMouseWheel(MouseEventArgs e)
        {
            base.OnMouseWheel(e);
            int delta = e.Delta > 0 ? -1 : 1;
            if (tabs.SelectedIndex == 2)
            {
                Reading[] all = getAllReadings();
                int maxScroll = Math.Max(0, all.Length - 3);
                int next = Math.Max(0, Math.Min(maxScroll, deviceScroll + delta));
                if (next != deviceScroll) { deviceScroll = next; Invalidate(); }
            }
            else if (tabs.SelectedIndex == 1 && audioSnap != null && audioSnap.Logs.Length > 4)
            {
                int maxOff = Math.Max(0, audioSnap.Logs.Length - 4);
                int next = Math.Max(0, Math.Min(maxOff, logScrollOffset - delta));
                if (next != logScrollOffset) { logScrollOffset = next; Invalidate(); }
            }
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            if (tabs.SelectedIndex != 1) return;
            float x = e.X / Theme.Scale;
            float y = e.Y / Theme.Scale;
            int idx = HitAudioDevice(x, y);
            if (idx != audioDeviceHover) { audioDeviceHover = idx; Invalidate(); }
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            if (e.Button != MouseButtons.Left) return;
            float x = e.X / Theme.Scale;
            float y = e.Y / Theme.Scale;

            if (tabs.SelectedIndex == 0)
            {
                HandleOverviewCardClick(x, y);
            }
            else if (tabs.SelectedIndex == 1)
            {
                int idx = HitAudioDevice(x, y);
                if (idx >= 0 && audioSnap != null && idx < audioSnap.Devices.Length)
                {
                    AudioDeviceEntry dev = audioSnap.Devices[idx];
                    bool connectNow = e.Clicks >= 2 || x >= WinW - 110;
                    audioBridge.SelectDevice(dev.Id, dev.Name, connectNow);
                }
            }
            else if (tabs.SelectedIndex == 2)
            {
                HandleDeviceRowClick(x, y);
            }
        }

        private void HandleOverviewCardClick(float x, float y)
        {
            if (y < 66 || y > 260 || x < 20 || x > WinW - 20) return;
            Reading[] list = getVisibleReadings();
            int pages = TotalOverviewPages();
            int safePage = Math.Max(0, Math.Min(pages - 1, overviewPage));
            int perPage = list.Length <= 2 ? 2 : 3;
            Reading[] slice = list.Skip(safePage * 3).Take(perPage).ToArray();
            if (slice.Length == 0) return;
            float gap = slice.Length <= 2 ? 12f : 10f;
            float cardW = (WinW - 40f - gap * (slice.Length - 1)) / slice.Length;
            for (int i = 0; i < slice.Length; i++)
            {
                float cx = 20f + i * (cardW + gap);
                if (x >= cx && x <= cx + cardW && !string.IsNullOrEmpty(slice[i].Id))
                {
                    selectedDeviceId = slice[i].Id;
                    SelectTab(2);
                    return;
                }
            }
        }

        private int HitAudioDevice(float x, float y)
        {
            if (audioSnap == null || audioSnap.Devices.Length == 0) return -1;
            if (x < 28 || x > WinW - 28 || y < 224 || y > 312) return -1;
            int idx = (int)((y - 224) / 29f);
            return idx >= 0 && idx < Math.Min(3, audioSnap.Devices.Length) ? idx : -1;
        }

        private void HandleDeviceRowClick(float x, float y)
        {
            Reading[] all = getAllReadings();
            if (all.Length == 0) return;
            for (int row = 0; row < 3; row++)
            {
                int idx = deviceScroll + row;
                if (idx >= all.Length) break;
                float ry = 88 + row * 68;
                if (y < ry || y > ry + 60 || x < 20 || x > WinW - 20) continue;
                Reading r = all[idx];
                if (string.IsNullOrEmpty(r.Id)) return;

                selectedDeviceId = r.Id;

                // Icon click -> cycle DeviceKind
                if (x >= 32 && x <= 68)
                {
                    DeviceKind[] kinds = { DeviceKind.Mouse, DeviceKind.Keyboard, DeviceKind.Headset, DeviceKind.Gamepad, DeviceKind.Generic };
                    int next = (Array.IndexOf(kinds, r.Kind) + 1) % kinds.Length;
                    preferences.SetIcon(r.Id, kinds[next]);
                    onFiltersChanged();
                    return;
                }
                // Rename button
                if (x >= 302 && x <= 354 && y >= ry + 15 && y <= ry + 45)
                {
                    StartRename(r.Id, r.Name, new RectangleF(20, ry, WinW - 40, 60));
                    return;
                }
                // Show on taskbar toggle
                if (x >= 362 && x <= 440 && y >= ry + 15 && y <= ry + 45)
                {
                    if (!preferences.IsHidden(r.Id))
                    {
                        preferences.SetShown(r.Id, !preferences.IsShown(r.Id));
                        onFiltersChanged();
                    }
                    return;
                }
                // Hide toggle
                if (x >= 448 && x <= 506 && y >= ry + 15 && y <= ry + 45)
                {
                    preferences.SetHidden(r.Id, !preferences.IsHidden(r.Id));
                    onFiltersChanged();
                    return;
                }

                Invalidate();
                return;
            }
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.ScaleTransform(Theme.Scale, Theme.Scale);

            Palette p = Theme.Current;
            using (var bg = new SolidBrush(p.Canvas))
                g.FillRectangle(bg, 0, 0, WinW, WinH);
            Theme.DrawRound(g, new RectangleF(0.5f, 0.5f, WinW - 1f, WinH - 1f), 14, p.Border);

            switch (tabs.SelectedIndex)
            {
                case 0: PaintOverview(g); break;
                case 1: PaintAudioTab(g); break;
                case 2: PaintDevicesTab(g); break;
                case 3: PaintSettingsTab(g); break;
            }
        }

        private void PaintOverview(Graphics g)
        {
            Palette p = Theme.Current;
            Reading[] list = getVisibleReadings();
            int totalPages = TotalOverviewPages();
            if (overviewPage < 0) overviewPage = 0;
            if (overviewPage >= totalPages) overviewPage = totalPages - 1;
            int perPage = list.Length <= 2 ? 2 : 3;
            int start = overviewPage * 3;
            Reading[] slice = list.Skip(start).Take(perPage).ToArray();

            if (slice.Length == 0)
            {
                var empty = new RectangleF(20, 66, WinW - 40, 194);
                Theme.FillRound(g, empty, 12, p.Card);
                Theme.DrawRound(g, empty, 12, p.Border);
                Theme.Text(g, "暂未检测到可读取电量的无线外设", 155, 152, 13, p.Muted);
            }
            else
            {
                float gap = slice.Length <= 2 ? 12f : 10f;
                float cardW = (WinW - 40f - gap * (slice.Length - 1)) / slice.Length;
                for (int i = 0; i < slice.Length; i++)
                    PaintBatteryCard(g, slice[i], new RectangleF(20f + i * (cardW + gap), 66f, cardW, 194f), slice.Length == 3);
            }

            if (list.Length > 3)
            {
                Theme.Text(g, string.Format("第 {0} / {1} 页", overviewPage + 1, totalPages), 24, 270, 11, p.Muted);
            }

            // Audio quick card
            PaintAudioCardChrome(g, 298f, 138f);

            // Footer
            string leftFoot = demo ? "演示模式 · 示例数据" : "每 " + preferences.Interval + " 分钟自动刷新";
            string rightFoot = busy ? "读取中…" : lastRefresh.HasValue ? "上次刷新 " + lastRefresh.Value.ToString("HH:mm") : "等待读取";
            Theme.Text(g, leftFoot, 22, 449, 11, p.Muted);
            Theme.TextRight(g, rightFoot, WinW - 22, 449, 11, p.Muted);
        }

        private void PaintBatteryCard(Graphics g, Reading state, RectangleF card, bool compact)
        {
            Palette p = Theme.Current;
            Theme.FillRound(g, card, 12, p.Card);
            Theme.DrawRound(g, card, 12, p.Border);

            float x = card.X + 14f;
            float w = card.Width - 28f;

            Theme.FillRound(g, new RectangleF(x, card.Y + 14f, 28, 28), 8, p.CardSubtle);
            Theme.DeviceIcon(g, state.Kind, x + 5, card.Y + 19, 18, p.Muted);
            Theme.TextClipped(g, state.Source ?? "外设", x + 36, card.Y + 13, w - 36, 10, p.Muted, TypeWeight.Regular);
            Theme.TextClipped(g, state.Name, x + 36, card.Y + 26, w - 36, compact ? 11.5f : 13f, p.Ink, TypeWeight.Medium);

            Color tone = Theme.ValueColor(state);
            Theme.Text(g, state.Value, x, card.Y + 56, compact ? 31f : 36f, tone, TypeWeight.Bold);
            Theme.BatteryBar(g, new RectangleF(x, card.Y + 104, w, 7), state.Level);

            string statusLine = state.Status ?? "";
            string est = !state.Charging && getEstimate != null ? getEstimate(state.Id) : "";
            string drain = getDrain != null ? getDrain(state.Id) : "";
            Theme.TextClipped(g, statusLine, x, card.Y + 118, w, 10.5f, state.Charging ? tone : p.Muted, TypeWeight.Regular);
            if (!string.IsNullOrEmpty(est) && est != statusLine)
                Theme.TextClipped(g, est, x, card.Y + 134, w, 10f, p.Muted, TypeWeight.Regular);
            else if (!string.IsNullOrEmpty(drain))
                Theme.TextClipped(g, drain, x, card.Y + 134, w, 10f, p.Muted, TypeWeight.Regular);

            Theme.Divider(g, x, card.Y + 158, card.Right - 14f, card.Y + 158, p.Divider);
            Theme.TextClipped(g, state.Link ?? "", x, card.Y + 168, w - 42, 10.5f, p.Muted, TypeWeight.Regular);
            Theme.TextRight(g, state.Updated.HasValue ? state.Updated.Value.ToString("HH:mm") : "—", card.Right - 14f, card.Y + 168, 10.5f, p.Muted);
        }

        private void PaintAudioCardChrome(Graphics g, float top, float height)
        {
            Palette p = Theme.Current;
            var card = new RectangleF(20, top, WinW - 40, height);
            Theme.FillRound(g, card, 12, p.Card);
            Theme.DrawRound(g, card, 12, p.Border);

            AudioBridgeState st = audioSnap == null ? AudioBridgeState.Disconnected : audioSnap.State;
            string name = audioSnap != null && !string.IsNullOrWhiteSpace(audioSnap.DeviceName) ? audioSnap.DeviceName : "手机蓝牙音频";
            string detail = audioSnap == null ? "未连接 · 切到「手机音频」选择设备" : audioSnap.DetailText;

            using (var dot = new SolidBrush(Theme.AudioDotColor(st)))
                g.FillEllipse(dot, 36, top + 21, 10, 10);

            float textMax = tabs.SelectedIndex == 1 ? 268 : 340;
            Theme.TextClipped(g, name, 54, top + 14, textMax, 13.5f, p.Ink, TypeWeight.Medium);
            Theme.TextClipped(g, detail, 36, top + 38, textMax + 20, 10.5f, st == AudioBridgeState.Connected ? p.Success : p.Muted, TypeWeight.Regular);

            Theme.Divider(g, 36, top + 62, WinW - 36, top + 62, p.Divider);
            Theme.Text(g, "点“手机/耳机”可静音 · 手机声偏小时请调大手机侧键音量", 36, top + height - 26, 10f, p.Muted);
        }

        private void PaintAudioTab(Graphics g)
        {
            Palette p = Theme.Current;
            PaintAudioCardChrome(g, 66f, 130f);

            // Paired devices list card
            Theme.Text(g, "已配对蓝牙设备（双击直接连接）", 22, 204, 11, p.Muted, TypeWeight.Medium);
            var listCard = new RectangleF(20, 222, WinW - 40, 94);
            Theme.FillRound(g, listCard, 12, p.Card);
            Theme.DrawRound(g, listCard, 12, p.Border);

            if (audioSnap == null || audioSnap.Devices.Length == 0)
            {
                Theme.Text(g, "未检测到已配对设备，请先在 Windows 蓝牙中与手机配对", 36, 260, 11.5f, p.Muted);
            }
            else
            {
                int visible = Math.Min(3, audioSnap.Devices.Length);
                for (int i = 0; i < visible; i++)
                {
                    AudioDeviceEntry dev = audioSnap.Devices[i];
                    var row = new RectangleF(26, 226 + i * 29, WinW - 52, 26);
                    bool selected = string.Equals(dev.Id, audioSnap.DeviceId, StringComparison.OrdinalIgnoreCase);
                    if (selected) Theme.FillRound(g, row, 7, p.AccentSoft);
                    else if (i == audioDeviceHover) Theme.FillRound(g, row, 7, p.CardHover);

                    Theme.TextClipped(g, dev.Name, row.X + 10, row.Y + 5, row.Width - 90, 12f, p.Ink, selected ? TypeWeight.Medium : TypeWeight.Regular);
                    string badge = selected && audioSnap.State == AudioBridgeState.Connected ? "已连接" : selected ? "当前目标" : "点击连接";
                    Theme.TextRight(g, badge, row.Right - 10, row.Y + 6, 10.5f, selected ? p.Accent : p.Muted);
                }
            }

            // Toggle strip card (2 rows: reconnect/startup + headset-only guard)
            var toggleCard = new RectangleF(20, 319, WinW - 40, 62);
            Theme.FillRound(g, toggleCard, 10, p.Card);
            Theme.DrawRound(g, toggleCard, 10, p.Border);
            Theme.Divider(g, 34, 350, WinW - 34, 350, p.Divider);

            // Log card
            Theme.Text(g, "连接与守护日志（滚轮翻看）", 22, 388, 10.5f, p.Muted, TypeWeight.Medium);
            var logCard = new RectangleF(20, 405, WinW - 40, 60);
            Theme.FillRound(g, logCard, 10, p.Card);
            Theme.DrawRound(g, logCard, 10, p.Border);

            if (audioSnap != null && audioSnap.Logs.Length > 0)
            {
                int total = audioSnap.Logs.Length;
                int end = Math.Max(0, total - logScrollOffset);
                int start = Math.Max(0, end - 3);
                for (int i = start; i < end; i++)
                    Theme.TextClipped(g, audioSnap.Logs[i], 32, 411 + (i - start) * 16.5f, WinW - 64, 10f, p.Muted, TypeWeight.Regular);
            }
            else
            {
                Theme.Text(g, "暂无日志记录", 32, 428, 11, p.Muted);
            }
        }

        private void PaintDevicesTab(Graphics g)
        {
            Palette p = Theme.Current;
            Reading[] all = getAllReadings();
            Theme.Text(g, string.Format("共 {0} 台外设 · 点行看下方电量曲线，点“任务栏”切换任务栏显示", all.Length), 22, 62, 10.5f, p.Muted);

            if (all.Length == 0)
            {
                var empty = new RectangleF(20, 88, WinW - 40, 372);
                Theme.FillRound(g, empty, 12, p.Card);
                Theme.DrawRound(g, empty, 12, p.Border);
                Theme.Text(g, "暂未检测到外设", 224, 260, 13, p.Muted);
                return;
            }

            int maxScroll = Math.Max(0, all.Length - 3);
            if (deviceScroll > maxScroll) deviceScroll = maxScroll;

            Reading selected = all.FirstOrDefault(item => string.Equals(item.Id, selectedDeviceId, StringComparison.OrdinalIgnoreCase)) ?? all[0];
            selectedDeviceId = selected.Id;

            for (int row = 0; row < 3; row++)
            {
                int idx = deviceScroll + row;
                if (idx >= all.Length) break;
                Reading r = all[idx];
                float ry = 88 + row * 68;
                var card = new RectangleF(20, ry, WinW - 40, 60);
                bool isSel = string.Equals(r.Id, selected.Id, StringComparison.OrdinalIgnoreCase);
                Theme.FillRound(g, card, 12, p.Card);
                Theme.DrawRound(g, card, 12, isSel ? p.Accent : p.Border, isSel ? 1.5f : 1f);

                bool hidden = preferences.IsHidden(r.Id);
                bool shown = preferences.IsShown(r.Id);

                Theme.FillRound(g, new RectangleF(32, ry + 14, 32, 32), 8, isSel ? p.AccentSoft : p.CardSubtle);
                Theme.DeviceIcon(g, r.Kind, 38, ry + 20, 20, hidden ? p.Muted : p.Accent);

                Theme.TextClipped(g, r.Name, 74, ry + 11, 218, 12.5f, hidden ? p.Muted : p.Ink, TypeWeight.Medium);
                string meta = string.Format("{0} · {1} · {2}", r.Value, r.Link ?? "未知", r.Source ?? "外设");
                Theme.TextClipped(g, meta, 74, ry + 32, 218, 10.5f, p.Muted, TypeWeight.Regular);

                PaintPill(g, new RectangleF(302, ry + 15, 52, 30), "改名", false);
                PaintPill(g, new RectangleF(362, ry + 15, 78, 30), shown ? "任务栏 ✓" : "任务栏", shown);
                PaintPill(g, new RectangleF(448, ry + 15, 58, 30), hidden ? "恢复" : "隐藏", hidden);
            }

            // Battery history line chart card for selected device
            PaintHistoryChartCard(g, selected, new RectangleF(20, 298, WinW - 40, 166));
        }

        private void PaintHistoryChartCard(Graphics g, Reading device, RectangleF card)
        {
            Palette p = Theme.Current;
            Theme.FillRound(g, card, 12, p.Card);
            Theme.DrawRound(g, card, 12, p.Border);

            Theme.TextClipped(g, device.Name + " · 近 24 小时电量曲线", card.X + 14, card.Y + 11, 310, 11.5f, p.Ink, TypeWeight.Medium);
            string est = history != null ? history.Estimate(device.Id) : "";
            Theme.TextRight(g, string.IsNullOrEmpty(est) ? device.Value : est, card.Right - 14, card.Y + 12, 10.5f, p.Muted);

            var area = new RectangleF(card.X + 38, card.Y + 38, card.Width - 54, card.Height - 64);
            using (var grid = new Pen(p.Divider) { DashStyle = DashStyle.Dot })
            {
                foreach (int level in new[] { 0, 50, 100 })
                {
                    float y = area.Bottom - area.Height * level / 100f;
                    g.DrawLine(grid, area.Left, y, area.Right, y);
                    Theme.TextRight(g, level.ToString(), area.Left - 5, y - 6, 9, p.Muted);
                }
            }

            double totalHours = 0;
            var points = history != null ? history.ActiveSeries(device.Id, 24.0, out totalHours) : new System.Collections.Generic.List<ActiveChartPoint>();
            string leftLabel = totalHours >= 23.95 ? "前 24h"
                : totalHours >= 0.1 ? "前 " + totalHours.ToString("0.#", System.Globalization.CultureInfo.InvariantCulture) + "h"
                : "前 24h";
            Theme.Text(g, leftLabel, area.Left, area.Bottom + 5, 9, p.Muted);
            Theme.TextRight(g, "现在", area.Right, area.Bottom + 5, 9, p.Muted);

            if (points.Count < 2 || totalHours <= 0)
            {
                Theme.Text(g, "暂无足够历史数据，运行一段时间后自动绘制电量折线图", area.Left + 46, area.Top + area.Height / 2f - 8, 11, p.Muted);
                return;
            }

            PointF[] line = points.Select(pt => new PointF(
                area.Left + area.Width * (float)(pt.Hour / totalHours),
                area.Bottom - area.Height * pt.Level / 100f)).ToArray();

            using (var brush = new LinearGradientBrush(area,
                Color.FromArgb(p.IsDark ? 68 : 60, p.GradEnd),
                Color.FromArgb(8, p.GradStart),
                LinearGradientMode.Vertical))
            {
                int segStart = 0;
                for (int i = 1; i <= line.Length; i++)
                {
                    bool gap = i == line.Length || points[i].Jump;
                    if (!gap) continue;
                    int segLen = i - segStart;
                    if (segLen >= 2)
                    {
                        var seg = new PointF[segLen];
                        Array.Copy(line, segStart, seg, 0, segLen);
                        using (var fillPath = new GraphicsPath())
                        {
                            fillPath.AddLines(seg);
                            fillPath.AddLine(seg[segLen - 1], new PointF(seg[segLen - 1].X, area.Bottom));
                            fillPath.AddLine(new PointF(seg[segLen - 1].X, area.Bottom), new PointF(seg[0].X, area.Bottom));
                            fillPath.CloseFigure();
                            g.FillPath(brush, fillPath);
                        }
                    }
                    segStart = i;
                }
            }

            using (var normalPen = new Pen(p.GradEnd, 2f) { LineJoin = LineJoin.Round, StartCap = LineCap.Round, EndCap = LineCap.Round })
            using (var chargePen = new Pen(p.Success, 2f) { LineJoin = LineJoin.Round, StartCap = LineCap.Round, EndCap = LineCap.Round })
            {
                for (int i = 1; i < line.Length; i++)
                {
                    if (points[i].Jump) continue;
                    g.DrawLine(points[i].Charging ? chargePen : normalPen, line[i - 1], line[i]);
                }
                PointF last = line[line.Length - 1];
                using (var dot = new SolidBrush(points[points.Count - 1].Charging ? p.Success : p.GradEnd))
                    g.FillEllipse(dot, last.X - 3.5f, last.Y - 3.5f, 7, 7);
            }
        }

        private void PaintPill(Graphics g, RectangleF r, string text, bool active)
        {
            Palette p = Theme.Current;
            Theme.FillRound(g, r, 7, active ? p.AccentSoft : p.CardSubtle);
            Theme.DrawRound(g, r, 7, active ? p.Accent : p.Border);
            using (var font = Typography.ControlFont(11))
                Theme.Caption(g, text, font, Rectangle.Round(r), active ? p.Accent : p.Ink, StringAlignment.Center);
        }

        private void PaintSettingsTab(Graphics g)
        {
            Palette p = Theme.Current;

            // Group 1: Appearance & Taskbar
            Theme.Text(g, "外观与任务栏", 22, 62, 11, p.Muted, TypeWeight.Medium);
            var g1 = new RectangleF(20, 80, WinW - 40, 102);
            Theme.FillRound(g, g1, 12, p.Card);
            Theme.DrawRound(g, g1, 12, p.Border);
            Theme.Text(g, "界面主题", 36, 99, 12.5f, p.Ink);
            Theme.Text(g, "任务栏电量条", 36, 143, 12.5f, p.Ink);

            // Group 2: Refresh & Battery
            Theme.Text(g, "刷新与电量阈值", 22, 194, 11, p.Muted, TypeWeight.Medium);
            var g2 = new RectangleF(20, 212, WinW - 40, 102);
            Theme.FillRound(g, g2, 12, p.Card);
            Theme.DrawRound(g, g2, 12, p.Border);
            Theme.Text(g, "自动刷新频率", 36, 231, 12.5f, p.Ink);
            Theme.Text(g, "低电量警告线", 36, 275, 12.5f, p.Ink);

            // Group 3: Alerts & Startup
            Theme.Text(g, "提醒与系统启动", 22, 326, 11, p.Muted, TypeWeight.Medium);
            var g3 = new RectangleF(20, 344, WinW - 40, 116);
            Theme.FillRound(g, g3, 12, p.Card);
            Theme.DrawRound(g, g3, 12, p.Border);
            Theme.Divider(g, 36, 382, WinW - 36, 382, p.Divider);
            Theme.Divider(g, 36, 418, WinW - 36, 418, p.Divider);
        }
    }
}
