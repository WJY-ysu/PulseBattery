using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Text;

namespace PulseBattery.Core
{
    internal sealed class HidDeviceInfo
    {
        public string Path { get; set; }
        public string TopParentId { get; set; }
        public string ParentId { get; set; }
        public string InstanceId { get; set; }
        public string Product { get; set; }
        public string Manufacturer { get; set; }
        public string FriendlyName { get; set; }
        public string HardwareId { get; set; }
        public ushort VendorId { get; set; }
        public ushort ProductId { get; set; }
        public ushort UsagePage { get; set; }
        public ushort Usage { get; set; }
        public ushort InputReportLength { get; set; }
        public ushort OutputReportLength { get; set; }
        public ushort FeatureReportLength { get; set; }
        public bool IsHidppCandidate { get; set; }

        public HidDeviceInfo()
        {
            Path = "";
            TopParentId = "";
            ParentId = "";
            InstanceId = "";
            Product = "";
            Manufacturer = "";
            FriendlyName = "";
            HardwareId = "";
        }

        public bool IsUsb
        {
            get { return TopParentId.StartsWith("USB\\", StringComparison.OrdinalIgnoreCase); }
        }

        public bool IsBluetooth
        {
            get
            {
                return TopParentId.IndexOf("BTH", StringComparison.OrdinalIgnoreCase) >= 0
                    || ParentId.IndexOf("BTH", StringComparison.OrdinalIgnoreCase) >= 0
                    || Path.IndexOf("bth", StringComparison.OrdinalIgnoreCase) >= 0;
            }
        }

        public string BestName
        {
            get
            {
                if (!IsGenericName(Product)) return Product;
                if (!IsGenericName(FriendlyName)) return FriendlyName;
                if (!string.IsNullOrWhiteSpace(Product)) return Product;
                if (!string.IsNullOrWhiteSpace(FriendlyName)) return FriendlyName;
                return "2.4G 外设";
            }
        }

        public static bool IsGenericName(string name)
        {
            if (string.IsNullOrWhiteSpace(name)) return true;
            string n = name.Trim();
            if (n.IndexOf("USB Receiver", StringComparison.OrdinalIgnoreCase) >= 0) return true;
            if (n.IndexOf("USB 接收器", StringComparison.OrdinalIgnoreCase) >= 0) return true;
            if (n.IndexOf("2.4G Receiver", StringComparison.OrdinalIgnoreCase) >= 0) return true;
            if (n.IndexOf("Unifying", StringComparison.OrdinalIgnoreCase) >= 0) return true;
            if (n.IndexOf("Bolt", StringComparison.OrdinalIgnoreCase) >= 0) return true;
            if (n.IndexOf("HID-compliant", StringComparison.OrdinalIgnoreCase) >= 0) return true;
            if (n.IndexOf("HID 符合", StringComparison.OrdinalIgnoreCase) >= 0) return true;
            if (n.IndexOf("符合 HID", StringComparison.OrdinalIgnoreCase) >= 0) return true;
            if (n.IndexOf("HID Keyboard Device", StringComparison.OrdinalIgnoreCase) >= 0) return true;
            if (n.IndexOf("HID-compliant mouse", StringComparison.OrdinalIgnoreCase) >= 0) return true;
            if (n.IndexOf("USB 输入设备", StringComparison.OrdinalIgnoreCase) >= 0) return true;
            if (n.IndexOf("USB Input Device", StringComparison.OrdinalIgnoreCase) >= 0) return true;
            if (n.IndexOf("蓝牙", StringComparison.OrdinalIgnoreCase) >= 0) return true;
            if (n.IndexOf("Bluetooth", StringComparison.OrdinalIgnoreCase) >= 0) return true;
            return false;
        }
    }

