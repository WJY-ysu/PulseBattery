using System;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Reflection;
using System.Windows.Forms;

namespace PulseBattery.Setup
{
    internal static class Program
    {
        private const string ProductName = "PulseBattery";
        private const string SetupVersion = "0.1.5";
        private const string PayloadResource = "PulseBattery.Payload.exe";
        private const string UninstallerResource = "PulseBattery.Uninstaller.exe";

        [STAThread]
        private static void Main(string[] args)
        {
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);

            if (HasArg(args, "--silent"))
            {
                string path = GetArg(args, "--path");
                bool shortcut = !HasArg(args, "--no-shortcut");
                bool launch = !HasArg(args, "--no-launch");
                string error;
                bool ok = Install(path, shortcut, launch, false, out error);
                if (!ok)
                {
                    try { Console.Error.WriteLine(error); } catch { }
                    Environment.ExitCode = 1;
                }
                return;
            }

            Application.Run(new SetupForm());
        }

        private static bool HasArg(string[] args, string name)
        {
            foreach (string arg in args)
                if (string.Equals(arg, name, StringComparison.OrdinalIgnoreCase)) return true;
            return false;
        }

        private static string GetArg(string[] args, string name)
        {
            for (int i = 0; i < args.Length - 1; i++)
                if (string.Equals(args[i], name, StringComparison.OrdinalIgnoreCase))
                    return args[i + 1];
            return "";
        }

        internal static string ResolveInstallDirectory(string selected)
        {
            if (string.IsNullOrWhiteSpace(selected))
                throw new InvalidOperationException("请选择安装路径");
            string full = Path.GetFullPath(selected.Trim().Trim('"'));
            DirectoryInfo info = new DirectoryInfo(full);
            if (string.Equals(info.Name, ProductName, StringComparison.OrdinalIgnoreCase))
                return full;
            return Path.Combine(full, ProductName);
        }

        internal static bool Install(string installPath, bool createShortcut, bool launch,
            bool interactive, out string error)
        {
            error = "";
            try
            {
                if (string.IsNullOrWhiteSpace(installPath))
                    throw new InvalidOperationException("请选择安装路径");
                string selected = Path.GetFullPath(installPath.Trim().Trim('"'));
                if (File.Exists(selected))
                    throw new InvalidOperationException("安装路径指向的是文件，请选择文件夹");
                installPath = ResolveInstallDirectory(selected);
                Directory.CreateDirectory(installPath);
                string target = Path.Combine(installPath, ProductName + ".exe");

                if (interactive && File.Exists(target))
                {
                    DialogResult answer = MessageBox.Show(
                        "该目录已存在 PulseBattery.exe，是否覆盖安装？\r\n\r\n" + installPath,
                        "已存在安装", MessageBoxButtons.YesNo, MessageBoxIcon.Question);
                    if (answer != DialogResult.Yes)
                        return false;
                }

                foreach (Process process in Process.GetProcessesByName(ProductName))
                {
                    try
                    {
                        if (!process.HasExited)
                            throw new InvalidOperationException("PulseBattery 正在运行，请先退出后再安装");
                    }
                    catch (InvalidOperationException) { throw; }
                    catch { }
                }

                string temp = target + ".tmp-" + Guid.NewGuid().ToString("N");
                try
                {
                    using (Stream stream = Assembly.GetExecutingAssembly()
                        .GetManifestResourceStream(PayloadResource))
                    {
                        if (stream == null) throw new InvalidOperationException("安装包缺少主程序资源");
                        using (FileStream file = new FileStream(temp, FileMode.Create,
                            FileAccess.Write, FileShare.None))
                            stream.CopyTo(file);
                    }
                    File.Copy(temp, target, true);
                }
                finally
                {
                    try { if (File.Exists(temp)) File.Delete(temp); } catch { }
                }

                using (Stream stream = Assembly.GetExecutingAssembly()
                    .GetManifestResourceStream(UninstallerResource))
                {
                    if (stream == null) throw new InvalidOperationException("安装包缺少卸载程序资源");
                    string uninstaller = Path.Combine(installPath, "UninstallPulseBattery.exe");
                    using (FileStream file = new FileStream(uninstaller, FileMode.Create,
                        FileAccess.Write, FileShare.None))
                        stream.CopyTo(file);
                }

                if (createShortcut)
                {
                    try { CreateDesktopShortcut(target, installPath); }
                    catch (Exception ex)
                    {
                        if (interactive)
                            MessageBox.Show("主程序已安装，但创建桌面快捷方式失败：\r\n" + ex.Message,
                                "快捷方式", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                    }
                }

                if (launch)
                {
                    ProcessStartInfo start = new ProcessStartInfo();
                    start.FileName = target;
                    start.WorkingDirectory = installPath;
                    start.UseShellExecute = true;
                    Process.Start(start);
                }
                return true;
            }
            catch (Exception ex)
            {
                error = ex.Message;
                return false;
            }
        }

        internal static void CreateDesktopShortcut(string target, string workingDirectory)
        {
            string desktop = Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory);
            string link = Path.Combine(desktop, ProductName + ".lnk");
            Type shellType = Type.GetTypeFromProgID("WScript.Shell");
            if (shellType == null) throw new InvalidOperationException("系统不支持创建快捷方式");
            dynamic shell = Activator.CreateInstance(shellType);
            dynamic shortcut = shell.CreateShortcut(link);
            shortcut.TargetPath = target;
            shortcut.WorkingDirectory = workingDirectory;
            shortcut.IconLocation = target + ",0";
            shortcut.Description = "PulseBattery 外设电量";
            shortcut.Save();
        }

