# 播放内核

[← 目录](README.md)

播放分两层：`Player` 管“接下来放什么”，`PlaybackEngine` 管“怎样把它放出来”。引擎不知道队列的存在，只在需要时问一句“这首之后是什么”。

## 数据怎样流动

```mermaid
flowchart LR
  F["文件或网络流"] --> D["解码<br/>重采样到设备格式"]
  D --> M["ReplayGain<br/>交叉淡化"]
  M --> R["环形缓冲<br/>Windows 1 秒，Android 2 秒"]
  R --> EQ["10 段均衡器"]
  EQ --> T["AudioTap<br/>给可视化的副本"]
  T --> V["音量<br/>平方曲线，逐帧渐变"]
  V --> LM["限幅器<br/>−0.1 dBFS"]
  LM --> O["声卡"]
```

环形缓冲左边在解码线程上，右边在声卡回调里。几个顺序是有意安排的：

- **均衡器放在缓冲之后**，拖动滑块马上能听到，不用等缓冲播完。
- **可视化取样放在音量之前**，声音开得再小，画面也一样。
- **限幅器放在最后**，只在超过上限时起作用。

## 无缝衔接

引擎并不是“播完一首再播下一首”。当前歌曲剩余不到 5 秒（有淡化时再加上淡化时长）时，解码线程就向 `Player` 要下一首并提前打开。两首歌的输出格式相同时，新歌的声音直接写进**同一个**环形缓冲，紧接着上一首，所以中间没有任何空隙。

缓冲里同时有两首歌的声音，引擎就需要知道每一段属于谁。每首歌写入时会登记一个 `Segment`（从第几帧开始、是哪首歌）。声卡回调根据“已经听到第几帧”判断是否跨过了边界，跨过时才触发 `ItemStarted`。

“已经听到”不等于“已经取走”：声卡自己还有延迟，所以要减去 `LatencyFrames`。进度条、歌词和可视化都以这个位置为准。

**格式不同怎么办**：独占输出要跟随歌曲的采样率。下一首格式不同时，引擎记下 `_reopenWith`，等缓冲播完再重新打开设备，这时会有短暂的停顿。共享输出统一重采样到系统的格式，不会遇到这种情况。

**下一首打不开怎么办**：`OpenNext` 会报告错误并继续往后找，一次最多尝试 50 首。

## 交叉淡化

剩余时间不超过淡化时长时，解码线程同时读两首歌，按余弦和正弦曲线混合，总响度保持平稳。比特完美模式不做淡化，因为混合会改变样本。

## 队列变化时

下一首可能已经提前打开了。**任何会改变“下一首是谁”的操作，都必须调用 `InvalidateNext()`**，包括增删、移动、切换随机和重复模式。引擎会扔掉已经打开的那首，重新询问。

引擎询问时会带上“接在哪一首后面”，因为短歌可能一次预读好几首，这时“当前正在听的”并不是要接的那首。

## Player：命令怎样排队

打开网络文件或声卡可能要几秒，所以 `Player` 把这类操作放进一个队列，由一个工作线程逐个执行，界面线程只负责放入。

- **开始播放（`Replace`）** 会取消还在等网络的读取，并让更早排队的“开始播放”失效。连点十次“下一首”，只有最后一次真正打开文件。
- **跳转（`Seek`）** 只执行最新的一次。引擎的跳转是重新打开歌曲并定位；如果有一首歌正在打开，跳转不会打断它。
- **上一首** 在播放超过 3 秒后先回到开头，和 iPod 一样。
- **出错时** 只有解码、文件或网络错误才会自动跳到下一首；设备错误对每首歌都一样，直接停下。连续失败达到 10 首（或队列长度）也会停下。

听到一半或满 4 分钟算作“听过一次”，写入听歌记录并通知插件。

## 解码

FFmpeg 负责解码、解封装和重采样。Windows 用 FFmpeg.AutoGen 直接调用官方构建的 DLL；Android 由 [decoder.cpp](../../android/core/src/main/cpp/decoder.cpp) 封装成 JNI，使用自己编译的精简版 FFmpeg，只含音频，不含网络。

两端的共同行为：

- 可以从文件读，也可以从自定义的数据流读，网络歌曲走后一种方式。
- 跳转精确到样本，CUE 分轨依赖这一点。
- 坏掉的数据包会被丢弃并继续；错误超过 500 个就认定文件损坏。
- tracker 音乐（MOD、XM、IT、S3M）由 libopenmpt 解码。

## 输出模式

**Windows**

| 模式 | 特点 |
|---|---|
| WASAPI 共享 | 默认，按系统混音器的采样率输出，双声道 |
| WASAPI 独占 | 跟随歌曲采样率；设备不支持时改用整数倍或相近的采样率 |
| ASIO | 走声卡厂商的驱动 |

独占和 ASIO 可以打开“比特完美”：绕过均衡器、ReplayGain、音量、淡化和限幅；设备不支持歌曲的采样率时报错，不会悄悄重采样。再打开 DoP，就能把 DSD 原样交给解码器。

**Android**

| 模式 | 特点 |
|---|---|
| `Standard` | 默认，按系统的输出采样率 |
| `Source` | 按歌曲的采样率打开，由系统决定是否混音 |
| `BitPerfect` | Android 14 以上接 USB 设备时，请求系统原样传递；条件不满足时退回系统混音，并在界面上说明 |

设备断开时两端不同：Windows 停止播放并显示原因；Android 在原位置重新打开设备，10 秒内连续失败超过 3 次才停止。

Android 的 `FocusKeeper` 负责与其他应用共处：来电时暂停、结束后恢复，拔掉耳机时暂停，播放时保持唤醒。

## 修改时要注意

- 声卡回调里不能分配大块内存、读文件或等待。
- 持有 `_ringLock` 时只做复制和下标计算。
- 事件都在工作线程上触发，界面要自己切回界面线程。
- 这里的行为由 `EngineTests.cs` 和 `EngineTest.kt` 覆盖。测试用假声卡代替真设备，可以精确比较每个样本。

**来源**：[PlaybackEngine.cs](../../windows/OldPlayer.Core/Audio/PlaybackEngine.cs)、[Player.cs](../../windows/OldPlayer.Core/Player.cs)、[Dsp.cs](../../windows/OldPlayer.Core/Audio/Dsp.cs)、[Outputs.cs](../../windows/OldPlayer.Core/Audio/Outputs.cs)、[FFmpegDecoder.cs](../../windows/OldPlayer.Core/Audio/FFmpegDecoder.cs)、[PlaybackEngine.kt](../../android/core/src/main/java/com/oldplayer/core/audio/PlaybackEngine.kt)、[AndroidOutput.kt](../../android/core/src/main/java/com/oldplayer/core/audio/AndroidOutput.kt)、[FocusKeeper.kt](../../android/core/src/main/java/com/oldplayer/core/FocusKeeper.kt)
