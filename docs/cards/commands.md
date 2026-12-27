---
id: commands
title: 构建、测试、调试命令
when: 需要构建、运行测试、看界面或操作设备
files: [env.sh, native, windows/OldPlayer.App/App.xaml.cs, android/app/src/debug/java/com/oldplayer/app/TestReceiver.kt]
verified: e85faa1
---

全部在 Git Bash 里运行，每个新终端先执行：

```bash
cd "/f/old player" && source env.sh
G="gradle --no-daemon --max-workers=2 -Pkotlin.compiler.execution.strategy=in-process"
```

## 测试

```bash
dotnet test windows/OldPlayer.Tests -m:1 -nodeReuse:false             # 178 项，约 20–90 秒
(cd android && $G :core:testDebugUnitTest)                            # 72 项，SmbTest 跳过，约 1.5 分钟
```

- 只跑一部分：`--filter PluginTests`；`--tests "*PluginTest"`。
- Gradle 没有改动时不会真跑，加 `--rerun`。
- `dotnet test` 的输出语言跟随系统，不要用英文关键字判断结果，看退出码。

## 构建

```bash
dotnet build windows/OldPlayer.App
(cd android && $G :app:assembleDebug)
```

## 看界面

- Windows：`OldPlayer.exe --skin=ipod --page=now --section=Albums --viz=scope --do=next`，对正在运行的实例也有效。
  - 自动化时设 `OLDPLAYER_NO_FOCUS=1`，不抢键盘焦点。
  - Debug 版另有 `--dialog=<设置页序号|tag|tags|rename|gain>`、`--pose=`、`--output=`、`--desktop=on|off`、`--sing=on|off|0.4`、`--selfie=on|stage|record`（后两个不碰摄像头和麦克风），以及 `--search=`、`--filter=on|off`、`--group=<标题格式>`、`--open=<分组名>`、`--dialog=info|rules|smart`。
  - 设 `OLDPLAYER_INSTANCE=-名字` 可以同时运行另一个实例，不打扰用户正在用的播放器。
- Android 不需要设备：`$G :app:testDebugUnitTest --tests "*PhoneShots"`（另有 `PageShots`、`SingAndKaraokeShots`、`TurnedShots`、`TabletShots`、`LibraryPhoneShots`、`LibraryTabletShots`），图片在 `F:/oldplayer-tools/shots/android`。画不出可视化。
- 可视化：`dotnet run --project windows/VizShots -- shared windows/ffmpeg <歌曲> <秒> <输出文件夹> [预设 id…]`。

## 设备（Debug 版）

```bash
adb shell am broadcast -n com.oldplayer.app/.TestReceiver --es do NAME --es arg TEXT
adb shell run-as com.oldplayer.app cat files/test/NAME.txt
```

NAME：`decode play library output crossfade pause resume next stop seek scan add remove skin viz plugin turn update install lang window sing selfie status`（`selfie` 默认不开摄像头，参数 `camera` 才开：模拟器的摄像头是电脑的）

## 规则

- 不要写入 `F:\android\sdk` 和 `F:\android\gradle`，它们与其他项目共用。
- 不要用 `gradle --stop`、`adb kill-server`，也不要按名字结束进程，可能影响用户的其他工作。只结束自己启动的进程。
- 用户的真实手机：安装 APK 前先告诉用户。
- C 盘空间紧张。缓存和临时文件都由 `env.sh` 指到 F 盘，不要绕过它。
- 本机的 `F:\oldplayer-tools\scripts` 有现成的辅助脚本（`gr.sh`、`shots.sh`、`op.sh`、`emu.sh`、`phone.sh`），不在仓库里，用之前先读一遍。
