#!/usr/bin/env bash
# Generates short synthetic test files (no copyrighted audio) in $OP_TOOLS/samples.
# Formats FFmpeg cannot encode (APE, TAK, Musepack, DSD) are listed at the end as gaps.
set -uo pipefail
source "$(dirname "$0")/../env.sh"
FF="/f/ffmpeg-2026-07-27-git-a757b708ae-full_build/bin/ffmpeg.exe"
OUT="$OP_TOOLS/samples"
mkdir -p "$OUT"; cd "$OUT"

# Four seconds of stereo: different content per channel so swapped channels show up.
"$FF" -v error -y -f lavfi -i "aevalsrc='0.4*sin(2*PI*440*t)+0.1*sin(2*PI*3000*t)|0.4*sin(2*PI*660*t)':s=44100:d=4" \
  -c:a pcm_s16le ref.wav || exit 1

fail=()
enc() { # file, args...
  local f=$1; shift
  "$FF" -v error -y -i ref.wav -metadata title="Sample $f" -metadata artist="Old Player" -metadata album="Test Tones" "$@" "$f" \
    || { fail+=("$f"); rm -f "$f"; }
}

# Lossless
enc s.flac -c:a flac
enc s.alac.m4a -c:a alac
enc s.wv -c:a wavpack
enc s.tta -c:a tta
enc s.aiff -c:a pcm_s16be
enc s.w64 -c:a pcm_s16le
enc s.mka -c:a flac
enc s.truehd.mka -strict -2 -ar 48000 -c:a truehd
enc s.24.96.flac -ar 96000 -sample_fmt s32 -c:a flac
# Lossy
enc s.mp3 -c:a libmp3lame -b:a 192k
enc s.aac -c:a aac -b:a 160k
enc s.m4a -c:a aac -b:a 160k
enc s.ogg -c:a libvorbis -q:a 5
enc s.opus -c:a libopus -b:a 128k
enc s.wma -c:a wmav2 -b:a 160k
enc s.ac3 -c:a ac3 -b:a 192k
enc s.eac3 -c:a eac3 -b:a 192k
enc s.dts -strict -2 -ar 48000 -c:a dca -b:a 768k
enc s.mp2 -c:a mp2 -b:a 192k
enc s.amr -ar 8000 -ac 1 -c:a libopencore_amrnb -b:a 12.2k
enc s.ra -c:a real_144 -ar 8000 -ac 1 -f rm
enc s.webm -c:a libopus -b:a 128k

# Gapless pair: one continuous sine cut at a sample that is not a frame boundary.
"$FF" -v error -y -f lavfi -i "sine=f=441:r=44100:d=6" -ac 2 -c:a pcm_s16le gap.wav
"$FF" -v error -y -i gap.wav -af "atrim=end_sample=100003" gap1.flac
"$FF" -v error -y -i gap.wav -af "atrim=start_sample=100003,asetpts=PTS-STARTPTS" gap2.flac

ls -la
[ ${#fail[@]} -eq 0 ] || echo "FAILED TO ENCODE: ${fail[*]}"
echo "NOT GENERATED (no encoder): ape tak mpc dsf dff wma-lossless"
