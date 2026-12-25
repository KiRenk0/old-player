# 编写插件

[English](plugins.en.md) | **中文**

一个插件就是一个 zip，里面有 `plugin.json`，需要写代码时再加一个 `main.js`。同一个文件在 Windows 和 Android 上都能安装，不用编译。

插件可以：

| 想做什么 | 写在哪里 |
|---|---|
| 增加可视化效果 | `plugin.json` 的 `effects` |
| 增加均衡器预设 | `plugin.json` 的 `eqPresets` |
| 提供歌词 | `main.js` 里的 `player.lyrics` |
| 在歌曲菜单里加命令 | `main.js` 里的 `player.command` |
| 换歌、播放、听完时做点什么（记录、同步、通知） | `main.js` 里的 `player.on` |

还不能增加音频处理插件，见[路线图](roadmap.md)。

### 第 1 版新增能力（只增不改）

- **封面来源** `player.cover(track => ...)`：返回 `data:image/...;base64,...` 或 `hosts` 允许的 `https://` 地址。
- **皮肤配色** `themes`：在 `plugin.json` 中用 JSON 覆盖 `wmp9`/`wmp10`/`wmp11`/`wmp12`/`winamp`/`zune` 的配色。
- **自定义着色器效果** `kind: "shader"`：提供 `shader` GLSL 片段代码（支持 `mainImage(fragColor, vUv)`）；编译失败会自动记录日志并回退到条形效果。
- **曲库权限** `permissions: ["library"]`：安装时单独提示用户同意，启用后可调用 `player.library.find(filter)`（不含文件路径/URI）和 `player.library.createPlaylist(name, trackIds)`。
- **定时器** `player.every(minutes, fn)`：最短 1 分钟，每个插件最多 5 个。
- **插件列表** `plugins/catalog.json`：用户在插件设置中点击“浏览”时按需拉取，并经过同样的安装确认流程。

仓库的 [`plugins/`](../plugins) 里有三个完整的例子，把其中一个文件夹压缩成 zip 就能安装：

- [`aurora`](../plugins/aurora)：可视化效果和均衡器预设，没有代码。
- [`web-search`](../plugins/web-search)：歌曲菜单命令，最短的脚本。
- [`listenbrainz`](../plugins/listenbrainz)：设置、网络、存储和离线补发。

## 五分钟写一个

新建文件夹 `hello`，放两个文件。

`plugin.json`：

```json
{
  "api": 1,
  "id": "hello",
  "name": "你好",
  "nameEn": "Hello",
  "version": "1.0"
}
```

`main.js`：

```js
player.on("track", track => {
  player.message("正在播放：" + track.title);
});

player.command({
  name: "这首歌听过几次",
  nameEn: "How often did I hear this",
  run([track]) { player.message(track.title + "：" + track.playCount + " 次"); },
});
```

**安装**：把两个文件（或者整个 `hello` 文件夹）压缩成 zip。

- Windows：设置 → 插件 → 安装…
- Android：设置 → 插件 → 安装插件…

安装前会显示插件的名称、作者和它要访问的网站，确认后立即启用。用同一个 `id` 再装一次就是更新，设置和存储的数据会保留。

**边写边试**（Windows）：把 `hello` 文件夹直接放进“设置 → 插件 → 打开文件夹”打开的位置，点“重新载入”，再勾选启用。之后每次改完代码只要点“重新载入”。文件夹名必须和 `id` 相同。

**查错**：“日志”里有 `console.log` 的输出、没有捕获的错误和所在行号，保留最近 200 条。

## plugin.json

