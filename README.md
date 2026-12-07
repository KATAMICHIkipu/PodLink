# PodLink — AirPods 在 Windows 上的无感连接

让 AirPods（已针对 AirPods Pro 3 实测）在 Windows 上获得接近苹果设备的体验：开盖弹窗、电量显示、戴上自动连接、摘下暂停、与 iPhone 之间的切换。

## 运行

```powershell
.\publish\PodLink.exe
```

程序常驻托盘：左键打开面板，右键打开菜单。数据（设置、日志）保存在程序目录下的 `data\`，不写系统盘。

## 功能

| 功能 | 实现方式 |
|---|---|
| 开盖弹窗、电量（10% 精度）、充电状态 | 被动监听 BLE 广播（Apple Proximity Pairing 0x07） |
| 识别"我的"耳机 | 已配对设备的型号 + 信号最强 + 近期在广播 |
| 连接 / 断开 | 向耳机音频端点的 KS Filter 发送 `KSPROPSETID_BtAudio` ONESHOT_RECONNECT / DISCONNECT（兼容 Intel 蓝牙音频卸载） |
| 戴上自动连接 | 广播中的入耳位 + 用户在电脑前 + 策略判断 |
| 电脑出声自动切换 | 默认播放设备电平持续 ≥2 秒（过滤提示音） |
| 摘下暂停、戴回继续 | 系统媒体控件（SMTC），只恢复由本程序暂停的播放 |
| 被 iPhone 抢走后不抢回 | 戴着时被断开 → 判定为被接管，摘下前不自动抢回 |
| 锁屏让出 | 锁屏时断开，方便手机接管 |
| 防外放 | 断开前/断开后暂停电脑播放；连接过程中暂停并临时静音扬声器，连上后恢复 |
| 连接进度与提示音 | 顶部胶囊分步显示（蓝牙 → 音频 → 麦克风）；连上且戴着时在耳机里响一声 |
| 麦克风/通话设备 | 连接后把默认麦克风和通话设备也切到耳机，断开后恢复原设备 |

### 自动连接模式
- **智能**（默认）：在电脑前戴上耳机，或电脑开始播放声音时连接；耳机正在其他设备上播放音乐时只提示不抢，通话中不抢。
- **电脑优先**：戴上即连（通话中除外）。
- **手动**：只显示弹窗和电量。

## 已知限制
- 苹果设备之间的 iCloud 无缝切换无法实现；iPhone 上不会出现"已移至此电脑"的提示。
- 电量精度为 10%（精确电量和降噪切换需要 AAP 协议，Windows 用户态无法使用 L2CAP）。
- 带 Intel 蓝牙音频卸载的笔记本上，旧版蓝牙驱动可能导致耳机麦克风不出现、连接需要 20 秒以上；更新 Intel 蓝牙驱动并重新配对后可恢复（实测降到约 11 秒）。
- 使用耳机麦克风时（通话/会议），Windows 会切换到免提协议，音质变为单声道低音质，这是蓝牙本身的限制。
- 广播中部分状态位来自社区逆向，已在 Pro 3 上核对了入耳和电量位，开盖位和连接状态字节仍需更多实测校准（见日志中的"广播状态"行）。

## 开发

```powershell
.\build.ps1            # Debug 构建（NuGet 缓存在 D:\DevCache）
.\build.ps1 -Publish   # 发布到 .\publish
```

诊断工具 `tools\PodLink.Sniffer`：

```powershell
PodLink.Sniffer.exe scan 60       # 打印 AirPods 广播的状态变化
PodLink.Sniffer.exe devices       # 已配对的苹果耳机及连接状态
PodLink.Sniffer.exe connect       # 发送 KS 连接（disconnect 为断开）
```

`PodLink.exe --demo` 用模拟数据展示界面。

## 项目结构
```
src/PodLink.Core     BLE 解析与扫描、Core Audio/KS 互操作、媒体控制、策略引擎
src/PodLink.App      WPF 界面：开盖弹窗、托盘面板、顶部胶囊提示、托盘图标
tools/               嗅探诊断工具、图标生成、截图脚本
```
