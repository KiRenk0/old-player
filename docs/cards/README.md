# 知识卡片

给编码 agent 用的项目知识。每张卡只讲一件事，几十行以内，按需读取，**不要一次全部读完**。

先读 [AGENTS.md](../../AGENTS.md)，再按任务从下表挑一到三张。需要背景和原因时看 [wiki](../wiki/README.md)。

| 要做的事 | 读这些卡 |
|---|---|
| 找某个功能的代码在哪里 | [map](map.md) |
| 改任何内核行为 | [parity](parity.md)，再加对应主题的卡 |
| 写代码之前 | [conventions](conventions.md) |
| 构建、测试、截图、设备调试 | [commands](commands.md) |
| 播放、队列、声音输出 | [playback](playback.md) |
| 数据库、扫描、标签 | [library](library.md) |
| WebDAV、Subsonic、SMB、缓存 | [network](network.md) |
| 歌词 | [lyrics](lyrics.md) |
| 可视化效果、着色器 | [visuals](visuals.md) |
| Windows 界面 | [ui-windows](ui-windows.md) |
| Android 界面 | [ui-android](ui-android.md) |
| iOS 客户端、Metal 可视化、侧载打包 | [ios](ios.md) |
| 插件接口 | [plugins](plugins.md) |
| 打包、发布、更新 | [release](release.md) |
| 遇到奇怪的现象，或改动之前查坑 | [pitfalls](pitfalls.md) |

## 卡片格式

开头的 YAML：`id`、`title`、`when`（什么时候读）、`files`（主要源文件，仓库相对路径）、`verified`（最后一次对照源码的提交）。

正文固定用这几节，没有内容的省略：**事实**、**不变式**（违反就会出错）、**怎样改**、**检查**。

## 维护

- 改了 `files` 里的文件，并且让卡片里的某句话不再成立时，在同一次提交里改卡片，并更新 `verified`。
- 只写从代码里不容易一眼看出来的东西。能用一次搜索查到的不写。
- 卡片与代码矛盾时，相信代码，并改正卡片。
