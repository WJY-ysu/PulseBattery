using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;

namespace PulseBattery.Core
{
    internal sealed class HidppBattery
    {
        public int DeviceIndex { get; set; }
        public int? Percent { get; set; }
        public int? Millivolts { get; set; }
        public BatteryState State { get; set; }
        public bool Estimated { get; set; }
        public string Note { get; set; }

        public HidppBattery()
        {
            State = BatteryState.Unknown;
            Note = "";
        }
    }

    /// <summary>
    /// 罗技 HID++ 2.0 适配器。只读取无副作用的标准电量 Feature：
    /// 0x1000 Battery Level Status / 0x1004 Unified Battery / 0x1001 Battery Voltage。
    /// 不修改 DPI、灯光、按键等任何设备状态。
    /// </summary>
    internal static class HidPlusPlus
    {
        private const ushort FeatureBatteryStatus = 0x1000;
        private const ushort FeatureBatteryVoltage = 0x1001;
        private const ushort FeatureUnifiedBattery = 0x1004;

        public static List<HidppBattery> Read(HidDeviceInfo receiver)
        {
            List<HidppBattery> result = new List<HidppBattery>();
            if (receiver == null || !receiver.IsHidppCandidate) return result;

            using (HidppTransport transport = new HidppTransport(receiver))
            {
                if (!transport.IsOpen) return result;

                int[] indexes = new int[] { 0xFF, 1, 2, 3, 4, 5, 6 };
                for (int i = 0; i < indexes.Length; i++)
                {
                    HidppBattery battery = ReadIndex(transport, indexes[i]);
                    if (battery != null) result.Add(battery);
                }
            }
            return result;
        }

        private static HidppBattery ReadIndex(HidppTransport transport, int index)
        {
            try
            {
                ushort feature = FindFeature(transport, index, FeatureBatteryStatus);
                byte function = 0;
                bool voltageOnly = false;
                if (feature == 0)
                {
                    feature = FindFeature(transport, index, FeatureUnifiedBattery);
                    function = 0;
                }
                if (feature == 0)
                {
                    feature = FindFeature(transport, index, FeatureBatteryVoltage);
                    function = 1;
                    voltageOnly = true;
                }
                if (feature == 0) return null;

                byte[] response = transport.Call(index, feature, function, 1, null);
                if (response == null || response.Length < 7) return null;
                if (response[3] >> 4 == 0x08) return null;

                HidppBattery battery = new HidppBattery();
                battery.DeviceIndex = index;

                if (voltageOnly)
                {
                    int mv = (response[4] << 8) | response[5];
                    battery.Millivolts = mv;
                    battery.Percent = EstimatePercentFromMillivolts(mv);
                    battery.Estimated = true;
                    battery.Note = "电压估算";
                }
                else
                {
                    int level = response[4];
                    int status = response[6];
                    if (level < 0 || level > 100) return null;
                    battery.Percent = level;
                    battery.State = MapStatus(status);
                    battery.Note = "HID++";
                }

                if (battery.Percent.HasValue)
                {
                    Logger.Info(string.Format(
                        "HID++ 电量: index={0}, feature=0x{1:X4}, {2}%{3}, state={4}",
                        index, feature, battery.Percent.Value,
                        battery.Estimated ? "(估算)" : "", battery.State));
                    return battery;
                }
            }
            catch (Exception ex)
            {
                Logger.Warn("HID++ 读取失败(index=" + index + "): " + ex.Message);
            }
            return null;
        }

        private static ushort FindFeature(HidppTransport transport, int deviceIndex, ushort featureId)
        {
            byte[] data = new byte[] { (byte)(featureId >> 8), (byte)(featureId & 0xFF) };
            byte[] response = transport.Call(deviceIndex, 0x00, 0x00, 1, data);
            if (response == null || response.Length < 6) return 0;
            if (response[3] >> 4 == 0x08) return 0;

            // HID++ 2.0 的 GetFeature 返回位置在不同设备/长短报文上有差异。
            int[] candidates = new int[] { 6, 4, 5 };
            for (int i = 0; i < candidates.Length; i++)
            {
                int pos = candidates[i];
                if (pos < response.Length && response[pos] != 0)
                    return response[pos];
            }
            return 0;
        }

        private static BatteryState MapStatus(int status)
        {
            switch (status)
            {
                case 0: return BatteryState.Discharging;
                case 1:
                case 2:
                case 4:
                    return BatteryState.Charging;
                case 3: return BatteryState.Full;
                default: return BatteryState.Unknown;
            }
        }

        private static int EstimatePercentFromMillivolts(int mv)
        {
            // 仅作参考：单节锂电池 3.0V-4.2V 的粗略线性映射，UI 会标注“估算”。
            if (mv <= 0) return 0;
            double pct = (mv - 3000.0) / 1200.0 * 100.0;
            if (pct < 0) pct = 0;
            if (pct > 100) pct = 100;
            return (int)Math.Round(pct);
        }
    }

    internal sealed class HidppTransport : IDisposable
    {
        private const int TimeoutMs = 220;

        private readonly IntPtr _handle;
        private readonly IntPtr _event;
        private readonly int _inputLength;
        private readonly int _outputLength;
        private readonly bool _longReports;
        private bool _disposed;

        public bool IsOpen
        {
            get { return _handle != IntPtr.Zero && _handle != new IntPtr(-1); }
        }

