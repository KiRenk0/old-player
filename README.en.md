# Old Player

**English** | [中文](README.md) [![License: MITNC-1.0](https://img.shields.io/badge/License-MITNC--1.0-red.svg)](LICENSE)

A local music player with nostalgic skins and a modern audio engine. Windows uses C#/.NET 10 + WPF, Android uses Kotlin + Jetpack Compose, and iOS uses Swift + SwiftUI + AVAudioEngine/Metal.

## Download

Grab the latest build from [Releases](https://github.com/KiRenk0/old-player/releases/latest):

- **Windows 10/11 (64-bit)**:
  - Installer: `OldPlayer-<version>-win-x64-setup.exe` — creates Start Menu/optional Desktop shortcuts, optional "Open with" registration, and uninstaller; stores user data in `%LocalAppData%\OldPlayer`.
  - Portable: `OldPlayer-<version>-win-x64.zip` — unzip and run `OldPlayer.exe` (self-contained, no separate .NET install required); stores user data in `data/` beside the executable.
- **Android 8+**: `OldPlayer-<version>.apk`.

In-app updates: on Windows open **Settings → Other → Check for updates**; on Android open **Settings → About → Check for updates**. GitHub is only contacted when you click the button.

## Features

- **Seven retro skins** (all code-drawn with zero Microsoft/Apple assets), switchable live: WMP 9/10 XP Blue, WMP 11 Black Glass, WMP 12 Pale Blue, Classic Green LCD, Minimal Dark, Classic Phone Music, and Click Wheel.
- **Visualisations**: Alchemy, Oscilloscope, Spectrum Bars, Sea Mist, Firestorm, Ambience, Battery (14 built-in presets sharing the same GLSL shaders across platforms), plus plugin presets and sandboxed custom GLSL shaders.
- **Audio & DSP**: Gapless playback, crossfade, 10-band graphic EQ, **parametric EQ with AutoEq `.txt` import**, ReplayGain & loudness scanning, **pitch-preserving playback speed (0.5x–2.0x)** and independent pitch, a **reorderable effect chain** (crossfeed, reverb, echo, compressor, convolution, limiter) with presets that follow the output device, silence skipping, A-B repeat, bookmarks, resume where you left off, WASAPI shared/exclusive & ASIO (Windows), USB bit-perfect (Android 14+).
- **Formats**: Decoded via FFmpeg (MP3, AAC, ALAC, FLAC, WAV, AIFF, Vorbis, Opus, WMA, APE, WavPack, TTA, TAK, Musepack, DSD, DTS, AC3, TrueHD, AMR, RealAudio, CUE sheets, and MOD/XM/IT/S3M tracker modules).
- **[File tools](docs/wiki/file-tools.md)** include eight output formats, CUE splitting and merging, tag scripts, integrity checks, sample comparison and ABX listening. Online matching is opt-in. Real phones and physical CD drives on Windows still need verification.
- **Lyrics**: LRC, Enhanced LRC, SPL, TTML, SRT and embedded lyrics, shown the way Apple Music does on all three platforms: large scrolling lines, words that light up as they are sung, a glow on held notes, duets on two sides, smaller backing vocals, three dots for rests. Desktop lyrics on Windows, floating lyrics on Android. Optional online lyrics (LRCLIB) and online cover lookup (MusicBrainz / Cover Art Archive), **both off by default**. Adjustable font, size and alignment, a timing editor by line or by word, lyrics as a picture to share, and lyrics on the Windows taskbar, the Android status bar, the lock screen and Bluetooth displays.
- **Pronunciation and translation**: A line of romaji, pinyin, romanised Korean or Cyrillic under the lyrics, made on the device as the song loads. The pronunciation line and the translation line each have a switch.
- **Smart transitions**: Songs change on the beat, clear of the vocals and with the bass handed over at a bar line, without gaps or two singers at once. Off by default; see “Between songs” in the settings.
- **Car screen** (Android, iOS): Opens by itself with CarLife, HiCar, Android Auto or CarPlay and wears the current skin.
- **Sing**: A neural network separates the vocals from the song while it plays, so their volume can be set anywhere from 0% to 100% while the band stays as it is. Everything runs on your device, offline.
- **Selfie Sing**: Sing to the camera with the lyrics on screen and record an MP4 clip to share. Clips stay on your device; headphones give the best result.
- **Library & Tools**: Local folders (with Windows live watching), WebDAV, Subsonic/Navidrome, SMB (Windows browser + Android smbj), tag editing & undoable batch rename, star ratings/favorites, smart playlists, M3U import/export, duplicate finder, backup/restore, multi-range **local listening stats**, optional **Last.fm scrobbling & stats** (off by default), **1080×1920 year-in-review PNG generator**, and local error log viewer.
- **Streaming downloads**: Adds ordinary audio (MP3, FLAC, M4A, OGG) downloaded by QQ Music, NetEase Cloud Music, KuGou, Kuwo and others to the library. Windows finds the download folders, Android opens the folder picker at the usual places, iOS imports from Files or a computer. Protected formats and offline songs of YouTube Music cannot be played; a scan says why.
- **Extras**: Windows mini floating player (`Ctrl+M`), global hotkeys, taskbar progress & Jump List; Android PiP mode, home screen widget, Android Auto library browsing; **DLNA & Chromecast casting**; **WebDAV cross-device sync**.
- **Plugins**: Cross-platform zip (`plugin.json` + optional `main.js`) supporting visualisation presets, sandboxed custom shaders, JSON skin theme overrides, EQ presets, lyrics sources, cover sources, song menu commands, playback events, periodic timers, opt-in library read/playlist creation, and an on-demand plugin catalog browser. See [Writing Plugins](docs/plugins.en.md).
- **Bilingual UI**: Chinese and English.

Encrypted streaming-service caches, OptimFROG, and MIDI are not supported.

## Not Yet Verified on Real Hardware

ASIO sound cards, USB DAC bit-perfect/DoP output, real-device Android plugins, Bluetooth/car cold-start resumption, lock screen controls, haptics, battery draw, widget, PiP, Android Auto, real DLNA/Chromecast hardware casting, ListenBrainz submission with a real account, and Windows Explorer "Open with" double-click after registration.

## Roadmap

See [docs/roadmap.md](docs/roadmap.md).

## Repository Layout

| Directory | Contents |
|---|---|
| `shared/` | Shared GLSL shaders, viz/EQ presets, `plugin-api.js`, parity test data, third-party licences |
| `plugins/` | Example plugins (`aurora`, `web-search`, `listenbrainz`) and `catalog.json` |
| `docs/` | [Wiki](docs/wiki/README.md), [Plugin guide (ZH)](docs/plugins.md), [Plugin guide (EN)](docs/plugins.en.md), [Roadmap](docs/roadmap.md), [Agent cards](docs/cards/README.md) |
| `windows/` | `OldPlayer.Core`, `OldPlayer.App`, `OldPlayer.Tests`, `VizShots` |
| `android/` | `core` (engine + C++ decoder), `app` (Jetpack Compose UI) |
| `native/` | Toolchain setup, FFmpeg builds, packaging, and release scripts |

## Building

Run from Git Bash after `source env.sh`:

```bash
source env.sh
dotnet build windows/OldPlayer.App -m:1 -nodeReuse:false
dotnet test windows/OldPlayer.Tests -m:1 -nodeReuse:false
cd android && gradle --no-daemon --max-workers=2 -Pkotlin.compiler.execution.strategy=in-process :core:testDebugUnitTest
```

## License

This project is licensed under the [MIT + NO CLAUDE License (MITNC-1.0)](LICENSE) (`LicenseRef-MITNC-1.0`), a source-available MIT-derived license (not OSI Open Source) granting MIT-style rights to everyone except Anthropic / Claude and its affiliates.

Third-party licences: [shared/licences.txt](shared/licences.txt).
