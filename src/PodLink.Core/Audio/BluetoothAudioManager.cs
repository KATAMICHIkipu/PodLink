using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
using PodLink.Core.Audio.Interop;
using PodLink.Core.Diagnostics;

namespace PodLink.Core.Audio;

/// <summary>Windows 默认设备的三种角色（与 ERole 数值一致）。</summary>
public enum AudioRole { Console = 0, Multimedia = 1, Communications = 2 }

public sealed record AudioEndpointRef(string EndpointId, bool IsRender, string FilterId, string FriendlyName);

/// <summary>一副已配对的苹果蓝牙耳机（从 Windows 音频端点反查得到）。</summary>
public sealed record AppleAudioDevice(ulong Address, ushort ProductId, string Name, IReadOnlyList<AudioEndpointRef> Endpoints)
{
    public string AddressText => string.Join(":", Enumerable.Range(0, 6).Select(i => ((Address >> (40 - 8 * i)) & 0xFF).ToString("X2")));
    public AudioEndpointRef? RenderEndpoint => Endpoints.FirstOrDefault(e => e.IsRender);
}

/// <summary>
/// 通过 Core Audio 拓扑找到蓝牙耳机对应的 KS Filter，
/// 并用 KSPROPSETID_BtAudio 的 ONESHOT_RECONNECT / ONESHOT_DISCONNECT 让 Windows 连接或断开耳机。
/// 所有方法都应在 MTA 线程上调用（线程池线程即可）。
/// </summary>
public sealed partial class BluetoothAudioManager : IDisposable
{
    private IMMDeviceEnumerator? _enumerator;
    private IAudioMeterInformation? _meter;
    private string? _meterDeviceId;

    [GeneratedRegex(@"vid&0001004c_pid&([0-9a-f]{4})", RegexOptions.IgnoreCase)]
    private static partial Regex PidRegex();

    [GeneratedRegex(@"&([0-9a-f]{12})_c[0-9a-f]{8}", RegexOptions.IgnoreCase)]
    private static partial Regex AddressRegex();

    private IMMDeviceEnumerator Enumerator => _enumerator ??= (IMMDeviceEnumerator)new MMDeviceEnumeratorCom();

    /// <summary>
    /// 枚举所有苹果（VID 0x004C）蓝牙音频设备。
    /// 注意：同一副耳机可能有多套端点——带音频卸载的机器上，断开时 Windows 暴露标准 bthenum 端点，
    /// 连接后切换为厂商卸载端点（如 Intel intcbttopo），二者轮流处于"不存在"状态，因此要枚举所有状态。
    /// </summary>
    public IReadOnlyList<AppleAudioDevice> DiscoverAppleDevices()
    {
        var endpoints = new List<(ulong addr, ushort pid, string name, AudioEndpointRef ep)>();
        foreach (var flow in new[] { EDataFlow.Render, EDataFlow.Capture })
        {
            if (Enumerator.EnumAudioEndpoints(flow, DeviceState.Active | DeviceState.Unplugged | DeviceState.NotPresent, out var coll) != 0) continue;
            try
            {
                coll.GetCount(out uint count);
                for (uint i = 0; i < count; i++)
                {
                    if (coll.Item(i, out var dev) != 0) continue;
                    try
                    {
                        dev.GetId(out var id);
                        var filterId = GetFilterId(dev, allowDisconnected: true);
                        if (filterId is null) continue;
                        string friendly = GetStringProperty(dev, PropertyKey.DeviceFriendlyName) ?? "";
                        string name = GetStringProperty(dev, PropertyKey.InterfaceFriendlyName) ?? friendly;

                        ulong addr;
                        ushort pid;
                        // 1) 传统架构：KS Filter 挂在 bthenum 下，ID 中直接带 VID/PID 与地址
                        var pidMatch = PidRegex().Match(filterId);
                        var addrMatch = AddressRegex().Match(filterId);
                        if (pidMatch.Success && addrMatch.Success)
                        {
                            addr = Convert.ToUInt64(addrMatch.Groups[1].Value, 16);
                            pid = Convert.ToUInt16(pidMatch.Groups[1].Value, 16);
                        }
                        // 2) 硬件卸载架构（如 Intel SST 蓝牙卸载）：通过 ContainerId 反查蓝牙设备
                        else if (GetGuidProperty(dev, PropertyKey.DeviceContainerId) is Guid container
                                 && BluetoothDeviceResolver.Resolve(container) is { } info)
                        {
                            addr = info.Address;
                            pid = info.ProductId;
                            name = info.Name;
                        }
                        else continue;

                        endpoints.Add((addr, pid, name, new AudioEndpointRef(id, flow == EDataFlow.Render, filterId, friendly)));
                    }
                    finally { Release(dev); }
                }
            }
            finally { Release(coll); }
        }

        return endpoints
            .GroupBy(e => e.addr)
            .Select(g => new AppleAudioDevice(g.Key, g.First().pid, g.First().name,
                g.Select(x => x.ep).OrderByDescending(x => x.IsRender).ToList()))
            .ToList();
    }

