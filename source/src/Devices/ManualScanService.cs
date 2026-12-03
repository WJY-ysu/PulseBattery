using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Threading.Tasks;
using Windows.Devices.Bluetooth;

namespace PulseBattery.Core
{
    internal sealed class ManualScanCandidate
    {
        public string Id { get; set; }
        public string Name { get; set; }
        public string Address { get; set; }
        public TransportKind Transport { get; set; }
        public int VendorId { get; set; }
        public int ProductId { get; set; }
        public bool Connected { get; set; }
        public int? Battery { get; set; }
        public bool AlreadyManual { get; set; }

        public string StatusText
        {
            get { return Connected ? "在线" : "未连接"; }
        }

        public string BatteryText
        {
            get { return Battery.HasValue ? Battery.Value + "%" : "无法检测"; }
        }

        public string TypeText
        {
            get { return Transport == TransportKind.Bluetooth ? "蓝牙" : "2.4G / USB"; }
        }

        public ManualDeviceConfig ToConfig()
        {
            ManualDeviceConfig config = new ManualDeviceConfig();
            config.Id = Id;
            config.Name = Name;
            config.Transport = Transport;
            config.Address = Address ?? "";
            config.VendorId = VendorId;
            config.ProductId = ProductId;
            return config;
        }
    }

    internal sealed class UsbHidGroup
    {
        public string TopParentId { get; set; }
        public string Name { get; set; }
        public int VendorId { get; set; }
        public int ProductId { get; set; }
        public DeviceKind Kind { get; set; }

        public UsbHidGroup()
        {
            TopParentId = "";
            Name = "";
        }
    }

    internal static class ManualScanService
    {
        public static List<ManualScanCandidate> Scan(List<ManualDeviceConfig> existing)
        {
            List<ManualScanCandidate> result = new List<ManualScanCandidate>();
            HashSet<string> existingIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            if (existing != null)
            {
                foreach (ManualDeviceConfig item in existing)
                    if (item != null && !string.IsNullOrEmpty(item.Id)) existingIds.Add(item.Id);
            }

            try
            {
                List<PeripheralDevice> bluetooth = new BluetoothScanner().Scan(false);
                foreach (PeripheralDevice device in bluetooth)
                {
                    ManualScanCandidate candidate = new ManualScanCandidate();
                    candidate.Id = "bt:" + device.Address.ToUpperInvariant();
                    candidate.Name = device.DisplayName;
                    candidate.Address = device.Address;
                    candidate.Transport = TransportKind.Bluetooth;
                    candidate.Connected = device.Connected;
                    candidate.Battery = device.Battery;
                    candidate.AlreadyManual = existingIds.Contains(candidate.Id);
                    result.Add(candidate);
                }
            }
            catch (Exception ex)
            {
                Logger.Warn("手动扫描蓝牙失败: " + ex.Message);
            }

            try
            {
                Dictionary<string, int> batteryMap = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
                foreach (PeripheralDevice device in HidScanner.Scan(false))
                {
                    string key = string.Format("{0:X4}:{1:X4}", device.VendorId, device.ProductId);
                    if (device.Battery.HasValue && !batteryMap.ContainsKey(key))
                        batteryMap[key] = device.Battery.Value;
                }

                foreach (UsbHidGroup group in GetUsbGroups())
                {
                    ManualScanCandidate candidate = new ManualScanCandidate();
                    candidate.Id = string.Format("usb:{0:X4}:{1:X4}", group.VendorId, group.ProductId);
                    candidate.Name = group.Name;
                    candidate.Transport = TransportKind.Usb24G;
                    candidate.VendorId = group.VendorId;
                    candidate.ProductId = group.ProductId;
                    candidate.Connected = true;
                    string key = string.Format("{0:X4}:{1:X4}", group.VendorId, group.ProductId);
                    int battery;
                    if (batteryMap.TryGetValue(key, out battery)) candidate.Battery = battery;
                    candidate.AlreadyManual = existingIds.Contains(candidate.Id);
                    if (!result.Any(c => string.Equals(c.Id, candidate.Id, StringComparison.OrdinalIgnoreCase)))
                        result.Add(candidate);
                }
            }
            catch (Exception ex)
            {
                Logger.Warn("手动扫描 USB 失败: " + ex.Message);
            }

            return result
                .OrderBy(c => c.Transport)
                .ThenByDescending(c => c.Connected)
                .ThenBy(c => c.Name, StringComparer.CurrentCultureIgnoreCase)
                .ToList();
        }

