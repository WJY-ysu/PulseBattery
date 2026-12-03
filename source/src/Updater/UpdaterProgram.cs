using System;
using System.Diagnostics;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Windows.Forms;

namespace PulseBattery.Updater
{
    internal static class Program
    {
        [STAThread]
        private static void Main(string[] args)
        {
            string pidText = "";
            string target = "";
            string source = "";
            string expectedHash = "";
            string backup = "";
            string logPath = "";
            for (int i = 0; i < args.Length - 1; i++)
            {
                switch (args[i])
                {
                    case "--pid": pidText = args[++i]; break;
                    case "--target": target = args[++i]; break;
                    case "--source": source = args[++i]; break;
                    case "--sha256": expectedHash = args[++i]; break;
                    case "--backup": backup = args[++i]; break;
                    case "--log": logPath = args[++i]; break;
                }
            }

            string log = string.IsNullOrEmpty(logPath)
                ? Path.Combine(Path.GetTempPath(), "PulseBatteryUpdate", "updater.log")
                : logPath;
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(log));
                Log(log, "start target=" + target + " source=" + source + " pid=" + pidText);
                if (string.IsNullOrEmpty(target) || string.IsNullOrEmpty(source) || !File.Exists(source))
                    throw new InvalidDataException("更新参数无效或新版本文件不存在");
                if (string.IsNullOrEmpty(backup)) backup = target + ".bak";

                int pid;
                if (int.TryParse(pidText, out pid) && pid > 0)
                {
                    try
                    {
                        Process process = Process.GetProcessById(pid);
                        if (!process.WaitForExit(60000))
                            throw new TimeoutException("主程序 60 秒内没有退出");
                    }
                    catch (ArgumentException)
                    {
                        // 进程已经退出。
                    }
                }

                if (!string.IsNullOrEmpty(expectedHash))
                {
                    string actual = ComputeSha256(source);
                    if (!string.Equals(actual, expectedHash, StringComparison.OrdinalIgnoreCase))
                        throw new InvalidDataException("更新包 SHA-256 校验失败");
                }

                for (int i = 0; i < 40; i++)
                {
                    try
                    {
                        using (new FileStream(target, FileMode.Open, FileAccess.ReadWrite, FileShare.None)) { }
                        break;
                    }
                    catch (IOException)
                    {
                        Thread.Sleep(250);
                    }
                }

                if (File.Exists(target)) File.Copy(target, backup, true);
                File.Copy(source, target, true);
                Log(log, "replaced target=" + target);

                ProcessStartInfo start = new ProcessStartInfo();
                start.FileName = target;
                start.WorkingDirectory = Path.GetDirectoryName(target);
                start.UseShellExecute = true;
                Process.Start(start);
                Log(log, "restarted");
                Environment.Exit(0);
            }
            catch (Exception ex)
            {
                Log(log, "ERROR " + ex);
                try
                {
                    if (!string.IsNullOrEmpty(target) && File.Exists(backup))
                        File.Copy(backup, target, true);
                }
                catch
                {
                }
                MessageBox.Show("升级失败：" + ex.Message + "\r\n\r\n日志：" + log,
                    "PulseBattery OTA", MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
        }

        private static string ComputeSha256(string path)
        {
            using (SHA256 sha = SHA256.Create())
            using (FileStream stream = File.OpenRead(path))
            {
                byte[] hash = sha.ComputeHash(stream);
                StringBuilder sb = new StringBuilder(hash.Length * 2);
                foreach (byte b in hash) sb.Append(b.ToString("x2"));
                return sb.ToString();
            }
        }

        private static void Log(string path, string message)
        {
            try
            {
                File.AppendAllText(path,
                    DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss.fff") + " " + message + Environment.NewLine,
                    Encoding.UTF8);
            }
            catch
            {
            }
        }
    }
}
