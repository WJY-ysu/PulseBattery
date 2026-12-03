using System;
using System.Drawing;
using System.Windows.Forms;

namespace PulseBattery.UI
{
    internal sealed class IconButton : Control
    {
        private bool _hover;
        private bool _active;

        public string Glyph { get; set; }
        public float GlyphSize { get; set; }
        public Color GlyphColor { get; set; }
        public Color ActiveColor { get; set; }
        public Color HoverBackColor { get; set; }
        public string ToolTipText { get; set; }

        public bool Active
        {
            get { return _active; }
            set
            {
                if (_active == value) return;
                _active = value;
                Invalidate();
            }
        }

        public IconButton()
        {
            Glyph = "\uE713";
            GlyphSize = 10f;
            GlyphColor = Theme.TextSecondary;
            ActiveColor = Theme.Accent;
            HoverBackColor = Color.FromArgb(36, 44, 54);
            ToolTipText = "";
            SetStyle(ControlStyles.SupportsTransparentBackColor
                | ControlStyles.UserPaint
                | ControlStyles.AllPaintingInWmPaint
                | ControlStyles.OptimizedDoubleBuffer, true);
            BackColor = Color.Transparent;
            Cursor = Cursors.Hand;
            TabStop = false;
            Size = new Size(28, 28);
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

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
            Rectangle bounds = new Rectangle(0, 0, Width, Height);
            int inset = Theme.S(this, 4);
            Rectangle hoverRect = new Rectangle(inset, inset, Math.Max(0, Width - inset * 2), Math.Max(0, Height - inset * 2));
            if (_hover)
            {
                using (var path = Theme.RoundedRect(hoverRect, Theme.SF(this, 6)))
                using (var brush = new SolidBrush(HoverBackColor))
                    g.FillPath(brush, path);
            }

            Color color = _active ? ActiveColor : GlyphColor;
            if (!Enabled) color = Theme.TextMuted;
            TextRenderer.DrawText(
                g, Glyph, Theme.GlyphFont(GlyphSize), bounds, color,
                TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter
                | TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine);
        }
    }
}
