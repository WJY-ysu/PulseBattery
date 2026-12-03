using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;

namespace PulseBattery.Core
{
    /// <summary>
    /// 针对本机两款 2.4G 设备的适配：
    /// - 英菲克 1D57:FA60：Beken 接收器，输入报告 03 xx 40 state percent；
    /// - 迈从 G75 V2 41E4:2001：读取 MCHOSE HUB 写入的只读状态缓存（HID 查询协议待补）。
    /// </summary>
    internal static class VendorBattery
    {
        public sealed class MchoseState
        {
            public string DeviceName { get; set; }
            public int Percent { get; set; }
            public BatteryState State { get; set; }
            public DateTime UpdatedUtc { get; set; }
            public int ChargeStatus { get; set; }
        }

        public static BatteryReading TryReadBeken(HidDeviceInfo info)        {
            if (info == null || info.InputReportLength < 5) return null;
            IntPtr handle = HidBattery.OpenHandle(info.Path, NativeMethods.GENERIC_READ, true);
            if (handle == IntPtr.Zero) return null;
            IntPtr evt = NativeMethods.CreateEvent(IntPtr.Zero, true, false, null);
            if (evt == IntPtr.Zero)
            {
                NativeMethods.CloseHandle(handle);
                return null;
            }

            try
            {
                NativeMethods.HidD_SetNumInputBuffers(handle, 32);
                long deadline = DateTime.UtcNow.Ticks + 2600L * 10000L;
                while (DateTime.UtcNow.Ticks < deadline)
                {
                    byte[] buffer = new byte[info.InputReportLength];
                    GCHandle pinned = GCHandle.Alloc(buffer, GCHandleType.Pinned);
                    NativeMethods.OVERLAPPED ov = new NativeMethods.OVERLAPPED();
                    ov.hEvent = evt;
                    NativeMethods.ResetEvent(evt);
                    try
                    {
                        IntPtr readPtr = Marshal.AllocHGlobal(4);
                        try
                        {
                            bool ok = NativeMethods.ReadFile(
                                handle, pinned.AddrOfPinnedObject(), buffer.Length, readPtr, ref ov);
                            if (!ok)
                            {
                                int err = Marshal.GetLastWin32Error();
                                if (err != NativeMethods.ERROR_IO_PENDING)
                                    return null;
                                if (NativeMethods.WaitForSingleObject(evt, 450) != NativeMethods.WAIT_OBJECT_0)
                                {
                                    NativeMethods.CancelIoEx(handle, ref ov);
                                    continue;
                                }
                            }

                            int transferred;
                            if (!NativeMethods.GetOverlappedResult(handle, ref ov, out transferred, false)
                                || transferred < 5)
                                continue;

                            BatteryReading reading = ParseBeken(buffer, transferred);
                            if (reading != null) return reading;
                        }
                        finally
                        {
                            Marshal.FreeHGlobal(readPtr);
                        }
                    }
                    finally
                    {
                        pinned.Free();
                    }
                }
            }
            catch (Exception ex)
            {
                Logger.Warn("Beken 2.4G 电量读取失败: " + ex.Message);
            }
            finally
            {
                NativeMethods.CloseHandle(evt);
                NativeMethods.CloseHandle(handle);
            }
            return null;
        }

        private static BatteryReading ParseBeken(byte[] data, int length)
        {
            // 官方接收器广播：03 xx 40 <state> <percent>，percent 为 0-100。
            for (int i = 0; i + 4 < length; i++)
            {
                if (data[i] != 0x03 || data[i + 2] != 0x40) continue;
                int percent = data[i + 4];
                if (percent < 0 || percent > 100) continue;
                int state = data[i + 3];
                BatteryReading reading = new BatteryReading();
                reading.Percent = percent;
                reading.State = state == 3
                    ? (percent >= 100 ? BatteryState.Full : BatteryState.Charging)
                    : (percent >= 100 ? BatteryState.Full : BatteryState.Discharging);
                reading.Source = "Beken 2.4G 电量广播";
                reading.UpdatedUtc = DateTime.UtcNow;
                Logger.Info("Beken 2.4G 电量: " + percent + "% state=" + state
                    + " raw=" + BitConverter.ToString(data, i, 5));
                return reading;
            }
            return null;
        }

