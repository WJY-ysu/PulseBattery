using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;
using PulseBattery.Core;

namespace PulseBattery.UI
{
    internal sealed class BatteryCard : Control
    {
        private PeripheralDevice _device;
        private bool _hover;
        private bool _minimal;

        public event Action<int> ScrollRequested;
        public event EventHandler DragRequested;
        public event EventHandler SettingsRequested;

        public PeripheralDevice Device
        {
            get { return _device; }
        }

        public bool Minimal
        {
            get { return _minimal; }
            set
            {
                if (_minimal == value) return;
                _minimal = value;
                Invalidate();
            }
        }

        public BatteryCard()
        {
            SetStyle(ControlStyles.UserPaint
                | ControlStyles.AllPaintingInWmPaint
                | ControlStyles.OptimizedDoubleBuffer
                | ControlStyles.ResizeRedraw, true);
            BackColor = Theme.Bg;
            ForeColor = Theme.TextPrimary;
            Cursor = Cursors.Default;
            TabStop = false;
        }

        public void SetDevice(PeripheralDevice device)
        {
            _device = device;
            AccessibleName = device == null ? "" : device.DisplayName + " " + device.BatteryText;
            Invalidate();
        }

        protected override void OnMouseEnter(EventArgs e)
        {
            _hover = true;
            Invalidate();
            base.OnMouseEnter(e);
        }

        protected override void OnMouseLeave(EventArgs e)
        {
            _hover = false;
            Invalidate();
            base.OnMouseLeave(e);
        }

        protected override void OnMouseWheel(MouseEventArgs e)
        {
            Action<int> handler = ScrollRequested;
            if (handler != null) handler(e.Delta);
            base.OnMouseWheel(e);
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            if (_minimal && e.Button == MouseButtons.Left)
            {
                EventHandler drag = DragRequested;
                if (drag != null) drag(this, EventArgs.Empty);
            }
            base.OnMouseDown(e);
        }

