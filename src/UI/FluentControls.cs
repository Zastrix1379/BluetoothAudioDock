using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace BatteryBar
{
    internal class FluentSurface : Form
    {
        internal FluentSurface(int width, int height, int radius = 14)
        {
            AutoScaleMode = AutoScaleMode.None;
            FormBorderStyle = FormBorderStyle.None;
            StartPosition = FormStartPosition.Manual;
            ShowInTaskbar = false;
            TopMost = true;
            DoubleBuffered = true;
            SetRoundedSize(width, height, radius);
        }

        protected void SetRoundedSize(int width, int height, int radius)
        {
            ClientSize = new Size(Theme.S(width), Theme.S(height));
            using (GraphicsPath path = Theme.Round(new RectangleF(0, 0, Width, Height), Theme.S(radius)))
                Region = new Region(path);
        }

        protected override CreateParams CreateParams
        {
            get
            {
                CreateParams p = base.CreateParams;
                p.ExStyle |= 0x80;       // WS_EX_TOOLWINDOW
                p.ClassStyle |= 0x20000; // CS_DROPSHADOW
                return p;
            }
        }
    }

    internal sealed class FluentButton : Control
    {
        private bool hovered, pressed;
        internal bool Primary;
        internal bool Subtle;
        internal Func<Color> BackdropColor;

        internal FluentButton(string text, bool primary = false, bool subtle = false)
        {
            Text = text ?? "";
            Primary = primary;
            Subtle = subtle;
            Cursor = Cursors.Hand;
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint |
                ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
        }

        protected override void OnMouseEnter(EventArgs e) { base.OnMouseEnter(e); hovered = true; Invalidate(); }
        protected override void OnMouseLeave(EventArgs e) { base.OnMouseLeave(e); hovered = false; pressed = false; Invalidate(); }
        protected override void OnMouseDown(MouseEventArgs e) { base.OnMouseDown(e); if (e.Button == MouseButtons.Left) { pressed = true; Invalidate(); } }
        protected override void OnMouseUp(MouseEventArgs e) { base.OnMouseUp(e); pressed = false; Invalidate(); }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            Palette p = Theme.Current;
            Color bg = BackdropColor != null ? BackdropColor() : (Parent != null ? Parent.BackColor : p.Canvas);
            using (var b = new SolidBrush(bg)) g.FillRectangle(b, ClientRectangle);

            var rect = new RectangleF(0.5f, 0.5f, Width - 1f, Height - 1f);
            float radius = Math.Min(Theme.S(8), Height / 2f);
            Color fill, border, fore;

            if (!Enabled)
            {
                fill = p.CardSubtle;
                border = p.Border;
                fore = p.Muted;
            }
            else if (Primary)
            {
                fill = pressed ? p.Accent : hovered ? p.AccentHover : p.Accent;
                border = fill;
                fore = p.AccentText;
            }
            else if (Subtle)
            {
                fill = pressed ? p.CardHover : hovered ? p.CardSubtle : Color.Transparent;
                border = hovered ? p.Border : Color.Transparent;
                fore = p.Ink;
            }
            else
            {
                fill = pressed ? p.CardHover : hovered ? p.CardSubtle : p.Card;
                border = hovered ? p.Accent : p.Border;
                fore = p.Ink;
            }

            if (fill != Color.Transparent) Theme.FillRound(g, rect, radius, fill);
            if (border != Color.Transparent) Theme.DrawRound(g, rect, radius, border);

            using (var font = Typography.ControlFont(Theme.S(Text.Length == 1 ? 15 : 12)))
                Theme.Caption(g, Text, font, ClientRectangle, fore, StringAlignment.Center);
        }
    }

    internal sealed class SegmentTabs : Control
    {
        private string[] items;
        private int selectedIndex;
        private int hoveredIndex = -1;
        internal Func<Color> BackdropColor;

        internal event EventHandler SelectedIndexChanged;

        internal SegmentTabs(string[] items)
        {
            this.items = items ?? new string[0];
            Cursor = Cursors.Hand;
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint |
                ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
        }

        internal int SelectedIndex
        {
            get { return selectedIndex; }
            set
            {
                int next = Math.Max(0, Math.Min(items.Length - 1, value));
                if (selectedIndex == next) return;
                selectedIndex = next;
                Invalidate();
                EventHandler h = SelectedIndexChanged;
                if (h != null) h(this, EventArgs.Empty);
            }
        }

        private int HitTest(int x)
        {
            if (items.Length == 0 || Width <= 0) return -1;
            int idx = x * items.Length / Width;
            return idx >= 0 && idx < items.Length ? idx : -1;
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            int idx = HitTest(e.X);
            if (idx != hoveredIndex) { hoveredIndex = idx; Invalidate(); }
        }

        protected override void OnMouseLeave(EventArgs e)
        {
            base.OnMouseLeave(e);
            if (hoveredIndex != -1) { hoveredIndex = -1; Invalidate(); }
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            if (e.Button != MouseButtons.Left) return;
            int idx = HitTest(e.X);
            if (idx >= 0) SelectedIndex = idx;
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            Palette p = Theme.Current;
            Color parentBg = BackdropColor != null ? BackdropColor() : (Parent != null ? Parent.BackColor : p.Canvas);
            using (var b = new SolidBrush(parentBg)) g.FillRectangle(b, ClientRectangle);

            var outer = new RectangleF(0.5f, 0.5f, Width - 1f, Height - 1f);
            Theme.FillRound(g, outer, Theme.S(9), p.CardSubtle);
            Theme.DrawRound(g, outer, Theme.S(9), p.Border);

            if (items.Length == 0) return;
            float pad = Theme.S(3);
            float cellW = (Width - pad * 2f) / items.Length;
            using (var font = Typography.ControlFont(Theme.S(12)))
            {
                for (int i = 0; i < items.Length; i++)
                {
                    var cell = new RectangleF(pad + i * cellW, pad, cellW, Height - pad * 2f);
                    bool active = i == selectedIndex;
                    if (active)
                    {
                        Theme.FillRound(g, cell, Theme.S(7), p.Card);
                        Theme.DrawRound(g, cell, Theme.S(7), p.Border);
                    }
                    else if (i == hoveredIndex)
                    {
                        Theme.FillRound(g, cell, Theme.S(7), p.CardHover);
                    }
                    Theme.Caption(g, items[i], font, Rectangle.Round(cell), active ? p.Ink : p.Muted, StringAlignment.Center);
                }
            }
        }
    }

    internal sealed class FluentToggle : Control
    {
        private bool isChecked;
        private bool hovered;
        internal Func<Color> BackdropColor;

        internal event EventHandler CheckedChanged;

        internal FluentToggle(string text)
        {
            Text = text ?? "";
            Cursor = Cursors.Hand;
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint |
                ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
        }

        internal bool Checked
        {
            get { return isChecked; }
            set
            {
                if (isChecked == value) return;
                isChecked = value;
                Invalidate();
            }
        }

        protected override void OnMouseEnter(EventArgs e) { base.OnMouseEnter(e); hovered = true; Invalidate(); }
        protected override void OnMouseLeave(EventArgs e) { base.OnMouseLeave(e); hovered = false; Invalidate(); }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            if (!Enabled || e.Button != MouseButtons.Left) return;
            isChecked = !isChecked;
            Invalidate();
            EventHandler h = CheckedChanged;
            if (h != null) h(this, EventArgs.Empty);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            Palette p = Theme.Current;
            Color bg = BackdropColor != null ? BackdropColor() : p.Card;
            using (var b = new SolidBrush(bg)) g.FillRectangle(b, ClientRectangle);

            float sw = Theme.S(36);
            float sh = Theme.S(20);
            var pill = new RectangleF(Width - sw - Theme.S(2), (Height - sh) / 2f, sw, sh);
            Color trackColor = !Enabled ? p.Track : isChecked ? (hovered ? p.AccentHover : p.Accent) : (hovered ? p.CardHover : p.Track);
            Theme.FillRound(g, pill, sh / 2f, trackColor);
            if (!isChecked) Theme.DrawRound(g, pill, sh / 2f, p.Border);

            float knob = sh - Theme.S(6);
            float kx = isChecked ? pill.Right - knob - Theme.S(3) : pill.Left + Theme.S(3);
            using (var kb = new SolidBrush(isChecked ? p.AccentText : Color.White))
                g.FillEllipse(kb, kx, pill.Top + Theme.S(3), knob, knob);

            using (var font = Typography.ControlFont(Theme.S(12)))
                Theme.Caption(g, Text, font, new Rectangle(0, 0, Math.Max(0, (int)pill.Left - Theme.S(10)), Height),
                    Enabled ? p.Ink : p.Muted, StringAlignment.Near);
        }
    }

    internal sealed class FluentSlider : Control
    {
        private int value = 100;
        private bool muted;
        private bool dragging;
        private bool hovered;
        private readonly string label;
        internal Func<Color> BackdropColor;

        internal event EventHandler ValueChanged;
        internal event EventHandler MuteClicked;

        internal FluentSlider(string label)
        {
            this.label = label ?? "";
            Cursor = Cursors.Hand;
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint |
                ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
        }

        internal int Value
        {
            get { return value; }
            set
            {
                int next = Math.Max(0, Math.Min(100, value));
                if (this.value == next) return;
                this.value = next;
                Invalidate();
            }
        }

        internal bool Muted
        {
            get { return muted; }
            set
            {
                if (muted == value) return;
                muted = value;
                Invalidate();
            }
        }

        private RectangleF TrackRect()
        {
            float left = Theme.S(42);
            float right = Width - Theme.S(40);
            float trackW = Math.Max(Theme.S(36), right - left);
            float h = Math.Max(4f, Theme.S(5));
            return new RectangleF(left, (Height - h) / 2f, trackW, h);
        }

        private void UpdateFromX(int mouseX)
        {
            RectangleF track = TrackRect();
            float ratio = (mouseX - track.Left) / Math.Max(1f, track.Width);
            int next = Math.Max(0, Math.Min(100, (int)Math.Round(ratio * 100f)));
            if (next != value || (next > 0 && muted))
            {
                value = next;
                if (next > 0) muted = false;
                Invalidate();
                EventHandler h = ValueChanged;
                if (h != null) h(this, EventArgs.Empty);
            }
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            if (!Enabled || e.Button != MouseButtons.Left) return;
            if (e.X < Theme.S(38))
            {
                EventHandler h = MuteClicked;
                if (h != null) h(this, EventArgs.Empty);
                return;
            }
            dragging = true;
            Capture = true;
            UpdateFromX(e.X);
        }

        protected override void OnMouseMove(MouseEventArgs e) { base.OnMouseMove(e); if (dragging) UpdateFromX(e.X); }

        protected override void OnMouseUp(MouseEventArgs e)
        {
            base.OnMouseUp(e);
            if (dragging) { dragging = false; Capture = false; Invalidate(); }
        }

        protected override void OnMouseWheel(MouseEventArgs e)
        {
            base.OnMouseWheel(e);
            if (!Enabled) return;
            int next = Math.Max(0, Math.Min(100, value + (e.Delta > 0 ? 5 : -5)));
            if (next != value)
            {
                value = next;
                if (next > 0) muted = false;
                Invalidate();
                EventHandler h = ValueChanged;
                if (h != null) h(this, EventArgs.Empty);
            }
        }

        protected override void OnMouseEnter(EventArgs e) { base.OnMouseEnter(e); hovered = true; Invalidate(); }
        protected override void OnMouseLeave(EventArgs e) { base.OnMouseLeave(e); hovered = false; Invalidate(); }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            Palette p = Theme.Current;
            Color bg = BackdropColor != null ? BackdropColor() : p.Card;
            using (var b = new SolidBrush(bg)) g.FillRectangle(b, ClientRectangle);

            Color textColor = !Enabled ? p.Border : muted ? p.Warning : p.Muted;
            using (var font = Typography.ControlFont(Theme.S(11)))
            {
                Theme.Caption(g, label, font, new Rectangle(0, 0, Theme.S(38), Height), textColor, StringAlignment.Near);
                string pct = !Enabled ? "—" : muted ? "静音" : value + "%";
                Theme.Caption(g, pct, font, new Rectangle(Width - Theme.S(36), 0, Theme.S(36), Height), textColor, StringAlignment.Far);
            }

            RectangleF track = TrackRect();
            float radius = track.Height / 2f;
            Theme.FillRound(g, track, radius, p.Track);

            float fillRatio = !Enabled || muted ? 0f : value / 100f;
            float fillW = track.Width * fillRatio;
            if (fillW >= 2f)
            {
                Theme.GradientRound(g, new RectangleF(track.X, track.Y, fillW, track.Height),
                    Math.Min(radius, fillW / 2f), p.GradStart, p.GradEnd, LinearGradientMode.Horizontal);
            }

            if (Enabled)
            {
                float knobSize = Theme.S(hovered || dragging ? 13 : 11);
                float cx = track.Left + track.Width * (muted ? 0f : value / 100f);
                var knob = new RectangleF(cx - knobSize / 2f, track.Top + track.Height / 2f - knobSize / 2f, knobSize, knobSize);
                using (var fill = new SolidBrush(p.IsDark ? Color.FromArgb(245, 248, 250) : Color.White))
                using (var border = new Pen(hovered || dragging ? p.Accent : p.Border, 1.5f))
                {
                    g.FillEllipse(fill, knob);
                    g.DrawEllipse(border, knob);
                }
            }
        }
    }
}
