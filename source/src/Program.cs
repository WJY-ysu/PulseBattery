using System;
using System.IO;
using System.Net;
using System.Threading;
using System.Windows.Forms;
using PulseBattery.Core;
using PulseBattery.UI;

namespace PulseBattery
{
    internal static class Program
    {
        [STAThread]
        private static void Main(string[] args)
        {
            bool demo = HasArg(args, "--demo");
            bool startHidden = HasArg(args, "--tray") || HasArg(args, "--autostart");
            string dataDir = GetArgValue(args, "--data-dir=");

            AppPaths.Initialize(dataDir);
            Logger.Initialize();
            ServicePointManager.SecurityProtocol = SecurityProtocolType.Tls12;

            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);

            if (HasArg(args, "--probe"))
            {
                RunProbe(demo);
                return;
            }
            if (HasArg(args, "--hid-dump"))
            {
                RunHidDump();
                return;
            }

            if (HasArg(args, "--reset-config"))
            {
                try
                {
                    if (File.Exists(AppPaths.ConfigPath)) File.Delete(AppPaths.ConfigPath);
                    if (File.Exists(AppPaths.CachePath)) File.Delete(AppPaths.CachePath);
                    Logger.Info("已按命令行要求重置配置");
                }
                catch (Exception ex)
                {
                    Logger.Warn("重置配置失败: " + ex.Message);
                }
            }

            bool created;
            using (Mutex mutex = new Mutex(true, AppInfo.MutexName, out created))
            {
                if (!created)
                {
                    ActivateExistingWindow();
                    return;
                }

                Application.ThreadException += delegate(object sender, ThreadExceptionEventArgs e)
                {
                    Logger.Error("UI 线程异常", e.Exception);
                    try
                    {
                        MessageBox.Show("发生错误：" + e.Exception.Message + "\r\n日志：" + AppPaths.LogPath,
                            "Pulse", MessageBoxButtons.OK, MessageBoxIcon.Error);
                    }
                    catch { }
                };
                AppDomain.CurrentDomain.UnhandledException += delegate(object sender, UnhandledExceptionEventArgs e)
                {
                    Logger.Error("未处理异常: " + (e.ExceptionObject == null ? "unknown" : e.ExceptionObject.ToString()));
                };

                AppConfig config = AppConfig.Load(AppPaths.ConfigPath);
                try
                {
                    if (!File.Exists(AppPaths.ConfigPath)) config.Save(AppPaths.ConfigPath);
                }
                catch (Exception ex)
                {
                    Logger.Warn("首次配置写入失败: " + ex.Message);
                }

                using (MainForm form = new MainForm(config, demo, startHidden))
                {
                    Application.Run(form);
                }

                try { mutex.ReleaseMutex(); }
                catch { }
            }
        }

        private static void RunProbe(bool demo)
        {
            try
            {
                AppConfig config = AppConfig.Load(AppPaths.ConfigPath);
                config.RefreshSeconds = 60;
                using (DeviceMonitor monitor = new DeviceMonitor(config, demo))
                {
                    DeviceSnapshot snapshot = monitor.ScanOnce(true, false);
                    string path = Path.Combine(AppPaths.DataDirectory, "probe.json");
                    File.WriteAllText(path, JsonUtil.SerializePretty(snapshot));
                    Logger.Info("Probe 完成，输出: " + path + "，设备数: " + snapshot.Devices.Count);
                }
            }
            catch (Exception ex)
            {
                Logger.Error("Probe 失败", ex);
            }
        }

        private static void RunHidDump()
        {
            try
            {
                var dump = HidScanner.DumpInterfaces();
                string path = Path.Combine(AppPaths.DataDirectory, "hid-dump.json");
                File.WriteAllText(path, JsonUtil.SerializePretty(dump));
                Logger.Info("HID Dump 完成，输出: " + path + "，接口数: " + dump.Count);
            }
            catch (Exception ex)
            {
                Logger.Error("HID Dump 失败", ex);
            }
        }

        private static void ActivateExistingWindow()
        {
            int message = NativeMethods.RegisterWindowMessage(AppInfo.ShowMessageName);
            for (int i = 0; i < 10; i++)
            {
                IntPtr hwnd = NativeMethods.FindWindow(null, AppInfo.DisplayName);
                if (hwnd != IntPtr.Zero)
                {
                    if (NativeMethods.IsIconic(hwnd)) NativeMethods.ShowWindow(hwnd, 9);
                    NativeMethods.PostMessage(hwnd, message, IntPtr.Zero, IntPtr.Zero);
                    NativeMethods.SetForegroundWindow(hwnd);
                    return;
                }
                Thread.Sleep(200);
            }
        }

        private static bool HasArg(string[] args, string value)
        {
            foreach (string arg in args)
                if (string.Equals(arg, value, StringComparison.OrdinalIgnoreCase)) return true;
            return false;
        }

        private static string GetArgValue(string[] args, string prefix)
        {
            foreach (string arg in args)
            {
                if (arg != null && arg.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
                    return arg.Substring(prefix.Length).Trim('"');
            }
            return null;
        }
    }
}
