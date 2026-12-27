---
id: parity
title: 两端同步规则
when: 改任何内核行为、共享数据或算法之前
files: [shared/testdata/core.json, windows/OldPlayer.Tests/SharedDataTests.cs, android/core/src/test/java/com/oldplayer/core/SharedDataTest.kt]
verified: e85faa1
---

## 事实

- 三端的界面和业务逻辑各自实现，没有代码生成。Android 和 iOS 共用三份 C++：`shared/media`（解码、编码、声纹）、`shared/mix/smartmix.h`（智能过渡）、`shared/sing/voice.h`（人声）。Windows 对后两份各有一份 C#。
- `shared/` 还包含着色器、预设、`plugin-api.js`、`readings/` 和 `testdata/`。
- `mix.json`、`readings.json`、`voice.json` 是智能过渡、读音和人声分离的标准答案，改一边就要核对另一边。
- `core.json` 是标准答案，覆盖 13 段歌词、歌词动画的逐帧轨迹（`motion`）、1 份 CUE、3 种编码，以及均衡器、限幅、响度和峰值。由 Windows 计算，两端测试都比较。

- `query.json`（查询和标题格式化）和 `views.json`（分组、拆分、隐藏、文件夹树）同样由 Windows 计算，Kotlin 和 Swift 测试比较。
- `tools.json` 用 `query.json` 中的曲目核对路径、标签脚本、转换预设、CUE、ABX 概率和查询结果。由 Windows 的 `ToolsTests` 写出。
- `lyric-edit.json`（音译、写出 LRC、打轴步骤）由 Windows 计算，Kotlin 和 Swift 测试比较。
- `effects.json`（音效）由 Windows 计算；`sound-presets.json`（音效预设的读写）是手写的，三端都比较。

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
| 自定义显示 | 表格的列可增减、可按任意字段排序，有勾选框 | 屏幕窄，改为“第二行内容”；排序用查询里的 `SORT BY`；多选在长按菜单里 |
| 文件夹视图 | 左侧的树 | 一层一层打开 |
| 输出质量 | SoX 重采样、抖动、PCM 转 DSD | 没有：FFmpeg 不含 SoX，系统混音自己处理位数 |
| 跟随光标 | 列表里选中的歌；iPod 皮肤是转盘停留的歌 | iPod 皮肤是转盘停留的歌；其他皮肤是多选时勾选的唯一一首。iOS 只有 iPod 皮肤 |
| 应用外的歌词 | 任务栏、桌面 | 状态栏、悬浮窗、通知和蓝牙；iOS 是锁屏、蓝牙和实时活动 |
| 歌词字体 | 系统里装的所有字体 | 系统自带的几类；iOS 是系统字体列表 |
| 脉冲响应文件 | 记完整路径 | 复制进应用，只记文件名（iOS 相同） |

## 尚未对齐的差异（可以改）

- iOS 的艺术家列表按歌曲艺术家分组，Windows 和 Android 按专辑艺术家。开启“拆分合写的艺术家”后三端相同。
- WebDAV 旁的歌词：Windows 只认 `.lrc`、`.ttml`，Android 还认 `.spl`、`.srt`。

## 怎样改算法

1. 改 Windows 端，运行 Windows 测试，`SharedDataTests` 应当失败。
2. `OP_WRITE_TESTDATA=1` 重跑，检查 `git diff shared/testdata`。
3. 改 Android 端，直到 `SharedDataTest` 通过。
