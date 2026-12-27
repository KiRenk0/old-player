# Old Player

[English](README.en.md) | **中文** [![License: MITNC-1.0](https://img.shields.io/badge/License-MITNC--1.0-red.svg)](LICENSE)

怀旧外观、现代内核的本地音乐播放器。Windows 版用 C#/.NET 10 + WPF 编写，Android 版用 Kotlin + Jetpack Compose 编写，iOS 版用 Swift + SwiftUI + AVAudioEngine/Metal 编写。

## 下载

在 [Releases](https://github.com/KiRenk0/old-player/releases/latest) 下载：

- **Windows 10/11（64 位）**：
  - 安装版：`OldPlayer-版本-win-x64-setup.exe`，双击安装，支持开始菜单/桌面快捷方式、可选注册“打开方式”和卸载，数据保存在 `%LocalAppData%\OldPlayer`。
  - 便携版：`OldPlayer-版本-win-x64.zip`，解压后运行 `OldPlayer.exe`，不用另装 .NET，数据保存在程序旁的 `data/` 目录。
- **Android 8 以上**：`OldPlayer-版本.apk`。

以后可以在软件里更新：Windows 在“设置 → 其他 → 检查更新”，Android 在“设置 → 关于 → 检查更新”。只有点了按钮才会访问 GitHub。

## 功能

- **五套皮肤**，两端都有，播放中可以随时切换：WMP 9/10 XP 蓝、WMP 11 黑玻璃、WMP 12 浅蓝、老 iPhone 音乐、iPod 转盘。全部用代码绘制，不含微软或苹果的原始素材。
- **可视化效果**：炼金术、波形、条形、海雾、火焰风暴、环境、电池，共 14 个，两端共用同一套着色器。
- **格式**：由 FFmpeg 解码。MP3、AAC、ALAC、FLAC、WAV、AIFF、Vorbis、Opus、WMA、APE、WavPack、TTA、TAK、Musepack、DSD、DTS、AC3、TrueHD、AMR、RealAudio 等，CUE 分轨，以及 MOD/XM/IT/S3M 等 tracker 音乐。
- **[文件工具](docs/wiki/file-tools.md)** 支持 FLAC、ALAC、WAV、WavPack、MP3、AAC、Opus、Vorbis 转换，CUE 分轨与合并，批量标签脚本，完整性检查、逐位比较和 ABX 盲听。联网查标签默认关闭。手机真机与 Windows 真实光驱仍待验证。
- **播放**：无缝衔接、交叉淡化、10 段均衡器、ReplayGain 与响度扫描；可排序的音效链（耳机串音、混响、回声、压缩、卷积房间校正等）和随输出设备切换的音效预设；变速、变调、跳过静音、片段循环、书签、从上次的位置接着播放；Windows 支持 WASAPI 共享/独占和 ASIO，Android 支持 USB 比特完美（需要 Android 14 以上）。
- **歌词**：LRC、增强 LRC、SPL、TTML、SRT 和内嵌歌词。三端都按 Apple Music 的方式显示：大字滚动，逐字扫光，长音发光，对唱分左右，和声用小字，间奏显示三个点。Windows 有桌面歌词，Android 有悬浮歌词。在线查找（LRCLIB）默认关闭。可以调整字体、字号和对齐，自己逐行或逐字打轴，做成分享图；还能显示在 Windows 任务栏、Android 状态栏、锁屏和蓝牙车机上。
- **读音和翻译**：日语、韩语、俄语等歌词下面实时生成罗马字，中文可以标拼音，全部在本机完成；读音行和翻译行各有开关。
- **智能过渡**：换歌时对准节拍、避开人声、交接低音，不留空白，也不会两个人同时唱。默认关闭，在设置的“歌曲之间的过渡”里打开。
- **车载界面**（Android、iOS）：连接 CarLife、HiCar、Android Auto 或 CarPlay 时自动打开，跟随当前皮肤。
- **唱歌**：边播放边用神经网络把人声从歌曲里分离出来，人声音量从 0% 到 100% 随时调节，伴奏不受影响。全部在本机计算，不联网。
- **Selfie Sing**：对着摄像头跟着歌词唱，录成带歌词的 MP4 短片，可以分享。文件只存在你的设备上；录制时戴耳机效果最好。
- **曲库**：本地文件夹、WebDAV、Subsonic/Navidrome、SMB；标签编辑、批量重命名（可撤销）、按条件查询、标题格式化、文件夹和年代等视图、筛选与分组、多个队列（[写法](docs/search.md)）；多时间范围本地听歌统计与 **Last.fm 听歌记录及统计**（默认关闭）、1080×1920 听歌年报。
- **流媒体下载**：把 QQ音乐、网易云音乐、酷狗、酷我等软件下载的普通音频（MP3、FLAC、M4A、OGG）加入曲库播放。Windows 自动查找下载文件夹，Android 在常见位置打开文件夹选择器，iOS 从“文件”或电脑导入。会员歌曲常见的加密格式和 YouTube Music 的离线内容不能播放，扫描时会说明原因。
- **插件**：用一个 JSON 文件加上可选的 JavaScript，增加可视化效果、均衡器预设、歌词来源、歌曲菜单命令和听歌记录。同一个插件两端通用，见[编写插件](docs/plugins.md)。
- **中文和英文界面**。

不支持音乐平台的加密缓存格式、OptimFROG 和 MIDI。

## 尚未在真实硬件上验证

ASIO 声卡、USB 解码器的比特完美与 DoP，以及真实手机上的插件、蓝牙、锁屏、振动和耗电。

## 接下来

还缺什么、打算先做什么，见[路线图](docs/roadmap.md)。

## 目录

| | |
|---|---|
| `shared/` | 两端共用的着色器、动效预设、均衡器预设、插件接口、测试数据、第三方许可 |
| `plugins/` | 插件的例子 |
| `docs/` | [项目 wiki](docs/wiki/README.md)、[编写插件](docs/plugins.md)、[路线图](docs/roadmap.md)、[给 agent 的知识卡片](docs/cards/README.md) |
| `AGENTS.md` | agent 接手文档，`CLAUDE.md` 引用它 |
| `windows/` | `OldPlayer.Core`（内核）、`OldPlayer.App`（界面）、`OldPlayer.Tests` |
| `android/` | `core`（内核，含 C++ 解码器）、`app`（界面） |
| `native/` | 工具下载、FFmpeg 编译、许可清单、打包脚本 |
| `dist/` | 打包结果，不入库 |

## 构建

在 Git Bash 里运行。工具链和缓存都放在 `F:\oldplayer-tools`，路径在 `env.sh` 里改。

```bash
source env.sh
native/fetch-tools.sh                 # 下载工具链
native/copy-ffmpeg.sh                 # Windows 版用的 FFmpeg
native/build-ffmpeg-android.sh        # Android 版用的 FFmpeg，在 MSYS2 里运行
native/package.sh                     # 生成 dist/ 里的 zip 和 APK
native/release.sh 说明.md             # 发布到 GitHub Releases
```

版本号只写在 `VERSION` 里，两端共用。

测试：`dotnet test windows/OldPlayer.Tests`，以及在 `android/` 下运行 `gradle :core:testDebugUnitTest`。

APK 的签名密钥在 `F:\oldplayer-tools\signing`，不入库。丢失后就无法给已安装的应用升级，只能卸载重装。

## 许可证

本项目使用 [MIT + NO CLAUDE License (MITNC-1.0)](LICENSE)（SPDX: `LicenseRef-MITNC-1.0`）：这是一种保留源码的 MIT 衍生许可证（非 OSI 开源许可证），允许除 Anthropic / Claude 及其关联方外的所有人自由使用、修改与分发。

第三方软件的许可见 [shared/licences.txt](shared/licences.txt)。
