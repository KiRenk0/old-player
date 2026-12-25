---
id: conventions
title: 代码约定
when: 写或改代码之前
files: [windows/OldPlayer.Core/Lang.cs, android/core/src/main/java/com/oldplayer/core/Lang.kt, .gitattributes]
verified: e85faa1
---

## 语言

- 代码、注释、提交信息用英文；文档（README、docs）用中文；界面文字中英都要。
- 界面文字写在使用的地方：C# `Tr("中文", "English")`，XAML `{c:Tr '中文', 'English'}`，Kotlin `t("中文", "English")`。没有资源文件，不要新建。
- 抛给用户看的异常信息也要双语。C++ 里写成两行：第一行中文，第二行英文。
- Kotlin 里保存到 `val` 的文字不会随语言切换，用 `get()` 或函数。

## 风格

- 代码紧凑，一行可以较长。跟随所在文件的写法，不要重新格式化没有改动的行。
- 名字用普通英文词：`Voice`、`Segment`、`wear(skin)`、`PluginBook`。
- 注释解释**为什么**，或者说明不能违反的条件；不复述代码。
- 分区用 `// ---- transport ----…` 这样的分隔线。
- 换行符是 LF（`.gitattributes`）。

## 错误处理

- 能预料的错误用带双语说明的异常，直接显示给用户。
- 只捕获具体的异常类型，不写空的 `catch (Exception)`。
- 取消不是错误：`OperationCanceledException`、`ReadCancelled` 静默处理。
- 一首坏歌、一台连不上的服务器、一个出错的插件，都不能影响其他部分。

## 不变式

- 内核不引用界面类型。
- 用户数据先写临时文件，再替换。
- 默认不联网。新增的联网功能必须由用户开启或触发，并说明会发送什么。
- 不使用微软或苹果的原始素材，图形全部由代码绘制。
- 新增第三方库：许可要兼容，并用 `native/make-licences.py` 更新 `shared/licences.txt`。
