using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows.Forms;
using PulseBattery.Core;

namespace PulseBattery.UI
{
    internal sealed class MainForm : Form
    {
        private const int WM_NCHITTEST = 0x0084;
        private const int WM_MOVING = 0x0216;
        private const int WM_SIZING = 0x0214;
        private const int WM_DEVICECHANGE = 0x0219;
        private const int WM_DISPLAYCHANGE = 0x007E;
        private const int WM_POWERBROADCAST = 0x0218;
        private const int HTCLIENT = 1;
        private const int HTCAPTION = 2;
        private const int HTLEFT = 10;
        private const int HTRIGHT = 11;
        private const int HTTOP = 12;
        private const int HTTOPLEFT = 13;
        private const int HTTOPRIGHT = 14;
        private const int HTBOTTOM = 15;
        private const int HTBOTTOMLEFT = 16;
        private const int HTBOTTOMRIGHT = 17;
        private const int HWND_BOTTOM = 1;
        private const uint SWP_NOSIZE = 0x0001;
        private const uint SWP_NOMOVE = 0x0002;
        private const uint SWP_NOACTIVATE = 0x0010;

        private readonly bool _demo;
        private readonly bool _startHidden;
        private AppConfig _config;
        private readonly DeviceMonitor _monitor;
        private readonly CardsPanel _cards;
        private readonly Panel _header;
        private readonly Panel _footer;
        private readonly IconButton _pinButton;
        private readonly IconButton _minButton;
        private readonly IconButton _closeButton;
        private readonly IconButton _refreshButton;
        private readonly IconButton _settingsButton;
        private readonly ToolTip _toolTip;
        private readonly Timer _saveTimer;
        private readonly Timer _deviceChangeTimer;
        private readonly NotifyIcon _tray;
        private readonly ContextMenuStrip _trayMenu;
        private readonly ToolStripMenuItem _miShow;
        private DeviceSnapshot _snapshot;
        private Rectangle _normalBounds;
        private Rectangle _expandedBounds;
        private Size _normalMinimumSize;
        private ContextMenuStrip _windowMenu;
        private bool _allowExit;
        private bool _settingsOpen;
        private bool _trayHintShown;
        private bool _collapsed;
        private bool _adjustingCollapse;
        private bool _clampingBounds;
        private readonly Panel _resizeGrip;
        private bool _gripDragging;
        private Point _gripStartCursor;
        private Size _gripStartSize;
        private bool _disposed;
        private string _busyText = "";
        private int _showMessage;

