# 查询和标题格式化

三端相同。两种写法都来自 foobar 2000，常用的部分与它一致。

- **查询**用来找歌：搜索框、智能播放列表的“查询”一栏。
- **标题格式化**用来把歌曲信息拼成文字：自定义列、分组、第二行内容、批量改名、查询里的排序。

## 查询

普通的词照旧在标题、艺术家和专辑里查找。只有写出“字段 + 大写的运算符”，或者 `SORT BY`，才会当作查询。写错时搜索框下方会说明原因，不会列出歌曲。

| 写法 | 意思 |
|---|---|
| `artist HAS queen` | 包含，不分大小写 |
| `* HAS queen` | 任何一栏包含 |
| `genre IS rock` | 完全相同。有多个值时，一个相同就算 |
| `rating GREATER 3`、`LESS`、`EQUAL` | 比较数字。时长可以写成 `length LESS 4:00` |
| `composer PRESENT`、`MISSING` | 有、没有这一项 |
| `%added% DURING 2024-05` | 在这段时间里。可以写到年、月、日、时、分 |
| `%added% BEFORE 2024`、`AFTER`、`SINCE` | 之前、之后、从那时起 |
| `%last_played% DURING LAST 2 WEEKS` | 最近两周。单位：`SECONDS MINUTES HOURS DAYS WEEKS MONTHS YEARS` |
| `AND`、`OR`、`NOT`、`( )` | 组合条件。`AND` 比 `OR` 先算 |
| `… SORT BY %date%` | 排序。倒序写 `SORT DESCENDING BY` |
| `ALL SORT BY play_count` | 全部歌曲，只排序 |

例子：

```text
genre HAS rock AND play_count GREATER 5 SORT BY %date%
%last_played% DURING LAST 1 MONTH AND NOT rating LESS 4
"$left(%title%,1)" IS a
```

字段写不写百分号有一点区别：`artist` 是文件里的标签，没有就是没有；`%artist%` 是显示出来的内容，会用专辑艺术家等补上。没有播放过、没有评分的歌曲，次数和星级按 0 比较。

## 标题格式化

| 写法 | 意思 |
|---|---|
| `%artist%` | 字段的内容，没有时显示 `?` |
| `[%date% - ]%title%` | 方括号里的字段都没有内容时，整段不显示 |
| `$left(%title%,3)` | 函数 |
| `'[文字]'` | 单引号里的内容原样显示。两个单引号是一个单引号 |

例子：

```text
[%tracknumber%. ]%title%            → 01. 晴天
%album artist% - %album%[ '('%date%')']
$if(%bitspersample%,%bitspersample% bit,未知)
```

批量改名里原来的 `{track} {title}` 继续可用。

### 字段

| 字段 | 内容 |
|---|---|
| `title` `artist` `album` `album artist` `genre` `composer` `date` | 标签 |
| `tracknumber` `discnumber` | 音轨号（两位）、碟号 |
| `length` `length_seconds` | 时长 |
| `codec` `samplerate` `bitspersample` `channels` `bitrate` | 格式 |
| `rating` `play_count` `skip_count` | 星级、播放次数、跳过次数 |
| `added` `first_played` `last_played` `last_modified` | 时间 |
| `filename` `filename_ext` `directoryname` `path` `filesize` `filesize_natural` | 文件 |
| `replaygain_track_gain` `replaygain_album_gain` | 响度增益 |

文件里的其他标签直接写名字，例如 `%mood%`。歌曲信息页最下面列出了这首歌有哪些。

### 函数

- 条件：`if if2 if3 ifequal ifgreater iflonger select and or not xor greater strcmp stricmp longer`
- 数字：`add sub mul div mod max min muldiv num`
- 文字：`len upper lower caps caps2 trim left right cut substr pad pad_right padcut replace repeat insert abbr longest shortest stripprefix swapprefix roman char tab crlf strstr strchr strrchr`
- 文件和日期：`filename ext directory directory_path year month day_of_month date time`
- 标签：`meta meta_num meta_sep meta_test info`
- 变量：`put puts get`

还没有的：颜色、`$rgb()` 等只影响显示的函数，以及播放列表相关的字段（自定义列里的序号除外）。
