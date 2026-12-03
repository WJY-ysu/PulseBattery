using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace PulseBattery.Core
{
    public sealed class DevicePreference
    {
        public string Key { get; set; }
        public string Alias { get; set; }
        public bool Hidden { get; set; }
        public int Order { get; set; }

        public DevicePreference()
        {
            Key = "";
            Alias = "";
            Order = 1000;
        }
    }

    /// <summary>
    /// 用户手动加入检测范围的设备。即使没有电量通道，也会持久化，
    /// 之后只跟踪在线/离线，电量显示“无法检测”。
    /// </summary>
    public sealed class ManualDeviceConfig
    {
        public string Id { get; set; }
        public string Name { get; set; }
        public TransportKind Transport { get; set; }
        public string Address { get; set; }
        public int VendorId { get; set; }
        public int ProductId { get; set; }

        public ManualDeviceConfig()
        {
            Id = "";
            Name = "";
            Address = "";
        }
    }

    public sealed class AppConfig
    {
        public int SchemaVersion { get; set; }
        public int WindowX { get; set; }
        public int WindowY { get; set; }
        public int WindowWidth { get; set; }
        public int WindowHeight { get; set; }
        public bool HasWindowPosition { get; set; }
        public bool TopMost { get; set; }
        public bool BottomMost { get; set; }
        public bool LockPosition { get; set; }
        public bool StartWithWindows { get; set; }
        public bool StartInTray { get; set; }
        public bool CloseToTray { get; set; }
        public int RefreshSeconds { get; set; }
        public int Columns { get; set; }
        public bool CompactCards { get; set; }
        public bool MinimalMode { get; set; }
        public bool MinimalHorizontal { get; set; }
        public int OpacityPercent { get; set; }
        public bool ShowOffline { get; set; }
        public bool ShowNoBattery { get; set; }
        public int LowBatteryThreshold { get; set; }
        public bool NotifyLowBattery { get; set; }
        public bool UpdatesEnabled { get; set; }
        public string UpdateManifestUrl { get; set; }
        public List<DevicePreference> Devices { get; set; }
        public List<ManualDeviceConfig> ManualDevices { get; set; }

        public AppConfig()
        {
            SchemaVersion = 1;
            WindowX = 0;
            WindowY = 0;
            WindowWidth = 360;
            WindowHeight = 520;
            HasWindowPosition = false;
            TopMost = true;
            BottomMost = false;
            LockPosition = false;
            StartWithWindows = false;
            StartInTray = false;
            CloseToTray = false;
            RefreshSeconds = 60;
            Columns = 1;
            CompactCards = false;
            MinimalMode = false;
            MinimalHorizontal = true;
            OpacityPercent = 98;
            ShowOffline = true;
            ShowNoBattery = false;
            LowBatteryThreshold = 20;
            NotifyLowBattery = true;
            UpdatesEnabled = false;
            UpdateManifestUrl = AppInfo.UpdateManifestUrl;
            Devices = new List<DevicePreference>();
            ManualDevices = new List<ManualDeviceConfig>();
        }

        public DevicePreference GetPreference(string key, bool create)
        {
            DevicePreference pref = Devices.FirstOrDefault(p => string.Equals(p.Key, key, StringComparison.OrdinalIgnoreCase));
            if (pref == null && create)
            {
                pref = new DevicePreference();
                pref.Key = key;
                pref.Order = Devices.Count + 1000;
                Devices.Add(pref);
            }
            return pref;
        }

        public void Normalize()
        {
            if (SchemaVersion < 1) SchemaVersion = 1;
            if (WindowWidth < 280) WindowWidth = 360;
            if (WindowHeight < 220) WindowHeight = 460;
            if (WindowWidth > 2000) WindowWidth = 2000;
            if (WindowHeight > 2000) WindowHeight = 2000;
            if (RefreshSeconds < 15) RefreshSeconds = 60;
            if (RefreshSeconds > 3600) RefreshSeconds = 3600;
            if (Columns < 1) Columns = 1;
            if (Columns > 3) Columns = 3;
            if (OpacityPercent < 70) OpacityPercent = 70;
            if (OpacityPercent > 100) OpacityPercent = 100;
            if (TopMost) BottomMost = false;
            if (LowBatteryThreshold < 1) LowBatteryThreshold = 1;
            if (LowBatteryThreshold > 99) LowBatteryThreshold = 99;
            if (Devices == null) Devices = new List<DevicePreference>();
            if (ManualDevices == null) ManualDevices = new List<ManualDeviceConfig>();

            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var cleaned = new List<DevicePreference>();
            foreach (DevicePreference pref in Devices)
            {
                if (pref == null || string.IsNullOrWhiteSpace(pref.Key)) continue;
                if (!seen.Add(pref.Key)) continue;
                if (pref.Alias == null) pref.Alias = "";
                if (pref.Order <= 0) pref.Order = cleaned.Count + 1000;
                cleaned.Add(pref);
            }
            Devices = cleaned;

            var manualSeen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var manualCleaned = new List<ManualDeviceConfig>();
            foreach (ManualDeviceConfig manual in ManualDevices)
            {
                if (manual == null) continue;
                if (string.IsNullOrWhiteSpace(manual.Name)) manual.Name = "未命名设备";
                if (string.IsNullOrWhiteSpace(manual.Id))
                    manual.Id = manual.Transport == TransportKind.Bluetooth
                        ? "bt:" + manual.Address.ToUpperInvariant()
                        : string.Format("usb:{0:X4}:{1:X4}", manual.VendorId, manual.ProductId);
                if (!manualSeen.Add(manual.Id)) continue;
                manualCleaned.Add(manual);
            }
            ManualDevices = manualCleaned;

            UpdateManifestUrl = AppInfo.UpdateManifestUrl;
        }

        public static AppConfig Load(string path)
        {
            if (!File.Exists(path))
            {
                AppConfig fresh = new AppConfig();
                fresh.Normalize();
                return fresh;
            }

            try
            {
                AppConfig cfg = JsonUtil.Deserialize<AppConfig>(File.ReadAllText(path));
                if (cfg == null) throw new InvalidDataException("配置文件内容为空");
                cfg.Normalize();
                return cfg;
            }
            catch (Exception ex)
            {
                Logger.Warn("配置读取失败，已使用默认配置: " + ex.Message);
                try
                {
                    File.Copy(path, path + ".broken", true);
                }
                catch
                {
                }
                AppConfig fallback = new AppConfig();
                fallback.Normalize();
                return fallback;
            }
        }

        public void Save(string path)
        {
            Normalize();
            string dir = Path.GetDirectoryName(path);
            if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
            string tmp = path + ".tmp";
            File.WriteAllText(tmp, JsonUtil.SerializePretty(this));
            if (File.Exists(path))
            {
                try
                {
                    File.Replace(tmp, path, path + ".bak", true);
                }
                catch
                {
                    File.Copy(tmp, path, true);
                    File.Delete(tmp);
                }
            }
            else
            {
                File.Move(tmp, path);
            }
        }

        public AppConfig Clone()
        {
            return JsonUtil.Deserialize<AppConfig>(JsonUtil.Serialize(this));
        }
    }
}
