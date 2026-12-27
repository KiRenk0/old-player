---
id: ui-android
title: Android 界面
when: 改 Compose 皮肤、页面、菜单、权限流程
files: [android/app/src/main/java/com/oldplayer/app]
verified: e85faa1
---

## 事实

- **车载界面** `CarMode.kt`（iOS：`CarModeView.swift`，同样的布局和颜色）：不是皮肤。8 套皮肤共用一个布局，`CarLook` 只给颜色、字体、滑条和播放键；背景是模糊的封面，内容不放进方框。`CarDetection` 认出 CarLife、HiCar、Carlink、Android Auto 后自动打开，“更多”里可以退出。所有尺寸乘以 `CarFit.k`，随屏幕变大。截图：`*CarLifeShots`、`*CarLifePortraitShot`、`*CarSmallShot`。

- `Music.of(context)` 是内核单例，`Ui.of(context)` 是界面状态单例，都与进程同寿命。组合函数用 `LocalUi.current`。
- `Skins()` 按 `ui.skin` 选择 `WmpSkin`、`IphoneSkin` 或 `IpodSkin`，外面套 `key(ui.english)`，换语言时整体重建。
- 共用页面：往 `ui.windows` 里加 `Window.*`，在 `Pages.kt` 的 `Windows()` 里显示。配色用 `LocalDress`。
- 曲库的附加功能在 `ui.shelf`（`UiLibrary.kt` 的 `Shelf`），公用的界面零件在 `skins/LibraryParts.kt`，颜色由皮肤用 `Tint` 传入。
- 打开的层级是 `Group.parent`：返回上一层用 `ui.up()`，回到顶层用 `ui.open(null)`。
- 筛选、分组、第二行内容放在排序菜单里，默认外观不变。
- 菜单：给 `ui.menu` 赋值，由 `MenuSheet` 显示。
- 需要 Activity 的操作：`Ui.wish(Wish.*)` → `MainActivity`；写文件授权走 `writeAsks`。
- `Music.work` 同时只运行一个长任务（扫描、测响度、写标签、改名），忙时返回 `false`。
- 基础组件在 `ui/Parts.kt`：`Words`、`Press`、`Glyph`、`Cover`、`Slide`、`Toast`。图标在 `ui/Icons.kt`。

## 不变式

- 不要把状态放在组合函数的 `remember` 里，如果它需要在旋转或换皮肤后保留。放进 `Ui`。
- 列表排序和分组在后台线程做（`Ui.build`），不要在组合时排序。
- 数据库和文件访问用 `Dispatchers.IO`。
- 可点击的图形要有无障碍名称（`Press` 的 `name`），截图测试也靠它点击。
- 第五阶段（`UiStage5`、`Meters.kt`、`Stage5Pages.kt`）：仪表、波形进度条、WMP 布局编辑、可选外观、歌曲菜单管理、耳机按键设置均默认关闭/默认布局，不影响八套皮肤原貌。
- `consumer-rules.pro` 保留了 `ByteSource` 和 `DecoderException`，C++ 按名字使用它们，不要改名。

## 检查

`PhoneShots`、`PageShots`、`TurnedShots`、`TabletShots`、`LibraryPhoneShots`、`LibraryTabletShots` 生成图片后查看。它们不做断言比较，通过不等于画面正确。