    internal static class HidEnumerator
    {
        public static List<HidDeviceInfo> Enumerate()
        {
            List<HidDeviceInfo> result = new List<HidDeviceInfo>();
            Guid hidClass = NativeMethods.HidInterfaceGuid;
            IntPtr set = NativeMethods.SetupDiGetClassDevs(
                ref hidClass,
                null,
                IntPtr.Zero,
                NativeMethods.DIGCF_PRESENT | NativeMethods.DIGCF_DEVICEINTERFACE);
            if (set == IntPtr.Zero || set == new IntPtr(-1)) return result;

            try
            {
                int index = 0;
                while (true)
                {
                    NativeMethods.SP_DEVICE_INTERFACE_DATA did = new NativeMethods.SP_DEVICE_INTERFACE_DATA();
                    did.cbSize = Marshal.SizeOf(typeof(NativeMethods.SP_DEVICE_INTERFACE_DATA));
                    if (!NativeMethods.SetupDiEnumDeviceInterfaces(set, IntPtr.Zero, ref hidClass, index, ref did))
                        break;
                    index++;

                    int required;
                    NativeMethods.SP_DEVINFO_DATA info = new NativeMethods.SP_DEVINFO_DATA();
                    info.cbSize = Marshal.SizeOf(typeof(NativeMethods.SP_DEVINFO_DATA));
                    NativeMethods.SetupDiGetDeviceInterfaceDetail(
                        set, ref did, IntPtr.Zero, 0, out required, ref info);
                    if (required <= 0) continue;

                    IntPtr detail = Marshal.AllocHGlobal(required);
                    try
                    {
                        int cbSize = IntPtr.Size == 8 ? 8 : 4 + Marshal.SystemDefaultCharSize;
                        Marshal.WriteInt32(detail, cbSize);
                        info = new NativeMethods.SP_DEVINFO_DATA();
                        info.cbSize = Marshal.SizeOf(typeof(NativeMethods.SP_DEVINFO_DATA));
                        if (!NativeMethods.SetupDiGetDeviceInterfaceDetail(
                            set, ref did, detail, required, out required, ref info))
                            continue;

                        string path = Marshal.PtrToStringAuto(new IntPtr(detail.ToInt64() + 4));
                        if (string.IsNullOrEmpty(path)) continue;

                        HidDeviceInfo device = ProbeInterface(set, ref info, path);
                        if (device != null) result.Add(device);
                    }
                    finally
                    {
                        Marshal.FreeHGlobal(detail);
                    }
                }
            }
            catch (Exception ex)
            {
                Logger.Warn("HID 枚举异常: " + ex.Message);
            }
            finally
            {
                NativeMethods.SetupDiDestroyDeviceInfoList(set);
            }

            return result;
        }

        private static HidDeviceInfo ProbeInterface(IntPtr set, ref NativeMethods.SP_DEVINFO_DATA info, string path)
        {
            HidDeviceInfo device = new HidDeviceInfo();
            device.Path = path;
            device.InstanceId = NativeMethods.GetDeviceInstanceId(set, ref info);
            device.FriendlyName = NativeMethods.GetRegistryString(set, ref info, NativeMethods.SPDRP_FRIENDLYNAME);
            device.HardwareId = NativeMethods.GetRegistryString(set, ref info, NativeMethods.SPDRP_HARDWAREID);
            device.ParentId = GetParentId(info.DevInst);
            device.TopParentId = GetTopUsbParent(info.DevInst);

            IntPtr handle = HidBattery.OpenHandle(path, 0, false);
            if (handle == IntPtr.Zero) return null;
            try
            {
                NativeMethods.HIDD_ATTRIBUTES attrs = new NativeMethods.HIDD_ATTRIBUTES();
                attrs.Size = Marshal.SizeOf(typeof(NativeMethods.HIDD_ATTRIBUTES));
                if (NativeMethods.HidD_GetAttributes(handle, ref attrs))
                {
                    device.VendorId = attrs.VendorID;
                    device.ProductId = attrs.ProductID;
                }

                byte[] text = new byte[512];
                if (NativeMethods.HidD_GetProductString(handle, text, text.Length))
                    device.Product = NativeMethods.ReadWideString(text);
                Array.Clear(text, 0, text.Length);
                if (NativeMethods.HidD_GetManufacturerString(handle, text, text.Length))
                    device.Manufacturer = NativeMethods.ReadWideString(text);

                IntPtr preparsed;
                if (NativeMethods.HidD_GetPreparsedData(handle, out preparsed))
                {
                    try
                    {
                        NativeMethods.HIDP_CAPS caps = new NativeMethods.HIDP_CAPS();
                        if (NativeMethods.HidP_GetCaps(preparsed, ref caps) == NativeMethods.HIDP_STATUS_SUCCESS)
                        {
                            device.UsagePage = caps.UsagePage;
                            device.Usage = caps.Usage;
                            device.InputReportLength = caps.InputReportByteLength;
                            device.OutputReportLength = caps.OutputReportByteLength;
                            device.FeatureReportLength = caps.FeatureReportByteLength;
                        }
                    }
                    finally
                    {
                        NativeMethods.HidD_FreePreparsedData(preparsed);
                    }
                }

                device.IsHidppCandidate = device.VendorId == 0x046D
                    && (device.UsagePage == 0xFF00 || device.UsagePage == 0xFF43)
                    && device.OutputReportLength >= 7;
            }
            finally
            {
                NativeMethods.CloseHandle(handle);
            }

            return device;
        }

