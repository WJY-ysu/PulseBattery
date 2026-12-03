using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Linq;
using System.Windows.Forms;
using PulseBattery.Core;

namespace PulseBattery.UI
{
    internal sealed class CardsPanel : Panel
    {
        private readonly List<BatteryCard> _cards = new List<BatteryCard>();
        private readonly Dictionary<string, BatteryCard> _byKey =
            new Dictionary<string, BatteryCard>(StringComparer.OrdinalIgnoreCase);
        private readonly ToolTip _toolTip = new ToolTip();
        private int _columns = 1;
        private bool _compact;
        private bool _minimal;
        private bool _horizontal = true;
        private ContextMenuStrip _contextMenu;
        private int _scrollOffset;
        private int _contentHeight;
        private string _emptyTitle = "暂无可读取的外设";
        private string _emptySubtitle = "连接蓝牙或 2.4G 外设后，点击刷新";
        private bool _showEmpty = true;

        public CardsPanel()
        {
            SetStyle(ControlStyles.UserPaint
                | ControlStyles.AllPaintingInWmPaint
                | ControlStyles.OptimizedDoubleBuffer
                | ControlStyles.ResizeRedraw, true);
            BackColor = Theme.Bg;
            TabStop = true;
            _toolTip.AutoPopDelay = 12000;
            _toolTip.InitialDelay = 500;
            _toolTip.ReshowDelay = 100;
            _toolTip.ShowAlways = true;
            _toolTip.BackColor = Theme.Card;
            _toolTip.ForeColor = Theme.TextPrimary;
        }

        public event EventHandler DragRequested;
        public event EventHandler SettingsRequested;

        public void SetContextMenu(ContextMenuStrip menu)
        {
            _contextMenu = menu;
            ContextMenuStrip = menu;
            foreach (BatteryCard card in _cards) card.ContextMenuStrip = menu;
        }

        public void SetDevices(List<PeripheralDevice> devices, int columns, bool compact)
        {
            SetDevices(devices, columns, compact, _minimal, _horizontal);
        }

        public void SetDevices(List<PeripheralDevice> devices, int columns, bool compact,
            bool minimal, bool horizontal)
        {
            _columns = Math.Max(1, Math.Min(3, columns));
            _compact = compact;
            _minimal = minimal;
            _horizontal = horizontal;
            _showEmpty = devices == null || devices.Count == 0;

            var old = new Dictionary<string, BatteryCard>(_byKey, StringComparer.OrdinalIgnoreCase);
            _byKey.Clear();
            _cards.Clear();

            if (devices != null)
            {
                foreach (PeripheralDevice device in devices)
                {
                    if (device == null || string.IsNullOrEmpty(device.Key)) continue;
                    BatteryCard card;
                    if (!old.TryGetValue(device.Key, out card))
                    {
                        card = new BatteryCard();
                        card.ScrollRequested += OnCardWheel;
                        card.DragRequested += OnCardDrag;
                        card.SettingsRequested += OnCardSettings;
                        card.Tag = device.Key;
                        Controls.Add(card);
                    }
                    old.Remove(device.Key);
                    card.Minimal = minimal;
                    card.ContextMenuStrip = _contextMenu;
                    card.SetDevice(device);
                    _byKey[device.Key] = card;
                    _cards.Add(card);
                    _toolTip.SetToolTip(card, BuildTooltip(device));
                }
            }

            foreach (BatteryCard unused in old.Values)
            {
                Controls.Remove(unused);
                _toolTip.SetToolTip(unused, null);
                unused.Dispose();
            }

            _scrollOffset = Math.Max(0, Math.Min(_scrollOffset, Math.Max(0, _contentHeight - Height)));
            UpdateLayout();
            Invalidate();
        }

        public void SetEmptyState(string title, string subtitle, bool empty)
        {
            if (_emptyTitle == title && _emptySubtitle == subtitle && _showEmpty == empty) return;
            _emptyTitle = title;
            _emptySubtitle = subtitle;
            _showEmpty = empty;
            Invalidate();
        }

