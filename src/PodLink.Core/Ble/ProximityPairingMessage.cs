namespace PodLink.Core.Ble;

/// <summary>耳机当前与某个主机的音频状态（广播第 10 字节）。</summary>
public enum PodsLinkState : byte
{
    Disconnected = 0x00,
    Idle = 0x04,
    Music = 0x05,
    Call = 0x06,
    Ringing = 0x07,
    HangingUp = 0x09,
    Unknown = 0xFF,
}

/// <summary>
/// 苹果 Continuity 协议中的 "Proximity Pairing"（类型 0x07）消息。
/// 字节布局（从类型字节起算）：
///   [0] 0x07  [1] 长度 0x19  [2] 前缀(0x01=已配对)  [3..4] 型号(LE)
///   [5] 状态位  [6] 两耳电量(两个半字节)  [7] 高半字节=充电标志 / 低半字节=充电仓电量
///   [8] 开盖字节  [9] 颜色  [10] 与主机的连接状态  [11..] 加密数据
/// 状态位（广播方 = 当前发广播的那只耳机）：
///   0x02 广播方入耳  0x04 两只都在仓  0x08 另一只入耳  0x10 有一只在仓
///   0x20 广播方是左耳  0x40 广播方在仓
/// </summary>
public sealed record ProximityPairingMessage
{
    public const byte MessageType = 0x07;
    public const int MinLength = 0x19;

    public required byte[] Raw { get; init; }
    public required ushort ModelId { get; init; }
    public required byte Prefix { get; init; }
    public required byte Status { get; init; }
    public required byte BatteryByte { get; init; }
    public required byte ChargeByte { get; init; }
    public required byte LidByte { get; init; }
    public required byte ColorByte { get; init; }
    public required byte LinkByte { get; init; }

    public bool BroadcasterIsLeft => (Status & 0x20) != 0;
    public bool BothInCase => (Status & 0x04) != 0;
    private bool OneInCase => (Status & 0x10) != 0;
    private bool BroadcasterInCase => (Status & 0x40) != 0;

    // 电量：低半字节 = 广播方，高半字节 = 另一只
    private int BroadcasterNibble => BatteryByte & 0x0F;
    private int OtherNibble => BatteryByte >> 4;
    public int? LeftBattery => NibbleToPercent(BroadcasterIsLeft ? BroadcasterNibble : OtherNibble);
    public int? RightBattery => NibbleToPercent(BroadcasterIsLeft ? OtherNibble : BroadcasterNibble);
    public int? CaseBattery => NibbleToPercent(ChargeByte & 0x0F);

    // 充电标志：bit0 = 广播方，bit1 = 另一只，bit2 = 充电仓
    private int ChargeFlags => ChargeByte >> 4;
    public bool LeftCharging => (ChargeFlags & (BroadcasterIsLeft ? 0x01 : 0x02)) != 0;
    public bool RightCharging => (ChargeFlags & (BroadcasterIsLeft ? 0x02 : 0x01)) != 0;
    public bool CaseCharging => (ChargeFlags & 0x04) != 0;

    // 入耳位的左右归属取决于 (广播方是左耳 XOR 广播方在盒内)，已用 AirPods Pro 3 实测验证：
    // 单耳佩戴时 0x53 与 0x33 两种广播都应解析为同一只耳机入耳。
    private bool EarXor => BroadcasterIsLeft ^ BroadcasterInCase;
    public bool LeftInEar => (Status & (EarXor ? 0x08 : 0x02)) != 0;
    public bool RightInEar => (Status & (EarXor ? 0x02 : 0x08)) != 0;

    // 在盒内：两只都在 → 都在；只有一只在 → 是没戴着的那只（都没戴时无法区分，按左耳处理）
    public bool LeftInCase => BothInCase || (OneInCase && !LeftInEar);
    public bool RightInCase => BothInCase || (OneInCase && LeftInEar && !RightInEar);
    public bool AnyInCase => BothInCase || OneInCase || BroadcasterInCase;

    /// <summary>开盖字节 bit3 为 0 表示开盖（仅在有耳机在仓内时有意义）。</summary>
    public bool LidOpen => (LidByte & 0x08) == 0;

    public PodsLinkState LinkState => Enum.IsDefined(typeof(PodsLinkState), LinkByte)
        ? (PodsLinkState)LinkByte : PodsLinkState.Unknown;

    private static int? NibbleToPercent(int nibble) => nibble <= 10 ? nibble * 10 : null;

    /// <summary>从苹果厂商数据（不含公司 ID）中查找并解析 0x07 消息。</summary>
    public static ProximityPairingMessage? TryParse(ReadOnlySpan<byte> appleData)
    {
        int i = 0;
        while (i + 2 <= appleData.Length)
        {
            byte type = appleData[i];
            int len = appleData[i + 1];
            if (i + 2 + len > appleData.Length) break;
            if (type == MessageType && len >= MinLength)
            {
                var msg = appleData.Slice(i, 2 + len);
                return new ProximityPairingMessage
                {
                    Raw = msg.ToArray(),
                    Prefix = msg[2],
                    ModelId = (ushort)(msg[3] | (msg[4] << 8)),
                    Status = msg[5],
                    BatteryByte = msg[6],
                    ChargeByte = msg[7],
                    LidByte = msg[8],
                    ColorByte = msg[9],
                    LinkByte = msg[10],
                };
            }
            i += 2 + len;
        }
        return null;
    }

    /// <summary>明文部分（排除每次都会变的加密尾部），用于判断状态变化。</summary>
    public string StateKey => Convert.ToHexString(Raw, 0, 11);
}
