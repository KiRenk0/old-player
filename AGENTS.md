# Agent 接手文档

先读完这一页（约 5 分钟），再按任务挑一到三张[知识卡片](docs/cards/README.md)。不用通读代码，也不用读完所有文档。

## 这是什么

Old Player：怀旧外观的本地音乐播放器。Windows 版是 C#/.NET 10 + WPF，Android 版是 Kotlin + Compose。两端是**各自手写的平行实现**，只共用 `shared/` 里的着色器、预设、插件接口和测试数据。

```text
shared/     两端共用的数据          windows/   OldPlayer.Core（内核）App（界面）Tests、VizShots
plugins/    插件例子                android/   core（内核 + C++ 解码）、app（界面）
native/     工具链、打包、发布脚本   docs/      wiki、cards、插件手册、路线图
```

## 当前状态（2026-12-27，分支 `main`，版本 `1.16.0`）

- **`v1.16.0` 跨端性能优化（数据库、DSP、FFT、歌词、UI，保持全部功能与 `core.json` 逐比特一致，已升版 `VERSION` / `ios/project.yml` 至 `1.16.0` / `11600`）**：
  - **数据库（Windows / Android / iOS）**：新增 `temp_store=MEMORY`、`cache_size=-16000`、`mmap_size=67108864`（Windows）、`synchronous=NORMAL`（iOS）与 `history_track_time` / `playlist_items_track` / `bookmarks_track` 索引（保持 schema v5）；复用预编译语句（`Upsert`/`Remove`/`SetAlbumGain`/`SetPlaylist`/`AddToPlaylist`/`ImportHistory`），预解析列序号，JOIN 查询 `RecentHistory`，一次读取 `AllPlaylistItemIds()` 消除 N+1，`AvailableYears()` 改用索引跳跃扫描。
  - **音频与可视化（三端）**：`Equalizer` / `ParametricEqualizer` 预压缩激活频段并按 128 帧立体声块外层按频段级联；`Limiter` 与 `LoudnessMeter` 增加立体声寄存器提升快路径（保留精确浮点累加顺序）；`TimeStretcher` 使用 `CollectionsMarshal.SetCount` + `Span.CopyTo` 与立体声 `FindBestOffset`；`PlaybackEngine.FillDevice` 跳过 1.0 增益循环；`AudioAnalyzer` / `VizCore` 预计算位反转表、旋转因子、`freqLift` 与频段映射缓存；`VizRenderer` 预解析 uniform location 字段并跳过无变化音频纹理上传。
  - **歌词与 UI（三端）**：`LyricLine` 缓存 `KaraokeWords` 与字符前缀和，`KaraokeProgress` 改用二分查找；Windows `LyricsView`、`CoverFlow` 与 Android `LyricsView` 在静止/暂停时停止帧循环（0 Hz 空闲）；`CoverFlow` 缓存冻结倒影画刷并复用淘汰列表；`MainViewModel` 按播放状态启停 `_clock`、缓存播放列表、消除 `Matches` 分配、FIFO 淘汰封面缓存、向 `StatsView.Build`/`LocalStats.summarize` 复用预加载曲库；`TitleFormat` 延迟分配 `Run.Kept`。
  - **验证**：Windows Debug 全套 **288/288 通过**（含 `SharedDataTests` 逐比特一致校验），`OldPlayer.App` 编译 **0 警告 0 错误**；Android `:core:testDebugUnitTest` **123 项无失败（1 项跳过）**、`:app:compileDebugKotlin` 成功（待 CI 验证 iOS `swift test` 与打包）。
  - **Release 基准（`PerfBenchmarkTests`）**：`Upsert 5000 tracks` `178.63 ms`、`SetAlbumGain 500` `4.20 ms`、`ImportHistory 10000` `100.42 ms`、`ImportHistory 2000 dup` `10.09 ms`、`RecentHistory(100)` `4.22 ms`、`AvailableYears` `1.32 ms`、`AddToPlaylist(+10 on 1000)` `1.72 ms`、`KaraokeProgress x100k` `23.63 ms`、`Equalizer 10s (9 bands)` `14.67 ms (682x rt)`、`ParametricEq 10s (10 bands)` `17.15 ms (583x rt)`、`Limiter 10s` `2.19 ms (4559x rt)`、`LoudnessMeter 10s` `4.38 ms (2281x rt)`、`AudioAnalyzer 600 frames` `110.65 ms (5423 fps)`。