        private static string BuildTooltip(PeripheralDevice device)
        {
            string text = device.DisplayName;
            if (!string.IsNullOrEmpty(device.Name) && device.Name != device.DisplayName)
                text += "\n原名：" + device.Name;
            text += "\n" + device.TransportText;
            if (!string.IsNullOrEmpty(device.Detail)) text += " · " + device.Detail;
            text += "\n状态：" + device.StateText;
            if (device.Battery.HasValue) text += " · " + device.Battery.Value + "%";
            else
            {
                text += " · 电量无法检测";
                if (!string.IsNullOrEmpty(device.UnavailableReason))
                    text += "\n原因：" + device.UnavailableReason;
            }
            if (device.Millivolts.HasValue) text += " · " + device.Millivolts.Value + " mV";
            if (!string.IsNullOrEmpty(device.Source)) text += "\n来源：" + device.Source;
            text += "\n更新：" + Theme.RelativeTime(device.UpdatedUtc);
            if (!device.Connected) text += "\n设备当前未连接，显示的是上次记录";
            return text;
        }

        private void OnCardWheel(int delta)
        {
            ScrollBy(-delta / 120 * Theme.S(this, 48));
        }

        private void OnCardDrag(object sender, EventArgs e)
        {
            EventHandler handler = DragRequested;
            if (handler != null) handler(this, EventArgs.Empty);
        }

        private void OnCardSettings(object sender, EventArgs e)
        {
            EventHandler handler = SettingsRequested;
            if (handler != null) handler(this, EventArgs.Empty);
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            if (_minimal && e.Button == MouseButtons.Left)
            {
                EventHandler handler = DragRequested;
                if (handler != null) handler(this, EventArgs.Empty);
            }
            base.OnMouseDown(e);
        }

        protected override void OnMouseWheel(MouseEventArgs e)
        {
            ScrollBy(-e.Delta / 120 * Theme.S(this, 48));
            base.OnMouseWheel(e);
        }

        private void ScrollBy(int amount)
        {
            if (_minimal || amount == 0) return;
            int max = Math.Max(0, _contentHeight - Height);
            int next = Math.Max(0, Math.Min(max, _scrollOffset + amount));
            if (next == _scrollOffset) return;
            _scrollOffset = next;
            UpdateLayout();
            Invalidate();
        }

        private void UpdateLayout()
        {
            if (_minimal)
            {
                UpdateMinimalLayout();
                Invalidate();
                return;
            }

            int pad = Theme.S(this, 14);
            int gap = Theme.S(this, 10);
            int cardHeight = _compact ? Theme.S(this, 78) : Theme.S(this, 94);
            int columns = Math.Max(1, Math.Min(3, _columns));
            int available = Math.Max(0, ClientSize.Width - pad * 2);
            int cardWidth = (available - gap * (columns - 1)) / columns;
            if (cardWidth < Theme.S(this, 104))
            {
                columns = Math.Max(1, (available + gap) / (Theme.S(this, 104) + gap));
                cardWidth = (available - gap * (columns - 1)) / columns;
            }

            int x = pad;
            int y = pad - _scrollOffset;
            int col = 0;
            int rows = 0;
            foreach (BatteryCard card in _cards)
            {
                card.SetBounds(x, y, Math.Max(0, cardWidth), cardHeight);
                col++;
                x += cardWidth + gap;
                if (col >= columns)
                {
                    col = 0;
                    x = pad;
                    y += cardHeight + gap;
                    rows++;
                }
            }
            if (col > 0) rows++;
            if (_cards.Count == 0) rows = 0;
            _contentHeight = pad * 2 + rows * cardHeight + Math.Max(0, rows - 1) * gap;
        }

        private void UpdateMinimalLayout()
        {
            int pad = Theme.S(this, 7);
            int gap = Theme.S(this, 6);
            int rowHeight = Theme.S(this, 30);
            _scrollOffset = 0;
            int count = _cards.Count;
            if (_horizontal)
            {
                int available = Math.Max(0, ClientSize.Width - pad * 2);
                int chipWidth = count > 0 ? (available - gap * (count - 1)) / count : available;
                chipWidth = Math.Max(Theme.S(this, 80), chipWidth);
                int y = Math.Max(0, (Height - rowHeight) / 2);
                int x = pad;
                for (int i = 0; i < count; i++)
                {
                    _cards[i].SetBounds(x, y, chipWidth, rowHeight);
                    x += chipWidth + gap;
                }
                _contentHeight = Height;
            }
            else
            {
                int width = Math.Max(0, ClientSize.Width - pad * 2);
                int y = pad;
                for (int i = 0; i < count; i++)
                {
                    _cards[i].SetBounds(pad, y, width, rowHeight);
                    y += rowHeight + gap;
                }
                _contentHeight = pad * 2 + count * rowHeight + Math.Max(0, count - 1) * gap;
            }
        }

