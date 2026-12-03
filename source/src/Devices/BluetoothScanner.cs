using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Threading.Tasks;
using Windows.Devices.Bluetooth;
using Windows.Devices.Bluetooth.GenericAttributeProfile;
using Windows.Devices.Enumeration;
using Windows.Storage.Streams;

namespace PulseBattery.Core
{
    /// <summary>
    /// 蓝牙适配器：优先读 Windows 设备属性 System.Devices.BatteryLife；
    /// 读取 HFP "Hands-Free AG" 节点电量并按 ContainerId 关联；
    /// BLE 已连接设备再补读标准 GATT Battery Service (0x180F / 0x2A19)。
    /// 未连接时清空读数，不展示上次电量。
    /// </summary>
    internal sealed class BluetoothScanner
    {
        private sealed class GattCache
        {
            public DateTime LastAttemptUtc { get; set; }
            public BatteryReading Reading { get; set; }
        }

        private static readonly string[] RequestedProperties =
        {
            "System.Devices.Aep.Category",
            "System.Devices.Aep.Bluetooth.Cod.Major",
            "System.Devices.Aep.Bluetooth.Cod.Minor",
            "System.Devices.Aep.IsConnected",
            "System.Devices.Aep.IsPaired",
            "System.Devices.BatteryLife",
            "System.Devices.BatteryPlusCharging",
            "System.Devices.BatteryPlusChargingText",
            "System.Devices.Aep.DeviceAddress",
            "System.Devices.Aep.ContainerId",
            "System.Devices.Aep.SignalStrength"
        };

        private readonly Dictionary<string, GattCache> _gattCache =
            new Dictionary<string, GattCache>(StringComparer.OrdinalIgnoreCase);
        private static readonly TimeSpan GattRefresh = TimeSpan.FromMinutes(5);
        private Dictionary<string, int> _pnpBatteries =
            new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        private BluetoothPowerData.Result _pnpPower = new BluetoothPowerData.Result();

        private sealed class Candidate
        {
            public DeviceInformation Info;
            public string Name;
            public string Address;
            public string ContainerId;
            public bool IsLe;
            public bool Connected;
            public bool HasBattery;
            public BatteryReading Reading;
            public string[] Categories;
            public int CodMajor;
            public int CodMinor;
        }

        public List<PeripheralDevice> Scan(bool force)
        {
            _pnpPower = BluetoothPowerData.Read();
            _pnpBatteries = _pnpPower.ByAddress;
            List<Candidate> candidates = new List<Candidate>();
            Query(BluetoothLEDevice.GetDeviceSelectorFromPairingState(true), true, candidates);
            Query(BluetoothDevice.GetDeviceSelectorFromPairingState(true), false, candidates);

            Dictionary<string, Candidate> byAddress = new Dictionary<string, Candidate>(StringComparer.OrdinalIgnoreCase);
            foreach (Candidate candidate in candidates)
            {
                if (candidate == null || string.IsNullOrWhiteSpace(candidate.Name)) continue;
                if (!IsPeripheral(candidate)) continue;
                ResolveConnection(candidate);

                Candidate existing;
                if (byAddress.TryGetValue(candidate.Address, out existing))
                {
                    byAddress[candidate.Address] = Merge(existing, candidate);
                }
                else
                {
                    byAddress[candidate.Address] = candidate;
                }
            }

            List<PeripheralDevice> result = new List<PeripheralDevice>();
            foreach (Candidate candidate in byAddress.Values)
            {
                PeripheralDevice device = BuildDevice(candidate, force);
                if (device != null) result.Add(device);
            }

            Logger.Info("蓝牙扫描完成: 候选=" + candidates.Count + ", 设备=" + result.Count);
            return result;
        }

