---
id: ios
title: iOS 客户端（阶段一核心版）
when: 修改 ios/ 目录、Metal 可视化或 GitHub Actions iOS 打包流程时
files: [ios/project.yml, ios/OldPlayerCore, ios/OldPlayerApp, .github/workflows/ios.yml]
verified: e8056ed
---

## 结构

```text
ios/
├── project.yml                  # XcodeGen 工程描述（iOS 17.0+，兼容 iOS 27.4 / iPhone 12 arm64e）
├── OldPlayerCore/               # 纯 SwiftPM 内核包（无 UIKit 依赖，macOS 上可直接 swift test）
│   ├── Sources/OldPlayerCore/
│   │   ├── Lang.swift           # Tr("中文", "English") 双语助手
│   │   ├── Models.swift         # Track（30 字段对齐 v3）、Playlist、EqPreset、SkinId 等
│   │   ├── TextFile.swift       # BOM / UTF-8 / Shift-JIS / GB18030 / Big5 / Latin-1 解码
│   │   ├── CueSheet.swift       # CUE 分轨解析（75 fps）
│   │   ├── Lyrics.swift         # LRC / 逐字增强 LRC / SPL / SRT / TTML 解析
│   │   ├── Dsp.swift            # 10 段 EQ、Limiter、ReplayGain、AudioTap
│   │   ├── Loudness.swift       # EBU R128 / ITU-R BS.1770-4 响度测量
│   │   ├── LibraryDb.swift      # SQLite3 C API（v3 表结构 + v1→v2→v3 迁移）
│   │   ├── VizCore.swift        # 2048 点 FFT AudioAnalyzer、VizBook、AlchemyDirector、VizQuality
│   │   └── PlaybackQueue.swift  # 队列、随机、循环、睡眠“播完这首停止”、位置恢复
│   └── Tests/OldPlayerCoreTests/
│       ├── SharedDataTests.swift      # 对齐 shared/testdata/core.json（歌词/CUE/编码/DSP）
│       └── LibraryAndVizTests.swift   # DB v1 迁移、Upsert 不变式、预设与队列测试
└── OldPlayerApp/
    ├── OldPlayerApp.swift       # @main 入口、fileImporter、onOpenURL、Toast
    ├── Info.plist               # 后台音频、文件共享、打开音频文档
    ├── Engine/                  # AVAudioEngine 播放、无缝衔接、锁屏控制、扫描器、设置
    ├── Visuals/                 # Metal 着色器（OldPlayerViz.metal）+ MTKView 渲染器
    ├── UI/                      # SharedUI、CoverFlowView（3D 双面翻转）、SettingsSheet
    └── Skins/                   # IphoneSkin、IpodSkin、WmpSkin（WMP 11 & WMP 9）
```

## 关键设计

- **零重复共享数据**：`ios/project.yml` 直接引用 `../shared/viz-presets.json` 和 `../shared/eq-presets.json`，`SharedDataTests.swift` 直接校验 `shared/testdata/core.json`。
- **Metal 坐标系**：`OldPlayerViz.metal` 保持与 OpenGL 相同的 `vUv`（左下 `(0,0)`、右上 `(1,1)`），仅在采样 `uPrev` 渲染目标纹理时翻转 Y（`1.0 - uv.y`）；音频纹理 `uAudio` 与反馈缓冲均使用 `.rgba16Float`（A14 / iOS 27.4 原生支持线性采样）。
- **暂停冻结**：`PlaybackState.paused` 时立即冻结 `AudioAnalyzer` 并设置 `mtkView.isPaused = true`；暂停期间切换预设/画质或改变尺寸仍重绘一帧静止画面。
- **默认离线**：在线歌词查找（LRCLIB）默认关闭，开启后仅在本地无歌词时向 `lrclib.net` 发送标题/艺术家/专辑/时长。

## 构建（GitHub Actions macOS）

Windows 本机没有 Xcode，由 [.github/workflows/ios.yml](../../.github/workflows/ios.yml) 在 `macos-15-intel` Runner 上完成（避开 macOS `arm64` 队列拥堵，交叉编译 `generic/platform=iOS`）：

1. `swift test --package-path ios/OldPlayerCore`（运行跨端一致测试）
2. `xcodegen generate` 生成 `OldPlayer.xcodeproj`
3. `xcodebuild` 编译无签名 Release `.app`（`generic/platform=iOS`，`arm64`）
4. 打包为 `dist/OldPlayer-<VERSION>-ios-arm64-unsigned.ipa` 并上传为 Actions Artifact `OldPlayer-iOS-unsigned-ipa`

## 在 Windows 上侧载到 iPhone 12（iOS 27.4）

1. 在 GitHub 仓库的 **Actions → iOS Build** 下载 `OldPlayer-iOS-unsigned-ipa` 压缩包并解压得到 `.ipa`。
2. 确保 iPhone 12 通过 USB 连接电脑并已点“信任此电脑”，且在手机“设置 → 隐私与安全性 → 开发者模式”中打开开发者模式（如系统要求）。
3. 使用 **爱思助手 / Sideloadly / AltServer / SideStore** 任一工具导入该 `.ipa`，使用你的 Apple ID 自签并安装到 iPhone 12。
4. 首次打开前，在手机“设置 → 通用 → VPN 与设备管理”中信任对应的开发者证书。
5. **导入音乐**：
   - 方法 A：在 iOS「文件」App 里将音乐文件夹或音频文件（支持 MP3、M4A、ALAC、FLAC、WAV、AIFF、CUE+LRC）拷贝到 **我的 iPhone → Old Player**。
   - 方法 B：在 App 内点击“导入音乐文件夹”或“导入音频文件”选择 iCloud Drive / 本机文件夹（会保存安全作用域书签）。
   - 方法 C：通过 iTunes / 爱思助手的“文件共享”向 Old Player 拖入音乐目录。

## 当前阶段限制（阶段一未包含）

- WebDAV / Subsonic / SMB 网络曲库
- Last.fm / ListenBrainz / WebDAV 跨设备同步
- JavaScriptCore 插件系统
- 智能播放列表、备份恢复、听歌年报、标签写入、参数均衡器
- 需要在 macOS CI 首次真实运行后确认 `swift test` 与 `xcodebuild` 通过情况，以及在 iPhone 12（iOS 27.4）真机上实测音频与 Metal 可视化
