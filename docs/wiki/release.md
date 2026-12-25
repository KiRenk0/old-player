# 打包、发布与更新

[← 目录](README.md)

## 出一个版本

```mermaid
flowchart LR
  A["改 VERSION"] --> B["跑两端测试"]
  B --> C["提交并推送到 main"]
  C --> D["native/package.sh"]
  D --> E["试用 dist/ 里的包"]
  E --> F["native/release.sh 说明.md"]
```

```bash
source env.sh
native/package.sh                # 两个都打；也可以只写 windows 或 android
native/release.sh 说明.md        # 创建 GitHub Release
```

- **版本号只写在 `VERSION`**，形如 `1.1` 或 `1.1.2`。Android 的 `versionCode` 由它算出：主版本 × 10000 + 次版本 × 100 + 修订号，所以次版本和修订号都不能超过 99。
- `release.sh` 会检查：工作区干净、当前提交就是 `origin/main`、`dist/` 里两个文件都在。
- 更换第三方库之后，运行 `native/make-licences.py` 重新生成 `shared/licences.txt`。

## 产物

| 文件 | 内容 |
|---|---|
| `dist/OldPlayer-<版本>-win-x64.zip` | 自带 .NET，解压即用。不做裁剪，因为 WPF 大量使用反射 |
| `dist/OldPlayer-<版本>.apk` | 用固定密钥签名 |

**文件名的结尾不能改。** 应用内更新靠 `-win-x64.zip` 和 `.apk` 找到自己的文件，改了以后老版本就收不到更新。

## 签名密钥

APK 的密钥在 `F:\oldplayer-tools\signing`，不在仓库里。第一次打包时如果没有，`package.sh` 会生成新的。

> **丢失密钥就无法给已安装的应用升级**，用户只能卸载重装，曲库数据和听歌记录也会丢失。请另外备份这个文件夹，但不要提交到仓库。

## 应用内更新

只有用户点了“检查更新”才会访问 GitHub。

1. 查询最新的 Release，比较版本号。
2. 找到对应的文件，并要求 GitHub 提供它的 SHA-256。没有校验值就拒绝更新。
3. 下载，核对大小和校验值。

之后两端不同：

**Windows** 解压到程序目录的 `update/new`，启动**新版本**，让它来替换旧文件：等旧进程退出，把旧文件逐个移到 `update/old`，再复制新文件。中途出错就全部还原。用户的 `data` 文件夹不在安装包里，所以不会受影响。替换完成后重新启动，并清理 `update`。

**Android** 把 APK 交给系统安装器。系统检查签名是否一致，并请用户确认。

### 测试更新

Android 可以构建一个版本号较低的包，装好后点“检查更新”：

```bash
cd android
gradle --no-daemon --max-workers=2 -Pkotlin.compiler.execution.strategy=in-process -Pop.version=0.9 :app:assembleRelease
```

要用 Release 包测试完整流程，因为它和正式版的签名相同。Debug 包的签名不同，系统会在最后一步拒绝安装。

**来源**：[package.sh](../../native/package.sh)、[release.sh](../../native/release.sh)、[Updates.cs](../../windows/OldPlayer.Core/Updates.cs)、[Updater.cs](../../windows/OldPlayer.App/Services/Updater.cs)、[Updates.kt](../../android/core/src/main/java/com/oldplayer/core/Updates.kt)、[Updater.kt](../../android/app/src/main/java/com/oldplayer/app/ui/Updater.kt)、[app/build.gradle.kts](../../android/app/build.gradle.kts)
