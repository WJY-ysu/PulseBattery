using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;

namespace PulseBattery.Core
{
    /// <summary>
    /// Windows 设置页蓝牙电量同源数据。
    /// 电量通常落在 HFP "Hands-Free AG" 配置节点上，而不是设备本身；
    /// 节点之间通过 ContainerId 关联。属性：
    /// {104EA319-6EE2-4701-BD47-8DDBF425BBE5} 2，Byte，百分比。
    /// </summary>
    internal static class BluetoothPowerData
    {
        private static readonly Guid BluetoothClassGuid = new Guid("e0cbf06c-cd8b-4647-bb8a-263b43f0f974");
        private static readonly Guid BatteryPropertyGuid = new Guid("104EA319-6EE2-4701-BD47-8DDBF425BBE5");
        private static readonly Guid ContainerPropertyGuid = new Guid("8c7ed206-3f8a-4827-b3ab-ae9e1faefc6c");

        public sealed class Result
        {
            public Dictionary<string, int> ByAddress;
            public Dictionary<string, int> ByContainer;

            public Result()
            {
                ByAddress = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
                ByContainer = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            }
        }

        public static Result Read()
        {
            Result result = new Result();
            IntPtr set = NativeMethods.SetupDiGetClassDevs(
                IntPtr.Zero, null, IntPtr.Zero,
                NativeMethods.DIGCF_PRESENT | NativeMethods.DIGCF_ALLCLASSES);
            if (set == IntPtr.Zero) return result;
            try
            {
                NativeMethods.DEVPROPKEY batteryKey = MakeKey(BatteryPropertyGuid, 2);
                NativeMethods.DEVPROPKEY containerKey = MakeKey(ContainerPropertyGuid, 2);

                for (int index = 0; ; index++)
                {
                    NativeMethods.SP_DEVINFO_DATA info = new NativeMethods.SP_DEVINFO_DATA();
                    info.cbSize = Marshal.SizeOf(typeof(NativeMethods.SP_DEVINFO_DATA));
                    if (!NativeMethods.SetupDiEnumDeviceInfo(set, index, ref info)) break;

                    string instanceId = NativeMethods.GetDeviceInstanceId(set, ref info);
                    if (instanceId.IndexOf("BTHENUM\\", StringComparison.OrdinalIgnoreCase) != 0
                        && instanceId.IndexOf("BTHLE\\", StringComparison.OrdinalIgnoreCase) != 0)
                        continue;

                    string address = ExtractAddress(instanceId);
                    string container = ReadContainer(set, ref info, ref containerKey);
                    int percent;
                    if (!TryReadBattery(set, ref info, ref batteryKey, out percent)
                        || percent <= 0 || percent > 100)
                        continue;

                    if (!string.IsNullOrEmpty(container)) result.ByContainer[Normalize(container)] = percent;
                    if (!string.IsNullOrEmpty(address)) result.ByAddress[address] = percent;
                    Logger.Info("Windows 蓝牙电量属性: " + percent + "% node=" + instanceId
                        + " container=" + container);
                }
            }
            catch (Exception ex)
            {
                Logger.Warn("蓝牙 PnP 电量读取失败: " + ex.Message);
            }
            finally
            {
                NativeMethods.SetupDiDestroyDeviceInfoList(set);
            }
            if (result.ByContainer.Count > 0 || result.ByAddress.Count > 0)
                Logger.Info("Windows 蓝牙 PnP 电量节点数: " + result.ByContainer.Count);
            return result;
        }

        private static NativeMethods.DEVPROPKEY MakeKey(Guid guid, uint pid)
        {
            NativeMethods.DEVPROPKEY key = new NativeMethods.DEVPROPKEY();
            key.fmtid = guid;
            key.pid = pid;
            return key;
        }

        private static string ReadContainer(
            IntPtr set,
            ref NativeMethods.SP_DEVINFO_DATA info,
            ref NativeMethods.DEVPROPKEY key)
        {
            uint type;
            int required;
            byte[] buffer = new byte[16];
            if (NativeMethods.SetupDiGetDeviceProperty(
                set, ref info, ref key, out type, buffer, buffer.Length, out required, 0)
                && required >= 16)
            {
                return new Guid(buffer).ToString();
            }
            return "";
        }

        private static bool TryReadBattery(
            IntPtr set,
            ref NativeMethods.SP_DEVINFO_DATA info,
            ref NativeMethods.DEVPROPKEY key,
            out int percent)
        {
            percent = -1;
            uint type;
            int required;
            byte[] buffer = new byte[16];
            if (NativeMethods.SetupDiGetDeviceProperty(
                set, ref info, ref key, out type, buffer, buffer.Length, out required, 0)
                && required > 0 && type == 3)
            {
                percent = buffer[0];
                return true;
            }

            int size = buffer.Length;
            int status = NativeMethods.CM_Get_DevNode_Property(
                info.DevInst, ref key, out type, buffer, ref size, 0);
            if (status == 0 && size > 0 && type == 3)
            {
                percent = buffer[0];
                return true;
            }
            return false;
        }

        private static string ExtractAddress(string instanceId)
        {
            if (string.IsNullOrEmpty(instanceId)) return "";
            Match match = Regex.Match(instanceId, @"(?:BTHENUM|BTHLE)\\DEV_([0-9A-Fa-f]{12})", RegexOptions.IgnoreCase);
            if (!match.Success) return "";
            string mac = match.Groups[1].Value.ToUpperInvariant();
            return string.Join(":", new[]
            {
                mac.Substring(0, 2), mac.Substring(2, 2), mac.Substring(4, 2),
                mac.Substring(6, 2), mac.Substring(8, 2), mac.Substring(10, 2)
            });
        }

        public static string Normalize(string container)
        {
            if (string.IsNullOrEmpty(container)) return "";
            return container.Trim().Trim('{', '}').ToLowerInvariant();
        }
    }
}
