---
id: ios
title: iOS 客户端（v1.9 全功能对齐 + 真机验证）
when: 修改 ios/ 目录、Metal 可视化或 GitHub Actions iOS 打包流程时
files: [ios/project.yml, ios/OldPlayerCore, ios/OldPlayerApp, .github/workflows/ios.yml]
verified: pending-v1.9-ci
---

## 结构

```text
ios/
├── project.yml                  # XcodeGen 工程描述（iOS 17.0+，兼容 iOS 27.4 / iPhone 12 arm64e）
├── OldPlayerCore/               # SwiftPM 内核包（无 UIKit 依赖，需要先生成 OPMedia）
│   ├── Sources/OldPlayerCore/
│   │   ├── Lang.swift           # Tr("中文", "English") 双语助手
│   │   ├── Models.swift         # Track（30 字段对齐 v3）、Playlist、EqPreset、全部 8 套 SkinId
│   │   ├── TextFile.swift       # BOM / UTF-8 / Shift-JIS / GB18030 / Big5 / Latin-1 解码
│   │   ├── CueSheet.swift       # CUE 分轨解析（75 fps）
│   │   ├── Lyrics.swift         # LRC / 逐字增强 LRC / SPL / SRT / TTML 解析
│   │   ├── LyricMotion.swift、LyricPainter.swift # 歌词动画与绘制（屏幕和录制共用）
│   │   ├── SongStream.swift、Take.swift # 环形缓冲播放引擎 + 人声分离；录制混音（C++ 网络在 CVoice）
│   │   ├── Dsp.swift            # 10 段 EQ、Limiter、ReplayGain、AudioTap
│   │   ├── Loudness.swift       # EBU R128 / ITU-R BS.1770-4 响度测量
│   │   ├── LibraryDb.swift      # SQLite3 C API（v4 表结构 + v1→v4 迁移 + setAlbumGain）
│   │   ├── TitleFormat.swift、TrackQuery.swift、TagSet.swift、ExtraTags.swift  # 标题格式化、查询、自定义标签
│   │   ├── LibraryViews.swift、LibraryList.swift  # 分组、文件夹树、隐藏规则；筛选与分组的列表逻辑
│   │   ├── VizCore.swift        # 2048 点 FFT AudioAnalyzer、VizBook、AlchemyDirector、VizQuality
│   │   ├── PlaybackQueue.swift  # 队列、随机、循环、睡眠“播完这首停止”、位置恢复
│   │   ├── ErrorLog.swift       # 本地错误日志（256 KB 轮转）
│   │   ├── SmartPlaylist.swift  # 智能播放列表规则引擎与预设
│   │   ├── M3u.swift            # M3U / M3U8 导入导出与路径/时长匹配
│   │   ├── Duplicates.swift     # 重复歌曲查找与音质评分
│   │   ├── Backup.swift         # oldplayer-backup v1 JSON 导出/解析/恢复
│   │   ├── YearReport.swift     # 听歌年报统计聚合
│   │   ├── ParametricEq.swift   # AutoEq ParametricEQ.txt 解析
│   │   ├── WebDavSync.swift     # oldplayer-sync v1 跨设备合并同步
│   │   ├── NetworkSources.swift # WebDAV（PROPFIND）与 Subsonic / Navidrome 客户端
│   │   ├── LastFm.swift         # Last.fm API 2.0 客户端与离线补发队列（默认关闭）
│   │   ├── ZipReader.swift      # 纯 Swift ZIP 解压（STORED / DEFLATE，防目录穿越）
│   │   ├── PluginHost.swift     # JavaScriptCore 插件沙盒（api: 1，白名单与权限检查）
│   │   ├── OnlineCovers.swift   # MusicBrainz + Cover Art Archive 在线封面（默认关闭，7 天 .miss 缓存）
│   │   ├── PluginCatalog.swift  # 官方 plugins/catalog.json 浏览与 HTTPS 安装/更新
│   │   ├── Updates.swift        # GitHub Release 按需检查更新（SHA-256 校验）
│   │   ├── LocalStats.swift     # 多时间范围本地听歌统计快照（活跃天数/曲目/艺术家/流派）
│   │   ├── DlnaCaster.swift     # DLNA SSDP 发现、XML 解析、SOAP 控制与 HTTP Range/MIME
│   │   └── MediaLibraryUri.swift # iOS 系统媒体库 URI（media://item/<persistentID>）解析与校验
│   └── Tests/OldPlayerCoreTests/
│       ├── SharedDataTests.swift      # 对齐 shared/testdata/core.json（歌词/CUE/编码/DSP）
│       ├── LibraryAndVizTests.swift   # DB v1 迁移、Upsert 不变式、预设与队列测试
│       ├── Phase2Tests.swift          # 智能列表/M3U/查重/备份/年报/同步/Last.fm/AutoEq/ZIP/JS 插件
│       ├── QueryTests.swift、ViewsTests.swift、LibraryListTests.swift  # 对齐 query.json、views.json；筛选、分组、CarPlay 规则
│       └── Phase3Tests.swift          # 8 套皮肤/专辑增益/在线封面/插件目录/更新/本地统计/DLNA/媒体库 URI
└── OldPlayerApp/
    ├── OldPlayerApp.swift       # @main 入口、6 个独立 fileImporter、TrackInfoSheet、onOpenURL、Toast
    ├── Info.plist               # 后台音频、文件共享、打开音频文档、本地网络与 Bonjour、媒体库权限
    ├── Assets.xcassets/         # AppIcon.appiconset（1024×1024 不透明 RGB AppIcon-1024.png → Assets.car）
    ├── Engine/                  # AudioEngineController（SongStream + 系统音乐引擎回退）、SelfieStage、TakeRecorder、MediaLibrarySync（含 512 MB PCM .caf 缓存）、CastMediaServer、KeychainStore、RemoteAudioCache、PluginManager、扫描器、设置
    ├── Visuals/                 # Metal 着色器（OldPlayerViz.metal）+ MTKView 渲染器
    ├── Engine/LibraryShelf.swift、UI/LibraryParts.swift  # 更多视图、筛选、分组、播放列表文件夹、多队列（1.13，已编译，界面尚未在真机上看过）
    ├── Engine/LyricDesk.swift、UI/LyricViews.swift  # 歌词外观、打轴、分享图、锁屏和蓝牙歌词
    ├── ../OldPlayerLive、../Shared  # 实时活动的扩展（WidgetKit），与应用共用 LyricActivity
    ├── UI/                      # SharedUI（AirPlayRoutePicker/TrackInfoSheet/IndexStrip/BatchSelectionBar）、CoverFlowView、SettingsSheet、YearReportView、ToolsSheets（含 CastSheetView 与官方插件目录）
    └── Skins/                   # IphoneSkin（多选 + A-Z 索引条）、IpodSkin（6/7 代拉丝铝原版风格 + UIKit 原生低延迟转盘防误触/惯性滚动/真实电量/菱形拖进度）、WmpSkin（WMP 9/10/11/12、Winamp、Zune + 插件配色）
```

