# 网络曲库

[← 目录](README.md)

## 三种来源

| 来源 | Windows | Android |
|---|---|---|
| WebDAV | `WebDavSource` | `WebDavSource` |
| Subsonic / Navidrome | `SubsonicSource` | `SubsonicSource` |
| SMB | 不需要单独实现：`\\服务器\共享` 当作普通文件夹添加 | `SmbSource`，用 smbj 库 |

它们都实现同一个接口（Windows 是 `IMediaSource`，Android 是 `MediaSource`）：测试连接、列出歌曲、打开歌曲、取封面、取歌词。

歌曲在数据库里的 uri 是 `src://{曲库 id}/{路径}`。播放器看到 `src://` 就去找对应的曲库，其余部分和本地歌曲走同一条路。

## 读标签

WebDAV 和 SMB 只是文件夹，标签要从文件里读。读标签只需要文件的一小部分，所以扫描时按块请求，不下载整首歌。Subsonic 服务器自己有曲库，直接用它给出的信息。

扫描时遇到网络错误的歌曲仍会加入曲库，先用文件名当标题，并且不记录指纹，下次扫描会再试一次。

连不上的服务器不影响其他来源，它的歌曲也会留在曲库里。

## 边下边播

`HttpRangeStream`（Android 是 `RangeStream`）让解码器像读本地文件一样读网络文件：

```mermaid
flowchart LR
  A["解码器要第 N 字节"] --> B["算出在第几块<br/>每块 256 KB"]
  B --> C{"磁盘缓存里有？"}
  C -- 有 --> D["直接返回"]
  C -- 没有 --> E["用 Range 请求这一块"]
  B --> G["同时提前请求后面 4 块"]
  E --> F["写入缓存"] --> D
```

- **失败会重试**，每块最多 3 次。服务器明确拒绝时（密码错误、文件不存在）不重试。
- **服务器不支持 Range** 时，整首下载一次，之后的跳转都从缓存读。
- **随时可以取消**。切歌时，正在等网络的读取会马上放手。
- **扫描标签时** 只用内存，不写磁盘缓存。

Android 的 SMB 不走这条路：`SmbStream` 直接从共享里按块读取，不写磁盘缓存。

### 缓存文件

每首歌有两个文件：`.dat` 是内容，用稀疏文件保存，没下载的部分不占空间；`.map` 第一行是服务器上文件的版本（长度加 ETag 或修改时间），后面是已经下载的块号。版本变了，缓存就作废。

缓存总量有上限，Windows 默认 2 GB，Android 默认 1 GB，超出时从最久没听的开始删。Windows 在退出时清理，Android 在启动时清理。

## 密码

密码不以明文保存：Windows 用 DPAPI 加密，绑定当前用户；Android 用系统密钥库里的 AES-GCM 密钥。插件里类型为 `secret` 的设置也用同样的方法。

因此把设置文件拷到另一台电脑后，密码要重新输入。

## 明文 HTTP

家里的音乐服务器很少有证书，所以网络曲库允许使用 `http://`。插件不同，默认只能访问 `https://`，见[插件系统](plugin-runtime.md)。

## 什么时候会访问服务器

- 播放、取封面、取歌词时。
- 手动扫描时。
- Windows 启动时的自动扫描也会读取服务器，前提是添加过至少一个本地文件夹。Android 的自动扫描不会，因为当时可能在用移动数据。

**来源**：[Sources.cs](../../windows/OldPlayer.Core/Sources/Sources.cs)、[HttpRangeStream.cs](../../windows/OldPlayer.Core/Sources/HttpRangeStream.cs)、[Sources.kt](../../android/core/src/main/java/com/oldplayer/core/sources/Sources.kt)、[RangeStream.kt](../../android/core/src/main/java/com/oldplayer/core/sources/RangeStream.kt)、[SmbSource.kt](../../android/core/src/main/java/com/oldplayer/core/sources/SmbSource.kt)、[SourceBook.kt](../../android/core/src/main/java/com/oldplayer/core/sources/SourceBook.kt)