    /// <summary>诊断：列出所有端点及其 KS Filter ID。</summary>
    public IEnumerable<string> DumpEndpoints()
    {
        foreach (var flow in new[] { EDataFlow.Render, EDataFlow.Capture })
        {
            if (Enumerator.EnumAudioEndpoints(flow, DeviceState.All, out var coll) != 0) continue;
            coll.GetCount(out uint count);
            for (uint i = 0; i < count; i++)
            {
                if (coll.Item(i, out var dev) != 0) continue;
                dev.GetId(out var id);
                dev.GetState(out uint st);
                yield return $"[{flow}] state={st} name={GetStringProperty(dev, PropertyKey.DeviceFriendlyName)}\n    id={id}\n    filter={GetFilterId(dev) ?? DiagnoseFilter(dev)}";
                Release(dev);
            }
            Release(coll);
        }
    }

    private static string DiagnoseFilter(IMMDevice dev)
    {
        var iid = IIDs.DeviceTopology;
        int hr = dev.Activate(ref iid, ClsCtx.All, IntPtr.Zero, out var obj);
        if (hr != 0) return $"<activate topo 0x{hr:X8}>";
        var topo = (IDeviceTopology)obj;
        topo.GetConnectorCount(out uint n);
        hr = topo.GetConnector(0, out var conn);
        if (hr != 0) return $"<connectors={n} getconn 0x{hr:X8}>";
        hr = conn.GetConnectedTo(out var other);
        if (hr != 0) { conn.GetDeviceIdConnectedTo(out var did); return $"<connectedTo 0x{hr:X8} devIdConnectedTo={did}>"; }
        return "<topology ok but no id>";
    }

    /// <summary>诊断：逐步检查 KS 控制通道。</summary>
    public IEnumerable<string> DiagnoseKs(AppleAudioDevice device)
    {
        foreach (var ep in device.Endpoints)
        {
            yield return $"endpoint {ep.FriendlyName}";
            if (Enumerator.GetDevice(ep.EndpointId, out var dev) != 0) { yield return "  GetDevice failed"; continue; }
            var iid = IIDs.DeviceTopology;
            int hr = dev.Activate(ref iid, ClsCtx.All, IntPtr.Zero, out var obj);
            yield return $"  Activate(IDeviceTopology) 0x{hr:X8}";
            if (hr != 0) continue;
            var topo = (IDeviceTopology)obj;
            hr = topo.GetConnector(0, out var conn); yield return $"  GetConnector 0x{hr:X8}";
            if (hr != 0) continue;
            hr = conn.GetConnectedTo(out var other); yield return $"  GetConnectedTo 0x{hr:X8}";
            if (hr != 0) continue;
            var part = (IPart)other;
            part.GetName(out var pname); yield return $"  part name={pname}";
            var ksIid = IIDs.KsControl;
            hr = part.Activate(ClsCtx.All, ref ksIid, out var ks); yield return $"  IPart.Activate(IKsControl) 0x{hr:X8}";
            if (hr == 0)
            {
                var prop = new KsProperty { Set = KsConst.PropSetBtAudio, Id = KsConst.OneShotReconnect, Flags = KsConst.TypeGet };
                hr = ((IKsControl)ks).KsProperty(ref prop, (uint)Marshal.SizeOf<KsProperty>(), IntPtr.Zero, 0, out _);
                yield return $"  KsProperty(RECONNECT) 0x{hr:X8}";
            }
            yield return $"  DeviceIoControl(RECONNECT) -> {KsFile.OneShot(ep.FilterId, KsConst.OneShotReconnect)}";
        }
    }

