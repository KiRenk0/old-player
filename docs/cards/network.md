---
id: network
title: 网络曲库和缓存
when: 改 WebDAV、Subsonic、SMB、分块下载、密码保存
files: [windows/OldPlayer.Core/Sources, android/core/src/main/java/com/oldplayer/core/sources]
verified: e85faa1
---

## 事实

- 接口：Windows `IMediaSource`，Android `MediaSource`。Windows 没有 SMB 源。
- `HttpRangeStream` / `RangeStream`：每块 256 KB，尝试 3 次，播放时提前请求 4 块。
- 磁盘缓存：`<哈希>.dat`（稀疏文件）+ `<哈希>.map`（第一行版本，后面是块号）。版本 = 长度 + ETag 或 Last-Modified。
- 扫描读标签时只用内存，不写磁盘。Android 的 SMB 也不用磁盘缓存。
- Android：`Net.pool` 是无上限的线程池；`Net.await` 每 40 毫秒检查一次取消。
- 密码：Windows DPAPI（当前用户），Android AndroidKeyStore AES-GCM。

## 不变式

- 每个会等网络的地方都要能取消，切歌时必须马上放手。
- 服务器明确拒绝（401、403、404 等，Android 是 `RefusedException`）不重试。
- 一个服务器失败：保留它的歌，继续处理其他来源。
- 日志、消息和 `toString()` 里不能出现密码，加密后的也不行。
- 不假设服务器支持 Range。返回 200 时要整首下载并从缓存读。
- Subsonic 出错时也返回 200，正文是 JSON 或 XML，要检查 `Content-Type`。
- Android 的启动扫描不访问服务器。

## 检查

`NetworkTests.cs`（`TestServer.cs` 是内置的假服务器，能模拟断线和不支持 Range）、`SourcesTest.kt`。SMB 需要设置 `OLDPLAYER_SMB`。
