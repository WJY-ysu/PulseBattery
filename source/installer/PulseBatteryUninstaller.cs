using System;
using System.Diagnostics;
using System.IO;
using System.Windows.Forms;

namespace PulseBattery.Uninstaller
{
    internal static class Program
    {
        [STAThread]
        private static void Main(string[] args)
        {
            bool silent = HasArg(args, "--silent");
            string appDir = Path.GetDirectoryName(Application.ExecutablePath);
            string uninstaller = Application.ExecutablePath;
            string appExe = Path.Combine(appDir, "PulseBattery.exe");

            if (!silent)
            {
                DialogResult answer = MessageBox.Show(
                    "确定要卸载 PulseBattery 吗？\r\n\r\n"
                    + "安装目录：" + appDir + "\r\n"
                    + "桌面快捷方式也会被删除。",
                    "卸载 PulseBattery", MessageBoxButtons.YesNo, MessageBoxIcon.Warning);
                if (answer != DialogResult.Yes) return;
            }

            try
            {
                foreach (Process process in Process.GetProcessesByName("PulseBattery"))
                {
                    try
                    {
                        if (!process.HasExited)
                        {
                            process.Kill();
                            process.WaitForExit(5000);
                        }
                    }
                    catch
                    {
                    }
                }

                string desktop = Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory);
                string shortcut = Path.Combine(desktop, "PulseBattery.lnk");
                try { if (File.Exists(shortcut)) File.Delete(shortcut); }
                catch { }

                TryDelete(appExe);
                TryDelete(Path.Combine(appDir, "pulse.config.json"));
                TryDelete(Path.Combine(appDir, "pulse.config.json.bak"));
                TryDelete(Path.Combine(appDir, "pulse.cache.json"));
                TryDelete(Path.Combine(appDir, "pulse.log"));
                try
                {
                    string updates = Path.Combine(appDir, "updates");
                    if (Directory.Exists(updates)) Directory.Delete(updates, true);
                }
                catch { }

                string root = Path.GetPathRoot(appDir);
                bool isRoot = string.Equals(appDir.TrimEnd('\\'),
                    (root ?? "").TrimEnd('\\'), StringComparison.OrdinalIgnoreCase);

                string command = "/c ping 127.0.0.1 -n 4 >nul & del /f /q \"" + uninstaller + "\"";
                if (!isRoot)
                    command += " & rmdir /s /q \"" + appDir + "\"";
                ProcessStartInfo cleanup = new ProcessStartInfo();
                cleanup.FileName = "cmd.exe";
                cleanup.Arguments = command;
                cleanup.UseShellExecute = false;
                cleanup.CreateNoWindow = true;
                Process.Start(cleanup);

                if (!silent)
                {
                    MessageBox.Show("PulseBattery 已卸载。\r\n\r\n安装目录将在几秒后自动删除。",
                        "卸载完成", MessageBoxButtons.OK, MessageBoxIcon.Information);
                }
            }
            catch (Exception ex)
            {
                if (!silent)
                    MessageBox.Show("卸载失败：" + ex.Message, "卸载 PulseBattery",
                        MessageBoxButtons.OK, MessageBoxIcon.Error);
                Environment.ExitCode = 1;
            }
        }

        private static void TryDelete(string path)
        {
            try { if (File.Exists(path)) File.Delete(path); }
            catch { }
        }

        private static bool HasArg(string[] args, string name)
        {
            foreach (string arg in args)
                if (string.Equals(arg, name, StringComparison.OrdinalIgnoreCase)) return true;
            return false;
        }
    }
}