        private void Query(string selector, bool isLe, List<Candidate> output)
        {
            try
            {
                var operation = DeviceInformation.FindAllAsync(selector, new List<string>(RequestedProperties));
                Task<DeviceInformationCollection> task = System.WindowsRuntimeSystemExtensions.AsTask(operation);
                if (!task.Wait(10000))
                {
                    Logger.Warn("蓝牙设备枚举超时 (" + (isLe ? "BLE" : "Classic") + ")");
                    return;
                }

                foreach (DeviceInformation info in task.Result)
                {
                    try
                    {
                        Candidate candidate = new Candidate();
                        candidate.Info = info;
                        candidate.IsLe = isLe;
                        candidate.Name = string.IsNullOrWhiteSpace(info.Name)
                            ? GetString(info, "System.ItemNameDisplay")
                            : info.Name;
                        candidate.Address = GetString(info, "System.Devices.Aep.DeviceAddress");
                        if (string.IsNullOrWhiteSpace(candidate.Address))
                            candidate.Address = ExtractAddress(info.Id);
                        if (string.IsNullOrWhiteSpace(candidate.Address))
                            candidate.Address = info.Id;
                        candidate.ContainerId = BluetoothPowerData.Normalize(
                            GetString(info, "System.Devices.Aep.ContainerId"));
                        candidate.Categories = GetStringArray(info, "System.Devices.Aep.Category");
                        candidate.Connected = GetBool(info, "System.Devices.Aep.IsConnected");
                        candidate.CodMajor = GetInt(info, "System.Devices.Aep.Bluetooth.Cod.Major");
                        candidate.CodMinor = GetInt(info, "System.Devices.Aep.Bluetooth.Cod.Minor");

                        int? level = ToPercent(GetObject(info, "System.Devices.BatteryLife"));
                        object chargingObj = GetObject(info, "System.Devices.BatteryPlusCharging");
                        string chargingText = GetString(info, "System.Devices.BatteryPlusChargingText");
                        bool charging = IsTruthy(chargingObj)
                            || (!string.IsNullOrEmpty(chargingText)
                                && (chargingText.IndexOf("charg", StringComparison.OrdinalIgnoreCase) >= 0
                                    || chargingText.IndexOf("充电", StringComparison.OrdinalIgnoreCase) >= 0));

                        if (level.HasValue)
                        {
                            BatteryReading reading = new BatteryReading();
                            reading.Percent = level;
                            reading.State = charging
                                ? (level.Value >= 100 ? BatteryState.Full : BatteryState.Charging)
                                : (level.Value >= 100 ? BatteryState.Full : BatteryState.Discharging);
                            reading.Source = "Windows 蓝牙电量";
                            reading.UpdatedUtc = DateTime.UtcNow;
                            candidate.Reading = reading;
                            candidate.HasBattery = true;
                        }

                        output.Add(candidate);
                    }
                    catch (Exception ex)
                    {
                        Logger.Warn("蓝牙属性解析失败: " + ex.Message);
                    }
                }
            }
            catch (Exception ex)
            {
                Logger.Warn("蓝牙枚举失败 (" + (isLe ? "BLE" : "Classic") + "): " + ex.Message);
            }
        }

