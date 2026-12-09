#!/bin/bash
# Builds Perchy.app and a .dmg for one Mac CPU type. Run on a Mac (GitHub's macos runner does this).
#   tools/build-mac.sh 2.0.1 arm64     (Apple silicon)
#   tools/build-mac.sh 2.0.1 x64       (Intel)
set -euo pipefail
VERSION="$1"; ARCH="$2"
ROOT="$(cd "$(dirname "$0")/.." && pwd)"
WORK="$ROOT/obj/mac-$ARCH"
APP="$WORK/Perchy.app"
rm -rf "$WORK"; mkdir -p "$WORK" "$ROOT/dist"

dotnet publish "$ROOT/Perchy.Desktop/Perchy.Desktop.csproj" -c Release -r "osx-$ARCH" --self-contained true \
  -p:Version="$VERSION" -p:InformationalVersion="$VERSION" -p:UseAppHost=true -o "$WORK/publish" -nologo

# app bundle
mkdir -p "$APP/Contents/MacOS" "$APP/Contents/Resources"
cp -R "$WORK/publish/." "$APP/Contents/MacOS/"
sed "s/__VERSION__/$VERSION/g" "$ROOT/packaging/macos/Info.plist" > "$APP/Contents/Info.plist"

# icon (.icns) from the 512px logo
ICONSET="$WORK/Perchy.iconset"; mkdir -p "$ICONSET"
for s in 16 32 128 256 512; do
  sips -z $s $s "$ROOT/Assets/logo.png" --out "$ICONSET/icon_${s}x${s}.png" >/dev/null
  d=$((s*2)); [ $d -le 512 ] && sips -z $d $d "$ROOT/Assets/logo.png" --out "$ICONSET/icon_${s}x${s}@2x.png" >/dev/null
done
cp "$ROOT/Assets/logo.png" "$ICONSET/icon_512x512@2x.png"
iconutil -c icns "$ICONSET" -o "$APP/Contents/Resources/Perchy.icns"

chmod +x "$APP/Contents/MacOS/Perchy"
# ad-hoc signature (needed to run on Apple silicon; not a Developer ID)
codesign --force --deep --sign - "$APP"

# disk image with a shortcut to Applications
STAGE="$WORK/dmg"; mkdir -p "$STAGE"
cp -R "$APP" "$STAGE/"
ln -s /Applications "$STAGE/Applications"
NAME="Perchy-$VERSION-mac-$([ "$ARCH" = arm64 ] && echo apple-silicon || echo intel).dmg"
hdiutil create -volname "Perchy" -srcfolder "$STAGE" -ov -format UDZO "$ROOT/dist/$NAME" >/dev/null
echo "built dist/$NAME"