        public MainForm(AppConfig config, bool demo, bool startHidden)
        {
            _config = config;
            _demo = demo;
            _startHidden = startHidden;
            _config.Normalize();

            SetStyle(ControlStyles.OptimizedDoubleBuffer | ControlStyles.AllPaintingInWmPaint
                | ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
            AutoScaleMode = AutoScaleMode.None;
            FormBorderStyle = FormBorderStyle.None;
            StartPosition = FormStartPosition.Manual;
            ShowInTaskbar = true;
            BackColor = Theme.Bg;
            ForeColor = Theme.TextPrimary;
            Font = Theme.Font(9f, FontStyle.Regular);
            Text = AppInfo.DisplayName;
            KeyPreview = true;
            DoubleBuffered = true;
            CreateControl();
            Handle.ToString(); // 触发句柄创建，确保按真实 DPI 计算尺寸

            int width = _config.HasWindowPosition ? _config.WindowWidth : Theme.S(this, 360);
            int height = _config.HasWindowPosition ? _config.WindowHeight : Theme.S(this, 520);
            if (width < Theme.S(this, 320)) width = Theme.S(this, 360);
            if (height < Theme.S(this, 340)) height = Theme.S(this, 520);
            _normalMinimumSize = new Size(Theme.S(this, 292), Theme.S(this, 240));
            MinimumSize = _normalMinimumSize;
            Size = new Size(Math.Max(MinimumSize.Width, width), Math.Max(MinimumSize.Height, height));
            PlaceInitial();
            _normalBounds = Bounds;
            Logger.Info("窗口初始化: 96dpi单位=" + Theme.S(this, 96) + ", client=" + ClientSize.Width + "x" + ClientSize.Height);

            _showMessage = NativeMethods.RegisterWindowMessage(AppInfo.ShowMessageName);

            _toolTip = new ToolTip();
            _toolTip.AutoPopDelay = 12000;
            _toolTip.InitialDelay = 450;
            _toolTip.ShowAlways = true;

            _header = new Panel();
            _header.BackColor = Theme.Header;
            _header.Paint += PaintHeader;
            _header.MouseDown += DragWindow;
            Controls.Add(_header);

            _footer = new Panel();
            _footer.BackColor = Theme.Footer;
            _footer.Paint += PaintFooter;
            Controls.Add(_footer);

            _cards = new CardsPanel();
            Controls.Add(_cards);
            _cards.SetEmptyState("正在读取外设…", "首次扫描蓝牙和 HID 设备，可能需要几秒", true);

            _pinButton = MakeIconButton("\uE718", "锁定窗口位置");
            _pinButton.Click += delegate { ToggleLockPosition(); };
            _header.Controls.Add(_pinButton);

            _minButton = MakeIconButton("\uE921", "折叠到标题栏");
            _minButton.Click += delegate { ToggleCollapse(); };
            _header.Controls.Add(_minButton);

            _closeButton = MakeIconButton("\uE8BB", "关闭");
            _closeButton.HoverBackColor = Color.FromArgb(78, 38, 42);
            _closeButton.Click += delegate { Close(); };
            _header.Controls.Add(_closeButton);

            _refreshButton = MakeIconButton("\uE72C", "立即刷新");
            _refreshButton.Click += delegate { RefreshNow(); };
            _footer.Controls.Add(_refreshButton);

            _settingsButton = MakeIconButton("\uE713", "设置");
            _settingsButton.Click += delegate { OpenSettings(); };
            _footer.Controls.Add(_settingsButton);

            _resizeGrip = CreateResizeGrip();
            Controls.Add(_resizeGrip);
            _resizeGrip.BringToFront();

            _tray = new NotifyIcon();
            Icon appIcon = Icon.ExtractAssociatedIcon(Application.ExecutablePath);
            if (appIcon != null) _tray.Icon = appIcon;
            else _tray.Icon = SystemIcons.Application;
            _tray.Text = AppInfo.DisplayName;
            _tray.Visible = true;
            _tray.DoubleClick += delegate { ShowFromTray(); };

            _trayMenu = BuildTrayMenu();
            _tray.ContextMenuStrip = _trayMenu;
            _miShow = (ToolStripMenuItem)_trayMenu.Items[0];

            _windowMenu = BuildWindowMenu();
            _header.ContextMenuStrip = _windowMenu;
            _footer.ContextMenuStrip = _windowMenu;
            _cards.DragRequested += delegate { if (_config.MinimalMode) BeginDrag(); };
            _cards.SettingsRequested += delegate { OpenSettings(); };

            _saveTimer = new Timer();
            _saveTimer.Interval = 700;
            _saveTimer.Tick += delegate
            {
                _saveTimer.Stop();
                SaveWindowState();
                SaveConfig();
            };

            _deviceChangeTimer = new Timer();
            _deviceChangeTimer.Interval = 1400;
            _deviceChangeTimer.Tick += delegate
            {
                _deviceChangeTimer.Stop();
                if (_monitor != null) _monitor.RequestRefresh(false);
            };

            _monitor = new DeviceMonitor(_config, _demo);
            _monitor.Updated += OnMonitorUpdated;

            TopMost = _config.TopMost;
            Opacity = Math.Max(0.7, Math.Min(1.0, _config.OpacityPercent / 100.0));
            _pinButton.Active = _config.LockPosition;
            _cards.SetDevices(new List<PeripheralDevice>(), _config.Columns, _config.CompactCards);
            ApplyLayoutMode(false);
            ApplyWindowLayer();
            ApplyLockState();
            SetRoundedRegion();
        }

        private Panel CreateResizeGrip()
        {
            Panel grip = new Panel();
            grip.BackColor = Theme.Footer;
            grip.Cursor = Cursors.SizeNWSE;
            grip.Visible = false;
            grip.TabStop = false;
            grip.AccessibleName = "调整窗口大小";
            if (_toolTip != null) _toolTip.SetToolTip(grip, "拖动调整窗口大小");
            grip.Paint += delegate(object sender, PaintEventArgs e)
            {
                using (Pen pen = new Pen(Theme.TextMuted, 1f))
                {
                    int pad = Theme.S(this, 4);
                    for (int i = 0; i < 3; i++)
                    {
                        int offset = Theme.S(this, 4) + i * Theme.S(this, 4);
                        e.Graphics.DrawLine(pen,
                            grip.Width - pad, grip.Height - offset,
                            grip.Width - offset, grip.Height - pad);
                    }
                }
            };
            grip.MouseDown += delegate(object sender, MouseEventArgs e)
            {
                if (e.Button != MouseButtons.Left) return;
                _gripDragging = true;
                _gripStartCursor = Cursor.Position;
                _gripStartSize = Size;
                grip.Capture = true;
            };
            grip.MouseMove += delegate
            {
                if (!_gripDragging) return;
                int width = Math.Max(MinimumSize.Width,
                    _gripStartSize.Width + Cursor.Position.X - _gripStartCursor.X);
                int height = Math.Max(MinimumSize.Height,
                    _gripStartSize.Height + Cursor.Position.Y - _gripStartCursor.Y);
                Bounds = ClampToWorkingArea(new Rectangle(Left, Top, width, height));
            };
            grip.MouseUp += delegate
            {
                if (!_gripDragging) return;
                _gripDragging = false;
                grip.Capture = false;
                SaveWindowState();
                SaveConfig();
            };
            return grip;
        }

        /// <summary>
        /// The screen a rectangle belongs to: biggest overlap first, then the
        /// geometrically nearest screen. Never falls back to the primary screen,
        /// which is what used to drag the window back to the main display.
        /// </summary>
        private static Screen ScreenForRectangle(Rectangle rect)
        {
            Screen best = null;
            long bestArea = 0;
            foreach (Screen screen in Screen.AllScreens)
            {
                Rectangle overlap = Rectangle.Intersect(screen.WorkingArea, rect);
                long area = (long)Math.Max(0, overlap.Width) * Math.Max(0, overlap.Height);
                if (area > bestArea)
                {
                    bestArea = area;
                    best = screen;
                }
            }
            if (best != null) return best;

            Screen nearest = null;
            long bestDistance = long.MaxValue;
            foreach (Screen screen in Screen.AllScreens)
            {
                Rectangle work = screen.WorkingArea;
                long dx = Math.Max(0, Math.Max(work.Left - rect.Right, rect.Left - work.Right));
                long dy = Math.Max(0, Math.Max(work.Top - rect.Bottom, rect.Top - work.Bottom));
                long distance = dx * dx + dy * dy;
                if (distance < bestDistance)
                {
                    bestDistance = distance;
                    nearest = screen;
                }
            }
            return nearest ?? Screen.PrimaryScreen;
        }

        private Rectangle ClampToWorkingArea(Rectangle target)
        {
            Screen screen = ScreenForRectangle(target);
            Rectangle work = screen.WorkingArea;
            int width = Math.Max(Math.Min(target.Width, work.Width), MinimumSize.Width);
            int height = Math.Max(Math.Min(target.Height, work.Height), MinimumSize.Height);
            int x = Math.Max(work.Left, Math.Min(work.Right - width, target.Left));
            int y = Math.Max(work.Top, Math.Min(work.Bottom - height, target.Top));
            return new Rectangle(x, y, width, height);
        }

        private IconButton MakeIconButton(string glyph, string tip)
        {
            IconButton button = new IconButton();
            button.Glyph = glyph;
            button.GlyphSize = 10f;
            button.Size = new Size(Theme.S(this, 30), Theme.S(this, 30));
            button.ToolTipText = tip;
            _toolTip.SetToolTip(button, tip);
            return button;
        }

        private void PlaceInitial()
        {
            // Restore onto the display the window was last seen on. The primary
            // screen is only used when there is no saved position at all.
            Screen target = Screen.PrimaryScreen;
            bool restore = false;
            int x = 0, y = 0;
            if (_config.HasWindowPosition)
            {
                Rectangle saved = new Rectangle(_config.WindowX, _config.WindowY, Width, Height);
                target = ScreenForRectangle(saved);
                x = saved.Left;
                y = saved.Top;
                restore = true;
            }

            Rectangle working = target.WorkingArea;
            if (!restore)
            {
                x = working.Right - Width - Theme.S(this, 24);
                y = working.Top + Theme.S(this, 24);
            }

            if (Width > working.Width) Width = working.Width;
            if (Height > working.Height) Height = working.Height;
            x = Math.Max(working.Left, Math.Min(working.Right - Width, x));
            y = Math.Max(working.Top, Math.Min(working.Bottom - Height, y));
            Location = new Point(x, y);
            _config.WindowX = x;
            _config.WindowY = y;
            _config.WindowWidth = Width;
            _config.WindowHeight = Height;
            _config.HasWindowPosition = true;
        }

        protected override CreateParams CreateParams
        {
            get
            {
                CreateParams cp = base.CreateParams;
                cp.ClassStyle |= 0x00020000; // CS_DROPSHADOW
                return cp;
            }
        }

        protected override void OnShown(EventArgs e)
        {
            base.OnShown(e);
            ApplyWindowLayer();
            _monitor.Start();
            if (_startHidden || _config.StartInTray)
            {
                BeginInvoke((Action)delegate { HideToTray(true); });
            }
        }

        protected override void OnDeactivate(EventArgs e)
        {
            base.OnDeactivate(e);
            if (!_config.TopMost && _config.BottomMost && !_settingsOpen)
                PushToBottom();
        }

        private void OnMonitorUpdated(object sender, DeviceSnapshot snapshot)
        {
            if (snapshot == null || IsDisposed || !IsHandleCreated) return;
            try
            {
                BeginInvoke((Action)delegate
                {
                    if (!IsDisposed) ApplySnapshot(snapshot);
                });
            }
            catch (InvalidOperationException)
            {
            }
        }

        private void ApplySnapshot(DeviceSnapshot snapshot)
        {
            _snapshot = snapshot;
            _busyText = "";
            List<PeripheralDevice> visible = snapshot.Devices
                .Where(d => !d.Hidden)
                .Where(d => d.IsManual || _config.ShowNoBattery || d.Battery.HasValue)
                .Where(d => d.IsManual || _config.ShowOffline || d.Connected)
                .ToList();

            _cards.SetDevices(visible, _config.Columns, _config.CompactCards,
                _config.MinimalMode, _config.MinimalHorizontal);
            if (snapshot.Devices.Count == 0)
                _cards.SetEmptyState("未发现可读取的外设", "连接蓝牙或 2.4G 外设后，点击右下角刷新", true);
            else if (visible.Count == 0)
            {
                bool anyBattery = snapshot.Devices.Any(d => d.Battery.HasValue);
                if (!anyBattery)
                    _cards.SetEmptyState("暂未读取到电量", "设备已连接，但还没有上报电量；可稍后刷新", true);
                else
                    _cards.SetEmptyState("设备已隐藏", "在设置中勾选需要显示的设备，或打开“显示离线设备”", true);
            }
            else
                _cards.SetEmptyState("", "", false);

            if (_config.MinimalMode) ResizeMinimal(visible.Count);
            UpdateTrayText(visible);
            NotifyLowBattery(snapshot);
            _footer.Invalidate();
        }

        private void UpdateTrayText(List<PeripheralDevice> visible)
        {
            int count = visible == null ? 0 : visible.Count;
            string text = _demo ? "Pulse · 演示模式" : (count == 0 ? "Pulse · 无设备" : "Pulse · " + count + " 个设备");
            if (text.Length > 60) text = text.Substring(0, 60);
            try { _tray.Text = text; }
            catch { }
        }

        private void NotifyLowBattery(DeviceSnapshot snapshot)
        {
            // 低电量不再弹气泡，改为在顶栏/折叠后的标题行显示文字。
            _header.Invalidate();
        }

        private string LowBatteryText()
        {
            if (!_config.NotifyLowBattery || _demo || _snapshot == null) return "";
            List<PeripheralDevice> low = _snapshot.Devices
                .Where(d => d.Connected && d.Battery.HasValue
                    && d.Battery.Value <= _config.LowBatteryThreshold
                    && d.State != BatteryState.Charging && d.State != BatteryState.Full)
                .OrderBy(d => d.Battery.Value)
                .ToList();
            if (low.Count == 0) return "";
            PeripheralDevice first = low[0];
            string text = "低电量 " + first.DisplayName + " " + first.Battery.Value + "%";
            if (low.Count > 1) text += " 等 " + low.Count + " 个";
            return text;
        }

        private ContextMenuStrip BuildTrayMenu()
        {
            ContextMenuStrip menu = CreateMenu();

            ToolStripMenuItem show = new ToolStripMenuItem("显示主窗口");
            show.Click += delegate { ToggleWindowVisible(); };
            menu.Items.Add(show);

            ToolStripMenuItem refresh = new ToolStripMenuItem("立即刷新");
            refresh.Click += delegate { RefreshNow(); ShowFromTray(); };
            menu.Items.Add(refresh);

            menu.Items.Add(new ToolStripSeparator());

            ToolStripMenuItem layer = BuildLayerMenu();
            menu.Items.Add(layer);

            ToolStripMenuItem lockPosition = new ToolStripMenuItem("锁定窗口位置");
            lockPosition.Click += delegate { ToggleLockPosition(); };
            menu.Items.Add(lockPosition);

            ToolStripMenuItem collapse = new ToolStripMenuItem("折叠到标题栏");
            collapse.Click += delegate { ToggleCollapse(); };
            menu.Items.Add(collapse);

            ToolStripMenuItem settings = new ToolStripMenuItem("设置…");
            settings.Click += delegate { ShowFromTray(); OpenSettings(); };
            menu.Items.Add(settings);

            menu.Items.Add(new ToolStripSeparator());

            ToolStripMenuItem exit = new ToolStripMenuItem("退出 Pulse");
            exit.ForeColor = Theme.Danger;
            exit.Click += delegate { ExitApp(); };
            menu.Items.Add(exit);

            foreach (ToolStripItem item in menu.Items)
                if (item != layer && item != exit) item.ForeColor = Theme.TextPrimary;
            layer.ForeColor = Theme.TextPrimary;

            ToolStripMenuItem top = (ToolStripMenuItem)layer.DropDownItems[0];
            ToolStripMenuItem bottom = (ToolStripMenuItem)layer.DropDownItems[1];
            menu.Opening += delegate
            {
                show.Text = Visible ? "隐藏主窗口" : "显示主窗口";
                top.Checked = _config.TopMost;
                bottom.Checked = _config.BottomMost;
                lockPosition.Checked = _config.LockPosition;
                collapse.Text = _collapsed ? "展开窗口" : "折叠到标题栏";
                collapse.Enabled = !_config.MinimalMode;
            };
            return menu;
        }

        private ContextMenuStrip BuildWindowMenu()
        {
            ContextMenuStrip menu = CreateMenu();
            ToolStripMenuItem collapse = new ToolStripMenuItem("折叠到标题栏");
            collapse.Click += delegate { ToggleCollapse(); };
            menu.Items.Add(collapse);

            ToolStripMenuItem layer = BuildLayerMenu();
            menu.Items.Add(layer);

            ToolStripMenuItem lockPosition = new ToolStripMenuItem("锁定窗口位置");
            lockPosition.Click += delegate { ToggleLockPosition(); };
            menu.Items.Add(lockPosition);

            menu.Items.Add(new ToolStripSeparator());

            ToolStripMenuItem settings = new ToolStripMenuItem("设置…");
            settings.Click += delegate { OpenSettings(); };
            menu.Items.Add(settings);

            ToolStripMenuItem exit = new ToolStripMenuItem("退出 Pulse");
            exit.ForeColor = Theme.Danger;
            exit.Click += delegate { ExitApp(); };
            menu.Items.Add(exit);

            ToolStripMenuItem top = (ToolStripMenuItem)layer.DropDownItems[0];
            ToolStripMenuItem bottom = (ToolStripMenuItem)layer.DropDownItems[1];
            menu.Opening += delegate
            {
                collapse.Text = _collapsed ? "展开窗口" : "折叠到标题栏";
                collapse.Enabled = !_config.MinimalMode;
                top.Checked = _config.TopMost;
                bottom.Checked = _config.BottomMost;
                lockPosition.Checked = _config.LockPosition;
            };
            return menu;
        }

        private ContextMenuStrip CreateMenu()
        {
            ContextMenuStrip menu = new ContextMenuStrip();
            menu.ShowImageMargin = false;
            menu.Font = Theme.Font(9f, FontStyle.Regular);
            menu.BackColor = Theme.Card;
            menu.ForeColor = Theme.TextPrimary;
            menu.Renderer = new ToolStripProfessionalRenderer(new DarkColorTable());
            menu.Padding = new Padding(4);
            return menu;
        }

        private ToolStripMenuItem BuildLayerMenu()
        {
            ToolStripMenuItem layer = new ToolStripMenuItem("窗口层级");
            ToolStripMenuItem top = new ToolStripMenuItem("最顶层");
            top.Click += delegate { SetWindowLayer(true, false); };
            ToolStripMenuItem bottom = new ToolStripMenuItem("最底层（失焦后沉底）");
            bottom.Click += delegate { SetWindowLayer(false, true); };
            layer.DropDownItems.Add(top);
            layer.DropDownItems.Add(bottom);
            return layer;
        }

        private void PaintHeader(object sender, PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            int scale = Theme.S(this, 18);
            Rectangle logo = new Rectangle(Theme.S(this, 16), (HeaderHeight - scale) / 2, scale, scale);
            Theme.FillRounded(g, logo, Theme.SF(this, 5), Theme.AccentSoft);
            using (Pen pen = new Pen(Theme.Accent, 1.4f))
            {
                Rectangle battery = new Rectangle(
                    logo.X + Theme.S(this, 4), logo.Y + Theme.S(this, 6),
                    Theme.S(this, 9), Theme.S(this, 6));
                g.DrawRectangle(pen, battery);
                g.DrawLine(pen, battery.Right + 1, battery.Y + 2, battery.Right + 1, battery.Bottom - 2);
                using (SolidBrush brush = new SolidBrush(Theme.Accent))
                    g.FillRectangle(brush, battery.X + 2, battery.Y + 2, Theme.S(this, 4), Theme.S(this, 3));
            }

            int textX = logo.Right + Theme.S(this, 11);
            int textWidth = Math.Max(40, Width - textX - Theme.S(this, 108));
            string low = LowBatteryText();
            if (_collapsed)
            {
                int titleWidth = Theme.S(this, 52);
                Theme.DrawText(g, "PULSE", Theme.Font(11f, FontStyle.Bold), Theme.TextPrimary,
                    new Rectangle(textX, 0, titleWidth, HeaderHeight),
                    TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix);
                string status = !string.IsNullOrEmpty(low)
                    ? low
                    : (_demo ? "DEMO" : "外设电量");
                Color statusColor = !string.IsNullOrEmpty(low)
                    ? Theme.Warning
                    : (_demo ? Theme.Demo : Theme.TextMuted);
                int statusX = textX + titleWidth + Theme.S(this, 8);
                int statusWidth = Math.Max(20, Width - statusX - Theme.S(this, 108));
                Theme.DrawText(g, status, Theme.Font(8f, FontStyle.Regular), statusColor,
                    new Rectangle(statusX, 0, statusWidth, HeaderHeight),
                    TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine
                    | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
            }
            else
            {
                Theme.DrawText(g, "PULSE", Theme.Font(11f, FontStyle.Bold), Theme.TextPrimary,
                    new Rectangle(textX, Theme.S(this, 7), textWidth, Theme.S(this, 22)),
                    TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix);
                string sub = !string.IsNullOrEmpty(low)
                    ? low
                    : (_demo ? "外设电量 · DEMO" : "外设电量");
                Theme.DrawText(g, sub, Theme.Font(8f, FontStyle.Regular),
                    !string.IsNullOrEmpty(low) ? Theme.Warning : (_demo ? Theme.Demo : Theme.TextMuted),
                    new Rectangle(textX, Theme.S(this, 27), textWidth, Theme.S(this, 16)),
                    TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine
                    | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
            }

            using (Pen pen = new Pen(Theme.BorderSoft))
                g.DrawLine(pen, 0, HeaderHeight - 1, Width, HeaderHeight - 1);
        }

        private void PaintFooter(object sender, PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            using (Pen pen = new Pen(Theme.BorderSoft))
                g.DrawLine(pen, 0, 0, Width, 0);

            string text;
            Color color;
            if (!string.IsNullOrEmpty(_busyText))
            {
                text = _busyText;
                color = Theme.TextSecondary;
            }
            else if (_snapshot == null)
            {
                text = "正在扫描…";
                color = Theme.TextMuted;
            }
            else if (!string.IsNullOrEmpty(_snapshot.Error))
            {
                text = "部分设备读取失败 · " + Theme.RelativeTime(_snapshot.ScannedUtc);
                color = Theme.Warning;
            }
            else
            {
                int count = _snapshot == null ? 0 : _snapshot.Devices.Count(d => !d.Hidden
                    && (d.IsManual || _config.ShowNoBattery || d.Battery.HasValue)
                    && (d.IsManual || _config.ShowOffline || d.Connected));
                text = _demo
                    ? "演示模式 · " + count + " 个设备"
                    : count + " 个设备 · 更新于 " + Theme.RelativeTime(_snapshot.ScannedUtc);
                color = Theme.TextMuted;
            }

            int dotSize = Theme.S(this, 5);
            using (SolidBrush dotBrush = new SolidBrush(color))
                g.FillEllipse(dotBrush, Theme.S(this, 16), (FooterHeight - dotSize) / 2, dotSize, dotSize);
            int textX = Theme.S(this, 27);
            int maxWidth = Math.Max(20, Width - textX - Theme.S(this, 84));            Theme.DrawText(g, text, Theme.Font(8f, FontStyle.Regular), color,
                new Rectangle(textX, 0, maxWidth, FooterHeight),
                TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine
                | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
        }

        private void LayoutChrome()
        {
            if (_header == null || _cards == null || _footer == null) return;
            if (_config.MinimalMode)
            {
                _header.Visible = false;
                _footer.Visible = false;
                _cards.Visible = true;
                if (_resizeGrip != null) _resizeGrip.Visible = false;
                _cards.SetBounds(0, 0, ClientSize.Width, ClientSize.Height);
                return;
            }
            _header.Visible = true;
            _header.SetBounds(0, 0, ClientSize.Width, HeaderHeight);

            int top = (HeaderHeight - _closeButton.Height) / 2;
            _closeButton.Location = new Point(ClientSize.Width - Theme.S(this, 40), top);
            _minButton.Location = new Point(_closeButton.Left - Theme.S(this, 30), top);
            _pinButton.Location = new Point(_minButton.Left - Theme.S(this, 30), top);

            if (_collapsed)
            {
                _footer.Visible = false;
                _cards.Visible = false;
                if (_resizeGrip != null) _resizeGrip.Visible = false;
                return;
            }

            _footer.Visible = true;
            _cards.Visible = true;
            _footer.SetBounds(0, ClientSize.Height - FooterHeight, ClientSize.Width, FooterHeight);
            _cards.SetBounds(0, HeaderHeight, ClientSize.Width, Math.Max(0, ClientSize.Height - HeaderHeight - FooterHeight));

            int footerTop = (FooterHeight - _refreshButton.Height) / 2;
            _settingsButton.Location = new Point(ClientSize.Width - Theme.S(this, 56), footerTop);
            _refreshButton.Location = new Point(_settingsButton.Left - Theme.S(this, 30), footerTop);

            if (_resizeGrip != null)
            {
                int grip = Theme.S(this, 16);
                _resizeGrip.SetBounds(ClientSize.Width - grip, ClientSize.Height - grip, grip, grip);
                _resizeGrip.Visible = true;
                _resizeGrip.BringToFront();
            }
        }

        private int HeaderHeight { get { return Theme.S(this, 48); } }
        private int FooterHeight { get { return Theme.S(this, 36); } }

        private void ToggleLockPosition()
        {
            _config.LockPosition = !_config.LockPosition;
            ApplyLockState();
            SaveConfig();
        }

        private void SetWindowLayer(bool topMost, bool bottomMost)
        {
            _config.TopMost = topMost;
            _config.BottomMost = bottomMost && !topMost;
            ApplyWindowLayer();
            SaveConfig();
        }

        private void ApplyWindowLayer()
        {
            TopMost = _config.TopMost;
        }

        private void ApplyLockState()
        {
            _pinButton.Active = _config.LockPosition;
            string tip = _config.LockPosition ? "解锁窗口位置" : "锁定窗口位置";
            _pinButton.ToolTipText = tip;
            if (_toolTip != null) _toolTip.SetToolTip(_pinButton, tip);
        }

        private void PushToBottom()
        {
            try
            {
                NativeMethods.SetWindowPos(Handle, new IntPtr(HWND_BOTTOM), 0, 0, 0, 0,
                    SWP_NOMOVE | SWP_NOSIZE | SWP_NOACTIVATE);
            }
            catch
            {
            }
        }

        private void ToggleCollapse()
        {
            if (_config.MinimalMode) return;
            if (!_collapsed)
            {
                _expandedBounds = Bounds;
                _collapsed = true;
                _minButton.Glyph = "\uE70E";
                _minButton.ToolTipText = "展开窗口";
                _toolTip.SetToolTip(_minButton, "展开窗口");
                MinimumSize = new Size(Theme.S(this, 220), HeaderHeight);
                _adjustingCollapse = true;
                Height = HeaderHeight;
                _adjustingCollapse = false;
            }
            else
            {
                _collapsed = false;
                _minButton.Glyph = "\uE921";
                _minButton.ToolTipText = "折叠到标题栏";
                _toolTip.SetToolTip(_minButton, "折叠到标题栏");
                MinimumSize = _normalMinimumSize;
                _adjustingCollapse = true;
                if (_expandedBounds.Width > 0 && _expandedBounds.Height > 0)
                    Bounds = _expandedBounds;
                _adjustingCollapse = false;
            }
            LayoutChrome();
            SetRoundedRegion();
            _header.Invalidate();
            _cards.Invalidate();
        }

        private void ToggleWindowVisible()
        {
            if (Visible) HideToTray(false);
            else ShowFromTray();
        }

        private void HideToTray(bool firstTime)
        {
            if (!Visible) return;
            Hide();
            ShowInTaskbar = false;
            if ((firstTime || !_trayHintShown) && _tray != null)
            {
                _trayHintShown = true;
                try
                {
                    _tray.ShowBalloonTip(3500, "Pulse 仍在运行",
                        "窗口已隐藏到托盘，双击托盘图标可重新打开", ToolTipIcon.Info);
                }
                catch { }
            }
        }

        private void ShowFromTray()
        {
            if (!Visible) Show();
            ShowInTaskbar = true;
            WindowState = FormWindowState.Normal;
            ApplyWindowLayer();
            Activate();
            NativeMethods.SetForegroundWindow(Handle);
        }

        private void RefreshNow()
        {
            if (_monitor == null) return;
            _busyText = "正在刷新…";
            _footer.Invalidate();
            _monitor.RequestRefresh(true);
        }

        private void OpenSettings()
        {
            if (_settingsOpen) return;
            _settingsOpen = true;
            try
            {
                List<PeripheralDevice> devices = _snapshot == null
                    ? new List<PeripheralDevice>()
                    : _snapshot.Devices;
                bool wasMinimal = _config.MinimalMode;
                if (!wasMinimal && !_collapsed) _normalBounds = Bounds;
                TopMost = false;
                try
                {
                    using (SettingsForm dialog = new SettingsForm(_config.Clone(), devices))
                    {
                        if (dialog.ShowDialog(this) == DialogResult.OK && dialog.ResultConfig != null)
                        {
                            string pendingUpdate = dialog.PendingUpdateFile;
                            string pendingSha = dialog.PendingUpdateSha256;
                            _config = dialog.ResultConfig;
                            _config.Normalize();
                            bool nowMinimal = _config.MinimalMode;
                            Opacity = Math.Max(0.7, Math.Min(1.0, _config.OpacityPercent / 100.0));
                            ApplyLayoutMode(wasMinimal && !nowMinimal);
                            SaveConfig();
                            _monitor.UpdateConfig(_config);
                            if (_snapshot != null) ApplySnapshot(_snapshot);
                            _monitor.RequestRefresh(true);

                            if (!string.IsNullOrEmpty(pendingUpdate))
                            {
                                try
                                {
                                    UpdateService.LaunchUpdater(pendingUpdate, pendingSha);
                                    _allowExit = true;
                                    Close();
                                    return;
                                }
                                catch (Exception ex)
                                {
                                    Logger.Error("启动 OTA updater 失败", ex);
                                    MessageBox.Show(this, "更新已下载但无法启动升级程序：" + ex.Message,
                                        "OTA", MessageBoxButtons.OK, MessageBoxIcon.Error);
                                }
                            }
                        }
                    }
                }
                finally
                {
                    ApplyWindowLayer();
                    ApplyLockState();
                    Activate();
                }
            }
            catch (Exception ex)
            {
                Logger.Error("打开设置失败", ex);
                MessageBox.Show(this, "设置窗口打开失败：" + ex.Message, "Pulse", MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
            finally
            {
                _settingsOpen = false;
            }
        }

        private void DragWindow(object sender, MouseEventArgs e)
        {
            if (e.Button != MouseButtons.Left || _config.LockPosition) return;
            BeginDrag();
        }

        private void BeginDrag()
        {
            if (_config.LockPosition) return;
            NativeMethods.ReleaseCapture();
            NativeMethods.SendMessage(Handle, 0x00A1, new IntPtr(HTCAPTION), IntPtr.Zero);
        }

        private void ApplyLayoutMode(bool restoreNormalBounds)
        {
            bool minimal = _config.MinimalMode;
            if (minimal && _collapsed) _collapsed = false;
            _header.Visible = !minimal;
            _footer.Visible = !minimal && !_collapsed;
            MinimumSize = minimal
                ? new Size(Theme.S(this, 120), Theme.S(this, 36))
                : (_collapsed ? new Size(Theme.S(this, 220), HeaderHeight) : _normalMinimumSize);
            _cards.SetContextMenu(_windowMenu);

            if (minimal)
            {
                _minButton.Glyph = "\uE921";
                _minButton.ToolTipText = "折叠到标题栏";
                _cards.SetBounds(0, 0, ClientSize.Width, ClientSize.Height);
                ResizeMinimal(VisibleDeviceCount());
            }
            else if (_collapsed)
            {
                if (Height != HeaderHeight)
                {
                    _adjustingCollapse = true;
                    Height = HeaderHeight;
                    _adjustingCollapse = false;
                }
                LayoutChrome();
            }
            else
            {
                if (restoreNormalBounds && _normalBounds.Width > 0)
                    Bounds = ClampToWorkingArea(_normalBounds);
                LayoutChrome();
            }
            SetRoundedRegion();
        }

        private void ResizeMinimal(int count)
        {
            if (!_config.MinimalMode) return;
            int pad = Theme.S(this, 7);
            int gap = Theme.S(this, 6);
            int rowHeight = Theme.S(this, 30);
            int width;
            int height;
            if (_config.MinimalHorizontal)
            {
                width = pad * 2 + Math.Max(1, count) * Theme.S(this, 140)
                    + Math.Max(0, count - 1) * gap;
                height = Theme.S(this, 44);
            }
            else
            {
                width = Theme.S(this, 190);
                height = pad * 2 + Math.Max(1, count) * rowHeight
                    + Math.Max(0, count - 1) * gap;
            }
            width = Math.Max(Theme.S(this, 150), width);
            height = Math.Max(Theme.S(this, 36), height);
            Rectangle work = ScreenForRectangle(
                new Rectangle(Left, Top, width, height)).WorkingArea;
            width = Math.Min(width, work.Width - Theme.S(this, 8));
            height = Math.Min(height, work.Height - Theme.S(this, 8));
            int x = Math.Max(work.Left, Math.Min(work.Right - width, Left));
            int y = Math.Max(work.Top, Math.Min(work.Bottom - height, Top));
            Bounds = new Rectangle(x, y, width, height);
            _cards.SetBounds(0, 0, ClientSize.Width, ClientSize.Height);
            SetRoundedRegion();
        }

        private int VisibleDeviceCount()
        {
            if (_snapshot == null) return 0;
            return _snapshot.Devices.Count(d => !d.Hidden
                && (d.IsManual || _config.ShowNoBattery || d.Battery.HasValue)
                && (d.IsManual || _config.ShowOffline || d.Connected));
        }

        private void SetMinimal(bool enabled)
        {
            if (_config.MinimalMode == enabled) return;
            if (!_config.MinimalMode && !_collapsed) _normalBounds = Bounds;
            _config.MinimalMode = enabled;
            ApplyLayoutMode(!enabled);
            SaveConfig();
            if (_snapshot != null) ApplySnapshot(_snapshot);
        }

        protected override void OnResize(EventArgs e)
        {
            base.OnResize(e);
            if (!_adjustingCollapse && _collapsed && !_config.MinimalMode && Height != HeaderHeight)
            {
                _adjustingCollapse = true;
                Height = HeaderHeight;
                _adjustingCollapse = false;
            }
            LayoutChrome();
            SetRoundedRegion();
            TrackNormalBounds();
            ScheduleSave();
        }

        protected override void OnMove(EventArgs e)
        {
            base.OnMove(e);
            if (!_clampingBounds && IsHandleCreated)
            {
                Rectangle clamped = ClampToWorkingArea(Bounds);
                if (clamped != Bounds)
                {
                    _clampingBounds = true;
                    Bounds = clamped;
                    _clampingBounds = false;
                }
            }
            if (_collapsed && _expandedBounds.Width > 0)
            {
                _expandedBounds.X = Left;
                _expandedBounds.Y = Top;
            }
            TrackNormalBounds();
            ScheduleSave();
        }

        /// <summary>
        /// Keep the normal-window rectangle in sync with reality so restoring it
        /// (leaving minimal mode, closing settings) never snaps to a stale place.
        /// </summary>
        private void TrackNormalBounds()
        {
            if (_config.MinimalMode || _collapsed) return;
            if (WindowState != FormWindowState.Normal) return;
            if (Width <= 0 || Height <= 0) return;
            _normalBounds = Bounds;
        }

        /// <summary>
        /// After a display change, pull the window back only if it is no longer
        /// on any screen. A window that is still visible stays exactly where it is.
        /// </summary>
        private void ReattachToVisibleScreen()
        {
            if (_disposed || !IsHandleCreated || !Visible) return;
            try
            {
                Rectangle rect = Bounds;
                bool onScreen = Screen.AllScreens.Any(s => s.WorkingArea.IntersectsWith(rect));
                if (onScreen) return;
                _clampingBounds = true;
                Bounds = ClampToWorkingArea(rect);
                _clampingBounds = false;
                if (_collapsed && _expandedBounds.Width > 0)
                {
                    _expandedBounds.X = Left;
                    _expandedBounds.Y = Top;
                }
                LayoutChrome();
                SetRoundedRegion();
                ScheduleSave();
            }
            catch (Exception ex)
            {
                Logger.Warn("显示器变化后校正窗口失败: " + ex.Message);
            }
        }

        private void ScheduleSave()
        {
            if (_saveTimer == null || WindowState != FormWindowState.Normal || !Visible) return;
            _saveTimer.Stop();
            _saveTimer.Start();
        }

        private void SaveWindowState()
        {
            if (WindowState != FormWindowState.Normal || !Visible) return;
            // Minimal and folded modes show a different size, but their position
            // must still be remembered, otherwise the next start falls back to
            // the primary screen.
            int x = Left, y = Top, w, h;
            if (_collapsed)
            {
                w = _expandedBounds.Width > 0 ? _expandedBounds.Width : _normalBounds.Width;
                h = _expandedBounds.Height > 0 ? _expandedBounds.Height : _normalBounds.Height;
            }
            else if (_config.MinimalMode)
            {
                w = _normalBounds.Width > 0 ? _normalBounds.Width : Width;
                h = _normalBounds.Height > 0 ? _normalBounds.Height : Height;
            }
            else
            {
                w = Width;
                h = Height;
            }
            if (w <= 0 || h <= 0) return;
            _config.WindowX = x;
            _config.WindowY = y;
            _config.WindowWidth = w;
            _config.WindowHeight = h;
            _config.HasWindowPosition = true;
        }

        private void SaveConfig()
        {
            try { _config.Save(AppPaths.ConfigPath); }
            catch (Exception ex) { Logger.Warn("配置保存失败: " + ex.Message); }
        }

        private void SetRoundedRegion()
        {
            if (WindowState == FormWindowState.Minimized || Width <= 0 || Height <= 0) return;
            try
            {
                using (GraphicsPath path = Theme.RoundedRect(
                    new RectangleF(0, 0, Width, Height), Theme.SF(this, _config.MinimalMode ? 8 : 12)))
                {
                    Region old = Region;
                    Region = new Region(path);
                    if (old != null) old.Dispose();
                }
            }
            catch
            {
            }
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct RECT
        {
            public int Left;
            public int Top;
            public int Right;
            public int Bottom;
        }

        protected override void WndProc(ref Message m)
        {
            if (m.Msg == WM_MOVING || m.Msg == WM_SIZING)
            {
                RECT proposed = (RECT)Marshal.PtrToStructure(m.LParam, typeof(RECT));
                Rectangle target = Rectangle.FromLTRB(proposed.Left, proposed.Top, proposed.Right, proposed.Bottom);
                Rectangle clamped = ClampToWorkingArea(target);
                if (clamped != target)
                {
                    proposed.Left = clamped.Left;
                    proposed.Top = clamped.Top;
                    proposed.Right = clamped.Right;
                    proposed.Bottom = clamped.Bottom;
                    Marshal.StructureToPtr(proposed, m.LParam, false);
                }
                m.Result = new IntPtr(1);
                return;
            }

            if (m.Msg == WM_NCHITTEST)
            {
                base.WndProc(ref m);
                if ((int)m.Result == HTCLIENT)
                {
                    Point p = PointToClient(Cursor.Position);
                    int b = Theme.S(this, 6);
                    bool left = p.X <= b;
                    bool right = p.X >= ClientSize.Width - b;
                    bool top = p.Y <= b;
                    bool bottom = p.Y >= ClientSize.Height - b;
                    if (top && left) m.Result = new IntPtr(HTTOPLEFT);
                    else if (top && right) m.Result = new IntPtr(HTTOPRIGHT);
                    else if (bottom && left) m.Result = new IntPtr(HTBOTTOMLEFT);
                    else if (bottom && right) m.Result = new IntPtr(HTBOTTOMRIGHT);
                    else if (left) m.Result = new IntPtr(HTLEFT);
                    else if (right) m.Result = new IntPtr(HTRIGHT);
                    else if (top) m.Result = new IntPtr(HTTOP);
                    else if (bottom) m.Result = new IntPtr(HTBOTTOM);
                    if (_config.LockPosition)
                    {
                        int hit = (int)m.Result;
                        if (hit != HTBOTTOMRIGHT && hit != HTRIGHT && hit != HTBOTTOM)
                            m.Result = new IntPtr(HTCLIENT);
                    }
                }
                return;
            }

            if (m.Msg == WM_DISPLAYCHANGE)
            {
                // A monitor was added/removed/rescaled. Only step in when the
                // window would otherwise be stranded off-screen; an ordinary
                // position must never move on its own.
                BeginInvoke((Action)ReattachToVisibleScreen);
            }
            else if (m.Msg == WM_DEVICECHANGE)
            {
                if (_deviceChangeTimer != null)
                {
                    _deviceChangeTimer.Stop();
                    _deviceChangeTimer.Start();
                }
            }
            else if (m.Msg == WM_POWERBROADCAST && m.WParam.ToInt32() == 0x0012) // resume
            {
                if (_monitor != null) _monitor.RequestRefresh(false);
            }
            else if (_showMessage != 0 && m.Msg == _showMessage)
            {
                ShowFromTray();
                return;
            }

            base.WndProc(ref m);
        }

        protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
        {
            if (keyData == (Keys.Control | Keys.R))
            {
                RefreshNow();
                return true;
            }
            if (keyData == (Keys.Control | Keys.Oemcomma))
            {
                OpenSettings();
                return true;
            }
            if (keyData == (Keys.Control | Keys.Shift | Keys.T))
            {
                ToggleLockPosition();
                return true;
            }
            return base.ProcessCmdKey(ref msg, keyData);
        }

        private void ExitApp()
        {
            _allowExit = true;
            Close();
        }

        protected override void OnFormClosing(FormClosingEventArgs e)
        {
            if (!_allowExit && e.CloseReason == CloseReason.UserClosing && _config.CloseToTray)
            {
                e.Cancel = true;
                HideToTray(false);
                return;
            }

            _allowExit = true;
            try { _saveTimer.Stop(); } catch { }
            SaveWindowState();
            SaveConfig();
            try { _monitor.Dispose(); } catch { }
            if (_tray != null) _tray.Visible = false;
            base.OnFormClosing(e);
        }

        protected override void OnFormClosed(FormClosedEventArgs e)
        {
            if (_tray != null)
            {
                _tray.Visible = false;
                _tray.Dispose();
            }
            if (_trayMenu != null) _trayMenu.Dispose();
            if (_toolTip != null) _toolTip.Dispose();
            if (_saveTimer != null) _saveTimer.Dispose();
            if (_deviceChangeTimer != null) _deviceChangeTimer.Dispose();
            base.OnFormClosed(e);
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing && !_disposed)
            {
                _disposed = true;
                if (_monitor != null) _monitor.Dispose();
            }
            base.Dispose(disposing);
        }

        private sealed class DarkColorTable : ProfessionalColorTable
        {
            public override Color ToolStripDropDownBackground { get { return Theme.Card; } }
            public override Color ImageMarginGradientBegin { get { return Theme.Card; } }
            public override Color ImageMarginGradientMiddle { get { return Theme.Card; } }
            public override Color ImageMarginGradientEnd { get { return Theme.Card; } }
            public override Color MenuItemSelected { get { return Color.FromArgb(44, 54, 66); } }
            public override Color MenuItemBorder { get { return Color.FromArgb(55, 69, 83); } }
            public override Color MenuBorder { get { return Theme.Border; } }
            public override Color SeparatorDark { get { return Theme.BorderSoft; } }
            public override Color SeparatorLight { get { return Theme.BorderSoft; } }
        }
    }
}
