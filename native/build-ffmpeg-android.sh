#!/usr/bin/env bash
# Builds audio-only, LGPL FFmpeg shared libraries for Android.
# Run from the MSYS2 shell (needs make):  build-ffmpeg-android.sh [abi ...]
set -euo pipefail

OP_TOOLS=${OP_TOOLS:-/f/oldplayer-tools}
VER=8.1.4
API=26
SRC="$OP_TOOLS/ffmpeg-$VER"
OUT="$OP_TOOLS/ffmpeg-android"
NDK_BIN="$OP_TOOLS/ndk/toolchains/llvm/prebuilt/windows-x86_64/bin"
export TMPDIR="$OP_TOOLS/tmp"

ABIS=("$@")
[ ${#ABIS[@]} -gt 0 ] || ABIS=(arm64-v8a armeabi-v7a x86_64)

for abi in "${ABIS[@]}"; do
  extra=()
  case $abi in
    arm64-v8a)   arch=aarch64; cpu=armv8-a; triple=aarch64-linux-android ;;
    armeabi-v7a) arch=arm;     cpu=armv7-a; triple=armv7a-linux-androideabi; extra=(--enable-neon --enable-thumb) ;;
    # Emulator only, so skipping assembly avoids needing nasm.
    x86_64)      arch=x86_64;  cpu=x86-64;  triple=x86_64-linux-android; extra=(--disable-x86asm) ;;
    *) echo "unknown ABI $abi" >&2; exit 2 ;;
  esac

  build="$OP_TOOLS/build-ffmpeg/$abi"
  rm -rf "$build"; mkdir -p "$build"; cd "$build"
  echo "=== $abi: configure"

  # Every audio decoder/demuxer/parser stays in; video, encoders, muxers, filters and network go.
  # Network files reach FFmpeg through our own AVIO callbacks.
  "$SRC/configure" \
    --prefix="$OUT/$abi" \
    --target-os=android --enable-cross-compile --arch=$arch --cpu=$cpu \
    --cc="$NDK_BIN/clang.exe --target=$triple$API" \
    --cxx="$NDK_BIN/clang++.exe --target=$triple$API" \
    --ar="$NDK_BIN/llvm-ar.exe" --nm="$NDK_BIN/llvm-nm.exe" \
    --ranlib="$NDK_BIN/llvm-ranlib.exe" --strip="$NDK_BIN/llvm-strip.exe" \
    --host-cc="${HOST_CC:-gcc}" \
    --enable-shared --disable-static --enable-pic --enable-small \
    --disable-programs --disable-doc --disable-debug \
    --disable-avdevice --disable-avfilter --disable-swscale \
    --disable-network --disable-encoders --disable-muxers --disable-bsfs \
    --disable-hwaccels --disable-vulkan --disable-mediacodec --disable-jni \
    --disable-protocols --enable-protocol=file \
    --extra-ldflags="-Wl,-z,max-page-size=16384" \
    ${extra[@]+"${extra[@]}"} > configure.log 2>&1 || { tail -40 configure.log ffbuild/config.log; exit 1; }
  grep -E '^License|^Enabled decoders' configure.log || true

  echo "=== $abi: make"
  make -j"$(nproc)" > make.log 2>&1 || { grep -nE 'error|Error' make.log | head -20; tail -20 make.log; exit 1; }
  rm -rf "${OUT:?}/$abi"
  make install > install.log 2>&1
  ls -la "$OUT/$abi/lib/"*.so
done
echo "=== all done"
