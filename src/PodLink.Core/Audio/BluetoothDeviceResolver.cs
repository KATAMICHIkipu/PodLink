using System.Text.RegularExpressions;
using Windows.Devices.Enumeration;

namespace PodLink.Core.Audio;

/// <summary>根据音频端点的 ContainerId 找到对应的蓝牙设备，取出地址与苹果 VID/PID。</summary>
internal static partial class BluetoothDeviceResolver
{
    public sealed record Info(ulong Address, ushort ProductId, string Name);

    private static readonly Dictionary<Guid, Info?> Cache = new();

    [GeneratedRegex(@"VID&0001004C_PID&([0-9A-F]{4})", RegexOptions.IgnoreCase)]
    private static partial Regex ApplePid();

    [GeneratedRegex(@"^BTHENUM\\DEV_([0-9A-F]{12})\\", RegexOptions.IgnoreCase)]
    private static partial Regex DevInstance();

    [GeneratedRegex(@"&([0-9A-F]{12})_C[0-9A-F]{8}$", RegexOptions.IgnoreCase)]
    private static partial Regex ServiceInstance();

    public static void ClearCache() { lock (Cache) Cache.Clear(); }

    public static Info? Resolve(Guid containerId)
    {
        lock (Cache)
        {
            if (Cache.TryGetValue(containerId, out var cached)) return cached;
        }
        Info? result = null;
        try
        {
            string aqs = $"System.Devices.ContainerId:=\"{{{containerId}}}\"";
            var props = new[] { "System.Devices.HardwareIds", "System.Devices.DeviceInstanceId" };
            var devices = DeviceInformation.FindAllAsync(aqs, props, DeviceInformationKind.Device).AsTask().GetAwaiter().GetResult();

            ushort? pid = null;
            ulong? addr = null;
            string? name = null;
            foreach (var d in devices)
            {
                string inst = d.Properties.TryGetValue("System.Devices.DeviceInstanceId", out var i) ? i as string ?? "" : "";
                if (d.Properties.TryGetValue("System.Devices.HardwareIds", out var h) && h is string[] hwids)
                {
                    foreach (var hw in hwids)
                    {
                        var m = ApplePid().Match(hw);
                        if (m.Success) pid ??= Convert.ToUInt16(m.Groups[1].Value, 16);
                    }
                }
                var dm = DevInstance().Match(inst);
                if (dm.Success)
                {
                    addr = Convert.ToUInt64(dm.Groups[1].Value, 16);
                    name = d.Name;
                }
                else if (addr is null)
                {
                    var sm = ServiceInstance().Match(inst);
                    if (sm.Success && inst.StartsWith("BTHENUM", StringComparison.OrdinalIgnoreCase))
                        addr = Convert.ToUInt64(sm.Groups[1].Value, 16);
                }
            }
            if (pid is not null && addr is not null)
                result = new Info(addr.Value, pid.Value, name ?? "AirPods");
        }
        catch (Exception ex)
        {
            Diagnostics.Log.Error("解析蓝牙设备失败", ex);
        }
        lock (Cache) Cache[containerId] = result;
        return result;
    }
}
