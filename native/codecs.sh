#!/usr/bin/env bash
# The libraries FFmpeg needs to write MP3, Opus and Vorbis and to take fingerprints, for the Android and the iOS build.
# Sourced by build-ffmpeg-android.sh and build-media-ios.sh.

CODEC_SOURCES=(
  "libogg-1.3.6.tar.xz https://downloads.xiph.org/releases/ogg/libogg-1.3.6.tar.xz 5c8253428e181840cd20d41f3ca16557a9cc04bad4a3d04cce84808677fa1061"
  "libvorbis-1.3.7.tar.xz https://downloads.xiph.org/releases/vorbis/libvorbis-1.3.7.tar.xz b33cc4934322bcbf6efcbacf49e3ca01aadbea4114ec9589d1b1e9d20f72954b"
  "opus-1.5.2.tar.gz https://downloads.xiph.org/releases/opus/opus-1.5.2.tar.gz 65c1d2f78b9f2fb20082c38cbe47c951ad5839345876e46941612ee87f9a7ce1"
  "lame-3.100.tar.gz https://downloads.sourceforge.net/project/lame/lame/3.100/lame-3.100.tar.gz ddfe36cab873794038ae2c1210557ad34857a4b6bdc515785d1da9e175b1da1e"
  "chromaprint-1.6.0.tar.gz https://github.com/acoustid/chromaprint/releases/download/v1.6.0/chromaprint-1.6.0.tar.gz 9d33482e56a1389a37a0d6742c376139fa43e3b8a63d29003222b93db2cb40da"
)
# What FFmpeg is asked to keep for writing files. Everything else that writes stays out.
CODEC_FLAGS=(
  --enable-libmp3lame --enable-libopus --enable-libvorbis --enable-chromaprint
  --enable-encoder=flac,alac,aac,wavpack,pcm_s16le,pcm_s24le,pcm_f32le,libmp3lame,libopus,libvorbis
  --enable-muxer=flac,ipod,mp3,ogg,opus,wav,wv,chromaprint
)

codec_sum() { if command -v sha256sum > /dev/null; then sha256sum "$1"; else shasum -a 256 "$1"; fi | cut -d' ' -f1; }

fetch_codecs() { # downloads into $1, unpacks into $2
  local entry file url sum
  mkdir -p "$1" "$2"
  for entry in "${CODEC_SOURCES[@]}"; do
    read -r file url sum <<< "$entry"
    [ -f "$1/$file" ] || { echo "get  $file"; curl -fL --retry 5 --retry-delay 3 -sS -o "$1/$file.part" "$url" && mv "$1/$file.part" "$1/$file"; } || return 1
    [ "$(codec_sum "$1/$file")" = "$sum" ] || { echo "$file is not what it should be"; return 1; }
    [ -d "$2/${file%.tar.*}" ] || tar -xf "$1/$file" -C "$2" || return 1
  done
}

build_codecs() { # sources, prefix, work folder, cmake arguments that aim it at a system
  local src=$1 out=$2 work=$3; shift 3
  local common=(-G Ninja -DCMAKE_BUILD_TYPE=Release "-DCMAKE_INSTALL_PREFIX=$out" -DCMAKE_INSTALL_LIBDIR=lib -DBUILD_SHARED_LIBS=OFF
    -DCMAKE_POSITION_INDEPENDENT_CODE=ON -DCMAKE_POLICY_VERSION_MINIMUM=3.5 "-DCMAKE_PREFIX_PATH=$out" "-DCMAKE_FIND_ROOT_PATH=$out" "$@")
  one() { # name, source, more arguments
    local name=$1 from=$2; shift 2
    [ -f "$out/.$name" ] && return
    rm -rf "${work:?}/$name"; mkdir -p "$work" "$out"
    { cmake -S "$from" -B "$work/$name" "${common[@]}" "$@" && cmake --build "$work/$name" && cmake --install "$work/$name"; } > "$work/$name.log" 2>&1 || { tail -n 40 "$work/$name.log"; return 1; }
    touch "$out/.$name"
    echo "built $name"
  }
  one ogg "$src/libogg-1.3.6" -DINSTALL_DOCS=OFF -DBUILD_TESTING=OFF &&
  one vorbis "$src/libvorbis-1.3.7" "-DOGG_INCLUDE_DIR=$out/include" "-DOGG_LIBRARY=$out/lib/libogg.a" &&
  one opus "$src/opus-1.5.2" -DOPUS_BUILD_PROGRAMS=OFF -DOPUS_BUILD_TESTING=OFF -DOPUS_INSTALL_CMAKE_CONFIG_MODULE=OFF &&
  one lame "$CODECS_HERE/lame" "-DLAME=$src/lame-3.100" &&
  one chromaprint "$src/chromaprint-1.6.0" -DFFT_LIB=kissfft -DBUILD_TOOLS=OFF -DBUILD_TESTS=OFF "-DKISSFFT_SOURCE_DIR=$src/chromaprint-1.6.0/src/3rdparty/kissfft"
}

# FFmpeg's configure asks pkg-config; these are the answers. $1 where to write it, $2 the prefix above, $3 what C++ needs, $4 "cflags|libs" of libopenmpt.
write_pkg_config() {
  cat > "$1" <<END
#!/bin/sh
case "\$*" in
  --version) echo 1.0; exit 0 ;;
  *libopenmpt*) c="${4%%|*}"; l="${4#*|}" ;;
  *libchromaprint*) c="-I$2/include -DCHROMAPRINT_NODLL"; l="-L$2/lib -lchromaprint $3 -lm" ;;
  *vorbisenc*|*vorbis*) c="-I$2/include"; l="-L$2/lib -lvorbisenc -lvorbis -logg -lm" ;;
  *opus*) c="-I$2/include/opus -I$2/include"; l="-L$2/lib -lopus -lm" ;;
  *) exit 1 ;;
esac
case "\$1" in
  --cflags) echo "\$c" ;;
  --libs) echo "\$l" ;;
esac
END
  chmod +x "$1"
}
