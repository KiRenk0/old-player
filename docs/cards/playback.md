---
id: playback
title: 播放内核
when: 改播放、队列、跳转、淡化、输出设备
files: [windows/OldPlayer.Core/Audio/SmartMix.cs, windows/OldPlayer.Core/Audio/MixPlanner.cs, windows/OldPlayer.Core/Audio/PlaybackEngine.cs, windows/OldPlayer.Core/Audio/Effects.cs, windows/OldPlayer.Core/Audio/Tempo.cs, windows/OldPlayer.Core/Player.cs, windows/OldPlayer.Core/Audio/Outputs.cs, android/core/src/main/java/com/oldplayer/core/audio/PlaybackEngine.kt, android/core/src/main/java/com/oldplayer/core/Player.kt, android/core/src/main/java/com/oldplayer/core/audio/AndroidOutput.kt]
verified: e85faa1
---

## 事实

- 数据流：解码线程（解码、重采样、ReplayGain、交叉淡化、跳过静音、变速变调）→ 环形缓冲 → 声卡回调（减去人声 → 音效链 → `AudioTap` → 音量 → 限幅 → 淡入淡出 → 可选的 PCM 转 DSD）。
- **音效链** `EffectChain`：两个均衡器永远各有一个，默认链就是“均衡器、参数均衡器”，输出与没有链的时候逐样本相同。效果的名称、范围和默认值在 `EffectBook`（Kotlin 是 `EffectKind.values`），三端一致，界面由它生成。留在链里的效果在改顺序时保留自己的状态。标准答案 `shared/testdata/effects.json`。
- `Set` 可能要读脉冲响应文件，所以走 `Player.SetEffects`（命令队列），不在界面线程和回调里调用引擎的 `SetEffects`。
- **音效预设** `SoundPreset` = 整条链 + 两个均衡器，三端写成同样的 JSON（`shared/testdata/sound-presets.json`），随备份走。设备对应的预设存在设置里，不进备份。只有**换了设备**才套用，同一设备重新打开不会覆盖手工改动。Windows 由 `DeviceOpened` 通知，Android 用 `AudioDeviceCallback`，iOS 用 `routeChangeNotification`。
- 脉冲响应：Windows 记完整路径；手机把文件复制进应用自己的文件夹，链里只记文件名。
- **淡入淡出**：暂停、停止、跳转前 `FadeOutLocked` 等到听不见为止，所以只能在命令线程上调用。比特完美时不做。
- **片段循环**在解码线程里回到 A 点，记在当前歌曲上，换歌就失效。
- **续播** `PlaceMemory`：离开歌曲时 `KeepPlace` 写 `resume_ms`，头尾各 10 秒不算，听完清零。`BackupSettings` 里的名字是 `Off / Long / All`。
- **播放跟随光标**：`SetCursor` 标记的歌在下一次取歌时插到当前歌曲后面，只放一次。取歌会提前好几首，靠 `_cursorAfter`（iOS 是 `PlaybackQueue.mark`）保证不重复。
- **PCM 转 DSD**（只有 Windows，`DsdModulator`）：独占或 ASIO、没开比特完美时，设备固定以 176.4 kHz 打开，全部处理做完后变成 DSD64，再包成 DoP。静音也要经过它，标记断了解码器就会退回 PCM。
- **Selfie Sing 回声消除**（三端 `EchoCanceller` + `TakeMixer.EchoCancellation` / `echoCancellation`，默认关以保持旧单测确定性；录音界面开关默认开）：轻量级 NLMS 自适应 FIR 滤波器，带双讲保护与权重限幅；iOS 外放时同时将 `AVAudioSession` 模式切换为 `.voiceChat` 调用硬件 AEC。
- **VST3（Windows）/ AUv3（iOS）/ 自有 USB DAC 驱动（Android）**：Windows `Vst3Host.cs` 扫描 `.vst3`、`moduleinfo.json` 与 PE `0x8664` 架构，作为 `EffectKind.Vst3` 接入音效链（缺失/不兼容/异常自动直通）；iOS `AuV3Host.swift` 使用 `AVAudioUnitComponentManager` 发现并实例化效果插件；Android `usb_audio.cpp`（Linux `usbdevice_fs` 等时 URB）+ `UsbAudioDriver.kt`（UAC1/UAC2 描述符解析与 16/24/32-bit 位精确打包）通过 `OutputMode.UsbDirect` 接入，无 DAC 或未授权时回退 `AndroidOutput`。
- **唱歌（实时人声分离）**：`SingStage`（iOS 在 `SongStream` 里）用单独的线程沿环形缓冲往前跑 Spleeter 2-stem 网络（`shared/sing/voice.bin`，int8，19.7 MB，离线），结果写进第二个环，帧号与第一个环相同。回调里输出 `mix − (1 − gain) × voice`，gain = 音量²；100% 时逐位不变。
  - 每次看 64 帧频谱、用中间 32 帧（前 20、后 12），所以解码要多提前：Windows 1 秒、手机 3 秒。缓冲都是 5 秒，因为还要回看。
  - 跳转后重新对准，`epoch` 防止用到旧的结果。跟不上时报 `TooSlow` 并自动关闭；比特完美、多声道和 iOS 受保护的 Apple Music 歌曲不能唱（`CanSing`）。
  - 网络在 Windows 是 `VoiceNet.cs`，Android 和 iOS 共用 `shared/sing/voice.h`。标准答案 `shared/testdata/voice.json`；模型由 `native/make-voice-model.py` 生成。
