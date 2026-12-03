using System;
using System.Collections.Generic;

namespace PulseBattery.Core
{
    public static class AppInfo
    {
        public const string ProductName = "PulseBattery";
        public const string DisplayName = "Pulse · 外设电量";
        public const string Version = "0.1.4";
        public const string UpdateManifestUrl = "https://w-j-y.top/pulse/manifest.json";
        public const string MutexName = "PulseBattery.SingleInstance.v1";
        public const string ShowMessageName = "PulseBattery.ShowWindow.v1";

        public static string Architecture
        {
            get { return IntPtr.Size == 8 ? "x64/AnyCPU" : "x86"; }
        }

        public static string VersionLabel
        {
            get { return "v" + Version; }
        }
    }

    public enum TransportKind
    {
        Unknown = 0,
        Bluetooth = 1,
        Usb24G = 2,
        UsbWired = 3
    }

    public enum DeviceKind
    {
        Other = 0,
        Mouse = 1,
        Keyboard = 2,
        Headset = 3,
        Gamepad = 4
    }

    public enum BatteryState
    {
        Unknown = 0,
        Discharging = 1,
        Charging = 2,
        Full = 3,
        Offline = 4
    }

    public sealed class BatteryReading
    {
        public int? Percent { get; set; }
        public int? Millivolts { get; set; }
        public BatteryState State { get; set; }
        public string Source { get; set; }
        public bool Estimated { get; set; }
        public DateTime UpdatedUtc { get; set; }

        public BatteryReading()
        {
            State = BatteryState.Unknown;
            Source = "";
            UpdatedUtc = DateTime.UtcNow;
        }

        public static BatteryReading Unknown(string source)
        {
            BatteryReading r = new BatteryReading();
            r.Source = source ?? "";
            return r;
        }
    }

    public sealed class PeripheralDevice
    {
        public string Key { get; set; }
        public string Name { get; set; }
        public string Alias { get; set; }
        public string Detail { get; set; }
        public string Address { get; set; }
        public TransportKind Transport { get; set; }
        public DeviceKind Kind { get; set; }
        public int? Battery { get; set; }
        public int? Millivolts { get; set; }
        public BatteryState State { get; set; }
        public bool Connected { get; set; }
        public bool Estimated { get; set; }
        public string Source { get; set; }
        public DateTime UpdatedUtc { get; set; }
        public bool IsDemo { get; set; }
        public bool Hidden { get; set; }
        public int Order { get; set; }
        public bool IsManual { get; set; }
        public string UnavailableReason { get; set; }
        public int VendorId { get; set; }
        public int ProductId { get; set; }

        public PeripheralDevice()
        {
            Key = "";
            Name = "";
            Alias = "";
            Detail = "";
            Address = "";
            Source = "";
            UpdatedUtc = DateTime.UtcNow;
            State = BatteryState.Unknown;
            Order = 1000;
            UnavailableReason = "";
        }

        public string DisplayName
        {
            get
            {
                if (!string.IsNullOrWhiteSpace(Alias)) return Alias;
                if (!string.IsNullOrWhiteSpace(Name)) return Name;
                return "未知外设";
            }
        }

        public string BatteryText
        {
            get
            {
                if (!Battery.HasValue) return "—";
                return Battery.Value.ToString() + "%";
            }
        }

        public string TransportText
        {
            get
            {
                switch (Transport)
                {
                    case TransportKind.Bluetooth:
                        return "蓝牙";
                    case TransportKind.Usb24G:
                        return "2.4G";
                    case TransportKind.UsbWired:
                        return "USB";
                    default:
                        return "未知连接";
                }
            }
        }

        public string StateText
        {
            get
            {
                if (!Battery.HasValue)
                    return Connected ? "在线" : "离线";
                switch (State)
                {
                    case BatteryState.Charging:
                        return "充电中";
                    case BatteryState.Full:
                        return "已充满";
                    case BatteryState.Discharging:
                        return Connected ? "放电中" : "离线";
                    case BatteryState.Offline:
                        return "离线";
                    default:
                        return Connected ? "状态未知" : "离线";
                }
            }
        }

        public string Summary
        {
            get
            {
                string s = TransportText;
                if (!string.IsNullOrEmpty(Detail)) s += " · " + Detail;
                if (!Connected) s += " · 离线";
                if (!Battery.HasValue)
                    s += string.IsNullOrEmpty(UnavailableReason) ? " · 未上报电量" : " · " + UnavailableReason;
                if (Estimated) s += " · 估算";
                if (IsManual) s += " · 手动加入";
                return s;
            }
        }

        public void ApplyReading(BatteryReading reading, bool connected, string sourceFallback)
        {
            if (reading != null)
            {
                Battery = reading.Percent;
                Millivolts = reading.Millivolts;
                State = reading.State;
                Estimated = reading.Estimated;
                Source = string.IsNullOrEmpty(reading.Source) ? sourceFallback : reading.Source;
                UpdatedUtc = reading.UpdatedUtc;
            }
            Connected = connected;
            if (!Battery.HasValue && !connected) State = BatteryState.Offline;
        }
    }

    public sealed class DeviceSnapshot
    {
        public List<PeripheralDevice> Devices { get; set; }
        public DateTime ScannedUtc { get; set; }
        public string Error { get; set; }
        public bool DemoMode { get; set; }

        public DeviceSnapshot()
        {
            Devices = new List<PeripheralDevice>();
            ScannedUtc = DateTime.UtcNow;
            Error = "";
        }
    }

    public sealed class CachedDevice
    {
        public string Key { get; set; }
        public string Name { get; set; }
        public string Detail { get; set; }
        public string Address { get; set; }
        public TransportKind Transport { get; set; }
        public DeviceKind Kind { get; set; }
        public int? Battery { get; set; }
        public int? Millivolts { get; set; }
        public BatteryState State { get; set; }
        public bool Estimated { get; set; }
        public string Source { get; set; }
        public DateTime UpdatedUtc { get; set; }
    }

    public sealed class DeviceCacheFile
    {
        public Dictionary<string, CachedDevice> Devices { get; set; }
        public DateTime SavedUtc { get; set; }

        public DeviceCacheFile()
        {
            Devices = new Dictionary<string, CachedDevice>(StringComparer.OrdinalIgnoreCase);
            SavedUtc = DateTime.UtcNow;
        }
    }
}