- **第七阶段（1.19 音频扩展、压缩包直接播放与 Selfie Sing 回声消除）已完成本地实现与验证（`VERSION` / `ios/project.yml` 升至 `1.15.0` / `11500`）**：
  - 共用标准答案 `shared/testdata/stage7.json`（AEC ERLE 向量、归档安全路径、VST3 `moduleinfo.json`、UAC1/UAC2 原始 USB 描述符、AUv3 效果链）。
  - **Selfie Sing 回声消除**：三端新增 `EchoCanceller`（NLMS 自适应 FIR、双讲保护与权重限幅）与 `TakeMixer.EchoCancellation`（单测默认关、录音开关默认开）；iOS 外放同步启用 `AVAudioSession.Mode.voiceChat`。
  - **压缩包内直接播放（`.zip`/`.tar`/`.tar.gz`/`.tgz`）**：三端 `ArchiveUri` / `ArchiveReader`（拦截路径穿越与 `__MACOSX`）；Windows 接入扫描/播放/封面/歌词/拖拽，Android 接入 `SongFiles` / `LibraryScanner`。
  - **1.19 平台扩展**：Windows 新增 `Vst3Host.cs`（扫描 + PE `0x8664` + 安全直通 `Vst3Effect`、`EffectKind.Vst3`、`Vst3Dialog`，本机实测发现 12 个 64 位 VST3 插件）；Android 新增 `usb_audio.cpp`（Linux `usbdevice_fs` 等时 URB JNI）、`UsbAudioDriver.kt`（UAC1/UAC2 描述符解析与位精确 16/24/32-bit 打包）、`OutputMode.UsbDirect` 与 `UsbDacPage`；iOS 新增 `AuV3Spec.swift`、`AuV3Host.swift`、`AuV3PluginsView`。
  - **验证**：Windows **0 警告 0 错误**、单元测试 **287/287 通过**（含 `Stage7Tests` 4 项、`EffectTests` 10 项），目检 `dlg-vst3-zh.png`/`dlg-vst3-en.png`；Android `:core` **123 项无失败（1 项 `SmbTest` 跳过，含 `Stage7Test` 3 项）**、`:app` **36 项无失败（含 `Stage7Shots`）**，CMake 三架构（`arm64-v8a`/`armeabi-v7a`/`x86_64`）编译 `usb_audio.cpp` 并成功产出 `app-debug.apk`，目检 `usb-dac-zh.png`/`usb-dac-en.png`。
  - **待 macOS CI 与真实硬件验证**：iOS 阶段五/六/七的 macOS CI 编译与测试；Android 真实 USB DAC 硬件传输、Selfie Sing 外放回声消除听感、真实压缩包大文件、真实 VST3/AUv3 插件效果。
- **第六阶段（1.18 联网与互联，全部默认关闭）已提交并推送（`24f1aad`）**：
  - 共用标准答案 `shared/testdata/network-connect.json`（PLS/M3U 电台、ICY `StreamTitle`、RSS/Atom 播客、Jellyfin Items、FTP Unix/MLSD、UPnP DIDL-Lite、LAN 配对/共享权限、ListenBrainz 载荷、Discord IPC 帧）。
  - **Windows**：新增 `RadioPodcast.cs`、`ExtraSources.cs`（Jellyfin/Emby/FTP 纯 BCL/SFTP SSH-2.0 校验）、`UpnpServer.cs`（`UpnpMediaServerBrowser` + `UpnpRendererHost`）、`LanRemote.cs`（`LanAuth`/`LanRemoteServer`/`LanLinkClient`）、`ListenBrainz.cs`（DPAPI 加密 + 离线队列）、`DiscordPresence.cs`（本机 named pipe IPC）；UI 新增 `MainViewModel.Connect.cs`、`RadioPodcastDialog.cs`、`UpnpBrowseDialog.cs`、`LanRemoteDialog.cs`、`SettingsDialog.Connect.cs`（设置页 index 12“互联与服务”）、菜单与命令面板入口，扩展命令行控制（`--do=`、`--volume=`、`--speed=`、`--url=`、`--status-file=`、`--dialog=radio|upnp|lan|connect`）。构建 **0 警告 0 错误**，单元测试 **283/283 通过**（含 `NetworkConnectTests` 6 项），5 张对话框截图（`dlg-radio-zh.png`、`dlg-upnp-zh.png`、`dlg-lan-zh.png`、`dlg-connect-zh.png`、`dlg-connect-en.png`）目检通过（并补齐电台输入框标签）。
  - **Android**：新增 `RadioPodcast.kt`、`ExtraSources.kt`（Jellyfin/Emby/SFTP 握手校验/解析器；直连 FTP 提示改用其他源）、`UpnpServer.kt`、`LanRemote.kt`、`ListenBrainz.kt`（含 `flushQueue`），`Music.kt` 接入 `AndroidKeyStore` 加密存储 ListenBrainz Token，`SourceBook.kt` 接入新类型；UI 新增 `UiStage6.kt`、`Stage6Pages.kt`、`Stage6Shots.kt`，接入 `Ui.kt`、`Pages.kt`、`SettingsPages.kt`。`:core` **120 项无失败（1 项 `SmbTest` 跳过，含 `NetworkConnectTest` 4 项）**、`:app` **35 项无失败（含 `Stage6Shots`）**，`:app:assembleDebug` 成功；5 张截图（`radio-zh.png`、`upnp-zh.png`、`lan-zh.png`、`listenbrainz-zh.png`、`listenbrainz-en.png`）目检通过。
  - **iOS**：新增 `RadioPodcast.swift`、`ExtraSources.swift`、`UpnpServer.swift`、`LanRemote.swift`、`ListenBrainz.swift`、`NetworkConnectTests.swift`、`UiStage6.swift`（ListenBrainz Token 存 `KeychainStore`）、`Stage6Views.swift`，接入 `AppSettings.swift`、`PlayerStore.swift`（含 `playStreamUrl`）、`SettingsSheet.swift`。**未在本地编译**，待 macOS CI 验证。
  - **待真机/硬件/真实服务验证**：iOS 阶段五与阶段六的 macOS CI 编译与测试；真实 UPnP/DLNA/Chromecast 媒体服务器与接收端、局域网双机遥控/共享、ListenBrainz 真实账号、Discord 客户端 IPC、真实 Jellyfin/Emby/FTP/SFTP 服务器与电台/播客流。
