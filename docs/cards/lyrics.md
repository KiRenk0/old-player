---
id: lyrics
title: 歌词
when: 改歌词解析、查找或显示
files: [windows/OldPlayer.Core/Lyrics/Readings.cs, windows/OldPlayer.Core/Lyrics/LyricMotion.cs, windows/OldPlayer.Core/Lyrics/LyricEditor.cs, windows/OldPlayer.Core/Lyrics/LyricWriter.cs, windows/OldPlayer.Core/Lyrics/Lyrics.cs, android/core/src/main/java/com/oldplayer/core/lyrics/Lyrics.kt, windows/OldPlayer.App/ViewModels/MainViewModel.cs, android/app/src/main/java/com/oldplayer/app/ui/Ui.kt]
verified: e85faa1
---

## 事实

- 顺序：**自己编辑的**（曲库 `own_lyrics` 表）→ 旁边的文件 → 内嵌 → 插件（每个最多 30 秒）→ LRCLIB（默认关）。
- 旁边的文件：`.ttml .spl .lrc .srt .txt`；文件名同歌曲、`标题` 或 `艺术家 - 标题`；CUE 分轨只认后两种。
- `LyricParser.Parse` 按内容识别 TTML → SRT → LRC/SPL → 纯文本，不看扩展名。
- 行首连续的时间 = 这一行重复；无时间的后续行、或时间相同的第二行 = 翻译；有时间无文字 = 上一行结束。
- 最后一行默认持续 8 秒。
- **音译** `LyricLine.Roman`（文件自带的）：TTML `x-roman`、`x-romanization`；LRC 里原文是非拉丁文字、同一时间有两行以上、其中恰好一行是拉丁字母时，那一行是音译。只有一行拉丁字母时解析器当作翻译，`Readings.Add` 发现它和生成的读音相近时再移到 `Roman`。文件带 `[roman:yes]` 时，最后一行拉丁字母总是音译，这个标记由 `LyricWriter` 在分不清时写出。
- **写出** `LyricWriter`：写成 LRC 或增强 LRC，时间精确到 0.01 秒，再读回来内容相同。两行时间相同会被当成翻译，所以写出时至少隔 0.01 秒。
- **打轴** `LyricEditor`：纯逻辑，三端各一份，用 `shared/testdata/lyric-edit.json` 核对每一步。只标了一部分时间时不能保存（`CanSave`）。打开编辑时先把用户的偏移算进时间，保存后偏移归零。
- **自己编辑的歌词**按歌曲存在数据库（v5），`saved_at` 晚的优先；备份和 WebDAV 同步都带上。导出和写标签是另外的动作。iOS 在歌词编辑页的“更多”中将歌词写入本地文件，成功后同步曲库歌词并清零偏移。
- **外观** `LyricLook`：默认值就是原来的样子。录制 Selfie Sing 时不用字号、行距和居中，因为画面里的位置是固定的。
- **应用外的歌词**：Windows `TaskbarLyrics` 是盖在任务栏上的窗口，鼠标穿过，每 0.4 秒重新放到最前，全屏程序运行时隐藏。Android `StatusLyrics` 是状态栏位置的悬浮窗。`SessionWords` 决定用歌词代替标题还是艺术家，Android 走 `Music.lyricLine` → `SessionPlayer`，iOS 走 `AudioEngineController.tellWords`。iOS 实时活动在扩展 `ios/OldPlayerLive`，只能在应用打开时开始，之后在后台更新。
- 编码：UTF-8 → Shift-JIS（含假名时）→ GB18030 → Big5。
- 每首歌单独保存歌词时间偏移 `lyric_offset_ms`（存于数据库，重扫保留）；界面调整和点击歌词跳转均按当前歌曲的偏移计算。
- 在线歌词（LRCLIB）两端都有磁盘缓存，按 `SHA-1(artist + "\n" + title + "\n" + durationMs/4000)` 存入缓存目录的 `lyrics/`。
- 对唱：LRC 行首 `v1:` / `v2:`、TTML `ttm:agent` → `LyricLine.Right`（第二个人靠右）。和声：LRC `[bg:<…>…]`、TTML `x-bg` → `LyricLine.Background`，括号去掉。
- **显示只有一种样子**，没有样式可选：大字靠左，正在唱的行亮，其余按距离变暗变模糊，停在视图高度的 0.3 处；≥ 4 秒的间奏显示三个点。
- `LyricMotion`（三端各一份）管行的位置：弹簧 k=100、c=16.7，下面的行依次晚 0.05 秒出发；`LyricFlow` 管词的排版、扫光边缘、字母起伏和发光。界面只测量和绘制：`LyricsView.cs`、`LyricPainter.kt`、`LyricPainter.swift`。
- 逐词变亮的条件：歌词自带逐字时间，**或者**唱歌已打开（这时由 `KaraokeWords()` 按字词分配时间）。否则整行变亮。
- **读音行**（三端）：原文下面一行罗马字或拼音，界面只显示 `LyricLine.Reading`（带逐词时间，与原文的词一起亮）。有 `Roman` 时由它排成，没有时在本机生成。编辑和写出只用 `Roman`，所以生成的读音不会被存进歌词。`Readings` + `shared/readings/readings.dat`（约 6.5 MiB，由 `native/make-readings.py` 生成）。
  - 日语：缩减的 IPADIC + 维特比 → 平文式罗马字；中文：短语 + 相邻字 → 拼音；韩语：文化观光部式，含音变；俄语、希腊语等按表转写。
  - 不认识的文字（如泰语）只有歌词自带音译时才有读音行。
  - 三个开关：`ShowReading`、`ShowTranslation`（默认开）、`ChineseReading`（中文歌词标拼音，默认只在英文界面打开）。入口：歌词旁的“文A”按钮、设置、车载界面的“更多”。读音和翻译开关以 `showReading`、`showTranslation` 进入备份。三端兼容旧测试版的 `lyricRoman`、`lyricTranslation`，新旧字段同时存在时优先用新字段。`LyricLook.Roman` 和 `Translation` 跟随这两个开关。
  - 准确率：日语 92.5% 的句子全对（同一测试集上 MeCab 是 92.1%），中文多音字 96.9%。人名、当て字、一字多训仍会错。