        protected override void OnDoubleClick(EventArgs e)
        {
            if (_minimal)
            {
                EventHandler handler = SettingsRequested;
                if (handler != null) handler(this, EventArgs.Empty);
                return;
            }
            base.OnDoubleClick(e);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            if (_device == null) return;
            if (_minimal)
            {
                PaintMinimal(e.Graphics);
                return;
            }
            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.ClearTypeGridFit;
            g.PixelOffsetMode = PixelOffsetMode.HighQuality;

            float scale = DeviceDpi / 96f;
            float radius = 10f * scale;
            RectangleF rect = new RectangleF(0.5f, 0.5f, Width - 1f, Height - 1f);
            bool offline = !_device.Connected;
            Color cardColor = offline ? Color.FromArgb(24, 29, 36) : (_hover ? Theme.CardHover : Theme.Card);
            Color borderColor = _hover ? Color.FromArgb(52, 65, 80) : (offline ? Color.FromArgb(35, 43, 53) : Theme.BorderSoft);

            Theme.FillRounded(g, rect, radius, cardColor);
            Theme.DrawRoundedBorder(g, rect, radius, borderColor, 1f);

            bool narrow = Width < Theme.S(this, 190);
            bool compact = Height < Theme.S(this, 86);
            int pad = (int)Math.Round(13 * scale);
            int iconSize = compact ? (int)Math.Round(30 * scale) : (int)Math.Round(38 * scale);
            int textX = narrow ? pad : pad + iconSize + (int)Math.Round(11 * scale);
            int percentWidth = Math.Max((int)Math.Round(58 * scale), Math.Min((int)Math.Round(78 * scale), Width / 3));
            int nameRight = Math.Max(textX + 20, Width - pad - percentWidth);

            if (!narrow)
            {
                RectangleF iconRect = new RectangleF(pad, (Height - iconSize) / 2f, iconSize, iconSize);
                using (SolidBrush circle = new SolidBrush(offline
                    ? Color.FromArgb(30, 36, 44)
                    : Color.FromArgb(25, 45, 43)))
                    g.FillEllipse(circle, iconRect);
                Color iconColor = offline ? Theme.Offline : Theme.BatteryColor(_device.Battery, _device.State);
                DrawDeviceIcon(g, iconRect, _device.Kind, iconColor, scale);
            }

            int nameY = compact ? (int)Math.Round(8 * scale) : (int)Math.Round(11 * scale);
            Rectangle nameBounds = new Rectangle(
                textX, nameY, Math.Max(10, nameRight - textX), (int)Math.Round(22 * scale));
            Theme.DrawText(
                g, _device.DisplayName, Theme.Font(compact ? 9.5f : 10.5f, FontStyle.Bold),
                offline ? Color.FromArgb(196, 206, 218) : Theme.TextPrimary,
                nameBounds,
                TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine
                | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);

            string detail = BuildDetail();
            Rectangle detailBounds = new Rectangle(
                textX, nameY + (int)Math.Round((compact ? 27 : 29) * scale),
                Math.Max(10, Width - textX - pad), (int)Math.Round(18 * scale));
            Theme.DrawText(
                g, detail, Theme.Font(8.25f, FontStyle.Regular),
                offline ? Theme.TextMuted : Theme.TextSecondary, detailBounds,
                TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine
                | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);

            Color percentColor = offline
                ? Theme.Offline
                : Theme.BatteryColor(_device.Battery, _device.State);
            Rectangle percentBounds = new Rectangle(
                Width - pad - percentWidth, nameY - (int)Math.Round(2 * scale),
                Math.Max(1, percentWidth - (int)Math.Round(11 * scale)), (int)Math.Round(28 * scale));
            string percentText = _device.Battery.HasValue ? _device.Battery.Value.ToString() : "—";
            // "100" is wider than "78"; pick a size that actually fits this slot so
            // right-aligned drawing never clips the leading digit away.
            float[] percentSizes = narrow
                ? new float[] { 17f, 15f, 13f }
                : (compact ? new float[] { 19f, 17f, 15f, 13f }
                           : new float[] { 22f, 19f, 17f, 15f, 13f });
            Font percentFont = FitFont(g, percentText, percentSizes, percentBounds.Width);
            Theme.DrawText(
                g, percentText, percentFont,
                percentColor, percentBounds,
                TextFormatFlags.Right | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine
                | TextFormatFlags.NoPrefix);

            if (_device.Battery.HasValue)
            {
                Rectangle pctMark = new Rectangle(
                    Width - pad - (int)Math.Round(9 * scale),
                    nameY + (int)Math.Round(15 * scale),
                    (int)Math.Round(10 * scale), (int)Math.Round(14 * scale));
                Theme.DrawText(g, "%", Theme.Font(8f, FontStyle.Regular), percentColor, pctMark,
                    TextFormatFlags.Right | TextFormatFlags.Top | TextFormatFlags.NoPrefix);
            }

            int barY = Height - (compact ? (int)Math.Round(11 * scale) : (int)Math.Round(15 * scale));
            int barX = textX;
            int barWidth = Math.Max(10, Width - textX - pad);
            RectangleF barBack = new RectangleF(barX, barY, barWidth, Math.Max(2f, 3f * scale));
            using (SolidBrush brush = new SolidBrush(offline ? Color.FromArgb(38, 46, 56) : Color.FromArgb(44, 54, 66)))
                g.FillRectangle(brush, barBack);

            if (_device.Battery.HasValue)
            {
                int percent = Math.Max(0, Math.Min(100, _device.Battery.Value));
                float fillWidth = barWidth * (percent / 100f);
                if (fillWidth > 0.5f)
                {
                    using (SolidBrush brush = new SolidBrush(percentColor))
                        g.FillRectangle(brush, barX, barY, fillWidth, barBack.Height);
                }
            }

            if (_device.State == BatteryState.Charging && !narrow)
            {
                RectangleF bolt = new RectangleF(Width - pad - 15 * scale, Height - 26 * scale, 15 * scale, 15 * scale);
                DrawBolt(g, bolt, Theme.Charging, scale);
            }
        }