        internal static string GetParentId(uint devInst)
        {
            uint parent;
            if (NativeMethods.CM_Get_Parent(out parent, devInst, 0) != 0) return "";
            return NativeMethods.GetDevNodeId(parent);
        }

        internal static string GetTopUsbParent(uint devInst)
        {
            uint current = devInst;
            string best = "";
            for (int i = 0; i < 8; i++)
            {
                uint parent;
                if (NativeMethods.CM_Get_Parent(out parent, current, 0) != 0) break;
                string id = NativeMethods.GetDevNodeId(parent);
                if (string.IsNullOrEmpty(id)) break;
                best = id;
                if (id.StartsWith("USB\\", StringComparison.OrdinalIgnoreCase)
                    && id.IndexOf("&MI_", StringComparison.OrdinalIgnoreCase) < 0)
                    return id;
                if (!id.StartsWith("USB\\", StringComparison.OrdinalIgnoreCase)
                    && !id.StartsWith("HID\\", StringComparison.OrdinalIgnoreCase))
                    return id;
                current = parent;
            }
            return best;
        }
    }

    internal static class HidBattery
    {
        private struct BatteryUsage
        {
            public ushort Page;
            public ushort Usage;
            public int Priority;
        }

        private static readonly BatteryUsage[] StandardUsages =
        {
            new BatteryUsage { Page = 0x0006, Usage = 0x0020, Priority = 10 },
            new BatteryUsage { Page = 0x0085, Usage = 0x0066, Priority = 20 },
            new BatteryUsage { Page = 0x000D, Usage = 0x003B, Priority = 30 },
            new BatteryUsage { Page = 0x0085, Usage = 0x0001, Priority = 40 }
        };

        public static IntPtr OpenHandle(string path, uint access, bool overlapped)
        {
            uint flags = overlapped ? NativeMethods.FILE_FLAG_OVERLAPPED : 0;
            IntPtr handle = NativeMethods.CreateFile(
                path,
                access,
                NativeMethods.FILE_SHARE_READ | NativeMethods.FILE_SHARE_WRITE,
                IntPtr.Zero,
                NativeMethods.OPEN_EXISTING,
                flags,
                IntPtr.Zero);
            if (handle == new IntPtr(-1)) return IntPtr.Zero;
            return handle;
        }

