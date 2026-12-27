# 快速上手

[← 目录](README.md)

## 先知道三件事

1. **所有命令都在 Windows 的 Git Bash 里运行**，并且先 `source env.sh`。它只影响当前终端，不改系统设置。
2. **工具链和缓存都放在仓库外面**，默认是 `F:\oldplayer-tools`。这个路径不能有空格，因为 NDK 和 FFmpeg 的编译脚本不支持。换位置时改 `env.sh`，还要设置环境变量 `OP_TOOLS_WIN`（见下）。
3. **Android SDK 和 Gradle 本体与其他项目共用**（`F:\android\sdk`、`F:\android\gradle`），当作只读。构建时不会自动下载 SDK 组件。

### 路径在哪里设置

| 变量 | 由谁读取 | 默认值 |
|---|---|---|
| `OP_ROOT`、`OP_TOOLS` | `native/` 下的脚本 | 写在 `env.sh` 里 |
| `OP_TOOLS_WIN` | 两端的测试、Android 的 Gradle 脚本 | 没有设置时用 `F:/oldplayer-tools` |
| `ANDROID_HOME`、`GRADLE_USER_HOME` | Gradle | 写在 `env.sh` 里 |

`env.sh` 不会设置 `OP_TOOLS_WIN`。如果把工具目录搬走，两处都要改，否则测试找不到样本，APK 也找不到签名密钥。

## 第一次搭环境

```bash
cd "/f/old player"
source env.sh
native/fetch-tools.sh             # 下载并校验工具链
native/copy-ffmpeg.sh             # 把 4 个 FFmpeg DLL 放进 windows/ffmpeg/
native/build-ffmpeg-android.sh    # 编译 Android 版 FFmpeg，使用 MSYS2 MINGW64、gcc 和 make
native/make-samples.sh            # 生成测试用的音频样本
```

- `fetch-tools.sh` 下载的都是固定版本。MSYS2、libopenmpt、Windows 版 FFmpeg、NDK 和 CMake 会核对校验值，.NET SDK 和 FFmpeg 源码包目前不核对。
- `make-samples.sh` 和 `DecoderTests.cs` 里写死了一个本机 ffmpeg 程序的路径（`F:\ffmpeg-2026-07-27-…`），在别的电脑上要先改。
- 有几个测试样本没有脚本能生成，换电脑时要从旧环境复制，见[测试与调试](testing.md#测试样本从哪里来)。
- 移动端的 `native/codecs.sh` 按固定校验和获取编码库和 Chromaprint。iOS 在 Mac 上先运行 `bash native/build-media-ios.sh`，见 [iOS 卡片](../cards/ios.md)。
- 只做 Windows 版时可以跳过 `build-ffmpeg-android.sh`。

## 日常构建与运行

**Windows**

```bash
source env.sh
dotnet build windows/OldPlayer.App
"windows/OldPlayer.App/bin/Debug/net10.0-windows10.0.19041.0/OldPlayer.exe"
```

程序是单实例的：已经有一个在运行时，新启动的进程会把参数交给它，然后退出。设置和曲库放在程序旁边的 `data/`，所以 Debug 版有自己独立的曲库；那个目录不可写时，改放 `%LOCALAPPDATA%\OldPlayer`。

**Android**

```bash
source env.sh
cd android
gradle --no-daemon --max-workers=2 -Pkotlin.compiler.execution.strategy=in-process :app:assembleDebug
```

仓库里没有 `gradlew`，用的是 `env.sh` 加进 `PATH` 的 Gradle。后面几个参数用来限制内存占用，和 `native/package.sh` 里的写法一致。

## 运行测试

```bash
source env.sh
dotnet test windows/OldPlayer.Tests -m:1 -nodeReuse:false

cd android
gradle --no-daemon --max-workers=2 -Pkotlin.compiler.execution.strategy=in-process :core:testDebugUnitTest
```

测试的内容和当前基线见[测试与调试](testing.md)。

## 命令行参数

Windows 版可以用参数切换界面，对正在运行的实例同样有效，调试时很方便：

| 参数 | 作用 |
|---|---|
| `--skin=wmp10\|wmp11\|wmp12\|iphone\|ipod` | 切换皮肤 |
| `--viz=<预设 id>` | 切换可视化效果 |
| `--page=now\|library\|lyrics` | WMP 皮肤的主区域 |
| `--section=Albums\|Songs\|Stats\|…` | 曲库分类，取值是 `Section` 枚举的名字 |
| `--seek=<秒>` | 跳到某个位置 |
| `--do=play\|next\|previous\|stop\|back` | 执行一个操作 |
| `--lang=zh\|en` | 界面语言，只在启动时有效 |
| 不带 `--` 的路径 | 打开这些音乐文件 |

Debug 版还有 `--output=`、`--desktop=`、`--pose=`、`--dialog=`，见 `App.xaml.cs` 的 `ApplyOption`。

**来源**：[env.sh](../../env.sh)、[native/](../../native)、[App.xaml.cs](../../windows/OldPlayer.App/App.xaml.cs)、[Settings.cs](../../windows/OldPlayer.App/Services/Settings.cs)、[app/build.gradle.kts](../../android/app/build.gradle.kts)
