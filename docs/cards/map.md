---
id: map
title: 功能在哪里
when: 需要找到某个功能的代码
files: [windows/OldPlayer.Core, windows/OldPlayer.App, android/core, android/app, shared]
verified: e85faa1
---

路径缩写：
- `WC` = `windows/OldPlayer.Core`，`WA` = `windows/OldPlayer.App`
- `AC` = `android/core/src/main/java/com/oldplayer/core`，`AA` = `android/app/src/main/java/com/oldplayer/app`

| 功能 | Windows | Android |
|---|---|---|
| 播放引擎 | `WC/Audio/PlaybackEngine.cs` | `AC/audio/PlaybackEngine.kt` |
| 队列、随机、重复、听歌记录 | `WC/Player.cs` | `AC/Player.kt` |
| 解码 | `WC/Audio/FFmpegDecoder.cs` | `AC/audio/Decoder.kt`、`android/core/src/main/cpp/decoder.cpp` |
| 格式转换、标签脚本 | `WC/Library/Converter.cs`、`TagScript.cs`、`WC/Audio/AudioEncoder.cs` | `AC/library/Converter.kt`、`TagScript.kt`、`shared/media/encoder.h` |
| 文件工具 | `WA/Dialogs/ToolDialog.cs`、`WC/Library/FileJobs.cs` | `AA/skins/ToolPages.kt`、`AC/Toolbox.kt`、`AC/library/Shelves.kt`（iOS 见 `FileDesk.swift`、`FileToolViews.swift`、`FileBatch.swift`） |
| 校验、比较、查标签 | `WC/Audio/FileCheck.cs`、`WC/Sources/TagLookup.cs` | `AC/audio/FileCheck.kt`、`AC/sources/TagLookup.kt`（iOS 见 `AudioJobs.swift`、`TagLookup.swift`） |
| CD | `WC/Audio/CompactDisc.cs`、`WA/Dialogs/CdDialog.cs` | 无光驱，使用 CUE 分轨 |
| 声卡输出 | `WC/Audio/Outputs.cs` | `AC/audio/AndroidOutput.kt` |
| 均衡器、参数均衡器、限幅、ReplayGain | `WC/Audio/Dsp.cs` | `AC/audio/Dsp.kt` |
| 音效链、音效预设 | `WC/Audio/Effects.cs`、`SoundPreset.cs`、`WA/ViewModels/MainViewModel.Sound.cs`、`WA/Dialogs/SettingsDialog.Effects.cs` | `AC/audio/Effects.kt`、`SoundPreset.kt`、`AC/SoundBook.kt`、`AA/skins/SoundPages.kt`（iOS：`Effects.swift`、`SoundPreset.swift`、`Engine/SoundBook.swift`、`UI/SoundViews.swift`） |
| 变速、变调、跳过静音、脉冲响应 | `WC/Audio/Tempo.cs` | `AC/audio/Tempo.kt`、`AC/SoundBook.kt`（iOS：`SilenceGate.swift`、`AudioEngineController.swift`） |
| 片段循环、续播、跟随光标 | `WC/Player.cs`、`WA/ViewModels/MainViewModel.Sound.cs` | `AC/Player.kt`、`AC/SoundBook.kt`（iOS：`SongStream.swift`、`PlaybackQueue.swift`、`Engine/SoundBook.swift`） |
| 书签 | `WA/Dialogs/BookmarksDialog.cs` | `AA/skins/SoundPages.kt` `BookmarksPage` |
| PCM 转 DSD | `WC/Audio/DsdModulator.cs` | 无 |
| 投送（DLNA / Chromecast） | `WC/Cast/`、`WA/Dialogs/CastDialog.*` | `AC/cast/`、`AA/skins/EditPages.kt` |
| WebDAV 跨设备同步 | `WC/Sources/WebDavSync.cs` | `AC/sources/WebDavSync.kt` |
| 听歌年报 | `WC/Library/YearReport.cs`、`WA/Services/YearReportRenderer.cs` | `AC/library/YearReport.kt`、`AA/ui/YearReportRenderer.kt` |
| 本地听歌统计 | `WC/Library/LocalStats.cs` | `AC/library/LocalStats.kt` |
| Last.fm 听歌记录与统计 | `WC/Sources/LastFm.cs` | `AC/sources/LastFm.kt`、`AA/skins/EditPages.kt` |
| 迷你模式 / 画中画 | `WA/Views/MiniPlayerWindow.*` | `AA/App.kt`（PiP） |
| 可视化取样 `AudioTap` | `WC/Audio/PlaybackEngine.cs` 末尾 | `AC/audio/Dsp.kt` 末尾 |
| 响度测量 | `WC/Audio/Loudness.cs` | `AC/audio/Loudness.kt` |
| 数据库 | `WC/Library/LibraryDb.cs` | `AC/library/LibraryDb.kt` |
| 数据类型 `Track` | `WC/Library/Models.cs` | `AC/library/Models.kt` |
| 扫描 | `WC/Library/LibraryScanner.cs` | `AC/library/LibraryScanner.kt` |
| 读标签、封面、内嵌歌词 | `WC/Library/TagService.cs` | `AC/library/SongFiles.kt` |
| 写标签 | `WC/Library/TagService.cs` `Write` | `AC/library/TagWriter.kt` `write` |
| 批量改名 | `WC/Library/TagService.cs` `BatchRename` | `AC/library/TagWriter.kt` `plan` / `rename` |
| 歌词解析 | `WC/Lyrics/Lyrics.cs` | `AC/lyrics/Lyrics.kt` |
| 歌词动画与排版 | `WC/Lyrics/LyricMotion.cs`、`WA/Controls/LyricsView.cs` | `AC/lyrics/LyricMotion.kt`、`AA/ui/LyricPainter.kt`、`AA/ui/LyricsView.kt`（iOS：`LyricMotion.swift`、`LyricPainter.swift`、`UI/LyricsView.swift`） |
| 歌词打轴、写出、外观 | `WC/Lyrics/LyricEditor.cs`、`LyricWriter.cs`、`LyricLook.cs`、`WA/Dialogs/LyricEditorDialog.cs`、`WA/ViewModels/MainViewModel.Lyrics.cs`、`WA/Views/LyricMenu.cs` | `AC/lyrics/LyricEditor.kt`、`LyricWriter.kt`、`LyricLook.kt`、`AA/ui/UiLyrics.kt`、`AA/skins/LyricPages.kt`（iOS：`LyricEditor.swift`、`LyricWriter.swift`、`Engine/LyricDesk.swift`、`UI/LyricViews.swift`） |
| 歌词分享图 | `WA/Services/LyricCardRenderer.cs`、`WA/Dialogs/LyricCardDialog.cs` | `AA/ui/LyricCard.kt`（iOS：`UI/LyricViews.swift` `LyricCard`） |
| 任务栏 / 状态栏 / 蓝牙歌词、实时活动 | `WA/Views/TaskbarLyrics.cs` | `AA/ui/StatusLyrics.kt`、`AC/lyrics/SessionWords.kt`、`AC/PlaybackService.kt`（iOS：`SessionWords.swift`、`ios/OldPlayerLive`、`ios/Shared`） |
| 唱歌：人声分离 | `WC/Audio/Sing.cs`、`VoiceSeparator.cs`、`VoiceNet.cs`、`WA/Controls/VocalControl.cs` | `AC/audio/Sing.kt`、`shared/sing/voice.h`、`android/core/src/main/cpp/voice.cpp`（iOS：`SongStream.swift`、`CVoice`） |
| 歌词读音行 | `WC/Lyrics/Readings.cs`、`WA/Views/SingButtons.*` | `AC/lyrics/Readings.kt`（iOS：`Readings.swift`）；数据 `shared/readings/`、`native/make-readings.py` |
| 智能过渡 | `WC/Audio/SmartMix.cs`、`MixPlanner.cs`、`VoiceSplit.cs` | `AC/audio/Mix.kt`、`shared/mix/smartmix.h`（iOS：`Mix.swift`、`CVoice/CMix.cpp`） |
| Selfie Sing 与录制 | `WA/Views/SelfieSingWindow.*`、`WA/Services/TakeRecorder.cs`、`WC/Audio/Take.cs`（含 `EchoCanceller`） | `AA/skins/SelfieSing.kt`、`AA/ui/SelfieStage.kt`、`AA/ui/TakeRecorder.kt`、`AC/audio/Take.kt`（含 `EchoCanceller`）（iOS：`UI/SelfieSingView.swift`、`Engine/SelfieStage.swift`、`Engine/TakeRecorder.swift`、`Take.swift`） |
| 压缩包内直接播放（`.zip`/`.tar`/`.tar.gz`/`.tgz`） | `WC/Library/ArchiveAudio.cs`、`LibraryScanner.cs`、`Player.cs` | `AC/library/ArchiveAudio.kt`、`SongFiles.kt`、`LibraryScanner.kt`（iOS：`ArchiveAudio.swift`） |
| VST3 插件（W）/ AUv3 插件（i） | `WC/Audio/Vst3Host.cs`、`WA/Dialogs/Vst3Dialog.cs` | 无（iOS：`AuV3Spec.swift`、`Engine/AuV3Host.swift`、`UI/Stage7Views.swift`） |
| Android 自有 USB 音频驱动（UAC1/UAC2） | 无（Windows 使用 WASAPI 独占/ASIO） | `android/core/src/main/cpp/usb_audio.cpp`、`AC/audio/UsbAudioDriver.kt`、`AA/skins/Stage7Pages.kt` |
| 歌词查找顺序 | `WA/ViewModels/MainViewModel.cs` `OnTrack` | `AA/ui/Ui.kt` `loadLyrics` |
| LRCLIB | `WC/Lyrics/LrcLib.cs` | `AC/lyrics/LrcLib.kt` |
| WebDAV、Subsonic | `WC/Sources/Sources.cs` | `AC/sources/Sources.kt` |
| Jellyfin、Emby、FTP、SFTP | `WC/Sources/ExtraSources.cs` | `AC/sources/ExtraSources.kt`（Android 暂未启用直连 FTP，SFTP 校验 SSH-2.0 握手；iOS 解析器 `ExtraSources.swift`） |
| 网络电台与播客（PLS/M3U/ICY/RSS/Atom） | `WC/Sources/RadioPodcast.cs`、`WA/Dialogs/RadioPodcastDialog.cs` | `AC/sources/RadioPodcast.kt`、`AA/ui/UiStage6.kt`、`AA/skins/Stage6Pages.kt`（iOS：`RadioPodcast.swift`、`Engine/UiStage6.swift`、`UI/Stage6Views.swift`） |
| UPnP MediaServer 浏览 / MediaRenderer 接收端 | `WC/Cast/UpnpServer.cs`、`WA/Dialogs/UpnpBrowseDialog.cs` | `AC/cast/UpnpServer.kt`、`AA/skins/Stage6Pages.kt`（iOS：`UpnpServer.swift`、`UI/Stage6Views.swift`） |
| 局域网网页遥控与可选曲库共享 | `WC/Sources/LanRemote.cs`、`WA/Dialogs/LanRemoteDialog.cs` | `AC/sources/LanRemote.kt`、`AA/skins/Stage6Pages.kt`（iOS：`LanRemote.swift`、`UI/Stage6Views.swift`） |
| ListenBrainz 听歌记录 | `WC/Sources/ListenBrainz.cs`、`WA/Dialogs/SettingsDialog.Connect.cs` | `AC/sources/ListenBrainz.kt`、`AC/Music.kt`、`AA/skins/Stage6Pages.kt`（iOS：`ListenBrainz.swift`、`Engine/UiStage6.swift`、`UI/Stage6Views.swift`） |
| Discord 正在播放状态（本机 IPC） | `WC/Sources/DiscordPresence.cs`、`WA/Dialogs/SettingsDialog.Connect.cs` | 无（仅桌面端） |
| SMB | 无（UNC 路径当普通文件夹） | `AC/sources/SmbSource.kt` |
| 连接信息和密码 | `WC/Sources/Sources.cs` `SourceConfig` | `AC/sources/SourceBook.kt` |
| HTTP 分块和缓存 | `WC/Sources/HttpRangeStream.cs` | `AC/sources/RangeStream.kt` |
| 插件 | `WC/Plugins/` | `AC/plugins/` |
| 插件脚本接口 | `shared/plugin-api.js` | 同左 |
| 检查和下载更新 | `WC/Updates.cs`、`WA/Services/Updater.cs` | `AC/Updates.kt`、`AA/ui/Updater.kt` |
| FFT 和节拍 | `WC/Visuals/AudioAnalyzer.cs` | `AC/visuals/AudioAnalyzer.kt` |
| 可视化预设、炼金术 | `WC/Visuals/VizPreset.cs` | `AC/visuals/VizPreset.kt` |
| 可视化绘制 | `WA/Visuals/VizRenderer.cs`、`WA/Controls/VizView.cs` | `AA/viz/` |
| 设置存储 | `WA/Services/Settings.cs` | `AC/Settings.kt` |
| 设置界面 | `WA/Dialogs/SettingsDialog.*` | `AA/skins/SettingsPages.kt` |
| 插件界面 | `WA/Dialogs/SettingsDialog.Plugins.cs` | `AA/skins/PluginPages.kt` |
| 标签和改名界面 | `WA/Dialogs/TagDialog.*`、`RenameDialog.*` | `AA/skins/EditPages.kt` |
| 歌曲右键/长按菜单 | `WA/Views/SongMenu.cs` | `AA/ui/Ui.kt` `songMenu` / `groupMenu` |
| 界面状态 | `WA/ViewModels/MainViewModel.cs` | `AA/ui/Ui.kt` |
| 内核入口 | `WA/ViewModels/MainViewModel.cs` | `AC/Music.kt` |
| 启动、命令行、换皮肤 | `WA/App.xaml.cs` | `AA/App.kt` |
| 流媒体下载的识别和导入 | `WC/Library/StreamingDownloads.cs`、`WA/Dialogs/StreamingDialog.*` | `AC/library/StreamingDownloads.kt`、`AA/skins/EditPages.kt` `StreamingPage`（iOS：`StreamingDownloads.swift`、`UI/StreamingDownloadsView.swift`） |
| 查询、标题格式化 | `WC/Library/TrackQuery.cs`、`TitleFormat.cs` | `AC/library/TrackQuery.kt`、`TitleFormat.kt` |
| 分组、文件夹树、隐藏和拆分 | `WC/Library/LibraryViews.cs`、`WA/Dialogs/LibraryRulesDialog.cs` | `AC/library/LibraryViews.kt`、`AA/skins/LibraryParts.kt` `RulesPage` |
| 更多视图、筛选、分组、播放列表文件夹、多队列 | `WA/ViewModels/MainViewModel.Library.cs`、`WA/Views/LibraryPane.Songs.cs`、`FilterPane.cs` | `AA/ui/UiLibrary.kt`、`AA/skins/LibraryParts.kt`（iOS：`Engine/LibraryShelf.swift`、`UI/LibraryParts.swift`） |
| 自定义列 | `WA/Controls/SongColumns.cs` | 无（第二行内容） |
| 歌曲信息 | `WC/Library/SongFacts.cs`、`WA/Dialogs/SongInfoDialog.cs` | `AC/library/SongFacts.kt`、`AA/skins/LibraryParts.kt` `InfoPage` |
| 智能播放列表 | `WC/Library/SmartPlaylist.cs` | `AC/library/SmartPlaylist.kt` |
| M3U 导入导出 | `WC/Library/M3u.cs` | `AC/library/M3u.kt` |
| 备份恢复 | `WC/Library/Backup.cs` | `AC/library/Backup.kt` |
| 重复歌曲查找 | `WC/Library/Duplicates.cs` | `AC/library/Duplicates.kt` |
| 在线封面 | `WC/Library/OnlineCovers.cs` | `AC/library/OnlineCovers.kt` |
| 本地错误日志 | `WC/ErrorLog.cs` | `AC/ErrorLog.kt` |
| SMB 浏览 | `WC/Sources/SmbBrowser.cs`、`WA/Dialogs/SmbBrowseDialog.*` | `AC/sources/SmbSource.kt` |
| 全局快捷键 | `WA/Services/GlobalHotkeys.cs` | 无 |
| 桌面小部件 / Auto | 无 | `AA/Widget.kt`、`AC/AutoBrowser.kt` |
| 车载界面（CarPlay / CarLife） | 无（移动车载平台） | `AA/skins/CarMode.kt`、`AC/AutoBrowser.kt`、`AC/PlaybackService.kt`（iOS：`ios/OldPlayerCore/.../CarPlayBrowser.swift`、`ios/OldPlayerApp/CarPlay/CarPlaySceneDelegate.swift`、`ios/OldPlayerApp/UI/CarModeView.swift`） |
| 系统媒体控制 | `WA/Services/SystemControls.cs` | `AC/PlaybackService.kt` |
| 音频焦点、拔耳机 | 无 | `AC/FocusKeeper.kt` |
| 桌面/悬浮歌词 | `WA/Views/DesktopLyrics.cs` | `AA/ui/FloatingLyrics.kt` |
| 仪表、波形进度条、封面取色 | `WC/Visuals/Meters.cs`、`CoverAccent.cs`、`WA/Controls/MeterViews.cs`、`WaveformSeekBar.cs` | `AC/visuals/Meters.kt`、`CoverAccent.kt`、`AA/ui/Meters.kt`（iOS：`Meters.swift`、`CoverAccent.swift`、`UI/MetersView.swift`） |
| WMP 布局编辑、可选外观、菜单/耳机按键、命令面板 | `WC/UiPrefs.cs`、`WA/ViewModels/MainViewModel.UiFeatures.cs`、`WA/Views/SkinOverlays.cs`、`WA/Dialogs/WmpLayoutDialog.cs`、`CommandPaletteDialog.cs`、`SettingsDialog.Appearance.cs` | `AC/UiPrefs.kt`、`AA/ui/UiStage5.kt`、`AA/skins/Stage5Pages.kt`（iOS：`UiPrefs.swift`、`Engine/UiStage5.swift`、`UI/Stage5Views.swift`） |
| 任务栏播放器 | `WA/Views/TaskbarPlayer.cs` | 无 |
| 界面语言 | `WC/Lang.cs`、`WA/Controls/TrExtension.cs` | `AC/Lang.kt` |
| adb 测试入口 | 命令行参数 | `android/app/src/debug/java/com/oldplayer/app/TestReceiver.kt` |