## 关键设计

- **零重复共享数据**：`ios/project.yml` 直接引用 `../shared/viz-presets.json`、`../shared/eq-presets.json` 和 `../shared/plugin-api.js`（均置于 `sources` 并设 `buildPhase: resources`），并链接 `JavaScriptCore.framework`、`Security.framework`、`Network.framework`。
- **凭据安全与默认离线**：WebDAV / Subsonic / WebDAV 同步密码、Last.fm `apiSecret` & `sessionKey` 以及插件 `kind: "secret"` 设置均存入 iOS **Keychain**（`KeychainStore`）；在线歌词、在线封面、Last.fm、插件目录、检查更新均默认关闭或仅在用户点击时发起请求。
- **播放引擎**：`SongStream`（解码线程 → 5 秒环形缓冲，与另外两端同构，含无缝、淡化、人声分离和音效链）→ `AVAudioSourceNode` → `timePitch`（变速、变调）→ `mainMixerNode`（`AudioTap`）。两个均衡器现在是音效链里的节点，系统的 EQ 单元已经去掉。`SoundBook` 管预设、设备、片段循环、续播和书签；受保护的 Apple Music 歌曲由系统播放，不经过这些。
- **系统媒体库同步与双引擎播放（`MediaLibrarySync`）**：默认关闭，用户开启并授权 `NSAppleMusicUsageDescription` 后，将 iPhone「音乐」/ Finder / 爱思助手同步歌曲与播放列表以 `media://item/<persistentID>` 写入 `library.db`（本地 `LibraryScanner` 仅清理 `file://` 失效记录，避免误删媒体库与网络曲目）。非 DRM 本地曲目通过 `AVAssetReader → AVAssetWriter` 解码至 512 MB LRU `.caf` 缓存走 `AVAudioEngine`（保留 EQ、AutoEq、ReplayGain、Crossfade 与 Metal 可视化）；受版权保护的 FairPlay DRM / Apple Music 云端曲目自动回退至 `MPMusicPlayerController.applicationMusicPlayer` 播放（iCloud 云端曲目默认关闭）。
- **局域网投送**：`AirPlayRoutePicker`（`AVRoutePickerView`）负责 AirPlay 2 无线音频路由；`CastMediaServer`（`Network.framework` `NWListener` 随机端口与令牌路径）配合 `DlnaCaster` 支持 DLNA/UPnP 投送与 `206 Partial Content` 拖动播放。
- **Metal 坐标系**：`OldPlayerViz.metal` 保持与 OpenGL 相同的 `vUv`（左下 `(0,0)`、右上 `(1,1)`），仅在采样 `uPrev` 渲染目标纹理时翻转 Y（`1.0 - uv.y`）；暂停时冻结帧与 `AudioAnalyzer`。