- **第五阶段（1.17 界面功能）已提交并推送（`d59d8e3`）**：
  - 共用标准答案 `shared/testdata/ui-features.json`（波形峰值、VU/Peak、封面取色、WMP 布局、歌曲菜单、耳机多击/长按、命令搜索），三端内核平行实现（`Meters`、`CoverAccent`、`UiPrefs`）并扩展可选 `BackupSettings` 字段。
  - **Windows**：新增 `MainViewModel.UiFeatures.cs`、`WaveformSeekBar.cs`、`MeterViews.cs`（跟随 `Bar.Back`/`Chrome.Dim`）、`WmpLayoutDialog.cs`、`CommandPaletteDialog.cs`（`Ctrl+Shift+P`）、`TaskbarPlayer.cs`（与任务栏歌词自动错开）、`SettingsDialog.Appearance.cs` 与 `SkinOverlays.cs`（默认全关时不改视觉树）；补全 `ApplyAppearance` 深色模式全部浅色皮肤资源键。`OldPlayer.App` 编译 0 警告 0 错误，全套测试 **277/277 通过**（含 `UiFeaturesTests` 8 项），8 张实拍截图目检通过。
  - **Android**：新增 `UiStage5.kt`（真实 `Decoder` 波形峰值）、`Meters.kt`、`Stage5Pages.kt`（外观/WMP 布局/歌曲菜单管理/耳机按键/沉浸播放）及 `PlaybackService.kt` 耳机多击/长按处理（`AudioManager.adjustStreamVolume`）；`:core` **116 项无失败（1 项 `SmbTest` 跳过，含 `UiFeaturesTest` 8 项）**、`:app` **34 项无失败（含 `Stage5Shots` 2 项）**，重编 `app-debug.apk` 成功；9 张手机/平板中英文截图目检，修正 `WmpLayoutPage` 中“上移/下移”横向溢出并复验。
  - **iOS**：新增 `Meters.swift`、`CoverAccent.swift`、`UiPrefs.swift`、`UiFeaturesTests.swift`、`UiStage5.swift`、`MetersView.swift`（真实 `audioTap.read`）、`Stage5Views.swift`（含 `CommandPaletteView`），接入 `PlayerStore.swift`、`AppSettings.swift`、`SettingsSheet.swift`、`OldPlayerApp.swift`、`WmpSkin.swift`。待推送 GitHub Actions macOS CI 编译与测试。
  - **待真机验证**：Android 线控/蓝牙耳机自定义按键、多显示器任务栏播放器、长曲目波形解码耗时与 iOS 端运行效果。
