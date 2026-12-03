using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Forms;
using PulseBattery.Core;

namespace PulseBattery.UI
{
    internal sealed class SettingsForm : Form
    {
        private sealed class ComboItem
        {
            public string Text;
            public int Value;
            public ComboItem(string text, int value) { Text = text; Value = value; }
            public override string ToString() { return Text; }
        }

        private sealed class DeviceRow
        {
            public string Key;
            public string Name;
            public string Detail;
            public bool Visible;
            public int Order;
            public Panel Host;
            public Label NameLabel;
            public CheckBox Check;
        }

        private readonly AppConfig _source;
        private readonly List<PeripheralDevice> _devices;
        private readonly List<DeviceRow> _rows = new List<DeviceRow>();
        private List<ManualDeviceConfig> _manualDevices;
        private Label _manualCount;
        private readonly Panel _content;
        private readonly Panel _deviceHost;
        private readonly ComboBox _columns;
        private readonly ComboBox _density;
        private readonly ComboBox _opacity;
        private readonly ComboBox _refresh;
        private readonly ComboBox _threshold;
        private readonly ComboBox _layer;
        private readonly CheckBox _lockPosition;
        private readonly CheckBox _showOffline;
        private readonly CheckBox _showNoBattery;
        private readonly CheckBox _minimal;
        private readonly ComboBox _minimalOrientation;
        private readonly CheckBox _startup;
        private readonly CheckBox _closeToTray;
        private readonly CheckBox _startInTray;
        private readonly CheckBox _notify;
        private readonly TextBox _updateUrl;
        private Button _checkUpdateButton;
        private Label _updateStatus;
        private bool _checkingUpdate;
        private int _y;

        public AppConfig ResultConfig { get; private set; }
        public string PendingUpdateFile { get; private set; }
        public string PendingUpdateSha256 { get; private set; }