        public static BatteryReading TryRead(HidDeviceInfo device)
        {
            IntPtr handle = OpenHandle(device.Path, 0, false);
            if (handle == IntPtr.Zero)
                handle = OpenHandle(device.Path, NativeMethods.GENERIC_READ, false);
            if (handle == IntPtr.Zero) return null;

            try
            {
                IntPtr preparsed;
                if (!NativeMethods.HidD_GetPreparsedData(handle, out preparsed)) return null;
                try
                {
                    NativeMethods.HIDP_CAPS caps = new NativeMethods.HIDP_CAPS();
                    if (NativeMethods.HidP_GetCaps(preparsed, ref caps) != NativeMethods.HIDP_STATUS_SUCCESS)
                        return null;

                    BatteryReading best = null;
                    int bestPriority = int.MaxValue;

                    if (caps.FeatureReportByteLength > 0)
                    {
                        BatteryReading feature = ReadReports(
                            handle, preparsed, caps.FeatureReportByteLength, NativeMethods.HidP_Feature, true);
                        if (feature != null)
                        {
                            best = feature;
                            bestPriority = feature.Percent.HasValue ? 20 : int.MaxValue;
                        }
                    }

                    if (caps.InputReportByteLength > 0)
                    {
                        BatteryReading input = ReadReports(
                            handle, preparsed, caps.InputReportByteLength, NativeMethods.HidP_Input, false);
                        if (input != null && input.Percent.HasValue && (best == null || !best.Percent.HasValue))
                        {
                            best = input;
                            bestPriority = 30;
                        }
                    }

                    if (best != null && best.Percent.HasValue)
                    {
                        best.Source = "HID 标准电量";
                        best.UpdatedUtc = DateTime.UtcNow;
                        return best;
                    }
                    return null;
                }
                finally
                {
                    NativeMethods.HidD_FreePreparsedData(preparsed);
                }
            }
            finally
            {
                NativeMethods.CloseHandle(handle);
            }
        }

        /// <summary>只读诊断：列出 Feature/Input 报告里的所有 Usage，帮助定位厂商电量字段。</summary>
        public static List<Dictionary<string, object>> DescribeCaps(HidDeviceInfo device)
        {
            List<Dictionary<string, object>> result = new List<Dictionary<string, object>>();
            IntPtr handle = OpenHandle(device.Path, 0, false);
            if (handle == IntPtr.Zero) handle = OpenHandle(device.Path, NativeMethods.GENERIC_READ, false);
            if (handle == IntPtr.Zero) return result;
            try
            {
                IntPtr preparsed;
                if (!NativeMethods.HidD_GetPreparsedData(handle, out preparsed)) return result;
                try
                {
                    DescribeReportCaps(preparsed, NativeMethods.HidP_Feature, "Feature", result);
                    DescribeReportCaps(preparsed, NativeMethods.HidP_Input, "Input", result);
                    DescribeReportCaps(preparsed, NativeMethods.HidP_Output, "Output", result);
                }
                finally
                {
                    NativeMethods.HidD_FreePreparsedData(preparsed);
                }
            }
            finally
            {
                NativeMethods.CloseHandle(handle);
            }
            return result;
        }

        private static void DescribeReportCaps(
            IntPtr preparsed,
            int reportType,
            string reportName,
            List<Dictionary<string, object>> output)
        {
            ushort count = 0;
            NativeMethods.HidP_GetValueCaps(reportType, null, ref count, preparsed);
            if (count == 0) return;
            if (count > 256) count = 256;
            NativeMethods.HIDP_VALUE_CAPS[] caps = new NativeMethods.HIDP_VALUE_CAPS[count];
            if (NativeMethods.HidP_GetValueCaps(reportType, caps, ref count, preparsed) != NativeMethods.HIDP_STATUS_SUCCESS)
                return;
            for (int i = 0; i < count; i++)
            {
                NativeMethods.HIDP_VALUE_CAPS cap = caps[i];
                Dictionary<string, object> item = new Dictionary<string, object>();
                item["Report"] = reportName;
                item["UsagePage"] = string.Format("0x{0:X4}", cap.UsagePage);
                item["UsageMin"] = string.Format("0x{0:X4}", cap.UsageMin);
                item["UsageMax"] = string.Format("0x{0:X4}", cap.UsageMax);
                item["ReportId"] = string.Format("0x{0:X2}", cap.ReportID);
                item["LogicalMin"] = cap.LogicalMin;
                item["LogicalMax"] = cap.LogicalMax;
                item["LinkCollection"] = cap.LinkCollection;
                item["BitField"] = string.Format("0x{0:X4}", cap.BitField);
                output.Add(item);
            }
        }