- **`main`（1.13.0，`f3aaf31`）已并入 `library-query`（`65246f0`）**，`main` 本身没有改动。下面的“1.13、1.14、1.15、1.16”是本分支四个阶段的计划编号，不是已发布的版本；分支内容还没有发布。
  - 歌词只留一行读音和一组开关：文件自带的音译优先，没有时在本机生成。见 [lyrics](docs/cards/lyrics.md)。
  - 智能过渡与本分支的变调、片段循环、续播、淡入淡出、SoX 重采样一起工作的规则见 [playback](docs/cards/playback.md)。
  - `c719f99` 补齐三端备份兼容：旧测试版 `lyricRoman`/`lyricTranslation` 可正常回退读取，与主线 `showReading`/`showTranslation` 同时存在时优先主线字段。
  - 合并及兼容修复后的验证：
    - Windows：隔离 `VoiceTests`/`MixTests` 共用的 `VoiceNet.Open` 静态加载器并 `try/finally` 恢复后，全套 **269/269 通过**，定向复跑 `VoiceTests`+`MixTests` 17 项全部通过（待提交）。
    - Android（`c719f99` 单 worker）：`:core` **108 项无失败（1 项 `SmbTest` 跳过）**（含 `lyricSwitchesAcceptOldNamesButPreferCurrentValues`）、`:app` **32 项全部通过**，`app-debug.apk` 重编成功（`101,893,062` 字节）。看过安卓歌词、播放页和 8 套皮肤车载界面截图。
    - iOS：run `52089432197`（`c719f99`）的 `media` + `ios` 全部通过，`swift test` **94 项无失败（1 项跳过）**（含 `testLyricSwitchesAcceptOldNamesButPreferCurrentValues`），arm64 无签名 IPA 编译成功（`29,536,012` 字节）。run `52082195534`（`65246f0`）模拟器截图（61 张 + `take.mp4`，无错误日志）已目检文件工具、歌词/读音/翻译、播放设置、打轴、分享图、Selfie Sing 及 8 套皮肤车载界面。
    - 双端安装包校验（`packages.py`）：iOS IPA 与 Android APK 校验和、版本（`1.13.0`/`11300`）、arm64 架构 / 3 种 ABI（24 个原生库）及内置 `voice.bin`、`readings.dat`、`licences.txt` 均与源码逐字节一致。
- **第四阶段文件工具已接入三端**。使用方法和系统限制见[文件工具](docs/wiki/file-tools.md)。Windows 自带 FFmpeg，Android 三种 ABI 已重编。移动端使用 `shared/media/`，iOS 通过 `CMedia`、`MediaFile` 和 `OPMedia.xcframework` 接入 FFmpeg 与 TagLib。
- Windows 全套 248 项通过，Android 内核 103 项通过、1 项跳过，界面 29 项通过。已检查 Windows 八套皮肤中英文截图、Android 手机和平板工具页。iOS 运行 `52074903040`（提交 `b351672`）全部成功：`swift test` 89 项无失败、1 项跳过，无签名 IPA 含 arm64 的 `OPMedia.framework`，模拟器里看过七个文件工具页和设置页（只看了英文，没有实际点按执行转换、写标签或移动）。
- GitHub 的 Apple Silicon Mac 经常排不到，约 15 分钟后任务会被取消，重跑即可。`media` 任务放在 Intel 上；只有模拟器截图 `look` 需要 Apple Silicon。
- 真机待测项包括 CD 光驱、回收站、跨物理磁盘操作、文档提供程序中断恢复、iOS 目录权限、真实 AcoustID 密钥和 ABX 听感。MusicBrainz 返回过服务器繁忙，暂无完整联网匹配验证。
- **1.15“歌词”已写完，同在分支 `library-query`**，这是补齐功能的第三阶段：
  - 内核：音译行、`LyricWriter`（写出 LRC）、`LyricEditor`（打轴），标准答案 `shared/testdata/lyric-edit.json`；数据库 v5 的 `own_lyrics` 存自己编辑的歌词，优先显示，随备份和 WebDAV 同步。说明见 [lyrics](docs/cards/lyrics.md)。
  - 界面：三端都有打轴编辑、歌词外观、分享图。入口是歌词上的右键（Windows）或长按（手机）、主菜单、设置。Windows 任务栏歌词，Android 状态栏歌词，手机把歌词发给通知、锁屏和蓝牙，iOS 实时活动（扩展 `ios/OldPlayerLive`）。默认都不开。
  - iOS 模拟器流程（`gh workflow run ios.yml -f look=true`）现在会给打轴、分享图、歌词外观、设置、音效、播放、书签和曲库显示页拍照。
  - 测试：Windows 213/213；Android `:core` 92 项（`SmbTest` 跳过）、`:app` 27 项；iOS `swift test` 76 项（1 项跳过），编译成功，全部没有失败。Windows 上实际运行过打轴、保存和任务栏歌词；iOS 新界面看过模拟器截图。
  - **没有验证**：真实手机上的状态栏歌词位置、蓝牙和车机显示、iOS 实时活动（侧载签名后扩展能否工作）、Windows 任务栏歌词在多显示器和其他任务栏工具下的表现。
