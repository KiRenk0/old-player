---
id: pitfalls
title: 坑和已知问题
when: 遇到奇怪的现象，或改动之前
files: []
verified: e85faa1
---

## 容易踩的

- **`OP_TOOLS` 路径不能有空格**；仓库路径有空格，脚本里要加引号。
- **`OP_TOOLS_WIN` 与 `env.sh` 是两回事**：测试和 Gradle 脚本读前者，默认 `F:/oldplayer-tools`。
- **Gradle 显示成功但没跑测试**：结果来自缓存，加 `--rerun`。
- **`dotnet test` 输出是系统语言**，用退出码判断。
- **改 `shared/` 后 Windows 要重新构建**，它是复制到输出目录的。
- **`bin/` 里有 `shared/` 的副本**，搜索时排除 `bin/`、`obj/`，不要改错文件。
- **Debug 版有自己的 `data/`**，曲库与正式版不同。
- **单实例**：正在运行时再启动只会转交参数，看到的可能是旧进程。
- **比特完美时均衡器和音量无效**是设计，不是故障。

## 换电脑或接入 CI 时会缺的

- 样本 `tracker.mod` 和 `lyr/song.flac`、`lyr/song.lrc` 没有仓库内的来源，缺了它们 `DecoderTests` 的一项和 `NetworkTests` 会失败。
- `native/make-samples.sh`、`DecoderTests.cs` 写死了 `F:\ffmpeg-2026-07-27-git-a757b708ae-full_build`。
- `android/app/build.gradle.kts` 里截图输出目录写死为 `F:/oldplayer-tools/shots/android`。
- 签名密钥。

## 已知的缺陷

- Windows 用方向键快进网络歌曲会卡界面：`SkinWindow.OnKeyDown` 直接调用 `engine.Seek`，应当改用 `Player.Seek`。
- Windows 用讲述人切换设置里的复选框不会保存。
- 数据库没有升级机制，见 [library](library.md)。
- 没有许可证，没有 CI。

## 过时的注释（以这里为准）

| 文件 | 注释里写的 | 实际 |
|---|---|---|
| `Audio/Dsp.cs` | `android/core/src/main/cpp/dsp.h`、`shared/dsp-testdata` | `audio/Dsp.kt`、`shared/testdata/core.json` |
| `Lyrics/Lyrics.cs` | `shared/lyrics-testdata` | `shared/testdata/core.json` |
| `Plugins/PluginBook.cs` | `plugins/Plugins.kt` | `plugins/PluginBook.kt` |

## 没有在真实硬件上验证过

ASIO、USB 比特完美、DoP；真机上的插件、蓝牙、锁屏、振动、耗电；ListenBrainz 真实账号。不要声称这些已经可用。