        private PeripheralDevice BuildDevice(Candidate candidate, bool force)
        {
            bool connected = candidate.Connected;
            BatteryReading reading = connected ? candidate.Reading : null;
            if (connected && reading == null)
            {
                int pnpLevel;
                if ((!string.IsNullOrEmpty(candidate.ContainerId)
                        && _pnpPower.ByContainer.TryGetValue(candidate.ContainerId, out pnpLevel))
                    || _pnpBatteries.TryGetValue(candidate.Address, out pnpLevel))
                {
                    if (pnpLevel > 0 && pnpLevel <= 100)
                    {
                        reading = new BatteryReading();
                        reading.Percent = pnpLevel;
                        reading.State = pnpLevel >= 100 ? BatteryState.Full : BatteryState.Discharging;
                        reading.Source = "Windows 蓝牙设置同源";
                        reading.UpdatedUtc = DateTime.UtcNow;
                    }
                }
            }

            if (connected && reading == null && candidate.IsLe)
            {
                reading = TryReadGatt(candidate, force);
            }

            if (connected && reading == null)
            {
                GattCache cache;
                if (_gattCache.TryGetValue(candidate.Address, out cache) && cache.Reading != null)
                    reading = cache.Reading;
            }

            if (reading == null)
            {
                reading = BatteryReading.Unknown("蓝牙");
                reading.UpdatedUtc = DateTime.UtcNow;
            }

            PeripheralDevice device = new PeripheralDevice();
            device.Key = "bt:" + candidate.Address.ToUpperInvariant();
            device.Name = candidate.Name;
            device.Address = candidate.Address;
            device.Transport = TransportKind.Bluetooth;
            device.Kind = InferKind(candidate);
            device.Detail = candidate.IsLe ? "Bluetooth LE" : "Bluetooth 经典";
            device.Connected = connected;
            device.Source = reading.Source;
            device.Battery = connected ? reading.Percent : null;
            device.Millivolts = connected ? reading.Millivolts : null;
            device.Estimated = reading.Estimated;
            device.UpdatedUtc = reading.UpdatedUtc;
            device.State = connected ? reading.State : BatteryState.Offline;
            if (!connected) device.Detail += " · 未连接";
            return device;
        }

        /// <summary>
        /// AEP 的 IsConnected 对 LE 音频不可靠；再用经典蓝牙连接状态复核。
        /// 只查状态，不主动发起连接。
        /// </summary>
        private void ResolveConnection(Candidate candidate)
        {
            if (candidate.Connected) return;
            if (candidate.IsLe)
            {
                try
                {
                    Task<BluetoothLEDevice> task = System.WindowsRuntimeSystemExtensions.AsTask(
                        BluetoothLEDevice.FromIdAsync(candidate.Info.Id));
                    if (task.Wait(2500) && task.Result != null)
                    {
                        if (task.Result.ConnectionStatus == BluetoothConnectionStatus.Connected)
                            candidate.Connected = true;
                        task.Result.Dispose();
                    }
                }
                catch
                {
                }
                if (candidate.Connected) return;
            }

            ulong address;
            if (TryParseAddress(candidate.Address, out address))
            {
                try
                {
                    Task<BluetoothDevice> task = System.WindowsRuntimeSystemExtensions.AsTask(
                        BluetoothDevice.FromBluetoothAddressAsync(address));
                    if (task.Wait(2500) && task.Result != null)
                    {
                        if (task.Result.ConnectionStatus == BluetoothConnectionStatus.Connected)
                            candidate.Connected = true;
                        task.Result.Dispose();
                    }
                }
                catch
                {
                }
            }
        }

        private static bool TryParseAddress(string address, out ulong value)
        {
            value = 0;
            if (string.IsNullOrEmpty(address)) return false;
            string hex = address.Replace(":", "").Replace("-", "").Trim();
            if (hex.Length != 12) return false;
            return ulong.TryParse(hex, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out value);
        }