        private void PaintMinimal(Graphics g)
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.ClearTypeGridFit;
            float scale = DeviceDpi / 96f;
            RectangleF rect = new RectangleF(0.5f, 0.5f, Width - 1f, Height - 1f);
            Color color = _device.Connected
                ? Theme.BatteryColor(_device.Battery, _device.State)
                : Theme.Offline;
            Theme.FillRounded(g, rect, Theme.SF(this, 6), _hover ? Theme.CardHover : Theme.Card);
            Theme.DrawRoundedBorder(g, rect, Theme.SF(this, 6), Theme.BorderSoft, 1f);

            int pad = (int)Math.Round(9 * scale);
            // Size the value slot from the measured text so "100%" is never clipped.
            string valueText = _device.Battery.HasValue ? _device.Battery.Value + "%" : "—";
            float[] valueSizes = new float[] { 9.5f, 8.75f, 8f, 7.25f };
            Font valueFont = Theme.Font(valueSizes[0], FontStyle.Bold);
            int minSlot = (int)Math.Round(44 * scale);
            int needed = MeasureTextWidth(g, valueText, valueFont) + (int)Math.Round(4 * scale);
            int percentWidth = Math.Min(Math.Max(minSlot, needed), Math.Max(minSlot, Width / 2));
            valueFont = FitFont(g, valueText, valueSizes, percentWidth);
            Rectangle name = new Rectangle(
                pad, 0, Math.Max(10, Width - pad * 2 - percentWidth), Height);
            Theme.DrawText(
                g, _device.DisplayName, Theme.Font(9f, FontStyle.Regular),
                _device.Connected ? Theme.TextPrimary : Theme.TextMuted, name,
                TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine
                | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);

            Rectangle value = new Rectangle(Width - pad - percentWidth, 0, percentWidth, Height);
            Theme.DrawText(
                g, valueText,
                valueFont, color, value,
                TextFormatFlags.Right | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine
                | TextFormatFlags.NoPrefix);
        }

        /// <summary>Width the string really occupies with the GDI stack Theme.DrawText uses.</summary>
        private static int MeasureTextWidth(Graphics g, string text, Font font)
        {
            return TextRenderer.MeasureText(g, text, font,
                new Size(int.MaxValue, int.MaxValue),
                TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix).Width;
        }

        /// <summary>Largest size from <paramref name="sizes"/> whose text fits maxWidth.</summary>
        private static Font FitFont(Graphics g, string text, float[] sizes, int maxWidth)
        {
            for (int i = 0; i < sizes.Length; i++)
            {
                Font candidate = Theme.Font(sizes[i], FontStyle.Bold);
                if (MeasureTextWidth(g, text, candidate) <= maxWidth) return candidate;
            }
            return Theme.Font(sizes[sizes.Length - 1], FontStyle.Bold);
        }

        private string BuildDetail()
        {
            if (_device == null) return "";
            if (!_device.Battery.HasValue)
            {
                string state = _device.Connected ? "在线" : "离线";
                return _device.TransportText + " · " + state + " · 电量无法检测";
            }
            string detailState = _device.StateText;
            if (!_device.Connected) detailState = "离线";
            string detail = _device.TransportText;
            if (!string.IsNullOrEmpty(_device.Detail) && Width >= Theme.S(this, 330))
                detail += " · " + _device.Detail;
            detail += " · " + detailState;
            if (Width >= Theme.S(this, 390) && _device.Battery.HasValue)
                detail += " · " + Theme.RelativeTime(_device.UpdatedUtc);
            return detail;
        }

