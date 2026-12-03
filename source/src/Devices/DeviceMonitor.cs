using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;

namespace PulseBattery.Core
{
    internal static class DeviceCacheStore
    {
        public static DeviceCacheFile Load()
        {
            try
            {
                if (!File.Exists(AppPaths.CachePath)) return new DeviceCacheFile();
                DeviceCacheFile file = JsonUtil.Deserialize<DeviceCacheFile>(File.ReadAllText(AppPaths.CachePath));
                if (file == null || file.Devices == null)
                    return new DeviceCacheFile();
                return file;
            }
            catch (Exception ex)
            {
                Logger.Warn("设备缓存读取失败: " + ex.Message);
                return new DeviceCacheFile();
            }
        }

        public static void Save(DeviceCacheFile file)
        {
            try
            {
                if (file == null) return;
                DateTime cutoff = DateTime.UtcNow.AddDays(-30);
                var trimmed = new Dictionary<string, CachedDevice>(StringComparer.OrdinalIgnoreCase);
                foreach (KeyValuePair<string, CachedDevice> pair in file.Devices)
                {
                    if (pair.Value == null || string.IsNullOrEmpty(pair.Key)) continue;
                    if (pair.Value.UpdatedUtc < cutoff) continue;
                    trimmed[pair.Key] = pair.Value;
                }

                if (trimmed.Count > 60)
                {
                    var newest = trimmed.OrderByDescending(p => p.Value.UpdatedUtc).Take(60);
                    trimmed = newest.ToDictionary(p => p.Key, p => p.Value, StringComparer.OrdinalIgnoreCase);
                }

                file.Devices = trimmed;
                file.SavedUtc = DateTime.UtcNow;
                File.WriteAllText(AppPaths.CachePath, JsonUtil.SerializePretty(file));
            }
            catch (Exception ex)
            {
                Logger.Warn("设备缓存写入失败: " + ex.Message);
            }
        }
    }

    public sealed class DeviceMonitor : IDisposable
    {
        private readonly object _configLock = new object();
        private readonly AutoResetEvent _wake = new AutoResetEvent(false);
        private readonly ManualResetEvent _stopEvent = new ManualResetEvent(false);
        private readonly BluetoothScanner _bluetooth = new BluetoothScanner();
        private readonly DeviceCacheFile _cache;
        private readonly bool _demo;
        private AppConfig _config;
        private Thread _thread;
        private volatile bool _stop;
        private volatile bool _forceRefresh;
        private int _intervalMs;
        private DateTime _lastCacheSaveUtc = DateTime.MinValue;
        private bool _disposed;

        public event EventHandler<DeviceSnapshot> Updated;

        public DeviceMonitor(AppConfig config, bool demo)
        {
            _config = config;
            _demo = demo;
            _cache = DeviceCacheStore.Load();
            _intervalMs = Math.Max(15, config.RefreshSeconds) * 1000;
        }

        public void Start()
        {
            if (_thread != null) return;
            _thread = new Thread(Loop);
            _thread.IsBackground = true;
            _thread.Name = "PulseBattery.Monitor";
            _thread.Priority = ThreadPriority.BelowNormal;
            _thread.Start();
        }

        public void UpdateConfig(AppConfig config)
        {
            if (config == null) return;
            lock (_configLock)
            {
                _config = config;
                _intervalMs = Math.Max(15, config.RefreshSeconds) * 1000;
            }
            RequestRefresh(false);
        }

        public void RequestRefresh(bool force)
        {
            if (force) _forceRefresh = true;
            try { _wake.Set(); }
            catch (ObjectDisposedException) { }
        }