        public HidppTransport(HidDeviceInfo receiver)
        {
            int input = Math.Max(7, (int)receiver.InputReportLength);
            int output = Math.Max(7, (int)receiver.OutputReportLength);
            _longReports = input >= 20 && output >= 20;
            _inputLength = _longReports ? 20 : Math.Min(20, input);
            _outputLength = _longReports ? 20 : Math.Min(20, output);

            _handle = HidBattery.OpenHandle(
                receiver.Path,
                NativeMethods.GENERIC_READ | NativeMethods.GENERIC_WRITE,
                true);
            if (!IsOpen) return;

            NativeMethods.HidD_SetNumInputBuffers(_handle, 64);
            _event = NativeMethods.CreateEvent(IntPtr.Zero, true, false, null);
            if (_event == IntPtr.Zero)
            {
                NativeMethods.CloseHandle(_handle);
                _handle = IntPtr.Zero;
            }
        }

        public byte[] Call(int deviceIndex, int featureIndex, int function, int softwareId, byte[] data)
        {
            if (!IsOpen) return null;
            for (int attempt = 0; attempt < 2; attempt++)
            {
                bool useLong = attempt == 0 && _longReports;
                int length = useLong ? 20 : 7;
                byte[] buffer = new byte[length];
                buffer[0] = (byte)(useLong ? 0x11 : 0x10);
                buffer[1] = (byte)deviceIndex;
                buffer[2] = (byte)featureIndex;
                buffer[3] = (byte)(((function & 0x0F) << 4) | (softwareId & 0x0F));
                if (data != null)
                {
                    for (int i = 0; i < data.Length && 4 + i < length; i++)
                        buffer[4 + i] = data[i];
                }

                if (Write(buffer, length))
                {
                    byte[] response = ReadResponse(deviceIndex, featureIndex);
                    if (response != null) return response;
                }
                if (!_longReports) break;
            }
            return null;
        }

        private bool Write(byte[] buffer, int length)
        {
            GCHandle pinned = GCHandle.Alloc(buffer, GCHandleType.Pinned);
            try
            {
                NativeMethods.OVERLAPPED ov = new NativeMethods.OVERLAPPED();
                ov.hEvent = _event;
                NativeMethods.ResetEvent(_event);
                IntPtr written = Marshal.AllocHGlobal(4);
                try
                {
                    bool ok = NativeMethods.WriteFile(
                        _handle, pinned.AddrOfPinnedObject(), length, written, ref ov);
                    if (!ok)
                    {
                        int err = Marshal.GetLastWin32Error();
                        if (err != NativeMethods.ERROR_IO_PENDING)
                        {
                            Cancel(ref ov);
                            return false;
                        }
                        if (NativeMethods.WaitForSingleObject(_event, TimeoutMs) != NativeMethods.WAIT_OBJECT_0)
                        {
                            Cancel(ref ov);
                            return false;
                        }
                    }
                    int transferred;
                    return NativeMethods.GetOverlappedResult(_handle, ref ov, out transferred, false);
                }
                finally
                {
                    Marshal.FreeHGlobal(written);
                }
            }
            finally
            {
                pinned.Free();
            }
        }

        private byte[] ReadResponse(int deviceIndex, int featureIndex)
        {
            long deadline = Environment.TickCount + TimeoutMs;
            while (Environment.TickCount < deadline)
            {
                byte[] buffer = new byte[_inputLength];
                GCHandle pinned = GCHandle.Alloc(buffer, GCHandleType.Pinned);
                try
                {
                    NativeMethods.OVERLAPPED ov = new NativeMethods.OVERLAPPED();
                    ov.hEvent = _event;
                    NativeMethods.ResetEvent(_event);
                    IntPtr readPtr = Marshal.AllocHGlobal(4);
                    try
                    {
                        bool ok = NativeMethods.ReadFile(
                            _handle, pinned.AddrOfPinnedObject(), buffer.Length, readPtr, ref ov);
                        if (!ok)
                        {
                            int err = Marshal.GetLastWin32Error();
                            if (err != NativeMethods.ERROR_IO_PENDING)
                            {
                                Cancel(ref ov);
                                return null;
                            }
                            int remaining = (int)Math.Max(1, deadline - Environment.TickCount);
                            uint wait = NativeMethods.WaitForSingleObject(_event, (uint)Math.Min(TimeoutMs, remaining));
                            if (wait != NativeMethods.WAIT_OBJECT_0)
                            {
                                Cancel(ref ov);
                                return null;
                            }
                        }

                        int transferred;
                        if (!NativeMethods.GetOverlappedResult(_handle, ref ov, out transferred, false) || transferred < 4)
                            continue;

                        byte reportId = buffer[0];
                        if (reportId != 0x10 && reportId != 0x11) continue;
                        int responseIndex = buffer[1];
                        int responseFeature = buffer[2];
                        if (responseIndex != deviceIndex) continue;
                        if (responseFeature != 0 && responseFeature != featureIndex) continue;

                        byte[] result = new byte[transferred];
                        Array.Copy(buffer, result, transferred);
                        return result;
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
            return null;
        }

        private void Cancel(ref NativeMethods.OVERLAPPED ov)
        {
            if (!IsOpen) return;
            try
            {
                NativeMethods.CancelIoEx(_handle, ref ov);
            }
            catch
            {
            }
        }

        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            if (_event != IntPtr.Zero) NativeMethods.CloseHandle(_event);
            if (IsOpen) NativeMethods.CloseHandle(_handle);
        }
    }
}