        protected override void OnResize(EventArgs eventargs)
        {
            base.OnResize(eventargs);
            int max = Math.Max(0, _contentHeight - Height);
            if (_scrollOffset > max) _scrollOffset = max;
            UpdateLayout();
            Invalidate();
        }

        protected override void OnPaintBackground(PaintEventArgs e)
        {
            using (SolidBrush brush = new SolidBrush(Theme.Bg))
                e.Graphics.FillRectangle(brush, ClientRectangle);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.ClearTypeGridFit;

            if (_showEmpty || _cards.Count == 0)
            {
                DrawEmptyState(g);
            }

            int max = Math.Max(0, _contentHeight - Height);
            if (max > 0)
            {
                int width = Theme.S(this, 3);
                int x = Width - width - Theme.S(this, 5);
                int trackTop = Theme.S(this, 10);
                int trackHeight = Math.Max(10, Height - trackTop * 2);
                using (SolidBrush track = new SolidBrush(Color.FromArgb(27, 33, 41)))
                    g.FillRectangle(track, x, trackTop, width, trackHeight);
                int thumbHeight = Math.Max(Theme.S(this, 22), (int)(trackHeight * (Height / (float)_contentHeight)));
                int thumbY = trackTop + (int)((trackHeight - thumbHeight) * (_scrollOffset / (float)max));
                using (SolidBrush thumb = new SolidBrush(Color.FromArgb(64, 78, 94)))
                    g.FillRectangle(thumb, x, thumbY, width, thumbHeight);
            }
        }

        private void DrawEmptyState(Graphics g)
        {
            if (_minimal)
            {
                Theme.DrawText(g, "暂无外设", Theme.Font(9f, FontStyle.Regular), Theme.TextMuted,
                    new Rectangle(0, 0, Width, Height),
                    TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter
                    | TextFormatFlags.NoPrefix);
                return;
            }

            int centerX = Width / 2;
            int centerY = Height / 2 - Theme.S(this, 10);
            float scale = DeviceDpi / 96f;
            RectangleF battery = new RectangleF(
                centerX - 21 * scale, centerY - 34 * scale, 42 * scale, 24 * scale);
            using (Pen pen = new Pen(Color.FromArgb(67, 82, 98), 1.5f * scale))
            {
                using (GraphicsPath path = Theme.RoundedRect(battery, 4 * scale))
                    g.DrawPath(pen, path);
                g.DrawLine(pen,
                    battery.Right + 2 * scale, battery.Y + 7 * scale,
                    battery.Right + 2 * scale, battery.Bottom - 7 * scale);
                float fill = battery.Width * 0.32f;
                using (SolidBrush brush = new SolidBrush(Color.FromArgb(45, 82, 76)))
                    g.FillRectangle(brush, battery.X + 4 * scale, battery.Y + 4 * scale,
                        fill, battery.Height - 8 * scale);
            }

            Rectangle titleRect = new Rectangle(
                Theme.S(this, 20), centerY + Theme.S(this, 6),
                Math.Max(10, Width - Theme.S(this, 40)), Theme.S(this, 24));
            Theme.DrawText(g, _emptyTitle, Theme.Font(10f, FontStyle.Bold), Theme.TextSecondary,
                titleRect, TextFormatFlags.HorizontalCenter | TextFormatFlags.Top | TextFormatFlags.NoPrefix);

            Rectangle subRect = new Rectangle(
                Theme.S(this, 24), centerY + Theme.S(this, 31),
                Math.Max(10, Width - Theme.S(this, 48)), Theme.S(this, 42));
            Theme.DrawText(g, _emptySubtitle, Theme.Font(8.25f, FontStyle.Regular), Theme.TextMuted,
                subRect, TextFormatFlags.HorizontalCenter | TextFormatFlags.Top
                | TextFormatFlags.WordBreak | TextFormatFlags.NoPrefix);
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                _toolTip.Dispose();
                foreach (BatteryCard card in _cards)
                    card.Dispose();
                _cards.Clear();
            }
            base.Dispose(disposing);
        }
    }
}
