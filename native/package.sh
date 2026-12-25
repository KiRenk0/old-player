#!/usr/bin/env bash
# Builds what goes to dist/: a portable Windows zip with its own .NET, a signed APK, and example plugin zips.
#   package.sh [windows] [android] [plugins]      all when nothing is named
set -euo pipefail
source "$(dirname "$0")/../env.sh"
VERSION=$(tr -d '\r\n' < "$OP_ROOT/VERSION")
[ $# -gt 0 ] || set -- windows android plugins
mkdir -p "$OP_ROOT/dist"

for what in "$@"; do case $what in
  windows)
    name=OldPlayer-$VERSION-win-x64
    out="$OP_TOOLS/tmp/publish/$name"
    rm -rf "$out"
    # Not trimmed: WPF finds much of itself by reflection.
    dotnet publish "$OP_ROOT/windows/OldPlayer.App" -c Release -r win-x64 --self-contained -m:1 -nodeReuse:false \
      -p:Version=$VERSION -p:DebugType=none -p:SatelliteResourceLanguages=en -o "$out" -v q
    cp "$OP_ROOT/shared/licences.txt" "$out/licences.txt"
    cp "$OP_ROOT/LICENSE" "$out/LICENSE"
    [ ! -e "$out/data" ] || { echo "personal data in the package"; exit 1; }
    rm -f "$OP_ROOT/dist/$name.zip"
    python - "$out" "$OP_ROOT/dist/$name.zip" <<'P'
import os, sys, zipfile
src, target = sys.argv[1:]
with zipfile.ZipFile(target, 'w', zipfile.ZIP_DEFLATED, compresslevel=9) as z:
    for folder, _, files in os.walk(src):
        for f in files:
            p = os.path.join(folder, f)
            z.write(p, os.path.join(os.path.basename(src), os.path.relpath(p, src)))
P
    ;;
  android)
    keys="$OP_TOOLS/signing"
    if [ ! -f "$keys/signing.properties" ]; then
      # Whoever loses this folder can no longer update an installed app, only replace it.
      mkdir -p "$keys"
      password=$(python -c 'import secrets; print(secrets.token_urlsafe(24))')
      PASS="$password" "${JAVA_HOME:-/c/Program Files/Java/jdk-17}/bin/keytool" -genkeypair -keystore "$keys/oldplayer.jks" -storetype PKCS12 -alias oldplayer -keyalg RSA -keysize 4096 \
        -validity 20000 -dname "CN=Old Player" -storepass:env PASS -keypass:env PASS
      printf 'file=oldplayer.jks\nalias=oldplayer\npassword=%s\n' "$password" > "$keys/signing.properties"
    fi
    (cd "$OP_ROOT/android" && gradle --no-daemon --max-workers=2 -Pkotlin.compiler.execution.strategy=in-process -q :app:assembleRelease)
    cp "$OP_ROOT/android/app/build/outputs/apk/release/app-release.apk" "$OP_ROOT/dist/OldPlayer-$VERSION.apk"
    ;;
  plugins)
    for d in "$OP_ROOT"/plugins/*/; do
      [ -f "$d/plugin.json" ] || continue
      id=$(basename "$d")
      target="$OP_ROOT/dist/plugin-$id.zip"
      rm -f "$target"
      python - "$d" "$target" <<'P'
import os, sys, zipfile
src, target = sys.argv[1:]
with zipfile.ZipFile(target, 'w', zipfile.ZIP_DEFLATED, compresslevel=9) as z:
    for folder, _, files in os.walk(src):
        for f in sorted(files):
            p = os.path.join(folder, f)
            z.write(p, os.path.relpath(p, src))
P
    done
    ;;
  *) echo "unknown: $what" >&2; exit 2 ;;
esac; done
ls -la "$OP_ROOT/dist"
