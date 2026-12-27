# 路线图

这里记录 Old Player 还缺什么，以及打算按什么顺序做。没有日期，顺序会随反馈调整。想要的功能不在这里，或者觉得某一项应该提前，请开 [issue](https://github.com/KiRenk0/old-player/issues)。

标记：**W** 是 Windows，**A** 是 Android，**W A** 是两端都要做。

## 正在做：插件

- [x] W A 插件接口第 1 版：可视化效果、均衡器预设、歌词来源、歌曲菜单命令、播放事件，见[编写插件](plugins.md)
- [x] 三个例子：极光、在网上查找、ListenBrainz 听歌记录
- [x] W A 在界面里走一遍安装、更新、设置、日志、歌曲菜单命令和移除（Android 在模拟器上）
- [ ] A 在真实手机上运行插件
- [ ] ListenBrainz 用真实账号提交一次
- [x] 例子打包成 zip，随每个版本一起发布

## 第一步：每天都会碰到的小事

都不大，但缺了会觉得不顺手。

**播放**

- [x] W A 重新打开后回到上次那首歌的位置。现在只记得队列和歌曲，从头开始
- [x] W A 拖动调整播放队列的顺序，清空队列。内核已经支持移动，只差界面
- [x] W A 睡眠定时器，可以选“播完这首再停”
- [x] A 蓝牙耳机和车机的播放键能在应用没有运行时继续播放

**找歌**

- [x] W A 列表排序：标题、艺术家、年份、添加时间、播放次数
- [x] W A “最近添加”。曲库已经记录了添加时间，但没有地方显示
- [x] W A 我喜欢的歌曲和星级。数据库里有这一栏，但界面上没有；星级很适合 WMP 皮肤
- [x] W `Ctrl+F` 跳到搜索框
- [x] A 多选歌曲，一起加入队列、列表或编辑标签

**和系统配合**

- [x] W 登记到系统的“打开方式”，双击音乐文件就能播放。程序已经能接收文件，只差登记
- [x] A 在文件管理器里点音乐文件，用 Old Player 打开
- [x] W 监视音乐文件夹，新歌自动出现，不用手动扫描
- [x] W 任务栏图标上显示进度，右键菜单里有最近播放

**歌词**

- [x] W A 每首歌单独调整歌词时间。现在是所有歌共用一个值
- [x] W A iOS 歌词按 Apple Music 的方式滚动和逐字变亮，对唱分左右，和声另起小字
- [x] W A iOS 唱歌：边放边分离人声，人声音量可调；Selfie Sing 可以录成短片
- [x] W A iOS Selfie Sing 外放录制时的回声消除（三端 `EchoCanceller` NLMS 自适应滤波器 + 开关；iOS 外放切换 `.voiceChat` 调用系统硬件 AEC；Android 使用系统能力）
- [x] W 保存在线找到的歌词。Android 已经会保存，Windows 每次都重新查找

**已知的问题**

- [x] W 用讲述人等辅助工具切换设置里的复选框时，改动不会保存。键盘和鼠标操作正常
- [x] W 播放网络歌曲时按方向键快进，界面可能会停顿

## 第二步：放心地长期使用

- [x] W A 备份和恢复：设置、播放列表、听歌统计放进一个文件，换电脑或换手机时带走
- [x] W A 导入和导出 M3U 播放列表
- [x] W A 智能播放列表，例如“三十天没听过”“评分四星以上”“2000 年以前”
- [x] W A 查找重复的歌曲
- [x] W A 为没有封面的专辑在线查找封面，和在线歌词一样默认关闭
- [x] W A 播放速度，音高不变，适合有声书和练琴
- [x] W A 出错时把原因写进本地日志，由用户自己决定是否发送
- [x] W 全局快捷键。键盘上的媒体键现在已经能用
- [x] W 直接浏览 SMB 共享。现在只能用 `\\服务器\共享` 这样的路径
- [x] A 桌面小部件
- [x] A Android Auto 里浏览曲库

## 第三步：更有意思的功能

- [x] W A 迷你模式：iPod 或 WMP 的小窗口浮在桌面上；手机上是画中画
- [x] W A 听歌年报，用统计页已有的数据生成一张图
- [x] W A 参数均衡器，导入 AutoEq 的耳机校正
- [x] W A 投送到 DLNA 和 Chromecast 设备
- [x] W A 两端同步播放列表、喜欢的歌曲和播放次数，通过用户自己的 WebDAV，不经过我们的服务器
- [x] W A 更多老皮肤（新增 WMP 9 经典银皮肤 `wmp9`）
- [x] W A 可视化效果高清 / 低清画质实时切换（复古低清 / 省性能，支持设置持久化与备份）

- [x] W A iOS 导入流媒体软件下载的普通音频，扫描时认出加密文件并说明原因（不解密）
- [ ] A 在真实手机上核对各软件的下载位置。除 QQ音乐的 `qqmusic/song` 外，其余位置没有可靠来源

## 补齐 ECHO、Salt Player、foobar 2000 的功能

分七个阶段，每个阶段都能单独使用。**i** 是 iOS。八套皮肤的默认外观不变。

**1.13 查询和曲库**

- [x] W A i 标题格式化和按条件查询，用于搜索框、智能播放列表、改名、分组，见[写法](search.md)
- [x] W A i 文件夹、专辑艺术家、作曲、年份、年代视图，可组合的筛选
- [x] W A i 拆分合写的艺术家（可设例外）、不显示的文件夹、最短时长
- [x] W A i 分组、播放列表标签页、播放列表文件夹、多个队列；i 播放列表改名
- [x] W 自定义列和勾选框；A i 改为自定义第二行内容
- [x] W A 歌曲信息页
- [x] i 在 GitHub Actions 上编译和测试
- [ ] i 在真机上看一遍新界面
- [ ] A 在真实手机上看一遍文件夹视图（系统选择器添加的文件夹）

**1.14 音效与播放控制**

- [x] W A i 可排序的音效链：声道、耳机串音、压缩、回声、混响、卷积（导入脉冲响应）、预读限幅，两个均衡器也在链上
- [x] W A i 音效预设，可以指定给输出设备，换设备时自动换用
- [x] W A i 暂停、停止和跳转时淡入淡出，专辑内相接的歌曲不淡化，跳过静音，独立调节音高，音量上限，自动响度平衡
- [x] W A i 片段循环 (A-B)、书签、从上次停下的地方接着播放、播放跟随光标、信号路径
- [x] W SoX 重采样、抖动、PCM 转 DSD64（DoP）。A i 没有：Android 的 FFmpeg 不含 SoX，两个系统都不开放原样输出 DoP 的途径
- [ ] W 在支持 DoP 的解码器上听一遍 PCM 转 DSD，在独占输出上听一遍抖动
- [ ] A i 在真机上试蓝牙和有线耳机切换时的预设，长链的耗电

**1.15 歌词**

- [x] W A i 音译行（TTML 的 `x-roman`，或 LRC 里同一时间的拉丁字母行），和本机生成的读音共用一行、一个开关
- [x] W A i 字号、字体、行距、对齐、模糊、发光可调，默认和以前一样
- [x] W A i 打轴和编辑：逐行或逐字、撤销、整体移动、粘贴纯文本；保存在曲库里优先显示，不改动文件，随备份和 WebDAV 同步
- [x] W A i 导出 `.lrc`；W A 写进歌曲标签。i 已接入，验证状态见第四阶段
- [x] W A i 歌词分享图
- [x] W 任务栏歌词；A 状态栏歌词；A i 把正在唱的一行发给通知、锁屏、蓝牙设备和车机；i 实时活动
- [ ] A 在真实手机上看状态栏歌词的位置（各厂商的状态栏不同）、车机和耳机上的歌词
- [ ] i 侧载签名以后，看实时活动的扩展能不能用
- 更多在线来源走现有插件的歌词接口，没有加新的内置来源

**1.16 文件工具（第四阶段，分支计划编号）**

- [x] W A 八种格式、转换预设、标题格式化、可选标签封面和音效链、CUE 分轨与合并
- [x] W A 自定义标签、脚本、自动编号、从文件名猜标签、ReplayGain 写入、默认关闭的 MusicBrainz 与 AcoustID
- [x] W A 完整性检查、逐位比较、ABX、文件预览、移动与复制撤销、删除确认
- [x] W CD 播放与抓轨代码、重复读取、MusicBrainz Disc ID、模拟光驱测试
- [x] i 上述非光驱功能、歌词写入标签，以及 APE、WavPack、DSD、tracker 等格式由 FFmpeg 播放；构建、测试、安装包和模拟器截图已通过
- [ ] 真机验证 Android 文档提供程序、iOS 授权文件夹、移动端编码和盲听、实际 CD 光驱及真实账号声纹查询

详见[文件工具](wiki/file-tools.md)。

**1.17 界面功能（第五阶段，分支计划编号）**

- [x] W A i 音频仪表（VU 与峰值表、48 段频谱、声谱图、组合仪表）与波形进度条，配色跟随当前皮肤，默认关闭
- [x] W A i WMP 系列皮肤面板布局编辑（显隐、停靠位置、上下排序、恢复默认），默认布局与原版一致
- [x] W A i 可选外观（封面自动取色、自定义背景图与透明度/模糊、自定义字体、深色模式、沉浸播放、低配置模式），默认全部关闭
- [x] W 任务栏播放器（可点击迷你控制条，与任务栏歌词自动错开）与命令面板（`Ctrl+Shift+P`）
- [x] A 歌曲长按菜单管理（显示/隐藏、排序、恢复默认）与耳机按键设置（单击/双击/三击/长按）
- [ ] iOS 第五阶段待推送 GitHub Actions macOS CI 跑通 `swift test`、无签名 IPA 构建与模拟器截图
- [ ] 真机验证 Android 线控/蓝牙耳机按键自定义、多显示器任务栏播放器、实时音频波形解码性能

**以后**

- [x] 1.18 网络电台、播客、更多网络曲库、UPnP、遥控和共享（已完成本地实现，详见文末「阶段六」）
- [x] 1.19 VST3（W）、AUv3（i）、自有 USB 驱动（A）、压缩包内播放等（已完成代码实现，详见文末「阶段七」）

## 插件接口以后要加的

接口只增加，不修改，现在写的插件以后继续可用。

- [x] 封面来源，和歌词来源的写法一样
- [x] 皮肤配色：用 JSON 改现有皮肤的颜色和背景
- [x] 自己写着色器的可视化效果。难点是出错的着色器不能拖垮播放器
- [x] 读取曲库：按条件找歌、建立播放列表。安装时要单独请用户同意
- [x] 定时器，用于定期同步
- [x] 插件列表，可以在播放器里浏览和更新
- [x] 插件文档的英文版

暂时不做音频处理插件：脚本的速度跟不上，出错时还会发出很大的噪音。

## 仓库

- [x] 选择许可证。已选用 MIT + NO CLAUDE License（MITNC-1.0，保留源码、排除 Anthropic/Claude 及其关联方），见根目录 `LICENSE`
- [x] 英文 README
- [x] 在 GitHub Actions 上自动运行测试
- [x] W A 本地听歌统计增强：多时间范围（7 天、30 天、90 天、今年、全部）、曲目/艺术家/活跃天数概览与流派排行
- [x] W A 内置 Last.fm 听歌记录与统计（默认关闭，离线队列补发，API Secret / Session Key 加密保存）
- [ ] Last.fm 用真实账号登录、记录并拉取统计一次
- [ ] 在真实硬件上验证 ASIO、USB 比特完美、DoP，以及手机上的蓝牙、锁屏和耗电

## iOS 客户端（v1.9 全功能对齐）

- [x] 新增原生 Swift/SwiftUI iOS 工程（`ios/`，iOS 17.0+，兼容 iOS 27.4 / iPhone 12 `arm64e`）：`OldPlayerCore` SwiftPM 内核包（SQLite v3、CUE/编码/歌词/DSP/响度/FFT/队列，附带对齐 `shared/testdata/core.json` 的测试）、`AVAudioEngine` 播放（10 段 EQ/变速/无缝/后台锁屏）、纯代码怀旧皮肤（含 Cover Flow 3D 双面翻转）、Metal 可视化（高清/低清与暂停冻结）、中英双语设置与本地统计
- [x] GitHub Actions macOS 云端构建工作流（`.github/workflows/ios.yml`），产出无签名 `.ipa` 供 Windows 侧载
- [x] `v1.8` 已通过 Sideloadly 侧载到 iPhone 12（iOS 27.4 / `24D5036h`）并完成自动真机检查：0 份崩溃日志、`library.db` v3 WAL 就绪、推送 9 个音频样本与 LRC/CUE、DVT 冷启动并截图验证
- [x] 阶段二功能对齐：智能播放列表、备份/恢复（`oldplayer-backup` v1）、M3U 导入导出、重复歌曲查找、听歌年报（含图片分享）、AutoEq 参数均衡器、WebDAV/Subsonic 网络曲库（Keychain + 1024 MB LRU 缓存）、WebDAV 跨设备同步、Last.fm（默认关闭 + 离线队列）、JavaScriptCore 插件系统（`api: 1`）与本地错误日志
- [x] 阶段三 / v1.9 全功能对齐：全部 8 套纯代码皮肤（`iphone`/`ipod`/`wmp9`/`wmp10`/`wmp11`/`wmp12`/`winamp`/`zune` + 插件主题配色）、双卡座 Crossfade 交叉淡入淡出与 ReplayGain 前级增益、EBU R128 曲库响度扫描、在线封面（MusicBrainz + Cover Art Archive，默认关闭）、AirPlay 2 与 DLNA/UPnP 局域网投送、官方插件目录浏览安装、GitHub 更新检查、增强多时间范围本地统计、多选批量操作栏、A–Z 索引条与歌曲技术信息页
- [x] iOS 系统媒体库同步与播放（本地已实现，待 macOS CI 构建与真机验证）：支持授权同步 iPhone「音乐」/ Finder / 爱思助手同步曲目及播放列表（`media://item/<persistentID>`）；非 DRM 本地曲目走 `AVAudioEngine` 保留全部音效与可视化，受保护 Apple Music / iCloud 曲目自动回退系统音乐引擎播放（默认关闭，云端曲目默认关闭）
- [x] 移动端车载界面（CarPlay / CarLife，Windows 端无车载投屏场景故不涉及）：
  - iOS：原生 Apple CarPlay（`CarPlayBrowser` + `CarPlaySceneDelegate` 4 标签模板 + `CPNowPlayingTemplate` 喜欢/随机/循环与队列联动 + `Info.plist` 场景清单 + `OldPlayer.carplay.entitlements`）及应用内驾驶安全车载大屏模式（`CarModeView`）
  - Android：增强 `AutoBrowser` 与 `PlaybackService`（封面缩略图缓存、语音搜索 `resolveSearchQueue`、CarLife/Auto/HiCar 媒体类型与喜欢/随机/循环自定义按钮）、Manifest 车载兼容声明（`resizeableActivity`、`com.baidu.carlife.media_support`、`android.car.app.car_compatibility`）、`CarMode.kt` 大按钮高对比度车载大屏界面（含 `UI_MODE_TYPE_CAR` 自动切换开关）
- [x] W A I 歌词读音行（本机生成）与翻译行，各自可以开关
- [x] W A I 智能过渡：按节拍、和声和人声接歌
- [x] A I 车载界面重新设计，随 8 套皮肤变化，连接车机自动打开；CarPlay 首页改为封面架
- [ ] 用耳朵评判智能过渡（各种曲风、手机上的耗电），并在真机上核对读音
- [ ] 在真车 CarPlay（需 `com.apple.developer.carplay-audio` 签名证书或 Xcode CarPlay 模拟器）与真实百度 CarLife / Android Auto 车机上实测
- [ ] 在 iPhone 12 真机屏幕上逐项点测 `v1.9` 的音频播放、系统媒体库同步播放、锁屏后台、Metal 可视化、Cover Flow 翻转、AirPlay 2/DLNA、Last.fm 与插件

## 阶段六（1.18 联网与互联，全部默认关闭）

- [x] W A I 网络电台（PLS/M3U 导入、ICY `StreamTitle` 解析）与播客订阅（RSS 2.0 / Atom），列表本地保存、点击播放后才连接
- [x] W A I 扩展媒体源：Jellyfin / Emby（`Items` 解析与直连播放，iOS 为解析器）、FTP（Windows 纯 BCL 被动模式；Android/iOS 为解析器）、SFTP（SSH-2.0 握手校验）
- [x] W A I UPnP / DLNA 媒体服务器（DIDL-Lite 解析；Windows 含 SSDP 发现与浏览对话框）及 MediaRenderer 接收端开关（Windows 含 `UpnpRendererHost`）
- [x] W A I 局域网网页遥控与可选曲库共享（`LanAuth` 6 位配对码、令牌验证、默认不共享曲库；Windows 含 `LanRemoteServer` 与 `LanLinkClient`）
- [x] W A I 内置 ListenBrainz 听歌记录（默认关闭，离线队列补发，Token 分别用 DPAPI / AndroidKeyStore / Keychain 加密保存）
- [x] W Discord 正在播放状态（仅本机 named pipe IPC，默认关闭）
- [x] W 扩展命令行控制（`--do=`、`--volume=`、`--speed=`、`--url=`、`--status-file=`）
- [ ] macOS CI 编译与运行 iOS 阶段五 / 阶段六（`UiFeaturesTests`、`NetworkConnectTests` 与 `.ipa` 构建）
- [ ] 真实设备与真实服务实测：UPnP/DLNA/Chromecast 媒体服务器与接收端、局域网双机遥控/共享、ListenBrainz 真实账号、Discord 客户端 IPC、真实 Jellyfin/Emby/FTP/SFTP 服务器与电台/播客流

## 阶段七（1.19 音频扩展、压缩包直接播放与 Selfie Sing 回声消除）

- [x] W A I Selfie Sing 回声消除：三端 `EchoCanceller`（NLMS 自适应 FIR、双讲保护与权重限幅）及 `TakeMixer.EchoCancellation`（单测默认关，录音开关默认开）；iOS 外放同步启用 `AVAudioSession.Mode.voiceChat`
- [x] W A I 压缩包内直接播放（`.zip` / `.tar` / `.tar.gz` / `.tgz`，`arc://` 安全 URI，拦截路径穿越与 `__MACOSX`）；Windows 接入扫描/播放/封面/歌词/拖拽，Android 接入 `SongFiles` / `LibraryScanner`
- [x] W VST3 插件宿主：`Vst3Scanner`（`moduleinfo.json` + PE `0x8664` 架构检查）、`Vst3Effect`（安全直通回退）、`EffectKind.Vst3`、`Vst3Dialog`（本机实测发现 12 个 64 位 VST3 插件）
- [x] A 自有 USB 音频驱动（UAC1/UAC2）：`usb_audio.cpp`（Linux `usbdevice_fs` 等时 URB JNI）、`UsbAudioDriver.kt`（描述符解析与 16/24/32-bit 位精确打包）、`OutputMode.UsbDirect` 与 `UsbDacPage`
- [x] I AUv3 效果插件宿主：`AuV3Spec.swift`、`AuV3Host.swift`、`AuV3PluginsView`
- [ ] macOS CI 编译与运行 iOS 阶段五 / 阶段六 / 阶段七（`UiFeaturesTests`、`NetworkConnectTests`、`Stage7Tests` 与 `.ipa` 构建）
- [ ] 真实硬件实测：Android 自有 USB DAC 驱动与等时传输、Windows/iOS Selfie Sing 外放回声消除听感、真实压缩包大文件流畅度、真实 VST3/AUv3 插件效果

## 不打算做

- 解密音乐平台的加密缓存
- 内置在线音乐或下载
- 账号、广告、使用情况统计