- **1.14“音效与播放控制”已写完，同在分支 `library-query`**，这是补齐功能的第二阶段，接在 1.13 后面，已包含 1.12.0：
  - 内核：可排序的音效链（`Effects`）、音效预设（`SoundPreset`，可指定给输出设备）、音高、跳过静音、淡入淡出、专辑内不淡化、片段循环、续播、播放跟随光标、自动响度平衡、信号路径。Windows 另有 SoX 重采样、抖动和 PCM 转 DSD64。说明见 [playback](docs/cards/playback.md)。
  - 界面：Windows 设置窗口新增“音效”和“播放”两页，主菜单有音高、片段循环、书签（快捷键 `[`、`]`、`\`、`Ctrl+B`）；Android 是 `SoundPages.kt`，iOS 是 `SoundViews.swift`，入口在设置、歌曲菜单和“更多”里。Windows 对话框的勾选框改用皮肤配色，深色皮肤里原来看不见勾。
  - 测试：Windows 209/209；Android `:core` 89 项（`SmbTest` 跳过）、`:app` 26 项，全部通过；iOS 在 GitHub Actions 上编译成功，`swift test` 72 项通过、1 项跳过（提交 `e2251b7`）。Windows 真实运行过循环、书签和信号路径。
  - **没有验证**：Android 的新界面没有在真机上看过，iOS 只看过模拟器；换设备自动换预设只用测试模拟过；DoP、抖动没有接真实解码器；没有听感评价。
  - `VoiceTests` 是实时分离，机器很忙时会因为跟不上而失败，单独重跑即可。
- **1.13“查询和曲库”已写完，在分支 `library-query`，还没有合并到 `main`**（工作树 `F:/old-player-library`，基于 `9fa7304`，即 1.11.0）。这是补齐 ECHO、Salt Player、foobar 2000 功能的第一阶段，七个阶段的清单见[路线图](docs/roadmap.md)：
  - 三端内核：`TitleFormat`、`TrackQuery`、`LibraryViews`、`LibraryRules`、`TagSet`，数据库 v4，备份和 WebDAV 同步。标准答案在 `shared/testdata/query.json`、`views.json`。写法说明见 [search.md](docs/search.md)。
  - 三端界面：文件夹等五种新视图、筛选、分组、播放列表文件夹和标签页、多队列、歌曲信息、“曲库显示”规则。Windows 另有自定义列和勾选框，手机上改为“第二行内容”。入口都放在现有菜单里。
  - 测试（合并 1.11.0 之后）：Windows 178/178；Android `:core` 72 项（`SmbTest` 跳过）、`:app` 22 项，全部通过。Android 默认界面与 1.10.0 逐像素比较，只多了新入口。
  - iOS：GitHub Actions 编译成功，`swift test` 46 项通过（提交 `e6b8cdd`）。**界面没有看过**，没有在模拟器或真实手机上运行过。Android 也没有在真实手机上看过。
  - **合并时注意**：主文件夹 `F:\old player` 里有别人未提交的车载界面改动，与这个分支都改了 `Ui.kt`、`SettingsPages.kt`、`Music.kt`、`PlaybackService.kt`、`PlayerStore.swift`、`AppSettings.swift`、`AudioEngineController.swift`、`SettingsSheet.swift`、`OldPlayerApp.swift`、本文件、`map.md` 和 `roadmap.md`。主文件夹里还有 27 个本阶段文件的旧副本，以工作树的版本为准。
- **`v1.11.0` 导入流媒体下载（Windows / Android / iOS）**：新增三端 `StreamingDownloads`（共用答案 `shared/testdata/streaming.json`）。Windows `StreamingDialog` 自动查找下载文件夹；Android `StreamingPage` 在常见位置打开文件夹选择器；iOS `StreamingDownloadsView` 从“文件”导入。加密格式只识别、计数、说明原因，不解密。同时修复 Windows 把整个盘符加入曲库、拔掉硬盘后歌曲被移除的问题。自动测试：Windows 170 项通过，Android `:core` 61 项（`SmbTest` 跳过）、`:app` 18 项通过。**没有验证**：真实手机上的下载位置和选择器、iOS 真机。
- 已添加项目许可证 [LICENSE](LICENSE)：**MIT + NO CLAUDE License (MITNC-1.0)**（`LicenseRef-MITNC-1.0`，保留源码、排除 Anthropic / Claude 及其关联方）。
- 已完成路线图中除真机/硬件/真实账号验证外的全部项目：示例插件打包、“第一步”（17 项）、“第二步”（11 项）、“第三步”（6 项）、“插件接口以后要加的”（7 项，保持 `api: 1` 只增不改）、英文 README、GitHub Actions CI、多时间范围本地听歌统计增强与 **Last.fm 听歌记录及统计**（默认关闭，离线队列补发，凭据加密保存）。
- Windows 与 Android 双端已完成：`wmp9` 经典银皮肤、可视化高清/低清画质切换与暂停冻结、Cover Flow 原生 3D 双面专辑翻转。自动测试：Windows 158 项全部通过（含本次 `SharedDataTests` 1/1 复验），Android `:core` 51 项通过、`:app` 11 项通过。
- **iOS 客户端升级至 `v1.9`（阶段二 + 阶段三全功能对齐，`ios/`）**：
  - `OldPlayerCore` 新增并覆盖 XCTest（`SharedDataTests`、`LibraryAndVizTests`、`Phase2Tests`、`Phase3Tests`）：`ErrorLog`、`SmartPlaylist`、`M3u`、`Duplicates`、`Backup`、`YearReport`、`ParametricEq`、`WebDavSync`、`NetworkSources`（WebDAV/Subsonic）、`LastFm`、`ZipReader`、`PluginHost`（JavaScriptCore `api: 1`）、`OnlineCovers`（MusicBrainz + Cover Art Archive，默认关闭）、`PluginCatalog`、`Updates`、`LocalStats`、`DlnaCaster`（SSDP/XML/SOAP/Range），`SkinId` 扩展至全部 **8 套**皮肤（`iphone`/`ipod`/`wmp9`/`wmp10`/`wmp11`/`wmp12`/`winamp`/`zune`），`LibraryDb` 新增 `setAlbumGain`。
  - `OldPlayerApp` 新增/升级：双卡座 `AVAudioEngine`（Crossfade 交叉淡入淡出 + ReplayGain 前级增益 + 16 段 AutoEq 参数均衡器）、EBU R128 曲库响度扫描、`CastMediaServer`（`Network.framework` `NWListener`）与 `CastSheetView`（`AirPlayRoutePicker` + DLNA）、`KeychainStore`、`RemoteAudioCache`、`PluginManager` + 官方插件目录浏览、`YearReportView`、`ToolsSheets`、`BatchSelectionBar`（iPhone 与 WMP 皮肤多选）、`IndexStrip`（A–Z 索引条）、`TrackInfoSheet`（歌曲技术信息页）以及增强多时间范围本地统计与 GitHub 更新检查。
  - `ios/project.yml`（`MARKETING_VERSION: "1.9"`，`CURRENT_PROJECT_VERSION: "10901"`）与 `Info.plist` 已加入 `plugin-api.js`、`JavaScriptCore.framework`、`Security.framework`、`Network.framework`、本地网络与 `NSAppleMusicUsageDescription` 权限声明。
- **iOS 系统媒体库同步、原版 iPod 皮肤、转盘手感修复与图标修复（待推送 CI 与发布 `v1.9`）**：新增 `MediaLibraryUri`（`media://item/<persistentID>`）、`MediaLibrarySync`（默认关闭、支持同步播放列表、iCloud 云端曲目默认关闭）、`MediaLibraryAudioCache`（512 MB LRU `.caf` 解码缓存），`AudioEngineController` 支持非 DRM 曲目走 `AVAudioEngine`（全音效/可视化）及受保护 Apple Music 曲目回退 `MPMusicPlayerController.applicationMusicPlayer`；`LibraryScanner` 仅清理 `file://` 失效记录；升级 `IpodSkin.swift` 至 6/7 代拉丝铝 iPod Classic 并改用 `WheelTouchView`（原生 UIKit 触摸、±28° 严格按键扇区与内环缓冲、零死区滚动、速度加速与惯性滑行）；补齐 `AppIcon-1024.png`（不透明 RGB 1024×1024 → `Assets.car`）并在 `.github/workflows/ios.yml` 强制校验 `Assets.car` 与 `CFBundleIcons`。
- **iPhone 12（iOS 27.4 / `24D5036h`）真机实测（`v1.8`）**：
  - 通过 `pymobiledevice3 11.84.0` 实测已侧载的 `Old Player 1.8`（`com.oldplayer.ios.292CM62BUL`）：开发者模式 `true`、**0 份 OldPlayer 崩溃日志**、`library.db` v3 WAL（5 张表）正常初始化、DVT 无根隧道成功冷启动（`pid 57320`）并截取实时屏幕画面（`ipod` 皮肤显示正常），已向 `/Documents/OldPlayerTestSamples/` 推送 9 个音频样本与 `s.lrc`、`gap.cue`。
