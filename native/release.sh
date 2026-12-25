#!/usr/bin/env bash
# Publishes the version named in VERSION: release.sh NOTES.md
# Raise VERSION, commit, push and run package.sh first. The players find the release through GitHub's
# "latest release" and pick their file by its ending: -win-x64.zip and .apk.
set -euo pipefail
source "$(dirname "$0")/../env.sh"
cd "$OP_ROOT"
v=$(tr -d '\r\n' < VERSION)
[ -z "$(git status --porcelain)" ] || { echo "commit first"; exit 1; }
git fetch -q origin main
[ "$(git rev-parse HEAD)" = "$(git rev-parse origin/main)" ] || { echo "push first"; exit 1; }
assets=("dist/OldPlayer-$v-win-x64.zip" "dist/OldPlayer-$v-win-x64-setup.exe" "dist/OldPlayer-$v.apk")
for d in plugins/*/; do [ -f "$d/plugin.json" ] && assets+=("dist/plugin-$(basename "$d").zip"); done
for extra in "dist/OldPlayer-$v-ios-arm64-unsigned.ipa" "dist/OldPlayer-$v-ios-arm64-unsigned.ipa.sha256"; do
  [ -f "$extra" ] && assets+=("$extra")
done
for f in "${assets[@]}"; do [ -f "$f" ] || { echo "missing $f"; exit 1; }; done
gh release create "v$v" "${assets[@]}" --target "$(git rev-parse HEAD)" --title "Old Player $v" --notes-file "$1" --latest
