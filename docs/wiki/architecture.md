# 整体架构

[← 目录](README.md)

## 分层

两端的分层相同：界面只和一个“状态中心”打交道，状态中心持有播放器，播放器持有引擎。

```mermaid
flowchart TB
  subgraph UI["界面"]
    W["Windows：SkinWindow 和五个皮肤窗口"]
    A["Android：WmpSkin / IphoneSkin / IpodSkin"]
  end
  subgraph STATE["状态中心"]
    VM["MainViewModel"]
    U["Ui（界面状态）+ Music（内核入口）"]
  end
  subgraph CORE["内核（两端各一份）"]
    P["Player：队列、随机、重复、听歌记录"]
    E["PlaybackEngine：解码线程、环形缓冲、DSP"]
    L["LibraryDb / LibraryScanner"]
    S["Sources：WebDAV、Subsonic、SMB"]
    G["PluginBook / PluginScript"]
    Y["LyricParser"]
    V["AudioAnalyzer / AlchemyDirector"]
  end
  D["FFmpeg 解码"]
  O["声卡输出"]
  SH[("shared/：着色器、预设、plugin-api.js")]
  W --> VM
  A --> U
  VM --> P & L & S & G & Y
  U --> P & L & S & G & Y
  P --> E
  E --> D
  E --> O
  D -. 网络歌曲 .-> S
  E -. 声音快照 .-> V
  SH -.-> V
  SH -.-> G
```

依赖方向只有一个：界面 → 状态中心 → 内核。内核不认识任何界面类型，需要往外说话时用事件（C#）或 Flow（Kotlin）。

## 两端对照

改内核时，用这张表找到另一端的对应文件。

| 职责 | Windows | Android |
|---|---|---|
| 播放引擎 | `Audio/PlaybackEngine.cs` | `audio/PlaybackEngine.kt` |
| 解码 | `Audio/FFmpegDecoder.cs` | `audio/Decoder.kt` + `cpp/decoder.cpp` |
| 输出设备 | `Audio/Outputs.cs` | `audio/AndroidOutput.kt` |
| 均衡器、限幅、ReplayGain | `Audio/Dsp.cs` | `audio/Dsp.kt` |
| 响度测量 | `Audio/Loudness.cs` | `audio/Loudness.kt` |
| 给可视化的声音快照 | `PlaybackEngine.cs` 里的 `AudioTap` | `audio/Dsp.kt` 里的 `AudioTap` |
| 队列与播放控制 | `Player.cs` | `Player.kt` |
| 数据库 | `Library/LibraryDb.cs` | `library/LibraryDb.kt` |
| 扫描 | `Library/LibraryScanner.cs` | `library/LibraryScanner.kt` |
| 读标签 | `Library/TagService.cs` | `library/SongFiles.kt` |
| 写标签、批量改名 | `Library/TagService.cs`（含 `BatchRename`） | `library/TagWriter.kt` |
| CUE、文本编码 | `Library/CueSheet.cs`、`TextFile.cs` | `library/CueSheet.kt`、`TextFile.kt` |
| 歌词解析 | `Lyrics/Lyrics.cs` | `lyrics/Lyrics.kt` |
| 在线歌词 | `App/Services/LrcLib.cs` | `lyrics/LrcLib.kt` |
| 网络曲库 | `Sources/Sources.cs` | `sources/Sources.kt`、`SmbSource.kt`、`SourceBook.kt` |
| 按块读取与缓存 | `Sources/HttpRangeStream.cs` | `sources/RangeStream.kt` |
| 插件 | `Plugins/*.cs` | `plugins/*.kt` |
| 应用内更新 | `Updates.cs` + `App/Services/Updater.cs` | `Updates.kt` + `ui/Updater.kt` |
| 可视化数据 | `Visuals/AudioAnalyzer.cs`、`VizPreset.cs` | `visuals/AudioAnalyzer.kt`、`VizPreset.kt` |
| 可视化绘制 | `App/Visuals/VizRenderer.cs` | `app/viz/VizRenderer.kt` |
| 设置 | `App/Services/Settings.cs`（JSON 文件） | `Settings.kt`（SharedPreferences） |
| 状态中心 | `App/ViewModels/MainViewModel.cs` | `Music.kt` + `app/ui/Ui.kt` |
| 系统媒体控制 | `App/Services/SystemControls.cs` | `PlaybackService.kt`、`FocusKeeper.kt` |

Windows 列的内核文件在 `windows/OldPlayer.Core/`，Android 列在 `android/core/src/main/java/com/oldplayer/core/`。