        public DeviceSnapshot ScanOnce(bool force, bool includeCacheOnly)
        {
            Stopwatch watch = Stopwatch.StartNew();
            DeviceSnapshot snapshot = new DeviceSnapshot();
            snapshot.DemoMode = _demo;
            List<string> errors = new List<string>();
            AppConfig cfg;
            lock (_configLock) cfg = _config;

            if (_demo)
            {
                snapshot.Devices = DemoDevices();
                snapshot.ScannedUtc = DateTime.UtcNow;
                snapshot.Error = "";
                return snapshot;
            }

            try
            {
                List<PeripheralDevice> bluetooth = _bluetooth.Scan(force);
                snapshot.Devices.AddRange(bluetooth);
            }
            catch (Exception ex)
            {
                errors.Add("蓝牙: " + ex.Message);
                Logger.Error("蓝牙扫描异常", ex);
            }

            try
            {
                List<PeripheralDevice> hid = HidScanner.Scan(force);
                snapshot.Devices.AddRange(hid);
            }
            catch (Exception ex)
            {
                errors.Add("2.4G/HID: " + ex.Message);
                Logger.Error("HID 扫描异常", ex);
            }

            try
            {
                ManualScanService.ApplyManualDevices(snapshot.Devices, cfg.ManualDevices);
            }
            catch (Exception ex)
            {
                errors.Add("手动设备: " + ex.Message);
                Logger.Error("手动设备状态扫描异常", ex);
            }

            ApplyPreferences(snapshot.Devices, cfg);
            FillFromCache(snapshot.Devices);

            if (includeCacheOnly && cfg.ShowOffline)
                AddOfflineCacheDevices(snapshot.Devices, cfg);

            snapshot.Devices = snapshot.Devices
                .GroupBy(d => d.Key, StringComparer.OrdinalIgnoreCase)
                .Select(g => g.First())
                .OrderBy(d => d.Order)
                .ThenByDescending(d => d.Connected)
                .ThenByDescending(d => d.Battery.HasValue)
                .ThenBy(d => d.DisplayName, StringComparer.CurrentCultureIgnoreCase)
                .ToList();

            snapshot.ScannedUtc = DateTime.UtcNow;
            snapshot.Error = string.Join("；", errors);
            UpdateCache(snapshot.Devices);
            watch.Stop();
            Logger.Info("扫描完成: " + snapshot.Devices.Count + " 个设备, 耗时 " + watch.ElapsedMilliseconds + "ms");
            return snapshot;
        }

        private void Loop()
        {
            while (!_stop)
            {
                try
                {
                    bool force = _forceRefresh;
                    _forceRefresh = false;
                    DeviceSnapshot snapshot = ScanOnce(force, true);
                    EventHandler<DeviceSnapshot> handler = Updated;
                    if (handler != null && !_stop)
                    {
                        try { handler(this, snapshot); }
                        catch (Exception ex) { Logger.Warn("UI 更新异常: " + ex.Message); }
                    }
                }
                catch (Exception ex)
                {
                    Logger.Error("监控循环异常", ex);
                }

                if (_stop) break;
                try
                {
                    WaitHandle.WaitAny(new WaitHandle[] { _wake, _stopEvent }, _intervalMs);
                    _wake.Reset();
                }
                catch (ObjectDisposedException)
                {
                    break;
                }
            }
        }

        private void ApplyPreferences(List<PeripheralDevice> devices, AppConfig cfg)
        {
            lock (_configLock)
            {
                for (int i = 0; i < devices.Count; i++)
                {
                    DevicePreference pref = cfg.GetPreference(devices[i].Key, true);
                    if (pref == null) continue;
                    devices[i].Alias = pref.Alias ?? "";
                    devices[i].Hidden = pref.Hidden;
                    devices[i].Order = pref.Order;
                }
            }
        }

        private void FillFromCache(List<PeripheralDevice> devices)
        {
            foreach (PeripheralDevice device in devices)
            {
                if (device.Transport == TransportKind.Bluetooth) continue;
                if (device.Connected || device.Battery.HasValue) continue;
                CachedDevice cached;
                if (_cache.Devices.TryGetValue(device.Key, out cached)
                    && cached.Battery.HasValue
                    && cached.UpdatedUtc > DateTime.UtcNow.AddDays(-30))
                {
                    device.Battery = cached.Battery;
                    device.Millivolts = cached.Millivolts;
                    device.Estimated = cached.Estimated;
                    device.UpdatedUtc = cached.UpdatedUtc;
                    device.Source = "上次记录";
                    device.State = BatteryState.Offline;
                }
            }
        }

        private void AddOfflineCacheDevices(List<PeripheralDevice> devices, AppConfig cfg)
        {
            HashSet<string> present = new HashSet<string>(devices.Select(d => d.Key), StringComparer.OrdinalIgnoreCase);
            foreach (KeyValuePair<string, CachedDevice> pair in _cache.Devices)
            {
                if (present.Contains(pair.Key)) continue;
                CachedDevice cached = pair.Value;
                if (cached == null || !cached.Battery.HasValue) continue;
                if (cached.Transport == TransportKind.Bluetooth) continue;
                if (cached.UpdatedUtc < DateTime.UtcNow.AddDays(-30)) continue;

                PeripheralDevice device = new PeripheralDevice();
                device.Key = pair.Key;
                device.Name = string.IsNullOrEmpty(cached.Name) ? "离线外设" : cached.Name;
                device.Detail = string.IsNullOrEmpty(cached.Detail) ? "离线" : cached.Detail + " · 离线";
                device.Address = cached.Address ?? "";
                device.Transport = cached.Transport;
                device.Kind = cached.Kind;
                device.Battery = cached.Battery;
                device.Millivolts = cached.Millivolts;
                device.Estimated = cached.Estimated;
                device.Source = "上次记录";
                device.UpdatedUtc = cached.UpdatedUtc;
                device.Connected = false;
                device.State = BatteryState.Offline;
                lock (_configLock)
                {
                    DevicePreference pref = cfg.GetPreference(device.Key, true);
                    if (pref != null)
                    {
                        device.Alias = pref.Alias ?? "";
                        device.Hidden = pref.Hidden;
                        device.Order = pref.Order;
                    }
                }
                devices.Add(device);
            }
        }

