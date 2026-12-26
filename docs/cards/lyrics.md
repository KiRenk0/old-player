---
id: lyrics
title: 歌词
when: 改歌词解析、查找或显示
files: [windows/OldPlayer.Core/Lyrics/Lyrics.cs, android/core/src/main/java/com/oldplayer/core/lyrics/Lyrics.kt, windows/OldPlayer.App/ViewModels/MainViewModel.cs, android/app/src/main/java/com/oldplayer/app/ui/Ui.kt]
verified: e85faa1
---

## 事实

- 顺序：旁边的文件 → 内嵌 → 插件（每个最多 30 秒）→ LRCLIB（默认关）。
- 旁边的文件：`.ttml .spl .lrc .srt .txt`；文件名同歌曲、`标题` 或 `艺术家 - 标题`；CUE 分轨只认后两种。
- `LyricParser.Parse` 按内容识别 TTML → SRT → LRC/SPL → 纯文本，不看扩展名。
- 行首连续的时间 = 这一行重复；无时间的后续行、或时间相同的第二行 = 翻译；有时间无文字 = 上一行结束。
- 最后一行默认持续 8 秒。
- 编码：UTF-8 → Shift-JIS（含假名时）→ GB18030 → Big5。
- 每首歌单独保存歌词时间偏移 `lyric_offset_ms`（存于数据库，重扫保留）；界面调整和点击歌词跳转均按当前歌曲的偏移计算。
- 在线歌词（LRCLIB）两端都有磁盘缓存，按 `SHA-1(artist + "\n" + title + "\n" + durationMs/4000)` 存入缓存目录的 `lyrics/`。
- **逐字卡拉OK样式**（Windows / Android / iOS 三端）：`LyricStyle` 支持 `apple`（Apple Music 逐字柔光、微浮与 `• • •` 间奏圆点，默认）、`retro`（老式卡拉OK粗描边青金擦除与 `3 · 2 · 1` 倒计时）和 `standard`（标准简洁）。若歌词自带逐字时间则直接使用；若仅有整行时间，则由 `LyricLine.KaraokeWords()` 按中日韩单字 / 英文单词确定性拆分并均匀分配时长。`LyricStyle` 已加入 `BackupSettings` 可选字段。
- **Selfie Sing 唱歌舞台**（三端）：Windows 使用 WinRT `MediaCapture`（仅视频，不影响 WASAPI），Android 使用 Camera2 → GPU `TextureView`（零拷贝，`ColorMatrixColorFilter` 滤镜），iOS 使用 `AVCaptureSession`（仅视频，`automaticallyConfiguresApplicationAudioSession = false`，不中断 `AVAudioEngine`）→ `AVCaptureVideoPreviewLayer`。无摄像头或未授权时自动降级为封面舞台背景，并支持 5 种滤镜（自然/霓虹舞台/复古 KTV/黑白/暖光）。

## 不变式

- 解析规则改动属于算法改动，按 [parity](parity.md) 的步骤更新 `core.json`。
- LRCLIB 会发送歌名，必须保持默认关闭。
- 查找是异步的，结果到达时要确认当前歌曲没变（Windows 用 `_trackLoad`，Android 用 `collectLatest`）。
