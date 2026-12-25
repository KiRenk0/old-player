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

## 不变式

- 解析规则改动属于算法改动，按 [parity](parity.md) 的步骤更新 `core.json`。
- LRCLIB 会发送歌名，必须保持默认关闭。
- 查找是异步的，结果到达时要确认当前歌曲没变（Windows 用 `_trackLoad`，Android 用 `collectLatest`）。
