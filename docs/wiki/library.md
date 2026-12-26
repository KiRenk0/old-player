# 曲库

[← 目录](README.md)

## 数据库

两端各有一个 SQLite 文件 `library.db`，表结构相同：

```mermaid
erDiagram
  tracks ||--o{ playlist_items : "被收录"
  playlists ||--o{ playlist_items : "包含"
  tracks ||--o{ history : "被听过"
  tracks {
    int id PK
    text uri "与 cue_start_ms 一起唯一"
    int cue_start_ms
    int cue_end_ms
    real track_gain "ReplayGain"
    int size "指纹"
    int modified_at "指纹"
    int play_count
    int rating "界面上还没有"
  }
  playlists {
    int id PK
    text name
  }
  playlist_items {
    int playlist_id
    int position
    int track_id
  }
  history {
    int track_id
    int played_at
    int listened_ms
  }
```

- **一首歌由 `(uri, cue_start_ms)` 唯一确定。** 普通歌曲的起始时间是 0。
- **重新扫描不会丢掉积累的数据。** `Upsert` 遇到已有的歌曲时保留 id、播放次数、星级和测量过的响度，播放列表因此不会失效。
- 删除歌曲时，播放列表项和听歌记录一起删除（外键级联）。
- 所有访问都很短，Windows 端共用一个加锁的连接，日志模式是 WAL。

> **还没有表结构升级机制。** Windows 只有 `CREATE TABLE IF NOT EXISTS`，Android 的 `onUpgrade` 是空的，版本号一直是 1。第一次需要加列时，要先把升级机制补上，否则老用户的数据库不会改变。

## 扫描

```mermaid
flowchart TB
  A["列出文件夹里的音频和 CUE"] --> B{"大小和修改时间<br/>与数据库一致？"}
  B -- 是 --> K["跳过"]
  B -- 否 --> C["读标签，4 个文件并行"]
  C --> D["每 200 首写一次数据库"]
  D --> E["移除已经不存在的歌曲"]
```

“大小 + 修改时间”就是文件的指纹。CUE 文件也计入它对应的音频的指纹，所以只改 CUE 也会重新读取。

**拔掉的硬盘不会清空曲库。** 只有文件夹当前能访问，而文件确实不在了，才会移除歌曲。用户主动从设置里删掉的文件夹，其中的歌曲会移除。

Android 的来源多一个：系统的媒体索引（MediaStore）。用户也可以通过系统选择器添加文件夹，这类歌曲的 uri 以 `content:` 开头。

启动时的自动扫描只在有变化时才提示。

### 流媒体软件的下载

QQ音乐、网易云音乐等下载的普通音频与其他文件没有区别，加入它们的文件夹就能播放。界面只是帮用户找到文件夹。

加密的文件（`.ncm`、`.mflac`、`.mgg`、`.kgm`、`.kwm` 等）用来限制会员内容，Old Player 不解密。但不能悄悄跳过，否则用户会以为扫描坏了：扫描时按来源计数，手动扫描后说明。`.xm` 不算加密格式，因为它也是 tracker 音乐。

## CUE 分轨

一个大文件加一个 `.cue`，会变成多首共用同一个 uri 的歌曲，用起始和结束时间区分。播放时引擎定位到起点，按帧数精确截止，所以相邻两轨之间仍然无缝。

CUE 分轨和网络歌曲不能编辑标签，也不能改名。

## 文本编码

很多旧的 CUE 和歌词没有声明编码。`TextFile` 先试 UTF-8；不成立时，如果按 Shift-JIS 解出来含有假名就用 Shift-JIS，否则用 GB18030，最后是 Big5。两端结果由共用的测试数据保证一致。

## 编辑标签

改坏用户的音乐是最不能接受的错误，所以写标签的步骤比较多：

1. 把文件复制一份，在副本上改。
2. 用解码器打开副本，确认时长相差不超过 0.5 秒，并且能读出声音。
3. 用副本替换原文件。任何一步失败，原文件都保持原样。

替换这一步两端不同：

- **Windows** 的副本在同一个文件夹里，用 `File.Replace` 一次换掉。
- **Android** 往往没有“换掉”的权限，只能覆盖写入。因此先在 `filesDir/tagwork` 里留下完好的副本和一个 `.for` 记录，写完再删。如果中途断电或被系统杀掉，下次启动时 `TagWriter.recover()` 会接着写完。

Android 11 以上修改别的应用的文件要由用户同意，界面会先弹出系统的确认框，再开始写。

## 批量重命名

用 `{track}`、`{disc}`、`{title}`、`{artist}`、`{album}`、`{year}` 组成模式。先由 `Plan` 列出每个文件会变成什么、有没有冲突，确认后才执行。执行后得到一份反向的步骤，用来撤销。没有音轨号的歌曲会自动去掉模式里的音轨号和它后面的分隔符。

## 响度

`LoudnessMeter` 按 EBU R128 测量整首歌，换算成 ReplayGain，目标是 −18 LUFS。结果只存进数据库，**不写进音乐文件**。播放时用哪个值、是否为避免削波而降低增益，由 `ReplayGain.LinearGain` 决定。

## 听歌统计

听满一半或 4 分钟记一次，保存在 `history`。“最近播放”和“统计”两个页面都从这张表计算。

**来源**：[LibraryDb.cs](../../windows/OldPlayer.Core/Library/LibraryDb.cs)、[LibraryScanner.cs](../../windows/OldPlayer.Core/Library/LibraryScanner.cs)、[TagService.cs](../../windows/OldPlayer.Core/Library/TagService.cs)、[TextFile.cs](../../windows/OldPlayer.Core/Library/TextFile.cs)、[Loudness.cs](../../windows/OldPlayer.Core/Audio/Loudness.cs)、[LibraryDb.kt](../../android/core/src/main/java/com/oldplayer/core/library/LibraryDb.kt)、[TagWriter.kt](../../android/core/src/main/java/com/oldplayer/core/library/TagWriter.kt)