        internal sealed class SetupForm : Form
        {
            private readonly TextBox _path;
            private readonly Label _actual;
            private readonly Label _uninstallInfo;
            private readonly CheckBox _shortcut;
            private readonly CheckBox _launch;
            private readonly Button _install;
            private readonly Label _status;

            public SetupForm()
            {
                Text = "PulseBattery 安装程序";
                AutoScaleMode = AutoScaleMode.None;
                FormBorderStyle = FormBorderStyle.FixedDialog;
                StartPosition = FormStartPosition.CenterScreen;
                MaximizeBox = false;
                MinimizeBox = false;
                ShowIcon = true;
                ClientSize = new Size(640, 370);
                Font = new Font("Microsoft YaHei UI", 9f);
                BackColor = Color.FromArgb(247, 249, 252);
                ForeColor = Color.FromArgb(28, 35, 45);
                try { Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath); } catch { }

                Label title = new Label();
                title.Text = "PulseBattery";
                title.Font = new Font("Microsoft YaHei UI", 20f, FontStyle.Bold);
                title.ForeColor = Color.FromArgb(28, 35, 45);
                title.AutoSize = true;
                title.Location = new Point(28, 22);
                Controls.Add(title);

                Label subtitle = new Label();
                subtitle.Text = "轻量外设电量检测 · 安装程序 " + SetupVersion;
                subtitle.ForeColor = Color.FromArgb(100, 110, 124);
                subtitle.AutoSize = true;
                subtitle.Location = new Point(31, 68);
                Controls.Add(subtitle);

                Label pathLabel = new Label();
                pathLabel.Text = "安装位置（会在其中创建独立的 PulseBattery 文件夹）";
                pathLabel.AutoSize = true;
                pathLabel.Location = new Point(31, 112);
                Controls.Add(pathLabel);

                _path = new TextBox();
                _path.Text = Path.Combine(Environment.GetFolderPath(
                    Environment.SpecialFolder.LocalApplicationData), "Programs");
                _path.Location = new Point(31, 136);
                _path.Size = new Size(480, 28);
                Controls.Add(_path);

                _actual = new Label();
                _actual.AutoSize = false;
                _actual.ForeColor = Color.FromArgb(90, 105, 120);
                _actual.Location = new Point(31, 166);
                _actual.Size = new Size(578, 18);
                Controls.Add(_actual);

                _uninstallInfo = new Label();
                _uninstallInfo.AutoSize = false;
                _uninstallInfo.ForeColor = Color.FromArgb(90, 105, 120);
                _uninstallInfo.Location = new Point(31, 185);
                _uninstallInfo.Size = new Size(578, 18);
                Controls.Add(_uninstallInfo);
                _path.TextChanged += delegate { UpdateActualPath(); };

