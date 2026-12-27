---
id: parity
title: 两端同步规则
when: 改任何内核行为、共享数据或算法之前
files: [shared/testdata/core.json, windows/OldPlayer.Tests/SharedDataTests.cs, android/core/src/test/java/com/oldplayer/core/SharedDataTest.kt]
verified: e85faa1
---

## 事实

- 两端是手写的平行实现。没有代码生成，没有共用的库。
- 真正共用的只有 `shared/`：着色器、预设、`plugin-api.js`、`testdata/`。改这里两端同时生效。
- `shared/mix/smartmix.h`（智能过渡）和 `shared/sing/voice.h`（人声）由 Android 和 iOS 共用，Windows 各有一份 C#。`mix.json`、`readings.json`、`voice.json` 是它们的标准答案，改一边就要核对另一边。
- `core.json` 是标准答案，覆盖 13 段歌词、歌词动画的逐帧轨迹（`motion`）、1 份 CUE、3 种编码，以及均衡器、限幅、响度和峰值。由 Windows 计算，两端测试都比较。

## 不变式

- 改了歌词、CUE、编码识别、均衡器、限幅或响度算法：两端必须一起改，`core.json` 必须更新。
- 数据库表结构、皮肤 id、预设 id、插件接口，两端保持一致。
- 用户可见的功能默认两端都要有。确实只做一端时，写进 `docs/roadmap.md`。

## 已有的有意差异（不要“修复”）

| | Windows | Android |
|---|---|---|
| 解码提前量（缓冲都是 5 秒） | 1 秒 | 2 秒，唱歌时 3 秒；剩一半时才叫醒解码线程（省电） |
| 启动扫描 | 有本地文件夹时才扫描，同时读服务器 | 不读服务器（可能是移动数据） |
| 播放中设备断开 | 停止并报错 | 原位重开，10 秒内超过 3 次才停止 |
| 写标签 | `File.Replace` | 覆盖写入 + `.for` 续写记录 |
| 切换语言 | 下次启动 | 立即 |
| 默认皮肤 | `wmp11` | `iphone` |
| 缓存上限 | 2048 MB，退出时清理 | 1024 MB，启动时清理 |
| 插件内存 | 每次调用累计分配 256 MB | 引擎总共 48 MB |
| SMB | UNC 路径 | smbj |

## 尚未对齐的差异（可以改）

- WebDAV 旁的歌词：Windows 只认 `.lrc`、`.ttml`，Android 还认 `.spl`、`.srt`。

## 怎样改算法

1. 改 Windows 端，运行 Windows 测试，`SharedDataTests` 应当失败。
2. `OP_WRITE_TESTDATA=1` 重跑，检查 `git diff shared/testdata/core.json`。
3. 改 Android 端，直到 `SharedDataTest` 通过。
