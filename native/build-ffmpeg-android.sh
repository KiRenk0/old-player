#!/usr/bin/env bash
# Builds audio-only, LGPL FFmpeg shared libraries for Android.
# Run from the MSYS2 MINGW64 shell (needs make, and gcc for tools that run while building):  build-ffmpeg-android.sh [abi ...]
set -euo pipefail
CODECS_HERE="$(cd "$(dirname "$0")" && pwd)"
source "$CODECS_HERE/codecs.sh"

OP_TOOLS=${OP_TOOLS:-/f/oldplayer-tools}
VER=8.1.4
API=26
SRC="$OP_TOOLS/ffmpeg-$VER"
OUT="$OP_TOOLS/ffmpeg-android"
NDK_BIN="$OP_TOOLS/ndk/toolchains/llvm/prebuilt/windows-x86_64/bin"
export TMPDIR="$OP_TOOLS/tmp"
export PATH="$OP_TOOLS/cmake/bin:$PATH"
fetch_codecs "$OP_TOOLS/download" "$OP_TOOLS/codecs"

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

  # Tracker music (MOD, XM, S3M, IT ...): libopenmpt goes into libavformat as a static library.
  mod="$OP_TOOLS/build-openmpt/$abi"
  if [ ! -f "$mod/libopenmpt.a" ]; then
    echo "=== $abi: libopenmpt"
    mkdir -p "$mod"
    flags="--target=$triple$API -O2 -fPIC -fvisibility=hidden -DLIBOPENMPT_BUILD -DMPT_WITH_MINIMP3 -DMPT_WITH_STBVORBIS -DMPT_WITH_ZLIB -I. -Isrc -Icommon -Iinclude"
    (cd "$OP_TOOLS/openmpt/src"
      { echo include/minimp3/minimp3.c; echo include/stb_vorbis/stb_vorbis.c; grep -oE '(common|libopenmpt|soundlib|sounddsp)/[A-Za-z0-9_/]+\.cpp' build/android_ndk/Android.mk | sort -u; } |
        FLAGS="$flags" BIN="$NDK_BIN" MOD="$mod" xargs -P "${JOBS:-4}" -I{} sh -c '
          o="$MOD/$(echo {} | tr / _).o"
          case {} in *.c) "$BIN/clang.exe" $FLAGS -std=c23 -w -c {} -o "$o" ;; *) "$BIN/clang++.exe" $FLAGS -std=c++23 -fexceptions -frtti -w -c {} -o "$o" ;; esac') || exit 1
    "$NDK_BIN/llvm-ar.exe" rcs "$mod/libopenmpt.a" "$mod"/*.o
    rm -f "$mod"/*.o
  fi
  # Writing MP3, Opus and Vorbis, and fingerprints. Static as well, so they end up inside FFmpeg's own libraries.
  codecs="$OP_TOOLS/build-codecs/$abi"
  echo "=== $abi: codecs"
  build_codecs "$OP_TOOLS/codecs" "$codecs" "$codecs/work" \
    "-DCMAKE_TOOLCHAIN_FILE=$(cygpath -m "$OP_TOOLS/ndk")/build/cmake/android.toolchain.cmake" "-DANDROID_ABI=$abi" "-DANDROID_PLATFORM=android-$API" -DANDROID_STL=c++_static

  # FFmpeg only finds the library through pkg-config, which answers these few questions.
  write_pkg_config "$mod/pkg-config" "$codecs" "-lc++_static -lc++abi" "-I$OP_TOOLS/openmpt/src|-L$mod -lopenmpt -lc++_static -lc++abi -lz -lm"
  # FFmpeg adds -lstdc++, which would mean libc++_shared.so. Found first, this turns it into the static one.
  echo 'INPUT(-lc++_static -lc++abi)' > "$mod/libc++.a"

  build="$OP_TOOLS/build-ffmpeg/$abi"
  rm -rf "$build"; mkdir -p "$build"; cd "$build"
  echo "=== $abi: configure"

  # Every audio decoder/demuxer/parser stays in; video, filters, network and all but a few encoders and muxers go.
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
    --enable-libopenmpt "${CODEC_FLAGS[@]}" --pkg-config="$mod/pkg-config" \
    --extra-cflags="-I$codecs/include" \
    --extra-ldflags="-L$codecs/lib -Wl,-z,max-page-size=16384 -Wl,--as-needed" \
    ${extra[@]+"${extra[@]}"} > configure.log 2>&1 || { tail -n 20 configure.log; tail -n 40 ffbuild/config.log; exit 1; }
  grep -E '^License|^Enabled decoders' configure.log || true
  grep -E '^#define CONFIG_(FLAC|ALAC|AAC|WAVPACK|LIBMP3LAME|LIBOPUS|LIBVORBIS)_ENCODER' config_components.h

  echo "=== $abi: make"
  make -j"${JOBS:-$(nproc)}" > make.log 2>&1 || { grep -nE 'error|Error' make.log | head -20; tail -n 20 make.log; exit 1; }
  rm -rf "${OUT:?}/$abi"
  make install > install.log 2>&1
  # Anything beyond these is not on the phone and not in the APK.
  strange=$("$NDK_BIN/llvm-readelf.exe" -d "$OUT/$abi/lib/"*.so | grep NEEDED | grep -vE '\[lib(c|m|z|dl|log|avutil|avcodec|avformat|swresample)\.so\]' || true)
  [ -z "$strange" ] || { echo "$abi: unexpected dependency: $strange"; exit 1; }
  ls -la "$OUT/$abi/lib/"*.so
done
echo "=== all done"
