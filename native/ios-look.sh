#!/usr/bin/env bash
# ios-look.sh APP SONG OUT: runs a debug build in a simulator, keeps pictures of the lyrics and of Selfie Sing, and the clip.
set -uo pipefail
app=$1 song=$2 out=$3
mkdir -p "$out"
id=$(xcrun simctl list devices available | grep -E "iPhone 1[5-9]" | head -1 | grep -oE "[0-9A-F-]{36}")
[ -n "$id" ] || { xcrun simctl list devices available; exit 1; }
xcrun simctl bootstatus "$id" -b
xcrun simctl install "$id" "$app"
bundle=$(plutil -extract CFBundleIdentifier raw "$app/Info.plist")
export SIMCTL_CHILD_OP_TEST_SONG=$song

SIMCTL_CHILD_OP_TEST_PAGE=lyrics xcrun simctl launch --terminate-running-process --stdout="$out/lyrics.txt" --stderr="$out/lyrics.txt" "$id" "$bundle"
for i in $(seq 1 12); do sleep 2; xcrun simctl io "$id" screenshot "$out/lyrics-$i.png" 2>/dev/null; done

for page in edit card look settings effects playback bookmarks rules tools convert files tags lookup check compare; do
    SIMCTL_CHILD_OP_TEST_PAGE=$page xcrun simctl launch --terminate-running-process --stdout="$out/$page.txt" --stderr="$out/$page.txt" "$id" "$bundle"
    sleep 14; xcrun simctl io "$id" screenshot "$out/page-$page.png" 2>/dev/null
done
# The car screen in every skin.
car() { # NAME SKIN PAGE [UPRIGHT]
  SIMCTL_CHILD_OP_TEST_SKIN=$2 SIMCTL_CHILD_OP_TEST_CAR=$3 ${4:+env SIMCTL_CHILD_OP_TEST_UPRIGHT=1} xcrun simctl launch --terminate-running-process --stdout="$out/car.txt" --stderr="$out/car.txt" "$id" "$bundle"
  sleep 8
  xcrun simctl io "$id" screenshot "$out/car-$1.png" 2>/dev/null
}
for skin in wmp9 wmp10 wmp11 wmp12 winamp zune iphone ipod; do car $skin $skin playing; done
car library wmp11 library
car queue wmp12 queue
car upright iphone playing 1

xcrun simctl launch --terminate-running-process --stdout="$out/selfie.txt" --stderr="$out/selfie.txt" "$id" "$bundle"
for i in $(seq 1 14); do sleep 2; xcrun simctl io "$id" screenshot "$out/selfie-$i.png" 2>/dev/null; done
xcrun simctl spawn "$id" launchctl list | grep -i oldplayer || echo "the app is not running any more"

data=$(xcrun simctl get_app_container "$id" "$bundle" data)
ls -laR "$data/Documents" | head -40
cp "$data/Documents/oldplayer-error.log" "$out/" 2>/dev/null
cp "$data/Documents/Selfie Sing/"*.mp4 "$out/take.mp4" || { echo "no clip"; cp ~/Library/Logs/DiagnosticReports/OldPlayer* "$out/" 2>/dev/null; exit 1; }
