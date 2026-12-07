using PodLink.Core.Ble;

namespace PodLink.Core.Models;

/// <summary>某一时刻耳机的完整状态（来自 BLE 广播）。</summary>
public sealed record PodsSnapshot
{
    public required ushort ModelId { get; init; }
    public required ulong BleAddress { get; init; }
    public required short Rssi { get; init; }
    public required DateTime Timestamp { get; init; }

    public int? LeftBattery { get; init; }
    public int? RightBattery { get; init; }
    public int? CaseBattery { get; init; }
    public bool LeftCharging { get; init; }
    public bool RightCharging { get; init; }
    public bool CaseCharging { get; init; }

    public bool LeftInEar { get; init; }
    public bool RightInEar { get; init; }
    public bool LeftInCase { get; init; }
    public bool RightInCase { get; init; }
    public bool LidOpen { get; init; }
    public PodsLinkState LinkState { get; init; }
    public byte Color { get; init; }
    public required string StateKey { get; init; }

    public PodsModelInfo Model => AirPodsModels.Get(ModelId);
    public int InEarCount => (LeftInEar ? 1 : 0) + (RightInEar ? 1 : 0);
    public bool AnyInEar => LeftInEar || RightInEar;
    public bool AnyInCase => LeftInCase || RightInCase;

    /// <summary>耳机正被其他主机用于通话。</summary>
    public bool InCallElsewhere => LinkState is PodsLinkState.Call or PodsLinkState.Ringing;

    public static PodsSnapshot From(ProximityPairingMessage m, ulong address, short rssi) => new()
    {
        ModelId = m.ModelId,
        BleAddress = address,
        Rssi = rssi,
        Timestamp = DateTime.UtcNow,
        LeftBattery = m.LeftBattery,
        RightBattery = m.RightBattery,
        CaseBattery = m.CaseBattery,
        LeftCharging = m.LeftCharging,
        RightCharging = m.RightCharging,
        CaseCharging = m.CaseCharging,
        LeftInEar = m.LeftInEar,
        RightInEar = m.RightInEar,
        LeftInCase = m.LeftInCase,
        RightInCase = m.RightInCase,
        LidOpen = m.LidOpen,
        LinkState = m.LinkState,
        Color = m.ColorByte,
        StateKey = m.StateKey,
    };

    /// <summary>用旧快照补全本次未知的电量（某只耳机不可见时会报 0xF）。</summary>
    public PodsSnapshot MergeBatteryFrom(PodsSnapshot? prev)
    {
        if (prev is null) return this;
        return this with
        {
            LeftBattery = LeftBattery ?? prev.LeftBattery,
            RightBattery = RightBattery ?? prev.RightBattery,
            CaseBattery = CaseBattery ?? prev.CaseBattery,
        };
    }
}