        public static BatteryReading TryReadMchose(HidDeviceInfo info)
        {
            if (info == null || info.UsagePage != 0xFF02 || info.OutputReportLength < 20
                || info.InputReportLength < 20)
                return null;

            IntPtr handle = HidBattery.OpenHandle(
                info.Path, NativeMethods.GENERIC_READ | NativeMethods.GENERIC_WRITE, true);
            if (handle == IntPtr.Zero) return null;
            IntPtr evt = NativeMethods.CreateEvent(IntPtr.Zero, true, false, null);
            if (evt == IntPtr.Zero)
            {
                NativeMethods.CloseHandle(handle);
                return null;
            }

            try
            {
                NativeMethods.HidD_SetNumInputBuffers(handle, 32);
                byte[] frame = new byte[20];
                frame[0] = 0x13;
                frame[1] = 0x4A;
                frame[2] = 0x00;
                frame[4] = 0x01;
                byte sum = 0;
                for (int i = 0; i < 19; i++) sum += frame[i];
                frame[19] = sum;

                for (int attempt = 0; attempt < 2; attempt++)
                {
                    if (!WriteFrame(handle, evt, frame)) continue;
                    BatteryReading reading = ReadMchoseReply(handle, evt, 650);
                    if (reading != null) return reading;
                    Thread.Sleep(80);
                }
            }
            catch (Exception ex)
            {
                Logger.Warn("MCHOSE HID 电量读取失败: " + ex.Message);
            }
            finally
            {
                NativeMethods.CloseHandle(evt);
                NativeMethods.CloseHandle(handle);
            }
            return null;
        }

        private static bool WriteFrame(IntPtr handle, IntPtr evt, byte[] frame)
        {
            GCHandle pinned = GCHandle.Alloc(frame, GCHandleType.Pinned);
            NativeMethods.OVERLAPPED ov = new NativeMethods.OVERLAPPED();
            ov.hEvent = evt;
            NativeMethods.ResetEvent(evt);
            IntPtr written = Marshal.AllocHGlobal(4);
            try
            {
                bool ok = NativeMethods.WriteFile(
                    handle, pinned.AddrOfPinnedObject(), frame.Length, written, ref ov);
                if (!ok)
                {
                    int err = Marshal.GetLastWin32Error();
                    if (err != NativeMethods.ERROR_IO_PENDING) return false;
                    if (NativeMethods.WaitForSingleObject(evt, 350) != NativeMethods.WAIT_OBJECT_0)
                    {
                        NativeMethods.CancelIoEx(handle, ref ov);
                        return false;
                    }
                }
                int transferred;
                return NativeMethods.GetOverlappedResult(handle, ref ov, out transferred, false)
                    && transferred == frame.Length;
            }
            finally
            {
                Marshal.FreeHGlobal(written);
                pinned.Free();
            }
        }