- **iOS `v1.9.1` 体验修复与转盘震动强度（待 CI 验证与发布）**：
  - **修复切换皮肤不立即响应**：`PlayerStore` 同步转发 `settings.objectWillChange` 与 `pluginManager.objectWillChange`；`OldPlayerApp` 抽离 `RootSkinHost` 同时观察 `store`/`settings`，`skinView` 绑定 `.id("\(settings.skin.rawValue)-\(settings.isEnglish)")`（仅作用于皮肤视图，不影响外部弹窗）。
  - **重做 Cover Flow 3D 连续动效**：`CoverFlowView` 新增 `CoverFlowPhysics`（弱引用 `DisplayLinkProxy` 驱动 60–120 Hz `CADisplayLink`）与统一连续槽位（消除 `center`/`side` 拆分重建、C¹ 连续水平间距、Smoothstep `0° ↔ ∓68°` 旋转、一致变换顺序、浮点 `zIndex`、边缘渐隐、橡皮筋回弹与临界阻尼弹簧）；`TrackArtworkView` 新增 `resolvedImage` 消除缓存封面首帧闪烁；`IpodSkin` 移除转盘外层多余 `withAnimation`。
  - **新增可调节转盘震动强度**：`AppSettings.wheelHapticIntensity`（`0.0...1.0`，默认 `0.65`）与 `BackupSettings` 可选字段同步；`IpodSkin` 新增 `WheelHaptics`（`.light`/`.rigid`/`.medium` 连续强度映射）并在内置设置菜单提供 25/50/75/100% 档位切换，`SettingsSheet` 提供 5%–100% 实时预览滑块；`Phase2Tests` 新增备份往返断言。
  - **三端新增自动检查更新并弹窗提示（默认关闭）**：Windows / Android / iOS 设置页新增“启动时自动检查更新”开关（遵循默认不联网规则，开启后启动延迟查询 `api.github.com` 最新版本且不发送个人/曲库信息）；发现新版本时弹窗提供下载/更新、查看更新内容、忽略此版本与稍后提醒。
