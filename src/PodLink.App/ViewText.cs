using PodLink.Core.Ble;
using PodLink.Core.Engine;

namespace PodLink.App;

internal enum StatusTone { Neutral, Good, Busy, Warn }

/// <summary>界面上的状态文案（弹窗与托盘面板共用）。</summary>
internal static class ViewText
{
    public static (string Text, StatusTone Tone) Status(EngineView v) => v.Link switch
    {
        PcLinkState.NoDevice => ("尚未与此电脑配对", StatusTone.Warn),
        PcLinkState.Connected => ("已连接到此电脑", StatusTone.Good),
        PcLinkState.Connecting => (ConnectingText(v.Stage), StatusTone.Busy),
        PcLinkState.Disconnecting => ("正在断开…", StatusTone.Busy),
        _ => v.Pods?.LinkState switch
        {
            PodsLinkState.Music => ("正在其他设备上播放", StatusTone.Neutral),
            PodsLinkState.Call or PodsLinkState.Ringing or PodsLinkState.HangingUp => ("正在其他设备上通话", StatusTone.Neutral),
            PodsLinkState.Idle => ("已连接到其他设备", StatusTone.Neutral),
            _ => (v.Pods is null ? "未连接" : "就绪，未连接", StatusTone.Neutral),
        },
    };

    /// <summary>连接进度文案（第 n/3 步）。</summary>
    public static string ConnectingText(ConnectStage stage) => stage switch
    {
        ConnectStage.Audio => "正在准备音频… 2/3",
        ConnectStage.Mic => "正在准备麦克风… 3/3",
        _ => "正在建立蓝牙连接… 1/3",
    };

    public static string ModelName(EngineView v) => v.Model?.Name ?? "AirPods";

    public static string? Hint(EngineView v)
    {
        if (v.Link == PcLinkState.NoDevice) return "请先在 Windows 蓝牙设置中配对：按住充电盒背面按钮直到指示灯闪白";
        if (v.Link == PcLinkState.Disconnected && v.Pods?.LinkState is PodsLinkState.Music or PodsLinkState.Call)
            return "耳机正在其他设备上使用，点击即可切换到此电脑";
        return null;
    }

    public static string ToneBrushKey(StatusTone t) => t switch
    {
        StatusTone.Good => "Success",
        StatusTone.Busy => "Accent",
        StatusTone.Warn => "Danger",
        _ => "TextTertiary",
    };
}
