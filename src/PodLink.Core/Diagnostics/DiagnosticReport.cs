using System.Reflection;
using System.Text;
using Microsoft.Win32;
using PodLink.Core.Audio;
using PodLink.Core.Engine;
using PodLink.Core.Models;
using Windows.Devices.Enumeration;

namespace PodLink.Core.Diagnostics;

/// <summary>一键诊断：采集系统、驱动、耳机服务、音频端点与最近的连接记录，给出结论与建议。</summary>
internal static class DiagnosticReport
{
    private const string DriverVersionKey = "{a8b865dd-2e3d-4094-ad97-e593a70c75d6} 3";
    private const string ProblemCodeKey = "{4340a6c5-93fa-4706-972c-7b648008a5a7} 3";
    private const string InstanceIdKey = "System.Devices.DeviceInstanceId";
    private const string HandsFreeUuid = "0000111E";
    private const string A2dpSinkUuid = "0000110B";

    private sealed record PnpInfo(string Name, string InstanceId, string? DriverVersion, uint ProblemCode);

    public static async Task<string> BuildAsync(BluetoothAudioManager audio, AppleAudioDevice? device, PodsSnapshot? pods,
        PcLinkState link, IReadOnlyList<ConnectRecord> history)
    {
        var pnp = await QueryPnpAsync(device);
        var findings = new List<string>();
        var head = new StringBuilder();
        head.AppendLine("PodLink 诊断报告");
        head.AppendLine("本报告只保存在本机，其中包含耳机名称和蓝牙地址，分享给他人前请检查。");
        head.AppendLine(new string('=', 60));
        head.AppendLine($"生成时间    {DateTime.Now:yyyy-MM-dd HH:mm:ss}");
        head.AppendLine($"PodLink     {Assembly.GetEntryAssembly()?.GetName().Version}");
        head.AppendLine($"Windows     {WindowsVersion()}");

        // 以下为明细，结论汇总后放到最前面
        var sb = new StringBuilder();
        sb.AppendLine("【耳机】");
        if (device is null)
        {
            sb.AppendLine("未找到已配对的苹果耳机。");
            findings.Add("没有找到已配对的 AirPods：请在 Windows「设置 → 蓝牙和其他设备」中配对（按住充电盒背面按钮直到指示灯闪白）。");
        }
        else
        {
            sb.AppendLine($"名称        {device.Name}");
            sb.AppendLine($"型号        {AirPodsModels.Get(device.ProductId)?.Name ?? "未知"} (0x{device.ProductId:X4})");
            sb.AppendLine($"蓝牙地址    {device.AddressText}");
            sb.AppendLine($"与本机      {LinkText(link)}");
        }
        if (pods is not null)
        {
            sb.AppendLine($"广播        信号 {pods.Rssi} dBm，左 {Pct(pods.LeftBattery)} 右 {Pct(pods.RightBattery)} 盒 {Pct(pods.CaseBattery)}，对端状态 {pods.LinkState}");
        }
        else
        {
            sb.AppendLine("广播        当前没有收到耳机广播（耳机在盒中合盖、离得太远，或蓝牙已关闭）");
        }

        // —— 蓝牙服务 ——
        if (device is not null)
        {
            string addr = device.Address.ToString("X12");
            var services = pnp.Where(p => p.InstanceId.Contains(addr, StringComparison.OrdinalIgnoreCase)).ToList();
            sb.AppendLine();
            sb.AppendLine("【耳机的蓝牙服务】");
            foreach (var p in services)
                sb.AppendLine($"{(p.ProblemCode == 0 ? "正常" : $"问题代码 {p.ProblemCode}"),-10}  {p.Name}");
            if (services.Count == 0) sb.AppendLine("（未找到）");

            bool hasHandsFree = services.Any(p => p.InstanceId.Contains(HandsFreeUuid, StringComparison.OrdinalIgnoreCase));
            bool hasA2dp = services.Any(p => p.InstanceId.Contains(A2dpSinkUuid, StringComparison.OrdinalIgnoreCase));
            if (!hasHandsFree)
                findings.Add("耳机的「免提电话」服务没有启用，麦克风将不可用：在「控制面板 → 设备和打印机」中右键耳机 → 属性 → 服务，勾选免提电话；或删除耳机后重新配对。");
            if (!hasA2dp)
                findings.Add("耳机的「音频接收器」服务没有启用，无法播放声音：删除耳机后重新配对。");
            foreach (var p in services.Where(p => p.ProblemCode != 0))
                findings.Add($"「{p.Name}」处于异常状态（问题代码 {p.ProblemCode}）：建议删除耳机后重新配对，或更新蓝牙驱动。");
        }

        // —— 驱动 ——
        sb.AppendLine();
        sb.AppendLine("【蓝牙与音频驱动】");
        var drivers = pnp.Where(p => IsRadioOrAudioDriver(p)).ToList();
        foreach (var p in drivers)
            sb.AppendLine($"{p.DriverVersion ?? "—",-16}  {(p.ProblemCode == 0 ? "" : $"[问题代码 {p.ProblemCode}] ")}{p.Name}");
        if (drivers.Count == 0) sb.AppendLine("（未识别到蓝牙适配器）");
        bool intelOffload = drivers.Any(p => p.Name.Contains("Smart Sound", StringComparison.OrdinalIgnoreCase));

        // —— 音频端点 ——
        bool micSeen = false;
        if (device is not null)
        {
            sb.AppendLine();
            sb.AppendLine("【音频设备（端点）】");
            foreach (var line in audio.DescribeEndpoints(device)) sb.AppendLine(line);
            micSeen = device.Endpoints.Any(e => !e.IsRender);
            if (link == PcLinkState.Connected && audio.GetActiveEndpointId(device, render: false) is null)
                findings.Add(DriverAdvice("已连接但耳机麦克风没有出现", intelOffload));
            else if (!micSeen)
                findings.Add(DriverAdvice("系统里没有耳机麦克风设备", intelOffload));
        }

        // —— 连接记录 ——
        sb.AppendLine();
        sb.AppendLine("【最近的连接记录】");
        if (history.Count == 0) sb.AppendLine("（本次运行还没有由 PodLink 发起的连接）");
        foreach (var r in history)
        {
            string secs = r.Seconds is double s ? $"{s:F1} 秒" : "—";
            string mic = r.MicReady switch { true => "麦克风正常", false => "麦克风未出现", _ => "" };
            sb.AppendLine($"{r.At:MM-dd HH:mm:ss}  {ReasonText(r.Reason),-6}  {secs,-8}  {r.Result}  {mic}");
        }
        var recent = history.Where(r => r.Seconds is not null).TakeLast(3).ToList();
        if (recent.Count > 0 && recent.Average(r => r.Seconds!.Value) > 20)
            findings.Add(DriverAdvice($"最近连接平均需要 {recent.Average(r => r.Seconds!.Value):F0} 秒（正常约 3～12 秒）", intelOffload));
        if (history.Any(r => r.MicReady == false))
            findings.Add(DriverAdvice("有连接在 40 秒内都没有出现麦克风", intelOffload));
        if (history.TakeLast(3).Count(r => r.Seconds is null) >= 2)
            findings.Add("最近多次没能连上：确认耳机没有正在手机上通话或播放；把耳机放回盒中合盖 10 秒后再试；仍不行时删除耳机并重新配对。");

        head.AppendLine();
        head.AppendLine("【结论与建议】");
        var distinct = findings.Distinct().ToList();
        if (distinct.Count == 0) head.AppendLine("未发现明显问题。");
        for (int i = 0; i < distinct.Count; i++) head.AppendLine($"{i + 1}. {distinct[i]}");
        head.AppendLine();
        return head.Append(sb).ToString();
    }