        private BatteryReading TryReadGatt(Candidate candidate, bool force)
        {
            GattCache cache;
            if (!_gattCache.TryGetValue(candidate.Address, out cache))
            {
                cache = new GattCache();
                cache.LastAttemptUtc = DateTime.MinValue;
                _gattCache[candidate.Address] = cache;
            }

            if (!force && cache.LastAttemptUtc != DateTime.MinValue
                && DateTime.UtcNow - cache.LastAttemptUtc < GattRefresh)
                return cache.Reading;

            cache.LastAttemptUtc = DateTime.UtcNow;
            BluetoothLEDevice device = null;
            GattDeviceService service = null;
            try
            {
                Task<BluetoothLEDevice> open = System.WindowsRuntimeSystemExtensions.AsTask(
                    BluetoothLEDevice.FromIdAsync(candidate.Info.Id));
                if (!open.Wait(5000) || open.Result == null)
                {
                    Logger.Info("BLE 打开超时: " + candidate.Name);
                    return cache.Reading;
                }
                device = open.Result;

                if (device.ConnectionStatus != BluetoothConnectionStatus.Connected)
                {
                    Logger.Info("BLE 未连接，跳过 GATT: " + candidate.Name);
                    return cache.Reading;
                }

                Task<GattDeviceServicesResult> servicesTask = System.WindowsRuntimeSystemExtensions.AsTask(
                    device.GetGattServicesForUuidAsync(GattServiceUuids.Battery, BluetoothCacheMode.Uncached));
                if (!servicesTask.Wait(6000)) return cache.Reading;
                GattDeviceServicesResult services = servicesTask.Result;
                if (services.Status != GattCommunicationStatus.Success || services.Services == null || services.Services.Count == 0)
                    return cache.Reading;

                service = services.Services[0];
                Task<GattCharacteristicsResult> charsTask = System.WindowsRuntimeSystemExtensions.AsTask(
                    service.GetCharacteristicsForUuidAsync(GattCharacteristicUuids.BatteryLevel, BluetoothCacheMode.Uncached));
                if (!charsTask.Wait(4000)) return cache.Reading;
                GattCharacteristicsResult chars = charsTask.Result;
                if (chars.Status != GattCommunicationStatus.Success || chars.Characteristics == null || chars.Characteristics.Count == 0)
                    return cache.Reading;

                GattCharacteristic characteristic = chars.Characteristics[0];
                Task<GattReadResult> readTask = System.WindowsRuntimeSystemExtensions.AsTask(
                    characteristic.ReadValueAsync(BluetoothCacheMode.Uncached));
                if (!readTask.Wait(4000)) return cache.Reading;
                GattReadResult read = readTask.Result;
                if (read.Status != GattCommunicationStatus.Success || read.Value == null || read.Value.Length < 1)
                    return cache.Reading;

                DataReader reader = DataReader.FromBuffer(read.Value);
                byte level = reader.ReadByte();
                BatteryReading reading = new BatteryReading();
                reading.Percent = Math.Max(0, Math.Min(100, (int)level));
                reading.State = reading.Percent >= 100 ? BatteryState.Full : BatteryState.Discharging;
                reading.Source = "蓝牙 GATT 0x180F";
                reading.UpdatedUtc = DateTime.UtcNow;
                cache.Reading = reading;
                Logger.Info("BLE GATT 电量: " + candidate.Name + " " + reading.Percent + "%");
                return reading;
            }
            catch (Exception ex)
            {
                Logger.Info("BLE GATT 读取失败(" + candidate.Name + "): " + ex.Message);
                return cache.Reading;
            }
            finally
            {
                if (service != null) service.Dispose();
                if (device != null) device.Dispose();
            }
        }

        private static Candidate Merge(Candidate a, Candidate b)
        {
            Candidate result = a;
            if (b.HasBattery && !a.HasBattery) result = b;
            else if (b.Connected && !a.Connected) result = b;
            else if (b.IsLe && !a.IsLe && b.HasBattery) result = b;
            result.Connected = a.Connected || b.Connected;
            return result;
        }

        private static bool IsPeripheral(Candidate c)
        {
            string[] cats = c.Categories ?? new string[0];
            bool hasBattery = c.HasBattery;
            bool excluded = cats.Any(x => Contains(x, "Phone") || Contains(x, "Tablet")
                || Contains(x, "Computer") || Contains(x, "Display")
                || Contains(x, "Network") || Contains(x, "Printer")
                || Contains(x, "Camera") || Contains(x, "Storage"));

            if (excluded && !hasBattery) return false;

            bool included = cats.Any(x => Contains(x, "Headset") || Contains(x, "Audio")
                || Contains(x, "Speaker") || Contains(x, "Mouse") || Contains(x, "Keyboard")
                || Contains(x, "Input") || Contains(x, "Gamepad") || Contains(x, "Wearable")
                || Contains(x, "Remote") || Contains(x, "Stylus"));

            if (included) return true;
            if (c.CodMajor == 4 || c.CodMajor == 5) return true;
            if (hasBattery) return true;

            // Unknown 类别只在已连接且能明确像外设时接受，避免把平板/手机列出来。
            if (c.Connected && LooksLikePeripheralName(c.Name)) return true;
            return false;
        }

