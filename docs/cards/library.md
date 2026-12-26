---
id: library
title: 曲库、扫描、标签
when: 改数据库、扫描、标签编辑、改名、CUE、统计
files: [windows/OldPlayer.Core/Library, android/core/src/main/java/com/oldplayer/core/library]
verified: e85faa1
---

## 事实

- 表：`tracks`、`playlists`、`smart_playlists`、`playlist_items`、`history`，两端相同。`tracks` 唯一键 `(uri, cue_start_ms)`，普通歌曲的 `cue_start_ms` 是 0。
- `uri`：本地路径；Android 还有 `content:`；网络歌曲是 `src://{id}/{path}`。
- 指纹 = 大小 + 修改时间，CUE 计入对应音频的指纹。大小和时间写 0 表示下次扫描再读。
- `rating` 和 `added_at` 均有界面入口：两端都支持星级评分、“我喜欢的”（评分 ≥ 4）、“最近添加”和列表排序。
- 响度只写数据库，不写文件。目标 −18 LUFS。
- `StreamingDownloads`（三端）认识流媒体软件的加密扩展名和文件夹名，答案在 `shared/testdata/streaming.json`。扫描只统计加密文件（`ScanResult` 的 `Locked` / `locked`），不读取、不解密、不进数据库。下载位置只是候选：Windows 要真的找到歌曲、并且不是程序目录才列出，Android 只用来决定文件夹选择器从哪里打开。
- `history` 是统计和“最近播放”的唯一来源。`LocalStats` 在内存里按时间范围（7 天、30 天、90 天、今年、全部）汇总曲目/艺术家/活跃天数与流派排行。

## 不变式

- `Upsert` 必须保留 id、`play_count`、`last_played_at`、`rating`、`lyric_offset_ms` 和测量的响度。
- 移除歌曲之前，确认它所在的文件夹当前能访问，否则不移除。
- 写标签的顺序：复制 → 改副本 → 用解码器验证（时长差 ≤ 0.5 秒且能读出样本）→ 替换。
- Android 替换前先写 `.for` 记录，完成后删除；`recover()` 在启动时续写。
- 网络歌曲和 CUE 分轨不能编辑、不能改名。
- Android 11+ 改文件前，先经过 `Ui.mayWrite` 取得用户同意。

## 怎样加一列

数据库当前版本是 **3**（v2 新增了 `lyric_offset_ms`，v3 新增了 `smart_playlists` 表）：

1. Windows 在 `LibraryDb.Migrate()` 里检查 `PRAGMA user_version`，用 `PRAGMA table_info(tracks)` 判断列是否已存在，执行 `ALTER TABLE` 后更新 `PRAGMA user_version`。
2. Android 提高 `SQLiteOpenHelper` 版本号并在 `onUpgrade` 里执行 `ALTER TABLE`。
3. 更新两端的 `Track`、读取和 `Upsert`（用户元数据列不要放进 `Upsert` 更新列表）。
4. 用旧数据库文件测试升级（见 `EngineTests.cs` 和 `LibraryDbUpgradeTest.kt`），确认播放次数、评分和播放列表还在。

## 检查

`LibraryTests` 类（在 `EngineTests.cs` 里）、`TextTests.cs`、`SharedDataTest.kt`、`LibraryDbUpgradeTest.kt`、`StreamingTests.cs` / `StreamingTest.kt` / `StreamingTests.swift`。Android 的扫描和标签写入没有单元测试，要在设备上试 MP3、FLAC、M4A、OGG。