    private static string DriverAdvice(string symptom, bool intelOffload) =>
        $"{symptom}：通常是蓝牙驱动过旧导致免提（麦克风）通道建立失败。" +
        (intelOffload ? "本机使用 Intel 蓝牙音频卸载，" : "") +
        "建议到电脑厂商官网下载最新的蓝牙驱动安装并重启，然后在蓝牙设置里删除耳机、重新配对。";

    private static bool IsRadioOrAudioDriver(PnpInfo p) =>
        p.InstanceId.StartsWith("USB\\VID_8087", StringComparison.OrdinalIgnoreCase) && p.Name.Contains("Bluetooth", StringComparison.OrdinalIgnoreCase)
        || p.Name.Contains("Smart Sound", StringComparison.OrdinalIgnoreCase)
        || (p.InstanceId.StartsWith("USB\\", StringComparison.OrdinalIgnoreCase) || p.InstanceId.StartsWith("PCI\\", StringComparison.OrdinalIgnoreCase))
           && (p.Name.Contains("Bluetooth", StringComparison.OrdinalIgnoreCase) || p.Name.Contains("蓝牙", StringComparison.Ordinal));

    private static async Task<List<PnpInfo>> QueryPnpAsync(AppleAudioDevice? device)
    {
        var result = new List<PnpInfo>();
        try
        {
            var all = await DeviceInformation.FindAllAsync("", [InstanceIdKey, DriverVersionKey, ProblemCodeKey], DeviceInformationKind.Device);
            string? addr = device?.Address.ToString("X12");
            foreach (var d in all)
            {
                string id = d.Properties.TryGetValue(InstanceIdKey, out var v) ? v as string ?? "" : "";
                bool related = addr is not null && id.Contains(addr, StringComparison.OrdinalIgnoreCase)
                               || d.Name.Contains("Bluetooth", StringComparison.OrdinalIgnoreCase)
                               || d.Name.Contains("Smart Sound", StringComparison.OrdinalIgnoreCase)
                               || d.Name.Contains("蓝牙", StringComparison.Ordinal);
                if (!related) continue;
                string? ver = d.Properties.TryGetValue(DriverVersionKey, out var dv) ? dv as string : null;
                uint problem = d.Properties.TryGetValue(ProblemCodeKey, out var pc) && pc is uint u ? u : 0;
                result.Add(new PnpInfo(d.Name, id, ver, problem));
            }
        }
        catch (Exception ex)
        {
            Log.Warn($"诊断：枚举设备失败 {ex.Message}");
        }
        return result.DistinctBy(p => p.InstanceId).OrderBy(p => p.Name).ToList();
    }

    private static string WindowsVersion()
    {
        try
        {
            using var k = Registry.LocalMachine.OpenSubKey(@"SOFTWARE\Microsoft\Windows NT\CurrentVersion");
            string display = k?.GetValue("DisplayVersion") as string ?? "";
            string build = k?.GetValue("CurrentBuild") as string ?? "";
            object? ubr = k?.GetValue("UBR");
            return $"{(int.TryParse(build, out int b) && b >= 22000 ? "Windows 11" : "Windows 10")} {display}（版本 {build}.{ubr}）";
        }
        catch { return Environment.OSVersion.VersionString; }
    }

    private static string LinkText(PcLinkState s) => s switch
    {
        PcLinkState.Connected => "已连接",
        PcLinkState.Connecting => "连接中",
        PcLinkState.Disconnecting => "断开中",
        PcLinkState.NoDevice => "未配对",
        _ => "未连接",
    };

    private static string ReasonText(string r) => r switch
    {
        "Wear" => "戴上",
        "LidOpen" => "开盖",
        "PcAudio" => "电脑出声",
        "Manual" => "手动",
        "Unlock" => "解锁",
        _ => r,
    };

    private static string Pct(int? v) => v is null ? "—" : $"{v}%";
}