        private static BatteryReading ReadReports(
            IntPtr handle,
            IntPtr preparsed,
            int reportLength,
            int reportType,
            bool feature)
        {
            ushort count = 0;
            int status = NativeMethods.HidP_GetValueCaps(reportType, null, ref count, preparsed);
            if (status != NativeMethods.HIDP_STATUS_SUCCESS && count == 0) return null;
            if (count == 0) return null;
            if (count > 512) count = 512;

            NativeMethods.HIDP_VALUE_CAPS[] caps = new NativeMethods.HIDP_VALUE_CAPS[count];
            status = NativeMethods.HidP_GetValueCaps(reportType, caps, ref count, preparsed);
            if (status != NativeMethods.HIDP_STATUS_SUCCESS) return null;

            int bestPriority = int.MaxValue;
            int bestPercent = -1;
            int bestReportId = -1;
            ushort bestPage = 0;
            ushort bestUsage = 0;
            ushort bestLink = 0;
            int bestLogicalMax = 100;

            for (int i = 0; i < count; i++)
            {
                NativeMethods.HIDP_VALUE_CAPS cap = caps[i];
                int priority;
                ushort usage;
                if (!FindBatteryUsage(cap, out priority, out usage)) continue;
                if (priority >= bestPriority) continue;

                byte[] report = new byte[Math.Max(2, reportLength)];
                report[0] = cap.ReportID;
                bool ok;
                if (feature) ok = NativeMethods.HidD_GetFeature(handle, report, report.Length);
                else ok = NativeMethods.HidD_GetInputReport(handle, report, report.Length);
                if (!ok) continue;

                GCHandle pinned = GCHandle.Alloc(report, GCHandleType.Pinned);
                try
                {
                    uint value;
                    int get = NativeMethods.HidP_GetUsageValue(
                        reportType,
                        cap.UsagePage,
                        cap.LinkCollection,
                        usage,
                        out value,
                        preparsed,
                        pinned.AddrOfPinnedObject(),
                        (uint)report.Length);
                    if (get != NativeMethods.HIDP_STATUS_SUCCESS) continue;

                    int percent = Scale(value, cap.LogicalMin, cap.LogicalMax);
                    if (percent < 0) continue;
                    bestPercent = percent;
                    bestPriority = priority;
                    bestReportId = cap.ReportID;
                    bestPage = cap.UsagePage;
                    bestUsage = usage;
                    bestLink = cap.LinkCollection;
                    bestLogicalMax = cap.LogicalMax;
                }
                finally
                {
                    pinned.Free();
                }
            }

            if (bestPercent < 0) return null;

            BatteryReading reading = new BatteryReading();
            reading.Percent = bestPercent;
            reading.State = bestPercent >= 100 ? BatteryState.Full : BatteryState.Discharging;
            reading.Source = "HID 标准电量";
            reading.Estimated = false;
            reading.UpdatedUtc = DateTime.UtcNow;
            Logger.Info(string.Format(
                "HID 电量: {0}% (report=0x{1:X2}, page=0x{2:X4}, usage=0x{3:X4}, link={4}, logicalMax={5})",
                bestPercent, bestReportId, bestPage, bestUsage, bestLink, bestLogicalMax));
            return reading;
        }

        private static bool FindBatteryUsage(NativeMethods.HIDP_VALUE_CAPS cap, out int priority, out ushort usage)
        {
            priority = int.MaxValue;
            usage = 0;
            for (int i = 0; i < StandardUsages.Length; i++)
            {
                BatteryUsage candidate = StandardUsages[i];
                if (candidate.Page != cap.UsagePage) continue;
                if (cap.IsRange)
                {
                    if (candidate.Usage < cap.UsageMin || candidate.Usage > cap.UsageMax) continue;
                }
                else
                {
                    if (candidate.Usage != cap.UsageMin && candidate.Usage != cap.UsageMax) continue;
                }
                priority = candidate.Priority;
                usage = candidate.Usage;
                return true;
            }
            return false;
        }

        private static int Scale(uint value, int logicalMin, int logicalMax)
        {
            if (logicalMax <= 0) logicalMax = 100;
            if (value > int.MaxValue) return -1;
            int v = (int)value;
            if (v < 0) return -1;
            if (logicalMax == 100) return Math.Max(0, Math.Min(100, v));
            if (logicalMax == 255) return Math.Max(0, Math.Min(100, (int)Math.Round(v * 100.0 / 255.0)));
            if (v <= 100 && logicalMax <= 100) return v;
            return Math.Max(0, Math.Min(100, (int)Math.Round(v * 100.0 / logicalMax)));
        }
    }
}
