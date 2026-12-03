using System;
using System.Collections.Generic;
using System.Linq;

namespace PulseBattery.Core
{
    internal static class HidScanner
    {
        private sealed class ReceiverCache
        {
            public DateTime LastAttemptUtc { get; set; }
            public List<HidppBattery> Devices { get; set; }
            public string Detail { get; set; }
            public ReceiverCache()
            {
                LastAttemptUtc = DateTime.MinValue;
                Devices = new List<HidppBattery>();
                Detail = "";
            }
        }

        private static readonly Dictionary<string, ReceiverCache> ReceiverCaches =
            new Dictionary<string, ReceiverCache>(StringComparer.OrdinalIgnoreCase);
        private static readonly Dictionary<string, BatteryReading> BekenCache =
            new Dictionary<string, BatteryReading>(StringComparer.OrdinalIgnoreCase);
        private static readonly Dictionary<string, BatteryReading> MchoseCache =
            new Dictionary<string, BatteryReading>(StringComparer.OrdinalIgnoreCase);
        private static readonly TimeSpan HidppRefresh = TimeSpan.FromMinutes(3);

        public static List<Dictionary<string, object>> DumpInterfaces()
        {
            List<Dictionary<string, object>> dump = new List<Dictionary<string, object>>();
            List<HidDeviceInfo> interfaces = HidEnumerator.Enumerate();
            foreach (HidDeviceInfo info in interfaces)
            {
                Dictionary<string, object> item = new Dictionary<string, object>();
                item["vid"] = string.Format("0x{0:X4}", info.VendorId);
                item["pid"] = string.Format("0x{0:X4}", info.ProductId);
                item["product"] = info.Product;
                item["manufacturer"] = info.Manufacturer;
                item["friendly"] = info.FriendlyName;
                item["usagePage"] = string.Format("0x{0:X4}", info.UsagePage);
                item["usage"] = string.Format("0x{0:X4}", info.Usage);
                item["inputLen"] = info.InputReportLength;
                item["outputLen"] = info.OutputReportLength;
                item["featureLen"] = info.FeatureReportLength;
                item["parent"] = info.ParentId;
                item["topParent"] = info.TopParentId;
                item["hidpp"] = info.IsHidppCandidate;
                item["path"] = info.Path;
                item["caps"] = HidBattery.DescribeCaps(info);
                dump.Add(item);
            }
            return dump;
        }

        public static List<PeripheralDevice> Scan(bool force)
        {            List<PeripheralDevice> result = new List<PeripheralDevice>();
            List<HidDeviceInfo> interfaces;
            try
            {
                interfaces = HidEnumerator.Enumerate();
            }
            catch (Exception ex)
            {
                Logger.Warn("HID 扫描失败: " + ex.Message);
                return result;
            }

            var groups = new Dictionary<string, List<HidDeviceInfo>>(StringComparer.OrdinalIgnoreCase);
            foreach (HidDeviceInfo info in interfaces)
            {
                if (info == null) continue;
                if (!info.IsUsb) continue; // 蓝牙 HID 交给 WinRT 蓝牙适配器，避免重复
                if (string.IsNullOrEmpty(info.TopParentId)) continue;
                if (info.TopParentId.IndexOf("ROOT\\", StringComparison.OrdinalIgnoreCase) == 0) continue;
                if (info.TopParentId.IndexOf("ACPI\\", StringComparison.OrdinalIgnoreCase) == 0) continue;

                List<HidDeviceInfo> list;
                if (!groups.TryGetValue(info.TopParentId, out list))
                {
                    list = new List<HidDeviceInfo>();
                    groups[info.TopParentId] = list;
                }
                list.Add(info);
            }

            foreach (KeyValuePair<string, List<HidDeviceInfo>> group in groups)
            {
                try
                {
                    List<PeripheralDevice> devices = ScanGroup(group.Key, group.Value, force);
                    result.AddRange(devices);
                }
                catch (Exception ex)
                {
                    Logger.Warn("HID 设备组读取失败(" + group.Key + "): " + ex.Message);
                }
            }

            Logger.Info("HID 扫描完成: 接口=" + interfaces.Count + ", 设备组=" + groups.Count + ", 结果=" + result.Count);
            return result;
        }

