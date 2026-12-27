---
id: ui-windows
title: Windows 界面
when: 改 WPF 窗口、控件、样式、设置对话框
files: [windows/OldPlayer.App]
verified: e85faa1
---

## 事实

- 全局入口：`App.Model`（`MainViewModel`）和 `App.Shell`（当前皮肤窗口）。
- 五个窗口继承 `SkinWindow`：快捷键、拖放、菜单、窗口位置、任务栏按钮都在那里。
- 换皮肤 = `App.ShowSkin`：替换 `MergedDictionaries[0]`，新建窗口，旧窗口 `CloseForGood()`。
- 四个 WMP 窗口（`wmp9`/`10`/`11`/`12`）共用 `NowPlayingPane`、`LibraryPane`、`LyricsPane`、`QueuePane`。样式在 `Themes/Wmp.xaml`，颜色在 `Wmp9/10/11/12.xaml`。
- 筛选和分组只在有歌曲表格的皮肤里生效：`LibraryPane` 载入时把自己写进 `MainViewModel.SongTable`，卸载时只清掉自己的。
- 设置是即时生效的，没有“应用”按钮。`_loading` 为真时忽略控件事件。
- MVVM：CommunityToolkit.Mvvm 的 `[ObservableProperty]`、`[RelayCommand]`。
- 数据目录：程序旁的 `data/`，不可写时用 `%LOCALAPPDATA%\OldPlayer`。里面有 `settings.json`、`library.db`、`plugins/`、`error.log`。

## 不变式

- `Wmp9/10/11/12.xaml` 的键必须完全相同，加颜色时四个都加。
- 逻辑放进 `MainViewModel`，皮肤只加入口。五个皮肤都要检查。
- `Player` 的事件不在界面线程上，要用 `_ui.BeginInvoke`。
- 菜单文字里的下划线要写成 `__`，否则会被当作快捷键标记（见 `SongMenu`）。
- 自绘控件要提供辅助功能名称。
- 自动化时遵守 `App.TakesFocus`，不要抢焦点。

## 检查

`--skin=` 逐个切换五个皮肤并截图，中英文各看一遍。用 `--dialog=<序号>` 打开设置的某一页。