- 剩余 < 5 秒 + 淡化时长时，用 `next(after)` 要下一首并提前打开，写进同一个缓冲，这就是无缝衔接。
- **智能过渡**（`Engine.SmartMix`，默认关，与交叉淡化二选一）：剩余 < 110 秒时，`MixPlanner` 在低优先级线程上分析这首的最后 45 秒和下一首的前 45 秒（节拍、小节、和声、用 `voice.bin` 找人声），算好整段过渡的样本。引擎把第一首放到 `Cut`，放 `Samples`，再从 `Resume` 接第二首，接缝逐样本相连。
  - 两种做法：速度相差 ≤ 8.5% 时对齐节拍，在小节线上换低音，前一位唱完后一位才开口；否则第二首的第一拍落在第一首的拍子上，必要时加混响。代价函数在所有切入点里选最好的：少丢音乐、不让两个人同时唱、不让鼓打架、不留空洞。
  - 不处理：同专辑连续曲目（本来就无缝）、网络歌曲、短于 40 秒、比特完美、单曲循环、片段循环，以及从上次位置续播的下一首。来不及算完就无缝衔接。
  - `MixPlanner` 必须和引擎读出完全相同的样本：从同一个 `StartedAt` 开始读（片段循环回到 A 点时更新），重采样质量也要一致。
  - 手动切歌时 `SlipInto`：旧歌在新歌下面用 0.9 秒退去。它先于淡入淡出尝试；变速、变调、唱歌时不用，改走 `FadeOutLocked`。
  - “专辑内相接不淡化”（`SmartCrossfade`）只管普通交叉淡化，智能过渡自己识别同专辑连续曲目。
  - Windows 是 `SmartMix.cs`；Android 和 iOS 共用 `shared/mix/smartmix.h`，`native/mix-check.cpp` 用 `shared/testdata/mix.json` 核对两者。
- 每首歌一个 `Segment`。位置、`ItemStarted`、可视化都按“听到的帧”算：`_read - LatencyFrames`。
- 下一首的设备格式不合适：设 `_reopenWith`，缓冲放完后重开设备。只发生在跟随歌曲采样率的输出上。
- `Seek` = 用新位置重新 `StartLocked`，会重新打开文件。
- 比特完美（非共享输出）绕过 DSP，不淡化。DSD 直通（DoP）还要求打开比特完美。
- `Player` 的慢操作都进命令队列，由一个工作线程执行。`Replace` 取消旧的网络读取，只有最新的一次生效。
- 听过一次 = 听满一半或 4 分钟。
- `Restore` 恢复上次队列与播放位置（`Position` 在停止时返回 `_resumeFrom`/`resumeFrom`），开始播放后从该处继续；距结尾不足 1 秒时归零。
- `ClearQueue` 停止播放、清空队列与当前歌曲，并取消睡眠定时器。
- 睡眠定时器支持定时暂停和“播完这首再停”（设置后调用 `InvalidateNext()`，让 `NextItem` 返回 `null`，结束时自动清除）。
- 播放速度（0.5x–2.0x）和音高（±12 半音）通过 `Tempo`（WSOLA 拉伸加变采样；iOS 用系统的 `timePitch`）在解码线程写入环形缓冲前处理，音高不变，比特完美/DoP 时自动绕过。`Segment.Speed` 记录各段速率以便准确计算进度。
- Android `PlaybackService` 继承 `MediaLibraryService`，声明了 `MediaBrowserService` 与 `MediaButtonReceiver`，并在 `onPlaybackResumption` 中等待 `Music.ensureRestored()` 后返回恢复队列；Android Auto 浏览与搜索树由 `AutoBrowser` 统一提供。

## 不变式

- 队列、随机、重复有任何变化，都要调用 `Engine.InvalidateNext()`。
- 界面只调用 `Player` 的方法，不直接调用 `Engine.Play/Seek/Stop`（会在界面线程上打开文件）。
- `_control` 可以久持；`_ringLock` 只做复制和计算。不要在持有 `_ringLock` 时取 `_control`。
- 声卡回调里不分配大内存、不做 IO、不等待。
- 事件在线程池上触发，不在锁内触发。
- 先打开新歌，再停旧歌（`StartLocked` 的顺序）。
- `NextItem` 以传入的 `after` 为准，不能用“当前歌曲”，因为短歌会一次预读多首。
- 设备错误不自动跳歌，只有解码、IO 和网络错误才跳。

## 检查

`EngineTests.cs`、`EngineTest.kt` 用假声卡逐样本比较。改了衔接或淡化，两边都要加用例。音效看 `EffectTests`，淡入淡出、循环、续播和光标看 `ControlTests`，PCM 转 DSD 看 `DsdTests`（三端同名，DSD 只有 Windows）。