| 字段 | 必需 | 说明 |
|---|---|---|
| `api` | 是 | 接口版本，目前是 `1` |
| `id` | 是 | 2 到 40 个字符，小写字母开头，只含小写字母、数字和 `-`。发布后不要改 |
| `name` | 是 | 显示的名称 |
| `version` | 是 | 自己定的版本，只用于显示 |
| `author`、`about` | | 作者和简介 |
| `hosts` | | 脚本要访问的网站，见[网络](#网络) |
| `settings` | | 给用户填的设置，见下文 |
| `effects` | | [可视化效果](#可视化效果) |
| `eqPresets` | | [均衡器预设](#均衡器预设) |

播放器有中文和英文界面。`name` 和 `about` 都可以另写一个英文版 `nameEn`、`aboutEn`，不写就两种界面用同一个。`settings`、`effects`、`eqPresets` 里的 `name` 也是这样。

文件要用 UTF-8 编码。JSON 里不能写注释。

### 设置

```json
"settings": [
  { "id": "server", "name": "服务器", "nameEn": "Server", "default": "https://example.org" },
  { "id": "token", "name": "令牌", "nameEn": "Token", "kind": "secret" },
  { "id": "now", "name": "同时显示正在听", "nameEn": "Show what is playing", "kind": "switch", "default": true }
]
```

`kind` 是 `text`（默认）、`secret` 或 `switch`。密码和令牌请用 `secret`：输入时不显示，保存时用系统的密钥加密。脚本里用 `player.settings.token` 读取，总是得到最新的值，用户改了设置不用重启插件。脚本不能修改设置。

## main.js

脚本是普通的 JavaScript（ES2023），两端的引擎不同（Windows 是 Jint，Android 是 QuickJS），语言特性一致。没有浏览器和 Node.js 的接口：没有 `window`、`fetch`、`require`、`import` 和 `setTimeout`。需要多个文件时，请先用打包工具合成一个 `main.js`。

脚本在自己的线程上运行，一次只做一件事，不会卡住界面和播放。所以网络请求直接返回结果，不用 `await`。想用 `async` 函数也可以。

### 事件

```js
player.on("track", track => { … });
player.on("state", ({ playing }) => { … });
player.on("played", ({ track, startedAt, listenedMs }) => { … });
```

| 事件 | 什么时候 |
|---|---|
| `track` | 一首歌开始播放 |
| `state` | 开始播放，或者暂停、停止 |
| `played` | 一首歌听够了一半或四分钟，在它结束或被切走时。规则和播放器自己的听歌统计相同，适合做听歌记录 |

`startedAt` 是开始播放的时间（1970 年以来的毫秒数，和 `Date.now()` 一样），`listenedMs` 是实际听了多久，不含暂停。

### 歌曲

```js
{
  id: 42, title: "…", artist: "…", album: "…", albumArtist: "…", genre: "…", composer: "…",
  year: 2008, trackNo: 3, discNo: 1, durationMs: 215000,
  codec: "FLAC", sampleRate: 44100, bitDepth: 16, bitRate: 900,
  playCount: 7, network: false
}
```

没有的文字是 `""`，没有的数字是 `0`。`title` 总是有内容，没有标签时是文件名。`network` 表示歌曲来自 WebDAV、Subsonic 或 SMB。文件路径不会提供给插件。`id` 只在这台设备上有意义。

### 歌词

```js
player.lyrics(track => {
  const answer = http.get("https://lyrics.example.org/find?title=" + encodeURIComponent(track.title));
  return answer.ok ? answer.text : null;
});
```

找不到时返回 `null`。返回的文字可以是播放器支持的任何歌词格式：LRC、增强 LRC、SPL、TTML、SRT 或纯文本。

查找顺序是：歌曲旁边的歌词文件和内嵌歌词 → 插件 → LRCLIB（用户开启时）。每个插件最多有 30 秒。同一首歌每次播放都会询问，请自己用 `storage` 保存结果，不要反复请求别人的服务器。

### 歌曲菜单命令

```js
player.command({
  name: "用浏览器搜索", nameEn: "Search the web",
  run(tracks) { player.open("https://www.bing.com/search?q=" + encodeURIComponent(tracks[0].title)); },
});
```

`tracks` 是选中的歌曲，至少一首。命令要在脚本运行时直接登记，不要放在事件里。

### 播放器

| | |
|---|---|
| `player.current` | 当前歌曲，没有时是 `null` |
| `player.playing` | 是否正在播放 |
| `player.positionMs` | 播放位置，毫秒 |
| `player.play()` `pause()` `toggle()` `stop()` `next()` `previous()` | 控制播放 |
| `player.seek(ms)` | 跳到某个位置 |
| `player.message(text)` | 在播放器里短暂显示一句话，最多 300 字 |
| `player.open(url)` | 用浏览器打开网页，只能在歌曲菜单命令里使用 |
| `player.settings` | 用户填的设置 |
| `player.language` | 界面语言，`"zh"` 或 `"en"` |
| `player.platform` | `"windows"` 或 `"android"` |
| `player.version` | 播放器版本，例如 `"1.2"` |

控制播放的函数会立即返回，不等动作完成。

### 网络

```js
const a = http.get(url, { headers: { Authorization: "Token …" } });
const b = http.post(url, { title: "…" });          // 对象会转成 JSON
const c = http.post(url, "a=1&b=2", { headers: { "Content-Type": "application/x-www-form-urlencoded" } });

a.status   // 200
a.ok       // status 在 200 到 299 之间
a.text     // 文字内容
a.json()   // 解析后的内容
```

- 只能访问 `hosts` 里写明的网站，而且必须是 `https`：`"hosts": ["api.example.org"]`。只写域名，不写 `https://`、端口和路径。子域名要分别写。
- 用户自己填服务器地址时，写 `"hosts": ["*"]`。这样可以访问任何地址，包括局域网和 `http`，安装时会特别提醒用户。能写明域名时请写明。
- 服务器返回 404、500 等状态不算错误，请检查 `ok`。连不上、超时（20 秒）、地址不允许时会抛出错误。
- 回答最多 2 MB，只支持文字。会跟随跳转，每一跳都要在允许的范围内；跳到别的网站时不再带上你设置的请求头。
- 没有 Cookie。

### 存储

```js
storage.set("seen", { "42": true });
const seen = storage.get("seen", {});   // 第二个参数是没有时的默认值
storage.set("seen", null);              // 删除
```

可以存任何能转成 JSON 的内容，每个插件最多 2 MB。移除插件时一起删除。这里的内容不加密，密码请放在 `secret` 设置里。

## 可视化效果

效果由参数描述，用播放器自己的着色器绘制，格式和 [`shared/viz-presets.json`](../shared/viz-presets.json) 里的 `presets` 相同，可以从那里复制一个开始改。

```json
"effects": [
  {
    "id": "aurora", "name": "极光", "nameEn": "Aurora", "kind": "feedback",
    "warpA": [1.004, 0, 0, 0], "warpB": [0.0011, 4, 0, 1], "fade": [0.984, 0.002, 0.1, 0.001],
    "look": [1.4, 0.3, 0.4, 0], "max": true,
    "palette": ["#00ff9d", "#18c4ff", "#7a4bff", "#3dffcf"],
    "lines": [ { "a": [6, 3, 0.45, 0.24], "b": [0.006, 0, 0, 0], "ink": [0, 0.4, 0.9, 0.6] } ]
  }
]
```

每个效果都要有 `id`、`name` 和 `kind`。每组参数都是 4 个数，不写就用默认值。`palette` 是 4 个颜色。

**`kind: "bars"`**：频谱条形。

- `bars`：条数（8 到 256）、间隙 0–1、分段数（0 为整条）、倒影高度 0–1
- `palette`：底部、中部、顶部、峰值线

**`kind: "mist"`**：向上飘散的条形，像海雾和火焰。

- `bars`：条数、间隙、每帧上升的高度、飘动幅度
- `fade`：每帧保留的亮度、不使用、横向模糊的像素、黑色阈值
- `look`：和下面的相同

**`kind: "feedback"`**：线条在画面上留下轨迹，轨迹不断变形和淡出。

- `lines`：1 到 8 条线，每条有三组数：
  - `a`：形状（见下表）、份数（1 到 64）、随声音起伏的幅度、半径
  - `b`：线宽的一半、每秒旋转、细节、起始相位
  - `ink`：在色盘上的位置 0–1、沿线变色的范围、亮度、光晕（0 为清晰的线，1 为柔和的光管）
- `warpA`：每帧放大（1 为不变）、旋转、按半径扭转、万花筒瓣数（0 为关）
- `warpB`：流动强度、流动尺度、波纹强度、波纹频率
- `warpC`：镜像（0 关，1 左右，2 四向）、锯齿强度、锯齿数、平铺（0 为关）
- `fade`：每帧保留的亮度、每帧色相变化、模糊 0–1、黑色阈值
- `place`：变形中心的横、纵位置，每帧横、纵平移
- `look`：曝光、泛光、暗角、按亮度重新上色 0–1
- `max`：`true` 时亮的盖住暗的，不会越叠越白，多数效果适合用它
- `back`、`sink`：背景色，以及每帧向背景色靠近多少

长度以画面高度为 1。

| 形状 | | 形状 | |
|---|---|---|---|
| 0 | 示波器，从左到右 | 6 | 飘动的丝带 |
| 1 | 圆 | 7 | 扫过画面的长线 |
| 2 | 左右声道画出的 8 字 | 8 | 从圆环长出的藤蔓 |
| 3 | 辐条 | 9 | 闪电 |
| 4 | 螺旋，`细节` 为圈数 | 10 | 两个绕行的光球 |
| 5 | 花朵，`细节` 为花瓣数 | | |

每帧变化的数值离 1 或 0 很近时才好看：放大 1.002 到 1.03，保留的亮度 0.96 到 0.985。

## 均衡器预设

```json
"eqPresets": [
  { "id": "podcast", "name": "播客", "nameEn": "Podcast", "gains": [-8, -5, -1, 1, 2, 3, 3, 2, 0, -2] }
]
```

`gains` 是 10 个频段的增益，单位 dB，在 −12 到 12 之间，从左到右为 31、62、125、250、500 Hz 和 1、2、4、8、16 kHz。选用时播放器会自动把前级调低，给提升留出余量。

## 限制和安全

- 脚本读不到文件、曲库、其他插件和系统，只能使用上面写到的功能。
- 脚本每次最多连续计算 5 秒，等待网络的时间不算。超时后脚本会停止，在设置里重新启用才会再运行。
- 内存用得太多时，正在做的事会中断，在 Windows 上整个脚本都会停止。一次处理的数据请控制在几 MB 以内。
- 单个事件出错只会写进日志，不影响其他事件。`main.js` 自己运行出错时，整个脚本停止。
- 事件积压超过 100 个时，新的会被丢掉。

插件不经过审核。**只安装你信任的插件**：能联网的脚本可以把你听了什么发送到它声明的网站。

## 发布

放到自己的 GitHub 仓库，在 Releases 里提供 zip，并给仓库加上话题 [`old-player-plugin`](https://github.com/topics/old-player-plugin)，别人就能找到。

zip 里可以放说明和许可文件，播放器只读取 `plugin.json` 和 `main.js`，它们要在 zip 的最外层，或者在唯一一层文件夹里。每个文件最多 2 MB。

`api` 为 1 的插件在以后的版本里会继续可用：接口只增加，不修改。做不到时会提高 `api` 的数字，并在这里说明怎样修改。