        private static List<PeripheralDevice> ScanGroup(string topParentId, List<HidDeviceInfo> group, bool force)
        {
            List<PeripheralDevice> devices = new List<PeripheralDevice>();
            HidDeviceInfo first = group.Count > 0 ? group[0] : null;
            if (first != null && first.VendorId == 0x1D57 && first.ProductId == 0xFA60)
                return BuildBeken(topParentId, group);
            if (first != null && first.VendorId == 0x41E4 && first.ProductId == 0x2001)
                return BuildMchose(topParentId, group);

            HidDeviceInfo receiver = group.FirstOrDefault(i => i.IsHidppCandidate);

            if (receiver != null)
            {
                ReceiverCache cache;
                if (!ReceiverCaches.TryGetValue(topParentId, out cache))
                {
                    cache = new ReceiverCache();
                    ReceiverCaches[topParentId] = cache;
                }

                bool needRefresh = force || cache.LastAttemptUtc == DateTime.MinValue
                    || DateTime.UtcNow - cache.LastAttemptUtc >= HidppRefresh;

                if (needRefresh)
                {
                    cache.Devices = HidPlusPlus.Read(receiver);
                    cache.LastAttemptUtc = DateTime.UtcNow;
                    cache.Detail = DescribeReceiver(receiver);
                }

                if (cache.Devices != null && cache.Devices.Count > 0)
                {
                    foreach (HidppBattery reading in cache.Devices)
                    {
                        PeripheralDevice device = BuildHidppDevice(topParentId, group, receiver, cache, reading);
                        if (device != null) devices.Add(device);
                    }
                    if (devices.Count > 0) return devices;
                }
            }

            BatteryReading standard = null;
            HidDeviceInfo batteryInterface = null;
            foreach (HidDeviceInfo info in group)
            {
                try
                {
                    BatteryReading reading = HidBattery.TryRead(info);
                    if (reading != null && reading.Percent.HasValue)
                    {
                        standard = reading;
                        batteryInterface = info;
                        break;
                    }
                }
                catch (Exception ex)
                {
                    Logger.Warn("HID 标准电量读取失败(" + info.Path + "): " + ex.Message);
                }
            }

            if (standard == null || !standard.Percent.HasValue) return devices;

            HidDeviceInfo nameSource = ChooseNameSource(group, batteryInterface);
            string name = BuildStandardName(nameSource, group);
            DeviceKind kind = InferKind(group, nameSource);
            PeripheralDevice normal = new PeripheralDevice();
            normal.Key = "hid:" + topParentId;
            normal.Name = name;
            normal.VendorId = nameSource == null ? 0 : nameSource.VendorId;
            normal.ProductId = nameSource == null ? 0 : nameSource.ProductId;
            normal.Detail = "USB HID · 标准电量";
            normal.Address = topParentId;
            normal.Transport = TransportKind.Usb24G;
            normal.Kind = kind;
            normal.Source = standard.Source;
            normal.ApplyReading(standard, true, "HID 标准电量");
            normal.UpdatedUtc = standard.UpdatedUtc;
            devices.Add(normal);
            return devices;
        }

