using System;
using System.IO;
using System.Text;

namespace PulseBattery.Core
{
    public static class Logger
    {
        private static readonly object Gate = new object();
        private static bool _initialized;

        public static void Initialize()
        {
            lock (Gate)
            {
                if (_initialized) return;
                _initialized = true;
                try
                {
                    Directory.CreateDirectory(AppPaths.DataDirectory);
                    RotateIfNeeded();
                    WriteRaw("INFO", "应用启动 v" + AppInfo.Version + " · " + AppInfo.Architecture);
                }
                catch
                {
                }
            }
        }

        public static void Info(string message) { Write("INFO", message); }
        public static void Warn(string message) { Write("WARN", message); }
        public static void Error(string message) { Write("ERROR", message); }

        public static void Error(string message, Exception ex)
        {
            if (ex == null)
            {
                Error(message);
                return;
            }
            Error(message + " | " + ex.GetType().Name + ": " + ex.Message);
        }

        private static void Write(string level, string message)
        {
            lock (Gate)
            {
                if (!_initialized) Initialize();
                try
                {
                    RotateIfNeeded();
                    WriteRaw(level, message);
                }
                catch
                {
                }
            }
        }

        private static void RotateIfNeeded()
        {
            try
            {
                FileInfo fi = new FileInfo(AppPaths.LogPath);
                if (fi.Exists && fi.Length > 512 * 1024)
                {
                    string old = AppPaths.LogPath + ".1";
                    if (File.Exists(old)) File.Delete(old);
                    File.Move(AppPaths.LogPath, old);
                }
            }
            catch
            {
            }
        }

        private static void WriteRaw(string level, string message)
        {
            string line = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss.fff") + " [" + level + "] " + message + Environment.NewLine;
            File.AppendAllText(AppPaths.LogPath, line, Encoding.UTF8);
        }
    }
}
