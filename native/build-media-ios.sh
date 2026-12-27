#!/usr/bin/env bash
# build-media-ios.sh [work folder]: FFmpeg with its encoders, libopenmpt and TagLib as one replaceable framework for the iPhone,
# its simulator and the Mac that runs the tests. Runs on a Mac with Xcode, cmake and ninja; the iOS workflow does and keeps the result.
set -euo pipefail
CODECS_HERE="$(cd "$(dirname "$0")" && pwd)"
source "$CODECS_HERE/codecs.sh"
WORK=${1:-$CODECS_HERE/../ios/.media}
OUT="$CODECS_HERE/../ios/OldPlayerCore/Frameworks"
mkdir -p "$WORK"; WORK=$(cd "$WORK" && pwd)
JOBS=${JOBS:-$(sysctl -n hw.ncpu)}
FFMPEG_VER=8.1.4
get() { [ -f "$WORK/download/$1" ] || curl -fL --retry 5 --retry-delay 3 -sS -o "$WORK/download/$1" "$2"; [ -z "${3:-}" ] || [ "$(codec_sum "$WORK/download/$1")" = "$3" ] || { echo "$1 is not what it should be"; exit 1; }; }
mkdir -p "$WORK/download" "$WORK/src"
fetch_codecs "$WORK/download" "$WORK/src"
get "ffmpeg-$FFMPEG_VER.tar.xz" "https://ffmpeg.org/releases/ffmpeg-$FFMPEG_VER.tar.xz" 8155bdaf6640bfcec206d543a152832d1737a225eb64edf7d9e4f912f0f04bac
get openmpt.tar.gz "https://lib.openmpt.org/files/libopenmpt/src/libopenmpt-0.8.11+release.makefile.tar.gz" ae4066f3b1d2d1dd7989d6cefd94a01a3b4c4ef486a534e4bdb3a70eaad755ca
get taglib-2.1.1.tar.gz https://taglib.org/releases/taglib-2.1.1.tar.gz 3716d31f7c83cbf17b67c8cf44dd82b2a2f17e6780472287a16823e70305ddba
[ -d "$WORK/src/ffmpeg-$FFMPEG_VER" ] || tar -xf "$WORK/download/ffmpeg-$FFMPEG_VER.tar.xz" -C "$WORK/src"
[ -d "$WORK/src/taglib-2.1.1" ] || tar -xf "$WORK/download/taglib-2.1.1.tar.gz" -C "$WORK/src"
[ -d "$WORK/src/openmpt" ] || { mkdir -p "$WORK/src/openmpt"; tar -xf "$WORK/download/openmpt.tar.gz" -C "$WORK/src/openmpt" --strip-components=1; }

# What the framework shows: FFmpeg's functions and TagLib's classes. The rest is for its own use.
cat > "$WORK/exports" <<'END'
_av*
_sw*
__Z*TagLib*
END