## 点一首歌之后发生了什么

```mermaid
sequenceDiagram
  participant UI as 皮肤
  participant P as Player
  participant Q as 命令队列（一个工作线程）
  participant E as PlaybackEngine
  participant D as 解码线程
  participant C as 声卡回调
  UI->>P: PlayAll(歌曲, 位置)
  P->>P: 记下当前项，取消还在等网络的读取
  P->>Q: 排入“开始播放”
  UI-->>UI: 立即返回，界面不等待
  Q->>E: Play(item)
  E->>E: 打开新歌（旧歌此时还在响）
  E->>E: 停掉旧歌，检查设备格式是否合适
  E->>D: 启动解码线程
  loop 直到播完
    D->>E: 写入环形缓冲
    C->>E: 取数据，过均衡器、音量、限幅
  end
  E-->>P: ItemStarted（听到新歌时）
  P-->>UI: TrackChanged → 封面、歌词、队列刷新
```

有两点容易忽略：

- **先打开新歌，再停旧歌。** 网络歌曲打开得慢时，旧歌会继续播放，不会先安静几秒。
- **`ItemStarted` 在“听到”时触发**，不是在解码时。环形缓冲里可能已经有下一首的声音，但界面要等它真正从音箱里出来才切换。

## 线程模型

| 线程 | 做什么 | 不能做什么 |
|---|---|---|
| 界面线程 | 绑定、绘制、发出命令 | 读文件、访问网络、打开声卡 |
| 播放命令线程（每个 `Player` 一个） | 逐个执行播放、跳转、换设备 | — |
| 解码线程（每次开始播放一个） | 读文件、解码、重采样、淡化，写入缓冲 | 持有环形缓冲的锁做耗时的事 |
| 声卡回调线程 | 取数据、做 DSP | 等待任何慢的东西 |
| 插件线程（每个插件一个） | 运行脚本 | 直接碰界面 |
| 可视化线程 | Android 是单独的 EGL 线程；Windows 在界面线程绘制 | — |

引擎里有两把锁，用途不同：

- `_control`（Android 是 `control`）把播放、跳转、停止和改设置排成一队，可以持有较久。
- `_ringLock`（`ringLock`）只保护缓冲下标和分段表，声卡回调也要用它，所以只能短暂持有。

## 启动过程

**Windows**（`App.OnStartup`）：检查是否由更新程序启动 → 抢单实例互斥量，抢不到就通过命名管道交出参数并退出 → 初始化 FFmpeg → 读设置、选语言 → 建 `MainViewModel` → 处理命令行 → 显示皮肤窗口 → 注册系统媒体控制和桌面歌词 → 打开参数里的文件，或者扫描曲库。

**Android**：`App.onCreate` 建立 `Music` 单例，它依次建立设置、数据库、网络曲库、播放器、插件，然后在后台读曲库、恢复上次的队列、续完被中断的标签写入。`MainActivity` 只负责权限、系统选择器和显示界面，并通过 `MediaController` 让播放服务保持运行。

启动扫描有一处两端不同：Windows 会同时读取网络曲库，但只在添加过本地文件夹时才自动扫描；Android 自动扫描时不碰服务器，因为当时可能在用移动数据，只有手动扫描才读。

## 贯穿全项目的约定

- **一首歌的身份是 `(uri, cue_start_ms)`。** 本地歌曲的 uri 是路径（Android 也可能是 `content:`），网络歌曲是 `src://{曲库 id}/{路径}`。同一个文件用 CUE 分成多首时，靠起始时间区分。
- **界面文字同时写中英文。** C# 用 `Tr("中文", "English")`，XAML 用 `{c:Tr '中文', 'English'}`，Kotlin 用 `t("中文", "English")`。没有资源文件。
- **不损坏用户的文件。** 改标签先改副本、验证能解码再替换；设置先写临时文件再换名；拔掉的硬盘不会清空曲库。
- **一首坏歌不影响整个队列。** 打不开就报一条消息，然后跳到下一首。

**来源**：[Player.cs](../../windows/OldPlayer.Core/Player.cs)、[PlaybackEngine.cs](../../windows/OldPlayer.Core/Audio/PlaybackEngine.cs)、[App.xaml.cs](../../windows/OldPlayer.App/App.xaml.cs)、[MainViewModel.cs](../../windows/OldPlayer.App/ViewModels/MainViewModel.cs)、[Music.kt](../../android/core/src/main/java/com/oldplayer/core/Music.kt)、[App.kt](../../android/app/src/main/java/com/oldplayer/app/App.kt)
