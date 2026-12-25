# 项目概览

[← 目录](README.md)

## 这是什么

Old Player 是一个本地音乐播放器：外观是 2000 年代的 Windows Media Player、老 iPhone 音乐和 iPod，内核是现代的（FFmpeg 解码、无缝播放、独占输出、着色器可视化）。有 Windows 和 Android 两个版本，功能基本一致。

它不做的事同样明确：不解密音乐平台的加密缓存，不内置在线音乐，没有账号、广告和使用统计。联网的功能（在线歌词、检查更新、网络曲库、插件）都由用户主动开启或触发。

## 技术栈

| | Windows | Android |
|---|---|---|
| 语言与界面 | C# / .NET 10，WPF | Kotlin，Jetpack Compose |
| 系统要求 | Windows 10/11 64 位 | Android 8（API 26）以上 |
| 解码 | FFmpeg（FFmpeg.AutoGen 直接调用 DLL） | FFmpeg（自己编译，C++ JNI 层 `decoder.cpp`） |
| 声音输出 | NAudio：WASAPI 共享/独占、ASIO | AudioTrack，USB 比特完美需要 Android 14 |
| 标签 | TagLibSharp | taglib（kyant 封装） |
| 数据库 | SQLite（Microsoft.Data.Sqlite） | SQLite（系统自带） |
| 可视化 | OpenGL 3.3（GLWpfControl） | OpenGL ES 3.0（TextureView + 自建 EGL 线程） |
| 插件脚本 | Jint | QuickJS（quickjs-kt） |
| 网络 | HttpClient，SMB 走系统的 UNC 路径 | OkHttp，SMB 用 smbj |
| 系统媒体控制 | SMTC + 托盘 | Media3 `MediaSessionService` |

准确的版本号写在 [OldPlayer.Core.csproj](../../windows/OldPlayer.Core/OldPlayer.Core.csproj)、[OldPlayer.App.csproj](../../windows/OldPlayer.App/OldPlayer.App.csproj)、[android/build.gradle.kts](../../android/build.gradle.kts)、[core/build.gradle.kts](../../android/core/build.gradle.kts) 和 [app/build.gradle.kts](../../android/app/build.gradle.kts)。

## 最重要的一个设计决定

**两端是两份手写的平行实现，不是一份跨平台代码。** Windows 的 `OldPlayer.Core` 和 Android 的 `core` 模块逐个文件对应，算法相同，但各用各的语言和系统接口。

真正共用的只有数据，都在 `shared/`：着色器、可视化预设、均衡器预设、插件接口的 JS 部分，以及一份标准答案 `testdata/core.json`。两端的测试都拿自己的计算结果和这份答案比较，所以歌词解析、CUE、编码识别和 DSP 不会悄悄走样。

这样做的结果：

- 每端都能充分使用自己的平台（ASIO、桌面歌词；锁屏控制、按需授权）。
- 改内核行为时，**通常要改两个地方**。[整体架构](architecture.md#两端对照)里有对照表。

## 仓库结构

```text
old player/
├─ shared/               两端共用的数据
│  ├─ shaders/           GLSL 着色器，common.glsl 会拼到每个着色器前面
│  ├─ viz-presets.json   14 个可视化预设
│  ├─ eq-presets.json    10 个均衡器预设
│  ├─ plugin-api.js      插件脚本看到的 player / http / storage
│  ├─ licences.txt       第三方许可，由 native/make-licences.py 生成
│  └─ testdata/          两端测试共用的标准答案
├─ windows/
│  ├─ OldPlayer.Core/    内核：音频、曲库、歌词、网络、插件、更新、可视化数据
│  ├─ OldPlayer.App/     WPF 界面
│  ├─ OldPlayer.Tests/   xunit 测试
│  └─ VizShots/          开发工具：把可视化预设画成一张对照图
├─ android/
│  ├─ core/              内核（库模块），含 C++ 解码器
│  └─ app/               Compose 界面，debug 版带 adb 测试入口
├─ plugins/              三个插件例子：aurora、web-search、listenbrainz
├─ native/               下载工具链、编译 FFmpeg、打包、发布的脚本
├─ docs/                 插件手册、路线图、本 wiki、知识卡片
├─ env.sh                构建环境变量，构建前要 source
└─ VERSION               唯一的版本号
```

由脚本生成、不入库的有 `dist/` 和 `windows/ffmpeg/`。Android 用的 FFmpeg 编译到仓库外的 `F:\oldplayer-tools\ffmpeg-android`。

## 当前状态

- 版本 1.2。插件系统是这一版新加入的功能。
- 还没有在真实硬件上验证的部分：ASIO 声卡、USB 解码器的比特完美与 DoP，以及真实手机上的插件、蓝牙、锁屏、振动和耗电。
- 仓库还没有选定许可证，也没有 CI。

接下来的计划见[路线图](../roadmap.md)。

**来源**：[README.md](../../README.md)、[docs/roadmap.md](../roadmap.md)、[.gitignore](../../.gitignore)、[shared/](../../shared)、各工程文件