        public static List<UsbHidGroup> GetUsbGroups()
        {
            List<HidDeviceInfo> interfaces = HidEnumerator.Enumerate();
            Dictionary<string, List<HidDeviceInfo>> groups =
                new Dictionary<string, List<HidDeviceInfo>>(StringComparer.OrdinalIgnoreCase);
            foreach (HidDeviceInfo info in interfaces)
            {
                if (info == null || !info.IsUsb || string.IsNullOrEmpty(info.TopParentId)) continue;
                if (IsExcludedTopParent(info.TopParentId)) continue;
                List<HidDeviceInfo> list;
                if (!groups.TryGetValue(info.TopParentId, out list))
                {
                    list = new List<HidDeviceInfo>();
                    groups[info.TopParentId] = list;
                }
                list.Add(info);
            }

            List<UsbHidGroup> result = new List<UsbHidGroup>();
            foreach (KeyValuePair<string, List<HidDeviceInfo>> pair in groups)
            {
                UsbHidGroup group = BuildGroup(pair.Key, pair.Value);
                if (group != null) result.Add(group);
            }
            return result;
        }

        private static bool IsExcludedTopParent(string topParent)
        {
            if (topParent.IndexOf("VID_00FF&PID_BACC", StringComparison.OrdinalIgnoreCase) >= 0) return true;
            if (topParent.IndexOf("VID_1462&PID_1601", StringComparison.OrdinalIgnoreCase) >= 0) return true;
            if (topParent.IndexOf("VID_04F3&PID_3206", StringComparison.OrdinalIgnoreCase) >= 0) return true;
            if (topParent.IndexOf("VID_0000&PID_0000", StringComparison.OrdinalIgnoreCase) >= 0) return true;
            return false;
        }

        private static UsbHidGroup BuildGroup(string topParent, List<HidDeviceInfo> list)
        {
            HidDeviceInfo best = null;
            int bestScore = int.MinValue;
            bool hasPeripheralUsage = false;
            bool hasConsumer = false;
            foreach (HidDeviceInfo info in list)
            {
                int score = 0;
                if (!HidDeviceInfo.IsGenericName(info.BestName)) score += 20;
                if (info.UsagePage == 0x0001 && info.Usage == 0x0006) score += 6;
                if (info.UsagePage == 0x0001 && info.Usage == 0x0002) score += 5;
                if (info.UsagePage == 0x0001 && (info.Usage == 0x0004 || info.Usage == 0x0005)) score += 4;
                if (info.UsagePage == 0x000C) score += 2;
                if (info.UsagePage == 0xFF00 || info.UsagePage == 0xFF02 || info.UsagePage == 0xFF04) score += 1;
                if (score > bestScore)
                {
                    bestScore = score;
                    best = info;
                }
                if (info.UsagePage == 0x0001 && (info.Usage == 0x0002 || info.Usage == 0x0006
                    || info.Usage == 0x0004 || info.Usage == 0x0005)) hasPeripheralUsage = true;
                if (info.UsagePage == 0x000C) hasConsumer = true;
            }
            if (best == null) return null;
            string name = best.BestName;
            bool usefulName = !HidDeviceInfo.IsGenericName(name);
            if (!hasPeripheralUsage && !hasConsumer && !usefulName) return null;
            if (name.IndexOf("Virtual Multitouch", StringComparison.OrdinalIgnoreCase) >= 0) return null;
            if (name.IndexOf("MysticLight", StringComparison.OrdinalIgnoreCase) >= 0) return null;
            if (!usefulName && !string.IsNullOrWhiteSpace(best.Manufacturer)
                && !HidDeviceInfo.IsGenericName(best.Manufacturer))
            {
                string manufacturer = best.Manufacturer.Trim();
                string productName = string.IsNullOrWhiteSpace(best.Product) ? "2.4G 设备" : best.Product.Trim();
                name = productName.StartsWith(manufacturer, StringComparison.OrdinalIgnoreCase)
                    ? productName
                    : manufacturer + " " + productName;
                usefulName = true;
            }

            UsbHidGroup group = new UsbHidGroup();
            group.TopParentId = topParent;
            group.Name = usefulName ? name : "USB HID 设备";
            group.VendorId = best.VendorId;
            group.ProductId = best.ProductId;
            group.Kind = InferKind(list, name);
            return group;
        }

