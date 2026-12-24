#!/usr/bin/env bash
# Copies the four LGPL FFmpeg DLLs the Windows app loads, plus the licence that must ship with them.
set -euo pipefail
source "$(dirname "$0")/../env.sh"
to="$OP_ROOT/windows/ffmpeg"
mkdir -p "$to"
cp "$OP_TOOLS"/ffmpeg-win/bin/{avcodec,avformat,avutil,swresample}-*.dll "$to/"
cp "$OP_TOOLS/ffmpeg-win/LICENSE.txt" "$to/LICENSE-FFmpeg.txt"
ls -la "$to"