        private void UpdateCache(List<PeripheralDevice> devices)
        {
            foreach (PeripheralDevice device in devices)
            {
                if (device.IsDemo || string.IsNullOrEmpty(device.Key)) continue;
                CachedDevice cached = new CachedDevice();
                cached.Key = device.Key;
                cached.Name = device.Name;
                cached.Detail = device.Detail;
                cached.Address = device.Address;
                cached.Transport = device.Transport;
                cached.Kind = device.Kind;
                cached.Battery = device.Battery;
                cached.Millivolts = device.Millivolts;
                cached.State = device.State;
                cached.Estimated = device.Estimated;
                cached.Source = device.Source;
                cached.UpdatedUtc = device.UpdatedUtc;
                _cache.Devices[device.Key] = cached;
            }

            if (_lastCacheSaveUtc == DateTime.MinValue || DateTime.UtcNow - _lastCacheSaveUtc > TimeSpan.FromMinutes(5))
            {
                DeviceCacheStore.Save(_cache);
                _lastCacheSaveUtc = DateTime.UtcNow;
            }
        }

        private static List<PeripheralDevice> DemoDevices()
        {
            List<PeripheralDevice> list = new List<PeripheralDevice>();

            PeripheralDevice mouse = new PeripheralDevice();
            mouse.Key = "demo:mx-master";
            mouse.Name = "MX Master 4";
            mouse.Detail = "USB Receiver · HID++ 2.0";
            mouse.Transport = TransportKind.Usb24G;
            mouse.Kind = DeviceKind.Mouse;
            mouse.Battery = 78;
            mouse.State = BatteryState.Discharging;
            mouse.Connected = true;
            mouse.Source = "演示数据";
            mouse.Order = 1000;
            mouse.UpdatedUtc = DateTime.UtcNow;
            mouse.IsDemo = true;
            list.Add(mouse);

            PeripheralDevice keyboard = new PeripheralDevice();
            keyboard.Key = "demo:keychron";
            keyboard.Name = "Keychron K8 Pro";
            keyboard.Detail = "Bluetooth LE";
            keyboard.Transport = TransportKind.Bluetooth;
            keyboard.Kind = DeviceKind.Keyboard;
            keyboard.Battery = 64;
            keyboard.State = BatteryState.Charging;
            keyboard.Connected = true;
            keyboard.Source = "演示数据";
            keyboard.Order = 1001;
            keyboard.UpdatedUtc = DateTime.UtcNow.AddMinutes(-2);
            keyboard.IsDemo = true;
            list.Add(keyboard);

            PeripheralDevice headset = new PeripheralDevice();
            headset.Key = "demo:sony";
            headset.Name = "WH-1000XM5";
            headset.Detail = "Bluetooth 经典";
            headset.Transport = TransportKind.Bluetooth;
            headset.Kind = DeviceKind.Headset;
            headset.Battery = 31;
            headset.State = BatteryState.Discharging;
            headset.Connected = true;
            headset.Source = "演示数据";
            headset.Order = 1002;
            headset.UpdatedUtc = DateTime.UtcNow.AddMinutes(-8);
            headset.IsDemo = true;
            list.Add(headset);

            PeripheralDevice gamepad = new PeripheralDevice();
            gamepad.Key = "demo:viper";
            gamepad.Name = "Viper V3 Pro";
            gamepad.Detail = "USB Receiver · 标准 HID 电量";
            gamepad.Transport = TransportKind.Usb24G;
            gamepad.Kind = DeviceKind.Gamepad;
            gamepad.Battery = 12;
            gamepad.State = BatteryState.Offline;
            gamepad.Connected = false;
            gamepad.Source = "演示数据";
            gamepad.Order = 1003;
            gamepad.UpdatedUtc = DateTime.UtcNow.AddHours(-2);
            gamepad.IsDemo = true;
            list.Add(gamepad);

            return list;
        }

        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            _stop = true;
            try { _stopEvent.Set(); } catch { }
            try { _wake.Set(); } catch { }
            try
            {
                if (_thread != null && !_thread.Join(4000))
                    Logger.Warn("监控线程未在 4 秒内退出");
            }
            catch { }
            DeviceCacheStore.Save(_cache);
            _wake.Close();
            _stopEvent.Close();
        }
    }
}