        private static List<PeripheralDevice> BuildBeken(string topParentId, List<HidDeviceInfo> group)
        {
            List<PeripheralDevice> list = new List<PeripheralDevice>();
            HidDeviceInfo batteryInterface = group.FirstOrDefault(i => i.InputReportLength == 5)
                ?? group.FirstOrDefault(i => i.InputReportLength > 0);
            BatteryReading reading = null;
            if (batteryInterface != null)
            {
                try { reading = VendorBattery.TryReadBeken(batteryInterface); }
                catch (Exception ex) { Logger.Warn("Beken 电量读取异常: " + ex.Message); }
            }

            if (reading == null)
            {
                BatteryReading cached;
                if (BekenCache.TryGetValue(topParentId, out cached)) reading = cached;
            }
            else
            {
                BekenCache[topParentId] = reading;
            }

            PeripheralDevice device = new PeripheralDevice();
            device.Key = "hid:inphic:" + topParentId;
            device.Name = "英菲克 2.4G 鼠标";
            device.VendorId = group[0].VendorId;
            device.ProductId = group[0].ProductId;
            device.Detail = "Beken 2.4G 电量广播";
            device.Address = topParentId;
            device.Transport = TransportKind.Usb24G;
            device.Kind = DeviceKind.Mouse;
            device.Connected = true;
            if (reading != null)
            {
                device.Battery = reading.Percent;
                device.State = reading.State;
                device.Source = reading.Source;
                device.UpdatedUtc = reading.UpdatedUtc;
            }
            else
            {
                device.State = BatteryState.Unknown;
                device.Source = "Beken 2.4G";
                device.UpdatedUtc = DateTime.UtcNow;
            }
            list.Add(device);
            Logger.Info("英菲克 2.4G: " + (reading == null ? "等待电量广播" : reading.Percent + "%"));
            return list;
        }

        private static List<PeripheralDevice> BuildMchose(string topParentId, List<HidDeviceInfo> group)
        {
            List<PeripheralDevice> list = new List<PeripheralDevice>();
            HidDeviceInfo vendor = group.FirstOrDefault(i => i.UsagePage == 0xFF02 && i.OutputReportLength >= 20);
            BatteryReading reading = null;
            if (vendor != null)
            {
                try { reading = VendorBattery.TryReadMchose(vendor); }
                catch (Exception ex) { Logger.Warn("MCHOSE HID 读取异常: " + ex.Message); }
            }

            if (reading != null)
            {
                MchoseCache[topParentId] = reading;
            }
            else
            {
                BatteryReading cached;
                if (MchoseCache.TryGetValue(topParentId, out cached)) reading = cached;
            }

            VendorBattery.MchoseState state = VendorBattery.TryReadMchoseState();
            PeripheralDevice device = new PeripheralDevice();
            device.Key = "hid:mchose:" + topParentId;
            device.Name = state != null && !string.IsNullOrEmpty(state.DeviceName)
                ? "MCHOSE " + state.DeviceName
                : "MCHOSE 2.4G 键盘";
            device.VendorId = group[0].VendorId;
            device.ProductId = group[0].ProductId;
            device.Address = topParentId;
            device.Transport = TransportKind.Usb24G;
            device.Kind = DeviceKind.Keyboard;
            device.Connected = true;
            if (reading != null)
            {
                device.Battery = reading.Percent;
                device.State = reading.State;
                device.Source = reading.Source;
                device.Detail = "BY 2.4G · 报告 0x13";
                device.UpdatedUtc = reading.UpdatedUtc;
            }
            else if (state != null && state.UpdatedUtc > DateTime.UtcNow.AddMinutes(-10))
            {
                device.Battery = state.Percent;
                device.State = state.State;
                device.Source = "MCHOSE HUB 状态";
                device.Detail = "MCHOSE HUB · 2.4G";
                device.UpdatedUtc = state.UpdatedUtc;
            }
            else
            {
                device.Detail = "BY 2.4G · 等待键盘应答";
                device.State = BatteryState.Unknown;
                device.Source = "BY 2.4G";
                device.UpdatedUtc = DateTime.UtcNow;
            }
            list.Add(device);
            return list;
        }

