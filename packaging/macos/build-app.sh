#!/usr/bin/env bash
# Builds MobaDesk.app, a ZIP and a DMG for macOS.
# Usage: build-app.sh <version> [rid] [output-dir]
#   rid defaults to osx-arm64 (osx-x64 is also supported).
# The app is unsigned; first launch requires right-click -> Open (Gatekeeper).
set -euo pipefail

VERSION="${1:?usage: build-app.sh <version> [rid] [output-dir]}"
RID="${2:-osx-arm64}"
OUT="${3:-installer/output}"

ROOT="$(cd "$(dirname "${BASH_SOURCE[0]}")/../.." && pwd)"
ARCH="${RID#osx-}"
PUB="$ROOT/build/macos-$RID"
APP="$ROOT/build/MobaDesk.app"
ICONSET="$ROOT/build/MobaDesk.iconset"

echo "== publish ($RID) =="
rm -rf "$PUB"
dotnet publish "$ROOT/src/MobaDesk/MobaDesk.csproj" \
  -c Release -f net10.0 -r "$RID" --self-contained true \
  -p:Version="$VERSION" -p:UseAppHost=true \
  -p:DebugType=None -p:DebugSymbols=false \
  -o "$PUB"

mkdir -p "$ROOT/$OUT"

echo "== app bundle =="
rm -rf "$APP"
mkdir -p "$APP/Contents/MacOS" "$APP/Contents/Resources"
cp -a "$PUB/." "$APP/Contents/MacOS/"
chmod +x "$APP/Contents/MacOS/MobaDesk"

echo "== icon =="
rm -rf "$ICONSET"
mkdir -p "$ICONSET"
SRC="$ROOT/src/MobaDesk/Assets/logo.png"
# iconutil only accepts the standard iconset names.
make_icon() { sips -z "$1" "$1" "$SRC" --out "$ICONSET/$2" >/dev/null; }
make_icon 16   icon_16x16.png
make_icon 32   icon_16x16@2x.png
make_icon 32   icon_32x32.png
make_icon 64   icon_32x32@2x.png
make_icon 128  icon_128x128.png
make_icon 256  icon_128x128@2x.png
make_icon 256  icon_256x256.png
make_icon 512  icon_256x256@2x.png
make_icon 512  icon_512x512.png
make_icon 1024 icon_512x512@2x.png
iconutil -c icns "$ICONSET" -o "$APP/Contents/Resources/AppIcon.icns"

cat > "$APP/Contents/Info.plist" <<PLIST
<?xml version="1.0" encoding="UTF-8"?>
<!DOCTYPE plist PUBLIC "-//Apple//DTD PLIST 1.0//EN" "http://www.apple.com/DTDs/PropertyList-1.0.dtd">
<plist version="1.0">
<dict>
  <key>CFBundleName</key><string>MobaDesk</string>
  <key>CFBundleDisplayName</key><string>MobaDesk</string>
  <key>CFBundleIdentifier</key><string>com.mobadesk.app</string>
  <key>CFBundleVersion</key><string>$VERSION</string>
  <key>CFBundleShortVersionString</key><string>$VERSION</string>
  <key>CFBundlePackageType</key><string>APPL</string>
  <key>CFBundleExecutable</key><string>MobaDesk</string>
  <key>CFBundleIconFile</key><string>AppIcon</string>
  <key>LSMinimumSystemVersion</key><string>11.0</string>
  <key>NSHighResolutionCapable</key><true/>
</dict>
</plist>
PLIST

echo "== zip =="
NAME="MobaDesk-$VERSION-macos-$ARCH"
rm -f "$ROOT/$OUT/$NAME.zip"
ditto -c -k --sequesterRsrc --keepParent "$APP" "$ROOT/$OUT/$NAME.zip"

echo "== dmg =="
rm -f "$ROOT/$OUT/$NAME.dmg"
hdiutil create -volname "MobaDesk $VERSION" -srcfolder "$APP" \
  -ov -format UDZO "$ROOT/$OUT/$NAME.dmg" >/dev/null

echo "== done =="
ls -lh "$ROOT/$OUT/$NAME".*
