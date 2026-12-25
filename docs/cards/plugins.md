---
id: plugins
title: 插件系统
when: 改插件接口、清单、沙箱、插件界面
files: [shared/plugin-api.js, windows/OldPlayer.Core/Plugins, android/core/src/main/java/com/oldplayer/core/plugins, docs/plugins.md, shared/testdata/plugin]
verified: e85faa1
---

## 事实

- 插件 = zip：`plugin.json`（必须）+ `main.js`（可选）。安装到 `plugins/{id}/`，状态在 `plugins/{id}.json`。
- 引擎：Windows Jint，Android QuickJS。单元测试用 quickjs-kt 的 JVM 版本。
- 桥梁：`__host(name, json)`、`__dispatch(name, data)`、`__answer()`，都传 JSON。
- `__host` 的名字：`log about state control message open http settings load save library.find library.createPlaylist`。
- `__dispatch` 的名字：`describe event lyrics cover timer command`。事件：`track state played`。
- 限制：计算 5 秒（等网络不算）、队列 100、HTTP 20 秒 / 2 MB、存储 2 MB、歌词 30 秒、日志 200 行。
- 效果和均衡器预设的 id 会变成 `{插件 id}/{id}`。

## 不变式

- `api: 1` 只增加，不修改，不删除。做不到时提高 `PluginManifest.Api`，并写进 `docs/plugins.md`。
- 交给插件的歌曲信息不含路径或 uri。
- 每次重定向都重新检查网站；换了网站就去掉请求头。
- `player.open` 只在 `command` 期间可用。
- `secret` 设置加密后才写盘，不写日志。
- `library.find` 与 `library.createPlaylist` 必须在 `plugin.json` 的 `permissions` 里声明 `"library"`，安装时单独提示用户同意，且返回的歌曲信息仍不含路径/URI。
- `kind: "shader"` 着色器编译失败只写本地错误日志并回退到 `bars`，不得拖垮播放器。
- `plugins/catalog.json` 仅在用户打开插件列表浏览时按需请求。
- 单个事件出错只写日志；`main.js` 出错或超限才停止脚本。

## 怎样加一个接口

1. 在 `shared/plugin-api.js` 里加对外的函数。
2. 在 `PluginBook.cs` 的 `Serve` 和 `PluginBook.kt` 的 `serve` 里实现同一个名字。
3. 需要播放器能力时，两端的宿主接口一起加。
4. 扩充 `shared/testdata/plugin/` 和两端的插件测试。
5. 更新 `docs/plugins.md`。