        private static BatteryReading ReadMchoseReply(IntPtr handle, IntPtr evt, int milliseconds)
        {
            long deadline = DateTime.UtcNow.Ticks + milliseconds * 10000L;
            while (DateTime.UtcNow.Ticks < deadline)
            {
                byte[] buffer = new byte[20];
                GCHandle pinned = GCHandle.Alloc(buffer, GCHandleType.Pinned);
                NativeMethods.OVERLAPPED ov = new NativeMethods.OVERLAPPED();
                ov.hEvent = evt;
                NativeMethods.ResetEvent(evt);
                IntPtr readPtr = Marshal.AllocHGlobal(4);
                try
                {
                    bool ok = NativeMethods.ReadFile(
                        handle, pinned.AddrOfPinnedObject(), buffer.Length, readPtr, ref ov);
                    if (!ok)
                    {
                        int err = Marshal.GetLastWin32Error();
                        if (err != NativeMethods.ERROR_IO_PENDING) return null;
                        if (NativeMethods.WaitForSingleObject(evt, 300) != NativeMethods.WAIT_OBJECT_0)
                        {
                            NativeMethods.CancelIoEx(handle, ref ov);
                            continue;
                        }
                    }
                    int transferred;
                    if (!NativeMethods.GetOverlappedResult(handle, ref ov, out transferred, false)
                        || transferred < 7)
                        continue;

                    BatteryReading reading = ParseMchose(buffer);
                    if (reading != null) return reading;
                }
                finally
                {
                    Marshal.FreeHGlobal(readPtr);
                    pinned.Free();
                }
            }
            return null;
        }

        private static BatteryReading ParseMchose(byte[] data)
        {
            if (data[0] != 0x13 || data[1] != 0x4A || data[2] != 0x01) return null;
            int percent = data[5];
            if (percent < 0 || percent > 100) return null;
            int power = data[6];
            BatteryReading reading = new BatteryReading();
            reading.Percent = percent;
            reading.State = power == 2 || power == 3
                ? (percent >= 100 ? BatteryState.Full : BatteryState.Charging)
                : (percent >= 100 ? BatteryState.Full : BatteryState.Discharging);
            reading.Source = "BY 2.4G 直读";
            reading.UpdatedUtc = DateTime.UtcNow;
            Logger.Info("MCHOSE 2.4G 电量: " + percent + "% power=" + power
                + " raw=" + BitConverter.ToString(data));
            return reading;
        }

        public static MchoseState TryReadMchoseState()        {
            try
            {
                string path = Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
                    "MCHOSEHUB", "files", "config", "mc_main_store_key.json");
                if (!File.Exists(path)) return null;                var root = JsonUtil.Deserialize<Dictionary<string, object>>(File.ReadAllText(path));
                object listObj;
                if (root == null || !root.TryGetValue("webIndexList", out listObj)) return null;
                System.Collections.IEnumerable list = listObj as System.Collections.IEnumerable;
                if (list == null) return null;

                foreach (object entry in list)
                {
                    var item = entry as Dictionary<string, object>;
                    if (item == null) continue;
                    int vendor = ToInt(item, "vendorId");
                    int product = ToInt(item, "productId");
                    if (vendor != 0x41E4 || product != 0x2001) continue;
                    int percent = ToInt(item, "batteryLevel");
                    if (percent < 0 || percent > 100) continue;

                    MchoseState state = new MchoseState();
                    state.DeviceName = ToStringValue(item, "deviceName");
                    state.Percent = percent;
                    state.ChargeStatus = ToInt(item, "chargeStatus");
                    state.State = state.ChargeStatus == 1 || state.ChargeStatus == 2
                        ? BatteryState.Charging
                        : (percent >= 100 ? BatteryState.Full : BatteryState.Discharging);
                    state.UpdatedUtc = File.GetLastWriteTimeUtc(path);
                    Logger.Info("MCHOSE HUB 型号: " + state.DeviceName);
                    return state;
                }
            }
            catch (Exception ex)
            {
                Logger.Warn("MCHOSE HUB 状态读取失败: " + ex.Message);
            }
            return null;
        }

        private static int ToInt(Dictionary<string, object> item, string key)
        {
            object value;
            if (!item.TryGetValue(key, out value) || value == null) return -1;
            try { return Convert.ToInt32(value); }
            catch { return -1; }
        }

        private static string ToStringValue(Dictionary<string, object> item, string key)
        {
            object value;
            if (!item.TryGetValue(key, out value) || value == null) return "";
            return value.ToString();
        }
    }
}
