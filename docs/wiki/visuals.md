# 可视化

[← 目录](README.md)

可视化是两端共用程度最高的部分：着色器和预设完全相同，每端只各写了一个分析器和一个绘制器。

## 从声音到画面

```mermaid
flowchart LR
  T["AudioTap<br/>正在听到的声音"] --> A["AudioAnalyzer<br/>2048 点 FFT"]
  A --> X["1024×2 浮点纹理 uAudio"]
  A --> B["低、中、高频、总响度和节拍"]
  P["viz-presets.json"] --> R["VizRenderer"]
  X --> R
  B --> R
  S["shared/shaders"] --> R
  R --> W["屏幕"]
```

`uAudio` 的布局写在 [common.glsl](../../shared/shaders/common.glsl) 开头：

- 第 0 行：左右声道波形、左右声道频谱
- 第 1 行：条形高度、条形峰值、平滑后的左右波形

波形和频谱各 1024 点，和当年 Windows Media Player 交给可视化插件的数据一样。

安静一段时间后分析器会报告 `Idle`，绘制器停在最后一帧，不再消耗显卡。

## 四种预设

`viz-presets.json` 里有 14 个预设，分四种 `kind`：

| kind | 怎样画 | 预设 |
|---|---|---|
| `alchemy` | 每 7–14 秒换一个随机场景 | 炼金术 |
| `feedback` | 扭曲上一帧，叠加新的线条 | 波形、环境、电池系列 |
| `bars` | 直接画条形，不需要上一帧 | 条形、玻璃条形、灯柱 |
| `mist` | 条形升起并弥漫 | 海雾、火焰风暴 |

`feedback`、`alchemy` 和 `mist` 的做法是**帧反馈**：把上一帧稍微放大、旋转或褪色，再把新内容画上去，于是产生拖尾。

```mermaid
flowchart LR
  L["上一帧"] --> W["warp：扭曲、褪色"]
  W --> R["ribbon：画线条"]
  R --> N["这一帧"]
  N --> P["present：调色后显示"]
  N -. "每秒 30 次" .-> L
```

拖尾固定每秒提交 30 次，和显示器刷新率无关，所以 60 Hz 和 144 Hz 屏幕上的效果一致。纹理用每通道 10 位，因为 8 位在缓慢褪色时会留下灰色残影。

**炼金术**由 `AlchemyDirector` 控制：从 10 种运动和 8 组线条里各挑一个，优先在节拍上切换。数值在 1.6 秒内平滑过渡，线条直接切换，由拖尾掩盖。

## 两端的绘制

| | Windows | Android |
|---|---|---|
| 图形接口 | OpenGL 3.3 | OpenGL ES 3.0 |
| 承载 | `VizView` 里的 GLWpfControl | `VizSurface`（TextureView） |
| 线程 | 界面线程 | `VizThread`，自己的 EGL 环境 |
| 限制 | 控件不可见时停止 | 最高 60 帧，省电模式 30 帧，短边最多 1080 像素 |

着色器文件不写 `#version`，由每端在前面加上自己的文件头和 `common.glsl`。

## 添加一个效果

- **只用现有的四种画法**：在 `viz-presets.json` 里加一项，两端同时生效。每个向量的含义写在对应着色器的 uniform 注释里，字段说明见[编写插件](../plugins.md#可视化效果)。也可以做成插件，不改仓库。
- **需要新的着色器**：把文件放进 `shared/shaders/`，再改两端的 `VizRenderer`。语法要同时符合 GLSL 330 和 ES 300。

改完用 `windows/VizShots` 把预设画成对照图，见[测试与调试](testing.md)。

**来源**：[shared/shaders/](../../shared/shaders)、[viz-presets.json](../../shared/viz-presets.json)、[AudioAnalyzer.cs](../../windows/OldPlayer.Core/Visuals/AudioAnalyzer.cs)、[VizPreset.cs](../../windows/OldPlayer.Core/Visuals/VizPreset.cs)、[Windows VizRenderer.cs](../../windows/OldPlayer.App/Visuals/VizRenderer.cs)、[Android VizRenderer.kt](../../android/app/src/main/java/com/oldplayer/app/viz/VizRenderer.kt)、[VizThread.kt](../../android/app/src/main/java/com/oldplayer/app/viz/VizThread.kt)