        private static bool LooksLikePeripheralName(string name)
        {
            if (string.IsNullOrWhiteSpace(name)) return false;
            string n = name.ToLowerInvariant();
            if (n.Contains("pad") || n.Contains("tab") || n.Contains("phone")) return false;
            return n.Contains("mouse") || n.Contains("keyboard") || n.Contains("headset")
                || n.Contains("buds") || n.Contains("earbud") || n.Contains("耳机")
                || n.Contains("鼠标") || n.Contains("键盘") || n.Contains("手柄")
                || n.Contains("controller") || n.Contains("speaker") || n.Contains("watch");
        }

        private static DeviceKind InferKind(Candidate c)
        {
            string all = c.Name + " " + string.Join(" ", c.Categories ?? new string[0]);
            if (Contains(all, "headset") || Contains(all, "audio") || Contains(all, "speaker")
                || Contains(all, "耳机") || Contains(all, "buds") || Contains(all, "headphone"))
                return DeviceKind.Headset;
            if (Contains(all, "keyboard") || Contains(all, "键盘")) return DeviceKind.Keyboard;
            if (Contains(all, "mouse") || Contains(all, "鼠标")) return DeviceKind.Mouse;
            if (Contains(all, "gamepad") || Contains(all, "controller") || Contains(all, "手柄"))
                return DeviceKind.Gamepad;
            int minor = c.CodMinor & 0x3C;
            if (c.CodMajor == 5)
            {
                if (minor == 0x10) return DeviceKind.Keyboard;
                if (minor == 0x20) return DeviceKind.Mouse;
            }
            if (c.CodMajor == 4) return DeviceKind.Headset;
            return DeviceKind.Other;
        }

        private static object GetObject(DeviceInformation info, string key)
        {
            try { return info.Properties.ContainsKey(key) ? info.Properties[key] : null; }
            catch { return null; }
        }

        private static string GetString(DeviceInformation info, string key)
        {
            object value = GetObject(info, key);
            if (value == null) return "";
            string s = value as string;
            return s ?? value.ToString();
        }

        private static string[] GetStringArray(DeviceInformation info, string key)
        {
            object value = GetObject(info, key);
            if (value == null) return new string[0];
            string[] array = value as string[];
            if (array != null) return array;
            IEnumerable<string> enumerable = value as IEnumerable<string>;
            if (enumerable != null) return enumerable.ToArray();
            return new string[] { value.ToString() };
        }

        private static bool GetBool(DeviceInformation info, string key)
        {
            object value = GetObject(info, key);
            if (value == null) return false;
            try { return Convert.ToBoolean(value); }
            catch { return false; }
        }

        private static int GetInt(DeviceInformation info, string key)
        {
            object value = GetObject(info, key);
            if (value == null) return 0;
            try { return Convert.ToInt32(value); }
            catch { return 0; }
        }

        private static int? ToPercent(object value)
        {
            if (value == null) return null;
            try
            {
                int percent = Convert.ToInt32(value);
                if (percent < 0 || percent > 100) return null;
                return percent;
            }
            catch
            {
                return null;
            }
        }

        private static bool IsTruthy(object value)
        {
            if (value == null) return false;
            if (value is bool) return (bool)value;
            int i;
            if (int.TryParse(value.ToString(), out i)) return i != 0;
            return false;
        }

        private static bool Contains(string text, string value)
        {
            return !string.IsNullOrEmpty(text)
                && text.IndexOf(value, StringComparison.OrdinalIgnoreCase) >= 0;
        }

        private static string ExtractAddress(string id)
        {
            if (string.IsNullOrEmpty(id)) return "";
            int dash = id.LastIndexOf('-');
            if (dash >= 0 && id.Length - dash - 1 >= 17) return id.Substring(dash + 1);
            return "";
        }
    }
}