        public SettingsForm(AppConfig config, List<PeripheralDevice> devices)
        {
            _source = config;
            _devices = devices ?? new List<PeripheralDevice>();
            _manualDevices = config.ManualDevices == null
                ? new List<ManualDeviceConfig>()
                : config.ManualDevices.Select(CloneManual).ToList();

            SetStyle(ControlStyles.OptimizedDoubleBuffer | ControlStyles.AllPaintingInWmPaint
                | ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
            AutoScaleMode = AutoScaleMode.None;
            FormBorderStyle = FormBorderStyle.None;
            ShowInTaskbar = false;
            StartPosition = FormStartPosition.CenterParent;
            BackColor = Theme.Bg;
            ForeColor = Theme.TextPrimary;
            Font = Theme.Font(9f, FontStyle.Regular);
            KeyPreview = true;
            Text = "Pulse 设置";
            CreateControl();
            IntPtr forceHandle = Handle;
            ClientSize = new Size(Theme.S(this, 520), Theme.S(this, 650));
            int maxHeight = Screen.PrimaryScreen.WorkingArea.Height - Theme.S(this, 48);
            if (Height > maxHeight) Height = maxHeight;
            MinimumSize = new Size(Theme.S(this, 460), Theme.S(this, 460));

            int headerH = Theme.S(this, 64);
            int footerH = Theme.S(this, 64);
            _content = new Panel();
            _content.Location = new Point(0, headerH);
            _content.Size = new Size(ClientSize.Width, ClientSize.Height - headerH - footerH);
            _content.BackColor = Theme.Bg;
            _content.AutoScroll = true;
            _content.Padding = new Padding(0);
            Controls.Add(_content);

            _deviceHost = new Panel();
            _deviceHost.BackColor = Theme.Bg;
            _deviceHost.AutoScroll = true;
            _deviceHost.BorderStyle = BorderStyle.None;

            _columns = MakeCombo();
            AddCombo(_columns, "1 列", 1);
            AddCombo(_columns, "2 列", 2);
            AddCombo(_columns, "3 列", 3);
            SelectCombo(_columns, config.Columns);

            _density = MakeCombo();
            AddCombo(_density, "标准", 0);
            AddCombo(_density, "紧凑", 1);
            SelectCombo(_density, config.CompactCards ? 1 : 0);

            _opacity = MakeCombo();
            AddCombo(_opacity, "100%", 100);
            AddCombo(_opacity, "98%", 98);
            AddCombo(_opacity, "95%", 95);
            AddCombo(_opacity, "90%", 90);
            AddCombo(_opacity, "85%", 85);
            AddCombo(_opacity, "80%", 80);
            AddCombo(_opacity, "75%", 75);
            SelectCombo(_opacity, config.OpacityPercent);

            _refresh = MakeCombo();
            AddCombo(_refresh, "30 秒", 30);
            AddCombo(_refresh, "60 秒（推荐）", 60);
            AddCombo(_refresh, "2 分钟", 120);
            AddCombo(_refresh, "5 分钟", 300);
            SelectCombo(_refresh, config.RefreshSeconds);

            _threshold = MakeCombo();
            AddCombo(_threshold, "10%", 10);
            AddCombo(_threshold, "15%", 15);
            AddCombo(_threshold, "20%", 20);
            AddCombo(_threshold, "25%", 25);
            AddCombo(_threshold, "30%", 30);
            SelectCombo(_threshold, config.LowBatteryThreshold);

            _layer = MakeCombo();
            AddCombo(_layer, "最顶层", 0);
            AddCombo(_layer, "最底层（失焦后沉底）", 1);
            SelectCombo(_layer, config.BottomMost ? 1 : 0);
            _lockPosition = MakeCheck("锁定窗口位置（右上角图钉）", config.LockPosition);

            _showOffline = MakeCheck("显示离线设备上次记录", config.ShowOffline);
            _showNoBattery = MakeCheck("显示读不到电量的设备", config.ShowNoBattery);
            _minimal = MakeCheck("极简模式（只显示名称和电量）", config.MinimalMode);

            _minimalOrientation = MakeCombo();
            AddCombo(_minimalOrientation, "横排", 0);
            AddCombo(_minimalOrientation, "竖排", 1);
            SelectCombo(_minimalOrientation, config.MinimalHorizontal ? 0 : 1);
            _startup = MakeCheck("开机自动启动", config.StartWithWindows);
            _closeToTray = MakeCheck("关闭按钮最小化到托盘（不退出）", config.CloseToTray);
            _startInTray = MakeCheck("启动时隐藏到托盘", config.StartInTray);
            _notify = MakeCheck("低电量时在顶栏显示文字提示", config.NotifyLowBattery);

            _updateUrl = new TextBox();
            _updateUrl.BorderStyle = BorderStyle.FixedSingle;
            _updateUrl.BackColor = Theme.Card;
            _updateUrl.ForeColor = Theme.TextMuted;
            _updateUrl.Text = AppInfo.UpdateManifestUrl;
            _updateUrl.ReadOnly = true;
            _updateUrl.TabStop = false;

            BuildHeader(headerH);
            BuildFooter(footerH);
            BuildContent();

            SetRoundedRegion();
        }

        private void BuildHeader(int height)
        {
            Panel header = new Panel();
            header.Location = new Point(0, 0);
            header.Size = new Size(ClientSize.Width, height);
            header.BackColor = Theme.Bg;
            header.Paint += delegate(object sender, PaintEventArgs e)
            {
                Graphics g = e.Graphics;
                g.SmoothingMode = SmoothingMode.AntiAlias;
                Theme.DrawText(g, "设置", Theme.Font(15f, FontStyle.Bold), Theme.TextPrimary,
                    new Rectangle(Theme.S(this, 24), Theme.S(this, 13), Width - Theme.S(this, 100), Theme.S(this, 28)),
                    TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix);
                Theme.DrawText(g, "布局、刷新与启动行为会自动保存在 exe 同目录", Theme.Font(8.25f, FontStyle.Regular),
                    Theme.TextMuted,
                    new Rectangle(Theme.S(this, 24), Theme.S(this, 38), Width - Theme.S(this, 100), Theme.S(this, 18)),
                    TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix);
            };
            header.MouseDown += DragWindow;
            Controls.Add(header);
            header.BringToFront();

            IconButton close = new IconButton();
            close.Glyph = "\uE8BB";
            close.GlyphSize = 10f;
            close.GlyphColor = Theme.TextSecondary;
            close.HoverBackColor = Color.FromArgb(74, 38, 42);
            close.Size = new Size(Theme.S(this, 30), Theme.S(this, 30));
            close.Location = new Point(ClientSize.Width - Theme.S(this, 44), Theme.S(this, 16));
            close.Click += delegate { DialogResult = DialogResult.Cancel; Close(); };
            Controls.Add(close);
            close.BringToFront();
        }

        private void BuildFooter(int height)
        {
            Panel footer = new Panel();
            footer.Location = new Point(0, ClientSize.Height - height);
            footer.Size = new Size(ClientSize.Width, height);
            footer.BackColor = Theme.Footer;
            footer.Paint += delegate(object sender, PaintEventArgs e)
            {
                using (Pen pen = new Pen(Theme.BorderSoft))
                    e.Graphics.DrawLine(pen, 0, 0, footer.Width, 0);
            };
            Controls.Add(footer);

            Button cancel = MakeButton("取消", false);
            cancel.Size = new Size(Theme.S(this, 92), Theme.S(this, 34));
            cancel.Location = new Point(ClientSize.Width - Theme.S(this, 24) - cancel.Width, Theme.S(this, 15));
            cancel.Click += delegate { DialogResult = DialogResult.Cancel; Close(); };
            footer.Controls.Add(cancel);

            Button save = MakeButton("保存设置", true);
            save.Size = new Size(Theme.S(this, 112), Theme.S(this, 34));
            save.Location = new Point(cancel.Left - Theme.S(this, 10) - save.Width, Theme.S(this, 15));
            save.Click += delegate { SaveAndClose(); };
            footer.Controls.Add(save);
        }

        private void BuildContent()
        {
            int margin = Theme.S(this, 24);
            int width = ClientSize.Width - margin * 2 - Theme.S(this, 8);
            _y = Theme.S(this, 8);

            AddSection("窗口与布局", width);
            AddComboRow("卡片列数", _columns, width);
            AddComboRow("卡片密度", _density, width);
            AddComboRow("窗口不透明度", _opacity, width);
            AddComboRow("窗口层级", _layer, width);
            AddCheck(_lockPosition, width);
            AddCheck(_showOffline, width);
            AddCheck(_showNoBattery, width);
            AddCheck(_minimal, width);
            AddComboRow("极简排列方向", _minimalOrientation, width);
            AddNote("极简模式隐藏标题栏、页脚和卡片图标，只保留设备名称与电量；右键或托盘可设置/退出。", width);

            _y += Theme.S(this, 8);
            AddSection("运行方式", width);
            AddCheck(_startup, width);
            AddCheck(_closeToTray, width);
            AddCheck(_startInTray, width);
            AddComboRow("后台刷新间隔", _refresh, width);
            AddCheck(_notify, width);
            AddComboRow("低电量阈值", _threshold, width);
            AddNote("默认 60 秒读取一次；蓝牙 GATT 电量最多 5 分钟读取一次，避免频繁唤醒设备。", width);

            _y += Theme.S(this, 8);
            AddSection("手动扫描 / 添加设备", width);
            AddNote("扫描系统当前识别的 2.4G / 蓝牙设备。没有电量通道的设备也可以加入检测范围，但只显示在线/离线，电量显示“无法检测”，不会保存或伪造上次电量。", width);
            Button scanDevices = MakeButton("扫描 2.4G / 蓝牙设备…", false);
            scanDevices.Size = new Size(Theme.S(this, 190), Theme.S(this, 32));
            scanDevices.Location = new Point(margin, _y + Theme.S(this, 2));
            scanDevices.Click += delegate { OpenManualScan(); };
            _content.Controls.Add(scanDevices);
            _manualCount = new Label();
            _manualCount.AutoSize = false;
            _manualCount.ForeColor = Theme.TextMuted;
            _manualCount.BackColor = Theme.Bg;
            _manualCount.Font = Theme.Font(8f, FontStyle.Regular);
            _manualCount.Location = new Point(margin + scanDevices.Width + Theme.S(this, 12), _y + Theme.S(this, 7));
            _manualCount.Size = new Size(width - scanDevices.Width - Theme.S(this, 12), Theme.S(this, 22));
            _manualCount.TextAlign = ContentAlignment.MiddleLeft;
            _content.Controls.Add(_manualCount);
            UpdateManualCount();
            _y += scanDevices.Height + Theme.S(this, 12);

            _y += Theme.S(this, 8);
            AddSection("设备顺序与显示", width);
            AddNote("勾选控制是否显示；使用 ↑ ↓ 调整卡片顺序。", width);
            _deviceHost.Location = new Point(margin, _y);
            _deviceHost.Size = new Size(width, Theme.S(this, 190));
            _content.Controls.Add(_deviceHost);
            BuildDeviceRows();
            _deviceHost.Height = DeviceHostHeight();
            LayoutDeviceRows();
            _y += _deviceHost.Height + Theme.S(this, 10);

            _y += Theme.S(this, 8);
            AddSection("手动检查更新（OTA）", width);
            AddNote("只在你点击“检查更新”时联网；发现新版本后会再次询问，确认后才下载并退出替换。更新源已内置，不需要填写。", width);
            AddNote("内置更新源：" + AppInfo.UpdateManifestUrl, width);
            _updateUrl.Location = new Point(margin, _y);
            _updateUrl.Size = new Size(width, Theme.S(this, 28));
            _content.Controls.Add(_updateUrl);
            _y += _updateUrl.Height + Theme.S(this, 8);
            _checkUpdateButton = MakeButton("检查更新", true);
            _checkUpdateButton.Size = new Size(Theme.S(this, 112), Theme.S(this, 32));
            _checkUpdateButton.Location = new Point(margin, _y);
            _checkUpdateButton.Click += delegate { CheckUpdates(); };
            _content.Controls.Add(_checkUpdateButton);
            _updateStatus = new Label();
            _updateStatus.AutoSize = false;
            _updateStatus.ForeColor = Theme.TextMuted;
            _updateStatus.BackColor = Theme.Bg;
            _updateStatus.Font = Theme.Font(8f, FontStyle.Regular);
            _updateStatus.Location = new Point(margin + _checkUpdateButton.Width + Theme.S(this, 12), _y + Theme.S(this, 5));
            _updateStatus.Size = new Size(width - _checkUpdateButton.Width - Theme.S(this, 12), Theme.S(this, 24));
            _updateStatus.TextAlign = ContentAlignment.MiddleLeft;
            _updateStatus.Text = "当前版本 " + AppInfo.VersionLabel;
            _content.Controls.Add(_updateStatus);
            _y += _checkUpdateButton.Height + Theme.S(this, 6);
            AddNote("未配置发布公钥时只做 HTTPS + SHA-256 校验；不会后台自动检查。ETA 方案与云服务器部署见 docs\\OTA.md。", width);

            _y += Theme.S(this, 8);
            AddSection("卸载", width);
            string appDir = Path.GetDirectoryName(Application.ExecutablePath);
            string uninstaller = Path.Combine(appDir, "UninstallPulseBattery.exe");
            bool installedBuild = File.Exists(uninstaller);
            if (installedBuild)
            {
                AddNote("卸载程序位置：\r\n" + uninstaller
                    + "\r\n\r\n运行后会关闭 PulseBattery，并删除安装目录和桌面快捷方式。", width);
            }
            else
            {
                AddNote("当前是便携版，没有安装卸载程序。\r\n"
                    + "退出程序后直接删除程序目录和桌面快捷方式即可。\r\n\r\n程序目录：\r\n" + appDir, width);
            }
            Button uninstallButton = MakeButton(installedBuild ? "运行卸载程序" : "打开程序目录", false);
            uninstallButton.Size = new Size(Theme.S(this, 132), Theme.S(this, 30));
            uninstallButton.Location = new Point(margin, _y + Theme.S(this, 4));
            uninstallButton.Click += delegate
            {
                try
                {
                    if (installedBuild) Process.Start(uninstaller);
                    else Process.Start("explorer.exe", appDir);
                }
                catch (Exception ex)
                {
                    MessageBox.Show(this, ex.Message, "无法打开卸载程序");
                }
            };
            _content.Controls.Add(uninstallButton);
            _y += uninstallButton.Height + Theme.S(this, 12);

            _y += Theme.S(this, 8);
            AddSection("关于", width);
            AddNote("PulseBattery " + AppInfo.VersionLabel + " · 单文件绿色版\r\n"
                + "数据目录：" + AppPaths.DataDirectory, width);
            Button openData = MakeButton("打开数据目录", false);
            openData.Size = new Size(Theme.S(this, 132), Theme.S(this, 30));
            openData.Location = new Point(margin, _y + Theme.S(this, 4));
            openData.Click += delegate
            {
                try { Process.Start("explorer.exe", AppPaths.DataDirectory); }
                catch (Exception ex) { MessageBox.Show(this, ex.Message, "无法打开目录"); }
            };
            _content.Controls.Add(openData);
            _y += openData.Height + Theme.S(this, 20);
            _content.AutoScrollMinSize = new Size(0, _y);
        }

        private void BuildDeviceRows()
        {
            var rowsByKey = new Dictionary<string, DeviceRow>(StringComparer.OrdinalIgnoreCase);
            var prefs = new Dictionary<string, DevicePreference>(StringComparer.OrdinalIgnoreCase);
            foreach (DevicePreference pref in _source.Devices)
                prefs[pref.Key] = pref;

            int order = 0;
            foreach (PeripheralDevice device in _devices)
            {
                if (device == null || device.IsDemo || string.IsNullOrEmpty(device.Key)) continue;
                DevicePreference pref;
                prefs.TryGetValue(device.Key, out pref);
                DeviceRow row = new DeviceRow();
                row.Key = device.Key;
                row.Name = device.DisplayName;
                row.Detail = device.TransportText
                    + (string.IsNullOrEmpty(device.Detail) ? "" : " · " + device.Detail)
                    + (device.Battery.HasValue ? " · " + device.Battery.Value + "%" : " · 电量无法检测");
                row.Visible = pref == null || !pref.Hidden;
                row.Order = pref == null ? 1000 + order : pref.Order;
                rowsByKey[row.Key] = row;
                order++;
            }

            foreach (ManualDeviceConfig manual in _manualDevices)
            {
                if (manual == null) continue;
                bool matched = manual.Transport == TransportKind.Bluetooth
                    ? _devices.Any(d => d.Transport == TransportKind.Bluetooth
                        && string.Equals(d.Address, manual.Address, StringComparison.OrdinalIgnoreCase))
                    : _devices.Any(d => d.Transport != TransportKind.Bluetooth
                        && d.VendorId == manual.VendorId && d.ProductId == manual.ProductId);
                if (matched) continue;

                string key = manual.Transport == TransportKind.Bluetooth
                    ? "bt:" + (manual.Address ?? "").ToUpperInvariant()
                    : "manual:" + manual.Id;
                if (rowsByKey.ContainsKey(key)) continue;
                DevicePreference pref;
                prefs.TryGetValue(key, out pref);
                DeviceRow row = new DeviceRow();
                row.Key = key;
                row.Name = manual.Name;
                row.Detail = manual.Transport == TransportKind.Bluetooth
                    ? "蓝牙 · 手动加入 · 仅在线状态"
                    : "2.4G · 手动加入 · 仅在线状态";
                row.Visible = pref == null || !pref.Hidden;
                row.Order = pref == null ? 1000 + order : pref.Order;
                rowsByKey[key] = row;
                order++;
            }

            foreach (DevicePreference pref in _source.Devices)
            {
                if (string.IsNullOrEmpty(pref.Key) || rowsByKey.ContainsKey(pref.Key)) continue;
                DeviceRow row = new DeviceRow();
                row.Key = pref.Key;
                row.Name = string.IsNullOrEmpty(pref.Alias) ? pref.Key : pref.Alias;
                row.Detail = "暂无设备信息";
                row.Visible = !pref.Hidden;
                row.Order = pref.Order;
                rowsByKey[row.Key] = row;
            }

            _rows.Clear();
            _rows.AddRange(rowsByKey.Values.OrderBy(r => r.Order).ThenBy(r => r.Name, StringComparer.CurrentCultureIgnoreCase));
            for (int i = 0; i < _rows.Count; i++)
            {
                _rows[i].Order = 1000 + i;
                CreateDeviceRowControl(_rows[i]);
            }
        }

        private void OpenManualScan()
        {
            using (ManualScanForm dialog = new ManualScanForm(_manualDevices))
            {
                if (dialog.ShowDialog(this) == DialogResult.OK)
                {
                    _manualDevices = dialog.ResultDevices;
                    UpdateManualCount();
                }
            }
        }

        private void UpdateManualCount()
        {
            if (_manualCount == null) return;
            _manualCount.Text = "已手动加入 " + _manualDevices.Count + " 个设备";
        }

        private static ManualDeviceConfig CloneManual(ManualDeviceConfig source)
        {
            ManualDeviceConfig copy = new ManualDeviceConfig();
            copy.Id = source.Id;
            copy.Name = source.Name;
            copy.Transport = source.Transport;
            copy.Address = source.Address;
            copy.VendorId = source.VendorId;
            copy.ProductId = source.ProductId;
            return copy;
        }

        private void CreateDeviceRowControl(DeviceRow row)
        {
            Panel host = new Panel();
            host.BackColor = Theme.Bg;
            host.Height = Theme.S(this, 38);
            host.Width = Math.Max(100, _deviceHost.ClientSize.Width - Theme.S(this, 18));
            host.Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right;

            CheckBox check = new CheckBox();
            check.Text = "";
            check.FlatStyle = FlatStyle.Flat;
            check.ForeColor = Theme.TextPrimary;
            check.BackColor = Theme.Bg;
            check.AutoSize = false;
            check.Size = new Size(Theme.S(this, 22), Theme.S(this, 22));
            check.Location = new Point(0, Theme.S(this, 8));
            check.Checked = row.Visible;
            host.Controls.Add(check);

            Label name = new Label();
            name.AutoSize = false;
            name.Text = row.Name;
            name.ForeColor = row.Visible ? Theme.TextPrimary : Theme.TextMuted;
            name.BackColor = Theme.Bg;
            name.Font = Theme.Font(9f, FontStyle.Regular);
            name.Location = new Point(Theme.S(this, 26), Theme.S(this, 2));
            name.Size = new Size(Math.Max(10, host.Width - Theme.S(this, 102)), Theme.S(this, 19));
            name.TextAlign = ContentAlignment.MiddleLeft;
            name.AutoEllipsis = true;
            ToolTip tip = new ToolTip();
            tip.SetToolTip(name, row.Detail);
            host.Controls.Add(name);

            Label detail = new Label();
            detail.AutoSize = false;
            detail.Text = row.Detail;
            detail.ForeColor = Theme.TextMuted;
            detail.BackColor = Theme.Bg;
            detail.Font = Theme.Font(7.8f, FontStyle.Regular);
            detail.Location = new Point(Theme.S(this, 26), Theme.S(this, 20));
            detail.Size = new Size(Math.Max(10, host.Width - Theme.S(this, 102)), Theme.S(this, 16));
            detail.TextAlign = ContentAlignment.MiddleLeft;
            detail.AutoEllipsis = true;
            host.Controls.Add(detail);

            IconButton up = new IconButton();
            up.Glyph = "\uE70E";
            up.GlyphSize = 8f;
            up.Size = new Size(Theme.S(this, 25), Theme.S(this, 25));
            up.Location = new Point(host.Width - Theme.S(this, 56), Theme.S(this, 6));
            up.Anchor = AnchorStyles.Top | AnchorStyles.Right;
            up.ToolTipText = "上移";
            up.Click += delegate { MoveRow(row, -1); };
            host.Controls.Add(up);

            IconButton down = new IconButton();
            down.Glyph = "\uE70D";
            down.GlyphSize = 8f;
            down.Size = new Size(Theme.S(this, 25), Theme.S(this, 25));
            down.Location = new Point(host.Width - Theme.S(this, 30), Theme.S(this, 6));
            down.Anchor = AnchorStyles.Top | AnchorStyles.Right;
            down.ToolTipText = "下移";
            down.Click += delegate { MoveRow(row, 1); };
            host.Controls.Add(down);

            row.Host = host;
            row.NameLabel = name;
            row.Check = check;
            _deviceHost.Controls.Add(host);
        }

        private void MoveRow(DeviceRow row, int delta)
        {
            int index = _rows.IndexOf(row);
            int next = index + delta;
            if (index < 0 || next < 0 || next >= _rows.Count) return;
            _rows.RemoveAt(index);
            _rows.Insert(next, row);
            for (int i = 0; i < _rows.Count; i++) _rows[i].Order = 1000 + i;
            LayoutDeviceRows();
            _deviceHost.ScrollControlIntoView(row.Host);
        }

        private void LayoutDeviceRows()
        {
            int width = Math.Max(100, _deviceHost.ClientSize.Width - Theme.S(this, 18));
            for (int i = 0; i < _rows.Count; i++)
            {
                DeviceRow row = _rows[i];
                row.Host.Width = width;
                row.Host.Location = new Point(0, Theme.S(this, 2) + i * Theme.S(this, 38));
                row.NameLabel.Width = Math.Max(10, width - Theme.S(this, 102));
                row.NameLabel.ForeColor = row.Check.Checked ? Theme.TextPrimary : Theme.TextMuted;
            }
        }

        private int DeviceHostHeight()
        {
            int height = _rows.Count * Theme.S(this, 38) + Theme.S(this, 6);
            return Math.Max(Theme.S(this, 46), Math.Min(Theme.S(this, 190), height));
        }

        private async void CheckUpdates()
        {
            if (_checkingUpdate) return;
            string url = AppInfo.UpdateManifestUrl;
            if (string.IsNullOrEmpty(url))
            {
                _updateStatus.Text = "内置更新源为空";
                return;
            }

            _checkingUpdate = true;
            _checkUpdateButton.Enabled = false;
            UseWaitCursor = true;
            _updateStatus.Text = "正在检查更新…";
            try
            {
                UpdateService.CheckResult result = await Task.Run(
                    () => UpdateService.Check(url, AppInfo.Version));
                if (IsDisposed) return;
                _updateStatus.Text = result.Message;
                if (!result.Available || result.Manifest == null)
                {
                    if (result.FailureKind != UpdateService.FailureKind.None)
                    {
                        MessageBox.Show(this, result.Message, "检查更新失败",
                            MessageBoxButtons.OK, MessageBoxIcon.Warning);
                    }
                    return;
                }

                UpdateService.UpdateManifest manifest = result.Manifest;
                string notes = string.IsNullOrEmpty(manifest.Notes) ? "（无更新说明）" : manifest.Notes;
                if (notes.Length > 1600) notes = notes.Substring(0, 1600) + "…";
                string security = result.Signed
                    ? "更新包已通过发布签名校验。"
                    : "当前未配置发布公钥，只做 HTTPS + SHA-256 校验。";
                DialogResult answer = MessageBox.Show(this,
                    "发现新版本 " + manifest.Version + "（当前 " + AppInfo.Version + "）\r\n\r\n"
                    + notes + "\r\n\r\n" + security
                    + "\r\n\r\n下载完成后会退出当前程序，替换 exe 并自动重启。是否继续？",
                    "发现更新", MessageBoxButtons.YesNo, MessageBoxIcon.Information);
                if (answer != DialogResult.Yes) return;

                string safeVersion = new string(manifest.Version
                    .Where(c => char.IsLetterOrDigit(c) || c == '.' || c == '-' || c == '_').ToArray());
                string dir = UpdateService.GetUpdateDirectory();
                string file = Path.Combine(dir, "PulseBattery-" + safeVersion + ".exe");
                _updateStatus.Text = "正在下载并校验…";
                UpdateService.DownloadResult download = await Task.Run(
                    () => UpdateService.DownloadAndVerify(manifest, file));
                if (IsDisposed) return;
                if (!download.Success)
                {
                    _updateStatus.Text = download.Message;
                    MessageBox.Show(this, download.Message + "\r\n\r\n未替换任何文件。", "升级失败",
                        MessageBoxButtons.OK, MessageBoxIcon.Warning);
                    return;
                }

                PendingUpdateFile = file;
                PendingUpdateSha256 = manifest.Sha256;
                _updateStatus.Text = "校验完成，准备重启升级…";
                SaveAndClose();
            }
            catch (Exception ex)
            {
                if (!IsDisposed) _updateStatus.Text = "检查更新失败：" + ex.Message;
            }
            finally
            {
                _checkingUpdate = false;
                if (!IsDisposed)
                {
                    UseWaitCursor = false;
                    _checkUpdateButton.Enabled = true;
                }
            }
        }

        private void SaveAndClose()
        {
            AppConfig result = _source.Clone();
            result.TopMost = SelectedValue(_layer, 0) == 0;
            result.BottomMost = SelectedValue(_layer, 0) == 1;
            result.LockPosition = _lockPosition.Checked;
            result.ShowOffline = _showOffline.Checked;
            result.ShowNoBattery = _showNoBattery.Checked;
            result.MinimalMode = _minimal.Checked;
            result.MinimalHorizontal = SelectedValue(_minimalOrientation, 0) == 0;
            result.StartWithWindows = _startup.Checked;
            result.CloseToTray = _closeToTray.Checked;
            result.StartInTray = _startInTray.Checked;
            result.NotifyLowBattery = _notify.Checked;
            result.Columns = SelectedValue(_columns, 1);
            result.CompactCards = SelectedValue(_density, 0) == 1;
            result.OpacityPercent = SelectedValue(_opacity, 98);
            result.RefreshSeconds = SelectedValue(_refresh, 60);
            result.LowBatteryThreshold = SelectedValue(_threshold, 20);
            result.UpdateManifestUrl = AppInfo.UpdateManifestUrl;
            result.UpdatesEnabled = true;
            result.ManualDevices = _manualDevices.Select(CloneManual).ToList();

            for (int i = 0; i < _rows.Count; i++)
            {
                DeviceRow row = _rows[i];
                DevicePreference pref = result.GetPreference(row.Key, true);
                pref.Hidden = !row.Check.Checked;
                pref.Order = 1000 + i;
                pref.Alias = pref.Alias ?? "";
            }
            result.Normalize();

            if (result.StartWithWindows != StartupManager.IsEnabled())
            {
                if (!StartupManager.Set(result.StartWithWindows))
                {
                    MessageBox.Show(this, "无法写入开机启动项，请检查当前用户权限。", "设置未完全生效",
                        MessageBoxButtons.OK, MessageBoxIcon.Warning);
                }
            }

            ResultConfig = result;
            DialogResult = DialogResult.OK;
            Close();
        }

        private void AddSection(string title, int width)
        {
            Label label = new Label();
            label.Text = title;
            label.AutoSize = false;
            label.Font = Theme.Font(10.5f, FontStyle.Bold);
            label.ForeColor = Theme.Accent;
            label.BackColor = Theme.Bg;
            label.Location = new Point(Theme.S(this, 24), _y);
            label.Size = new Size(width, Theme.S(this, 24));
            label.TextAlign = ContentAlignment.MiddleLeft;
            _content.Controls.Add(label);
            _y += label.Height + Theme.S(this, 3);
        }

        private void AddCheck(CheckBox check, int width)
        {
            check.Location = new Point(Theme.S(this, 24), _y);
            check.Size = new Size(width, Theme.S(this, 28));
            _content.Controls.Add(check);
            _y += check.Height + Theme.S(this, 2);
        }

        private void AddComboRow(string labelText, ComboBox combo, int width)
        {
            Label label = new Label();
            label.Text = labelText;
            label.AutoSize = false;
            label.ForeColor = Theme.TextSecondary;
            label.BackColor = Theme.Bg;
            label.Font = Theme.Font(9f, FontStyle.Regular);
            label.Location = new Point(Theme.S(this, 24), _y + Theme.S(this, 4));
            label.Size = new Size(Theme.S(this, 170), Theme.S(this, 24));
            label.TextAlign = ContentAlignment.MiddleLeft;
            _content.Controls.Add(label);

            combo.Location = new Point(Theme.S(this, 24) + width - Theme.S(this, 180), _y);
            combo.Size = new Size(Theme.S(this, 180), Theme.S(this, 28));
            _content.Controls.Add(combo);
            _y += Theme.S(this, 36);
        }

        private void AddNote(string text, int width)
        {
            Label label = new Label();
            label.Text = text;
            label.AutoSize = false;
            label.ForeColor = Theme.TextMuted;
            label.BackColor = Theme.Bg;
            label.Font = Theme.Font(8f, FontStyle.Regular);
            label.Location = new Point(Theme.S(this, 24), _y);
            label.Size = new Size(width, Theme.S(this, 40));
            _content.Controls.Add(label);
            _y += label.Height + Theme.S(this, 2);
        }

        private ComboBox MakeCombo()
        {
            ComboBox combo = new ComboBox();
            combo.DropDownStyle = ComboBoxStyle.DropDownList;
            combo.FlatStyle = FlatStyle.Flat;
            combo.BackColor = Theme.Card;
            combo.ForeColor = Theme.TextPrimary;
            combo.Font = Theme.Font(9f, FontStyle.Regular);
            return combo;
        }

        private CheckBox MakeCheck(string text, bool value)
        {
            CheckBox check = new CheckBox();
            check.Text = text;
            check.Checked = value;
            check.FlatStyle = FlatStyle.Flat;
            check.ForeColor = Theme.TextPrimary;
            check.BackColor = Theme.Bg;
            check.Font = Theme.Font(9f, FontStyle.Regular);
            check.UseVisualStyleBackColor = false;
            return check;
        }

        private Button MakeButton(string text, bool primary)
        {
            Button button = new Button();
            button.Text = text;
            button.FlatStyle = FlatStyle.Flat;
            button.FlatAppearance.BorderSize = 0;
            button.BackColor = primary ? Theme.Accent : Theme.Card;
            button.ForeColor = primary ? Theme.Bg : Theme.TextPrimary;
            button.Font = Theme.Font(9f, primary ? FontStyle.Bold : FontStyle.Regular);
            button.Cursor = Cursors.Hand;
            button.UseVisualStyleBackColor = false;
            return button;
        }

        private static void AddCombo(ComboBox combo, string text, int value)
        {
            combo.Items.Add(new ComboItem(text, value));
        }

        private static void SelectCombo(ComboBox combo, int value)
        {
            for (int i = 0; i < combo.Items.Count; i++)
            {
                ComboItem item = combo.Items[i] as ComboItem;
                if (item != null && item.Value == value)
                {
                    combo.SelectedIndex = i;
                    return;
                }
            }
            if (combo.Items.Count > 0) combo.SelectedIndex = 0;
        }

        private static int SelectedValue(ComboBox combo, int fallback)
        {
            ComboItem item = combo.SelectedItem as ComboItem;
            return item == null ? fallback : item.Value;
        }

        private void DragWindow(object sender, MouseEventArgs e)
        {
            if (e.Button != MouseButtons.Left) return;
            NativeMethods.ReleaseCapture();
            NativeMethods.SendMessage(Handle, 0xA1, new IntPtr(2), IntPtr.Zero);
        }

        private void SetRoundedRegion()
        {
            if (Width <= 0 || Height <= 0) return;
            using (GraphicsPath path = Theme.RoundedRect(
                new RectangleF(0, 0, Width, Height), Theme.SF(this, 12)))
                Region = new Region(path);
        }

        protected override void OnResize(EventArgs e)
        {
            base.OnResize(e);
            if (_content != null)
            {
                int headerH = Theme.S(this, 64);
                int footerH = Theme.S(this, 64);
                _content.Size = new Size(ClientSize.Width, Math.Max(0, ClientSize.Height - headerH - footerH));
            }
            SetRoundedRegion();
            Invalidate();
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
            RectangleF rect = new RectangleF(0.5f, 0.5f, Width - 1f, Height - 1f);
            Theme.DrawRoundedBorder(e.Graphics, rect, Theme.SF(this, 12), Theme.Border, 1f);
        }

        protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
        {
            if (keyData == Keys.Escape)
            {
                DialogResult = DialogResult.Cancel;
                Close();
                return true;
            }
            return base.ProcessCmdKey(ref msg, keyData);
        }
    }
}
