---
id: lyrics
title: 歌词
when: 改歌词解析、查找或显示
files: [windows/OldPlayer.Core/Lyrics/LyricMotion.cs, windows/OldPlayer.Core/Lyrics/Lyrics.cs, android/core/src/main/java/com/oldplayer/core/lyrics/Lyrics.kt, windows/OldPlayer.App/ViewModels/MainViewModel.cs, android/app/src/main/java/com/oldplayer/app/ui/Ui.kt]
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
- 对唱：LRC 行首 `v1:` / `v2:`、TTML `ttm:agent` → `LyricLine.Right`（第二个人靠右）。和声：LRC `[bg:<…>…]`、TTML `x-bg` → `LyricLine.Background`，括号去掉。
- **显示只有一种样子**，没有样式可选：大字靠左，正在唱的行亮，其余按距离变暗变模糊，停在视图高度的 0.3 处；≥ 4 秒的间奏显示三个点。
- `LyricMotion`（三端各一份）管行的位置：弹簧 k=100、c=16.7，下面的行依次晚 0.05 秒出发；`LyricFlow` 管词的排版、扫光边缘、字母起伏和发光。界面只测量和绘制：`LyricsView.cs`、`LyricPainter.kt`、`LyricPainter.swift`。
- 逐词变亮的条件：歌词自带逐字时间，**或者**唱歌已打开（这时由 `KaraokeWords()` 按字词分配时间）。否则整行变亮。
- **Selfie Sing**（三端）：摄像头 + 歌词 + 人声滑块 + 录制 MP4（1280×720 或 720×1280，30 帧）。`TakeMixer` 把“听到的歌”和麦克风按时钟对齐。画面效果只有 `SelfieEffect.All` 四个颜色矩阵。没有摄像头时用模糊封面，没有麦克风时只录歌。文件只存在本机。
  - Windows：`SelfieSingWindow`、`TakeRecorder.cs`（MediaTranscoder）→ `视频\Old Player`。
  - Android：`SelfieStage.kt`（Camera2 → GLES → 屏幕和编码器）、`TakeRecorder.kt`（MediaCodec）→ `Movies/Old Player`。外放时用系统回声消除。
  - iOS：`SelfieStage.swift`、`TakeRecorder.swift`（AVAssetWriter）→ “文件”里的 `Old Player/Selfie Sing`。没有回声消除，提示用户戴耳机。

## 不变式

- 解析规则改动属于算法改动，按 [parity](parity.md) 的步骤更新 `core.json`。
- LRCLIB 会发送歌名，必须保持默认关闭。
- 查找是异步的，结果到达时要确认当前歌曲没变（Windows 用 `_trackLoad`，Android 用 `collectLatest`）。
