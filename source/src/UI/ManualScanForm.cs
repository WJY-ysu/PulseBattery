using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Forms;
using PulseBattery.Core;

namespace PulseBattery.UI
{
    internal sealed class ManualScanForm : Form
    {
        private readonly List<ManualDeviceConfig> _existing;
        private readonly ListView _list;
        private readonly Label _status;
        private readonly Label _hint;
        private readonly Button _scanButton;
        private readonly Button _addButton;
        private readonly Button _cancelButton;
        private bool _scanning;

        public List<ManualDeviceConfig> ResultDevices { get; private set; }

        public ManualScanForm(List<ManualDeviceConfig> existing)
        {
            _existing = existing == null
                ? new List<ManualDeviceConfig>()
                : existing.Select(CloneConfig).ToList();
            ResultDevices = _existing.Select(CloneConfig).ToList();

            SetStyle(ControlStyles.OptimizedDoubleBuffer | ControlStyles.AllPaintingInWmPaint
                | ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
            AutoScaleMode = AutoScaleMode.None;
            FormBorderStyle = FormBorderStyle.None;
            StartPosition = FormStartPosition.CenterParent;
            ShowInTaskbar = false;
            BackColor = Theme.Bg;
            ForeColor = Theme.TextPrimary;
            Font = Theme.Font(9f, FontStyle.Regular);
            KeyPreview = true;
            Text = "添加检测设备";
            CreateControl();
            IntPtr forceHandle = Handle;
            ClientSize = new Size(Theme.S(this, 620), Theme.S(this, 560));
            MinimumSize = new Size(Theme.S(this, 560), Theme.S(this, 460));

            int headerH = Theme.S(this, 64);
            int footerH = Theme.S(this, 60);

            Panel header = new Panel();
            header.SetBounds(0, 0, ClientSize.Width, headerH);
            header.BackColor = Theme.Bg;
            header.Paint += delegate(object sender, PaintEventArgs e)
            {
                Graphics g = e.Graphics;
                Theme.DrawText(g, "扫描并加入检测设备", Theme.Font(14f, FontStyle.Bold), Theme.TextPrimary,
                    new Rectangle(Theme.S(this, 24), Theme.S(this, 12), Width - Theme.S(this, 100), Theme.S(this, 28)),
                    TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix);
                Theme.DrawText(g, "可加入没有电量通道的设备，之后只跟踪在线/离线", Theme.Font(8f, FontStyle.Regular),
                    Theme.TextMuted,
                    new Rectangle(Theme.S(this, 24), Theme.S(this, 38), Width - Theme.S(this, 100), Theme.S(this, 18)),
                    TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix);
            };
            header.MouseDown += DragWindow;
            Controls.Add(header);

            IconButton close = new IconButton();
            close.Glyph = "\uE8BB";
            close.GlyphSize = 10f;
            close.HoverBackColor = Color.FromArgb(74, 38, 42);
            close.Size = new Size(Theme.S(this, 30), Theme.S(this, 30));
            close.Location = new Point(ClientSize.Width - Theme.S(this, 44), Theme.S(this, 16));
            close.Click += delegate { DialogResult = DialogResult.Cancel; Close(); };
            Controls.Add(close);

            int margin = Theme.S(this, 24);
            int width = ClientSize.Width - margin * 2;
            _hint = new Label();
            _hint.Text = "勾选后加入检测范围。没有电量通道的设备只显示在线/离线，电量显示“无法检测”；程序不会猜测或保存上次电量。";
            _hint.ForeColor = Theme.TextMuted;
            _hint.BackColor = Theme.Bg;
            _hint.Font = Theme.Font(8f, FontStyle.Regular);
            _hint.AutoSize = false;
            _hint.SetBounds(margin, headerH + Theme.S(this, 2), width, Theme.S(this, 42));
            Controls.Add(_hint);

            _list = new ListView();
            _list.View = View.Details;
            _list.CheckBoxes = true;
            _list.FullRowSelect = true;
            _list.HeaderStyle = ColumnHeaderStyle.Nonclickable;
            _list.GridLines = false;
            _list.HideSelection = false;
            _list.ShowItemToolTips = true;
            _list.BackColor = Theme.Card;
            _list.ForeColor = Theme.TextPrimary;
            _list.Font = Theme.Font(8.75f, FontStyle.Regular);
            _list.BorderStyle = BorderStyle.FixedSingle;
            _list.SetBounds(margin, headerH + Theme.S(this, 46), width,
                ClientSize.Height - headerH - footerH - Theme.S(this, 54));
            _list.Columns.Add("设备", Theme.S(this, 260), HorizontalAlignment.Left);
            _list.Columns.Add("类型", Theme.S(this, 100), HorizontalAlignment.Left);
            _list.Columns.Add("连接", Theme.S(this, 80), HorizontalAlignment.Left);
            _list.Columns.Add("电量", Theme.S(this, 100), HorizontalAlignment.Left);
            Controls.Add(_list);

            _status = new Label();
            _status.Text = "准备扫描…";
            _status.ForeColor = Theme.TextMuted;
            _status.BackColor = Theme.Bg;
            _status.Font = Theme.Font(8f, FontStyle.Regular);
            _status.AutoSize = false;
            _status.SetBounds(margin, ClientSize.Height - footerH + Theme.S(this, 9),
                Theme.S(this, 220), Theme.S(this, 24));
            Controls.Add(_status);

            Panel footer = new Panel();
            footer.SetBounds(0, ClientSize.Height - footerH, ClientSize.Width, footerH);
            footer.BackColor = Theme.Footer;
            footer.Paint += delegate(object sender, PaintEventArgs e)
            {
                using (Pen pen = new Pen(Theme.BorderSoft))
                    e.Graphics.DrawLine(pen, 0, 0, footer.Width, 0);
            };
            Controls.Add(footer);

            _cancelButton = MakeButton("取消", false);
            _cancelButton.Size = new Size(Theme.S(this, 88), Theme.S(this, 32));
            _cancelButton.Location = new Point(ClientSize.Width - Theme.S(this, 24) - _cancelButton.Width, Theme.S(this, 14));
            _cancelButton.Click += delegate { DialogResult = DialogResult.Cancel; Close(); };
            footer.Controls.Add(_cancelButton);

            _addButton = MakeButton("加入检测", true);
            _addButton.Size = new Size(Theme.S(this, 108), Theme.S(this, 32));
            _addButton.Location = new Point(_cancelButton.Left - Theme.S(this, 10) - _addButton.Width, Theme.S(this, 14));
            _addButton.Click += delegate { AddSelected(); };
            footer.Controls.Add(_addButton);

            _scanButton = MakeButton("重新扫描", false);
            _scanButton.Size = new Size(Theme.S(this, 96), Theme.S(this, 32));
            _scanButton.Location = new Point(_addButton.Left - Theme.S(this, 10) - _scanButton.Width, Theme.S(this, 14));
            _scanButton.Click += delegate { StartScan(); };
            footer.Controls.Add(_scanButton);

            SetRoundedRegion();
        }

        protected override void OnShown(EventArgs e)
        {
            base.OnShown(e);
            StartScan();
        }

        private async void StartScan()
        {
            if (_scanning) return;
            _scanning = true;
            _scanButton.Enabled = false;
            _addButton.Enabled = false;
            _status.Text = "正在扫描蓝牙和 2.4G 设备…";
            UseWaitCursor = true;
            try
            {
                List<ManualDeviceConfig> existing = _existing.Select(CloneConfig).ToList();
                List<ManualScanCandidate> candidates = await Task.Run(
                    () => ManualScanService.Scan(existing));
                if (IsDisposed) return;
                Populate(candidates);
                _status.Text = "扫描完成：" + candidates.Count + " 个设备，勾选后加入";
            }
            catch (Exception ex)
            {
                if (!IsDisposed) _status.Text = "扫描失败：" + ex.Message;
            }
            finally
            {
                _scanning = false;
                if (!IsDisposed)
                {
                    UseWaitCursor = false;
                    _scanButton.Enabled = true;
                    _addButton.Enabled = true;
                }
            }
        }

        private void Populate(List<ManualScanCandidate> candidates)
        {
            _list.BeginUpdate();
            try
            {
                _list.Items.Clear();
                foreach (ManualScanCandidate candidate in candidates)
                {
                    ListViewItem item = new ListViewItem(candidate.Name);
                    item.SubItems.Add(candidate.TypeText);
                    item.SubItems.Add(candidate.StatusText);
                    item.SubItems.Add(candidate.BatteryText);
                    item.Tag = candidate;
                    item.Checked = candidate.AlreadyManual;
                    item.ToolTipText = candidate.Battery.HasValue
                        ? "可读取实时电量；加入后按正常设备显示。"
                        : "未发现可读电量通道。加入后只显示在线/离线，电量显示“无法检测”，不会保存假电量。";
                    _list.Items.Add(item);
                }
            }
            finally
            {
                _list.EndUpdate();
            }
        }

        private void AddSelected()
        {
            List<ManualDeviceConfig> result = _existing.Select(CloneConfig).ToList();
            Dictionary<string, ManualDeviceConfig> byId =
                result.ToDictionary(c => c.Id, CloneConfig, StringComparer.OrdinalIgnoreCase);

            foreach (ListViewItem item in _list.Items)
            {
                ManualScanCandidate candidate = item.Tag as ManualScanCandidate;
                if (candidate == null) continue;
                if (item.Checked)
                {
                    byId[candidate.Id] = candidate.ToConfig();
                }
                else if (candidate.AlreadyManual)
                {
                    byId.Remove(candidate.Id);
                }
            }

            ResultDevices = byId.Values
                .OrderBy(c => c.Name, StringComparer.CurrentCultureIgnoreCase)
                .ToList();
            DialogResult = DialogResult.OK;
            Close();
        }

        private static ManualDeviceConfig CloneConfig(ManualDeviceConfig source)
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

        private Button MakeButton(string text, bool primary)
        {
            Button button = new Button();
            button.Text = text;
            button.FlatStyle = FlatStyle.Flat;
            button.FlatAppearance.BorderSize = 0;
            button.BackColor = primary ? Theme.Accent : Theme.Card;
            button.ForeColor = primary ? Theme.Bg : Theme.TextPrimary;
            button.Font = Theme.Font(8.75f, primary ? FontStyle.Bold : FontStyle.Regular);
            button.Cursor = Cursors.Hand;
            button.UseVisualStyleBackColor = false;
            return button;
        }

        private void DragWindow(object sender, MouseEventArgs e)
        {
            if (e.Button != MouseButtons.Left) return;
            NativeMethods.ReleaseCapture();
            NativeMethods.SendMessage(Handle, 0x00A1, new IntPtr(2), IntPtr.Zero);
        }

        private void SetRoundedRegion()
        {
            if (Width <= 0 || Height <= 0) return;
            using (GraphicsPath path = Theme.RoundedRect(
                new RectangleF(0, 0, Width, Height), Theme.SF(this, 12)))
            {
                Region old = Region;
                Region = new Region(path);
                if (old != null) old.Dispose();
            }
        }

        protected override void OnResize(EventArgs e)
        {
            base.OnResize(e);
            SetRoundedRegion();
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
            Theme.DrawRoundedBorder(e.Graphics,
                new RectangleF(0.5f, 0.5f, Width - 1f, Height - 1f),
                Theme.SF(this, 12), Theme.Border, 1f);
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