        private static DeviceKind InferKind(List<HidDeviceInfo> list, string name)
        {
            string all = name;
            foreach (HidDeviceInfo info in list) all += " " + info.BestName + " " + info.Product;
            if (Contains(all, "keyboard") || Contains(all, "键盘")) return DeviceKind.Keyboard;
            if (Contains(all, "mouse") || Contains(all, "鼠标")) return DeviceKind.Mouse;
            if (Contains(all, "headset") || Contains(all, "耳机") || Contains(all, "headphone")) return DeviceKind.Headset;
            if (Contains(all, "gamepad") || Contains(all, "controller") || Contains(all, "手柄")) return DeviceKind.Gamepad;
            foreach (HidDeviceInfo info in list)
            {
                if (info.UsagePage == 0x0001 && info.Usage == 0x0006) return DeviceKind.Keyboard;
                if (info.UsagePage == 0x0001 && info.Usage == 0x0002) return DeviceKind.Mouse;
                if (info.UsagePage == 0x0001 && (info.Usage == 0x0004 || info.Usage == 0x0005)) return DeviceKind.Gamepad;
            }
            return DeviceKind.Other;
        }

        /// <summary>
        /// 手动加入的蓝牙设备不一定出现在蓝牙适配器的外设过滤结果里；
        /// 直接按 MAC 查询经典/LE 连接状态，避免误报离线。
        /// </summary>
        private static bool IsBluetoothConnected(string address)
        {
            ulong value;
            string hex = (address ?? "").Replace(":", "").Replace("-", "").Trim();
            if (hex.Length != 12
                || !ulong.TryParse(hex, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out value))
                return false;

            try
            {
                Task<BluetoothDevice> classic = System.WindowsRuntimeSystemExtensions.AsTask(
                    BluetoothDevice.FromBluetoothAddressAsync(value));
                if (classic.Wait(1800) && classic.Result != null)
                {
                    bool connected = classic.Result.ConnectionStatus == BluetoothConnectionStatus.Connected;
                    classic.Result.Dispose();
                    if (connected) return true;
                }
            }
            catch
            {
            }

            try
            {
                Task<BluetoothLEDevice> le = System.WindowsRuntimeSystemExtensions.AsTask(
                    BluetoothLEDevice.FromBluetoothAddressAsync(value));
                if (le.Wait(1800) && le.Result != null)
                {
                    bool connected = le.Result.ConnectionStatus == BluetoothConnectionStatus.Connected;
                    le.Result.Dispose();
                    if (connected) return true;
                }
            }
            catch
            {
            }
            return false;
        }

        private static bool Contains(string text, string value)
        {
            return !string.IsNullOrEmpty(text)
                && text.IndexOf(value, StringComparison.OrdinalIgnoreCase) >= 0;
        }