        private static void DrawDeviceIcon(Graphics g, RectangleF area, DeviceKind kind, Color color, float scale)
        {
            float x = area.X;
            float y = area.Y;
            float w = area.Width;
            float h = area.Height;
            using (Pen pen = new Pen(color, Math.Max(1.2f, 1.5f * scale)))
            {
                pen.StartCap = LineCap.Round;
                pen.EndCap = LineCap.Round;
                pen.LineJoin = LineJoin.Round;
                switch (kind)
                {
                    case DeviceKind.Mouse:
                        {
                            RectangleF body = new RectangleF(x + w * 0.27f, y + h * 0.12f, w * 0.46f, h * 0.76f);
                            using (GraphicsPath path = Theme.RoundedRect(body, w * 0.23f))
                                g.DrawPath(pen, path);
                            g.DrawLine(pen, x + w * 0.5f, y + h * 0.15f, x + w * 0.5f, y + h * 0.42f);
                            using (SolidBrush brush = new SolidBrush(color))
                                g.FillEllipse(brush, x + w * 0.47f, y + h * 0.32f, w * 0.06f, h * 0.08f);
                            break;
                        }
                    case DeviceKind.Keyboard:
                        {
                            RectangleF body = new RectangleF(x + w * 0.12f, y + h * 0.33f, w * 0.76f, h * 0.38f);
                            using (GraphicsPath path = Theme.RoundedRect(body, 3.5f * scale))
                                g.DrawPath(pen, path);
                            for (int row = 0; row < 2; row++)
                            {
                                for (int col = 0; col < 3; col++)
                                {
                                    float px = x + w * (0.23f + col * 0.2f);
                                    float py = y + h * (0.43f + row * 0.13f);
                                    g.DrawLine(pen, px, py, px + w * 0.1f, py);
                                }
                            }
                            break;
                        }
                    case DeviceKind.Headset:
                        {
                            g.DrawArc(pen, x + w * 0.2f, y + h * 0.18f, w * 0.6f, h * 0.54f, 180, 180);
                            g.DrawLine(pen, x + w * 0.2f, y + h * 0.45f, x + w * 0.2f, y + h * 0.66f);
                            g.DrawLine(pen, x + w * 0.8f, y + h * 0.45f, x + w * 0.8f, y + h * 0.66f);
                            using (SolidBrush brush = new SolidBrush(color))
                            {
                                g.FillEllipse(brush, x + w * 0.13f, y + h * 0.6f, w * 0.15f, h * 0.22f);
                                g.FillEllipse(brush, x + w * 0.72f, y + h * 0.6f, w * 0.15f, h * 0.22f);
                            }
                            break;
                        }
                    case DeviceKind.Gamepad:
                        {
                            RectangleF body = new RectangleF(x + w * 0.1f, y + h * 0.34f, w * 0.8f, h * 0.36f);
                            using (GraphicsPath path = Theme.RoundedRect(body, h * 0.17f))
                                g.DrawPath(pen, path);
                            g.DrawLine(pen, x + w * 0.3f, y + h * 0.43f, x + w * 0.3f, y + h * 0.61f);
                            g.DrawLine(pen, x + w * 0.22f, y + h * 0.52f, x + w * 0.38f, y + h * 0.52f);
                            using (SolidBrush brush = new SolidBrush(color))
                            {
                                g.FillEllipse(brush, x + w * 0.64f, y + h * 0.45f, w * 0.06f, h * 0.08f);
                                g.FillEllipse(brush, x + w * 0.71f, y + h * 0.56f, w * 0.06f, h * 0.08f);
                            }
                            break;
                        }
                    default:
                        {
                            RectangleF body = new RectangleF(x + w * 0.2f, y + h * 0.29f, w * 0.52f, h * 0.42f);
                            using (GraphicsPath path = Theme.RoundedRect(body, 2f * scale))
                                g.DrawPath(pen, path);
                            g.DrawLine(pen, x + w * 0.74f, y + h * 0.43f, x + w * 0.74f, y + h * 0.57f);
                            using (SolidBrush brush = new SolidBrush(color))
                                g.FillRectangle(brush, body.X + 3 * scale, body.Y + 3 * scale, body.Width * 0.5f, body.Height - 6 * scale);
                            break;
                        }
                }
            }
        }

        private static void DrawBolt(Graphics g, RectangleF area, Color color, float scale)
        {
            PointF[] points =
            {
                new PointF(area.X + area.Width * 0.56f, area.Y),
                new PointF(area.X + area.Width * 0.2f, area.Y + area.Height * 0.56f),
                new PointF(area.X + area.Width * 0.47f, area.Y + area.Height * 0.56f),
                new PointF(area.X + area.Width * 0.4f, area.Y + area.Height),
                new PointF(area.X + area.Width * 0.8f, area.Y + area.Height * 0.42f),
                new PointF(area.X + area.Width * 0.53f, area.Y + area.Height * 0.42f)
            };
            using (SolidBrush brush = new SolidBrush(color))
                g.FillPolygon(brush, points);
        }
    }
}