build() { # name, sdk, arch, target triple, cmake system
  local name=$1 sdk arch=$3 triple=$4 system=$5 to="$WORK/$1" flags
  sdk=$(xcrun --sdk "$2" --show-sdk-path)
  flags="-target $triple -isysroot $sdk"
  [ -f "$to/OPMedia" ] && return
  mkdir -p "$to"
  echo "=== $name: codecs"
  local aim=(-DCMAKE_SYSTEM_NAME="$system" -DCMAKE_OSX_SYSROOT="$sdk" -DCMAKE_OSX_ARCHITECTURES="$arch" "-DCMAKE_C_COMPILER_TARGET=$triple" "-DCMAKE_CXX_COMPILER_TARGET=$triple" -DCMAKE_MACOSX_BUNDLE=OFF)
  build_codecs "$WORK/src" "$to/libs" "$to/work" "${aim[@]}"

  if [ ! -f "$to/libs/.taglib" ]; then
    { cmake -S "$WORK/src/taglib-2.1.1" -B "$to/work/taglib" -G Ninja -DCMAKE_BUILD_TYPE=Release "-DCMAKE_INSTALL_PREFIX=$to/libs" -DCMAKE_INSTALL_LIBDIR=lib -DBUILD_SHARED_LIBS=OFF -DBUILD_TESTING=OFF -DBUILD_BINDINGS=OFF \
        -DCMAKE_POSITION_INDEPENDENT_CODE=ON "${aim[@]}" && cmake --build "$to/work/taglib" && cmake --install "$to/work/taglib"; } > "$to/work/taglib.log" 2>&1 || { tail -n 40 "$to/work/taglib.log"; exit 1; }
    touch "$to/libs/.taglib"; echo "built taglib"
  fi

  if [ ! -f "$to/libs/lib/libopenmpt.a" ]; then
    echo "=== $name: libopenmpt"
    mkdir -p "$to/mod"
    (cd "$WORK/src/openmpt"
      { echo include/minimp3/minimp3.c; echo include/stb_vorbis/stb_vorbis.c; grep -oE '(common|libopenmpt|soundlib|sounddsp)/[A-Za-z0-9_/]+\.cpp' build/android_ndk/Android.mk | sort -u; } |
        FLAGS="$flags -O2 -fPIC -fvisibility=hidden -DLIBOPENMPT_BUILD -DMPT_WITH_MINIMP3 -DMPT_WITH_STBVORBIS -DMPT_WITH_ZLIB -I. -Isrc -Icommon -Iinclude" MOD="$to/mod" xargs -P "$JOBS" -n 1 sh -c '
          o="$MOD/$(echo "$1" | tr / _).o"
          case "$1" in *.c) clang $FLAGS -w -c "$1" -o "$o" ;; *) clang++ $FLAGS -std=c++20 -fexceptions -frtti -w -c "$1" -o "$o" ;; esac' _) || exit 1
    ar rcs "$to/libs/lib/libopenmpt.a" "$to"/mod/*.o
    rm -r "$to/mod"
  fi

  # FFmpeg's openmpt probe adds -lstdc++ even on Apple platforms. Redirect the obsolete name to libc++.
  ln -sf "$sdk/usr/lib/libc++.tbd" "$to/libs/lib/libstdc++.tbd"
  write_pkg_config "$to/pkg-config" "$to/libs" "-lc++" "-I$WORK/src/openmpt|-L$to/libs/lib -lopenmpt -lc++ -lz -lm"
  echo "=== $name: FFmpeg"
  local more=()
  # Only the tests use this one, so skipping assembly avoids needing nasm.
  [ "$arch" = x86_64 ] && more=(--disable-x86asm)
  rm -rf "$to/ffmpeg"; mkdir -p "$to/ffmpeg"; cd "$to/ffmpeg"
  # As in build-ffmpeg-android.sh, but static: everything goes into one framework below.
  "$WORK/src/ffmpeg-$FFMPEG_VER/configure" \
    --prefix="$to/ff" --target-os=darwin --enable-cross-compile --arch="$arch" --cc="clang $flags" --cxx="clang++ $flags" --host-cc="clang -isysroot $(xcrun --sdk macosx --show-sdk-path)" \
    --disable-shared --enable-static --enable-pic --enable-small --disable-programs --disable-doc --disable-debug --disable-autodetect --enable-zlib \
    --disable-avdevice --disable-avfilter --disable-swscale --disable-network --disable-encoders --disable-muxers --disable-bsfs --disable-hwaccels \
    --disable-protocols --enable-protocol=file --enable-libopenmpt "${CODEC_FLAGS[@]}" --pkg-config="$to/pkg-config" \
    --extra-cflags="-I$to/libs/include" --extra-ldflags="-L$to/libs/lib" \
    ${more[@]+"${more[@]}"} > configure.log 2>&1 || { tail -n 20 configure.log; tail -n 60 ffbuild/config.log; exit 1; }
  grep -E '^License' configure.log
  for part in FLAC_ENCODER ALAC_ENCODER AAC_ENCODER WAVPACK_ENCODER LIBMP3LAME_ENCODER LIBOPUS_ENCODER LIBVORBIS_ENCODER PCM_S24LE_ENCODER CHROMAPRINT_MUXER LIBOPENMPT_DEMUXER; do
    grep -q "^#define CONFIG_${part} 1$" config_components.h || { echo "Missing $part"; exit 1; }
  done
  make -j"$JOBS" > make.log 2>&1 || { grep -nE 'error|Error' make.log | head -20; tail -n 20 make.log; exit 1; }
  make install > install.log 2>&1

  local whole=() lib
  for lib in "$to/ff/lib/"*.a "$to/libs/lib/libtag.a"; do whole+=("-Wl,-force_load,$lib"); done
  clang++ $flags -dynamiclib -install_name @rpath/OPMedia.framework/$([ "$2" = macosx ] && echo Versions/A/)OPMedia -o "$to/OPMedia" "${whole[@]}" \
    -L"$to/libs/lib" -lopenmpt -lmp3lame -lopus -lvorbisenc -lvorbis -logg -lchromaprint -lz -lm -framework CoreFoundation -Wl,-exported_symbols_list,"$WORK/exports" -Wl,-dead_strip
  strip -x "$to/OPMedia"
  otool -L "$to/OPMedia"; ls -l "$to/OPMedia"
}

plist() { # platform
  cat <<END
<?xml version="1.0" encoding="UTF-8"?>
<!DOCTYPE plist PUBLIC "-//Apple//DTD PLIST 1.0//EN" "http://www.apple.com/DTDs/PropertyList-1.0.dtd">
<plist version="1.0"><dict>
<key>CFBundleExecutable</key><string>OPMedia</string><key>CFBundleIdentifier</key><string>com.oldplayer.media</string><key>CFBundleInfoDictionaryVersion</key><string>6.0</string>
<key>CFBundleName</key><string>OPMedia</string><key>CFBundlePackageType</key><string>FMWK</string><key>CFBundleShortVersionString</key><string>$FFMPEG_VER</string><key>CFBundleVersion</key><string>1</string>
<key>CFBundleSupportedPlatforms</key><array><string>$1</string></array>$([ "$1" = MacOSX ] && echo "<key>LSMinimumSystemVersion</key><string>14.0</string>" || echo "<key>MinimumOSVersion</key><string>17.0</string>")
</dict></plist>
END
}

frame() { # platform, folder, binaries...
  local platform=$1 to="$WORK/frames/$2/OPMedia.framework"; shift 2
  rm -rf "$to"; mkdir -p "$to"
  if [ "$platform" = MacOSX ]; then
    mkdir -p "$to/Versions/A/Resources"
    lipo -create "$@" -output "$to/Versions/A/OPMedia"
    plist "$platform" > "$to/Versions/A/Resources/Info.plist"
    ln -s A "$to/Versions/Current"; ln -s Versions/Current/OPMedia "$to/OPMedia"; ln -s Versions/Current/Resources "$to/Resources"
  else
    lipo -create "$@" -output "$to/OPMedia"
    plist "$platform" > "$to/Info.plist"
  fi
}

build phone iphoneos arm64 arm64-apple-ios17.0 iOS
build simulator iphonesimulator arm64 arm64-apple-ios17.0-simulator iOS
build mac-arm macosx arm64 arm64-apple-macos14.0 Darwin
build mac-intel macosx x86_64 x86_64-apple-macos14.0 Darwin
frame iPhoneOS phone "$WORK/phone/OPMedia"
frame iPhoneSimulator simulator "$WORK/simulator/OPMedia"
frame MacOSX mac "$WORK/mac-arm/OPMedia" "$WORK/mac-intel/OPMedia"
rm -rf "$OUT"; mkdir -p "$OUT/include"
xcodebuild -create-xcframework -framework "$WORK/frames/phone/OPMedia.framework" -framework "$WORK/frames/simulator/OPMedia.framework" -framework "$WORK/frames/mac/OPMedia.framework" -output "$OUT/OPMedia.xcframework"
cp -R "$WORK/phone/ff/include/"* "$OUT/include/"
cp -R "$WORK/phone/libs/include/taglib" "$OUT/include/"
du -sh "$OUT"/*
