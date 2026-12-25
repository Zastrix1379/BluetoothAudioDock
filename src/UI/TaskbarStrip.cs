using System;
using System.Drawing;
using System.Windows.Forms;

namespace BatteryBar
{
    internal sealed class TaskbarStrip : FluentSurface
    {
        private const int ColumnWidth = 73;
        private const int StripHeight = 30;
        private const int CornerRadius = 8;
        private const int DemoBadgeWidth = 46;

        private readonly bool demo;
        private readonly Func<Reading[]> read;
        private readonly ToolTip tooltip = new ToolTip();
        private bool light;
        private bool docked;

        internal event EventHandler DevicesChanged;

        internal TaskbarStrip(bool demo, Func<Reading[]> read)
            : base(LogicalWidth(1, demo), StripHeight, CornerRadius)
        {
            this.demo = demo;
            this.read = read;
            BackColor = Color.FromArgb(30, 30, 30);
            Cursor = Cursors.Hand;
            AccessibleName = "BluetoothAudioDock 外设电量条";
            tooltip.SetToolTip(this, "单击打开 BluetoothAudioDock · 右键快捷菜单");
        }

        protected override void WndProc(ref Message message)
        {
            base.WndProc(ref message);
            if (message.Msg != 0x0219 || message.WParam.ToInt32() != 7) return;
            EventHandler changed = DevicesChanged;
            if (changed != null) changed(this, EventArgs.Empty);
        }

        internal static int LogicalWidth(int count, bool demo)
        {
            if (count == 0) return 0;
            return count * ColumnWidth + (demo ? DemoBadgeWidth : 0);
        }

        internal bool AdjustWidth(int count)
        {
            if (count == 0 || ClientSize.Width == Theme.S(LogicalWidth(count, demo))) return false;
            if (Visible) Hide();
            SetRoundedSize(LogicalWidth(count, demo), StripHeight, CornerRadius);
            return true;
        }

        internal void SetPlacement(bool onTaskbar)
        {
            bool nextLight = onTaskbar && Preferences.IsLightTaskbar();
            if (docked == onTaskbar && light == nextLight) return;
            docked = onTaskbar;
            light = nextLight;
            BackColor = light ? Color.FromArgb(241, 243, 245) : Color.FromArgb(30, 30, 30);
            Invalidate();
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing) tooltip.Dispose();
            base.Dispose(disposing);
        }

        protected override bool ShowWithoutActivation { get { return true; } }

        protected override CreateParams CreateParams
        {
            get
            {
                CreateParams p = base.CreateParams;
                p.ExStyle |= 0x08000000; // WS_EX_NOACTIVATE
                p.ClassStyle &= ~0x00020000;
                return p;
            }
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
            g.ScaleTransform(Theme.Scale, Theme.Scale);
            Reading[] states = read();
            if (states.Length == 0) return;

            Color border = light ? Color.FromArgb(216, 222, 224) : Color.FromArgb(58, 58, 58);
            Color iconColor = light ? Color.FromArgb(60, 60, 60) : Color.White;
            Theme.DrawRound(g, new RectangleF(.5f, .5f, Width / Theme.Scale - 1f, StripHeight - 1f), CornerRadius, border);

            for (int index = 0; index < states.Length; index++)
            {
                int x = index * ColumnWidth;
                if (index > 0) Theme.Divider(g, x, 7, x, 23, border);
                Theme.DeviceIcon(g, states[index].Kind, x + 8, 6, 17, iconColor);
                Color text = !states[index].Level.HasValue
                    ? iconColor
                    : states[index].Level.Value <= Theme.LowLevel
                        ? (light ? Color.FromArgb(210, 45, 45) : Color.FromArgb(255, 107, 107))
                        : (light ? Color.FromArgb(24, 24, 24) : Color.White);
                Theme.TextRight(g, states[index].Value, x + 65, 6, 13, text, TypeWeight.Bold, useOutlines: false);
            }

            if (demo)
            {
                int x = states.Length * ColumnWidth;
                Theme.Divider(g, x, 7, x, 23, border);
                Theme.Text(g, "演示", x + 10, 7, 11, iconColor);
            }
        }
    }
}