                Button browse = new Button();
                browse.Text = "浏览…";
                browse.Location = new Point(522, 135);
                browse.Size = new Size(86, 30);
                browse.Click += delegate
                {
                    using (FolderBrowserDialog dialog = new FolderBrowserDialog())
                    {
                        dialog.Description = "选择安装位置，安装程序会在其中创建 PulseBattery 文件夹";
                        dialog.ShowNewFolderButton = true;
                        dialog.SelectedPath = _path.Text;
                        if (dialog.ShowDialog(this) == DialogResult.OK)
                            _path.Text = dialog.SelectedPath;
                    }
                };
                Controls.Add(browse);
                UpdateActualPath();

                _shortcut = new CheckBox();
                _shortcut.Text = "创建桌面快捷方式";
                _shortcut.Checked = true;
                _shortcut.AutoSize = true;
                _shortcut.Location = new Point(31, 210);
                Controls.Add(_shortcut);

                _launch = new CheckBox();
                _launch.Text = "安装完成后启动 PulseBattery";
                _launch.Checked = true;
                _launch.AutoSize = true;
                _launch.Location = new Point(31, 236);
                Controls.Add(_launch);

                Label note = new Label();
                note.Text = "默认安装到当前用户目录，不需要管理员权限；也可以选择其他可写目录。\r\n"
                    + "本软件及安装程序由 AI 生成，请自行审查后使用。";
                note.ForeColor = Color.FromArgb(100, 110, 124);
                note.AutoSize = false;
                note.Location = new Point(31, 264);
                note.Size = new Size(578, 38);
                Controls.Add(note);

                _install = new Button();
                _install.Text = "安装";
                _install.Location = new Point(414, 312);
                _install.Size = new Size(92, 34);
                _install.Click += delegate { DoInstall(); };
                Controls.Add(_install);

                Button cancel = new Button();
                cancel.Text = "取消";
                cancel.Location = new Point(516, 312);
                cancel.Size = new Size(92, 34);
                cancel.Click += delegate { Close(); };
                Controls.Add(cancel);

                _status = new Label();
                _status.Text = "选择安装位置后点击“安装”。";
                _status.ForeColor = Color.FromArgb(100, 110, 124);
                _status.AutoSize = false;
                _status.Location = new Point(31, 318);
                _status.Size = new Size(370, 24);
                Controls.Add(_status);

                AcceptButton = _install;
                CancelButton = cancel;
            }

            private void UpdateActualPath()
            {
                try
                {
                    string actual = Program.ResolveInstallDirectory(_path.Text);
                    _actual.Text = "实际安装到：" + actual;
                    _uninstallInfo.Text = "卸载程序：" + Path.Combine(actual, "UninstallPulseBattery.exe");
                }
                catch
                {
                    _actual.Text = "实际安装到：请输入有效的文件夹路径";
                    _uninstallInfo.Text = "卸载程序：安装后位于安装目录下";
                }
            }

            private void DoInstall()
            {
                string actual;
                try { actual = Program.ResolveInstallDirectory(_path.Text); }
                catch (Exception ex)
                {
                    MessageBox.Show(this, ex.Message, "安装路径", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                    return;
                }

                _install.Enabled = false;
                _status.Text = "正在安装…";
                UseWaitCursor = true;
                string error;
                bool ok = Program.Install(_path.Text, _shortcut.Checked, _launch.Checked, true, out error);
                UseWaitCursor = false;
                _install.Enabled = true;
                if (!ok)
                {
                    _status.Text = "安装未完成";
                    if (!string.IsNullOrEmpty(error))
                        MessageBox.Show(this, error, "安装失败", MessageBoxButtons.OK, MessageBoxIcon.Error);
                    return;
                }
                MessageBox.Show(this, "PulseBattery 安装完成。\r\n\r\n安装位置：\r\n" + actual
                    + "\r\n\r\n卸载程序：\r\n" + Path.Combine(actual, "UninstallPulseBattery.exe"),
                    "安装完成", MessageBoxButtons.OK, MessageBoxIcon.Information);
                Close();
            }
        }
    }
}
