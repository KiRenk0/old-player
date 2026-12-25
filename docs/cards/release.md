---
id: release
title: 打包、发布、更新
when: 改版本号、打包脚本、更新流程，或发布新版本
files: [VERSION, native/package.sh, native/release.sh, windows/OldPlayer.Core/Updates.cs, windows/OldPlayer.App/Services/Updater.cs, android/core/src/main/java/com/oldplayer/core/Updates.kt, android/app/src/main/java/com/oldplayer/app/ui/Updater.kt]
verified: e85faa1
---

## 事实

- 版本号只在 `VERSION`。`versionCode` = 主×10000 + 次×100 + 修订。
- `package.sh [windows] [windows-setup] [android] [plugins]` → `dist/OldPlayer-<v>-win-x64.zip`（便携版）、`dist/OldPlayer-<v>-win-x64-setup.exe`（Inno Setup 安装版，写入 `.installed` 标记使数据落在 `%LocalAppData%\OldPlayer`）、`.apk` 和 `dist/plugin-<id>.zip`。
- `release.sh 说明.md` 要求：工作区干净、HEAD 等于 `origin/main`、安装包和示例插件 zip 都在。然后用 `gh release create` 一并发布。
- 客户端查询 GitHub 最新 Release，按结尾 `-win-x64.zip` / `.apk` 选文件，必须有 `sha256:` digest。
- Windows 由解压出来的新版本执行替换（`--install-to=`、`--after=`），失败全部还原。`data/` 不受影响。

## 不变式

- **发布是对外操作，只在用户明确要求时执行 `release.sh`。**
- 不改产物文件名的结尾，否则老版本收不到更新。
- 不裁剪 Windows 版（WPF 依赖反射）。
- 签名密钥在 `F:\oldplayer-tools\signing`，不提交、不外传、不重新生成。
- Windows 包里不能有 `data/`，脚本会检查。
- 次版本和修订号不超过 99。

## 步骤

改 `VERSION` → 两端测试 → 提交、推送、合并到 `main` → `package.sh` → 试用两个包 → `release.sh`。
