# 歌词

[← 目录](README.md)

## 查找顺序

找到就停，后面的不再查：

1. **歌曲旁边的歌词文件**，依次试 `.ttml`、`.spl`、`.lrc`、`.srt`、`.txt`。文件名可以与歌曲相同，也可以是“标题”或“艺术家 - 标题”；CUE 分轨只认后两种。
2. **文件内嵌的歌词**。
3. **插件**，按顺序询问每个提供歌词的插件，每个最多等 30 秒。
4. **LRCLIB 在线查找**，默认关闭，因为会把歌名发送到 lrclib.net。

网络歌曲的前两步由各自的曲库完成，只找同名文件。这里两端不一致：Windows 的 WebDAV 只认 `.lrc` 和 `.ttml`，Android 的 WebDAV 和 SMB 还认 `.spl` 和 `.srt`。

在线结果：Android 按“艺术家 + 标题 + 大致时长”缓存，同一首歌只查一次；Windows 目前每次播放都重新查找，路线图里有这一项。

## 支持的格式

`LyricParser.Parse` 只看内容，不看扩展名：

| 格式 | 怎样识别 | 能力 |
|---|---|---|
| TTML | 以 `<` 开头并含有 `<tt` | 逐字、翻译 |
| SRT | 含有 `00:00:00,000 --> …` | 逐行 |
| LRC、增强 LRC、SPL | 含有 `[mm:ss.xx]` 或 `<mm:ss.xx>` | 逐行或逐字、翻译 |
| 纯文本 | 以上都不是 | 不滚动 |

所以插件返回的歌词可以是上面任意一种格式。

## 解析后的结构

`LyricDocument` 有若干 `LyricLine`，每行有起止时间、文字、可选的逐字时间（`LyricWord`）和可选的翻译。几条容易忽略的规则：

- 行首连续的多个时间表示这一行重复出现，逐字时间会相应平移。
- 紧跟在有时间的行后面、自己没有时间的行，是上一行的翻译。
- 时间相同的第二行，也是翻译。
- 只有时间没有文字的行，表示上一行在这里结束。
- `[offset:]` 会应用到所有时间；用户在界面上调整的偏移另外保存，目前所有歌曲共用一个值。

对唱时第二个人的行带 `Right`，和声放在这一行的 `Background` 里。

## 显示

- **皮肤里的歌词**：`LyricsView`，点一行可以跳到那里。行怎样移动由 `LyricMotion` 决定，词怎样变亮由 `LyricFlow` 决定；三端各有一份，用 `core.json` 里的 `motion` 逐帧核对。
- **逐词变亮**：歌词带逐字时间，或打开了“唱歌”时才有；其他时候整行变亮，不假装知道每个字的时间。
- **Windows 桌面歌词**：`DesktopLyrics`，透明置顶窗口，锁定后鼠标可以穿过。
- **读音和翻译**：每行下面可以有读音（罗马字、拼音）和翻译，各有开关。读音在本机生成，不联网；歌词自带时用自带的。
- **Android 悬浮歌词**：`FloatingLyrics`，需要用户授予悬浮窗权限。

## 修改解析规则

解析的标准答案在 `shared/testdata/core.json`。改规则时：

1. 两端的解析器一起改。
2. 设置 `OP_WRITE_TESTDATA=1` 运行 Windows 测试，重写标准答案。
3. 检查这份文件的 diff，确认只有预期的变化。
4. 运行 Android 测试，确认结果一致。

**来源**：[Lyrics.cs](../../windows/OldPlayer.Core/Lyrics/Lyrics.cs)、[Player.cs](../../windows/OldPlayer.Core/Player.cs) 的 `LocalLyrics`、[MainViewModel.cs](../../windows/OldPlayer.App/ViewModels/MainViewModel.cs) 的 `OnTrack`、[Lyrics.kt](../../android/core/src/main/java/com/oldplayer/core/lyrics/Lyrics.kt)、[SongFiles.kt](../../android/core/src/main/java/com/oldplayer/core/library/SongFiles.kt)、[Ui.kt](../../android/app/src/main/java/com/oldplayer/app/ui/Ui.kt) 的 `loadLyrics`
