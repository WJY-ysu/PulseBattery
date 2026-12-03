using System;
using System.IO;

namespace PulseBattery.Core
{
    /// <summary>
    /// 便携优先：配置和日志默认放在 exe 同目录。
    /// 如果 exe 位于只读目录（例如 Program Files），自动回退到 %APPDATA%。
    /// </summary>
    public static class AppPaths
    {
        private static bool _initialized;
        private static string _dataDirectory;

        public static string BaseDirectory
        {
            get { return AppDomain.CurrentDomain.BaseDirectory.TrimEnd(Path.DirectorySeparatorChar); }
        }

        public static string DataDirectory
        {
            get
            {
                EnsureInitialized(null);
                return _dataDirectory;
            }
        }

        public static bool IsPortable
        {
            get
            {
                EnsureInitialized(null);
                return string.Equals(
                    Path.GetFullPath(_dataDirectory).TrimEnd(Path.DirectorySeparatorChar),
                    Path.GetFullPath(BaseDirectory).TrimEnd(Path.DirectorySeparatorChar),
                    StringComparison.OrdinalIgnoreCase);
            }
        }

        public static string ConfigPath { get { return Path.Combine(DataDirectory, "pulse.config.json"); } }
        public static string CachePath { get { return Path.Combine(DataDirectory, "pulse.cache.json"); } }
        public static string LogPath { get { return Path.Combine(DataDirectory, "pulse.log"); } }

        public static void Initialize(string overrideDataDirectory)
        {
            EnsureInitialized(overrideDataDirectory);
        }

        private static void EnsureInitialized(string overrideDataDirectory)
        {
            if (_initialized) return;

            if (!string.IsNullOrWhiteSpace(overrideDataDirectory))
            {
                _dataDirectory = Path.GetFullPath(overrideDataDirectory);
                Directory.CreateDirectory(_dataDirectory);
                _initialized = true;
                return;
            }

            string baseDir = BaseDirectory;
            try
            {
                Directory.CreateDirectory(baseDir);
                string probe = Path.Combine(baseDir, ".pulse-write-test");
                File.WriteAllText(probe, "ok");
                File.Delete(probe);
                _dataDirectory = baseDir;
            }
            catch
            {
                _dataDirectory = Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
                    "PulseBattery");
                Directory.CreateDirectory(_dataDirectory);
            }

            _initialized = true;
        }
    }
}