## 构建（GitHub Actions macOS）

Windows 本机没有 Xcode，由 [.github/workflows/ios.yml](../../.github/workflows/ios.yml) 在 `macos-15-intel` Runner 上完成（模拟器截图要 Apple Silicon 的 `macos-15`，排不到时会被取消，重跑即可）：

0. Mac 先准备 Xcode、CMake 和 Ninja，执行 `bash native/build-media-ios.sh`。它为设备、模拟器和 macOS 测试生成 `OldPlayerCore/Frameworks/OPMedia.xcframework` 和头文件，CI 的 `media` 任务按脚本内容缓存。`CMedia` 连接 `shared/media` 与 TagLib。
1. `swift test --package-path ios/OldPlayerCore`（包括三端共用答案的 `SharedDataTests`、`ToolsTests`，以及读写真实文件的 `MediaFileTests`、`FileBatchTests`）
2. `xcodegen generate` 生成 `OldPlayer.xcodeproj`
3. `xcodebuild` 编译无签名 Release `.app`（`generic/platform=iOS`，`arm64`）
4. 手动运行时加 `-f look=true`，另有一个任务在模拟器里放一首合成的歌，保存歌词、8 套皮肤的车载界面和 Selfie Sing 的截图与录制的短片（产物 `look`）
5. 校验 `.ipa` 内必须包含 `OldPlayer`、`Info.plist`、`default.metallib`、`viz-presets.json`、`eq-presets.json`、`plugin-api.js`、`voice.bin`、`readings.dat`、`licences.txt` 和 `Frameworks/OPMedia.framework/OPMedia`

## 真机实测记录（iPhone 12，iOS 27.4 / `24D5036h`）

- 2026-12-26 通过 `pymobiledevice3`（`11.84.0`）对已侧载安装 `Old Player 1.8`（`com.oldplayer.ios.292CM62BUL`）的 iPhone 12 完成实机检查：
  - 开发者模式：`true`；崩溃日志（`/Retired` 共 306 份及根目录）：**0 份 OldPlayer 崩溃记录**。
  - 通过 HouseArrest `VendContainer` 成功拉取 `library.db`（`user_version = 3`，`journal_mode = wal`，全部 5 张表就绪）与 `UserDefaults`（`op.skin = ipod`）。
  - 向 `/Documents/OldPlayerTestSamples/` 推送 9 个音频样本（`s.mp3`、`s.flac`、`s.24.96.flac`、`s.m4a`、`s.alac.m4a`、`gap1.flac`、`gap2.flac`、`s.aiff`、`gap.wav`）及 `s.lrc`、`gap.cue`。
  - 通过 DVT 无根用户态隧道成功冷启动 `Old Player` 并抓取实时屏幕截图。

## 仍需人工交互验证

- 在手机屏幕上逐项点测音频出声、锁屏后台播放、Metal 可视化帧率、Cover Flow 3D 翻转手感、AirPlay 2 / DLNA 真实设备投送、Last.fm 真实账号与插件。
- 在应用目录和授权文件夹里验证 `MediaFile.write`、CUE、`FileBatch` 撤销及 FFmpeg 回退播放。iOS 尚无原生 SMB 协议直连（可通过 iOS「文件」App 挂载 SMB 后导入文件夹）。