- **Selfie Sing**（三端）：摄像头 + 歌词 + 人声滑块 + 录制 MP4（1280×720 或 720×1280，30 帧）。`TakeMixer` 把“听到的歌”和麦克风按时钟对齐。画面效果只有 `SelfieEffect.All` 四个颜色矩阵。没有摄像头时用模糊封面，没有麦克风时只录歌。文件只存在本机。
  - Windows：`SelfieSingWindow`、`TakeRecorder.cs`（MediaTranscoder）→ `视频\Old Player`。
  - Android：`SelfieStage.kt`（Camera2 → GLES → 屏幕和编码器）、`TakeRecorder.kt`（MediaCodec）→ `Movies/Old Player`。外放时用系统回声消除。
  - iOS：`SelfieStage.swift`、`TakeRecorder.swift`（AVAssetWriter）→ “文件”里的 `Old Player/Selfie Sing`。没有回声消除，提示用户戴耳机。

## 不变式

- 解析规则改动属于算法改动，按 [parity](parity.md) 的步骤更新 `core.json` 和 `lyric-edit.json`。
- LRCLIB 会发送歌名，必须保持默认关闭。
- 读音算法三端结果必须相同，标准答案 `shared/testdata/readings.json`（`OP_WRITE_TESTDATA=1` 跑 `ReadingTests` 重写）。
- 查找是异步的，结果到达时要确认当前歌曲没变（Windows 用 `_trackLoad`，Android 用 `collectLatest`）。
