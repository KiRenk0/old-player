# 插件系统（内部实现）

[← 目录](README.md)

这一页讲播放器怎样运行插件。想写插件，请看[编写插件](../plugins.md)。

## 组成

| 部分 | 作用 |
|---|---|
| `PluginManifest` | 解压 zip，检查 `plugin.json` |
| `PluginBook` | 已安装的插件：安装、移除、开关、设置、存储、分发事件 |
| `PluginScript` | 一个插件的脚本引擎和它的线程 |
| `PluginWeb` | 插件的网络请求，检查允许访问的网站 |
| `shared/plugin-api.js` | 脚本看到的 `player`、`http`、`storage`、`console`，两端共用 |

`PluginBook` 不认识播放器的界面，需要的能力由宿主接口（`IPluginHost` / `PluginHost`）提供。

## 播放器和脚本怎样对话

两端的脚本引擎不同（Jint 和 QuickJS），所以桥梁做得很窄，只有三个函数，参数和返回值都是 JSON 文本：

```mermaid
sequenceDiagram
  participant B as PluginBook
  participant S as PluginScript 线程
  participant J as plugin-api.js + main.js
  B->>S: 放入队列：事件 "track"
  S->>J: __dispatch("event", 数据)
  J->>S: __host("http", 请求)
  Note over S: 等网络时计时暂停
  S-->>J: 回答
  S->>J: __answer()
  J-->>S: {"value": …} 或 {"error": …}
```

- `__host`：脚本向播放器要东西。启动后就从全局对象上删掉，插件代码拿不到它。
- `__dispatch`：播放器让脚本做事，共四种：`describe`、`event`、`lyrics`、`command`。
- `__answer`：取回结果。

面向插件的接口都写在 `plugin-api.js` 里，所以两端的行为一致。增加接口时，先在这里加，再在两端的 `Serve` / `serve` 里实现对应的名字。

## 限制

| 限制 | 数值 | 超出后 |
|---|---|---|
| 连续计算 | 5 秒，等网络不算 | 脚本停止 |
| 内存 | Windows：一次调用累计分配 256 MB；Android：引擎总共 48 MB | 脚本停止 |
| 等待处理的任务 | 100 个 | 丢弃新的 |
| 一次网络请求 | 20 秒，2 MB | 请求失败 |
| 存储 | 2 MB | 保存失败 |
| 一次歌词查找 | 30 秒 | 问下一个插件 |
| 日志 | 200 行 | 丢弃最旧的 |

处理单个事件时出错只写日志；`main.js` 本身出错或超出限制时，整个脚本停止，原因显示在设置里，重新启用后再次运行。

## 安全边界

- **读不到文件和曲库**。交给插件的歌曲信息里没有文件路径。
- **只能访问声明过的网站**，而且必须是 `https`。声明为 `*` 时不限，也允许 `http`。每次重定向都重新检查，跳到别的网站时去掉所有请求头，避免把令牌带过去。
- **打开网页**（`player.open`）只能在用户点了歌曲菜单命令之后使用。
- **`secret` 类型的设置**加密保存。
- **安装前** 显示名称、作者和要访问的网站，由用户确认。

## 文件

插件装在数据目录的 `plugins/` 下：

```text
plugins/
├─ hello/            plugin.json 和 main.js，更新时会替换
└─ hello.json        开关、设置和存储，更新时保留，移除时删除
```

## 效果和均衡器预设

它们不经过脚本，只是 `plugin.json` 里的数据，读入后加在播放器自带的后面。效果的 id 会带上插件 id，不会和自带的重复。因为着色器是固定的，插件写错数值只会不好看，不会让显卡出错。

## 接口的承诺

`api: 1` 的插件以后要能继续使用：**接口只增加，不修改，不删除**。改动后运行两端的插件测试，它们共用 `shared/testdata/plugin/` 里的样本。

**来源**：[plugin-api.js](../../shared/plugin-api.js)、[PluginBook.cs](../../windows/OldPlayer.Core/Plugins/PluginBook.cs)、[PluginScript.cs](../../windows/OldPlayer.Core/Plugins/PluginScript.cs)、[PluginWeb.cs](../../windows/OldPlayer.Core/Plugins/PluginWeb.cs)、[PluginManifest.cs](../../windows/OldPlayer.Core/Plugins/PluginManifest.cs)、[PluginBook.kt](../../android/core/src/main/java/com/oldplayer/core/plugins/PluginBook.kt)、[PluginScript.kt](../../android/core/src/main/java/com/oldplayer/core/plugins/PluginScript.kt)