        private static PeripheralDevice BuildHidppDevice(            string topParentId,
            List<HidDeviceInfo> group,
            HidDeviceInfo receiver,
            ReceiverCache cache,
            HidppBattery reading)
        {
            if (reading == null || !reading.Percent.HasValue) return null;

            string name;
            if (reading.DeviceIndex == 0xFF)
            {
                name = BuildStandardName(ChooseNameSource(group, receiver), group);
                if (HidDeviceInfo.IsGenericName(name)) name = "罗技无线设备";
            }
            else
            {
                name = "罗技无线设备 " + reading.DeviceIndex;
            }

            PeripheralDevice device = new PeripheralDevice();
            device.Key = "hidpp:" + topParentId + ":" + reading.DeviceIndex;
            device.Name = name;
            device.VendorId = receiver == null ? 0 : receiver.VendorId;
            device.ProductId = receiver == null ? 0 : receiver.ProductId;
            device.Detail = string.IsNullOrEmpty(cache.Detail) ? DescribeReceiver(receiver) : cache.Detail;
            device.Address = topParentId;
            device.Transport = TransportKind.Usb24G;
            device.Kind = reading.DeviceIndex == 0xFF ? InferKind(group, receiver) : DeviceKind.Other;
            device.Source = reading.Estimated ? "HID++ 电压估算" : "HID++ 2.0";
            device.Connected = true;
            device.Battery = reading.Percent;
            device.Millivolts = reading.Millivolts;
            device.State = reading.State;
            device.Estimated = reading.Estimated;
            device.UpdatedUtc = cache.LastAttemptUtc == DateTime.MinValue ? DateTime.UtcNow : cache.LastAttemptUtc;
            return device;
        }

        private static HidDeviceInfo ChooseNameSource(List<HidDeviceInfo> group, HidDeviceInfo preferred)
        {
            if (preferred != null && !HidDeviceInfo.IsGenericName(preferred.BestName)) return preferred;

            HidDeviceInfo best = null;
            int bestScore = int.MinValue;
            foreach (HidDeviceInfo info in group)
            {
                int score = HidDeviceInfo.IsGenericName(info.BestName) ? 0 : 10;
                if (info.UsagePage == 0x0001 && (info.Usage == 0x0002 || info.Usage == 0x0006)) score += 2;
                if (score > bestScore)
                {
                    bestScore = score;
                    best = info;
                }
            }
            return best ?? preferred ?? (group.Count > 0 ? group[0] : null);
        }

        private static string BuildStandardName(HidDeviceInfo source, List<HidDeviceInfo> group)
        {
            if (source != null && !HidDeviceInfo.IsGenericName(source.BestName)) return source.BestName.Trim();

            foreach (HidDeviceInfo info in group)
            {
                if (!HidDeviceInfo.IsGenericName(info.BestName)) return info.BestName.Trim();
            }

            if (source != null && source.VendorId != 0)
                return string.Format("2.4G 外设 ({0:X4}:{1:X4})", source.VendorId, source.ProductId);
            return "2.4G 外设";
        }

        private static string DescribeReceiver(HidDeviceInfo receiver)
        {
            string text = receiver.Product + " " + receiver.FriendlyName;
            if (text.IndexOf("Bolt", StringComparison.OrdinalIgnoreCase) >= 0
                || receiver.ProductId == 0xC548)
                return "Logitech Bolt · HID++";
            if (text.IndexOf("Unifying", StringComparison.OrdinalIgnoreCase) >= 0
                || receiver.ProductId == 0xC52B)
                return "Logitech Unifying · HID++";
            return "Logitech HID++ 2.0";
        }

        private static DeviceKind InferKind(List<HidDeviceInfo> group, HidDeviceInfo preferred)
        {
            if (preferred != null)
            {
                if (preferred.UsagePage == 0x0001 && preferred.Usage == 0x0006) return DeviceKind.Keyboard;
                if (preferred.UsagePage == 0x0001 && preferred.Usage == 0x0002) return DeviceKind.Mouse;
            }

            string all = "";
            foreach (HidDeviceInfo info in group)
                all += " " + info.BestName + " " + info.Product + " " + info.FriendlyName;

            if (Contains(all, "keyboard") || Contains(all, "键盘")) return DeviceKind.Keyboard;
            if (Contains(all, "mouse") || Contains(all, "鼠标")) return DeviceKind.Mouse;
            if (Contains(all, "headset") || Contains(all, "耳机") || Contains(all, "headphone")) return DeviceKind.Headset;
            if (Contains(all, "gamepad") || Contains(all, "手柄") || Contains(all, "controller")) return DeviceKind.Gamepad;
            return DeviceKind.Other;
        }

        private static bool Contains(string text, string value)
        {
            return text != null && text.IndexOf(value, StringComparison.OrdinalIgnoreCase) >= 0;
        }
    }
}
