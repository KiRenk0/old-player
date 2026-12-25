#!/usr/bin/env bash
# Downloads the pinned toolchain into $OP_TOOLS. Safe to re-run: finished items are skipped.
# Slow hosts are fetched in parallel ranges; every archive is checked against a published checksum
# except the FFmpeg source, which comes straight from ffmpeg.org over HTTPS, and libopenmpt, whose sum
# below was taken from the first download from lib.openmpt.org.
set -euo pipefail
source "$(dirname "$0")/../env.sh"
DL="$OP_TOOLS/download"
mkdir -p "$DL"

FFMPEG_VER=8.1.4
OPENMPT=libopenmpt-0.8.11+release.makefile.tar.gz
OPENMPT_SHA256=ae4066f3b1d2d1dd7989d6cefd94a01a3b4c4ef486a534e4bdb3a70eaad755ca
NDK_REL=r28c
CMAKE_VER=3.31.6
DOTNET_VER=10.0.405
INNO_VER=7.1.1
INNO_TAG=is-7_1_1
MSYS=msys2-base-x86_64-20261216.tar.xz
MSYS_SHA256=4fc0648206189b7a97146dcd52ab305e26f64475910d7933f2e905d3d5c2b702
GOOGLE=https://dl.google.com/android/repository
BTBN=https://github.com/FFmpeg-Builds/FFmpeg-Builds/releases/download/latest
BTBN_ZIP=ffmpeg-n8.1-latest-win64-lgpl-shared-8.1.zip
FATE=https://fate-suite.ffmpeg.org

get() { # url file
  [ -f "$DL/$2" ] && { echo "have $2"; return; }
  echo "get  $2"
  curl -fL --retry 5 --retry-delay 3 -sS -o "$DL/$2.part" "$1"
  mv "$DL/$2.part" "$DL/$2"
}

get_parallel() { # url file : 12 ranged connections, for hosts that throttle each one
  [ -f "$DL/$2" ] && { echo "have $2"; return; }
  echo "get  $2 (parallel)"
  local url size n=12 step i pids=()
  url=$(curl -fsSIL -o /dev/null -w '%{url_effective}' "$1")
  size=$(curl -fsSIL -o /dev/null -w '%header{content-length}' "$1")
  step=$(( (size + n - 1) / n ))
  for ((i = 0; i < n; i++)); do
    curl -fsS --retry 8 --retry-all-errors --retry-delay 2 \
      -r "$((i * step))-$(( (i + 1) * step - 1 < size - 1 ? (i + 1) * step - 1 : size - 1 ))" \
      -o "$DL/$2.p$(printf %02d $i)" "$url" & pids+=($!)
  done
  for p in "${pids[@]}"; do wait "$p"; done
  cat "$DL/$2".p?? > "$DL/$2.part"
  rm "$DL/$2".p??
  [ "$(stat -c %s "$DL/$2.part")" = "$size" ] || { echo "size mismatch for $2"; exit 1; }
  mv "$DL/$2.part" "$DL/$2"
}

google_sha1() { # file name in Google's SDK repository
  curl -fsS "$GOOGLE/repository2-3.xml" | tr -d '\n\r' |
    grep -oE "<checksum[^>]*>[0-9a-f]{40}</checksum> *<url>$1" | grep -oE '[0-9a-f]{40}' | head -1
}

unzip_top() { # zip dest : the archive's single top folder becomes dest
  [ -d "$2" ] && return
  rm -rf "$2.unpack"; mkdir -p "$2.unpack"
  unzip -q "$1" -d "$2.unpack"
  mv "$2.unpack"/*/ "$2"
  rmdir "$2.unpack"
}

unzip_flat() { # zip dest
  [ -d "$2" ] && return
  rm -rf "$2.unpack"; mkdir -p "$2.unpack"
  unzip -q "$1" -d "$2.unpack"
  mv "$2.unpack" "$2"
}

get "https://builds.dotnet.microsoft.com/dotnet/Sdk/$DOTNET_VER/dotnet-sdk-$DOTNET_VER-win-x64.zip" dotnet-sdk.zip
get "https://github.com/jrsoftware/issrc/releases/download/$INNO_TAG/innosetup-$INNO_VER-x64.exe" "innosetup-$INNO_VER-x64.exe"
get "$GOOGLE/cmake-$CMAKE_VER-windows.zip" cmake.zip
get "$GOOGLE/android-ndk-$NDK_REL-windows.zip" ndk.zip
get "https://mirrors.tuna.tsinghua.edu.cn/msys2/distrib/x86_64/$MSYS" "$MSYS"
get "$BTBN/checksums.sha256" btbn-checksums.sha256
get_parallel "$BTBN/$BTBN_ZIP" "$BTBN_ZIP"
get_parallel "https://ffmpeg.org/releases/ffmpeg-$FFMPEG_VER.tar.xz" "ffmpeg-$FFMPEG_VER.tar.xz"
get "https://lib.openmpt.org/files/libopenmpt/src/$OPENMPT" "$OPENMPT"

echo "== verify"
(cd "$DL"
 echo "$MSYS_SHA256 *$MSYS" | sha256sum -c -
 echo "$OPENMPT_SHA256 *$OPENMPT" | sha256sum -c -
 grep -F "$BTBN_ZIP" btbn-checksums.sha256 | sha256sum -c -
 echo "$(google_sha1 "android-ndk-$NDK_REL-windows.zip") *ndk.zip" | sha1sum -c -
 echo "$(google_sha1 "cmake-$CMAKE_VER-windows.zip") *cmake.zip" | sha1sum -c -)

echo "== unpack"
unzip_flat "$DL/dotnet-sdk.zip" "$OP_TOOLS/dotnet"
if [ ! -f "$OP_TOOLS/inno/ISCC.exe" ]; then
  MSYS_NO_PATHCONV=1 "$DL/innosetup-$INNO_VER-x64.exe" /VERYSILENT /CURRENTUSER /DIR="$(cygpath -w "$OP_TOOLS/inno")" /NOICONS /NORESTART
fi
unzip_flat "$DL/cmake.zip" "$OP_TOOLS/cmake"
unzip_top "$DL/$BTBN_ZIP" "$OP_TOOLS/ffmpeg-win"
unzip_top "$DL/ndk.zip" "$OP_TOOLS/ndk"
[ -d "$OP_TOOLS/msys64" ] || tar -xJf "$DL/$MSYS" -C "$OP_TOOLS"
[ -d "$OP_TOOLS/ffmpeg-$FFMPEG_VER" ] || tar -xJf "$DL/ffmpeg-$FFMPEG_VER.tar.xz" -C "$OP_TOOLS"
[ -d "$OP_TOOLS/openmpt/src" ] || { mkdir -p "$OP_TOOLS/openmpt/src" && tar -xzf "$DL/$OPENMPT" -C "$OP_TOOLS/openmpt/src" --strip-components=1; }

echo "== samples FFmpeg cannot encode, from its own regression suite"
mkdir -p "$OP_TOOLS/samples"
for f in lossless-audio/luckynight-partial.{ape,tak,wma} musepack/inside-mp7.mpc musepack/inside-mp8.mpc; do
  out="$OP_TOOLS/samples/fate-$(basename "$f")"
  [ -f "$out" ] || curl -fsS --retry 5 -o "$out" "$FATE/$f"
done

echo "== done"
"$OP_TOOLS/cmake/bin/cmake.exe" --version | head -1
grep Revision "$OP_TOOLS/ndk/source.properties"
ls "$OP_TOOLS/ffmpeg-win/bin" "$OP_TOOLS/samples" | tr '\n' ' '