    /// <summary>该设备是否有任一音频端点处于活动状态（即已连接到本机）。</summary>
    public bool IsAudioConnected(AppleAudioDevice device)
    {
        foreach (var ep in device.Endpoints)
        {
            if (Enumerator.GetDevice(ep.EndpointId, out var dev) != 0) continue;
            try
            {
                if (dev.GetState(out uint state) == 0 && state == DeviceState.Active) return true;
            }
            finally { Release(dev); }
        }
        return false;
    }

    /// <summary>
    /// 发送连接请求。带音频卸载的机器上连接分两段：先经 bthenum 端点建立链路，
    /// 随后 Windows 切换到卸载端点，此时需对新出现的 Filter 再请求一次。
    /// 连接过程中应周期性地以同一个 sent 集合调用本方法，只会对新出现的 Filter 补发。
    /// </summary>
    public bool Connect(AppleAudioDevice device, HashSet<string>? sent = null) => SendOneShot(device, KsConst.OneShotReconnect, sent);
    /// <summary>断开：优先在协议栈层面断开链路（对所有音频架构有效），失败时退回 KS 断开。</summary>
    public bool Disconnect(AppleAudioDevice device)
    {
        string r = BluetoothRadio.Disconnect(device.Address);
        Log.Info($"BTH DISCONNECT -> {r}");
        return r == "ok" || SendOneShot(device, KsConst.OneShotDisconnect, null);
    }

