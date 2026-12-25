# 皮肤与界面

[← 目录](README.md)

## 五套皮肤

| id | 样子 | Windows | Android |
|---|---|---|---|
| `wmp10` | Windows Media Player 10，XP 蓝 | `Wmp10Window` | `WmpSkin` + `WmpLook.Ten` |
| `wmp11` | WMP 11，黑色玻璃 | `Wmp11Window` | `WmpSkin` + `WmpLook.Eleven` |
| `wmp12` | WMP 12，浅蓝 | `Wmp12Window` | `WmpSkin` + `WmpLook.Twelve` |
| `iphone` | 老 iPhone 音乐，含 Cover Flow | `IphoneWindow` | `IphoneSkin` |
| `ipod` | iPod 点按式转盘 | `IpodWindow` | `IpodSkin` |

Windows 默认是 `wmp11`，Android 默认是 `iphone`。

**所有图形都由代码绘制**，不使用微软或苹果的原始素材。纹理、玻璃、倒影来自两端各自的 `Textures`，图标是矢量路径。加新皮肤时也要遵守这一点。

## 核心原则：皮肤只负责画

播放状态、曲库、歌词、设置都在共用的状态中心里，皮肤只读取状态、转发操作。所以播放中可以随时换皮肤，声音不会中断，当前位置和打开的页面也不会丢失。

```mermaid
flowchart LR
  subgraph Windows
    M["MainViewModel"] --> W1["WMP 10 / 11 / 12"]
    M --> W2["iPhone"]
    M --> W3["iPod"]
  end
  subgraph Android
    U["Ui（LocalUi）"] --> A1["WmpSkin"]
    U --> A2["IphoneSkin"]
    U --> A3["IpodSkin"]
  end
```

给皮肤加功能时，先问一句“其他皮肤也需要吗”。答案通常是需要，那么逻辑应放在 `MainViewModel` 或 `Ui` 里，各皮肤只加一个入口。

## Windows

**窗口**：五个皮肤窗口都继承 `SkinWindow`，它提供共同的行为：快捷键、拖放文件、菜单、任务栏缩略图按钮、记住窗口位置。三个 WMP 皮肤共用一份位置，iPhone 和 iPod 各有一份。

**换皮肤**：`App.ShowSkin` 换掉 `MergedDictionaries[0]` 里的配色，建立新窗口，再关闭旧窗口。

**WMP 皮肤的结构**：三个窗口只是不同的外框，里面放的是相同的面板：`NowPlayingPane`、`LibraryPane`、`LyricsPane`、`QueuePane`。控件样式写在 `Themes/Wmp.xaml`，颜色写在 `Wmp10/11/12.xaml`，三个文件的键完全相同。iPhone 和 iPod 皮肤弹出的对话框借用浅色的 `Wmp12.xaml`。

**自绘控件**（`Controls/`）：`ClickWheel`、`CoverFlow`、`IpodList`、`LyricsView`、`ReflectedCover`、`VirtualTilePanel`、`VizView`。自绘控件没有默认的辅助功能信息，要自己提供，见 `SpokenNames`。

**绑定**：状态用 CommunityToolkit.Mvvm 的 `[ObservableProperty]` 和 `[RelayCommand]`。

### 键盘

| 按键 | 作用 |
|---|---|
| 空格 | 播放或暂停 |
| ← / → | 后退或前进 5 秒 |
| Ctrl + ← / → | 上一首、下一首 |
| Ctrl + `+` / `-` | 音量 |
| Ctrl + O | 打开文件 |
| F11 | 全屏可视化 |

## Android

**状态**：`Ui` 是进程级单例，保存在 Compose 状态里，所以旋转屏幕和换皮肤都不会丢失。组合函数通过 `LocalUi.current` 取得它。

**页面**：设置、均衡器、标签编辑等页面是所有皮肤共用的，由 `ui.windows` 这个列表控制，最后一项在最上面。加页面的步骤：在 `Window` 里加一种类型，在 `Pages.kt` 的 `Windows()` 里加一个分支。页面的配色来自 `Dress`，随皮肤变化。

**需要系统参与的事**（权限、选文件夹、选图片、授权修改文件）只有 Activity 能做。`Ui` 发出一个 `Wish`，`MainActivity` 收到后调用系统界面。

**菜单**：设置 `ui.menu` 就会从底部弹出，返回键关闭。

**横屏和平板**：每套皮肤自己根据尺寸排版，iPhone 皮肤横过来就是 Cover Flow。

## 中文和英文

没有资源文件，两种文字写在一起：

```csharp
ShowMessage(Tr("曲库已是最新", "The library is up to date"));
```

```xml
<TextBlock Text="{c:Tr '设置', 'Settings'}"/>
```

```kotlin
music.message(t("曲库已是最新", "The library is up to date"))
```

Android 切换语言后界面立即重建；Windows 在下次启动时生效。Kotlin 里写在 `val` 初始化处的文字不会随语言变化，需要写成函数或 `get()`。

## 加一套皮肤

1. **Windows**：新建一个继承 `SkinWindow` 的窗口；在 `MainViewModel.Skins` 里登记；在 `App.ShowSkin` 里加一个分支。尺寸和其他皮肤差别大时，重写 `PlaceName`。
2. **Android**：在 `Skin` 枚举里加一项；写一个组合函数；在 `App.kt` 的 `Skins()` 里加一个分支；检查状态栏图标用深色还是浅色。
3. 两端使用相同的 id。
4. 截图检查：中文和英文、有封面和没有封面、长标题，以及 Android 的手机、横屏和平板。

**来源**：[SkinWindow.cs](../../windows/OldPlayer.App/Views/SkinWindow.cs)、[App.xaml.cs](../../windows/OldPlayer.App/App.xaml.cs)、[MainViewModel.cs](../../windows/OldPlayer.App/ViewModels/MainViewModel.cs)、[Themes/](../../windows/OldPlayer.App/Themes)、[Ui.kt](../../android/app/src/main/java/com/oldplayer/app/ui/Ui.kt)、[App.kt](../../android/app/src/main/java/com/oldplayer/app/App.kt)、[skins/](../../android/app/src/main/java/com/oldplayer/app/skins)
