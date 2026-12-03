using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;
using PulseBattery.Core;

namespace PulseBattery.UI
{
    internal static class Theme
    {
        public static readonly Color Bg = Color.FromArgb(17, 20, 24);
        public static readonly Color Header = Color.FromArgb(21, 25, 31);
        public static readonly Color Footer = Color.FromArgb(19, 23, 28);
        public static readonly Color Card = Color.FromArgb(28, 34, 42);
        public static readonly Color CardHover = Color.FromArgb(33, 41, 50);
        public static readonly Color Border = Color.FromArgb(42, 52, 64);
        public static readonly Color BorderSoft = Color.FromArgb(32, 40, 49);
        public static readonly Color TextPrimary = Color.FromArgb(240, 245, 249);
        public static readonly Color TextSecondary = Color.FromArgb(151, 164, 179);
        public static readonly Color TextMuted = Color.FromArgb(101, 114, 130);
        public static readonly Color Accent = Color.FromArgb(99, 230, 190);
        public static readonly Color AccentSoft = Color.FromArgb(32, 78, 67);
        public static readonly Color Charging = Color.FromArgb(125, 211, 252);
        public static readonly Color Warning = Color.FromArgb(246, 193, 119);
        public static readonly Color Danger = Color.FromArgb(255, 122, 122);
        public static readonly Color Offline = Color.FromArgb(86, 98, 112);
        public static readonly Color Demo = Color.FromArgb(190, 162, 255);

        private static readonly Dictionary<string, Font> FontCache = new Dictionary<string, Font>();
        private static readonly object FontGate = new object();
        private static string _uiFamily;
        private static string _glyphFamily;

        public static string UiFamily
        {
            get
            {
                if (_uiFamily == null) _uiFamily = FindFamily(new[] { "Microsoft YaHei UI", "Microsoft YaHei", "Segoe UI" });
                return _uiFamily;
            }
        }

        public static string GlyphFamily
        {
            get
            {
                if (_glyphFamily == null) _glyphFamily = FindFamily(new[] { "Segoe Fluent Icons", "Segoe MDL2 Assets", "Segoe UI Symbol" });
                return _glyphFamily;
            }
        }

        private static string FindFamily(string[] names)
        {
            try
            {
                var installed = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                foreach (FontFamily family in FontFamily.Families) installed.Add(family.Name);
                foreach (string name in names)
                    if (installed.Contains(name)) return name;
            }
            catch
            {
            }
            return "Segoe UI";
        }

        public static Font Font(float points, FontStyle style)
        {
            string key = points.ToString("0.##") + "|" + (int)style;
            lock (FontGate)
            {
                Font font;
                if (FontCache.TryGetValue(key, out font)) return font;
                font = new Font(UiFamily, points, style, GraphicsUnit.Point);
                FontCache[key] = font;
                return font;
            }
        }

        public static Font GlyphFont(float points)
        {
            string key = "g|" + points.ToString("0.##");
            lock (FontGate)
            {
                Font font;
                if (FontCache.TryGetValue(key, out font)) return font;
                font = new Font(GlyphFamily, points, FontStyle.Regular, GraphicsUnit.Point);
                FontCache[key] = font;
                return font;
            }
        }

        public static int S(Control control, float logical)
        {
            float scale = Dpi(control) / 96f;
            return Math.Max(1, (int)Math.Round(logical * scale));
        }

        public static float SF(Control control, float logical)
        {
            float scale = Dpi(control) / 96f;
            return logical * scale;
        }

        private static int Dpi(Control control)
        {
            if (control == null) return 96;
            try
            {
                if (control.IsHandleCreated)
                {
                    int dpi = NativeMethods.GetDpiForWindow(control.Handle);
                    if (dpi > 0) return dpi;
                }
                if (control.DeviceDpi > 0) return control.DeviceDpi;
            }
            catch
            {
            }
            return 96;
        }

        public static GraphicsPath RoundedRect(RectangleF rect, float radius)
        {
            GraphicsPath path = new GraphicsPath();
            float d = Math.Max(0, Math.Min(radius * 2, Math.Min(rect.Width, rect.Height)));
            if (d <= 0)
            {
                path.AddRectangle(rect);
                path.CloseFigure();
                return path;
            }
            path.AddArc(rect.X, rect.Y, d, d, 180, 90);
            path.AddArc(rect.Right - d, rect.Y, d, d, 270, 90);
            path.AddArc(rect.Right - d, rect.Bottom - d, d, d, 0, 90);
            path.AddArc(rect.X, rect.Bottom - d, d, d, 90, 90);
            path.CloseFigure();
            return path;
        }

        public static Color BatteryColor(int? percent, BatteryState state)
        {
            if (state == BatteryState.Charging) return Charging;
            if (!percent.HasValue) return Offline;
            if (percent.Value <= 20) return Danger;
            if (percent.Value <= 45) return Warning;
            return Accent;
        }

        public static string RelativeTime(DateTime utc)
        {
            if (utc == DateTime.MinValue) return "尚未更新";
            double seconds = Math.Max(0, (DateTime.UtcNow - utc).TotalSeconds);
            if (seconds < 45) return "刚刚";
            if (seconds < 90) return "1 分钟前";
            if (seconds < 3600) return Math.Round(seconds / 60.0) + " 分钟前";
            if (seconds < 86400) return Math.Round(seconds / 3600.0) + " 小时前";
            return Math.Round(seconds / 86400.0) + " 天前";
        }

        public static void DrawText(Graphics g, string text, Font font, Color color, Rectangle bounds,
            TextFormatFlags flags)
        {
            TextRenderer.DrawText(g, text, font, bounds, color, flags | TextFormatFlags.NoPrefix);
        }

        public static void FillRounded(Graphics g, RectangleF rect, float radius, Color color)
        {
            using (GraphicsPath path = RoundedRect(rect, radius))
            using (SolidBrush brush = new SolidBrush(color))
                g.FillPath(brush, path);
        }

        public static void DrawRoundedBorder(Graphics g, RectangleF rect, float radius, Color color, float width)
        {
            using (GraphicsPath path = RoundedRect(rect, radius))
            using (Pen pen = new Pen(color, width))
                g.DrawPath(pen, path);
        }
    }
}