    private bool SendOneShot(AppleAudioDevice device, uint propertyId, HashSet<string>? sent)
    {
        bool any = false;
        string op = propertyId == KsConst.OneShotReconnect ? "RECONNECT" : "DISCONNECT";
        sent ??= new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var ep in device.Endpoints)
        {
            if (Enumerator.GetDevice(ep.EndpointId, out var dev) != 0) continue;
            IKsControl? ks = null;
            try
            {
                // 只对当前存在的端点操作；Filter 路径每次连接都可能变化，必须现取
                if (dev.GetState(out uint state) != 0 || state is not (DeviceState.Active or DeviceState.Unplugged)) continue;
                var filterId = GetFilterId(dev, allowDisconnected: false);
                if (filterId is null || !sent.Add(filterId)) continue;

                // 首选：直接对 KS Filter 发 IOCTL（同时兼容传统架构与 Intel 等硬件卸载架构）
                string result = KsFile.OneShot(filterId, propertyId);
                Log.Info($"KS {op} via IOCTL -> {result} (state={state}, {ShortFilter(filterId)})");
                if (result == "ok") { any = true; continue; }

                // 后备：通过 Device Topology 拿 IKsControl
                ks = GetKsControl(dev);
                if (ks is null) continue;
                var prop = new KsProperty { Set = KsConst.PropSetBtAudio, Id = propertyId, Flags = KsConst.TypeGet };
                int hr = ks.KsProperty(ref prop, (uint)Marshal.SizeOf<KsProperty>(), IntPtr.Zero, 0, out _);
                Log.Info($"KS {op} via IKsControl -> 0x{hr:X8} ({ShortFilter(filterId)})");
                if (hr >= 0) any = true;
            }
            catch (Exception ex)
            {
                Log.Error("KS 调用失败", ex);
            }
            finally
            {
                Release(ks);
                Release(dev);
            }
        }
        return any;
    }

    private static string ShortFilter(string filterId)
    {
        int i = filterId.LastIndexOf('\\');
        string tail = i >= 0 ? filterId[(i + 1)..] : filterId;
        string kind = filterId.Contains("bthenum", StringComparison.OrdinalIgnoreCase) ? "bthenum"
            : filterId.Contains("intelaudio", StringComparison.OrdinalIgnoreCase) ? "intel-offload" : "other";
        return $"{kind}:{tail}";
    }

    /// <summary>诊断：各端点当前状态（1=活动 4=不存在 8=未插入）。</summary>
    public IEnumerable<string> EndpointStates(AppleAudioDevice device)
    {
        foreach (var ep in device.Endpoints)
        {
            uint s = 0;
            if (Enumerator.GetDevice(ep.EndpointId, out var dev) == 0)
            {
                dev.GetState(out s);
                Release(dev);
            }
            yield return $"{(ep.IsRender ? "out" : "in")}:{ShortFilter(ep.FilterId).Split(':')[0]}={s}";
        }
    }

    /// <summary>诊断：该设备每个端点的方向、状态、驱动通道与名称。</summary>
    public IEnumerable<string> DescribeEndpoints(AppleAudioDevice device)
    {
        foreach (var ep in device.Endpoints)
        {
            uint s = 0;
            if (Enumerator.GetDevice(ep.EndpointId, out var dev) == 0)
            {
                dev.GetState(out s);
                Release(dev);
            }
            string state = s switch
            {
                DeviceState.Active => "可用",
                DeviceState.Unplugged => "未插入",
                DeviceState.NotPresent => "不存在",
                DeviceState.Disabled => "已禁用",
                _ => $"状态{s}",
            };
            yield return $"{(ep.IsRender ? "播放" : "录音")}  {state,-4}  {ShortFilter(ep.FilterId).Split(':')[0],-14}  {ep.FriendlyName}";
        }
    }

    /// <summary>当前处于活动状态的播放端点（连接后用于设为默认设备）。</summary>
    public string? GetActiveRenderEndpointId(AppleAudioDevice device) => GetActiveEndpointId(device, render: true);

    /// <summary>当前处于活动状态的播放/录音端点。</summary>
    public string? GetActiveEndpointId(AppleAudioDevice device, bool render)
    {
        foreach (var ep in device.Endpoints.Where(e => e.IsRender == render))
        {
            if (IsEndpointActive(ep.EndpointId)) return ep.EndpointId;
        }
        return null;
    }

    public bool IsEndpointActive(string endpointId)
    {
        if (Enumerator.GetDevice(endpointId, out var dev) != 0) return false;
        try { return dev.GetState(out uint s) == 0 && s == DeviceState.Active; }
        finally { Release(dev); }
    }

    /// <summary>
    /// 连接进度：卸载架构下链路建立后会先出现厂商播放端点（音频准备中），
    /// 随后出现录音端点（麦克风/免提通道准备中）。传统架构下两者都可能为 false。
    /// </summary>
    public (bool OffloadRender, bool Capture) ConnectProgress(AppleAudioDevice device)
    {
        bool offload = false, capture = false;
        foreach (var ep in device.Endpoints)
        {
            if (Enumerator.GetDevice(ep.EndpointId, out var dev) != 0) continue;
            try
            {
                if (dev.GetState(out uint s) != 0 || s is not (DeviceState.Active or DeviceState.Unplugged)) continue;
                if (!ep.IsRender) capture = true;
                else if (!ep.FilterId.Contains("bthenum", StringComparison.OrdinalIgnoreCase)) offload = true;
            }
            finally { Release(dev); }
        }
        return (offload, capture);
    }

    public string? GetDefaultRenderId() => GetDefaultEndpointId(render: true, AudioRole.Multimedia);

    public string? GetDefaultEndpointId(bool render, AudioRole role)
    {
        if (Enumerator.GetDefaultAudioEndpoint(render ? EDataFlow.Render : EDataFlow.Capture, (ERole)role, out var dev) != 0) return null;
        try { dev.GetId(out var id); return id; }
        finally { Release(dev); }
    }

    /// <summary>把指定端点设为默认播放设备（控制台 + 多媒体）。</summary>
    public bool SetDefaultRender(string endpointId) => SetDefaultEndpoint(endpointId, AudioRole.Console, AudioRole.Multimedia);

    /// <summary>把端点设为指定角色的默认设备（播放或录音由端点本身决定）。</summary>
    public bool SetDefaultEndpoint(string endpointId, params AudioRole[] roles)
    {
        try
        {
            var policy = (IPolicyConfig)new PolicyConfigClientCom();
            try
            {
                bool ok = true;
                foreach (var role in roles) ok &= policy.SetDefaultEndpoint(endpointId, (ERole)role) >= 0;
                return ok;
            }
            finally { Release(policy); }
        }
        catch (Exception ex)
        {
            Log.Error("设置默认设备失败", ex);
            return false;
        }
    }

    /// <summary>读取端点静音状态；失败返回 null。</summary>
    public bool? GetMute(string endpointId)
    {
        var vol = GetEndpointVolume(endpointId);
        if (vol is null) return null;
        try { return vol.GetMute(out bool m) == 0 ? m : null; }
        finally { Release(vol); }
    }

    public bool SetMute(string endpointId, bool mute)
    {
        var vol = GetEndpointVolume(endpointId);
        if (vol is null) return false;
        try
        {
            var ctx = Guid.Empty;
            return vol.SetMute(mute, ref ctx) >= 0;
        }
        finally { Release(vol); }
    }

    private IAudioEndpointVolume? GetEndpointVolume(string endpointId)
    {
        if (Enumerator.GetDevice(endpointId, out var dev) != 0) return null;
        try
        {
            var iid = IIDs.AudioEndpointVolume;
            return dev.Activate(ref iid, ClsCtx.All, IntPtr.Zero, out var obj) == 0 ? (IAudioEndpointVolume)obj : null;
        }
        catch { return null; }
        finally { Release(dev); }
    }

    /// <summary>默认播放设备当前的峰值电平（0..1），用于判断电脑是否正在出声。</summary>
    public float GetDefaultRenderPeak()
    {
        try
        {
            var id = GetDefaultRenderId();
            if (id is null) return 0;
            if (_meter is null || _meterDeviceId != id)
            {
                Release(_meter);
                _meter = null;
                if (Enumerator.GetDevice(id, out var dev) != 0) return 0;
                try
                {
                    var iid = IIDs.AudioMeterInformation;
                    if (dev.Activate(ref iid, ClsCtx.All, IntPtr.Zero, out var obj) != 0) return 0;
                    _meter = (IAudioMeterInformation)obj;
                    _meterDeviceId = id;
                }
                finally { Release(dev); }
            }
            return _meter.GetPeakValue(out float peak) == 0 ? peak : 0;
        }
        catch
        {
            Release(_meter);
            _meter = null;
            return 0;
        }
    }

    /// <summary>端点连接到的 KS Filter 的设备 ID。端点不存在时 Filter 已被移除，
    /// allowDisconnected=true 时退而读取记录的 ID（只用于识别设备，不能用于发送指令）。</summary>
    private static string? GetFilterId(IMMDevice dev, bool allowDisconnected = false)
    {
        IDeviceTopology? topo = null, otherTopo = null;
        IConnector? conn = null, other = null;
        try
        {
            var iid = IIDs.DeviceTopology;
            if (dev.Activate(ref iid, ClsCtx.All, IntPtr.Zero, out var obj) != 0) return null;
            topo = (IDeviceTopology)obj;
            if (topo.GetConnector(0, out conn) != 0) return null;
            if (conn.GetConnectedTo(out other) != 0)
            {
                return allowDisconnected && conn.GetDeviceIdConnectedTo(out var recorded) == 0 && !string.IsNullOrEmpty(recorded)
                    ? recorded : null;
            }
            if (((IPart)other).GetTopologyObject(out otherTopo) != 0) return null;
            return otherTopo.GetDeviceId(out var fid) == 0 ? fid : null;
        }
        catch { return null; }
        finally { Release(otherTopo); Release(other); Release(conn); Release(topo); }
    }

    private static IKsControl? GetKsControl(IMMDevice dev)
    {
        IDeviceTopology? topo = null;
        IConnector? conn = null, other = null;
        try
        {
            var iid = IIDs.DeviceTopology;
            if (dev.Activate(ref iid, ClsCtx.All, IntPtr.Zero, out var obj) != 0) return null;
            topo = (IDeviceTopology)obj;
            if (topo.GetConnector(0, out conn) != 0) return null;
            if (conn.GetConnectedTo(out other) != 0) return null;
            var ksIid = IIDs.KsControl;
            if (((IPart)other).Activate(ClsCtx.All, ref ksIid, out var ks) != 0) return null;
            return (IKsControl)ks;
        }
        catch { return null; }
        finally { Release(other); Release(conn); Release(topo); }
    }

    private static Guid? GetGuidProperty(IMMDevice dev, PropertyKey key)
    {
        if (dev.OpenPropertyStore(0, out var store) != 0) return null;
        try
        {
            if (store.GetValue(ref key, out var pv) != 0) return null;
            try { return pv.GetGuid(); }
            finally { PropVariant.PropVariantClear(ref pv); }
        }
        finally { Release(store); }
    }

    private static string? GetStringProperty(IMMDevice dev, PropertyKey key)
    {
        if (dev.OpenPropertyStore(0 /* STGM_READ */, out var store) != 0) return null;
        try
        {
            if (store.GetValue(ref key, out var pv) != 0) return null;
            try { return pv.GetString(); }
            finally { PropVariant.PropVariantClear(ref pv); }
        }
        finally { Release(store); }
    }

    private static void Release(object? com)
    {
        if (com is not null && Marshal.IsComObject(com))
        {
            try { Marshal.ReleaseComObject(com); } catch { }
        }
    }

    public void Dispose()
    {
        Release(_meter);
        Release(_enumerator);
        _meter = null;
        _enumerator = null;
    }
}