        /// <summary>
        /// 把手动配置合并进设备快照：能找到实际设备就标注；找不到就生成离线卡片；
        /// 没有电量通道时只保留在线/离线状态，绝不填假电量。
        /// </summary>
        public static void ApplyManualDevices(List<PeripheralDevice> devices, List<ManualDeviceConfig> manual)
        {
            if (devices == null || manual == null || manual.Count == 0) return;
            List<UsbHidGroup> usbGroups = null;
            try { usbGroups = GetUsbGroups(); }
            catch (Exception ex) { Logger.Warn("手动设备在线状态扫描失败: " + ex.Message); }

            foreach (ManualDeviceConfig config in manual)
            {
                if (config == null) continue;
                if (config.Transport == TransportKind.Bluetooth)
                {
                    PeripheralDevice found = devices.FirstOrDefault(d =>
                        d.Transport == TransportKind.Bluetooth
                        && string.Equals(d.Address, config.Address, StringComparison.OrdinalIgnoreCase));
                    if (found != null)
                    {
                        found.IsManual = true;
                        if (!found.Battery.HasValue)
                            found.UnavailableReason = found.Connected
                                ? "该蓝牙设备没有暴露可读电量"
                                : "设备未连接，电量无法检测";
                        continue;
                    }

                    PeripheralDevice offline = new PeripheralDevice();
                    offline.Key = "bt:" + (config.Address ?? "").ToUpperInvariant();
                    offline.Name = config.Name;
                    offline.Address = config.Address ?? "";
                    offline.Transport = TransportKind.Bluetooth;
                    offline.Kind = DeviceKind.Other;
                    bool connected = IsBluetoothConnected(config.Address);
                    offline.Connected = connected;
                    offline.Battery = null;
                    offline.State = connected ? BatteryState.Unknown : BatteryState.Offline;
                    offline.Source = "手动加入";
                    offline.IsManual = true;
                    offline.UnavailableReason = connected
                        ? "设备在线，但没有暴露可读电量"
                        : "设备未连接，电量无法检测";
                    offline.Detail = connected ? "手动加入 · 仅在线状态" : "手动加入";
                    offline.UpdatedUtc = DateTime.UtcNow;
                    devices.Add(offline);
                }
                else
                {
                    PeripheralDevice found = devices.FirstOrDefault(d =>
                        d.Transport != TransportKind.Bluetooth
                        && d.VendorId == config.VendorId && d.ProductId == config.ProductId);
                    if (found != null)
                    {
                        found.IsManual = true;
                        if (!found.Battery.HasValue)
                            found.UnavailableReason = found.Connected
                                ? "该 2.4G 设备没有暴露可读电量"
                                : "设备未连接，电量无法检测";
                        continue;
                    }

                    UsbHidGroup group = usbGroups == null ? null : usbGroups.FirstOrDefault(g =>
                        g.VendorId == config.VendorId && g.ProductId == config.ProductId);
                    PeripheralDevice manualDevice = new PeripheralDevice();
                    manualDevice.Key = "manual:" + config.Id;
                    manualDevice.Name = config.Name;
                    manualDevice.VendorId = config.VendorId;
                    manualDevice.ProductId = config.ProductId;
                    manualDevice.Transport = TransportKind.Usb24G;
                    manualDevice.Connected = group != null;
                    manualDevice.Kind = group == null ? DeviceKind.Other : group.Kind;
                    manualDevice.Battery = null;
                    manualDevice.State = group != null ? BatteryState.Unknown : BatteryState.Offline;
                    manualDevice.Source = "手动加入";
                    manualDevice.IsManual = true;
                    manualDevice.UnavailableReason = group != null
                        ? "该 2.4G 设备没有暴露可读电量"
                        : "设备未连接，电量无法检测";
                    manualDevice.Detail = group != null ? "仅在线状态" : "手动加入";
                    manualDevice.UpdatedUtc = DateTime.UtcNow;
                    devices.Add(manualDevice);
                }
            }
        }
    }
}