- **新增 CarPlay（iOS）与 CarLife / 车载大屏界面（Android + iOS，仅移动端）**：
  - **iOS**：新增 `CarPlayBrowser`（含 `Phase3Tests.testCarPlayBrowserTreeSearchAndQueue` 单测）、`CarPlaySceneDelegate`（原生 `CPTabBarTemplate` 4 标签 + `CPNowPlayingTemplate` 喜欢/随机/循环与队列联动 + 异步缩略图）、`CarModeView`（高对比度应用内驾驶界面）、`OldPlayer.carplay.entitlements`，并在 `PlayerStore.shared` / `AudioEngineController` / `Info.plist` / `project.yml` / `.github/workflows/ios.yml` 完成接入与校验（`swift test` / `xcodebuild` 待 macOS CI 验证）。
  - **Android**：增强 `AutoBrowser`（`NodeKind`、`coverTrack`、`SONGS_ID`/`GENRES_ID`/`CAR_RECENT_ID`/`SUGGESTED_ID` 与语音搜索 `resolveSearchQueue`）和 `PlaybackService`（封面缩略图 `LruCache`、`CONTENT_STYLE`、语音搜索 `onAddMediaItems` 及喜欢/随机/循环自定义按钮）；`AndroidManifest.xml` 增加 `resizeableActivity`、`android.car.app.car_compatibility` 与 `com.baidu.carlife.media_support`；新增 `CarMode.kt` 大按钮车载大屏界面、`Settings.autoCarMode`（连接 `UI_MODE_TYPE_CAR` 自动切换）、`SettingsPages.kt` 与 `Ui.skinMenu` 入口；扩展 `AndroidAutoAndWidgetTest` 并新增 `CarLifeShots` / `CarLifePortraitShot`（均通过并目检截图）。
- **`v1.12.0`：重做歌词、唱歌和 Selfie Sing（三端）**，取代 1.10.0 的歌词样式、滤镜和 `VocalRemover`（都已删除）：
  - 唱歌是真正的人声分离：Spleeter 2-stem 网络随应用离线自带，见 [playback](docs/cards/playback.md)。iOS 播放引擎改为与另外两端同构的 `SongStream`。
  - 歌词动画 `LyricMotion` / `LyricFlow` 三端一致，用 `core.json` 的 `motion` 核对；Selfie Sing 能录 MP4，见 [lyrics](docs/cards/lyrics.md)。
  - Apple 的模型不公开，听感不能保证与 Apple Music 一样。
- **`v1.13.0`：读音行、智能过渡、车载界面（Windows / Android / iOS，车载只有手机端）**：
  - 歌词读音行在本机实时生成，读音行和翻译行各有开关，见 [lyrics](docs/cards/lyrics.md)。
  - 智能过渡（默认关）按节拍、和声和人声接歌，见 [playback](docs/cards/playback.md)。“比 Apple Music 更自然”只有客观测量，没有人耳对比。
  - 车载界面重新设计：8 套皮肤共用一个无边框布局，见 [ui-android](docs/cards/ui-android.md)。上面 CarPlay / CarLife 一段里的旧布局和旧入口已不成立。
