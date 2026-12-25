using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Text;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace BatteryBar
{
    internal sealed class Palette
    {
        internal bool IsDark;
        internal Color Canvas;
        internal Color Card;
        internal Color CardSubtle;
        internal Color CardHover;
        internal Color Border;
        internal Color Divider;
        internal Color Ink;
        internal Color Muted;
        internal Color Accent;
        internal Color AccentHover;
        internal Color AccentSoft;
        internal Color AccentText;
        internal Color Track;
        internal Color Success;
        internal Color Warning;
        internal Color Danger;
        internal Color GradStart;
        internal Color GradEnd;
        internal Color WarnStart;
        internal Color WarnEnd;
    }

    internal static class Theme
    {
        internal static readonly float Scale = GetScale();
        internal static int LowLevel = 20;

        private static readonly Palette LightPalette = new Palette
        {
            IsDark = false,
            Canvas = Color.FromArgb(244, 246, 249),
            Card = Color.FromArgb(255, 255, 255),
            CardSubtle = Color.FromArgb(236, 240, 245),
            CardHover = Color.FromArgb(231, 237, 244),
            Border = Color.FromArgb(222, 228, 236),
            Divider = Color.FromArgb(232, 237, 243),
            Ink = Color.FromArgb(20, 24, 31),
            Muted = Color.FromArgb(94, 106, 122),
            Accent = Color.FromArgb(15, 118, 110),
            AccentHover = Color.FromArgb(13, 148, 136),
            AccentSoft = Color.FromArgb(226, 244, 241),
            AccentText = Color.White,
            Track = Color.FromArgb(222, 229, 236),
            Success = Color.FromArgb(16, 148, 98),
            Warning = Color.FromArgb(217, 119, 6),
            Danger = Color.FromArgb(215, 58, 73),
            GradStart = Color.FromArgb(52, 211, 153),
            GradEnd = Color.FromArgb(37, 132, 235),
            WarnStart = Color.FromArgb(251, 191, 36),
            WarnEnd = Color.FromArgb(234, 88, 12)
        };

        private static readonly Palette DarkPalette = new Palette
        {
            IsDark = true,
            Canvas = Color.FromArgb(26, 29, 35),
            Card = Color.FromArgb(36, 40, 48),
            CardSubtle = Color.FromArgb(44, 49, 59),
            CardHover = Color.FromArgb(52, 58, 70),
            Border = Color.FromArgb(56, 63, 76),
            Divider = Color.FromArgb(49, 55, 67),
            Ink = Color.FromArgb(241, 245, 249),
            Muted = Color.FromArgb(148, 163, 184),
            Accent = Color.FromArgb(20, 184, 166),
            AccentHover = Color.FromArgb(45, 212, 191),
            AccentSoft = Color.FromArgb(30, 58, 62),
            AccentText = Color.FromArgb(15, 23, 28),
            Track = Color.FromArgb(58, 66, 80),
            Success = Color.FromArgb(52, 211, 153),
            Warning = Color.FromArgb(251, 191, 36),
            Danger = Color.FromArgb(248, 113, 113),
            GradStart = Color.FromArgb(52, 211, 153),
            GradEnd = Color.FromArgb(56, 189, 248),
            WarnStart = Color.FromArgb(251, 191, 36),
            WarnEnd = Color.FromArgb(249, 115, 22)
        };

        internal static Palette Current { get; private set; }

        static Theme()
        {
            Current = LightPalette;
        }

        internal static void Apply(ThemePreference preference)
        {
            bool dark = preference == ThemePreference.Dark ||
                (preference == ThemePreference.System && !Preferences.IsLightApps());
            Current = dark ? DarkPalette : LightPalette;
        }

        private static float GetScale()
        {
            Rectangle area = Screen.PrimaryScreen.WorkingArea;
            float fitting = Math.Min(area.Width / 600f, area.Height / 560f);
            using (Graphics g = Graphics.FromHwnd(IntPtr.Zero))
                return Math.Min(fitting, Math.Max(1f, g.DpiX / 96f));
        }

        internal static int S(int value) { return (int)Math.Round(value * Scale); }
        internal static float Sf(float value) { return value * Scale; }

        internal static Color ValueColor(Reading state)
        {
            if (!state.Level.HasValue) return Current.Muted;
            return state.Level.Value <= LowLevel ? Current.Warning : Current.Success;
        }

        internal static Color AudioDotColor(AudioBridgeState state)
        {
            switch (state)
            {
                case AudioBridgeState.Connected: return Current.Success;
                case AudioBridgeState.Connecting:
                case AudioBridgeState.Reconnecting: return Current.Warning;
                default: return Current.Muted;
            }
        }

        internal static GraphicsPath Round(RectangleF r, float radius)
        {
            float safe = Math.Max(0.5f, Math.Min(radius, Math.Min(r.Width, r.Height) / 2f));
            float d = safe * 2f;
            var path = new GraphicsPath();
            path.AddArc(r.X, r.Y, d, d, 180, 90);
            path.AddArc(r.Right - d, r.Y, d, d, 270, 90);
            path.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
            path.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
            path.CloseFigure();
            return path;
        }

        internal static void FillRound(Graphics g, RectangleF r, float radius, Color color)
        {
            if (r.Width <= 0 || r.Height <= 0) return;
            using (var brush = new SolidBrush(color))
            using (GraphicsPath path = Round(r, radius))
                g.FillPath(brush, path);
        }

        internal static void DrawRound(Graphics g, RectangleF r, float radius, Color color, float width = 1f)
        {
            if (r.Width <= 0 || r.Height <= 0) return;
            using (var pen = new Pen(color, width))
            using (GraphicsPath path = Round(r, radius))
                g.DrawPath(pen, path);
        }

        internal static void GradientRound(Graphics g, RectangleF r, float radius, Color start, Color end, LinearGradientMode mode)
        {
            if (r.Width <= 0 || r.Height <= 0) return;
            using (var brush = new LinearGradientBrush(r, start, end, mode))
            using (GraphicsPath path = Round(r, radius))
                g.FillPath(brush, path);
        }

        internal static void BatteryBar(Graphics g, RectangleF track, int? level)
        {
            float radius = track.Height / 2f;
            FillRound(g, track, radius, Current.Track);
            if (!level.HasValue || level.Value <= 0) return;
            float fillW = track.Width * Math.Min(100, level.Value) / 100f;
            if (fillW < 2f) return;
            bool low = level.Value <= LowLevel;
            GradientRound(g, new RectangleF(track.X, track.Y, fillW, track.Height),
                Math.Min(radius, fillW / 2f),
                low ? Current.WarnStart : Current.GradStart,
                low ? Current.WarnEnd : Current.GradEnd,
                LinearGradientMode.Horizontal);
        }

        internal static void Divider(Graphics g, float x1, float y1, float x2, float y2, Color color)
        {
            using (var pen = new Pen(color)) g.DrawLine(pen, x1, y1, x2, y2);
        }

        internal static void Text(Graphics g, string text, float x, float y, float size, Color color, TypeWeight weight = TypeWeight.Regular)
        {
            if (string.IsNullOrEmpty(text)) return;
            using (var font = Typography.Create(text, size, weight))
                DrawText(g, text, font, color, new RectangleF(x, y, 0, 0), StringFormat.GenericTypographic, size <= 20);
        }

        internal static void TextRight(Graphics g, string text, float x, float y, float size, Color color,
            TypeWeight weight = TypeWeight.Regular, bool useOutlines = true)
        {
            if (string.IsNullOrEmpty(text)) return;
            using (var font = Typography.Create(text, size, weight))
            using (var format = new StringFormat(StringFormat.GenericTypographic) { Alignment = StringAlignment.Far })
                DrawText(g, text, font, color, new RectangleF(x, y, 0, 0), format, useOutlines && size <= 20);
        }

        internal static void TextClipped(Graphics g, string text, float x, float y, float width, float size, Color color, TypeWeight weight = TypeWeight.Medium)
        {
            if (string.IsNullOrEmpty(text) || width <= 2) return;
            using (var font = Typography.Create(text, size, weight))
            using (var format = new StringFormat(StringFormat.GenericTypographic))
            {
                format.FormatFlags = (format.FormatFlags & ~StringFormatFlags.NoClip) | StringFormatFlags.NoWrap;
                format.Trimming = StringTrimming.EllipsisCharacter;
                DrawText(g, text, font, color, new RectangleF(x, y, width, size * 2), format, true);
            }
        }

        internal static void Caption(Graphics g, string text, Font font, Rectangle bounds, Color color, StringAlignment alignment)
        {
            if (string.IsNullOrEmpty(text) || bounds.Width <= 0 || bounds.Height <= 0) return;
            using (var format = new StringFormat(StringFormat.GenericTypographic)
            {
                Alignment = alignment,
                LineAlignment = StringAlignment.Center,
                Trimming = StringTrimming.EllipsisCharacter,
                FormatFlags = StringFormatFlags.NoWrap
            })
                DrawText(g, text, font, color, bounds, format, true);
        }

        private static void DrawText(Graphics g, string text, Font font, Color color, RectangleF bounds, StringFormat format, bool useOutlines)
        {
            bool laidOut = bounds.Width > 0;
            using (var brush = new SolidBrush(color))
            {
                if (useOutlines)
                {
                    using (var path = new GraphicsPath(FillMode.Winding))
                    {
                        try
                        {
                            if (laidOut) path.AddString(text, font.FontFamily, (int)font.Style, font.Size, bounds, format);
                            else path.AddString(text, font.FontFamily, (int)font.Style, font.Size, bounds.Location, format);
                        }
                        catch (ArgumentException) { path.Reset(); }
                        catch (ExternalException) { path.Reset(); }
                        if (path.PointCount != 0)
                        {
                            SmoothingMode prev = g.SmoothingMode;
                            try
                            {
                                g.SmoothingMode = SmoothingMode.AntiAlias;
                                g.FillPath(brush, path);
                            }
                            finally { g.SmoothingMode = prev; }
                            return;
                        }
                    }
                    g.TextRenderingHint = TextRenderingHint.AntiAlias;
                }
                else g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;

                if (laidOut) g.DrawString(text, font, brush, bounds, format);
                else g.DrawString(text, font, brush, bounds.Location, format);
            }
        }

        internal static void DeviceIcon(Graphics g, DeviceKind kind, float x, float y, float size, Color color)
        {
            GraphicsState saved = g.Save();
            g.TranslateTransform(x, y);
            g.ScaleTransform(size / 20f, size / 20f);
            using (var pen = new Pen(color, 1.6f) { StartCap = LineCap.Round, EndCap = LineCap.Round })
            {
                if (kind == DeviceKind.Headset)
                {
                    g.DrawArc(pen, 2.5f, 3f, 15, 15, 180, 180);
                    g.DrawLine(pen, 2.5f, 10.5f, 2.5f, 15);
                    g.DrawLine(pen, 17.5f, 10.5f, 17.5f, 15);
                    using (GraphicsPath left = Round(new RectangleF(2.5f, 11.5f, 4.5f, 6), 2))
                    using (GraphicsPath right = Round(new RectangleF(13, 11.5f, 4.5f, 6), 2))
                    { g.DrawPath(pen, left); g.DrawPath(pen, right); }
                }
                else if (kind == DeviceKind.Mouse)
                {
                    using (GraphicsPath path = Round(new RectangleF(5, 2, 10, 16), 5)) g.DrawPath(pen, path);
                    g.DrawLine(pen, 10, 5, 10, 8);
                }
                else if (kind == DeviceKind.Keyboard)
                {
                    using (GraphicsPath outline = Round(new RectangleF(1.5f, 4.5f, 17, 11), 2)) g.DrawPath(pen, outline);
                    for (int key = 0; key < 3; key++) g.DrawLine(pen, 5 + key * 4, 8, 5.6f + key * 4, 8);
                    g.DrawLine(pen, 6, 12, 14, 12);
                }
                else if (kind == DeviceKind.Gamepad)
                {
                    using (GraphicsPath body = Round(new RectangleF(1.5f, 5f, 17, 10), 4.5f)) g.DrawPath(pen, body);
                    g.DrawLine(pen, 5f, 10f, 8.2f, 10f);
                    g.DrawLine(pen, 6.6f, 8.4f, 6.6f, 11.6f);
                    g.DrawLine(pen, 13f, 9f, 13.3f, 9f);
                    g.DrawLine(pen, 14.8f, 11f, 15.1f, 11f);
                }
                else
                {
                    using (GraphicsPath path = Round(new RectangleF(2, 5, 15, 10), 2)) g.DrawPath(pen, path);
                    g.DrawLine(pen, 18, 8, 18, 12);
                    g.DrawLine(pen, 5, 10, 12, 10);
                }
            }
            g.Restore(saved);
        }
    }
}
