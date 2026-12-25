---
id: visuals
title: 可视化
when: 改效果、预设、着色器或绘制器
files: [shared/shaders, shared/viz-presets.json, windows/OldPlayer.App/Visuals/VizRenderer.cs, android/app/src/main/java/com/oldplayer/app/viz]
verified: e85faa1
---

## 事实

- 14 个预设，4 种 `kind`：`alchemy`（随机场景）、`feedback`（warp + ribbon + present）、`bars`（直接画）、`mist`（mist + present）。
- `uAudio` 是 1024×2 RGBA 浮点纹理，布局见 `common.glsl` 开头。
- 每个着色器前面会拼上平台文件头（GLSL 330 或 ES 300）和 `common.glsl`。
- 帧反馈用两张 RGB10_A2 纹理，每秒提交 30 次；每帧都从上次提交的画面重新画。
- 支持高清（原生尺寸）和低清（`VizQuality.RenderSize`：短边上限约 200px、最高 0.45×）实时切换，设置项 `VizLowRes` / `vizLowRes` 会写入设置与备份。
- 分析器最多 128 条；清单允许到 256，此时每两条相同。
- 暂停（`PlaybackState.Paused`）时立即冻结当前帧和分析器状态，停止绘制（若暂停期间切换预设、切换清晰度或改变视口尺寸，仍会重绘一帧静止画面）；停止（`Stopped`）后安静约 4 秒淡出到 `Idle` 并停止绘制。
- Windows 在界面线程绘制；Android 在 `VizThread`，最高 60 帧，省电时 30，短边 ≤ 1080。

## 不变式

- 着色器要同时能在 GLSL 330 和 ES 300 下编译，不写 `#version`。
- 与速度有关的量要乘 `uStep`（以 60 帧为单位），否则高刷新率屏幕上会变快。
- 预设 id 会保存在用户设置里，不要改名。
- 插件效果使用同一套 `kind` 和向量，改含义会破坏插件。

## 检查

用 `VizShots` 画对照图，前后比较（加 `--low` 参数可渲染低清版本）。Android 的截图测试画不出可视化，要在设备或模拟器上看。