- **仍需人工验证**：智能过渡的听感和手机上的耗电；在手机屏幕上点测音频出声、锁屏后台、Metal 可视化帧率、Cover Flow 手感、切换皮肤与转盘震动强度、AirPlay 2/DLNA 真实设备、Last.fm/ListenBrainz 真实账号与插件；真机实测 **Selfie Sing 的真实摄像头、麦克风录音与回声，人声分离在手机上的速度、耗电和听感**；真车 CarPlay（需 `com.apple.developer.carplay-audio` 签名证书）与真实百度 CarLife / Android Auto 车机；ASIO、USB 比特完美、DoP；Android 真机蓝牙/耗电/小部件/画中画/Android Auto。

## 接下来做什么

1. 待后续有 macOS CI 额度时触发 `.github/workflows/ios.yml` 编译验证 iOS 阶段五、六、七并补齐 `.ipa`。
2. 把 `library-query` 合并到 `main` 需用户明确指示。
3. 真实硬件 / 真实账号 / 真机点测（详见 `docs/roadmap.md`）：Android 自有 USB DAC 驱动、ASIO / USB 比特完美 / DoP、Selfie Sing 外放回声消除听感、真实 UPnP/DLNA/Chromecast/LAN/Jellyfin/FTP/SFTP/ListenBrainz/Last.fm/Discord、各流媒体下载目录与真车 CarPlay/CarLife。

环境相关待处理：部分测试样本在仓库里没有来源，全新的环境跑不过全部 Windows 测试，见[坑和已知问题](docs/cards/pitfalls.md)。

## 必须遵守

**对用户和环境**

1. 没有用户明确要求，不提交、不推送、不运行 `native/release.sh`。
2. `F:\oldplayer-tools\signing` 里的密钥不提交、不外传、不重新生成。
3. `F:\android\sdk` 和 `F:\android\gradle` 与其他项目共用，只读。
4. 只结束自己启动的进程。不用 `adb kill-server`、`gradle --stop`，不按名字结束进程。
5. 在用户的真实手机上安装之前，先告诉用户。

**对代码**

6. 改内核行为时两端一起改，见 [parity](docs/cards/parity.md)。只改一端时，明确告诉用户，并写进路线图。
7. 界面文字同时写中文和英文：`Tr("中文", "English")` 或 `t("中文", "English")`。
8. 不能损坏用户的音乐文件：写标签的“副本 → 验证 → 替换”顺序不能省。
9. 默认不联网。新的联网功能要由用户开启，并说明发送什么。
10. 插件接口 `api: 1` 只增加，不修改，不删除。
11. 皮肤图形全部用代码绘制，不使用微软或苹果的素材。

## 常用命令

在 Git Bash 里运行，每个新终端先 `source env.sh`：

```bash
cd "/f/old player" && source env.sh
dotnet test windows/OldPlayer.Tests -m:1 -nodeReuse:false
cd android && gradle --no-daemon --max-workers=2 -Pkotlin.compiler.execution.strategy=in-process :core:testDebugUnitTest
```

构建、截图、设备调试见 [commands](docs/cards/commands.md)。

## 按任务找卡片

| 任务 | 卡片 |
|---|---|
| 找代码在哪里 | [map](docs/cards/map.md) |
| 写代码之前 | [conventions](docs/cards/conventions.md)、[parity](docs/cards/parity.md) |
| 播放、队列、声音输出 | [playback](docs/cards/playback.md) |
| 数据库、扫描、标签 | [library](docs/cards/library.md) |
| 网络曲库、缓存 | [network](docs/cards/network.md) |
| 歌词 | [lyrics](docs/cards/lyrics.md) |
| 可视化、着色器 | [visuals](docs/cards/visuals.md) |
| 界面 | [ui-windows](docs/cards/ui-windows.md)、[ui-android](docs/cards/ui-android.md) |
| 插件 | [plugins](docs/cards/plugins.md)、[插件手册](docs/plugins.md) |
| 打包、发布 | [release](docs/cards/release.md) |

想知道某个设计的原因，看 [wiki](docs/wiki/README.md)。

## 完成一项工作之前

- [ ] 相关测试真的运行过，并看到了结果。没有运行就如实说明。
- [ ] 界面改动看过截图：涉及的皮肤、中英文、Android 的手机和平板。
- [ ] 两端都改了，或者说明了为什么只改一端。
- [ ] 路线图里完成的项目打了勾。
- [ ] 卡片和 wiki 里不再成立的内容已经更新。

## 交接时更新这一页

只改“当前状态”和“接下来做什么”：换成新的日期、提交和测试结果，写清做到一半的工作停在哪里、改了哪些文件、下一步是什么。长期有效的知识写进卡片，不要堆在这里。
