# Agent 接手文档

先读完这一页（约 5 分钟），再按任务挑一到三张[知识卡片](docs/cards/README.md)。不用通读代码，也不用读完所有文档。

## 这是什么

Old Player：怀旧外观的本地音乐播放器。Windows 版是 C#/.NET 10 + WPF，Android 版是 Kotlin + Compose。两端是**各自手写的平行实现**，只共用 `shared/` 里的着色器、预设、插件接口和测试数据。

```text
shared/     两端共用的数据          windows/   OldPlayer.Core（内核）App（界面）Tests、VizShots
plugins/    插件例子                android/   core（内核 + C++ 解码）、app（界面）
native/     工具链、打包、发布脚本   docs/      wiki、cards、插件手册、路线图
```

## 当前状态（2026-12-25，版本 1.8）

- 已添加项目许可证 [LICENSE](LICENSE)：**MIT + NO CLAUDE License (MITNC-1.0)**（`LicenseRef-MITNC-1.0`，保留源码、排除 Anthropic / Claude 及其关联方）。
- 已完成路线图中除真机/硬件/真实账号验证外的全部项目：示例插件打包、“第一步”（17 项）、“第二步”（11 项）、“第三步”（6 项）、“插件接口以后要加的”（7 项，保持 `api: 1` 只增不改）、英文 README、GitHub Actions CI、多时间范围本地听歌统计增强与 **Last.fm 听歌记录及统计**（默认关闭，离线队列补发，凭据加密保存）。
- 新增 **Windows Media Player 9 经典银皮肤（`wmp9`）**（Windows 与 Android 双端纯代码绘制，含 XP 蓝标题栏/拉丝银金属外壳/标志性左侧竖向金属任务栏/深蓝队列/翡翠绿进度与音量/凹陷暗色 LCD，并支持插件主题 `base: "wmp9"`）以及 **可视化效果高清 / 低清画质实时切换**（`VizLowRes` / `vizLowRes`，共用 `VizQuality.RenderSize`，支持设置持久化、备份恢复、多入口切换及 `VizShots --low`）。
- 新增 **Cover Flow 原生 3D 双面专辑翻转动画**（Windows 与 Android 的 iPhone 与 iPod Classic 皮肤）：点击居中专辑绕 Y 轴 0°→180° 翻转并带 Z 轴避让弧线与同步黑镜倒影，两侧封面及倒影同步退避压暗，90° 无缝交接经典背面曲目卡片（银白光泽顶栏 + 圆形 `i` 翻回按钮 / iPod 宽版列表），支持点击顶栏/空白处或 Esc/MENU 原地 180°→0° 翻回，并新增 `TurnedShots` 的 `ip-flow-back` 截图测试。
- 优化 **可视化效果暂停行为**（Windows & Android）：`PlaybackState.Paused` 时立即冻结当前帧与 `AudioAnalyzer` 状态并停止绘制（切换预设、清晰度或改变尺寸时仍重绘一帧静止画面），恢复播放后无缝继续；`Stopped` 仍保留安静约 4 秒淡出到 `Idle`。
- 数据库 `library.db` 版本 3（`lyric_offset_ms` + `smart_playlists` 表）。
- 自动测试：Windows 158 项全部通过（含 `Step2Tests`–`Step5Tests`），`OldPlayer.App` 干净构建 0 警告 0 错误；Android `:core` 51 项通过（1 项跳过 `SmbTest`）、`:app` 11 项全部通过（含 `LibraryDbUpgradeTest`、`AndroidAutoAndWidgetTest` 与 WMP 9 截图测试），`:app:assembleDebug` 构建通过；`VizShots` 高清与 `--low` 低清对比渲染通过。
- 新增 **iOS 客户端（阶段一核心版，`ios/`）**：原生 Swift/SwiftUI（iOS 17.0+，目标兼容已连接的 iPhone 12 / iOS 27.4 `arm64e`），含纯 SwiftPM 内核包 `OldPlayerCore`（SQLite v3 与 v1→v2→v3 迁移、歌词/CUE/编码/DSP/响度/FFT/队列，含对齐 `shared/testdata/core.json` 的 XCTest）、`AVAudioEngine` 播放（10 段 EQ、变速、无缝、后台锁屏）、4 套纯代码皮肤（`iphone`/`ipod`/`wmp11`/`wmp9`，含 3D Cover Flow 双面翻转）、Metal 可视化（高清/低清切换与暂停冻结）、中英双语设置与本地统计，并添加 [.github/workflows/ios.yml](.github/workflows/ios.yml) 在 `macos-15-intel` 上自动构建无签名 `.ipa`（已验证 `swift test` 9/9 通过、`xcodebuild` Release `arm64` 构建成功，`.ipa` 内含 `OldPlayer`、`Info.plist`、`default.metallib`、`viz-presets.json` 与 `eq-presets.json`，说明见 [docs/cards/ios.md](docs/cards/ios.md)）。
- **没有验证过 / 需人工验证**：iOS `.ipa` 尚未用 Apple ID 签名并安装到 iPhone 12（iOS 27.4）真机实测（本地无 `.p12`/`.mobileprovision` 证书，需在爱思助手等工具中登录 Apple ID 完成签名安装）；Last.fm 真实账号登录/记录/统计拉取；ListenBrainz 真实账号；ASIO、USB 比特完美、DoP；真实手机上的插件、蓝牙/车机冷启动恢复、锁屏、振动、耗电、小部件、画中画与 Android Auto 实机；真实 DLNA/Chromecast 投送设备；Windows 资源管理器真实注册“打开方式”后的双击效果。

## 接下来做什么

1. 在 Windows 上打开爱思助手 / Sideloadly / AltServer / SideStore，用 Apple ID 对 `dist/OldPlayer-1.8-ios-arm64-unsigned.ipa` 自签并安装到已连接的 iPhone 12（iOS 27.4）进行真机实测（音频播放、后台锁屏、Metal 可视化、Cover Flow 翻转）。
2. 在真实硬件、手机和账号上完成路线图剩余验证项（Last.fm、ListenBrainz、ASIO、USB 比特完美/DoP、蓝牙/耗电、DLNA/Chromecast）。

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
