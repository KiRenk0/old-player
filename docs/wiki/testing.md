# 测试与调试

[← 目录](README.md)

## 自动测试

2026-12-25 在提交 `e85faa1` 上的结果：

| | 数量 | 结果 | 用时 |
|---|---|---|---|
| Windows（`OldPlayer.Tests`） | 130 | 全部通过 | 约 1.5 分钟 |
| Android（`:core:testDebugUnitTest`） | 32 | 31 通过，1 跳过（`SmbTest` 需要服务器） | 约 40 秒 |

命令见[快速上手](getting-started.md#运行测试)。Gradle 在代码没有变化时不会真正运行测试，需要重跑时在末尾加 `--rerun`。

### 测试了什么

| 内容 | Windows | Android |
|---|---|---|
| 各种格式的解码、跳转 | `DecoderTests` | 设备上用 `TestReceiver` 的 `decode` |
| 无缝、淡化、队列变化、坏文件 | `EngineTests` | `EngineTest` |
| 歌词、CUE、编码 | `TextTests`、`SharedDataTests` | `SharedDataTest` |
| 均衡器、限幅、响度 | `LoudnessTests`、`SharedDataTests` | `SharedDataTest` |
| 网络曲库 | `NetworkTests` + `TestServer` | `SourcesTest`、`SmbTest` |
| 插件 | `PluginTests` | `PluginTest` |
| 更新 | `UpdateTests` | `UpdatesTest` |

引擎测试用假声卡代替真设备，所以能逐个样本比较，不受电脑声音设置影响。

### 测试样本从哪里来

Windows 测试读取 `F:\oldplayer-tools\samples`，Android 的单元测试不需要。

| 样本 | 来源 |
|---|---|
| `s.*`、`ref.wav`、`gap*` | `native/make-samples.sh` 合成 |
| `fate-*`（APE、TAK、WMA 无损、Musepack） | `native/fetch-tools.sh` 从 FFmpeg 的测试套件下载 |
| `tracker.mod` | 仓库外的 `F:\oldplayer-tools\scripts\makemod.py` |
| `lyr/song.flac`、`lyr/song.lrc` | 手工放进去的一首歌（27 MB）和它的歌词，来源没有记录；如果是商业录音，就不能入库 |

最后两行在仓库里没有办法重新生成，所以**全新的环境目前跑不过全部 Windows 测试**：`DecoderTests` 的 tracker 一项和 `NetworkTests` 会缺文件。换电脑时要把这几个文件一起带走；接入 CI 之前，要先用合成的样本代替它们。

### 两端共用的标准答案

`shared/testdata/core.json` 由 Windows 版计算，Android 版核对。有意改变算法时：

```bash
source env.sh
OP_WRITE_TESTDATA=1 dotnet test windows/OldPlayer.Tests -m:1 -nodeReuse:false --filter SharedDataTests
git diff shared/testdata/core.json
```

先确认 diff 里只有预期的变化，再去改 Android 端。

### SMB 测试

需要一个指向本地文件夹的共享：

```bash
export OLDPLAYER_SMB="smb://服务器:端口/共享|用户|密码|本地文件夹"
```

## 看界面

### Android 皮肤截图，不需要手机

`SkinShots.kt` 用 Robolectric 在电脑上画出每套皮肤，输出到 `F:/oldplayer-tools/shots/android`：

```bash
source env.sh
cd android
gradle --no-daemon --max-workers=2 -Pkotlin.compiler.execution.strategy=in-process :app:testDebugUnitTest --tests "*PhoneShots"
```

共四组：`PhoneShots`（手机）、`PageShots`（设置等页面）、`TurnedShots`（横屏）、`TabletShots`（平板）。它们只生成图片，不比较，需要人来看。可视化画面不在其中，因为电脑上没有 EGL 环境。

### 可视化对照图

`windows/VizShots` 把每个预设在一首歌的几个时刻画成一张图：

```bash
dotnet run --project windows/VizShots -- shared windows/ffmpeg "<歌曲>" <开始秒数> <输出文件夹> [预设 id …]
```

### Windows 界面

用[命令行参数](getting-started.md#命令行参数)切到要看的皮肤和页面，再截图。设置环境变量 `OLDPLAYER_NO_FOCUS=1` 后，窗口不会抢走键盘焦点。

## 在 Android 设备上调试

Debug 版带有 `TestReceiver`，可以用 adb 直接下命令，不用在屏幕上点：

```bash
adb shell am broadcast -n com.oldplayer.app/.TestReceiver --es do status
adb shell run-as com.oldplayer.app cat files/test/status.txt
```

每个命令的回答写在 `files/test/<命令>.txt`。

| 类别 | 命令（`--es do`） | 参数（`--es arg`） |
|---|---|---|
| 播放 | `play`、`library`、`pause`、`resume`、`next`、`stop`、`seek` | 样本文件名、搜索词、秒数 |
| 声音 | `output`、`crossfade`、`decode` | `Standard` / `Source` / `BitPerfect`、秒数 |
| 曲库 | `scan`、`add`、`remove` | `add` 用 `类型\|名称\|地址\|用户\|密码` |
| 界面 | `skin`、`viz`、`window`、`turn`、`lang` | id、页面名、`0` 横屏或 `1` 竖屏、`zh` / `en` |
| 其他 | `plugin`、`update`、`install`、`status` | 缓存目录里的文件名 |

这个入口只在 Debug 版里存在，发布版没有。

## 日志

- Windows 的崩溃信息写在数据目录的 `error.log`。
- 插件的日志在“设置 → 插件”里查看。

**来源**：[OldPlayer.Tests/](../../windows/OldPlayer.Tests)、[core/src/test/](../../android/core/src/test/java/com/oldplayer/core)、[SkinShots.kt](../../android/app/src/test/java/com/oldplayer/app/SkinShots.kt)、[TestReceiver.kt](../../android/app/src/debug/java/com/oldplayer/app/TestReceiver.kt)、[VizShots](../../windows/VizShots/Program.cs)
